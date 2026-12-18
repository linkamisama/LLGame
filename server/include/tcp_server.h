#pragma once

#include <chrono>
#include <cstdint>
#include <functional>
#include <memory>
#include <string>
#include <unordered_map>
#include <vector>

#include "common.h"
#include "dispatcher.h"
#include "server_limits.h"
#include "session.h"

namespace net {

// 单线程 select 网络层: 负责 accept / recv / send / 拆包, 不处理任何业务。
// 这是"网关 + 逻辑"尚未拆分时的最简形态, 后续可把 dispatch 换成写队列转发。
class TcpServer {
public:
    using CloseCallback = std::function<void(Session&)>;

    TcpServer(std::uint16_t port, const Dispatcher& dispatcher,
              Limits limits = Limits{});
    ~TcpServer();

    bool init();
    void run();
    void on_tick(std::function<void()> tick) { ticks_.push_back(std::move(tick)); }

    void on_close(CloseCallback cb) { on_close_ = std::move(cb); }
    const Limits& limits() const { return limits_; }

    // 广播给所有已连接会话 (可排除指定 id)
    void broadcast(std::uint16_t cmd, const std::string& body,
                   std::uint32_t exclude_id = 0);

    void send_matching(std::uint16_t cmd, const std::string& body,
                       const std::function<bool(const Session&)>& matches) {
        for (const auto& entry : sessions_)
            if (matches(*entry.second)) send_to(entry.first, cmd, body);
    }

    // 点对点发送 (用于登录响应等)
    void send_to(std::uint32_t session_id, std::uint16_t cmd,
                 const std::string& body);

private:
    void handle_accept();
    void handle_read(Session& session);
    void handle_write(Session& session);
    void close_session(std::uint32_t id);
    void check_timeouts(std::chrono::steady_clock::time_point now);
    void reject(socket_t fd, const std::string& reason);
    bool allowed_before_login(std::uint16_t cmd) const;

    std::uint16_t port_;
    socket_t listen_fd_ = kInvalidSocket;
    const Dispatcher& dispatcher_;
    Limits limits_;
    bool running_ = false;

    std::unordered_map<std::uint32_t, std::unique_ptr<Session>> sessions_;
    std::uint32_t next_id_ = 1;

    CloseCallback on_close_;
    std::vector<std::function<void()>> ticks_;
};

}  // namespace net
