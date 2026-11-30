#pragma once

#include <cstdint>
#include <string>

#include "account_store.h"
#include "dispatcher.h"
#include "storage.h"
#include "tcp_server.h"

namespace net {

// 游戏逻辑层: 不碰 socket, 只处理命令并调用 server 回包/广播。
// 真正拆分进程时, 这里的 handler 改成投递到逻辑服队列即可, 代码无需重写。
class GameLogic {
public:
    GameLogic(TcpServer& server, IStorage& storage, AccountStore& accounts);

    void register_handlers(Dispatcher& dispatcher);
    void on_disconnect(Session& session);

private:
    void handle_login(Session& session, const std::string& body);
    void handle_register(Session& session, const std::string& body);
    void handle_account_login(Session& session, const std::string& body);
    void handle_chat(Session& session, const std::string& body);
    void handle_move(Session& session, const std::string& body);
    void handle_ping(Session& session, const std::string& body);

    // 解析 "用户名|密码"，分隔符前为用户名，其后全部为密码（密码禁含 |）
    static bool split_credentials(const std::string& body, std::string& user,
                                  std::string& pass);
    // 账号/游客登录成功后的公共处理：置状态 + 广播上线
    void complete_login(Session& session, const std::string& name,
                        std::uint32_t uid);
    void broadcast_player_list();

    TcpServer& server_;
    IStorage& storage_;
    AccountStore& accounts_;
};

}  // namespace net
