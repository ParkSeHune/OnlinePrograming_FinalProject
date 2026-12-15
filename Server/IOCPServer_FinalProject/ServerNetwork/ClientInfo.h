#pragma once

#include "Define.h"
#include <stdio.h>
#include <mutex>
#include <queue>
#include <vector>
#include <memory>
#include <atomic>


//클라이언트 정보를 담기위한 구조체
class stClientInfo
{
public:
	stClientInfo()
	{
		ZeroMemory(&mRecvOverlappedEx, sizeof(stOverlappedEx));
		mSocket = INVALID_SOCKET;
	}

	void Init(const UINT32 index, HANDLE iocpHandle_)
	{
		mIndex = index;
		mIOCPHandle = iocpHandle_;
	}

	UINT32 GetIndex() { return mIndex; }

	bool IsConnectd() { return mIsConnect == 1; }
	
	SOCKET GetSock() { return mSocket; }

	UINT64 GetLatestClosedTimeSec() { return mLatestClosedTimeSec; }

	char* RecvBuffer() { return mRecvBuf; }


	bool OnConnect(HANDLE iocpHandle_, SOCKET socket_)
	{
		mSocket = socket_;
		mIsConnect = 1;
		
		Clear();

		//I/O Completion Port객체와 소켓을 연결시킨다.
		if (BindIOCompletionPort(iocpHandle_) == false)
		{
			return false;
		}

		return true;
	}

	void Close(bool bIsForce = false)
	{
        std::lock_guard lock(mSendLock);
        if (!IsConnectd()) return;
        // The IOCP completion still owns the active buffer after closesocket.
        activeSend_ = nullptr;
        pending_ = {};
		struct linger stLinger = { 0, 0 };	// SO_DONTLINGER로 설정

	// bIsForce가 true이면 SO_LINGER, timeout = 0으로 설정하여 강제 종료 시킨다. 주의 : 데이터 손실이 있을수 있음 
		if (true == bIsForce)
		{
			stLinger.l_onoff = 1;
		}

		//socketClose소켓의 데이터 송수신을 모두 중단 시킨다.
		shutdown(mSocket, SD_BOTH);

		//소켓 옵션을 설정한다.
		setsockopt(mSocket, SOL_SOCKET, SO_LINGER, (char*)&stLinger, sizeof(stLinger));
				
		mLatestClosedTimeSec = std::chrono::duration_cast<std::chrono::seconds>(std::chrono::steady_clock::now().time_since_epoch()).count();
		//소켓 연결을 종료 시킨다.
		closesocket(mSocket);		
		mSocket = INVALID_SOCKET;
        mIsConnect = 0;
	}

	void Clear()
	{		
	}

	bool PostAccept(SOCKET listenSock_, const UINT64 curTimeSec_)
	{
		printf_s("PostAccept. client Index: %d\n", GetIndex());

		mLatestClosedTimeSec = UINT32_MAX;

		mSocket = WSASocket(AF_INET, SOCK_STREAM, IPPROTO_IP,
			NULL, 0, WSA_FLAG_OVERLAPPED);
		if (INVALID_SOCKET == mSocket)
		{
			printf_s("client Socket WSASocket Error : %d\n", GetLastError());
			return false;
		}

		ZeroMemory(&mAcceptContext, sizeof(stOverlappedEx));
		
		DWORD bytes = 0;
		DWORD flags = 0;
		mAcceptContext.m_wsaBuf.len = 0;
		mAcceptContext.m_wsaBuf.buf = nullptr;
		mAcceptContext.m_eOperation = IOOperation::ACCEPT;
		mAcceptContext.SessionIndex = mIndex;

		if (FALSE == AcceptEx(listenSock_, mSocket, mAcceptBuf, 0,
			sizeof(SOCKADDR_IN) + 16, sizeof(SOCKADDR_IN) + 16, &bytes, (LPWSAOVERLAPPED) & (mAcceptContext)))
		{
			if (WSAGetLastError() != WSA_IO_PENDING)
			{
				printf_s("AcceptEx Error : %d\n", GetLastError());
				return false;
			}
		}

		return true;
	}

	bool AcceptCompletion(SOCKET listener)
	{
		printf_s("AcceptCompletion : SessionIndex(%d)\n", mIndex);

		if (OnConnect(mIOCPHandle, mSocket) == false)
		{
			return false;
		}

        int noDelay = 1;
        if (setsockopt(mSocket, SOL_SOCKET, SO_UPDATE_ACCEPT_CONTEXT,
                reinterpret_cast<const char*>(&listener), sizeof(listener)) != 0 ||
            setsockopt(mSocket, IPPROTO_TCP, TCP_NODELAY,
                reinterpret_cast<const char*>(&noDelay), sizeof(noDelay)) != 0) return false;

		//AcceptEx 는 접속한 주소를 mAcceptBuf 에 써 두므로 GetAcceptExSockaddrs 로 꺼낸다.
		SOCKADDR* pLocalAddr = nullptr;
		SOCKADDR* pRemoteAddr = nullptr;
		int localLen = 0;
		int remoteLen = 0;
		GetAcceptExSockaddrs(mAcceptBuf, 0, sizeof(SOCKADDR_IN) + 16, sizeof(SOCKADDR_IN) + 16,
			&pLocalAddr, &localLen, &pRemoteAddr, &remoteLen);

		char clientIP[32] = { 0, };
		inet_ntop(AF_INET, &(((SOCKADDR_IN*)pRemoteAddr)->sin_addr), clientIP, 32 - 1);
		printf("클라이언트 접속 : IP(%s) SOCKET(%d)\n", clientIP, (int)mSocket);
		
		return true;
	}

	bool BindIOCompletionPort(HANDLE iocpHandle_)
	{
		//socket과 pClientInfo를 CompletionPort객체와 연결시킨다.
		auto hIOCP = CreateIoCompletionPort((HANDLE)GetSock()
			, iocpHandle_
			, (ULONG_PTR)(this), 0);

		if (!hIOCP)
		{
			printf("[에러] CreateIoCompletionPort()함수 실패: %d\n", GetLastError());
			return false;
		}

		return true;
	}

	bool BindRecv()
	{
		DWORD dwFlag = 0;
		DWORD dwRecvNumBytes = 0;

		//Overlapped I/O을 위해 각 정보를 셋팅해 준다.
		mRecvOverlappedEx.m_wsaBuf.len = MAX_SOCK_RECVBUF;
		mRecvOverlappedEx.m_wsaBuf.buf = mRecvBuf;
		mRecvOverlappedEx.m_eOperation = IOOperation::RECV;

		int nRet = WSARecv(mSocket,
			&(mRecvOverlappedEx.m_wsaBuf),
			1,
			&dwRecvNumBytes,
			&dwFlag,
			(LPWSAOVERLAPPED) & (mRecvOverlappedEx),
			NULL);

		//socket_error이면 client socket이 끊어진걸로 처리한다.
		if (nRet == SOCKET_ERROR && (WSAGetLastError() != ERROR_IO_PENDING))
		{
			printf("[에러] WSARecv()함수 실패 : %d\n", WSAGetLastError());
			return false;
		}

		return true;
	}

    bool SendMsg(UINT32 size, char* data)
    {
        std::lock_guard lock(mSendLock);
        if (!IsConnectd()) return false;
        if (pending_.size() >= 128) {
            // A stalled peer must not retain an unlimited history of positions.
            shutdown(mSocket, SD_BOTH);
            return false;
        }
        pending_.emplace(data, data + size);
        if (!activeSend_) StartSend();
        return true;
    }

    void SendCompleted(stOverlappedEx* operation, DWORD transferred)
    {
        std::unique_ptr<SendBuffer> completed(static_cast<SendBuffer*>(operation));
        std::lock_guard lock(mSendLock);
        if (completed.get() != activeSend_) return;
        activeSend_ = nullptr;
        if (!transferred) {
            shutdown(mSocket, SD_BOTH);
            return;
        }
        if (transferred < completed->m_wsaBuf.len) {
            completed->m_wsaBuf.buf += transferred;
            completed->m_wsaBuf.len -= transferred;
            Submit(completed.release());
        } else if (!pending_.empty()) {
            StartSend();
        }
    }

private:
    struct SendBuffer : stOverlappedEx {
        std::vector<char> bytes;
    };

    void StartSend()
    {
        auto next = new SendBuffer{};
        next->bytes = std::move(pending_.front());
        pending_.pop();
        next->m_eOperation = IOOperation::SEND;
        next->m_wsaBuf = {static_cast<ULONG>(next->bytes.size()), next->bytes.data()};
        Submit(next);
    }

    void Submit(SendBuffer* next)
    {
        next->m_wsaOverlapped = {};
        activeSend_ = next;
        if (WSASend(mSocket, &next->m_wsaBuf, 1, nullptr, 0, &next->m_wsaOverlapped, nullptr)
                == SOCKET_ERROR && WSAGetLastError() != WSA_IO_PENDING) {
            delete activeSend_;
            activeSend_ = nullptr;
            shutdown(mSocket, SD_BOTH);
        }
    }

	INT32 mIndex = 0;
	HANDLE mIOCPHandle = INVALID_HANDLE_VALUE;

	std::atomic<INT64> mIsConnect = 0;
	std::atomic<UINT64> mLatestClosedTimeSec = 0;

	SOCKET			mSocket;			//Cliet와 연결되는 소켓

	stOverlappedEx	mAcceptContext;
	char mAcceptBuf[64];

	stOverlappedEx	mRecvOverlappedEx;	//RECV Overlapped I/O작업을 위한 변수	
	char			mRecvBuf[MAX_SOCK_RECVBUF]; //데이터 버퍼

	std::mutex mSendLock;
    std::queue<std::vector<char>> pending_;
    SendBuffer* activeSend_ = nullptr;

	
};