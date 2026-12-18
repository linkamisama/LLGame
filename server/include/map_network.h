#pragma once
#include "tcp_server.h"
#include <map>
#include <set>
#include <vector>

namespace net {
class MapNetwork {
    using Id = std::uint32_t;
    using Clock = Session::Clock;
    struct Peer {
        std::string name, state;
        int map = -1, x = 0, y = 0;
        std::set<Id> friends;
        std::map<std::string, Id> rooms, invitations;
        Clock::time_point chat_at{}, hit_at{}, invulnerable_until{};
    };
    struct Point { int x, y; };
    struct Mob {
        int home, left, right, max_hp, attack, width, height;
        std::vector<Point> path;
        float x = 0;
        int hp = 0, dir = 1;
        Clock::time_point resume{};
        int y() const;
        void spawn();
    };
    struct Area {
        std::set<Id> users;
        std::vector<Mob> mobs;
    };
    TcpServer& server;
    std::map<int, Area> areas;
    std::map<Id, Peer> peers;
    Id next_room = 1;
    Clock::time_point last_tick = Clock::now();
    void add_map(int, std::vector<Mob>);
    void tick();
    void leave(Id);
    void state(Session&, const std::string&);
    void chat(Session&, const std::string&);
    void hit(Session&, const std::string&);
    void send(int, std::uint16_t, const std::string&, Id skip = 0);
    void info(Id, const std::string&);
    std::string snapshot(int);
public:
    explicit MapNetwork(TcpServer& s) : server(s) {}
    void bind(Dispatcher&);
    void disconnect(Id);
    bool near_point(Id id, int map, int x, int y, int radius) const;
};
} // namespace net
