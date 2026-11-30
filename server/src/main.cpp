#include <cstdlib>
#include <iostream>
#include <string>

#include "dispatcher.h"
#include "game_logic.h"
#include "storage.h"
#include "tcp_server.h"

int main(int argc, char* argv[]) {
    std::uint16_t port = 9000;
    if (argc > 1) {
        const int p = std::atoi(argv[1]);
        if (p <= 0 || p > 65535) {
            std::cerr << "invalid port: " << argv[1] << std::endl;
            return 1;
        }
        port = static_cast<std::uint16_t>(p);
    }

    net::Dispatcher dispatcher;
    net::TcpServer server(port, dispatcher);
    net::MemoryStorage storage;
    net::GameLogic logic(server, storage);

    logic.register_handlers(dispatcher);
    server.on_close([&logic](net::Session& s) { logic.on_disconnect(s); });

    if (!server.init()) {
        return 1;
    }
    std::cout << "game server ready. press Ctrl+C to stop." << std::endl;
    server.run();
    return 0;
}
