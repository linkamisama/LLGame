#pragma once

#include <cstdint>
#include <string>

#include "dispatcher.h"
#include "storage.h"
#include "tcp_server.h"

namespace net {

// 游戏逻辑层: 不碰 socket, 只处理命令并调用 server 回包/广播。
// 真正拆分进程时, 这里的 handler 改成投递到逻辑服队列即可, 代码无需重写。
class GameLogic {
public:
    GameLogic(TcpServer& server, IStorage& storage);

    void register_handlers(Dispatcher& dispatcher);
    void on_disconnect(Session& session);

private:
    void handle_login(Session& session, const std::string& body);
    void handle_chat(Session& session, const std::string& body);
    void handle_move(Session& session, const std::string& body);
    void handle_ping(Session& session, const std::string& body);

    void broadcast_player_list();

    TcpServer& server_;
    IStorage& storage_;
};

}  // namespace net
