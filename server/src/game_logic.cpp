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
    if (session.logged_in()) {
        // 断线即作废进行中的这一竿：重连后重新抛，避免残留状态占着 uid
        if (session.account_uid() != 0) casts_.erase(session.account_uid());
        storage_.remove(session.id());
        server_.broadcast(S2C_NOTIFY, session.name() + " left");
        broadcast_player_list();
    }
}

}  // namespace net
