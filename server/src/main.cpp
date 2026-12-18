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

int main(int argc, char* argv[]) try {
    std::uint16_t port = 9000;
    const bool check = argc == 2 && std::string(argv[1]) == "--check-db";
    if (argc > 2) {
        std::cerr << "Usage: game_server [port|--check-db]" << std::endl;
        return 1;
    }
    if (!check && argc > 1) {
        const int p = std::atoi(argv[1]);
        if (p <= 0 || p > 65535) {
            std::cerr << "invalid port: " << argv[1] << std::endl;
            return 1;
        }
        port = static_cast<std::uint16_t>(p);
    }

    net::Database db;
    net::AccountStore accounts(db);
    net::ProfileStore profiles(db);
    if (db.query("SELECT 1 FROM schema_migrations WHERE version=1").empty())
        throw net::DatabaseError("database migration required");
    if (check) {
        auto rows = db.query("SELECT uid FROM characters");
        for (const auto& row : rows) {
            net::Profile p;
            if (!profiles.get(static_cast<std::uint32_t>(std::stoul(row[0])), p, true))
                throw net::DatabaseError("character missing");
        }
        accounts.latest_release();
        std::cout << "PostgreSQL check OK, characters=" << rows.size() << std::endl;
        return 0;
    }
    std::cout << "PostgreSQL storage ready" << std::endl;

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
} catch (const std::exception& e) {
    std::cerr << "Server startup/runtime error: " << e.what() << std::endl;
    return 1;
}
