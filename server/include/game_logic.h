#pragma once

#include <cstdint>
#include <ctime>
#include <random>
#include <string>
#include <unordered_map>
#include <unordered_set>

#include "account_store.h"
#include "dispatcher.h"
#include "profile_store.h"
#include "storage.h"
#include "tcp_server.h"
#include "map_network.h"

namespace net {

// 游戏逻辑层: 不碰 socket, 只处理命令并调用 server 回包/广播。
// 真正拆分进程时, 这里的 handler 改成投递到逻辑服队列即可, 代码无需重写。
class GameLogic {
public:
    GameLogic(TcpServer& server, IStorage& storage, AccountStore& accounts,
              ProfileStore& profiles);

    void register_handlers(Dispatcher& dispatcher);
    void on_disconnect(Session& session);

private:
    void handle_login(Session& session, const std::string& body);
    void handle_register(Session& session, const std::string& body);
    void handle_account_login(Session& session, const std::string& body);
    void handle_chat(Session& session, const std::string& body);
    void handle_move(Session& session, const std::string& body);
    void handle_ping(Session& session, const std::string& body);
    void handle_fish_cast(Session& session, const std::string& body);
    void handle_fish_settle(Session& session, const std::string& body);
    void handle_bag_query(Session& session, const std::string& body);
    void handle_fish_sell(Session& session, const std::string& body);
    void handle_version_query(Session& session, const std::string& body);
    void handle_character_query(Session& session, const std::string& body);
    void handle_character_create(Session& session, const std::string& body);
    void handle_rename(Session& session, const std::string& body);
    void handle_save_char(Session& session, const std::string& body);
    // 解析 "用户名|密码"，分隔符前为用户名，其后全部为密码（密码禁含 |）
    static bool split_credentials(const std::string& body, std::string& user,
                                  std::string& pass);
    // 账号/游客登录成功后的公共处理：置状态 + 广播上线
    void complete_login(Session& session, const std::string& name,
                        std::uint32_t uid);
    void broadcast_player_list();

    // 进行中的钓鱼：抛竿时就把结果抽好，结算只校验时间是否真的到了。
    // 随机结果提前定死，客户端反复抛竿也改不了这一竿的渔获。
    struct CastState {
        std::int64_t cast_at = 0;    // 服务器时间戳（秒）
        int wait_seconds = 0;        // 本竿需要等待的秒数
        std::uint32_t fish_id = 0;
        std::uint8_t stars = 0;
        std::uint16_t len_cm10 = 0;  // 这一条的体长（0.1cm），抛竿时就定死
    };

    // 按等待时长决定星级池：等得越久，越可能出高星鱼。
    std::uint8_t roll_stars(int wait_seconds);
    std::uint32_t pick_fish_of_stars(std::uint8_t stars);

    TcpServer& server_;
    MapNetwork network_;
    IStorage& storage_;
    AccountStore& accounts_;
    ProfileStore& profiles_;
    std::unordered_map<std::uint32_t, CastState> casts_;  // uid -> 进行中
    std::mt19937 rng_;
    // 每竿等待秒数的随机区间。默认 60~300 秒（1~5 分钟），
    // 可用环境变量 LLGAME_FISH_WAIT_MIN / MAX 覆盖（联调与调数值用）。
    int wait_min_ = 60;
    int wait_max_ = 300;

    // ---- 客户端版本推送 ----
    // 发版时只改 update.txt（默认 server 工作目录下），服务端按 mtime 热加载，
    // 不用重启进程。登录成功和心跳各推一次，在线玩家一分钟内就能收到。
    struct UpdateInfo {
        std::string version;   // 最新版本号，空 = 没登记
        std::string url;       // win64 zip 直链
        std::string notes;     // 更新说明（已把换行转义成 \n）
        bool forced = false;   // 强制更新
    };

    void reload_update_info();
    void push_version_info(Session& session);

    UpdateInfo update_;
    std::string update_file_;
    std::time_t update_file_mtime_ = 0;
    std::int64_t last_push_at_ = 0;                       // 上次广播版本的时间
    std::unordered_set<std::uint32_t> pushed_uids_;       // 已经推过的 uid
};

}  // namespace net
