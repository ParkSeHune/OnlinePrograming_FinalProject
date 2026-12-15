#pragma once

#include "Packet.h"
#include <algorithm>
#include <chrono>
#include <deque>
#include <functional>
#include <map>
#include <string>

// Owned exclusively by the game logic thread. A session leaves before its index is reused.
class Plaza {
    using Clock = std::chrono::steady_clock;
    struct Avatar {
        PLAZA_PLAYER state{};
        int dx = 0;
        int dy = 0;
        Clock::time_point expires{};
    };

public:
    bool Contains(UINT32 client) const { return players_.contains(client); }

    bool Enter(UINT32 client, const std::string& id)
    {
        if (Contains(client)) return true;
        if (players_.size() >= MAX_PLAZA_PLAYERS) return false;
        // Fill the nearest unoccupied spawn point first.
        for (int i = 0; i < MAX_PLAZA_PLAYERS; ++i) {
            const int x = (i % 2 ? 1 : -1) * (60 + (i / 2 % 5) * 90);
            const int y = i < 10 ? 0 : 100;
            if (std::any_of(players_.begin(), players_.end(), [=](const auto& entry) {
                return entry.second.state.X == x && entry.second.state.Y == y;
            })) continue;
            auto& state = players_[client].state;
            id.copy(state.UserId, MAX_USER_ID_LEN);
            state.X = static_cast<INT16>(x);
            state.Y = static_cast<INT16>(y);
            dirty_ = true;
            return true;
        }
        return false;
    }

    void Leave(UINT32 client)
    {
        if (players_.erase(client)) {
            std::erase(waiting_, client);
            dirty_ = true;
        }
    }

    void Input(UINT32 client, const PLAZA_INPUT_PACKET& input)
    {
        auto it = players_.find(client);
        if (it == players_.end() || input.Horizontal < -1 || input.Horizontal > 1 ||
            input.Vertical < -1 || input.Vertical > 1) return;
        it->second.dx = input.Horizontal;
        it->second.dy = input.Vertical;
        it->second.expires = Clock::now() + std::chrono::milliseconds(350);
    }

    bool Waiting(UINT32 client) const
    {
        auto it = players_.find(client);
        return it != players_.end() && it->second.state.Queued;
    }

    void SetWaiting(UINT32 client, bool waiting)
    {
        if (!Contains(client) || Waiting(client) == waiting) return;
        if (waiting) waiting_.push_back(client);
        else std::erase(waiting_, client);
        players_.at(client).state.Queued = waiting;
        dirty_ = true;
    }

    bool FirstWaiting(UINT32& client) const
    {
        if (waiting_.empty()) return false;
        client = waiting_.front();
        return true;
    }

    bool NextPair(UINT32& first, UINT32& second) const
    {
        if (waiting_.size() < 2) return false;
        first = waiting_[0];
        second = waiting_[1];
        return true;
    }

    void Broadcast(const std::function<void(UINT32, UINT32, char*)>& send, PACKET_HEADER& packet) const
    {
        for (const auto& [client, player] : players_)
            send(client, packet.PacketLength, reinterpret_cast<char*>(&packet));
    }

    void Tick(const std::function<void(UINT32, UINT32, char*)>& send)
    {
        const auto now = Clock::now();
        if (now < nextTick_) return;
        // Anchor the next step to the scheduled time so Windows wake-up delays don't accumulate.
        constexpr auto interval = std::chrono::milliseconds(50);
        nextTick_ += interval;
        if (nextTick_ <= now) nextTick_ = now + interval;
        for (auto& [client, player] : players_) {
            if (now >= player.expires) continue;
            auto& pos = player.state;
            const int step = player.dx && player.dy ? 7 : 10;
            const int x = std::clamp(pos.X + player.dx * step, -480, 480);
            const int y = std::clamp(pos.Y + player.dy * step, -200, 200);
            if (pos.X == x && pos.Y == y) continue;
            pos.X = static_cast<INT16>(x);
            pos.Y = static_cast<INT16>(y);
            dirty_ = true;
        }
        if (!dirty_) return;
        dirty_ = false;
        PLAZA_SNAPSHOT_PACKET snapshot{};
        snapshot.PacketId = static_cast<UINT16>(PACKET_ID::PLAZA_SNAPSHOT);
        for (const auto& [client, player] : players_)
            snapshot.Players[snapshot.Count++] = player.state;
        snapshot.PacketLength = static_cast<UINT16>(sizeof(PACKET_HEADER) + 1 + snapshot.Count * sizeof(PLAZA_PLAYER));
        Broadcast(send, snapshot);
    }

private:
    std::map<UINT32, Avatar> players_;
    std::deque<UINT32> waiting_;
    Clock::time_point nextTick_ = Clock::now();
    bool dirty_ = false;
};
