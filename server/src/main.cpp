#include <cstdlib>
#include <iostream>
#include <string>

#include "account_store.h"
#include "dispatcher.h"
#include "game_logic.h"
#include "profile_store.h"
#include "server_limits.h"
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

    // 第二参数可选：账号存盘路径，默认 accounts.txt（相对于启动目录）
    const std::string account_file =
        argc > 2 ? argv[2] : "accounts.txt";
    // 第三参数可选：玩家档案（金币 / 鱼背包）存盘路径
    const std::string profile_file =
        argc > 3 ? argv[3] : "profiles.txt";

    net::AccountStore accounts(account_file);
    if (!accounts.load()) {
        std::cerr << "failed to load account store: " << account_file
                  << std::endl;
        return 1;
    }
    std::cout << "account store loaded: " << accounts.size()
              << " account(s) from " << account_file << std::endl;

    net::ProfileStore profiles(profile_file);
    if (!profiles.load()) {
        std::cerr << "failed to load profile store: " << profile_file
                  << std::endl;
        return 1;
    }
    std::cout << "profile store loaded: " << profiles.size()
              << " profile(s) from " << profile_file << std::endl;

    const net::Limits limits = net::Limits::from_env();

    net::Dispatcher dispatcher;
    net::TcpServer server(port, dispatcher, limits);
    net::MemoryStorage storage;
    net::GameLogic logic(server, storage, accounts, profiles);

    logic.register_handlers(dispatcher);
    server.on_close([&logic](net::Session& s) { logic.on_disconnect(s); });

    if (!server.init()) {
        return 1;
    }
    std::cout << "game server ready. press Ctrl+C to stop." << std::endl;
    server.run();
    return 0;
}
