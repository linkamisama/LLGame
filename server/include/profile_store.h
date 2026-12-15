#pragma once

#include <cstdint>
#include <cstdio>
#include <ctime>
#include <fstream>
#include <map>
#include <mutex>
#include <sstream>
#include <string>
#include <vector>

#include "fish_catalog.h"

namespace net {

// 兼容旧档，以及技能表中有玩家职业的转职编号。排除管理和活动专用技能组。
inline bool valid_saved_job(std::int64_t job) {
    if (job >= 0 && job <= 100) return true;
    switch (job) {
        case 110: case 111: case 112: case 120: case 121: case 122: case 130: case 131: case 132:
        case 200: case 210: case 211: case 212: case 220: case 221: case 222: case 230: case 231: case 232:
        case 300: case 310: case 311: case 312: case 320: case 321: case 322:
        case 400: case 410: case 411: case 412: case 420: case 421: case 422:
        case 500: case 510: case 511: case 512: case 520: case 521: case 522:
        case 1000: case 1100: case 1110: case 1111: case 1200: case 1210: case 1211:
        case 1300: case 1310: case 1311: case 1400: case 1410: case 1411:
        case 1500: case 1510: case 1511: case 2000: case 2001: case 2100: case 2110:
        case 2111: case 2112: case 2200:
            return true;
        default: return job >= 2210 && job <= 2218;
    }
}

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

// 账号角色：每个账号一个角色，包含名字、纸娃娃外观和基础属性。
// 角色创建后由服务端保存，客户端重装/换设备登录仍然拿到同一份数据。
struct CharacterInfo {
    bool created = false;
    std::string name;
    bool female = false;

    // 纸娃娃外观：对应 MakeCharInfo 的六个部位。
    std::uint32_t face_id = 0;
    std::uint32_t hair_id = 0;
    std::uint32_t coat_id = 0;
    std::uint32_t pants_id = 0;
    std::uint32_t shoes_id = 0;
    std::uint32_t weapon_id = 0;

    // 基础属性：参考 MapleStory 新角色初始值（Lv.1 / HP50 / MP10 / 四维4）。
    std::uint32_t level = 1;
    std::uint64_t exp = 0;
    std::int32_t hp = 50;
    std::int32_t max_hp = 50;
    std::int32_t mp = 10;
    std::int32_t max_mp = 10;
    std::int32_t str = 4;
    std::int32_t dex = 4;
    std::int32_t int_ = 4;
    std::int32_t luk = 4;
    std::int32_t ap = 0;
    std::int32_t job = 0;
    std::int32_t fame = 0;
    // 0 是有效地图（蘑菇村），-1 表示还没有位置。
    std::int32_t map_id = -1, map_x = 0, map_y = 0;
};

inline bool valid_character_name(const std::string& s) {
    if (s.empty() || s.size() > 48) return false;
    if (s.front() == ' ' || s.back() == ' ') return false;
    for (char ch : s) {
        const unsigned char c = static_cast<unsigned char>(ch);
        if (c < 0x20 || c == '|' || c == ':' || c == '\n' ||
            c == '\r' || c == '\t') {
            return false;
        }
    }
    return true;
}

inline std::vector<std::string> split_character_fields(const std::string& s,
                                                      char sep) {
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

inline bool parse_u64_text(const std::string& s, std::uint64_t& out) {
    if (s.empty() || s.size() > 20) return false;
    std::uint64_t v = 0;
    for (char ch : s) {
        if (ch < '0' || ch > '9') return false;
        v = v * 10 + static_cast<std::uint64_t>(ch - '0');
    }
    out = v;
    return true;
}

// 查询回包与磁盘档案共用。位置可选，保留旧档的 21 段格式。
inline bool read_location(const std::vector<std::string>& fields, std::size_t offset,
                          CharacterInfo& c) {
    if (fields.size() != offset + 3) return false;
    auto number = [](const std::string& s, int limit, std::int32_t& value) {
        if (s.empty() || s.size() > 10) return false;
        const bool negative = s.front() == '-';
        std::uint64_t n = 0;
        if (!parse_u64_text(s.substr(negative ? 1 : 0), n) ||
            n > static_cast<std::uint64_t>(limit)) return false;
        value = static_cast<std::int32_t>(n) * (negative ? -1 : 1);
        return true;
    };
    std::int32_t map, x, y;
    if (!number(fields[offset], 999999999, map) || map < 0 ||
        !number(fields[offset + 1], 1000000, x) || !number(fields[offset + 2], 1000000, y))
        return false;
    c.map_id = map;
    c.map_x = x;
    c.map_y = y;
    return true;
}

// name:female:face:hair:coat:pants:shoes:weapon:level:exp:hp:maxHp:mp:maxMp:str:dex:int:luk:ap:job:fame
inline std::string encode_character(const CharacterInfo& c) {
    if (!c.created) return "";
    std::ostringstream oss;
    oss << c.name << ':' << (c.female ? 1 : 0) << ':' << c.face_id << ':'
        << c.hair_id << ':' << c.coat_id << ':' << c.pants_id << ':'
        << c.shoes_id << ':' << c.weapon_id << ':' << c.level << ':' << c.exp
        << ':' << c.hp << ':' << c.max_hp << ':' << c.mp << ':' << c.max_mp
        << ':' << c.str << ':' << c.dex << ':' << c.int_ << ':' << c.luk
        << ':' << c.ap << ':' << c.job << ':' << c.fame;
    if (c.map_id >= 0) oss << ':' << c.map_id << ':' << c.map_x << ':' << c.map_y;
    return oss.str();
}

inline bool decode_character(const std::string& text, CharacterInfo& out) {
    out = CharacterInfo();
    if (text.empty()) return true;

    const auto f = split_character_fields(text, ':');
    if (f.size() != 21 && f.size() != 24) return false;
    if (!valid_character_name(f[0])) return false;

    CharacterInfo c;
    c.created = true;
    c.name = f[0];
    c.female = (f[1] == "1");
    if (f.size() == 24) read_location(f, 21, c); // 坐标损坏时仍保留角色

    auto read_u32 = [&](const std::string& s, std::uint32_t& dst) -> bool {
        std::uint64_t v = 0;
        if (!parse_u64_text(s, v) || v > 0xFFFFFFFFull) return false;
        dst = static_cast<std::uint32_t>(v);
        return true;
    };
    auto read_i32 = [&](const std::string& s, std::int32_t& dst) -> bool {
        std::uint64_t v = 0;
        if (!parse_u64_text(s, v) || v > 0x7FFFFFFFull) return false;
        dst = static_cast<std::int32_t>(v);
        return true;
    };

    if (!read_u32(f[2], c.face_id) || !read_u32(f[3], c.hair_id) ||
        !read_u32(f[4], c.coat_id) || !read_u32(f[5], c.pants_id) ||
        !read_u32(f[6], c.shoes_id) || !read_u32(f[7], c.weapon_id) ||
        !read_u32(f[8], c.level) || !parse_u64_text(f[9], c.exp) ||
        !read_i32(f[10], c.hp) || !read_i32(f[11], c.max_hp) ||
        !read_i32(f[12], c.mp) || !read_i32(f[13], c.max_mp) ||
        !read_i32(f[14], c.str) || !read_i32(f[15], c.dex) ||
        !read_i32(f[16], c.int_) || !read_i32(f[17], c.luk) ||
        !read_i32(f[18], c.ap) || !read_i32(f[19], c.job) ||
        !read_i32(f[20], c.fame)) {
        return false;
    }

    if (c.level < 1 || c.level > 200) return false;
    if (c.exp > 1000000000000ull) return false;
    if (c.max_hp < 1 || c.max_hp > 1000000) return false;
    if (c.max_mp < 1 || c.max_mp > 1000000) return false;
    if (c.hp < 0 || c.hp > c.max_hp) return false;
    if (c.mp < 0 || c.mp > c.max_mp) return false;
    if (c.str > 9999 || c.dex > 9999 || c.int_ > 9999 || c.luk > 9999) {
        return false;
    }
    if (c.ap > 1000 || !valid_saved_job(c.job) || c.fame > 1000) return false;

    out = c;
    return true;
}

// 账号级档案：角色 + 金币 + 背包实例 + 图鉴历史。以 uid 为主键，跨设备/重装都跟着账号走。
//
// 为什么不放客户端：钓鱼的等待时间与抽鱼结果都由服务端裁决，若背包/金币
// 存在本地，改文件即可无限刷。这里落在服务端文件的才是唯一真相。
struct Profile {
    std::uint32_t uid = 0;
    std::int64_t coins = 0;
    std::uint32_t next_inst = 1;              // 下一个实例号
    std::vector<FishInstance> bag;            // 背包：鱼的实例
    std::map<std::uint32_t, FishEntry> dex;   // 图鉴：按鱼种的历史记录
    CharacterInfo character;                  // 每个账号一个角色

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
//   uid|coins|nextInst|dex|bag|character
//   dex: fishId:count:firstTs:maxLen;...
//   bag: inst:fishId:lenCm10:caughtTs;...
//   character: name:female:face:hair:coat:pants:shoes:weapon:level:exp:hp:maxHp:mp:maxMp:str:dex:int:luk:ap:job:fame
//              空字符串表示该账号还没有角色，客户端登录后会先进入创角界面。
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

            if (parts.size() >= 6) {
                CharacterInfo ch;
                if (decode_character(parts[5], ch)) p.character = ch;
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
            out << "# uid|coins|nextInst|dex|bag|character\n";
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
                out << '|' << encode_character(p.character) << '\n';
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
