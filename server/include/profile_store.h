#pragma once

#include <cstdint>
#include <cstdio>
#include <ctime>
#include <fstream>
#include <map>
#include <mutex>
#include <string>
#include <vector>

#include "fish_catalog.h"

namespace net {

// 背包里的一条鱼 = 一个实例。同种鱼钓到两条就是两个实例，
// 各自有独立的实例号、体长和上钩时间（长度不会因为同种就一样）。
struct FishInstance {
    std::uint32_t inst = 0;        // 账号内唯一，自增分配
    std::uint32_t fish_id = 0;
    std::uint16_t len_cm10 = 0;    // 体长，0.1cm 为单位（426 = 42.6cm）
    std::int64_t caught_ts = 0;    // 上钩时间（服务器秒）
};

// 图鉴条目：只记录"历史上钓到过什么"，卖鱼不会动它。
struct FishEntry {
    std::uint32_t count = 0;         // 累计钓到多少条
    std::int64_t first_ts = 0;       // 首次钓到时间
    std::uint16_t max_len_cm10 = 0;  // 历史最大体长
};

// 账号级档案：金币 + 背包实例 + 图鉴历史。以 uid 为主键，跨设备/重装都跟着账号走。
//
// 为什么不放客户端：钓鱼的等待时间与抽鱼结果都由服务端裁决，若背包/金币
// 存在本地，改文件即可无限刷。这里落在服务端文件的才是唯一真相。
struct Profile {
    std::uint32_t uid = 0;
    std::int64_t coins = 0;
    std::uint32_t next_inst = 1;              // 下一个实例号
    std::vector<FishInstance> bag;            // 背包：鱼的实例
    std::map<std::uint32_t, FishEntry> dex;   // 图鉴：按鱼种的历史记录

    std::size_t total_caught() const {
        std::size_t n = 0;
        for (const auto& kv : dex) n += kv.second.count;
        return n;
    }

    // 分配一个实例号，顺手保证不会回绕到 0（0 作为"无效实例"）
    std::uint32_t alloc_inst() {
        if (next_inst == 0) next_inst = 1;
        return next_inst++;
    }
};

// 本地文件档案存储。文件格式（每行一个账号，字段用 | 分隔）：
//   uid|coins|nextInst|dex|bag
//   dex: fishId:count:firstTs:maxLen;...
//   bag: inst:fishId:lenCm10:caughtTs;...
// 兼容旧档（uid|coins|fishId:count:firstTs;...）：读进来时按种类补出实例。
// 每次写入都是全量重写（先写 .tmp 再替换），避免追加写产生重复行。
// 单进程单线程事件循环使用，但仍加锁以便将来切多线程。
class ProfileStore {
public:
    explicit ProfileStore(std::string path) : path_(std::move(path)) {}

    // 启动加载；文件不存在视为空库，返回 true。
    bool load() {
        std::lock_guard<std::mutex> lock(mu_);
        profiles_.clear();

        std::ifstream in(path_);
        if (!in) return true;

        std::string line;
        while (std::getline(in, line)) {
            if (line.empty() || line[0] == '#') continue;
            const auto parts = split(line, '|');
            if (parts.size() < 2) continue;

            Profile p;
            std::uint64_t uid = 0;
            if (!parse_u64(parts[0], uid) || uid == 0) continue;
            p.uid = static_cast<std::uint32_t>(uid);
            parse_i64(parts[1], p.coins);

            if (parts.size() >= 5) {
                parse_dex(parts[3], p);
                parse_bag(parts[4], p);
                std::uint64_t nid = 0;
                if (parse_u64(parts[2], nid) && nid > 0 && nid < 0xFFFFFFFFull)
                    p.next_inst = static_cast<std::uint32_t>(nid);
            } else if (parts.size() >= 3) {
                // 旧格式：只有按种类的数量，没有实例与长度。
                // 迁移成实例，长度取该星级的中间值，之后钓到的正常随机。
                parse_legacy_dex(parts[2], p);
            }

            // 修一下实例号：老档没有 nextInst，或者有实例号比它大
            for (const auto& f : p.bag) {
                if (f.inst >= p.next_inst) p.next_inst = f.inst + 1;
            }
            if (p.next_inst == 0) p.next_inst = 1;
            profiles_[p.uid] = p;
        }
        return true;
    }

    // 取档案；不存在时返回 uid 已填好的空档案（首次钓鱼会隐式建档）。
    bool get(std::uint32_t uid, Profile& out) const {
        std::lock_guard<std::mutex> lock(mu_);
        const auto it = profiles_.find(uid);
        if (it == profiles_.end()) {
            out = Profile();
            out.uid = uid;
            return false;
        }
        out = it->second;
        return true;
    }

    // 整档写入并落盘。写盘失败时内存也回滚，避免内存与文件不一致。
    bool save(const Profile& p) {
        std::lock_guard<std::mutex> lock(mu_);
        const auto it = profiles_.find(p.uid);
        const bool existed = it != profiles_.end();
        const Profile backup = existed ? it->second : Profile();

        profiles_[p.uid] = p;
        if (!flush_locked()) {
            if (existed) profiles_[p.uid] = backup;
            else profiles_.erase(p.uid);
            return false;
        }
        return true;
    }

    std::size_t size() const {
        std::lock_guard<std::mutex> lock(mu_);
        return profiles_.size();
    }

private:
    void parse_dex(const std::string& text, Profile& p) const {
        if (text.empty()) return;
        for (const auto& item : split(text, ';')) {
            if (item.empty()) continue;
            const auto f = split(item, ':');
            if (f.size() < 2) continue;
            std::uint64_t id = 0, cnt = 0;
            if (!parse_u64(f[0], id) || id == 0) continue;
            if (!parse_u64(f[1], cnt)) continue;
            FishEntry e;
            e.count = static_cast<std::uint32_t>(cnt);
            if (f.size() >= 3) parse_i64(f[2], e.first_ts);
            if (f.size() >= 4) {
                std::uint64_t m = 0;
                if (parse_u64(f[3], m)) e.max_len_cm10 = static_cast<std::uint16_t>(m);
            }
            p.dex[static_cast<std::uint32_t>(id)] = e;
        }
    }

    void parse_bag(const std::string& text, Profile& p) const {
        if (text.empty()) return;
        for (const auto& item : split(text, ';')) {
            if (item.empty()) continue;
            const auto f = split(item, ':');
            if (f.size() < 4) continue;
            std::uint64_t inst = 0, id = 0, len = 0;
            if (!parse_u64(f[0], inst) || inst == 0) continue;
            if (!parse_u64(f[1], id) || id == 0) continue;
            FishInstance fish;
            fish.inst = static_cast<std::uint32_t>(inst);
            fish.fish_id = static_cast<std::uint32_t>(id);
            if (parse_u64(f[2], len)) fish.len_cm10 = static_cast<std::uint16_t>(len);
            parse_i64(f[3], fish.caught_ts);
            p.bag.push_back(fish);
        }
    }

    void parse_legacy_dex(const std::string& text, Profile& p) const {
        if (text.empty()) return;
        for (const auto& item : split(text, ';')) {
            if (item.empty()) continue;
            const auto f = split(item, ':');
            if (f.size() < 2) continue;
            std::uint64_t id = 0, cnt = 0;
            if (!parse_u64(f[0], id) || id == 0) continue;
            if (!parse_u64(f[1], cnt)) continue;
            const std::uint32_t fish_id = static_cast<std::uint32_t>(id);
            const std::uint32_t count = static_cast<std::uint32_t>(cnt);
            if (count == 0) continue;

            FishEntry e;
            e.count = count;
            if (f.size() >= 3) parse_i64(f[2], e.first_ts);

            int lo = 0, hi = 0;
            fish_len_bounds(fish_stars_of(fish_id), lo, hi);
            const std::uint16_t mid = static_cast<std::uint16_t>((lo + hi) / 2 * 10);
            e.max_len_cm10 = mid;
            p.dex[fish_id] = e;

            for (std::uint32_t i = 0; i < count; ++i) {
                FishInstance fish;
                fish.inst = p.alloc_inst();
                fish.fish_id = fish_id;
                fish.len_cm10 = mid;
                fish.caught_ts = e.first_ts;
                p.bag.push_back(fish);
            }
        }
    }

    static std::uint8_t fish_stars_of(std::uint32_t id) {
        for (int i = 0; i < kFishCatalogSize; ++i) {
            if (kFishCatalog[i].id == id) return kFishCatalog[i].stars;
        }
        return 1;
    }

    // 全量重写：先写 .tmp 再替换，避免半截文件。
    bool flush_locked() const {
        const std::string tmp = path_ + ".tmp";
        {
            std::ofstream out(tmp, std::ios::trunc);
            if (!out) return false;
            out << "# uid|coins|nextInst|dex|bag\n";
            for (const auto& kv : profiles_) {
                const Profile& p = kv.second;
                out << p.uid << '|' << p.coins << '|' << p.next_inst << '|';
                bool first = true;
                for (const auto& d : p.dex) {
                    if (!first) out << ';';
                    first = false;
                    out << d.first << ':' << d.second.count << ':'
                        << d.second.first_ts << ':' << d.second.max_len_cm10;
                }
                out << '|';
                first = true;
                for (const auto& f : p.bag) {
                    if (!first) out << ';';
                    first = false;
                    out << f.inst << ':' << f.fish_id << ':' << f.len_cm10 << ':'
                        << f.caught_ts;
                }
                out << '\n';
            }
            out.flush();
            if (!out) return false;
        }
        // std::rename 在 Windows 上目标存在会失败，先删再换。
        std::remove(path_.c_str());
        return std::rename(tmp.c_str(), path_.c_str()) == 0;
    }

    static std::vector<std::string> split(const std::string& s, char sep) {
        std::vector<std::string> parts;
        std::string cur;
        for (char ch : s) {
            if (ch == sep) {
                parts.push_back(cur);
                cur.clear();
            } else {
                cur.push_back(ch);
            }
        }
        parts.push_back(cur);
        return parts;
    }

    static bool parse_u64(const std::string& s, std::uint64_t& out) {
        if (s.empty() || s.size() > 20) return false;
        std::uint64_t v = 0;
        for (char ch : s) {
            if (ch < '0' || ch > '9') return false;
            v = v * 10 + static_cast<std::uint64_t>(ch - '0');
        }
        out = v;
        return true;
    }

    static bool parse_i64(const std::string& s, std::int64_t& out) {
        bool neg = false;
        std::size_t i = 0;
        if (!s.empty() && s[0] == '-') {
            neg = true;
            i = 1;
        }
        if (i >= s.size() || s.size() - i > 19) return false;
        std::int64_t v = 0;
        for (; i < s.size(); ++i) {
            const char ch = s[i];
            if (ch < '0' || ch > '9') return false;
            v = v * 10 + (ch - '0');
        }
        out = neg ? -v : v;
        return true;
    }

    std::string path_;
    mutable std::mutex mu_;
    std::map<std::uint32_t, Profile> profiles_;
};

}  // namespace net
