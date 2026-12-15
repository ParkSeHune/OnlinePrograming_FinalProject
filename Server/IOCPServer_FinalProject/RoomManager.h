#pragma once
#include "Room.h"

class RoomManager
{
public:
	RoomManager() = default;
	~RoomManager() { for (auto room : mRoomList) delete room; }

	void Init(const INT32 beginRoomNumber_, const INT32 maxRoomCount_, const INT32 maxRoomUserCount_)
	{
		mBeginRoomNumber = beginRoomNumber_;
		mMaxRoomCount = maxRoomCount_;
		mEndRoomNumber = beginRoomNumber_ + maxRoomCount_;

		mRoomList = std::vector<Room*>(maxRoomCount_);

		for (auto i = 0; i < maxRoomCount_; i++)
		{
			mRoomList[i] = new Room();
			mRoomList[i]->SendPacketFunc = SendPacketFunc;
			mRoomList[i]->Init((i+ beginRoomNumber_), maxRoomUserCount_);
		}
	}

	UINT GetMaxRoomCount() { return mMaxRoomCount; }

    Room* FindEmptyRoom()
    {
        for (auto room : mRoomList)
            if (room->GetCurrentUserCount() == 0) return room;
        return nullptr;
    }
		
	UINT16 EnterUser(INT32 roomNumber_, User* user_)
	{
		auto pRoom = GetRoomByNumber(roomNumber_);
		if (pRoom == nullptr)
		{
			return (UINT16)ERROR_CODE::ROOM_INVALID_INDEX;
		}


		return pRoom->EnterUser(user_);
	}
	
	// 유저가 방을 나갈 때 호출
	INT16 LeaveUser(INT32 roomNumber_, User* user_)
	{
		auto pRoom = GetRoomByNumber(roomNumber_);
		if (user_->GetDomainState() != User::DOMAIN_STATE::ROOM ||
			pRoom == nullptr || !pRoom->LeaveUser(user_))
		{
			return (INT16)ERROR_CODE::LEAVE_ROOM_INVALID_ROOM_INDEX;
		}
			
		return (INT16)ERROR_CODE::NONE;
	}

	Room* GetRoomByNumber(INT32 number_) 
	{ 
		if (number_ < mBeginRoomNumber || number_ >= mEndRoomNumber)
		{
			return nullptr;
		}

		auto index = (number_ - mBeginRoomNumber);
		return mRoomList[index]; 
	} 

		
	std::function<void(UINT32, UINT16, char*)> SendPacketFunc;
		

private:
	std::vector<Room*> mRoomList;
	INT32 mBeginRoomNumber = 0;
	INT32 mEndRoomNumber = 0;
	INT32 mMaxRoomCount = 0;
};
