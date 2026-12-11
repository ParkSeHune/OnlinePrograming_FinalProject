#include <winsock2.h>
#include "RedisManager.h"
#include <hiredis.h>
#include <charconv>
#include <cstdio>
#include <vector>

namespace
{
using Reply = std::unique_ptr<redisReply, decltype(&freeReplyObject)>;

Reply Command(redisContext* connection, const std::vector<std::string>& arguments)
{
    std::vector<const char*> data;
    std::vector<size_t> sizes;
    for (const auto& argument : arguments) {
        data.push_back(argument.data());
        sizes.push_back(argument.size());
    }
    return Reply(static_cast<redisReply*>(redisCommandArgv(connection,
        static_cast<int>(data.size()), data.data(), sizes.data())), freeReplyObject);
}

// Validate both counters before the first write. A Lua runtime error does not undo prior writes.
constexpr char finishScript[] = R"lua(
local signature = ARGV[1] .. string.char(0) .. ARGV[2]
local existing = redis.call('GET', KEYS[1])
if existing then
    if existing == signature then return 0 else return -1 end
end
local function check(key, field)
    local value = redis.call('HGET', key, field)
    if not value then return true end
    if value ~= '0' and not string.match(value, '^[1-9]%d*$') then return false end
    return tonumber(value) < 4294967295
end
if not check(KEYS[2], 'wins') or not check(KEYS[3], 'losses') then return -2 end
redis.call('HINCRBY', KEYS[2], 'wins', 1)
redis.call('HINCRBY', KEYS[3], 'losses', 1)
redis.call('SET', KEYS[1], signature)
return 1
)lua";

bool ReadCount(const redisReply& item, UINT32& count)
{
    if (item.type == REDIS_REPLY_NIL) { count = 0; return true; }
    if (item.type != REDIS_REPLY_STRING) return false;
    const auto end = item.str + item.len;
    const auto parsed = std::from_chars(item.str, end, count);
    return parsed.ec == std::errc() && parsed.ptr == end;
}
}

bool RedisManager::Connect()
{
    if (connection_) redisFree(connection_);
    timeval timeout{2, 0};
    connection_ = redisConnectWithTimeout("127.0.0.1", port_, timeout);
    return connection_ && !connection_->err && redisSetTimeout(connection_, timeout) == REDIS_OK;
}

bool RedisManager::Run(UINT16 port)
{
    port_ = port;
    if (!Connect()) {
        if (connection_) redisFree(connection_);
        connection_ = nullptr;
        fprintf(stderr, "Redis connection failed on port %u\n", port_);
        return false;
    }
    worker_ = std::thread(&RedisManager::ProcessTasks, this);
    return true;
}

void RedisManager::End()
{
    { std::lock_guard lock(mutex_); stopping_ = true; }
    ready_.notify_one();
    if (worker_.joinable()) worker_.join();
    if (connection_) redisFree(connection_);
    connection_ = nullptr;
}

void RedisManager::PushTask(RedisTask task)
{
    { std::lock_guard lock(mutex_); requests_.push_back(std::move(task)); }
    ready_.notify_one();
}

bool RedisManager::TakeResponseTask(RedisTask& response)
{
    std::lock_guard lock(mutex_);
    if (responses_.empty()) return false;
    response = std::move(responses_.front());
    responses_.pop_front();
    return true;
}

void RedisManager::ProcessTasks()
{
    for (;;) {
        RedisTask task;
        {
            std::unique_lock lock(mutex_);
            ready_.wait(lock, [&] { return stopping_ || !requests_.empty(); });
            if (requests_.empty()) return;
            task = std::move(requests_.front());
            requests_.pop_front();
        }
        Execute(task);
        task.password.clear();
        std::lock_guard lock(mutex_);
        responses_.push_back(std::move(task));
    }
}

void RedisManager::Execute(RedisTask& task)
{
    std::vector<std::string> args;
    switch (task.kind) {
    case RedisTaskID::Login: args = {"GET", task.userId}; break;
    case RedisTaskID::ReadRecord: args = {"HMGET", "volley:stats:" + task.userId, "wins", "losses"}; break;
    case RedisTaskID::FinishMatch:
        args = {"EVAL", finishScript, "3", "volley:match:" + task.matchId,
                "volley:stats:" + task.userId, "volley:stats:" + task.loserId, task.userId, task.loserId};
        break;
    }

    for (int attempt = 0; attempt < 2; ++attempt) {
        if ((!connection_ || connection_->err) && !Connect()) continue;
        auto reply = Command(connection_, args);
        if (!reply) continue;
        if (reply->type == REDIS_REPLY_ERROR) {
            fprintf(stderr, "Redis error: %.*s\n", static_cast<int>(reply->len), reply->str);
            return;
        }
        switch (task.kind) {
        case RedisTaskID::Login:
            task.result = reply->type == REDIS_REPLY_STRING &&
                task.password == std::string_view(reply->str, reply->len)
                ? ERROR_CODE::NONE : ERROR_CODE::LOGIN_USER_INVALID_PW;
            break;
        case RedisTaskID::ReadRecord:
            if (reply->type == REDIS_REPLY_ARRAY && reply->elements == 2 &&
                ReadCount(*reply->element[0], task.wins) && ReadCount(*reply->element[1], task.losses))
                task.result = ERROR_CODE::NONE;
            break;
        case RedisTaskID::FinishMatch:
            if (reply->type == REDIS_REPLY_INTEGER && (reply->integer == 0 || reply->integer == 1))
                task.result = ERROR_CODE::NONE;
            break;
        }
        return;
    }
}
