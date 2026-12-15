#include "ChatServer.h"
#include <charconv>
#include <iostream>
#include <sstream>

bool ParsePort(const char* text, UINT16& port)
{
    const char* end = text + strlen(text);
    auto parsed = std::from_chars(text, end, port);
    return parsed.ec == std::errc() && parsed.ptr == end && port != 0;
}

int main(int argc, char** argv)
{
    UINT16 gamePort = 11021, redisPort = 6379;
    if (argc > 3 || (argc > 1 && !ParsePort(argv[1], gamePort)) ||
        (argc > 2 && !ParsePort(argv[2], redisPort))) {
        std::cerr << "Usage: IOCPServer_FinalProject [game-port] [redis-port]\n";
        return 2;
    }
    ChatServer server;
    if (!server.Init(4) || !server.BindandListen(gamePort) || !server.Run(MAX_PLAZA_PLAYERS, redisPort))
        return 1;

    std::cout << "Commands: finish <match-id> <winner-id>, quit\n" << std::flush;
    for (std::string line; std::getline(std::cin, line); ) {
        if (line == "quit") break;
        std::istringstream input(line);
        std::string command, matchId, winnerId;
        if (input >> command >> matchId && command == "finish" && std::getline(input >> std::ws, winnerId)
            && !winnerId.empty())
            server.FinishMatch(matchId, winnerId);
        else
            std::cerr << "Expected: finish <match-id> <winner-id> or quit\n";
    }
    server.End();
}
