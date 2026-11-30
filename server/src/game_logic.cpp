#include "game_logic.h"

#include <exception>
#include <sstream>
#include <utility>
#include <vector>

#include "packet.h"

namespace net {

GameLogic::GameLogic(TcpServer& server, IStorage& storage,
                     AccountStore& accounts)
    : server_(server), storage_(storage), accounts_(accounts) {}

void GameLogic::register_handlers(Dispatcher& d) {
    using namespace std::placeholders;
    d.on(C2S_LOGIN,
         std::bind(&GameLogic::handle_login, this, _1, _2));
    d.on(C2S_REGISTER,
         std::bind(&GameLogic::handle_register, this, _1, _2));
    d.on(C2S_ACCOUNT_LOGIN,
         std::bind(&GameLogic::handle_account_login, this, _1, _2));
    d.on(C2S_CHAT, std::bind(&GameLogic::handle_chat, this, _1, _2));
    d.on(C2S_MOVE, std::bind(&GameLogic::handle_move, this, _1, _2));
    d.on(C2S_PING, std::bind(&GameLogic::handle_ping, this, _1, _2));
}

bool GameLogic::split_credentials(const std::string& body, std::string& user,
                                  std::string& pass) {
    const std::size_t sep = body.find('|');
    if (sep == std::string::npos) {
        return false;
    }
    user = body.substr(0, sep);
    pass = body.substr(sep + 1);
    return true;
}

void GameLogic::complete_login(Session& session, const std::string& name,
                               std::uint32_t uid) {
    session.set_name(name);
    session.set_account_uid(uid);
    session.set_logged_in(true);

    Player p;
    p.id = session.id();
    p.name = name;
    storage_.save(p);

    server_.broadcast(S2C_NOTIFY, name + " joined", session.id());
    broadcast_player_list();
    log("logic", "login: " + name + " (uid=" + std::to_string(uid) + ")");
}

void GameLogic::handle_login(Session& session, const std::string& body) {
    // 游客登录（保留兼容）：body 即玩家名，不经过账号系统
    if (body.empty() || body.size() > 32) {
        server_.send_to(session.id(), S2C_LOGIN_RESP, "ERR|invalid name");
        return;
    }
    server_.send_to(session.id(), S2C_LOGIN_RESP,
                    "OK|" + std::to_string(session.id()));
    complete_login(session, body, 0);
}

void GameLogic::handle_register(Session& session, const std::string& body) {
    std::string user, pass;
    if (!split_credentials(body, user, pass)) {
        server_.send_to(session.id(), S2C_REGISTER_RESP,
                        "ERR|malformed credentials");
        return;
    }
    std::uint32_t uid = 0;
    const AccountResult r = accounts_.register_account(user, pass, uid);
    if (r != AccountResult::Ok) {
        server_.send_to(session.id(), S2C_REGISTER_RESP,
                        std::string("ERR|") + account_result_message(r));
        log("logic", "register failed for " + user + ": " +
                         account_result_message(r));
        return;
    }
    server_.send_to(session.id(), S2C_REGISTER_RESP,
                    "OK|" + std::to_string(uid));
    // 注册成功后直接视为登录，省去再发一次登录包
    complete_login(session, user, uid);
    log("logic", "registered: " + user);
}

void GameLogic::handle_account_login(Session& session,
                                     const std::string& body) {
    std::string user, pass;
    if (!split_credentials(body, user, pass)) {
        server_.send_to(session.id(), S2C_ACCOUNT_LOGIN_RESP,
                        "ERR|malformed credentials");
        return;
    }
    std::uint32_t uid = 0;
    const AccountResult r = accounts_.login(user, pass, uid);
    if (r != AccountResult::Ok) {
        server_.send_to(session.id(), S2C_ACCOUNT_LOGIN_RESP,
                        std::string("ERR|") + account_result_message(r));
        log("logic", "login failed for " + user + ": " +
                         account_result_message(r));
        return;
    }
    server_.send_to(session.id(), S2C_ACCOUNT_LOGIN_RESP,
                    "OK|" + std::to_string(uid) + "|" + user);
    complete_login(session, user, uid);
}

void GameLogic::handle_chat(Session& session, const std::string& body) {
    if (!session.logged_in()) {
        return;
    }
    if (body.empty() || body.size() > 512) {
        return;
    }
    // 广播格式: 名字|内容
    server_.broadcast(S2C_CHAT, session.name() + "|" + body);
}

void GameLogic::handle_move(Session& session, const std::string& body) {
    if (!session.logged_in()) {
        return;
    }
    // body 格式: x,y
    const std::size_t comma = body.find(',');
    if (comma == std::string::npos) {
        return;
    }
    try {
        const float x = std::stof(body.substr(0, comma));
        const float y = std::stof(body.substr(comma + 1));
        session.set_pos(x, y);

        Player p;
        p.id = session.id();
        p.name = session.name();
        p.x = x;
        p.y = y;
        storage_.save(p);

        std::ostringstream oss;
        oss << session.id() << '|' << x << ',' << y;
        server_.broadcast(S2C_MOVE, oss.str(), session.id());
    } catch (const std::exception&) {
        // 忽略非法坐标, 生产环境可回错误信息
    }
}

void GameLogic::handle_ping(Session& session, const std::string& /*body*/) {
    server_.send_to(session.id(), S2C_PONG, "");
}

void GameLogic::broadcast_player_list() {
    // 由于 IStorage 只提供按 id 查询, 这里遍历已知区间。
    // 示例规模小, 生产应换成 storage_.all()。
    std::vector<Player> online;
    for (std::uint32_t id = 1; id < 10000; ++id) {
        Player p;
        if (storage_.load(id, p)) {
            online.push_back(p);
        }
    }
    std::ostringstream oss;
    for (const auto& p : online) {
        if (oss.tellp() != std::streampos(0)) {
            oss << ';';
        }
        oss << p.id << ':' << p.name;
    }
    server_.broadcast(S2C_PLAYER_LIST, oss.str());
}

void GameLogic::on_disconnect(Session& session) {
    if (session.logged_in()) {
        storage_.remove(session.id());
        server_.broadcast(S2C_NOTIFY, session.name() + " left");
        broadcast_player_list();
    }
}

}  // namespace net
