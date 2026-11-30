#include "game_logic.h"

#include <exception>
#include <sstream>
#include <utility>
#include <vector>

#include "packet.h"

namespace net {

GameLogic::GameLogic(TcpServer& server, IStorage& storage)
    : server_(server), storage_(storage) {}

void GameLogic::register_handlers(Dispatcher& d) {
    using namespace std::placeholders;
    d.on(C2S_LOGIN,
         std::bind(&GameLogic::handle_login, this, _1, _2));
    d.on(C2S_CHAT, std::bind(&GameLogic::handle_chat, this, _1, _2));
    d.on(C2S_MOVE, std::bind(&GameLogic::handle_move, this, _1, _2));
    d.on(C2S_PING, std::bind(&GameLogic::handle_ping, this, _1, _2));
}

void GameLogic::handle_login(Session& session, const std::string& body) {
    // body 约定为玩家名 (生产环境应走 protobuf + 账号鉴权)
    if (body.empty() || body.size() > 32) {
        server_.send_to(session.id(), S2C_LOGIN_RESP, "ERR|invalid name");
        return;
    }
    session.set_name(body);
    session.set_logged_in(true);

    Player p;
    p.id = session.id();
    p.name = session.name();
    storage_.save(p);

    server_.send_to(session.id(), S2C_LOGIN_RESP,
                    "OK|" + std::to_string(session.id()));
    server_.broadcast(S2C_NOTIFY, session.name() + " joined", session.id());
    broadcast_player_list();
    log("logic", "login: " + session.name());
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
