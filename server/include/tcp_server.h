#pragma once

#include <cstdint>
#include <functional>
#include <memory>
#include <string>
#include <unordered_map>

#include "common.h"
#include "dispatcher.h"
#include "session.h"

namespace net {

// 单线程 select 网络层: 负责 accept / recv / send / 拆包, 不处理任何业务。
// 这是"网关 + 逻辑"尚未拆分时的最简形态, 后续可把 dispatch 换成写队列转发。
class TcpServer {
public:
    using CloseCallback = std::function<void(Session&)>;

    TcpServer(std::uint16_t port, const Dispatcher& dispatcher);
    ~TcpServer();

    bool init();
    void run();

    void on_close(CloseCallback cb) { on_close_ = std::move(cb); }

    // 广播给所有已连接会话 (可排除指定 id)
    void broadcast(std::uint16_t cmd, const std::string& body,
                   std::uint32_t exclude_id = 0);

    // 点对点发送 (用于登录响应等)
    void send_to(std::uint32_t session_id, std::uint16_t cmd,
                 const std::string& body);

private:
    void handle_accept();
    void handle_read(Session& session);
    void handle_write(Session& session);
    void close_session(std::uint32_t id);

    std::uint16_t port_;
    socket_t listen_fd_ = kInvalidSocket;
    const Dispatcher& dispatcher_;
    bool running_ = false;

    std::unordered_map<std::uint32_t, std::unique_ptr<Session>> sessions_;
    std::uint32_t next_id_ = 1;

    CloseCallback on_close_;
};

}  // namespace net
