#include "PacketManager.h"
#include <objbase.h>
#include <cstdio>
#include <cstring>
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
}

void PacketManager::Init(UINT32 maxClient)
{
    users_.Init(maxClient);
    rooms_.SendPacketFunc = SendPacketFunc;
    rooms_.Init(0, 10, 2);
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
        case PACKET_ID::LOGIN_REQUEST: ProcessLogin(client, header.PacketLength, data); break;
        case PACKET_ID::ROOM_ENTER_REQUEST: ProcessEnterRoom(client, header.PacketLength, data); break;
        case PACKET_ID::ROOM_LEAVE_REQUEST: ProcessLeaveRoom(client, header.PacketLength, data); break;
        case PACKET_ID::ROOM_CHAT_REQUEST: ProcessRoomChatMessage(client, header.PacketLength, data); break;
        case PACKET_ID::MY_RECORD_REQUEST:
            if (header.PacketLength == sizeof(header)) ReadRecord(client);
            break;
        }
        offset += header.PacketLength;
    }
    buffer.erase(buffer.begin(), buffer.begin()+offset);
}

void PacketManager::ClearConnectionInfo(INT32 client)
{
    auto user = users_.GetUserByConnIdx(client);
    if (user->GetDomainState() == User::DOMAIN_STATE::ROOM) {
        CancelRoomMatch(user->GetCurrentRoom());
        rooms_.LeaveUser(user->GetCurrentRoom(), user);
    }
    if (user->GetDomainState() != User::DOMAIN_STATE::NONE) users_.DeleteUserInfo(user);
    else user->Clear();
}

void PacketManager::ProcessLogin(UINT32 client, UINT16 size, char* data)
{
    if (size != sizeof(LOGIN_REQUEST_PACKET)) return;
    auto& req = *reinterpret_cast<LOGIN_REQUEST_PACKET*>(data);
    auto result = MakePacket<LOGIN_RESPONSE_PACKET>(PACKET_ID::LOGIN_RESPONSE);
    auto user = users_.GetUserByConnIdx(client);
    if (!memchr(req.UserID, 0, sizeof(req.UserID)) || !req.UserID[0] ||
        !memchr(req.UserPW, 0, sizeof(req.UserPW))) {
        result.Result = static_cast<UINT16>(ERROR_CODE::LOGIN_USER_INVALID_PW);
    } else if (user->GetLoginRequestId() || users_.FindUserIndexByID(req.UserID) >= 0) {
        result.Result = static_cast<UINT16>(ERROR_CODE::LOGIN_USER_ALREADY);
    } else {
        RedisTask task;
        task.kind = RedisTaskID::Login;
        task.session = ++nextSession_;
        task.clientIndex = client;
        task.userId = req.UserID;
        task.password = req.UserPW;
        user->SetLoginRequestId(task.session);
        redis_.PushTask(std::move(task));
        return;
    }
    SendPacketFunc(client, sizeof(result), reinterpret_cast<char*>(&result));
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

void PacketManager::StartMatch(Room& room)
{
    if (room.GetCurrentUserCount() != 2) return;
    GUID guid;
    if (FAILED(CoCreateGuid(&guid))) return;
    wchar_t text[39]{};
    StringFromGUID2(guid, text, 39);
    std::string id(36, 0);
    for (size_t i = 0; i < id.size(); ++i) id[i] = static_cast<char>(text[i+1]);
    Match match{room.GetRoomNumber()};
    size_t index = 0;
    for (auto user : room.Players())
        match.players[index++] = {static_cast<UINT32>(user->GetNetConnIdx()), user->GetLoginRequestId(), user->GetUserId()};
    matches_.emplace(id, match);
    auto packet = MakePacket<MATCH_STARTED_PACKET>(PACKET_ID::MATCH_STARTED);
    id.copy(packet.MatchId, sizeof(packet.MatchId) - 1);
    for (const auto& player : match.players)
        SendPacketFunc(player.client, sizeof(packet), reinterpret_cast<char*>(&packet));
    printf("Match %s: %s vs %s\n", id.c_str(), match.players[0].id.c_str(), match.players[1].id.c_str());
}

void PacketManager::CancelRoomMatch(int room)
{
    // A confirmed finish can still be committing after a player leaves.
    std::erase_if(matches_, [room](const auto& entry) {
        return entry.second.room == room && entry.second.winner.empty();
    });
}

void PacketManager::SaveMatch(const std::string& id, const std::string& winner)
{
    auto it = matches_.find(id);
    if (it == matches_.end()) {
        fprintf(stderr, "Unknown or closed match: %s\n", id.c_str());
        return;
    }
    auto& match = it->second;
    const auto& left = match.players[0].id;
    const auto& right = match.players[1].id;
    if ((winner != left && winner != right) || (!match.winner.empty() && match.winner != winner)) {
        fprintf(stderr, "Invalid winner for match %s\n", id.c_str());
        return;
    }
    if (match.saving) return;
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
        if (task.result == ERROR_CODE::NONE) {
            matches_.erase(it);
        } else {
            it->second.saving = false;
            fprintf(stderr, "Save failed; retry: finish %s %s\n", task.matchId.c_str(), task.userId.c_str());
        }
        return;
    }

    auto user = users_.GetUserByConnIdx(task.clientIndex);
    if (task.session != user->GetLoginRequestId()) return;
    if (task.kind == RedisTaskID::Login) {
        auto packet = MakePacket<LOGIN_RESPONSE_PACKET>(PACKET_ID::LOGIN_RESPONSE);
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
				
	roomEnterResPacket.Result = rooms_.EnterUser(pRoomEnterReqPacket->RoomNumber, pReqUser);

	SendPacketFunc(clientIndex_, sizeof(ROOM_ENTER_RESPONSE_PACKET), (char*)&roomEnterResPacket);
	if (roomEnterResPacket.Result == 0) StartMatch(*rooms_.GetRoomByNumber(pReqUser->GetCurrentRoom()));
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
				
	if (reqUser->GetDomainState() == User::DOMAIN_STATE::ROOM) CancelRoomMatch(roomNum);
	roomLeaveResPacket.Result = rooms_.LeaveUser(roomNum, reqUser);
	SendPacketFunc(clientIndex_, sizeof(ROOM_LEAVE_RESPONSE_PACKET), (char*)&roomLeaveResPacket);
}


void PacketManager::ProcessRoomChatMessage(UINT32 clientIndex_, UINT16 packetSize_, char* pPacket_)
{
	if (packetSize_ != sizeof(ROOM_CHAT_REQUEST_PACKET)) return;

	auto pRoomChatReqPacketet = reinterpret_cast<ROOM_CHAT_REQUEST_PACKET*>(pPacket_);
		
	if (!memchr(pRoomChatReqPacketet->Message, 0, sizeof(pRoomChatReqPacketet->Message))) return;
	ROOM_CHAT_RESPONSE_PACKET roomChatResPacket{};
	roomChatResPacket.PacketId = (UINT16)PACKET_ID::ROOM_CHAT_RESPONSE;
	roomChatResPacket.PacketLength = sizeof(ROOM_CHAT_RESPONSE_PACKET);
	roomChatResPacket.Result = (INT16)ERROR_CODE::NONE;

	auto reqUser = users_.GetUserByConnIdx(clientIndex_);
	auto roomNum = reqUser->GetCurrentRoom();
				
	auto pRoom = rooms_.GetRoomByNumber(roomNum);
	if (pRoom == nullptr)
	{
		roomChatResPacket.Result = (INT16)ERROR_CODE::CHAT_ROOM_INVALID_ROOM_NUMBER;
		SendPacketFunc(clientIndex_, sizeof(ROOM_CHAT_RESPONSE_PACKET), (char*)&roomChatResPacket);
		return;
	}
		
	SendPacketFunc(clientIndex_, sizeof(ROOM_CHAT_RESPONSE_PACKET), (char*)&roomChatResPacket);

	pRoom->NotifyChat(clientIndex_, reqUser->GetUserId().c_str(), pRoomChatReqPacketet->Message);		
}		   

