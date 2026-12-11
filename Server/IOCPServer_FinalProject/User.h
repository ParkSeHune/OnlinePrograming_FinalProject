#pragma once
#include <string>

#include "Packet.h"

class User
{

public:
	enum class DOMAIN_STATE 
	{
		NONE = 0,
		LOGIN = 1,
		ROOM = 2
	};

	User() = default;
	~User() = default;

	void Init(const INT32 index)
	{
		mIndex = index;
	}

	void Clear()
	{
		mRoomIndex = -1;
		mUserID = "";
		mIsConfirm = false;
		mCurDomainState = DOMAIN_STATE::NONE;
		mLoginRequestId = 0;

	}

	int SetLogin(const char* userID_)
	{
		mCurDomainState = DOMAIN_STATE::LOGIN;
		mUserID = userID_;

		return 0;
	}
	
	void EnterRoom(INT32 roomIndex_)
	{
		mRoomIndex = roomIndex_;
		mCurDomainState = DOMAIN_STATE::ROOM;
	}
	
	// 유저가 방을 나갈 때 호출
	void LeaveRoom()
	{
		mRoomIndex = -1;
		mCurDomainState = DOMAIN_STATE::LOGIN;
	}

	UINT64 GetLoginRequestId() const { return mLoginRequestId; }

	void SetLoginRequestId(UINT64 requestId_) { mLoginRequestId = requestId_; }

	INT32 GetCurrentRoom() 
	{
		return mRoomIndex;
	}

	INT32 GetNetConnIdx() 
	{
		return mIndex;
	}

	std::string GetUserId() const
	{
		return  mUserID;
	}

	DOMAIN_STATE GetDomainState() 
	{
		return mCurDomainState;
	}
	
private:
	INT32 mIndex = -1;

	INT32 mRoomIndex = -1;

	std::string mUserID;
	bool mIsConfirm = false;
	std::string mAuthToken;
	
	DOMAIN_STATE mCurDomainState = DOMAIN_STATE::NONE;		
	UINT64 mLoginRequestId = 0;

};

