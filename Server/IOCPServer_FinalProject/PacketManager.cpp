#include "PacketManager.h"
#include <objbase.h>
#include <bcrypt.h>
#pragma comment(lib, "bcrypt.lib")
#include <chrono>
#include <cstdio>
#include <cstring>
#include <string_view>
#include <algorithm>
#include <iterator>
#pragma comment(lib, "ole32.lib")

namespace {
template<class T>
T MakePacket(PACKET_ID id)
{
    T packet{};
    packet.PacketId = static_cast<UINT16>(id);
    packet.PacketLength = sizeof(T);
    return packet;
}

bool IsValidText(const char* message, size_t length, bool trimEdges = false)
{
    if (!length || length > MAX_CHAT_MSG_SIZE) return false;

    wchar_t decoded[MAX_CHAT_MSG_SIZE];
    const int count = MultiByteToWideChar(CP_UTF8, MB_ERR_INVALID_CHARS, message,
        static_cast<int>(length), decoded, MAX_CHAT_MSG_SIZE);
    WORD types[MAX_CHAT_MSG_SIZE];
    if (!count || !GetStringTypeW(CT_CTYPE1, decoded, count, types)) return false;
    if (trimEdges && ((types[0] | types[count - 1]) & C1_SPACE)) return false;
    bool hasText = false;
    for (int i = 0; i < count; ++i) {
        if (types[i] & C1_CNTRL) return false;
        if (!(types[i] & C1_SPACE)) hasText = true;
    }
    return hasText;
}

bool IsValidAccount(const LOGIN_REQUEST_PACKET& request, bool signup)
{
    const auto idSize = strnlen_s(request.UserID, sizeof(request.UserID));
    const auto pwSize = strnlen_s(request.UserPW, sizeof(request.UserPW));
    if (!idSize || idSize > MAX_USER_ID_LEN || !pwSize || pwSize > MAX_USER_PW_LEN) return false;
    // Game data and Ver6 account keys share a Redis database.
    if (std::string_view(request.UserID, idSize).starts_with("volley:")) return false;
    if (!signup) return true;
    return IsValidText(request.UserID, idSize, true) && IsValidText(request.UserPW, pwSize) &&
        std::all_of(request.UserID + idSize, std::end(request.UserID), [](char c) { return !c; }) &&
        std::all_of(request.UserPW + pwSize, std::end(request.UserPW), [](char c) { return !c; });
}
}

void PacketManager::Init(UINT32 maxClient)
{
    users_.Init(maxClient);
    rooms_.SendPacketFunc = SendPacketFunc;
    rooms_.Init(0, MAX_MATCH_ROOMS, ROOM_CAPACITY);
    buffers_.resize(maxClient);
    invalidStream_.resize(maxClient);
}

bool PacketManager::Run(UINT16 redisPort)
{
    if (!redis_.Run(redisPort)) return false;
    running_ = true;
    processThread_ = std::thread(&PacketManager::ProcessPacket, this);
    return true;
}

void PacketManager::End()
{
    running_ = false;
    if (processThread_.joinable()) processThread_.join();
    redis_.End(); // Drain already accepted result writes before closing Redis.
    RedisTask task;
    while (redis_.TakeResponseTask(task))
        if (task.kind == RedisTaskID::FinishMatch && task.result != ERROR_CODE::NONE)
            fprintf(stderr, "Match %s was not saved\n", task.matchId.c_str());
}

void PacketManager::Queue(Event event)
{
    std::lock_guard lock(queueMutex_);
    events_.push_back(std::move(event));
}

void PacketManager::PushSystemPacket(PacketInfo packet)
{
    Queue({packet.PacketId == static_cast<UINT16>(PACKET_ID::SYS_USER_CONNECT)
        ? Event::Kind::Connected : Event::Kind::Disconnected, packet.ClientIndex});
}

void PacketManager::ReceivePacketData(UINT32 client, UINT32 size, char* data)
{
    Queue({Event::Kind::Bytes, client, {data, data + size}});
}

void PacketManager::FinishMatch(std::string matchId, std::string winnerId)
{
    Queue({Event::Kind::Finish, 0, {}, std::move(matchId), std::move(winnerId)});
}

void PacketManager::ProcessPacket()
{
    SetThreadDescription(GetCurrentThread(), L"Game logic");
    using Clock = std::chrono::steady_clock;
    using Frame = std::chrono::duration<std::int64_t, std::ratio<1, volley::TickRate>>;
    auto lastFrame = std::chrono::time_point_cast<Frame>(Clock::now());
    for (;;) {
        std::deque<Event> events;
        {
            std::lock_guard lock(queueMutex_);
            if (!running_ && events_.empty()) break;
            events.swap(events_);
        }
        for (const auto& event : events) ProcessEvent(event);
        RedisTask response;
        while (redis_.TakeResponseTask(response)) ProcessRedisResult(response);
        PairWaitingPlayers();
        plaza_.Tick(SendPacketFunc);
        // Bound catch-up after a stall so the packet queue still gets serviced.
        const auto frame = std::chrono::time_point_cast<Frame>(Clock::now());
        const auto count = std::min<std::int64_t>((frame - lastFrame).count(), 6);
        lastFrame = frame;
        for (int i = 0; i < count; ++i) TickVolleyball();
        if (events.empty()) std::this_thread::sleep_for(std::chrono::milliseconds(1));
    }
}

void PacketManager::ProcessEvent(const Event& event)
{
    switch (event.kind) {
    case Event::Kind::Connected:
    case Event::Kind::Disconnected:
        ClearConnectionInfo(event.client);
        buffers_[event.client].clear();
        invalidStream_[event.client] = false;
        break;
    case Event::Kind::Bytes: ProcessBytes(event.client, event.bytes); break;
    case Event::Kind::Finish: SaveMatch(event.matchId, event.winner); break;
    }
}

void PacketManager::ProcessBytes(UINT32 client, const std::vector<char>& bytes)
{
    if (invalidStream_[client]) return;
    auto& buffer = buffers_[client];
    buffer.insert(buffer.end(), bytes.begin(), bytes.end());
    size_t offset = 0;
    while (buffer.size() - offset >= sizeof(PACKET_HEADER)) {
        auto* data = buffer.data() + offset;
        PACKET_HEADER header;
        memcpy(&header, data, sizeof(header));
        if (header.PacketLength < sizeof(header) || header.PacketLength > 8192) {
            buffer.clear();
            invalidStream_[client] = true;
            return;
        }
        if (header.PacketLength > buffer.size() - offset) break;
        switch (static_cast<PACKET_ID>(header.PacketId)) {
        case PACKET_ID::LOGIN_REQUEST:
        case PACKET_ID::REGISTER_REQUEST:
            ProcessAccount(client, header, data);
            break;
        case PACKET_ID::ROOM_ENTER_REQUEST: ProcessEnterRoom(client, header.PacketLength, data); break;
        case PACKET_ID::ROOM_LEAVE_REQUEST: ProcessLeaveRoom(client, header.PacketLength, data); break;
        case PACKET_ID::REMATCH_REQUEST:
        case PACKET_ID::VOLLEYBALL_READY:
        case PACKET_ID::VOLLEYBALL_INPUT:
            ProcessVolleyball(client, header, data);
            break;
        case PACKET_ID::ROOM_CHAT_REQUEST:
        case PACKET_ID::PLAZA_CHAT_REQUEST:
            ProcessChatMessage(client, header, data);
            break;
        case PACKET_ID::MY_RECORD_REQUEST:
            if (header.PacketLength == sizeof(header)) ReadRecord(client);
            break;
        case PACKET_ID::PLAZA_ENTER_REQUEST:
            if (header.PacketLength == sizeof(header)) EnterPlaza(client);
            break;
        case PACKET_ID::PLAZA_INPUT:
            if (header.PacketLength == sizeof(PLAZA_INPUT_PACKET)) {
                PLAZA_INPUT_PACKET input;
                memcpy(&input, data, sizeof(input));
                plaza_.Input(client, input);
            }
            break;
        case PACKET_ID::QUEUE_JOIN:
        case PACKET_ID::QUEUE_CANCEL:
            if (header.PacketLength == sizeof(header))
                SetWaiting(client, header.PacketId == static_cast<UINT16>(PACKET_ID::QUEUE_JOIN));
            break;
        case PACKET_ID::ROOM_CREATE_REQUEST:
            {
                ROOM_CREATE_REQUEST_PACKET request{};
                if (header.PacketLength == sizeof(request)) memcpy(&request, data, sizeof(request));
                CreateRoom(client, request);
                SecureZeroMemory(request.Password, sizeof(request.Password));
            }
            break;
        case PACKET_ID::ROOM_LIST_REQUEST:
            if (header.PacketLength == sizeof(header)) ListRooms(client);
            break;
        case PACKET_ID::LISTED_ROOM_JOIN:
            {
                LISTED_ROOM_JOIN_PACKET request{};
                if (header.PacketLength == sizeof(request)) memcpy(&request, data, sizeof(request));
                JoinListedRoom(client, request);
                SecureZeroMemory(request.Password, sizeof(request.Password));
            }
            break;
        }
        offset += header.PacketLength;
    }
    buffer.erase(buffer.begin(), buffer.begin()+offset);
}

void PacketManager::ClearConnectionInfo(INT32 client)
{
    plaza_.Leave(client);
    auto user = users_.GetUserByConnIdx(client);
    if (user->GetDomainState() == User::DOMAIN_STATE::ROOM) {
        const int room = user->GetCurrentRoom();
        rooms_.LeaveUser(room, user);
        OnRoomLeave(room, client, true);
    }
    if (user->GetDomainState() != User::DOMAIN_STATE::NONE) users_.DeleteUserInfo(user);
    else user->Clear();
}

void PacketManager::ProcessAccount(UINT32 client, const PACKET_HEADER& header, const char* data)
{
    const bool signup = header.PacketId == static_cast<UINT16>(PACKET_ID::REGISTER_REQUEST);
    auto result = MakePacket<LOGIN_RESPONSE_PACKET>(signup ? PACKET_ID::REGISTER_RESPONSE : PACKET_ID::LOGIN_RESPONSE);
    auto respond = [&](ERROR_CODE code) {
        result.Result = static_cast<UINT16>(code);
        SendPacketFunc(client, sizeof(result), reinterpret_cast<char*>(&result));
    };
    if (header.PacketLength != sizeof(LOGIN_REQUEST_PACKET) ||
        !IsValidAccount(*reinterpret_cast<const LOGIN_REQUEST_PACKET*>(data), signup))
        return respond(signup ? ERROR_CODE::REGISTER_INVALID_INPUT : ERROR_CODE::LOGIN_USER_INVALID_PW);

    const auto& req = *reinterpret_cast<const LOGIN_REQUEST_PACKET*>(data);
    auto user = users_.GetUserByConnIdx(client);
    if (user->GetLoginRequestId()) return respond(ERROR_CODE::LOGIN_USER_ALREADY);
    if (users_.FindUserIndexByID(req.UserID) >= 0)
        return respond(signup ? ERROR_CODE::REGISTER_ID_TAKEN : ERROR_CODE::LOGIN_USER_ALREADY);

    RedisTask task;
    task.kind = signup ? RedisTaskID::Register : RedisTaskID::Login;
    task.session = ++nextSession_;
    task.clientIndex = client;
    task.userId = req.UserID;
    task.password = req.UserPW;
    user->SetLoginRequestId(task.session);
    redis_.PushTask(std::move(task));
}

void PacketManager::ReadRecord(UINT32 client)
{
    auto user = users_.GetUserByConnIdx(client);
    if (user->GetDomainState() == User::DOMAIN_STATE::NONE) {
        auto packet = MakePacket<MY_RECORD_RESPONSE_PACKET>(PACKET_ID::MY_RECORD_RESPONSE);
        packet.Result = static_cast<UINT16>(ERROR_CODE::RECORD_LOGIN_REQUIRED);
        SendPacketFunc(client, sizeof(packet), reinterpret_cast<char*>(&packet));
        return;
    }
    RedisTask task;
    task.kind = RedisTaskID::ReadRecord;
    task.clientIndex = client;
    task.userId = user->GetUserId();
    task.session = user->GetLoginRequestId();
    redis_.PushTask(std::move(task));
}

void PacketManager::EnterPlaza(UINT32 client)
{
    auto user = users_.GetUserByConnIdx(client);
    auto response = MakePacket<PLAZA_ENTER_RESPONSE_PACKET>(PACKET_ID::PLAZA_ENTER_RESPONSE);
    if (user->GetDomainState() != User::DOMAIN_STATE::LOGIN)
        response.Result = static_cast<UINT16>(ERROR_CODE::ENTER_ROOM_INVALID_USER_STATUS);
    else if (!plaza_.Enter(client, user->GetUserId()))
        response.Result = static_cast<UINT16>(ERROR_CODE::ENTER_ROOM_FULL_USER);
    SendPacketFunc(client, sizeof(response), reinterpret_cast<char*>(&response));
}

bool PacketManager::CanChooseRoom(UINT32 client)
{
    // Hosts still have a plaza avatar until the second seat is filled.
    return plaza_.Contains(client) &&
           users_.GetUserByConnIdx(client)->GetDomainState() == User::DOMAIN_STATE::LOGIN;
}

void PacketManager::SetWaiting(UINT32 client, bool waiting)
{
    auto response = MakePacket<QUEUE_STATE_PACKET>(PACKET_ID::QUEUE_STATE);
    if (!CanChooseRoom(client))
        response.Result = static_cast<UINT16>(ERROR_CODE::ENTER_ROOM_INVALID_USER_STATUS);
    else
        plaza_.SetWaiting(client, waiting);
    response.Queued = plaza_.Waiting(client);
    SendPacketFunc(client, sizeof(response), reinterpret_cast<char*>(&response));
}

namespace {
template<size_t N>
bool ValidRoomText(const char (&value)[N], bool allowEmpty = false)
{
    const size_t length = strnlen_s(value, N);
    return length < N && (length ? IsValidText(value, length, true) : allowEmpty) &&
        std::all_of(value + length, std::end(value), [](char c) { return c == 0; });
}

// Room credentials are transient. Only a per-listing random key and verifier survive creation.
bool RoomDigest(const std::array<unsigned char, 16>& salt, std::string_view password,
                std::array<unsigned char, 32>& digest)
{
    return BCRYPT_SUCCESS(BCryptHash(BCRYPT_HMAC_SHA256_ALG_HANDLE,
        const_cast<PUCHAR>(salt.data()), static_cast<ULONG>(salt.size()),
        reinterpret_cast<PUCHAR>(const_cast<char*>(password.data())), static_cast<ULONG>(password.size()),
        digest.data(), static_cast<ULONG>(digest.size())));
}
}

bool PacketManager::Listing::SetPassword(std::string_view password)
{
    if (!locked) return password.empty();
    return !password.empty() &&
        BCRYPT_SUCCESS(BCryptGenRandom(nullptr, salt.data(), static_cast<ULONG>(salt.size()),
                                      BCRYPT_USE_SYSTEM_PREFERRED_RNG)) &&
        RoomDigest(salt, password, digest);
}

bool PacketManager::Listing::Accepts(std::string_view password) const
{
    if (!locked) return password.empty();
    std::array<unsigned char, 32> submitted{};
    if (password.empty() || !RoomDigest(salt, password, submitted)) return false;
    volatile unsigned int mismatch = 0;
    for (size_t i = 0; i < digest.size(); ++i)
        mismatch = mismatch | (submitted[i] ^ digest[i]);
    return mismatch == 0;
}

void PacketManager::CreateRoom(UINT32 client, const ROOM_CREATE_REQUEST_PACKET& request)
{
    auto reply = MakePacket<ROOM_CREATE_RESPONSE_PACKET>(PACKET_ID::ROOM_CREATE_RESPONSE);
    reply.RoomNumber = -1;
    if (!CanChooseRoom(client) || plaza_.Waiting(client)) {
        reply.Result = static_cast<UINT16>(ERROR_CODE::ENTER_ROOM_INVALID_USER_STATUS);
    } else if (request.Locked > 1 || !ValidRoomText(request.Title) ||
               !ValidRoomText(request.Password, !request.Locked) || (!request.Locked && request.Password[0])) {
        reply.Result = static_cast<UINT16>(ERROR_CODE::ROOM_INVALID_SETTINGS);
    } else if (auto room = rooms_.FindEmptyRoom()) {
        Listing entry{room, request.Title, request.Locked != 0};
        if (!entry.SetPassword(request.Password))
            reply.Result = static_cast<UINT16>(ERROR_CODE::NEW_ROOM_FAIL_ENTER);
        else
            reply.Result = room->EnterUser(users_.GetUserByConnIdx(client));
        if (reply.Result == 0) {
            reply.RoomNumber = room->GetRoomNumber();
            openRooms_.emplace(++nextListingId_, std::move(entry));
        }
    } else {
        reply.Result = static_cast<UINT16>(ERROR_CODE::NEW_ROOM_USED_ALL_OBJ);
    }
    SendPacketFunc(client, sizeof(reply), reinterpret_cast<char*>(&reply));
}

void PacketManager::ListRooms(UINT32 client)
{
    auto reply = MakePacket<ROOM_LIST_RESPONSE_PACKET>(PACKET_ID::ROOM_LIST_RESPONSE);
    if (!CanChooseRoom(client)) {
        reply.Result = static_cast<UINT16>(ERROR_CODE::ENTER_ROOM_INVALID_USER_STATUS);
    } else {
        for (const auto& [id, entry] : openRooms_) {
            auto room = entry.room;
            auto& row = reply.Rooms[reply.Count++];
            row.ListingId = id;
            row.Locked = entry.locked;
            entry.title.copy(row.Title, MAX_ROOM_TITLE_BYTES);
            row.RoomNumber = room->GetRoomNumber();
            room->Players().front()->GetUserId().copy(row.HostId, MAX_USER_ID_LEN);
        }
    }
    reply.PacketLength = static_cast<UINT16>(sizeof(reply) - (MAX_MATCH_ROOMS - reply.Count) * sizeof(ROOM_LISTING_INFO));
    SendPacketFunc(client, reply.PacketLength, reinterpret_cast<char*>(&reply));
}

bool PacketManager::IsListedRoom(int number) const
{
    return std::any_of(openRooms_.begin(), openRooms_.end(), [number](const auto& entry) {
        return entry.second.room->GetRoomNumber() == number;
    });
}

void PacketManager::OnRoomLeave(int room, UINT32 client, bool disconnected)
{
    const auto closed = std::erase_if(openRooms_, [room](const auto& entry) {
        return entry.second.room->GetRoomNumber() == room;
    });
    if (closed) {
        if (!disconnected) EnterPlaza(client);
        return;
    }
    LeaveMatch(room, static_cast<int>(client), disconnected);
}

// Direct joins and queue assignments claim the second seat on the same game thread.
bool PacketManager::FillRoom(Room& room, UINT32 guest)
{
    auto user = users_.GetUserByConnIdx(guest);
    if (room.GetCurrentUserCount() != 1 || room.EnterUser(user) != 0) return false;
    if (!StartMatch(room, true)) {
        room.LeaveUser(user);
        return false;
    }
    for (auto player : room.Players())
        plaza_.Leave(static_cast<UINT32>(player->GetNetConnIdx()));
    return true;
}

void PacketManager::JoinListedRoom(UINT32 client, const LISTED_ROOM_JOIN_PACKET& request)
{
    auto reply = MakePacket<LISTED_ROOM_REJECTED_PACKET>(PACKET_ID::LISTED_ROOM_REJECTED);
    auto it = openRooms_.find(request.ListingId);
    if (!CanChooseRoom(client) || plaza_.Waiting(client)) {
        reply.Result = static_cast<UINT16>(ERROR_CODE::ENTER_ROOM_INVALID_USER_STATUS);
    } else if (it == openRooms_.end()) {
        reply.Result = static_cast<UINT16>(ERROR_CODE::ROOM_NOT_USED);
    } else if (!ValidRoomText(request.Password, true) || !it->second.Accepts(request.Password)) {
        reply.Result = static_cast<UINT16>(ERROR_CODE::ROOM_WRONG_PASSWORD);
    } else if (FillRoom(*it->second.room, client)) {
        openRooms_.erase(it);
        return; // Assignment and match ID are the success response.
    } else {
        reply.Result = static_cast<UINT16>(ERROR_CODE::NEW_ROOM_FAIL_ENTER);
    }
    SendPacketFunc(client, sizeof(reply), reinterpret_cast<char*>(&reply));
}

void PacketManager::PairWaitingPlayers()
{
    UINT32 first, second;
    while (!openRooms_.empty() && plaza_.FirstWaiting(first)) {
        const auto oldest = std::find_if(openRooms_.begin(), openRooms_.end(),
            [](const auto& entry) { return !entry.second.locked; });
        if (oldest == openRooms_.end()) break; // Two queued users may still play each other.
        if (!FillRoom(*oldest->second.room, first)) return;
        openRooms_.erase(oldest);
    }
    while (plaza_.NextPair(first, second)) {
        auto room = rooms_.FindEmptyRoom();
        auto host = users_.GetUserByConnIdx(first);
        if (!room || room->EnterUser(host) != 0) return;
        if (!FillRoom(*room, second)) {
            room->LeaveUser(host);
            return;
        }
    }
}

bool PacketManager::StartMatch(Room& room, bool fromPlaza)
{
    if (room.GetCurrentUserCount() != ROOM_CAPACITY) return false;
    GUID guid;
    if (FAILED(CoCreateGuid(&guid))) return false;
    wchar_t text[39]{};
    StringFromGUID2(guid, text, 39);
    std::string id(36, 0);
    for (size_t i = 0; i < id.size(); ++i) id[i] = static_cast<char>(text[i+1]);
    auto [it, inserted] = matches_.try_emplace(id, Match{room.GetRoomNumber(), fromPlaza});
    if (!inserted) return false;
    auto& match = it->second;
    if (fromPlaza) match.game.emplace(guid.Data1);
    size_t index = 0;
    for (auto user : room.Players())
        match.players[index++] = {static_cast<UINT32>(user->GetNetConnIdx()), user->GetLoginRequestId(), user->GetUserId()};
    auto packet = MakePacket<MATCH_STARTED_PACKET>(PACKET_ID::MATCH_STARTED);
    id.copy(packet.MatchId, sizeof(packet.MatchId) - 1);
    for (UINT8 side = 0; side < 2; ++side) {
        const auto& player = match.players[side];
        if (fromPlaza) {
            auto info = MakePacket<MATCH_ASSIGNMENT_PACKET>(PACKET_ID::MATCH_ASSIGNMENT);
            info.RoomNumber = match.room;
            info.Side = side;
            match.players[1 - side].id.copy(info.OpponentId, MAX_USER_ID_LEN);
            SendPacketFunc(player.client, sizeof(info), reinterpret_cast<char*>(&info));
        }
        SendPacketFunc(player.client, sizeof(packet), reinterpret_cast<char*>(&packet));
    }
    // Unity opens the court only on a Waiting snapshot following 247 and 232.
    if (match.game) SendVolleyballState(id, match);
    printf("Match %s: %s vs %s\n", id.c_str(), match.players[0].id.c_str(), match.players[1].id.c_str());
    return true;
}

void PacketManager::ProcessVolleyball(UINT32 client, const PACKET_HEADER& header, const char* data)
{
    const auto type = static_cast<PACKET_ID>(header.PacketId);
    const auto size = type == PACKET_ID::VOLLEYBALL_INPUT ? sizeof(VOLLEYBALL_INPUT_PACKET)
                                                         : sizeof(VOLLEYBALL_READY_PACKET);
    if (header.Type != 0 || header.PacketLength != size) return;
    VOLLEYBALL_INPUT_PACKET packet{};
    memcpy(&packet, data, header.PacketLength);
    if (packet.Version != volley::Version || packet.MatchId[36] != 0) return;

    const std::string id(packet.MatchId, 36);
    const auto it = matches_.find(id);
    if (it == matches_.end()) return;
    auto& match = it->second;
    const auto user = users_.GetUserByConnIdx(client);
    if (!match.game || match.room < 0 ||
        user->GetCurrentRoom() != match.room || user->GetDomainState() != User::DOMAIN_STATE::ROOM) return;
    // The socket and its login session determine the side, never the request.
    for (int side = 0; side < ROOM_CAPACITY; ++side) {
        const auto& slot = match.players[side];
        if (slot.client != client || slot.session != user->GetLoginRequestId()) continue;
        if (type == PACKET_ID::REMATCH_REQUEST) {
            RequestRematch(id, match, side);
            return;
        }
        if (!match.winner.empty()) return;
        if (type == PACKET_ID::VOLLEYBALL_READY) match.game->Ready(side);
        else match.game->Input(side, packet.Sequence, packet.Horizontal, packet.Forward, packet.Actions);
        return;
    }
}

void PacketManager::RequestRematch(const std::string& id, Match& match, int side)
{
    // Only the two original sessions may vote, once each, on this finished match.
    if (match.winner.empty() || std::chrono::steady_clock::now() >= match.rematchUntil) return;
    const auto bit = static_cast<UINT8>(1u << side);
    if (match.rematchMask & bit) return;
    match.rematchMask |= bit;
    if (match.rematchMask != 3) {
        auto packet = MakePacket<REMATCH_STATUS_PACKET>(PACKET_ID::REMATCH_STATUS);
        packet.Version = volley::Version;
        id.copy(packet.MatchId, sizeof(packet.MatchId) - 1);
        packet.ReadyMask = match.rematchMask;
        for (const auto& player : match.players)
            SendPacketFunc(player.client, sizeof(packet), reinterpret_cast<char*>(&packet));
        return;
    }

    // The room and seats stay the same. A new GUID isolates inputs and Redis writes.
    auto room = rooms_.GetRoomByNumber(match.room);
    if (!room || !StartMatch(*room, true)) {
        LeaveMatch(match.room);
        return;
    }
    match.room = -1;
    if (match.saved) matches_.erase(id);
}

void PacketManager::SendVolleyballState(const std::string& id, const Match& match)
{
    auto packet = MakePacket<VOLLEYBALL_STATE_PACKET>(PACKET_ID::VOLLEYBALL_STATE);
    packet.Version = volley::Version;
    id.copy(packet.MatchId, sizeof(packet.MatchId) - 1);
    packet.State = match.game->Snapshot();
    for (const auto& player : match.players)
        SendPacketFunc(player.client, sizeof(packet), reinterpret_cast<char*>(&packet));
}

void PacketManager::TickVolleyball()
{
    for (auto it = matches_.begin(); it != matches_.end();) {
        auto& [id, match] = *it++; // LeaveMatch can erase the current match.
        if (!match.game || match.room < 0) continue;
        if (!match.winner.empty()) {
            if (std::chrono::steady_clock::now() >= match.rematchUntil) LeaveMatch(match.room);
            continue;
        }
        const bool publish = match.game->Advance();
        if (match.game->ReadyTimedOut()) {
            LeaveMatch(match.room);
            continue;
        }
        if (!publish) continue;
        SendVolleyballState(id, match);
        const auto& state = match.game->Snapshot();
        if (state.phase == volley::Phase::Finished) {
            const int winner = state.sets[0] > state.sets[1] ? 0 : 1;
            match.rematchUntil = std::chrono::steady_clock::now() + std::chrono::seconds(60);
            printf("Final %s: %u - %u, winner %s\n", id.c_str(),
                   state.sets[0], state.sets[1], match.players[winner].id.c_str());
            SaveMatch(id, match.players[winner].id);
        }
    }
}

void PacketManager::ReturnToPlaza(Match& match, int disconnected)
{
    if (!match.fromPlaza || match.room < 0) return;
    for (const auto& slot : match.players) {
        if (static_cast<int>(slot.client) == disconnected) continue;
        auto user = users_.GetUserByConnIdx(slot.client);
        if (user->GetLoginRequestId() != slot.session) continue;
        if (user->GetCurrentRoom() == match.room) rooms_.LeaveUser(match.room, user);
        EnterPlaza(slot.client);
    }
    // A late Redis response must never move a player out of a newer match.
    match.room = -1;
}

void PacketManager::LeaveMatch(int room, int leavingClient, bool disconnected)
{
    for (auto it = matches_.begin(); it != matches_.end(); ++it) {
        auto& match = it->second;
        if (match.room != room) continue;
        if (match.fromPlaza && match.winner.empty()) {
            auto packet = MakePacket<MATCH_CANCELLED_PACKET>(PACKET_ID::MATCH_CANCELLED);
            it->first.copy(packet.MatchId, sizeof(packet.MatchId) - 1);
            for (const auto& slot : match.players) {
                const bool self = static_cast<int>(slot.client) == leavingClient;
                if ((self && disconnected) || users_.GetUserByConnIdx(slot.client)->GetLoginRequestId() != slot.session)
                    continue;
                packet.Reason = leavingClient < 0 ? CancelReason::ReadyTimeout :
                    (self ? CancelReason::Left : CancelReason::OpponentLeft);
                SendPacketFunc(slot.client, sizeof(packet), reinterpret_cast<char*>(&packet));
            }
        }
        ReturnToPlaza(match, disconnected ? leavingClient : -1);
        if (match.winner.empty() || match.saved) matches_.erase(it);
        else match.room = -1; // Retain the confirmed result for saving or retry.
        return;
    }
}

void PacketManager::SaveMatch(const std::string& id, const std::string& winner)
{
    auto it = matches_.find(id);
    if (it == matches_.end()) {
        fprintf(stderr, "Unknown or closed match: %s\n", id.c_str());
        return;
    }
    auto& match = it->second;
    // The console can retry a failed save, but cannot decide a live game.
    if (match.game && match.game->Snapshot().phase != volley::Phase::Finished) {
        fprintf(stderr, "Match still in progress: %s\n", id.c_str());
        return;
    }
    const auto& left = match.players[0].id;
    const auto& right = match.players[1].id;
    if ((winner != left && winner != right) || (!match.winner.empty() && match.winner != winner)) {
        fprintf(stderr, "Invalid winner for match %s\n", id.c_str());
        return;
    }
    if (match.saving || match.saved) return;
    match.winner = winner;
    match.saving = true;
    RedisTask task;
    task.kind = RedisTaskID::FinishMatch;
    task.matchId = id;
    task.userId = winner;
    task.loserId = winner == left ? right : left;
    redis_.PushTask(std::move(task));
}

void PacketManager::ProcessRedisResult(const RedisTask& task)
{
    if (task.kind == RedisTaskID::FinishMatch) {
        auto it = matches_.find(task.matchId);
        if (it == matches_.end()) return;
        auto packet = MakePacket<MATCH_RESULT_PACKET>(PACKET_ID::MATCH_RESULT);
        packet.Result = static_cast<UINT16>(task.result);
        task.matchId.copy(packet.MatchId, sizeof(packet.MatchId) - 1);
        task.userId.copy(packet.WinnerId, sizeof(packet.WinnerId) - 1);
        for (const auto& slot : it->second.players)
            if (users_.GetUserByConnIdx(slot.client)->GetLoginRequestId() == slot.session)
                SendPacketFunc(slot.client, sizeof(packet), reinterpret_cast<char*>(&packet));
        auto& match = it->second;
        match.saving = false;
        if (task.result == ERROR_CODE::NONE) {
            match.saved = true;
            // A completed court remains available until both vote, someone leaves or time expires.
            if (!match.game || match.room < 0) matches_.erase(it);
        } else {
            fprintf(stderr, "Save failed; retry: finish %s %s\n", task.matchId.c_str(), task.userId.c_str());
        }
        return;
    }

    auto user = users_.GetUserByConnIdx(task.clientIndex);
    if (task.session != user->GetLoginRequestId()) return;
    if (task.kind == RedisTaskID::Login || task.kind == RedisTaskID::Register) {
        auto packet = MakePacket<LOGIN_RESPONSE_PACKET>(task.kind == RedisTaskID::Register
            ? PACKET_ID::REGISTER_RESPONSE : PACKET_ID::LOGIN_RESPONSE);
        auto result = task.result;
        if (result == ERROR_CODE::NONE) result = users_.AddUser(task.userId.c_str(), task.clientIndex);
        if (result != ERROR_CODE::NONE) user->SetLoginRequestId(0);
        packet.Result = static_cast<UINT16>(result);
        SendPacketFunc(task.clientIndex, sizeof(packet), reinterpret_cast<char*>(&packet));
    } else {
        auto packet = MakePacket<MY_RECORD_RESPONSE_PACKET>(PACKET_ID::MY_RECORD_RESPONSE);
        packet.Result = static_cast<UINT16>(task.result);
        if (task.result == ERROR_CODE::NONE) { packet.Wins = task.wins; packet.Losses = task.losses; }
        SendPacketFunc(task.clientIndex, sizeof(packet), reinterpret_cast<char*>(&packet));
    }
}

void PacketManager::ProcessEnterRoom(UINT32 clientIndex_, UINT16 packetSize_, char* pPacket_)
{
	if (packetSize_ != sizeof(ROOM_ENTER_REQUEST_PACKET))
	{
		return;
	}

	auto pRoomEnterReqPacket = reinterpret_cast<ROOM_ENTER_REQUEST_PACKET*>(pPacket_);
	auto pReqUser = users_.GetUserByConnIdx(clientIndex_);

	if (!pReqUser || pReqUser == nullptr) 
	{
		return;
	}
				
	ROOM_ENTER_RESPONSE_PACKET roomEnterResPacket{};
	roomEnterResPacket.PacketId = (UINT16)PACKET_ID::ROOM_ENTER_RESPONSE;
	roomEnterResPacket.PacketLength = sizeof(ROOM_ENTER_RESPONSE_PACKET);
				
	roomEnterResPacket.Result = plaza_.Waiting(clientIndex_) || IsListedRoom(pRoomEnterReqPacket->RoomNumber)
        ? static_cast<INT16>(ERROR_CODE::ENTER_ROOM_INVALID_USER_STATUS)
        : rooms_.EnterUser(pRoomEnterReqPacket->RoomNumber, pReqUser);

	SendPacketFunc(clientIndex_, sizeof(ROOM_ENTER_RESPONSE_PACKET), (char*)&roomEnterResPacket);
    if (roomEnterResPacket.Result == 0) {
        plaza_.Leave(clientIndex_);
        StartMatch(*rooms_.GetRoomByNumber(pReqUser->GetCurrentRoom()), false);
    }
}


void PacketManager::ProcessLeaveRoom(UINT32 clientIndex_, UINT16 packetSize_, char* pPacket_)
{
	UNREFERENCED_PARAMETER(pPacket_);

	if (packetSize_ != sizeof(ROOM_LEAVE_REQUEST_PACKET))
	{
		return;
	}

	ROOM_LEAVE_RESPONSE_PACKET roomLeaveResPacket{};
	roomLeaveResPacket.PacketId = (UINT16)PACKET_ID::ROOM_LEAVE_RESPONSE;
	roomLeaveResPacket.PacketLength = sizeof(ROOM_LEAVE_RESPONSE_PACKET);

	auto reqUser = users_.GetUserByConnIdx(clientIndex_);
	auto roomNum = reqUser->GetCurrentRoom();
				
	roomLeaveResPacket.Result = rooms_.LeaveUser(roomNum, reqUser);
	SendPacketFunc(clientIndex_, sizeof(ROOM_LEAVE_RESPONSE_PACKET), (char*)&roomLeaveResPacket);
    if (roomLeaveResPacket.Result == 0) OnRoomLeave(roomNum, clientIndex_, false);
}


void PacketManager::ProcessChatMessage(UINT32 client, const PACKET_HEADER& header, const char* data)
{
    // Keep the channel explicit: a last plaza message can arrive after a match starts.
    const bool plazaChat = header.PacketId == static_cast<UINT16>(PACKET_ID::PLAZA_CHAT_REQUEST);
    auto response = MakePacket<ROOM_CHAT_RESPONSE_PACKET>(
        plazaChat ? PACKET_ID::PLAZA_CHAT_RESPONSE : PACKET_ID::ROOM_CHAT_RESPONSE);
    auto user = users_.GetUserByConnIdx(client);
    auto room = rooms_.GetRoomByNumber(user->GetCurrentRoom());
    const bool inRoom = room && user->GetDomainState() == User::DOMAIN_STATE::ROOM;
    const char* message = data + sizeof(PACKET_HEADER);
    if (plazaChat ? !plaza_.Contains(client) : !inRoom) {
        response.Result = static_cast<INT16>(ERROR_CODE::CHAT_ROOM_INVALID_ROOM_NUMBER);
    } else if (header.PacketLength != sizeof(ROOM_CHAT_REQUEST_PACKET) ||
               !IsValidText(message, strnlen_s(message, MAX_CHAT_MSG_SIZE + 1))) {
        response.Result = static_cast<INT16>(ERROR_CODE::CHAT_INVALID_MESSAGE);
    }
    SendPacketFunc(client, sizeof(response), reinterpret_cast<char*>(&response));
    if (response.Result != 0) return;

    const auto sender = user->GetUserId();
    if (plazaChat) {
        auto notification = MakePacket<ROOM_CHAT_NOTIFY_PACKET>(PACKET_ID::PLAZA_CHAT_NOTIFY);
        sender.copy(notification.UserID, MAX_USER_ID_LEN);
        memcpy(notification.Msg, message, strnlen_s(message, MAX_CHAT_MSG_SIZE));
        plaza_.Broadcast(SendPacketFunc, notification);
    } else {
        room->NotifyChat(client, sender.c_str(), message);
    }
}
