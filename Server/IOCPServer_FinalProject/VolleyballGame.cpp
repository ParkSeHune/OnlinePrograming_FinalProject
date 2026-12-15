#include "VolleyballGame.h"
#include <algorithm>
#include <cmath>
#include <numbers>

namespace volley {
namespace {
// Keep these constants in sync with VolleyballCourt and VolleyballPractice in Unity.
constexpr float HalfLength = 8.f, HalfWidth = 4.5f;
constexpr float NetHeight = 1.65f, NetHalfThickness = .075f;
constexpr float BallRadius = .26f, PlayerRadius = .43f;
constexpr float Gravity = 12.5f, RunSpeed = 5.8f, JumpSpeed = 6.2f;
constexpr float Step = 1.f / TickRate;
constexpr int Substeps = 3;
constexpr int CountdownTicks = 120, PointPauseTicks = 75, SetPauseTicks = 150;
constexpr int InputTimeout = TickRate / 4;
constexpr int ReadyTimeout = 15 * TickRate;

float Forward(int side) { return side == 0 ? 1.f : -1.f; }

void ReflectWall(float& coordinate, float& speed, float halfExtent)
{
    const float limit = halfExtent - BallRadius;
    if (std::abs(coordinate) <= limit) return;
    coordinate = std::copysign(limit, coordinate);
    speed = -std::copysign(speed, coordinate) * .84f;
}
}

Game::Game(std::uint32_t seed) : random_(seed)
{
    ResetPositions();
}

void Game::Ready(int side)
{
    if (state_.phase == Phase::Waiting) players_[side].ready = true;
}

bool Game::ReadyTimedOut() const
{
    return state_.phase == Phase::Waiting && state_.tick >= ReadyTimeout;
}

void Game::Input(int side, std::uint32_t sequence, int horizontal, int forward, std::uint8_t actions)
{
    if (state_.phase != Phase::Countdown && state_.phase != Phase::Rally) return;
    auto& player = players_[side];
    if (horizontal < -1 || horizontal > 1 || forward < -1 || forward > 1 ||
        (actions & ~(Jump | Spike)) != 0 || sequence <= player.sequence) return;
    player.sequence = sequence;
    player.horizontal = horizontal;
    player.forward = forward;
    // Several input messages can arrive in one TCP receive. Preserve button edges.
    player.actions |= actions;
    player.inputTicks = InputTimeout;
}

void Game::ResetPositions()
{
    for (int side = 0; side < 2; ++side) {
        state_.players[side] = {-4.1f * Forward(side), 0, 0};
        auto& p = players_[side];
        p.verticalSpeed = 0;
        p.horizontal = p.forward = p.spikeTicks = p.cooldown = p.inputTicks = 0;
        p.actions = 0; // Keep sequence numbers across rallies.
    }
    state_.velocity = {};
    state_.ball = state_.players[state_.serverSide] + Vec3{0, 2.45f, 0};
}

void Game::BeginRally()
{
    if (state_.score[0] == PointsPerSet || state_.score[1] == PointsPerSet)
        state_.score[0] = state_.score[1] = 0;
    ++state_.rally;
    state_.phase = Phase::Countdown;
    state_.hit = Hit::None;
    phaseTicks_ = CountdownTicks;
    ResetPositions();
}

bool Game::Advance()
{
    const auto phase = state_.phase;
    if (phase == Phase::Finished) return false;
    const auto hits = state_.hitNumber;
    ++state_.tick;
    switch (phase) {
    case Phase::Waiting:
        if (!players_[0].ready || !players_[1].ready) return false;
        BeginRally();
        break;
    case Phase::Countdown:
        Move(0);
        Move(1);
        if (--phaseTicks_ == 0) {
            state_.phase = Phase::Rally;
            state_.velocity = {Forward(state_.serverSide) * 6.5f, 4.7f, 0};
        }
        break;
    case Phase::Rally:
        Move(0);
        Move(1);
        for (int i = 0; i < Substeps && state_.phase == Phase::Rally; ++i) StepBall();
        break;
    case Phase::PointPause:
        if (--phaseTicks_ == 0) BeginRally();
        break;
    case Phase::Finished:
        break;
    }
    state_.remainingMs = static_cast<std::uint16_t>((phaseTicks_ * 1000 + TickRate - 1) / TickRate);
    return state_.phase != phase || hits != state_.hitNumber || state_.tick % (TickRate / StateRate) == 0;
}

void Game::Move(int side)
{
    auto& p = players_[side];
    auto& foot = state_.players[side];
    if (p.inputTicks > 0) --p.inputTicks;
    else p.horizontal = p.forward = 0;

    // Both cameras look towards the net; their right vectors point in opposite Z directions.
    const float sign = Forward(side);
    const float distance = RunSpeed * Step * (p.horizontal && p.forward ? .70710678f : 1.f);
    foot.x += sign * p.forward * distance;
    foot.z -= sign * p.horizontal * distance;
    foot.x = -sign * std::clamp(-sign * foot.x, NetHalfThickness + PlayerRadius, HalfLength - PlayerRadius);
    foot.z = std::clamp(foot.z, PlayerRadius - HalfWidth, HalfWidth - PlayerRadius);
    if (foot.y == 0 && (p.actions & Jump)) p.verticalSpeed = JumpSpeed;
    p.verticalSpeed -= Gravity * Step;
    foot.y += p.verticalSpeed * Step;
    if (foot.y <= 0) foot.y = p.verticalSpeed = 0;

    if (p.cooldown > 0) --p.cooldown;
    if (p.spikeTicks > 0) --p.spikeTicks;
    if (state_.phase == Phase::Rally && !p.cooldown && (p.actions & Spike)) p.spikeTicks = 10;
    p.actions = 0;
}

void Game::StepBall()
{
    constexpr float dt = Step / Substeps;
    auto& ball = state_.ball;
    auto& v = state_.velocity;
    const auto previous = ball;
    v.y -= Gravity * dt;
    ball = ball + v * dt;
    ReflectWall(ball.x, v.x, HalfLength);
    ReflectWall(ball.z, v.z, HalfWidth);
    CollideNet(previous);
    CollidePlayer(ball.x <= 0 ? 0 : 1);

    if (ball.y > BallRadius) return;
    ball.y = BallRadius;
    v = {};
    // As in practice mode, the player who conceded serves next.
    state_.serverSide = ball.x <= 0 ? 0 : 1;
    const int scorer = 1 - state_.serverSide;
    const bool setWon = ++state_.score[scorer] == PointsPerSet;
    const bool finished = setWon && ++state_.sets[scorer] == SetsToWin;
    state_.phase = finished ? Phase::Finished : Phase::PointPause;
    // Keep the deciding point visible until the next set begins.
    phaseTicks_ = finished ? 0 : (setWon ? SetPauseTicks : PointPauseTicks);
}

void Game::CollideNet(Vec3 previous)
{
    auto& ball = state_.ball;
    if (std::abs(ball.x) >= NetHalfThickness + BallRadius || ball.y >= NetHeight + BallRadius) return;
    Vec3 closest{std::clamp(ball.x, -NetHalfThickness, NetHalfThickness),
                 std::clamp(ball.y, 0.f, NetHeight), ball.z};
    const auto offset = ball - closest;
    const float squared = offset.Dot(offset);
    if (squared >= BallRadius * BallRadius) return;
    Vec3 normal{};
    if (squared > 1e-10f) normal = offset * (1.f / std::sqrt(squared));
    else if (previous.y > NetHeight) {
        closest.y = NetHeight;
        normal.y = 1;
    } else {
        normal.x = previous.x < 0 ? -1.f : 1.f;
        closest.x = normal.x * NetHalfThickness;
    }
    ball = closest + normal * (BallRadius + .002f);
    auto& v = state_.velocity;
    const float approach = v.Dot(normal);
    if (approach < 0) v = (v - normal * (2 * approach)) * .76f;
}

void Game::CollidePlayer(int side)
{
    const auto& player = players_[side];
    if (player.cooldown > 0) return;
    auto& ball = state_.ball;
    const auto foot = state_.players[side];
    const auto reach = ball - (foot + Vec3{Forward(side) * .22f, 1.46f, 0});
    if (player.spikeTicks > 0 && reach.Dot(reach) <= .92f * .92f) {
        LaunchHit(side, Hit::Spike);
        return;
    }

    const Vec3 closest{foot.x, std::clamp(ball.y, foot.y + .43f, foot.y + 1.25f), foot.z};
    const auto offset = ball - closest;
    const float squared = offset.Dot(offset);
    constexpr float radius = BallRadius + PlayerRadius;
    if (squared >= radius * radius) return;
    const auto normal = squared > .00001f ? offset * (1.f / std::sqrt(squared)) : Vec3{Forward(side), 0, 0};
    ball = closest + normal * (radius + .005f);
    if (state_.velocity.Dot(normal) < 0) LaunchHit(side, Hit::Bump);
}

void Game::LaunchHit(int side, Hit hit)
{
    const float yaw = std::uniform_real_distribution<float>(-15.f, 15.f)(random_) * std::numbers::pi_v<float> / 180.f;
    const bool spike = hit == Hit::Spike;
    const float speed = Forward(side) * (spike ? 14.4f : 8.8f);
    state_.velocity = {speed * std::cos(yaw), spike ? 4.7f : 6.4f, -speed * std::sin(yaw)};
    state_.ball.y = std::max(state_.ball.y, BallRadius + .002f);
    players_[side].spikeTicks = 0;
    players_[side].cooldown = spike ? 12 : 8;
    ++state_.hitNumber;
    state_.hit = hit;
    state_.hitterSide = static_cast<std::uint8_t>(side);
}
} // namespace volley
