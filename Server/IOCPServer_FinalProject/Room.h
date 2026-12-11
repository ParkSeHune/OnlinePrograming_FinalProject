#pragma once
#include <algorithm>
#include <list>

#include "UserManager.h"
#include "Packet.h"

#include <functional>


class Room 
{
public:
	Room() = default;
	~Room() = default;

	const std::list<User*>& Players() const { return mUserList; }

	INT32 GetMaxUserCount() { return mMaxUserCount; }

	INT32 GetCurrentUserCount() { return mCurrentUserCount; }

	INT32 GetRoomNumber() { return mRoomNum; }

	
	void Init(const INT32 roomNum_, const INT32 maxUserCount_)
	{
		mRoomNum = roomNum_;
		mMaxUserCount = maxUserCount_;
	}

	// 유저가 방에 들어올 때 호출. 중복 입장 요청 거부, 방이 꽉 찬 경우 거부 
	UINT16 EnterUser(User* user_)
	{
		if (user_->GetDomainState() != User::DOMAIN_STATE::LOGIN)
		{
			return (UINT16)ERROR_CODE::ENTER_ROOM_INVALID_USER_STATUS;
		}

		if (mCurrentUserCount >= mMaxUserCount)
		{
			return (UINT16)ERROR_CODE::ENTER_ROOM_FULL_USER;
		}

		mUserList.push_back(user_);
		++mCurrentUserCount;

		user_->EnterRoom(mRoomNum);
		return (UINT16)ERROR_CODE::NONE;
	}
	
	// 유저가 방을 나갈 때 호출
	bool LeaveUser(User* leaveUser_)
	{
		auto iter = std::find(mUserList.begin(), mUserList.end(), leaveUser_);
		if (iter == mUserList.end())
		{
			return false;
		}

		mUserList.erase(iter);
		--mCurrentUserCount;
		leaveUser_->LeaveRoom();
		return true;
	}
						
	void NotifyChat(INT32 clientIndex_, const char* userID_, const char* msg_)
	{
		ROOM_CHAT_NOTIFY_PACKET roomChatNtfyPkt{};
		roomChatNtfyPkt.PacketId = (UINT16)PACKET_ID::ROOM_CHAT_NOTIFY;
		roomChatNtfyPkt.PacketLength = sizeof(roomChatNtfyPkt);

		// 원본은 CopyMemory 로 33 바이트를 통째로 복사해 짧은 ID 뒤에 쓰레기 바이트가 섞였다.
		// 문자열은 끝(\0)까지만 복사하고 나머지는 0 으로 둔다.
		strncpy_s(roomChatNtfyPkt.UserID, sizeof(roomChatNtfyPkt.UserID), userID_, _TRUNCATE);
		strncpy_s(roomChatNtfyPkt.Msg, sizeof(roomChatNtfyPkt.Msg), msg_, _TRUNCATE);
		SendToAllUser(sizeof(roomChatNtfyPkt), (char*)&roomChatNtfyPkt, clientIndex_, false);
	}
		
		
	std::function<void(UINT32, UINT32, char*)> SendPacketFunc;

private:
	void SendToAllUser(const UINT16 dataSize_, char* data_, const INT32 passUserIndex_, bool exceptMe)
	{
		for (auto pUser : mUserList)
		{
			if (pUser == nullptr) {
				continue;
			}

			if (exceptMe && pUser->GetNetConnIdx() == passUserIndex_) {
				continue;
			}

			SendPacketFunc((UINT32)pUser->GetNetConnIdx(), (UINT32)dataSize_, data_);
		}
	}


	INT32 mRoomNum = -1;

	std::list<User*> mUserList;
		
	INT32 mMaxUserCount = 0;

	UINT16 mCurrentUserCount = 0;
};
