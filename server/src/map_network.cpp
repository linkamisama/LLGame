#ifndef NOMINMAX
#define NOMINMAX
#endif
#include "map_network.h"
#include "packet.h"
#include "profile_store.h"
#include <algorithm>
#include <cmath>
#include <sstream>

namespace net {
namespace {
bool integer(const std::string& s, int& out, int limit = 1000000) {
    if (s.empty() || s.size() > 10) return false;
    bool neg = s.front() == '-';
    std::uint64_t n;
    if (!parse_u64_text(s.substr(neg ? 1 : 0), n) || n > static_cast<std::uint64_t>(limit)) return false;
    out = static_cast<int>(n) * (neg ? -1 : 1);
    return true;
}
}

void MapNetwork::add_map(int map, std::vector<Mob> mobs) {
    for (auto& m : mobs) m.spawn();
    areas[map].mobs = std::move(mobs);
}

void MapNetwork::bind(Dispatcher& d) {
#include "mob_routes.h"
    d.on(C2S_MAP_STATE, [this](Session& s, const std::string& b) { state(s,b); });
    d.on(C2S_MAP_HIT, [this](Session& s, const std::string& b) { hit(s,b); });
    d.on(C2S_CHANNEL, [this](Session& s, const std::string& b) { chat(s,b); });
    server.on_tick([this]() { tick(); });
}

void MapNetwork::send(int map, std::uint16_t cmd, const std::string& data, Id skip) {
    for (Id user : areas.at(map).users)
        if (user != skip) server.send_to(user, cmd, data);
}

void MapNetwork::leave(Id id) {
    auto it = peers.find(id);
    if (it == peers.end() || it->second.map < 0) return;
    auto& p = it->second;
    areas.at(p.map).users.erase(id);
    send(p.map, S2C_MAP_LEAVE, std::to_string(p.map) + "|" + std::to_string(id));
    p.map = -1;
    p.state.clear();
}

bool MapNetwork::near_point(Id id, int map, int x, int y, int radius) const {
    auto it = peers.find(id);
    if (it == peers.end() || it->second.map != map) return false;
    const double dx = it->second.x - x, dy = it->second.y - y;
    return dx * dx + dy * dy <= radius * radius;
}

void MapNetwork::disconnect(Id id) {
    leave(id);
    peers.erase(id);
    for (auto& pair : peers) {
        pair.second.friends.erase(id);
        for (auto& invite : pair.second.invitations)
            if (invite.second == id) invite.second = 0;
    }
}

// map|x|y|facing|action|female,slot0,...,slot12
void MapNetwork::state(Session& s, const std::string& body) {
    if (!s.logged_in() || !s.account_uid() || body.size() > 384) return;
    const auto id = s.id();
    if (body.empty()) { leave(id); return; }
    auto f = split_character_fields(body, '|');
    int map, x, y;
    if (f.size() != 6 || !integer(f[0], map, 999999999) || !areas.count(map) ||
        !integer(f[1], x) || !integer(f[2], y) || (f[3] != "0" && f[3] != "1") ||
        f[4].empty() || f[4].size() > 48 || !valid_character_name(s.name())) return;
    auto slots = split_character_fields(f[5], ',');
    if (slots.size() != 14) return;
    for (auto& v : slots) {
        int n;
        if (!integer(v, n, 9999999) || n < 0) return;
    }
    auto& p = peers[id];
    auto& a = areas.at(map);
    const auto prefix = f[0] + "|" + std::to_string(id) + "|" + s.name() + "|";
    if (p.map != map) {
        leave(id);
        server.send_to(id, S2C_MAP_SELF, f[0] + "|" + std::to_string(id));
        for (Id other : a.users) server.send_to(id, S2C_MAP_PEER, peers.at(other).state);
        a.users.insert(id);
        server.send_to(id, S2C_MAP_MOBS, snapshot(map));
    }
    p.name = s.name();
    p.map = map;
    p.x = x;
    p.y = y;
    p.state = prefix + body.substr(body.find('|') + 1);
    send(map, S2C_MAP_PEER, p.state, id);
}

void MapNetwork::Mob::spawn() {
    x = static_cast<float>(home);
    hp = max_hp;
    dir = 1;
    resume = {};
}

int MapNetwork::Mob::y() const {
    for (std::size_t i = 1; i < path.size(); ++i) {
        auto a = path[i-1], b = path[i];
        if (x <= b.x && b.x > a.x)
            return static_cast<int>(std::lround(a.y + (b.y-a.y)*(x-a.x)/(b.x-a.x)));
    }
    return path.back().y;
}

std::string MapNetwork::snapshot(int map) {
    std::ostringstream out;
    out << map;
    for (const auto& m : areas.at(map).mobs)
        out << '|' << std::lround(m.x) << ',' << m.y() << ',' << m.dir << ',' << m.hp;
    return out.str();
}

void MapNetwork::tick() {
    const auto now = Clock::now();
    const float dt = std::chrono::duration<float>(now - last_tick).count();
    if (dt < 0.15f) return;
    last_tick = now;
    for (auto& kv : areas) {
        auto& a = kv.second;
        if (a.mobs.empty()) continue;
        for (auto& m : a.mobs) {
            if (now < m.resume) continue;
            if (m.hp == 0) m.spawn();
            if (m.left == m.right) continue;
            m.x += m.dir * 55.f * std::min(dt, 0.4f);
            if (m.x >= m.right) { m.x = m.right; m.dir = -1; }
            if (m.x <= m.left) { m.x = m.left; m.dir = 1; }
        }
        if (a.users.empty()) continue;
        send(kv.first, S2C_MAP_MOBS, snapshot(kv.first));
        // WZ 坐标以脚底为原点，按站立帧收紧透明边缘，多个怪物共用受击冷却。
        for (Id id : a.users) {
            auto& p = peers.at(id);
            if (now < p.invulnerable_until) continue;
            for (const auto& m : a.mobs) {
                if (!m.hp || m.attack <= 0 || std::abs(m.x - p.x) > 10 + m.width * 0.38f) continue;
                int dy = m.y() - p.y;
                if (dy < -43 || dy > m.height * 0.85f) continue;
                p.invulnerable_until = now + std::chrono::milliseconds(1500);
                int damage = std::max(1, (m.attack + 2) / 4);
                send(kv.first, S2C_MAP_CONTACT, std::to_string(kv.first) + "|" +
                     std::to_string(id) + "|" + std::to_string(damage));
                break;
            }
        }
    }
}

// 一次技能的多个目标合并提交，击杀归属及复活由同一逻辑线程裁决。
void MapNetwork::hit(Session& s, const std::string& body) {
    if (body.size() > 4096 || !peers.count(s.id())) return;
    auto& p = peers.at(s.id());
    auto f = split_character_fields(body, '|');
    int map;
    auto now = Clock::now();
    if (f.size() < 2 || !integer(f[0], map, 999999999) || map < 0 || map != p.map ||
        now < p.hit_at) return;
    p.hit_at = now + std::chrono::milliseconds(40);
    auto& mobs = areas.at(map).mobs;
    std::set<int> seen;
    for (std::size_t i = 1; i < f.size(); ++i) {
        auto v = split_character_fields(f[i], ',');
        int index;
        if (v.size() < 2 || v.size() > 21 || !integer(v[0], index) || index < 0 ||
            static_cast<std::size_t>(index) >= mobs.size() || !seen.insert(index).second) continue;
        int dmg = 0;
        std::string lines;
        for (std::size_t j = 1; j < v.size(); ++j) {
            int amount;
            if (!integer(v[j], amount) || amount <= 0 || amount > 1000000 - dmg) {
                dmg = 0;
                break;
            }
            dmg += amount;
            if (j > 1) lines += ',';
            lines += std::to_string(amount);
        }
        if (!dmg) continue;
        auto& m = mobs[index];
        if (m.hp <= 0 || std::abs(m.x-p.x) > 240 || std::abs(m.y()-p.y) > 165) continue;
        m.hp = std::max(0, m.hp - dmg);
        m.resume = now + std::chrono::milliseconds(m.hp ? 260 : 4500);
        int dir = m.x >= p.x ? 1 : -1;
        m.x = std::max(float(m.left), std::min(float(m.right), m.x + dir * 6.f));
        send(map, S2C_MAP_DAMAGE, f[0] + "|" + std::to_string(index) + "|" +
            lines + "|" + std::to_string(m.hp) + "|" + std::to_string(s.id()));
    }
}

void MapNetwork::info(Id id, const std::string& message) {
    server.send_to(id, S2C_CHANNEL, "系统|0|||" + message);
}

// 频道|目标角色|正文。好友为双向关系，队伍、公会和联盟为邀请制会话。
void MapNetwork::chat(Session& s, const std::string& body) {
    const Id id = s.id();
    if (!peers.count(id) || body.size() > 512) return;
    auto& p = peers.at(id);
    auto a = body.find('|');
    if (a == std::string::npos) return;
    auto b = body.find('|', a + 1);
    if (b == std::string::npos || b+1 == body.size() || p.map < 0) return;
    auto channel = body.substr(0, a);
    const auto target = body.substr(a+1, b-a-1);
    const auto text = body.substr(b+1);
    if (text.find_first_of("\r\n") != std::string::npos || text.size() > 420) return;
    if (Clock::now() < p.chat_at) { info(id, "发言太快，请稍后重试"); return; }
    p.chat_at = Clock::now() + std::chrono::milliseconds(250);
    const auto prefix = channel + "|" + std::to_string(id) + "|" + p.name + "|";
    if (channel == "地图") {
        send(p.map, S2C_CHANNEL, prefix + "|" + text);
        return;
    }
    Id to = 0;
    if (!target.empty()) {
        for (auto& kv : peers) {
            if (kv.second.map < 0 || kv.second.name != target) continue;
            if (to) { info(id, "存在同名角色，无法确定接收者"); return; }
            to = kv.first;
        }
        if (!to || to == id) { info(id, "请选择另一位在线地图玩家"); return; }
    }
    if (channel == "密语") {
        if (!to) { info(id, "请先填写密语对象"); return; }
        auto msg = prefix + target + "|" + text;
        server.send_to(to, S2C_CHANNEL, msg);
        server.send_to(id, S2C_CHANNEL, msg);
        return;
    }
    bool buddy = channel == "好友";
    if (!buddy && channel != "队伍" && channel != "公会" && channel != "联盟") return;
    if (text == "/邀请" && to) {
        auto& other = peers.at(to);
        if (!buddy && other.rooms[channel]) { info(id, "对方已有" + channel); return; }
        if (buddy && p.friends.count(to)) { info(id, "已经是好友"); return; }
        other.invitations[channel] = id;
        info(to, p.name + " 邀请你加入" + channel + "，切到该频道输入 /接受 或 /拒绝");
        info(id, "已邀请 " + target);
        return;
    }
    if (text == "/接受" || text == "/拒绝") {
        Id from = p.invitations[channel];
        p.invitations.erase(channel);
        if (!from || !peers.count(from)) { info(id, "没有待处理的邀请"); return; }
        auto& inviter = peers.at(from);
        if (text == "/拒绝") {
            info(from, p.name + " 拒绝了邀请");
            info(id, "已拒绝邀请");
            return;
        }
        if (buddy) {
            p.friends.insert(from);
            inviter.friends.insert(id);
        } else {
            if (p.rooms[channel]) { info(id, "请先退出当前" + channel); return; }
            if (!inviter.rooms[channel]) inviter.rooms[channel] = next_room++;
            p.rooms[channel] = inviter.rooms[channel];
        }
        info(id, "已与 " + inviter.name + " 建立" + channel + "聊天");
        info(from, p.name + " 接受了" + channel + "邀请");
        return;
    }
    if (text == "/退出") {
        if (buddy) {
            if (!to) { info(id, "请指定要移除的好友"); return; }
            p.friends.erase(to);
            peers.at(to).friends.erase(id);
        } else p.rooms.erase(channel);
        info(id, "已退出" + channel + "聊天");
        return;
    }
    if (!target.empty()) { info(id, "请使用 /邀请 角色名"); return; }
    if (buddy ? p.friends.empty() : !p.rooms[channel]) {
        info(id, "请先输入 /邀请 角色名");
        return;
    }
    std::string members;
    for (auto& kv : peers) {
        if (kv.second.map < 0) continue;
        if (kv.first != id && !(buddy ? p.friends.count(kv.first) != 0 :
                kv.second.rooms[channel] == p.rooms[channel])) continue;
        if (text == "/成员") members += kv.second.name + " ";
        else server.send_to(kv.first, S2C_CHANNEL, prefix + "|" + text);
    }
    if (!members.empty()) info(id, channel + "在线：" + members);
}
} // namespace net
