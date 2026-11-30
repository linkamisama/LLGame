#pragma once

#include <chrono>
#include <cstdint>
#include <string>

#include "common.h"

namespace net {

// 一条连接 = 一个 Session。单线程事件循环, 无需加锁。
class Session {
public:
    using Clock = std::chrono::steady_clock;

    Session(socket_t fd, std::uint32_t id, std::uint32_t ip = 0)
        : fd_(fd),
          id_(id),
          ip_(ip),
          last_activity_(Clock::now()),
          window_start_(last_activity_) {}

    socket_t fd() const { return fd_; }
    std::uint32_t id() const { return id_; }
    std::uint32_t ip() const { return ip_; }

    std::string& in_buf() { return in_buf_; }
    std::string& out_buf() { return out_buf_; }

    void set_name(const std::string& name) { name_ = name; }
    const std::string& name() const { return name_; }

    void set_pos(float x, float y) {
        x_ = x;
        y_ = y;
    }
    float x() const { return x_; }
    float y() const { return y_; }

    bool logged_in() const { return logged_in_; }
    void set_logged_in(bool v) { logged_in_ = v; }

    // 账号登录后记录 uid（游客登录为 0）
    std::uint32_t account_uid() const { return account_uid_; }
    void set_account_uid(std::uint32_t uid) { account_uid_ = uid; }

    // 任何收到的数据都算一次活动，用于心跳超时判定
    void touch(Clock::time_point now) { last_activity_ = now; }
    Clock::time_point last_activity() const { return last_activity_; }

    // 每秒消息配额：超过 max_per_second 的包会被丢弃（而不是直接断线）
    bool consume_message_quota(Clock::time_point now,
                               std::size_t max_per_second) {
        if (now - window_start_ >= std::chrono::seconds(1)) {
            window_start_ = now;
            window_count_ = 0;
        }
        ++window_count_;
        return window_count_ <= max_per_second;
    }

    std::size_t add_violation() { return ++violations_; }
    std::size_t violations() const { return violations_; }

private:
    socket_t fd_;
    std::uint32_t id_;
    std::uint32_t ip_;  // 网络字节序 IPv4，仅用于同 IP 计数
    std::string name_;
    float x_ = 0.0f;
    float y_ = 0.0f;
    bool logged_in_ = false;
    std::uint32_t account_uid_ = 0;

    Clock::time_point last_activity_;
    Clock::time_point window_start_;
    std::size_t window_count_ = 0;
    std::size_t violations_ = 0;

    std::string in_buf_;
    std::string out_buf_;
};

}  // namespace net
