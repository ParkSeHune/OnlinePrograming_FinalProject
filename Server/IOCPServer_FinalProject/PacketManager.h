#pragma once
#include "RoomManager.h"
#include "Plaza.h"
#include "RedisManager.h"
#include <atomic>
#include <array>
#include <chrono>
#include <deque>
#include <map>
#include <optional>
#include <string_view>
#include <thread>
#include <unordered_map>

class PacketManager {
public:
    void Init(UINT32 maxClient);
    bool Run(UINT16 redisPort);
    void End();
    void ReceivePacketData(UINT32 client, UINT32 size, char* data);
    void PushSystemPacket(PacketInfo packet);
    // Trusted server-side entry point, callable from the game logic or the local console.
    void FinishMatch(std::string matchId, std::string winnerId);
    std::function<void(UINT32, UINT32, char*)> SendPacketFunc;

private:
    struct Event {
        enum class Kind { Connected, Disconnected, Bytes, Finish } kind;
        UINT32 client = 0;
        std::vector<char> bytes;
        std::string matchId, winner;
    };
    struct PlayerSlot { UINT32 client; UINT64 session; std::string id; };
    struct Match {
        int room;
        bool fromPlaza;
        std::array<PlayerSlot, ROOM_CAPACITY> players;
        std::string winner;
        bool saving = false, saved = false;
        UINT8 rematchMask = 0;
        std::chrono::steady_clock::time_point rematchUntil{};
        std::optional<volley::Game> game;
    };
    void Queue(Event event);
    void ProcessPacket();
    void ProcessEvent(const Event& event);
    void ProcessBytes(UINT32 client, const std::vector<char>& bytes);
    void ProcessAccount(UINT32 client, const PACKET_HEADER& header, const char* data);
    void ProcessEnterRoom(UINT32 client, UINT16 size, char* packet);
    void ProcessLeaveRoom(UINT32 client, UINT16 size, char* packet);
    void ProcessChatMessage(UINT32 client, const PACKET_HEADER& header, const char* data);
    void ReadRecord(UINT32 client);
    void ProcessRedisResult(const RedisTask& task);
    void EnterPlaza(UINT32 client);
    bool CanChooseRoom(UINT32 client);
    void SetWaiting(UINT32 client, bool waiting);
    struct Listing {
        Room* room;
        std::string title;
        bool locked;
        std::array<unsigned char, 16> salt{};
        std::array<unsigned char, 32> digest{};
        bool SetPassword(std::string_view password);
        bool Accepts(std::string_view password) const;
    };
    void CreateRoom(UINT32 client, const ROOM_CREATE_REQUEST_PACKET& request);
    void ListRooms(UINT32 client);
    void JoinListedRoom(UINT32 client, const LISTED_ROOM_JOIN_PACKET& request);
    bool FillRoom(Room& room, UINT32 guest);
    bool IsListedRoom(int number) const;
    void OnRoomLeave(int room, UINT32 client, bool disconnected);
    void PairWaitingPlayers();
    bool StartMatch(Room& room, bool fromPlaza);
    void ProcessVolleyball(UINT32 client, const PACKET_HEADER& header, const char* data);
    void RequestRematch(const std::string& id, Match& match, int side);
    void TickVolleyball();
    void SendVolleyballState(const std::string& id, const Match& match);
    void LeaveMatch(int room, int leavingClient = -1, bool disconnected = false);
    void ReturnToPlaza(Match& match, int disconnected = -1);
    void SaveMatch(const std::string& id, const std::string& winner);
    void ClearConnectionInfo(INT32 client);
    UserManager users_;
    RoomManager rooms_;
    Plaza plaza_;
    // Only one-person waiting rooms are listed. Reusing a room number creates a new ID.
    std::map<UINT32, Listing> openRooms_;
    UINT32 nextListingId_ = 0;
    RedisManager redis_;
    UINT64 nextSession_ = 0;
    std::unordered_map<std::string, Match> matches_;
    std::vector<std::vector<char>> buffers_;
    std::vector<bool> invalidStream_;
    std::atomic<bool> running_ = false;
    std::thread processThread_;
    std::mutex queueMutex_;
    std::deque<Event> events_;
};
