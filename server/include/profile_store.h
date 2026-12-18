#pragma once

#include <cstdint>
#include "database.h"
#include <sstream>
#include <string>
#include <vector>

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

// 角色基础数据与装备授权分表。revision 防止旧快照覆盖并发写入。
struct Profile {
    std::uint32_t uid = 0;
    std::string granted_equipment;
    CharacterInfo character;
    std::string revision;
};

class ProfileStore {
public:
    explicit ProfileStore(Database& db) : db_(db) {}

    bool get(std::uint32_t uid, Profile& out, bool include_gear = false) const {
        out = Profile();
        out.uid = uid;
        auto rows = db_.query(
            "SELECT revision,name,female,face_id,hair_id,coat_id,pants_id,shoes_id,weapon_id,level,exp,hp,max_hp,mp,max_mp,str,dex,intelligence,luk,ap,job,fame,map_id,map_x,map_y "
            "FROM characters WHERE uid=$1", {std::to_string(uid)});
        if (rows.empty()) return false;
        const auto& row = rows.front();
        out.revision = row[0];
        std::string wire = row[1];
        const std::size_t end = row[22] == "-1" ? 22 : 25;
        for (std::size_t i = 2; i < end; ++i) wire += ":" + row[i];
        if (!decode_character(wire, out.character) || encode_character(out.character) != wire)
            throw DatabaseError("invalid character record");
        if (include_gear)
            out.granted_equipment = db_.query(
                "SELECT string_agg(item_id::text, ',' ORDER BY item_id) FROM equipment_grants WHERE uid=$1",
                {std::to_string(uid)})[0][0];
        return true;
    }

    bool save(const Profile& p) {
        if (!p.character.created || !p.uid) return false;
        auto args = split_character_fields(encode_character(p.character), ':');
        if (args.size() == 21) args.insert(args.end(), {"-1","0","0"});
        if (args.size() != 24) return false;
        args.insert(args.begin(), std::to_string(p.uid));
        if (p.revision.empty()) {
            return !db_.query(
                "INSERT INTO characters(uid,name,female,face_id,hair_id,coat_id,pants_id,shoes_id,weapon_id,level,exp,hp,max_hp,mp,max_mp,str,dex,intelligence,luk,ap,job,fame,map_id,map_x,map_y) "
                "VALUES($1,$2,$3,$4,$5,$6,$7,$8,$9,$10,$11,$12,$13,$14,$15,$16,$17,$18,$19,$20,$21,$22,$23,$24,$25) ON CONFLICT(uid) DO NOTHING RETURNING uid", args).empty();
        }
        args.push_back(p.revision);
        return !db_.query(
            "UPDATE characters SET (name,female,face_id,hair_id,coat_id,pants_id,shoes_id,weapon_id,level,exp,hp,max_hp,mp,max_mp,str,dex,intelligence,luk,ap,job,fame,map_id,map_x,map_y) "
            "= ($2,$3,$4,$5,$6,$7,$8,$9,$10,$11,$12,$13,$14,$15,$16,$17,$18,$19,$20,$21,$22,$23,$24,$25),revision=revision+1,updated_at=now() "
            "WHERE uid=$1 AND revision=$26 RETURNING uid", args).empty();
    }

    void grant_equipment(const Profile& p) {
        db_.query("INSERT INTO equipment_grants(uid,item_id) "
                  "SELECT $1::bigint,unnest(string_to_array($2,',')::integer[]) "
                  "ON CONFLICT(uid,item_id) DO NOTHING",
                  {std::to_string(p.uid), p.granted_equipment});
    }
private:
    Database& db_;
};

}  // namespace net
