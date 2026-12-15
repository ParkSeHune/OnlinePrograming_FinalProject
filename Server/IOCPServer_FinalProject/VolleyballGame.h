#pragma once
#include <cstddef>
#include <cstdint>
#include <random>

namespace volley {
constexpr std::uint8_t Version = 2;
constexpr int TickRate = 60;
constexpr int StateRate = 20;
constexpr int PointsPerSet = 3, SetsToWin = 2;
static_assert(TickRate % StateRate == 0);

enum class Phase : std::uint8_t { Waiting, Countdown, Rally, PointPause, Finished };
enum class Hit : std::uint8_t { None, Bump, Spike };
enum Action : std::uint8_t { Jump = 1, Spike = 2 };

struct Vec3 {
    float x, y, z;
    Vec3 operator+(Vec3 b) const { return {x+b.x, y+b.y, z+b.z}; }
    Vec3 operator-(Vec3 b) const { return {x-b.x, y-b.y, z-b.z}; }
    Vec3 operator*(float k) const { return {x*k, y*k, z*k}; }
    float Dot(Vec3 b) const { return x*b.x + y*b.y + z*b.z; }
};

// Bytes 38..103 of the Unity v2 state body (VolleyballProtocol.TryReadState).
#pragma pack(push, 1)
struct State {
    std::uint32_t tick;
    Phase phase;
    std::uint16_t remainingMs;
    std::uint8_t score[2], serverSide;
    std::uint16_t rally, hitNumber;
    Hit hit;
    std::uint8_t hitterSide;
    Vec3 players[2], ball, velocity;
    std::uint8_t sets[2];
};
#pragma pack(pop)
static_assert(sizeof(Vec3) == 12 && sizeof(State) == 66 && offsetof(State, sets) == 64);
static_assert(offsetof(State, remainingMs) == 5 && offsetof(State, rally) == 10);
static_assert(offsetof(State, players) == 16 && offsetof(State, velocity) == 52);

// One instance per match. Only the IOCP server's game thread mutates it.
class Game {
public:
    explicit Game(std::uint32_t seed);
    const State& Snapshot() const { return state_; }
    void Ready(int side);
    void Input(int side, std::uint32_t sequence, int horizontal, int forward, std::uint8_t actions);
    bool Advance(); // true if this tick needs a snapshot
    bool ReadyTimedOut() const;

private:
    struct Player {
        bool ready = false;
        std::uint32_t sequence = 0;
        int horizontal = 0, forward = 0;
        std::uint8_t actions = 0;
        int inputTicks = 0, spikeTicks = 0, cooldown = 0;
        float verticalSpeed = 0;
    };
    void ResetPositions();
    void BeginRally();
    void Move(int side);
    void StepBall();
    void CollideNet(Vec3 previous);
    void CollidePlayer(int side);
    void LaunchHit(int side, Hit hit);

    alignas(4) State state_{};
    Player players_[2];
    int phaseTicks_ = 0;
    std::minstd_rand random_;
};
} // namespace volley
