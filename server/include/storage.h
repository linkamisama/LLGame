#pragma once

#include <cstdint>
#include <string>
#include <unordered_map>

namespace net {

struct Player {
    std::uint32_t id = 0;
    std::string name;
    float x = 0.0f;
    float y = 0.0f;
};

// 存储抽象: 逻辑层只依赖这个接口, 便于从内存平滑切到 Redis/DB。
class IStorage {
public:
    virtual ~IStorage() = default;
    virtual void save(const Player& p) = 0;
    virtual bool load(std::uint32_t id, Player& out) const = 0;
    virtual void remove(std::uint32_t id) = 0;
};

// 本地开发用: 进程内 Map, 零依赖。
class MemoryStorage : public IStorage {
public:
    void save(const Player& p) override { players_[p.id] = p; }

    bool load(std::uint32_t id, Player& out) const override {
        auto it = players_.find(id);
        if (it == players_.end()) {
            return false;
        }
        out = it->second;
        return true;
    }

    void remove(std::uint32_t id) override { players_.erase(id); }

private:
    std::unordered_map<std::uint32_t, Player> players_;
};

}  // namespace net
