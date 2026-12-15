#include "game_logic.h"

#include <cstdlib>
#include <ctime>
#include <exception>
#include <fstream>
#include <sstream>
#include <utility>
#include <vector>

#include <sys/stat.h>

#include "fish_catalog.h"
#include "packet.h"

namespace net {

namespace {

int env_int(const char* name, int def) {
    const char* v = std::getenv(name);
    if (v == nullptr || *v == '\0') return def;
    const int n = std::atoi(v);
    return n > 0 ? n : def;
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
    wait_min_ = env_int("LLGAME_FISH_WAIT_MIN", 60);
    wait_max_ = env_int("LLGAME_FISH_WAIT_MAX", 300);
    if (wait_max_ < wait_min_) wait_max_ = wait_min_;
    log("fish", "wait window " + std::to_string(wait_min_) + "-" +
                    std::to_string(wait_max_) + "s");

    // 版本推送的登记文件：发版时覆盖它即可，进程不用重启
    const char* update_file = std::getenv("LLGAME_UPDATE_FILE");
    update_file_ = (update_file != nullptr && *update_file != '\0')
                       ? update_file
                       : "update.txt";
    reload_update_info();
    if (update_.version.empty()) {
        log("update", "no version registered (" + update_file_ + ")");
    } else {
        log("update", "latest " + update_.version + (update_.forced ? " (forced)" : "") +
                          " -> " + update_.url);
    }
}

// 版本登记文件格式（一行，竖线分隔）：
//   1.2.5|https://.../LLClient_v1.2.5_win64.zip|修复图鉴显示\n新增版本推送|0
// notes 里用字面量 \n 表示换行；forced=1 表示客户端必须更新。
void GameLogic::reload_update_info() {
    struct stat st;
    if (stat(update_file_.c_str(), &st) != 0) {
        if (!update_.version.empty()) {
            log("update", "update file removed, clear version");
            update_ = UpdateInfo{};
        }
        update_file_mtime_ = 0;
        return;
    }
    if (st.st_mtime == update_file_mtime_) return;   // 没改过就不重读
    update_file_mtime_ = st.st_mtime;

    std::ifstream in(update_file_);
    if (!in) return;

    UpdateInfo info;
    std::string line;
    while (std::getline(in, line)) {
        if (!line.empty() && line.back() == '\r') line.pop_back();
        if (line.empty() || line[0] == '#') continue;

        // version|url|notes|forced，按 | 切成最多 4 段
        std::vector<std::string> f;
        std::size_t start = 0;
        while (f.size() < 3) {
            const std::size_t sep = line.find('|', start);
            if (sep == std::string::npos) break;
            f.push_back(line.substr(start, sep - start));
            start = sep + 1;
        }
        f.push_back(line.substr(start));

        info.version = f[0];
        if (f.size() > 1) info.url = f[1];
        if (f.size() > 2) info.notes = f[2];
        if (f.size() > 3) info.forced = (f[3] == "1" || f[3] == "true");
        break;   // 只认第一行有效内容
    }
    update_ = info;
    pushed_uids_.clear();   // 版本变了，重新推给在线玩家
}

void GameLogic::handle_version_query(Session& session,
                                     const std::string& /*body*/) {
    reload_update_info();
    push_version_info(session);
}

void GameLogic::push_version_info(Session& session) {
    const std::string body = "OK|" + update_.version + "|" + update_.url + "|" +
                             update_.notes + "|" + (update_.forced ? "1" : "0");
    server_.send_to(session.id(), S2C_VERSION_INFO, body);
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
    d.on(C2S_CHAT, std::bind(&GameLogic::handle_chat, this, _1, _2));
    d.on(C2S_MOVE, std::bind(&GameLogic::handle_move, this, _1, _2));
    d.on(C2S_PING, std::bind(&GameLogic::handle_ping, this, _1, _2));
    d.on(C2S_FISH_CAST, std::bind(&GameLogic::handle_fish_cast, this, _1, _2));
    d.on(C2S_FISH_SETTLE,
         std::bind(&GameLogic::handle_fish_settle, this, _1, _2));
    d.on(C2S_BAG_QUERY, std::bind(&GameLogic::handle_bag_query, this, _1, _2));
    d.on(C2S_FISH_SELL, std::bind(&GameLogic::handle_fish_sell, this, _1, _2));
    d.on(C2S_VERSION_QUERY,
         std::bind(&GameLogic::handle_version_query, this, _1, _2));
    d.on(C2S_CHAR_QUERY,
         std::bind(&GameLogic::handle_character_query, this, _1, _2));
    d.on(C2S_CHAR_CREATE,
         std::bind(&GameLogic::handle_character_create, this, _1, _2));
    d.on(C2S_RENAME,
         std::bind(&GameLogic::handle_rename, this, _1, _2));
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
    // 有角色的账号用角色名作为游戏内显示名；没有角色时先用账号名占位，
    // 客户端创角成功后会再通过 C2S_CHAR_CREATE 把 session name 换掉。
    std::string display_name = name;
    if (uid != 0) {
        Profile prof;
        if (profiles_.get(uid, prof) && prof.character.created &&
            !prof.character.name.empty()) {
            display_name = prof.character.name;
        }
    }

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
    reload_update_info();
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
    Profile prof;
    const bool has_character = profiles_.get(uid, prof) && prof.character.created;
    // 第 4 段固定为 GM 标记（注册账号一律 0），第 5 段告诉客户端有没有角色。
    server_.send_to(session.id(), S2C_REGISTER_RESP,
                    "OK|" + std::to_string(uid) + "|" + user + "|0|" +
                        (has_character ? "1" : "0"));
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
                    "OK|" + std::to_string(uid) + "|" + user + "|0|" +
                        (has_character ? "1" : "0"));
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

    // 心跳顺带巡检版本文件：发版后最多一分钟，在线玩家就会收到推送，
    // 不用等他们重登。只在这 60 秒窗口里 stat 一次文件，开销可忽略。
    const std::int64_t now = static_cast<std::int64_t>(std::time(nullptr));
    if (now - last_push_at_ < 60) return;
    last_push_at_ = now;

    const std::string before = update_.version + (update_.forced ? "!1" : "!0");
    const std::time_t before_mtime = update_file_mtime_;
    reload_update_info();
    const std::string after = update_.version + (update_.forced ? "!1" : "!0");
    if (after == before && update_file_mtime_ == before_mtime) return;
    if (update_.version.empty()) return;   // 撤掉版本时不用广播

    log("update", "version changed -> " + update_.version + ", broadcasting");
    server_.broadcast(S2C_VERSION_INFO,
                      "OK|" + update_.version + "|" + update_.url + "|" +
                          update_.notes + "|" + (update_.forced ? "1" : "0"));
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
    if ((job > 100 || prof.character.job > 100) && job != prof.character.job) {
        server_.send_to(session.id(), S2C_SAVE_CHAR_RESP, "ERR|job_mismatch");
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

// ---------------------------------------------------------------- 钓鱼与背包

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

std::uint8_t fish_stars_of(std::uint32_t id) {
    for (int i = 0; i < kFishCatalogSize; ++i) {
        if (kFishCatalog[i].id == id) return kFishCatalog[i].stars;
    }
    return 1;
}

// 单条的体长（0.1cm）。同种鱼每次钓到的个体都不一样；12% 概率出「大物」，
// 比该星级常规上限再大 15%~35%，这样背包里同种鱼的长度才有比较的乐趣。
std::uint16_t roll_len_cm10(std::mt19937& rng, std::uint8_t stars) {
    int lo = 0, hi = 0;
    fish_len_bounds(stars, lo, hi);
    std::uniform_int_distribution<int> body(lo, hi);
    int cm = body(rng);

    std::uniform_int_distribution<int> luck(0, 99);
    if (luck(rng) < 12) {
        std::uniform_int_distribution<int> up(115, 135);
        cm = cm * up(rng) / 100;
    }

    std::uniform_int_distribution<int> frac(0, 9);
    return static_cast<std::uint16_t>(cm * 10 + frac(rng));
}

std::int64_t now_seconds() {
    return static_cast<std::int64_t>(std::time(nullptr));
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
    if (ap > 1000 || job > 100 || fame > 1000) return false;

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

std::uint8_t GameLogic::roll_stars(int wait_seconds) {
    // 等待越久，池子里高星占比越高。5 星最早要等满 210 秒才会出现。
    struct Row {
        std::uint8_t stars;
        int weight;
    };
    std::vector<Row> table;
    if (wait_seconds < 90) {
        table = {{1, 70}, {2, 30}};
    } else if (wait_seconds < 150) {
        table = {{1, 45}, {2, 35}, {3, 20}};
    } else if (wait_seconds < 210) {
        table = {{2, 40}, {3, 35}, {4, 25}};
    } else if (wait_seconds < 270) {
        table = {{3, 40}, {4, 35}, {5, 25}};
    } else {
        table = {{4, 45}, {5, 55}};
    }

    int total = 0;
    for (const Row& r : table) total += r.weight;
    std::uniform_int_distribution<int> dist(1, total);
    int v = dist(rng_);
    for (const Row& r : table) {
        v -= r.weight;
        if (v <= 0) return r.stars;
    }
    return table.back().stars;
}

std::uint32_t GameLogic::pick_fish_of_stars(std::uint8_t stars) {
    std::vector<std::uint32_t> pool;
    for (int i = 0; i < kFishCatalogSize; ++i) {
        if (kFishCatalog[i].stars == stars) pool.push_back(kFishCatalog[i].id);
    }
    if (pool.empty()) return kFishCatalog[0].id;
    std::uniform_int_distribution<std::size_t> dist(0, pool.size() - 1);
    return pool[dist(rng_)];
}

void GameLogic::handle_fish_cast(Session& session, const std::string& /*body*/) {
    if (!session.logged_in()) {
        server_.send_to(session.id(), S2C_FISH_CAST_RESP, "ERR|not_logged_in");
        return;
    }
    const std::uint32_t uid = session.account_uid();
    if (uid == 0) {
        // 游客没有账号档案，钓到的鱼无处可存
        server_.send_to(session.id(), S2C_FISH_CAST_RESP, "ERR|need_account");
        return;
    }

    Profile prof;
    profiles_.get(uid, prof);
    const std::int64_t now = now_seconds();

    // 上一竿还没结算：复用，不重新随机。否则玩家反复抛竿就能刷到想要的鱼。
    const auto it = casts_.find(uid);
    if (it != casts_.end()) {
        std::int64_t remain = it->second.wait_seconds - (now - it->second.cast_at);
        if (remain < 0) remain = 0;
        std::ostringstream oss;
        oss << "OK|" << remain << '|' << prof.coins << "|1";
        server_.send_to(session.id(), S2C_FISH_CAST_RESP, oss.str());
        return;
    }

    std::uniform_int_distribution<int> wait_dist(wait_min_, wait_max_);
    const int wait = wait_dist(rng_);
    const std::uint8_t stars = roll_stars(wait);

    CastState st;
    st.cast_at = now;
    st.wait_seconds = wait;
    st.stars = stars;
    st.fish_id = pick_fish_of_stars(stars);
    st.len_cm10 = roll_len_cm10(rng_, stars);
    casts_[uid] = st;

    std::ostringstream oss;
    oss << "OK|" << wait << '|' << prof.coins << "|0";
    server_.send_to(session.id(), S2C_FISH_CAST_RESP, oss.str());
    log("fish", session.name() + " cast, wait=" + std::to_string(wait) +
                    "s target=" + std::to_string(st.fish_id) + " len=" +
                    std::to_string(st.len_cm10 / 10) + "cm");
}

void GameLogic::handle_fish_settle(Session& session,
                                   const std::string& /*body*/) {
    if (!session.logged_in()) {
        server_.send_to(session.id(), S2C_FISH_RESULT, "ERR|not_logged_in");
        return;
    }
    const std::uint32_t uid = session.account_uid();
    if (uid == 0) {
        server_.send_to(session.id(), S2C_FISH_RESULT, "ERR|need_account");
        return;
    }

    const auto it = casts_.find(uid);
    if (it == casts_.end()) {
        server_.send_to(session.id(), S2C_FISH_RESULT, "ERR|no_cast");
        return;
    }

    // 时间以服务器为准：客户端改本地时钟、提前点结算都拿不到鱼。
    const std::int64_t elapsed = now_seconds() - it->second.cast_at;
    if (elapsed < it->second.wait_seconds) {
        const std::int64_t remain = it->second.wait_seconds - elapsed;
        server_.send_to(session.id(), S2C_FISH_RESULT,
                        "ERR|too_soon|" + std::to_string(remain));
        return;
    }

    const CastState st = it->second;

    Profile prof;
    profiles_.get(uid, prof);

    // 背包：这一竿就是一条新实例，长度/时间都独立于同种的其它条
    FishInstance fish;
    fish.inst = prof.alloc_inst();
    fish.fish_id = st.fish_id;
    fish.len_cm10 = st.len_cm10;
    fish.caught_ts = now_seconds();
    prof.bag.push_back(fish);

    // 图鉴：只累计历史，卖鱼永远不动这里
    FishEntry& entry = prof.dex[st.fish_id];
    const bool is_new = entry.count == 0;
    const bool is_record = st.len_cm10 > entry.max_len_cm10;
    entry.count += 1;
    if (entry.first_ts == 0) entry.first_ts = fish.caught_ts;
    if (is_record) entry.max_len_cm10 = st.len_cm10;

    if (!profiles_.save(prof)) {
        // 落盘失败就不发鱼，保留这一竿让客户端重试，避免"钓到但没存"
        server_.send_to(session.id(), S2C_FISH_RESULT, "ERR|save_failed");
        return;
    }
    casts_.erase(it);

    std::ostringstream oss;
    oss << "OK|" << st.fish_id << '|' << static_cast<int>(st.stars) << '|'
        << (is_new ? 1 : 0) << '|' << prof.coins << '|'
        << prof.total_caught() << '|' << fish.inst << '|' << st.len_cm10 << '|'
        << entry.max_len_cm10 << '|' << (is_record ? 1 : 0);
    server_.send_to(session.id(), S2C_FISH_RESULT, oss.str());
    log("fish", session.name() + " settled " + std::to_string(st.fish_id) +
                    " (" + std::to_string(st.stars) + "star, " +
                    std::to_string(st.len_cm10 / 10) + "." +
                    std::to_string(st.len_cm10 % 10) + "cm)" +
                    (is_new ? " NEW" : "") + (is_record ? " RECORD" : ""));
}

void GameLogic::handle_bag_query(Session& session, const std::string& /*body*/) {
    if (!session.logged_in()) {
        server_.send_to(session.id(), S2C_BAG_DATA, "ERR|not_logged_in");
        return;
    }
    const std::uint32_t uid = session.account_uid();
    if (uid == 0) {
        server_.send_to(session.id(), S2C_BAG_DATA, "ERR|need_account");
        return;
    }

    Profile prof;
    profiles_.get(uid, prof);

    std::ostringstream oss;
    oss << "OK|" << prof.coins << '|';
    bool first = true;
    for (const auto& kv : prof.dex) {
        if (!first) oss << ';';
        first = false;
        oss << kv.first << ':' << kv.second.count << ':' << kv.second.first_ts
            << ':' << kv.second.max_len_cm10;
    }
    oss << '|';
    first = true;
    for (const auto& f : prof.bag) {
        if (!first) oss << ';';
        first = false;
        oss << f.inst << ':' << f.fish_id << ':' << f.len_cm10 << ':'
            << f.caught_ts;
    }
    server_.send_to(session.id(), S2C_BAG_DATA, oss.str());
}

void GameLogic::handle_fish_sell(Session& session, const std::string& body) {
    if (!session.logged_in()) {
        server_.send_to(session.id(), S2C_FISH_SELL_RESP, "ERR|not_logged_in");
        return;
    }
    const std::uint32_t uid = session.account_uid();
    if (uid == 0) {
        server_.send_to(session.id(), S2C_FISH_SELL_RESP, "ERR|need_account");
        return;
    }

    Profile prof;
    profiles_.get(uid, prof);

    std::int64_t gained = 0;
    std::uint32_t sold = 0;

    if (body == "all") {
        // 卖掉整个背包。图鉴是历史记录，这里一条都不动。
        for (const auto& f : prof.bag) {
            gained += fish_price(fish_stars_of(f.fish_id));
            ++sold;
        }
        prof.bag.clear();
    } else {
        const auto parts = split_char(body, '|');
        if (parts.size() < 2) {
            server_.send_to(session.id(), S2C_FISH_SELL_RESP, "ERR|bad_request");
            return;
        }

        if (parts[0] == "inst") {
            // 卖指定的一条实例（背包里点哪条卖哪条）
            std::uint32_t inst = 0;
            if (!parse_u32(parts[1], inst) || inst == 0) {
                server_.send_to(session.id(), S2C_FISH_SELL_RESP,
                                "ERR|bad_request");
                return;
            }
            bool found = false;
            for (auto it = prof.bag.begin(); it != prof.bag.end(); ++it) {
                if (it->inst != inst) continue;
                gained = fish_price(fish_stars_of(it->fish_id));
                sold = 1;
                prof.bag.erase(it);
                found = true;
                break;
            }
            if (!found) {
                server_.send_to(session.id(), S2C_FISH_SELL_RESP,
                                "ERR|not_owned");
                return;
            }
        } else {
            // 老接口：按种类卖最早钓到的 count 条
            std::uint32_t id = 0;
            std::uint32_t count = 0;
            if (!parse_u32(parts[0], id) || !parse_u32(parts[1], count) ||
                count == 0) {
                server_.send_to(session.id(), S2C_FISH_SELL_RESP,
                                "ERR|bad_request");
                return;
            }
            const std::int64_t price = fish_price(fish_stars_of(id));
            for (auto it = prof.bag.begin();
                 it != prof.bag.end() && sold < count;) {
                if (it->fish_id == id) {
                    gained += price;
                    ++sold;
                    it = prof.bag.erase(it);
                } else {
                    ++it;
                }
            }
            if (sold == 0) {
                server_.send_to(session.id(), S2C_FISH_SELL_RESP,
                                "ERR|not_owned");
                return;
            }
        }
    }

    if (gained <= 0 || sold == 0) {
        server_.send_to(session.id(), S2C_FISH_SELL_RESP, "ERR|nothing_to_sell");
        return;
    }

    prof.coins += gained;
    if (!profiles_.save(prof)) {
        server_.send_to(session.id(), S2C_FISH_SELL_RESP, "ERR|save_failed");
        return;
    }

    std::ostringstream oss;
    oss << "OK|" << gained << '|' << prof.coins << '|' << sold;
    server_.send_to(session.id(), S2C_FISH_SELL_RESP, oss.str());
    log("fish", session.name() + " sold " + std::to_string(sold) +
                    " for " + std::to_string(gained));
}

void GameLogic::on_disconnect(Session& session) {
    network_.disconnect(session.id());
    if (session.logged_in()) {
        // 断线即作废进行中的这一竿：重连后重新抛，避免残留状态占着 uid
        if (session.account_uid() != 0) casts_.erase(session.account_uid());
        storage_.remove(session.id());
        server_.broadcast(S2C_NOTIFY, session.name() + " left");
        broadcast_player_list();
    }
}

}  // namespace net
