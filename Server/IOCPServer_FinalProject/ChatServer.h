#pragma once

#include "./ServerNetwork/IOCPServer.h"
#include "PacketManager.h"
#include "Packet.h"

#include <vector>
#include <deque>
#include <memory>
#include <thread>
#include <mutex>



class ChatServer : public IOCPServer
{
public:
	ChatServer() = default;
	virtual ~ChatServer() = default;
	

	virtual void OnConnect(const UINT32 clientIndex_) override 
	{
		printf("[OnConnect] 클라이언트: Index(%d)\n", clientIndex_);

		PacketInfo packet{ clientIndex_, (UINT16)PACKET_ID::SYS_USER_CONNECT, 0 };
		m_pPacketManager->PushSystemPacket(packet);
	}

	virtual void OnClose(const UINT32 clientIndex_) override 
	{
		printf("[OnClose] 클라이언트: Index(%d)\n", clientIndex_);

		PacketInfo packet{ clientIndex_, (UINT16)PACKET_ID::SYS_USER_DISCONNECT, 0 };
		m_pPacketManager->PushSystemPacket(packet);
	}

	virtual void OnReceive(const UINT32 clientIndex_, const UINT32 size_, char* pData_) override  
	{
		printf("[OnReceive] 클라이언트: Index(%d), dataSize(%d)\n", clientIndex_, size_);

		m_pPacketManager->ReceivePacketData(clientIndex_, size_, pData_);
	}

	bool Run(const UINT32 maxClient, UINT16 redisPort)
	{
		auto sendPacketFunc = [&](UINT32 clientIndex_, UINT16 packetSize, char* pSendPacket)
		{
			if (!stopping_) SendMsg(clientIndex_, packetSize, pSendPacket);
		};

		m_pPacketManager = std::make_unique<PacketManager>();
		m_pPacketManager->SendPacketFunc = sendPacketFunc;
		m_pPacketManager->Init(maxClient);		
		if (!m_pPacketManager->Run(redisPort)) return false;
		
		return StartServer(maxClient);
	}

	void FinishMatch(const std::string& matchId, const std::string& winnerId)
    {
        m_pPacketManager->FinishMatch(matchId, winnerId);
    }

    void End()
	{
		stopping_ = true;
        DestroyThread();
        m_pPacketManager->End();
	}


private:	
	std::atomic<bool> stopping_ = false;
    std::unique_ptr<PacketManager> m_pPacketManager;
};