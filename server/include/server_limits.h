#pragma once

#include <cstddef>
#include <cstdint>
#include <string>
#include <cstdlib>  // 放在 <string> 之后：MinGW 的 stdlib.h 会间接包含 <string>

namespace net {

// 服务端防护参数。默认值适合示例/小服；正式上线按实际压测调整。
struct Limits {
    std::size_t max_sessions = 200;              // 全局最大在线连接
    std::size_t max_connections_per_ip = 5;      // 单 IP 最大连接（防小号刷连接）
    std::size_t max_messages_per_second = 40;    // 单连接每秒最大包数（滑动 1 秒窗口）
    std::size_t max_violations = 5;              // 超限累计次数，超过则断开
    int heartbeat_timeout_seconds = 60;          // 多久没有任何收包就踢下线
    std::size_t max_pending_bytes = 512 * 1024;  // 收包缓冲上限（防慢速粘包攻击）
    std::size_t max_out_bytes = 2 * 1024 * 1024; // 发包缓冲上限（防慢客户端堆积）

    // 通过环境变量覆盖，便于不改代码调参 / 做压测。
    // LLGAME_MAX_SESSIONS / LLGAME_MAX_IP_CONN / LLGAME_MSG_PER_SEC
    // LLGAME_MAX_VIOLATIONS / LLGAME_HEARTBEAT_SEC
    // LLGAME_MAX_PENDING_KB / LLGAME_MAX_OUT_KB
    static Limits from_env() {
        Limits l;
        l.max_sessions = env_size("LLGAME_MAX_SESSIONS", l.max_sessions);
        l.max_connections_per_ip =
            env_size("LLGAME_MAX_IP_CONN", l.max_connections_per_ip);
        l.max_messages_per_second =
            env_size("LLGAME_MSG_PER_SEC", l.max_messages_per_second);
        l.max_violations = env_size("LLGAME_MAX_VIOLATIONS", l.max_violations);
        l.heartbeat_timeout_seconds =
            static_cast<int>(env_size("LLGAME_HEARTBEAT_SEC",
                                      static_cast<std::size_t>(
                                          l.heartbeat_timeout_seconds)));
        l.max_pending_bytes =
            env_size("LLGAME_MAX_PENDING_KB",
                     l.max_pending_bytes / 1024) * 1024;
        l.max_out_bytes =
            env_size("LLGAME_MAX_OUT_KB", l.max_out_bytes / 1024) * 1024;
        return l;
    }

    std::string describe() const {
        return "limits: sessions=" + std::to_string(max_sessions) +
               ", per_ip=" + std::to_string(max_connections_per_ip) +
               ", msg/s=" + std::to_string(max_messages_per_second) +
               ", violations=" + std::to_string(max_violations) +
               ", heartbeat=" + std::to_string(heartbeat_timeout_seconds) +
               "s, in_buf=" + std::to_string(max_pending_bytes / 1024) +
               "KB, out_buf=" + std::to_string(max_out_bytes / 1024) + "KB";
    }

private:
    static std::size_t env_size(const char* name, std::size_t def) {
        const char* v = ::getenv(name);
        if (v == nullptr || *v == '\0') {
            return def;
        }
        const long parsed = ::strtol(v, nullptr, 10);
        return parsed > 0 ? static_cast<std::size_t>(parsed) : def;
    }
};

}  // namespace net
