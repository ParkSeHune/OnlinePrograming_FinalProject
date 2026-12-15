#pragma once
#include "Packet.h"
#include "ErrorCode.h"
#include <string>

enum class RedisTaskID { Login, Register, ReadRecord, FinishMatch };

struct RedisTask
{
    RedisTaskID kind = RedisTaskID::Login;
    UINT32 clientIndex = 0;
    UINT64 session = 0;
    std::string userId;
    std::string password;
    std::string matchId;
    std::string loserId;
    ERROR_CODE result = ERROR_CODE::RECORD_STORAGE_ERROR;
    UINT32 wins = 0;
    UINT32 losses = 0;
};
