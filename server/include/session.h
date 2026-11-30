#pragma once

#include <cstdint>
#include <string>

#include "common.h"

namespace net {

// 一条连接 = 一个 Session。单线程事件循环, 无需加锁。
class Session {
public:
    Session(socket_t fd, std::uint32_t id) : fd_(fd), id_(id) {}

    socket_t fd() const { return fd_; }
    std::uint32_t id() const { return id_; }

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

private:
    socket_t fd_;
    std::uint32_t id_;
    std::string name_;
    float x_ = 0.0f;
    float y_ = 0.0f;
    bool logged_in_ = false;
    std::uint32_t account_uid_ = 0;
    std::string in_buf_;
    std::string out_buf_;
};

}  // namespace net
