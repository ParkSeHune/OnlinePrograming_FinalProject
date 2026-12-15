#pragma once

#include <windows.h>
#include "VolleyballGame.h"

struct PacketInfo
{
	UINT32 ClientIndex = 0;
	UINT16 PacketId = 0;
	UINT16 DataSize = 0;
	char* pDataPtr = nullptr;
};


enum class  PACKET_ID : UINT16
{
	//SYSTEM
	SYS_USER_CONNECT = 11,
	SYS_USER_DISCONNECT = 12,
	SYS_END = 30,

	//DB
	DB_END = 199,

	//Client
	LOGIN_REQUEST = 201,
	LOGIN_RESPONSE = 202,
    REGISTER_REQUEST = 203,
    REGISTER_RESPONSE = 204,

	ROOM_ENTER_REQUEST = 206,
	ROOM_ENTER_RESPONSE = 207,

	ROOM_LEAVE_REQUEST = 215,
	ROOM_LEAVE_RESPONSE = 216,

	ROOM_CHAT_REQUEST = 221,
	ROOM_CHAT_RESPONSE = 222,
	ROOM_CHAT_NOTIFY = 223,
    PLAZA_CHAT_REQUEST = 224,
    PLAZA_CHAT_RESPONSE = 225,
    PLAZA_CHAT_NOTIFY = 226,
    MY_RECORD_REQUEST = 230,
    MY_RECORD_RESPONSE = 231,
    MATCH_STARTED = 232,
    MATCH_RESULT = 233,
    PLAZA_ENTER_REQUEST = 240,
    PLAZA_ENTER_RESPONSE = 241,
    PLAZA_INPUT = 242,
    PLAZA_SNAPSHOT = 243,
    QUEUE_JOIN = 244,
    QUEUE_CANCEL = 245,
    QUEUE_STATE = 246,
    MATCH_ASSIGNMENT = 247,
    MATCH_CANCELLED = 248,
    ROOM_CREATE_REQUEST = 250,
    ROOM_CREATE_RESPONSE = 251,
    ROOM_LIST_REQUEST = 252,
    ROOM_LIST_RESPONSE = 253,
    LISTED_ROOM_JOIN = 254,
    LISTED_ROOM_REJECTED = 255,
    VOLLEYBALL_READY = 260,
    VOLLEYBALL_INPUT = 261,
    VOLLEYBALL_STATE = 262,
    REMATCH_REQUEST = 263,
    REMATCH_STATUS = 264,
};


#pragma pack(push,1)
struct PACKET_HEADER
{
	UINT16 PacketLength;
	UINT16 PacketId;
	UINT8 Type; //압축여부 암호화여부 등 속성을 알아내는 값
};

const UINT32 PACKET_HEADER_LENGTH = sizeof(PACKET_HEADER);

//- 로그인 요청
const int MAX_USER_ID_LEN = 32;
const int MAX_USER_PW_LEN = 32;

struct LOGIN_REQUEST_PACKET : public PACKET_HEADER
{
	char UserID[MAX_USER_ID_LEN + 1];
	char UserPW[MAX_USER_PW_LEN + 1];
};
// Registration uses the same wire layout. Success also authenticates the session.
using REGISTER_REQUEST_PACKET = LOGIN_REQUEST_PACKET;
const size_t LOGIN_REQUEST_PACKET_SZIE = sizeof(LOGIN_REQUEST_PACKET);


struct LOGIN_RESPONSE_PACKET : public PACKET_HEADER
{
	UINT16 Result;
};



using REGISTER_RESPONSE_PACKET = LOGIN_RESPONSE_PACKET;
static_assert(sizeof(REGISTER_REQUEST_PACKET) == 71 && sizeof(REGISTER_RESPONSE_PACKET) == 7);

//- 룸에 들어가기 요청
//const int MAX_ROOM_TITLE_SIZE = 32;
struct ROOM_ENTER_REQUEST_PACKET : public PACKET_HEADER
{
	INT32 RoomNumber;
};

struct ROOM_ENTER_RESPONSE_PACKET : public PACKET_HEADER
{
	INT16 Result;
	//char RivalUserID[MAX_USER_ID_LEN + 1] = { 0, };
};


//- 룸 나가기 요청
struct ROOM_LEAVE_REQUEST_PACKET : public PACKET_HEADER
{
};

struct ROOM_LEAVE_RESPONSE_PACKET : public PACKET_HEADER
{
	INT16 Result;
};



// 룸 채팅
const int MAX_CHAT_MSG_SIZE = 256;
struct ROOM_CHAT_REQUEST_PACKET : public PACKET_HEADER
{
	char Message[MAX_CHAT_MSG_SIZE + 1] = { 0, };
};

struct ROOM_CHAT_RESPONSE_PACKET : public PACKET_HEADER
{
	INT16 Result;
};

struct ROOM_CHAT_NOTIFY_PACKET : public PACKET_HEADER
{
	char UserID[MAX_USER_ID_LEN + 1] = { 0, };
	char Msg[MAX_CHAT_MSG_SIZE + 1] = { 0, };
};
struct MY_RECORD_RESPONSE_PACKET : PACKET_HEADER
{
    UINT16 Result;
    UINT32 Wins;
    UINT32 Losses;
};

struct MATCH_STARTED_PACKET : PACKET_HEADER
{
    char MatchId[37];
};

struct MATCH_RESULT_PACKET : PACKET_HEADER
{
    UINT16 Result;
    char MatchId[37];
    char WinnerId[MAX_USER_ID_LEN + 1];
};

struct PLAZA_ENTER_RESPONSE_PACKET : PACKET_HEADER
{
    UINT16 Result;
};

struct PLAZA_INPUT_PACKET : PACKET_HEADER
{
    INT8 Horizontal;
    INT8 Vertical;
};

struct PLAZA_PLAYER
{
    char UserId[MAX_USER_ID_LEN + 1];
    INT16 X;
    INT16 Y;
    UINT8 Queued;
};

// Only the first Count players are transmitted.
constexpr int MAX_PLAZA_PLAYERS = 20;
constexpr int ROOM_CAPACITY = 2;
constexpr int MAX_MATCH_ROOMS = MAX_PLAZA_PLAYERS / ROOM_CAPACITY;
struct PLAZA_SNAPSHOT_PACKET : PACKET_HEADER
{
    UINT8 Count;
    PLAZA_PLAYER Players[MAX_PLAZA_PLAYERS];
};

struct QUEUE_STATE_PACKET : PACKET_HEADER
{
    UINT16 Result;
    UINT8 Queued;
};

struct MATCH_ASSIGNMENT_PACKET : PACKET_HEADER
{
    INT32 RoomNumber;
    UINT8 Side;
    char OpponentId[MAX_USER_ID_LEN + 1];
};

constexpr int MAX_ROOM_TITLE_BYTES = 60;
constexpr int MAX_ROOM_PASSWORD_BYTES = 32;

struct ROOM_CREATE_REQUEST_PACKET : PACKET_HEADER
{
    UINT8 Locked;
    char Title[MAX_ROOM_TITLE_BYTES + 1];
    char Password[MAX_ROOM_PASSWORD_BYTES + 1];
};

struct ROOM_CREATE_RESPONSE_PACKET : PACKET_HEADER
{
    UINT16 Result;
    INT32 RoomNumber;
};

struct ROOM_LISTING_INFO
{
    UINT32 ListingId;
    INT32 RoomNumber;
    char HostId[MAX_USER_ID_LEN + 1];
    UINT8 Locked;
    char Title[MAX_ROOM_TITLE_BYTES + 1];
};

struct ROOM_LIST_RESPONSE_PACKET : PACKET_HEADER
{
    UINT16 Result;
    UINT8 Count;
    ROOM_LISTING_INFO Rooms[MAX_MATCH_ROOMS];
};

struct LISTED_ROOM_JOIN_PACKET : PACKET_HEADER
{
    UINT32 ListingId;
    char Password[MAX_ROOM_PASSWORD_BYTES + 1];
};

struct LISTED_ROOM_REJECTED_PACKET : PACKET_HEADER
{
    UINT16 Result;
};

enum class CancelReason : UINT8 { Left = 0, OpponentLeft = 1, ReadyTimeout = 2 };

struct MATCH_CANCELLED_PACKET : MATCH_STARTED_PACKET
{
    CancelReason Reason;
};

struct VOLLEYBALL_READY_PACKET : PACKET_HEADER
{
    UINT8 Version;
    char MatchId[37];
};

struct VOLLEYBALL_INPUT_PACKET : VOLLEYBALL_READY_PACKET
{
    UINT32 Sequence;
    INT8 Horizontal, Forward;
    UINT8 Actions;
};

struct VOLLEYBALL_STATE_PACKET : VOLLEYBALL_READY_PACKET
{
    volley::State State;
};

struct REMATCH_STATUS_PACKET : VOLLEYBALL_READY_PACKET
{
    UINT8 ReadyMask; // bit 0 = left, bit 1 = right
};
static_assert(sizeof(REMATCH_STATUS_PACKET) == 5 + 39);

static_assert(sizeof(VOLLEYBALL_READY_PACKET) == 5 + 38);
static_assert(sizeof(VOLLEYBALL_INPUT_PACKET) == 5 + 45);
static_assert(sizeof(VOLLEYBALL_STATE_PACKET) == 5 + 104);
static_assert(sizeof(ROOM_CHAT_REQUEST_PACKET) == 262);
static_assert(sizeof(ROOM_CHAT_RESPONSE_PACKET) == 7);
static_assert(sizeof(ROOM_CHAT_NOTIFY_PACKET) == 295);
static_assert(sizeof(MATCH_CANCELLED_PACKET) == 43);
static_assert(sizeof(ROOM_CREATE_REQUEST_PACKET) == 100);
static_assert(sizeof(ROOM_CREATE_RESPONSE_PACKET) == 11);
static_assert(sizeof(ROOM_LISTING_INFO) == 103);
static_assert(sizeof(ROOM_LIST_RESPONSE_PACKET) == 8 + MAX_MATCH_ROOMS * 103);
static_assert(sizeof(LISTED_ROOM_JOIN_PACKET) == 42);
static_assert(sizeof(LISTED_ROOM_REJECTED_PACKET) == 7);
static_assert(sizeof(PLAZA_PLAYER) == 38);
static_assert(sizeof(PLAZA_INPUT_PACKET) == 7);
static_assert(sizeof(PLAZA_SNAPSHOT_PACKET) == 6 + MAX_PLAZA_PLAYERS * 38);
static_assert(sizeof(QUEUE_STATE_PACKET) == 8);
static_assert(sizeof(MATCH_ASSIGNMENT_PACKET) == 43);
static_assert(sizeof(MY_RECORD_RESPONSE_PACKET) == 15);
static_assert(sizeof(MATCH_STARTED_PACKET) == 42);
static_assert(sizeof(MATCH_RESULT_PACKET) == 77);
#pragma pack(pop) //위에 설정된 패킹설정이 사라짐
