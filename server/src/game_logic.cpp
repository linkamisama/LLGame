#include "game_logic.h"
#include "gm_catalog.h"
#include <algorithm>
#include <iterator>
#include <cerrno>

#include <cstdlib>
#include <ctime>
#include <exception>
#include <sstream>
#include <utility>
#include <vector>


#include "packet.h"

namespace net {

namespace {

bool is_first_job(std::int64_t job) {
    switch (job) {
        case 100: case 200: case 300: case 400: case 500:
        case 1100: case 1200: case 1300: case 1400: case 1500:
        case 2100: case 2200: return true;
        default: return false;
    }
}

}  // namespace

GameLogic::GameLogic(TcpServer& server, IStorage& storage,
                     AccountStore& accounts, ProfileStore& profiles)
    : server_(server),
      network_(server),
      storage_(storage),
      accounts_(accounts),
      profiles_(profiles),
      rng_(std::random_device{}()) {
    // Only accounts already registered at startup can be privileged.
    if (const char* ids = std::getenv("LLGAME_GM_UIDS")) {
        for (const auto& token : split_character_fields(ids, ',')) {
            std::uint64_t id = 0;
            if (token.size() <= 10 && parse_u64_text(token, id) && id && id <= 0xffffffffULL &&
                accounts_.contains_uid(static_cast<std::uint32_t>(id)))
                gm_uids_.insert(static_cast<std::uint32_t>(id));
        }
    }
    reload_update_info();
    server_.on_tick([this]() {
        const auto now = std::chrono::steady_clock::now();
        if (now < next_version_check_) return;
        next_version_check_ = now + std::chrono::seconds(1);
        const auto before = version_body();
        try { reload_update_info(); }
        catch (const DatabaseError& e) {
            log("database", e.what());
            next_version_check_ = now + std::chrono::seconds(10);
            return;
        }
        const auto after = version_body();
        if (after == before) return;
        log("update", "broadcast version " + update_.version);
        server_.broadcast(S2C_VERSION_INFO, after);
    });
    if (update_.version.empty()) {
        log("update", "no version registered");
    } else {
        log("update", "latest " + update_.version + (update_.forced ? " (forced)" : "") +
                          " -> " + update_.url);
    }
}

void GameLogic::reload_update_info() {
    auto rows = accounts_.latest_release();
    update_ = UpdateInfo{};
    if (rows.empty()) return;
    update_.version = rows[0][0];
    update_.url = rows[0][1];
    update_.notes = rows[0][2];
    update_.forced = rows[0][3] == "t";
}

void GameLogic::handle_version_query(Session& session, const std::string&) {
    push_version_info(session);
}

std::string GameLogic::version_body() const {
    return "OK|" + update_.version + "|" + update_.url + "|" +
           update_.notes + "|" + (update_.forced ? "1" : "0");
}

void GameLogic::push_version_info(Session& session) {
    server_.send_to(session.id(), S2C_VERSION_INFO, version_body());
}

void GameLogic::register_handlers(Dispatcher& d) {
    using namespace std::placeholders;
    network_.bind(d);
    d.on(C2S_LOGIN,
         std::bind(&GameLogic::handle_login, this, _1, _2));
    d.on(C2S_REGISTER,
         std::bind(&GameLogic::handle_register, this, _1, _2));
    d.on(C2S_ACCOUNT_LOGIN,
         std::bind(&GameLogic::handle_account_login, this, _1, _2));
    d.on(C2S_GM_CHAT, std::bind(&GameLogic::handle_gm_chat, this, _1, _2));
    d.on(C2S_GM_ACTION, std::bind(&GameLogic::handle_gm, this, _1, _2));
    d.on(C2S_CHAT, std::bind(&GameLogic::handle_chat, this, _1, _2));
    d.on(C2S_MOVE, std::bind(&GameLogic::handle_move, this, _1, _2));
    d.on(C2S_PING, std::bind(&GameLogic::handle_ping, this, _1, _2));
    d.on(C2S_VERSION_QUERY,
         std::bind(&GameLogic::handle_version_query, this, _1, _2));
    d.on(C2S_CHAR_QUERY,
         std::bind(&GameLogic::handle_character_query, this, _1, _2));
    d.on(C2S_CHAR_CREATE,
         std::bind(&GameLogic::handle_character_create, this, _1, _2));
    d.on(C2S_RENAME,
         std::bind(&GameLogic::handle_rename, this, _1, _2));
    d.on(C2S_SALON, std::bind(&GameLogic::handle_salon, this, _1, _2));
    d.on(C2S_SAVE_CHAR,
         std::bind(&GameLogic::handle_save_char, this, _1, _2));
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
    const std::string& display_name = name;
    network_.disconnect(session.id());
    session.set_name(display_name);
    session.set_account_uid(uid);
    session.set_logged_in(true);

    Player p;
    p.id = session.id();
    p.name = display_name;
    storage_.save(p);

    server_.broadcast(S2C_NOTIFY, display_name + " joined", session.id());
    broadcast_player_list();
    log("logic", "login: " + display_name + " (uid=" + std::to_string(uid) + ")");

    // 登录即推一次版本，客户端拿版本号决定要不要弹更新窗
    push_version_info(session);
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
    // 新账号在数据库里尚无角色。
    server_.send_to(session.id(), S2C_REGISTER_RESP,
                    "OK|" + std::to_string(uid) + "|" + user + "|0|0");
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
    Profile prof;
    const bool has_character = profiles_.get(uid, prof) && prof.character.created;
    // 第 4 段是 GM 标记，第 5 段是“是否已有角色”。客户端据此决定先创角还是进游戏。
    server_.send_to(session.id(), S2C_ACCOUNT_LOGIN_RESP,
                    "OK|" + std::to_string(uid) + "|" + user +
                        (gm_uids_.count(uid) ? "|1|" : "|0|") +
                        (has_character ? "1" : "0"));
    complete_login(session, has_character ? prof.character.name : user, uid);
}

void GameLogic::handle_gm_chat(Session& session, const std::string& body) {
    auto authorized = [this](const Session& s) {
        return s.logged_in() && gm_uids_.count(s.account_uid()) != 0;
    };
    if (!authorized(session) || body.empty() || body.size() > 512) return;
    server_.send_matching(S2C_GM_CHAT, session.name() + "|" + body, authorized);
}

void GameLogic::handle_gm(Session& session, const std::string& body) {
    const auto uid = session.account_uid();
    const std::string id = std::to_string(uid);
    auto reject = [&](const std::string& reason) {
        server_.send_to(session.id(), S2C_GM_RESULT, "ERR|" + id + "|" + reason);
        log("gm", "uid=" + id + " denied=" + reason);
    };
    if (!session.logged_in() || !uid) return reject("need_account");
    // Read back only this account's previous grants, including after role revocation.
    const bool sync = body == "sync";
    if (!sync && !gm_uids_.count(uid)) return reject("forbidden");
    if (body.size() > 16) return reject("bad_action");
    Profile p;
    if (!profiles_.get(uid, p, sync || body == "equip") || !p.character.created) return reject("no_character");
    auto& c = p.character;
    std::ostringstream result;
    result << "OK|" << uid << '|';
    bool dirty = true;
    if (sync || body == "equip") {
        const auto before = p.granted_equipment;
        if (!sync) {
            std::set<std::string> owned;
            for (const auto& item : split_character_fields(before, ','))
                if (!item.empty()) owned.insert(item);
            for (int item : gm_equipment) owned.insert(std::to_string(item));
            p.granted_equipment.clear();
            for (const auto& item : owned) {
                if (!p.granted_equipment.empty()) p.granted_equipment += ',';
                p.granted_equipment += item;
            }
        }
        dirty = before != p.granted_equipment;
        result << body << '|' << p.granted_equipment;
    } else if (body.compare(0, 4, "job|") == 0) {
        std::uint64_t job = 0;
        if (body.size() > 8 || !parse_u64_text(body.substr(4), job) ||
            !std::binary_search(std::begin(gm_jobs), std::end(gm_jobs), static_cast<int>(job)) ||
            !valid_saved_job(job)) return reject("bad_job");
        c.job = static_cast<int>(job);
        result << "job|" << c.job;
    } else if (body == "max") {
        const int family = c.job % 1000 / 100;
        // Inclusive growth ranges mirror PlayerStats.LevelUp for normal play.
        static const int growth[][4] = {
            {12,16,10,12}, {24,28,4,6}, {10,14,22,24},
            {20,24,14,16}, {20,24,14,16}, {22,28,18,23}
        };
        const auto& g = growth[family <= 5 ? family : 0];
        auto& primary = family == 2 ? c.int_ : family == 3 ? c.dex : family == 4 ? c.luk : c.str;
        while (c.level < 200) {
            ++c.level;
            c.max_hp = std::min(1000000, c.max_hp + std::uniform_int_distribution<int>(g[0], g[1])(rng_));
            c.max_mp = std::min(1000000, c.max_mp + std::uniform_int_distribution<int>(g[2], g[3])(rng_) + c.int_ / 10);
            primary = std::min(9999, primary + 5);
        }
        c.hp = c.max_hp;
        c.mp = c.max_mp;
        c.exp = 0;
        result << "max|" << c.level << '|' << c.exp << '|' << c.hp << '|' << c.max_hp
               << '|' << c.mp << '|' << c.max_mp << '|' << c.str << '|' << c.dex
               << '|' << c.int_ << '|' << c.luk << '|' << c.ap << '|' << c.job;
    } else return reject("bad_action");
    if (dirty && body == "equip") profiles_.grant_equipment(p);
    else if (dirty && !profiles_.save(p)) return reject("storage_error");
    if (!sync) log("gm", "uid=" + id + " action=" + body);
    server_.send_to(session.id(), S2C_GM_RESULT, result.str());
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

// ---------------------------------------------------------------- 角色档案

namespace {
bool parse_character_body(const std::string& body, CharacterInfo& out);
}

void GameLogic::handle_character_query(Session& session,
                                       const std::string& /*body*/) {
    if (!session.logged_in()) {
        server_.send_to(session.id(), S2C_CHAR_DATA, "ERR|not_logged_in");
        return;
    }
    const std::uint32_t uid = session.account_uid();
    if (uid == 0) {
        server_.send_to(session.id(), S2C_CHAR_DATA, "ERR|need_account");
        return;
    }

    Profile prof;
    if (!profiles_.get(uid, prof) || !prof.character.created) {
        server_.send_to(session.id(), S2C_CHAR_DATA, "ERR|no_character");
        return;
    }

    server_.send_to(session.id(), S2C_CHAR_DATA,
                    "OK|" + encode_character(prof.character));
}

void GameLogic::handle_character_create(Session& session,
                                        const std::string& body) {
    if (!session.logged_in()) {
        server_.send_to(session.id(), S2C_CHAR_CREATE_RESP, "ERR|not_logged_in");
        return;
    }
    const std::uint32_t uid = session.account_uid();
    if (uid == 0) {
        server_.send_to(session.id(), S2C_CHAR_CREATE_RESP, "ERR|need_account");
        return;
    }

    Profile prof;
    profiles_.get(uid, prof);
    if (prof.character.created) {
        server_.send_to(session.id(), S2C_CHAR_CREATE_RESP,
                        "ERR|already_exists");
        return;
    }

    CharacterInfo character;
    if (!parse_character_body(body, character)) {
        server_.send_to(session.id(), S2C_CHAR_CREATE_RESP,
                        "ERR|invalid_character");
        return;
    }

    prof.character = character;
    if (!profiles_.save(prof)) {
        server_.send_to(session.id(), S2C_CHAR_CREATE_RESP, "ERR|save_failed");
        return;
    }

    // 创建成功后，聊天/排行榜/玩家列表立即改用角色名。
    session.set_name(character.name);
    Player p;
    p.id = session.id();
    p.name = character.name;
    p.x = session.x();
    p.y = session.y();
    storage_.save(p);
    broadcast_player_list();

    server_.send_to(session.id(), S2C_CHAR_CREATE_RESP,
                    "OK|" + character.name);
    log("logic", "character created: " + character.name +
                     " (uid=" + std::to_string(uid) + ")");
}

// 发型编号末位是颜色。剪发和染色各自只能改变其中一项。
void GameLogic::handle_salon(Session& session, const std::string& body) {
    const auto uid = session.account_uid();
    auto reply = [&](const char* status, const std::string& value) {
        server_.send_to(session.id(), S2C_SALON_RESULT,
                        std::string(status) + "|" + std::to_string(uid) + "|" + value);
    };
    std::uint64_t hair = 0;
    if (!session.logged_in() || !uid || body.size() != 5 ||
        !parse_u64_text(body, hair) || hair % 10 > 7)
        return reply("ERR", "invalid");
    // 留出地图位置同步的移动余量，按 NPC 的实际站位核对服务。
    const bool cut = network_.near_point(session.id(), 100000104, 7, 182, 85);
    const bool dye = network_.near_point(session.id(), 100000104, -212, -27, 85);
    if (!cut && !dye) return reply("ERR", "location");
    Profile profile;
    if (!profiles_.get(uid, profile) || !profile.character.created)
        return reply("ERR", "character");
    auto& c = profile.character;
    // 与 MapHairSalon 的男女发型表一致，每款均有 8 个颜色。
    static constexpr int styles[2][12] = {
        {3000, 3002, 3003, 3004, 3005, 3006, 3011, 3012, 3013, 3016, 3019, 3020},
        {3100, 3101, 3102, 3103, 3104, 3105, 3106, 3107, 3109, 3113, 3115, 3118}
    };
    const auto& allowed = styles[c.female ? 1 : 0];
    if (std::find(std::begin(allowed), std::end(allowed), static_cast<int>(hair / 10)) == std::end(allowed) ||
        (cut && hair % 10 != c.hair_id % 10) || (dye && hair / 10 != c.hair_id / 10))
        return reply("ERR", "invalid");
    c.hair_id = static_cast<std::uint32_t>(hair);
    if (!profiles_.save(profile)) return reply("ERR", "storage");
    reply("OK", body);
}

void GameLogic::handle_save_char(Session& session, const std::string& body) {
    if (!session.logged_in()) {
        server_.send_to(session.id(), S2C_SAVE_CHAR_RESP, "ERR|not_logged_in");
        return;
    }
    const std::uint32_t uid = session.account_uid();
    if (uid == 0) {
        server_.send_to(session.id(), S2C_SAVE_CHAR_RESP, "ERR|guest account cannot save");
        return;
    }

    // body: level|exp|hp|maxHp|mp|maxMp|str|dex|int|luk|ap|job
    std::vector<std::string> f;
    {
        std::string cur;
        for (char ch : body) {
            if (ch == '|') {
                f.push_back(cur);
                cur.clear();
            } else {
                cur.push_back(ch);
            }
        }
        f.push_back(cur);
    }
    if (f.size() != 12 && f.size() != 15) {
        server_.send_to(session.id(), S2C_SAVE_CHAR_RESP, "ERR|bad_body");
        return;
    }

    auto read_i = [](const std::string& s, std::int64_t& out) -> bool {
        if (s.empty() || s.size() > 18) return false;
        std::int64_t v = 0;
        for (char ch : s) {
            if (ch < '0' || ch > '9') return false;
            v = v * 10 + static_cast<std::int64_t>(ch - '0');
        }
        out = v;
        return true;
    };

    std::uint64_t level = 0, exp = 0;
    std::int64_t hp = 0, max_hp = 0, mp = 0, max_mp = 0;
    std::int64_t str = 0, dex = 0, int_ = 0, luk = 0, ap = 0, job = 0;
    if (!parse_u64_text(f[0], level) || !parse_u64_text(f[1], exp) ||
        !read_i(f[2], hp) || !read_i(f[3], max_hp) ||
        !read_i(f[4], mp) || !read_i(f[5], max_mp) ||
        !read_i(f[6], str) || !read_i(f[7], dex) ||
        !read_i(f[8], int_) || !read_i(f[9], luk) ||
        !read_i(f[10], ap) || !read_i(f[11], job)) {
        server_.send_to(session.id(), S2C_SAVE_CHAR_RESP, "ERR|bad_number");
        return;
    }

    // 和 decode_character 同一套上限，防客户端乱报
    if (level < 1 || level > 200 || exp > 1000000000000ull ||
        max_hp < 1 || max_hp > 1000000 || max_mp < 1 || max_mp > 1000000 ||
        hp < 0 || hp > max_hp || mp < 0 || mp > max_mp ||
        str < 0 || str > 9999 || dex < 0 || dex > 9999 ||
        int_ < 0 || int_ > 9999 || luk < 0 || luk > 9999 ||
        ap < 0 || ap > 1000 || !valid_saved_job(job)) {
        server_.send_to(session.id(), S2C_SAVE_CHAR_RESP, "ERR|out_of_range");
        return;
    }

    Profile prof;
    if (!profiles_.get(uid, prof) || !prof.character.created) {
        server_.send_to(session.id(), S2C_SAVE_CHAR_RESP, "ERR|no_character");
        return;
    }

    // 允许保存已有高阶职业，普通存档请求不能用来转职或覆盖高阶职业。
    const auto old_job = prof.character.job;
    const bool beginner = old_job == 0 || old_job == 1000 || old_job == 2000 || old_job == 2001;
    if (job != old_job && !(beginner && level >= 10 && is_first_job(job))) {
        server_.send_to(session.id(), S2C_SAVE_CHAR_RESP, "ERR|job_mismatch");
        return;
    }

    // A normal save cannot skip straight to the cap via the old local GM button.
    if (level == 200 && prof.character.level < 199) {
        server_.send_to(session.id(), S2C_SAVE_CHAR_RESP, "ERR|level_jump");
        return;
    }

    // 只允许涨等级，不许倒退（防旧缓存覆盖新进度）
    if (level < prof.character.level) {
        server_.send_to(session.id(), S2C_SAVE_CHAR_RESP, "ERR|level_regress");
        return;
    }

    auto& c = prof.character;
    if (f.size() == 15 && !read_location(f, 12, c)) {
        server_.send_to(session.id(), S2C_SAVE_CHAR_RESP, "ERR|bad_location");
        return;
    }
    c.level = static_cast<std::uint32_t>(level);
    c.exp = exp;
    c.max_hp = static_cast<std::int32_t>(max_hp);
    c.hp = static_cast<std::int32_t>(hp);
    c.max_mp = static_cast<std::int32_t>(max_mp);
    c.mp = static_cast<std::int32_t>(mp);
    c.str = static_cast<std::int32_t>(str);
    c.dex = static_cast<std::int32_t>(dex);
    c.int_ = static_cast<std::int32_t>(int_);
    c.luk = static_cast<std::int32_t>(luk);
    c.ap = static_cast<std::int32_t>(ap);
    c.job = static_cast<std::int32_t>(job);

    if (!profiles_.save(prof)) {
        server_.send_to(session.id(), S2C_SAVE_CHAR_RESP, "ERR|storage error");
        return;
    }

    server_.send_to(session.id(), S2C_SAVE_CHAR_RESP,
                    "OK|" + std::to_string(c.level) + "|" + std::to_string(c.exp));
    log("logic", "save char: uid=" + std::to_string(uid) + " lv=" +
                     std::to_string(c.level) + " exp=" + std::to_string(c.exp));
}

void GameLogic::handle_rename(Session& session, const std::string& body) {
    if (!session.logged_in()) {
        server_.send_to(session.id(), S2C_RENAME_RESP, "ERR|not_logged_in");
        return;
    }
    const std::uint32_t uid = session.account_uid();
    if (uid == 0) {
        server_.send_to(session.id(), S2C_RENAME_RESP,
                        "ERR|guest account cannot rename");
        return;
    }

    const std::string name = body;
    if (!valid_character_name(name)) {
        server_.send_to(session.id(), S2C_RENAME_RESP, "ERR|invalid nickname");
        return;
    }

    Profile prof;
    if (!profiles_.get(uid, prof) || !prof.character.created) {
        server_.send_to(session.id(), S2C_RENAME_RESP, "ERR|no_character");
        return;
    }

    prof.character.name = name;
    if (!profiles_.save(prof)) {
        server_.send_to(session.id(), S2C_RENAME_RESP, "ERR|storage error");
        return;
    }

    session.set_name(name);
    Player p;
    p.id = session.id();
    p.name = name;
    p.x = session.x();
    p.y = session.y();
    storage_.save(p);
    broadcast_player_list();

    server_.send_to(session.id(), S2C_RENAME_RESP, "OK|" + name);
    log("logic", "renamed: uid=" + std::to_string(uid) + " -> " + name);
}

// Character request parsing

namespace {

std::vector<std::string> split_char(const std::string& s, char sep) {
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

bool parse_u32(const std::string& s, std::uint32_t& out) {
    if (s.empty() || s.size() > 10) return false;
    std::uint32_t v = 0;
    for (char ch : s) {
        if (ch < '0' || ch > '9') return false;
        v = v * 10 + static_cast<std::uint32_t>(ch - '0');
    }
    out = v;
    return true;
}

// 创角包 body：21 段竖线分隔，顺序与 encode_character 一致。
// name|female|face|hair|coat|pants|shoes|weapon|level|exp|hp|maxHp|mp|maxMp|str|dex|int|luk|ap|job|fame
bool parse_character_body(const std::string& body, CharacterInfo& out) {
    const auto f = split_char(body, '|');
    if (f.size() != 21) return false;
    if (!valid_character_name(f[0])) return false;

    std::uint32_t female = 0;
    std::uint32_t face = 0, hair = 0, coat = 0, pants = 0, shoes = 0, weapon = 0;
    std::uint32_t level = 0, exp_low = 0;
    std::uint32_t hp = 0, max_hp = 0, mp = 0, max_mp = 0;
    std::uint32_t str = 0, dex = 0, int_ = 0, luk = 0;
    std::uint32_t ap = 0, job = 0, fame = 0;
    if (!parse_u32(f[1], female) || !parse_u32(f[2], face) ||
        !parse_u32(f[3], hair) || !parse_u32(f[4], coat) ||
        !parse_u32(f[5], pants) || !parse_u32(f[6], shoes) ||
        !parse_u32(f[7], weapon) || !parse_u32(f[8], level) ||
        !parse_u32(f[9], exp_low) || !parse_u32(f[10], hp) ||
        !parse_u32(f[11], max_hp) || !parse_u32(f[12], mp) ||
        !parse_u32(f[13], max_mp) || !parse_u32(f[14], str) ||
        !parse_u32(f[15], dex) || !parse_u32(f[16], int_) ||
        !parse_u32(f[17], luk) || !parse_u32(f[18], ap) ||
        !parse_u32(f[19], job) || !parse_u32(f[20], fame)) {
        return false;
    }

    if (female > 1 || face == 0 || hair == 0 || coat == 0 || pants == 0 ||
        shoes == 0 || weapon == 0) {
        return false;
    }
    if (level < 1 || level > 200) return false;
    if (max_hp < 1 || max_hp > 1000000 || hp > max_hp) return false;
    if (max_mp < 1 || max_mp > 1000000 || mp > max_mp) return false;
    if (str > 9999 || dex > 9999 || int_ > 9999 || luk > 9999) return false;
    if (level != 10 || !is_first_job(job) || exp_low != 0 || ap != 0 || fame != 0) return false;
    if (str + dex + int_ + luk != 70 || hp != max_hp || mp != max_mp ||
        max_hp > 300 || max_mp > 250) return false;

    CharacterInfo c;
    c.created = true;
    c.name = f[0];
    c.female = (female == 1);
    c.face_id = face;
    c.hair_id = hair;
    c.coat_id = coat;
    c.pants_id = pants;
    c.shoes_id = shoes;
    c.weapon_id = weapon;
    c.level = level;
    c.exp = exp_low;
    c.hp = static_cast<std::int32_t>(hp);
    c.max_hp = static_cast<std::int32_t>(max_hp);
    c.mp = static_cast<std::int32_t>(mp);
    c.max_mp = static_cast<std::int32_t>(max_mp);
    c.str = static_cast<std::int32_t>(str);
    c.dex = static_cast<std::int32_t>(dex);
    c.int_ = static_cast<std::int32_t>(int_);
    c.luk = static_cast<std::int32_t>(luk);
    c.ap = static_cast<std::int32_t>(ap);
    c.job = static_cast<std::int32_t>(job);
    c.fame = static_cast<std::int32_t>(fame);
    out = c;
    return true;
}

}  // namespace

void GameLogic::on_disconnect(Session& session) {
    network_.disconnect(session.id());
    if (session.logged_in()) {
        storage_.remove(session.id());
        server_.broadcast(S2C_NOTIFY, session.name() + " left");
        broadcast_player_list();
    }
}

}  // namespace net
