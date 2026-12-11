#pragma once
#include "RedisTaskDefine.h"
#include <condition_variable>
#include <deque>
#include <memory>
#include <mutex>
#include <thread>

struct redisContext;
class RedisManager
{
public:
    bool Run(UINT16 port);
    void End();
    void PushTask(RedisTask task);
    bool TakeResponseTask(RedisTask& response);
private:
    bool Connect();
    void ProcessTasks();
    void Execute(RedisTask& task);

    UINT16 port_ = 6379;
    redisContext* connection_ = nullptr;  // Only the Redis worker uses this after startup.
    std::thread worker_;
    std::mutex mutex_;
    std::condition_variable ready_;
    bool stopping_ = false;
    std::deque<RedisTask> requests_, responses_;
};
