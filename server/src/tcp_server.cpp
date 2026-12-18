#include "tcp_server.h"

#include <algorithm>
#include <chrono>
#include <cstring>
#include <vector>

#include "packet.h"
#include "database.h"

#ifdef _WIN32
#include <winsock2.h>
#else
#include <errno.h>
#include <sys/socket.h>
#include <unistd.h>
#endif

namespace net {

TcpServer::TcpServer(std::uint16_t port, const Dispatcher& dispatcher,
                     Limits limits)
    : port_(port), dispatcher_(dispatcher), limits_(limits) {}

TcpServer::~TcpServer() {
    if (listen_fd_ != kInvalidSocket) {
        close_socket(listen_fd_);
    }
}

bool TcpServer::init() {
#ifdef _WIN32
    WSADATA wsa;
    if (WSAStartup(MAKEWORD(2, 2), &wsa) != 0) {
        log("server", "WSAStartup failed");
        return false;
    }
#endif
    listen_fd_ = ::socket(AF_INET, SOCK_STREAM, 0);
    if (listen_fd_ == kInvalidSocket) {
        log("server", "socket() failed");
        return false;
    }

    int opt = 1;
#ifdef _WIN32
    ::setsockopt(listen_fd_, SOL_SOCKET, SO_REUSEADDR,
                 reinterpret_cast<const char*>(&opt), sizeof(opt));
#else
    ::setsockopt(listen_fd_, SOL_SOCKET, SO_REUSEADDR, &opt, sizeof(opt));
#endif

    sockaddr_in addr;
    std::memset(&addr, 0, sizeof(addr));
    addr.sin_family = AF_INET;
    addr.sin_addr.s_addr = htonl(INADDR_ANY);
    addr.sin_port = htons(port_);

    if (::bind(listen_fd_, reinterpret_cast<sockaddr*>(&addr), sizeof(addr)) != 0) {
        log("server", "bind() failed, port=" + std::to_string(port_));
        return false;
    }
    if (::listen(listen_fd_, 128) != 0) {
        log("server", "listen() failed");
        return false;
    }
    log("server", "listening on 0.0.0.0:" + std::to_string(port_));
    log("server", limits_.describe());
    return true;
}

void TcpServer::run() {
    running_ = true;
    while (running_) {
        const auto now = Session::Clock::now();
        check_timeouts(now);
        for (const auto& tick : ticks_) tick();

        fd_set readfds;
        fd_set writefds;
        FD_ZERO(&readfds);
        FD_ZERO(&writefds);
        FD_SET(listen_fd_, &readfds);

        std::vector<std::uint32_t> ids;
        ids.reserve(sessions_.size());
        for (const auto& kv : sessions_) {
            ids.push_back(kv.first);
        }

        for (std::uint32_t id : ids) {
            auto it = sessions_.find(id);
            if (it == sessions_.end()) {
                continue;
            }
            socket_t fd = it->second->fd();
            FD_SET(fd, &readfds);
            if (!it->second->out_buf().empty()) {
                FD_SET(fd, &writefds);
            }
        }

        timeval tv;
        tv.tv_sec = 0;
        tv.tv_usec = 100000;  // 100ms tick, 便于以后加定时器
#ifdef _WIN32
        // Windows 下 select 第一个参数被忽略
        const int n = ::select(0, &readfds, &writefds, nullptr, &tv);
#else
        socket_t max_fd = listen_fd_;
        for (std::uint32_t id : ids) {
            auto it = sessions_.find(id);
            if (it != sessions_.end() && it->second->fd() > max_fd) {
                max_fd = it->second->fd();
            }
        }
        const int n = ::select(static_cast<int>(max_fd) + 1, &readfds,
                               &writefds, nullptr, &tv);
#endif
        if (n <= 0) {
            continue;
        }

        if (FD_ISSET(listen_fd_, &readfds)) {
            handle_accept();
        }

        // 先读后写; 遍历快照, 因为回调可能关闭连接
        for (std::uint32_t id : ids) {
            auto it = sessions_.find(id);
            if (it == sessions_.end()) {
                continue;
            }
            if (FD_ISSET(it->second->fd(), &readfds)) {
                handle_read(*it->second);
            }
        }
        for (std::uint32_t id : ids) {
            auto it = sessions_.find(id);
            if (it == sessions_.end()) {
                continue;
            }
            if (FD_ISSET(it->second->fd(), &writefds)) {
                handle_write(*it->second);
            }
        }
    }
}

void TcpServer::handle_accept() {
    // listen socket 是阻塞的: select 就绪说明至少有一个待接受连接,
    // 这里只 accept 一次; 剩余的下一轮 select 仍会就绪, 避免第二次 accept 阻塞住整个循环。
    sockaddr_in peer;
    std::memset(&peer, 0, sizeof(peer));
    socklen_type peer_len = sizeof(peer);
    socket_t fd = ::accept(listen_fd_, reinterpret_cast<sockaddr*>(&peer),
                           &peer_len);
    if (fd == kInvalidSocket) {
        return;
    }

    const std::uint32_t ip = peer.sin_addr.s_addr;
    const std::string ip_text = ip_to_string(ip);
    if (sessions_.size() >= limits_.max_sessions) {
        reject(fd, "global connection limit from " + ip_text);
        return;
    }
    std::size_t same_ip = 0;
    for (const auto& kv : sessions_) {
        if (kv.second->ip() == ip) {
            ++same_ip;
        }
    }
    if (same_ip >= limits_.max_connections_per_ip) {
        reject(fd, "per-IP connection limit from " + ip_text);
        return;
    }

    const std::uint32_t id = next_id_++;
    sessions_.emplace(id, std::unique_ptr<Session>(new Session(fd, id, ip)));
    log("server", "client connected, id=" + std::to_string(id) +
                      ", ip=" + ip_text);
}

void TcpServer::reject(socket_t fd, const std::string& reason) {
    close_socket(fd);
    log("limit", "rejected: " + reason);
}

bool TcpServer::allowed_before_login(std::uint16_t cmd) const {
    // 未登录只放行认证相关命令、心跳和版本查询，其他命令一律不许发。
    return cmd == C2S_LOGIN || cmd == C2S_REGISTER ||
           cmd == C2S_ACCOUNT_LOGIN || cmd == C2S_PING ||
           cmd == C2S_VERSION_QUERY;
}

void TcpServer::check_timeouts(std::chrono::steady_clock::time_point now) {
    if (limits_.heartbeat_timeout_seconds <= 0) {
        return;
    }
    const auto timeout =
        std::chrono::seconds(limits_.heartbeat_timeout_seconds);
    std::vector<std::uint32_t> idle;
    for (const auto& kv : sessions_) {
        if (now - kv.second->last_activity() > timeout) {
            idle.push_back(kv.first);
        }
    }
    for (std::uint32_t id : idle) {
        log("limit", "heartbeat timeout, id=" + std::to_string(id) +
                         ", ip=" + ip_to_string(sessions_[id]->ip()));
        close_session(id);
    }
}

void TcpServer::handle_read(Session& session) {
    char buf[8192];
#ifdef _WIN32
    const int n = ::recv(session.fd(), buf, sizeof(buf), 0);
#else
    const ssize_t n = ::recv(session.fd(), buf, sizeof(buf), 0);
#endif
    if (n <= 0) {
        close_session(session.id());
        return;
    }
    const auto now = Session::Clock::now();
    session.touch(now);
    session.in_buf().append(buf, static_cast<std::size_t>(n));

    // 慢速粘包攻击：只发半截包让缓冲一直涨。超过上限直接断开。
    if (session.in_buf().size() > limits_.max_pending_bytes) {
        log("limit", "pending buffer overflow, id=" +
                         std::to_string(session.id()));
        close_session(session.id());
        return;
    }

    // 关键: TCP 是字节流, 一次 recv 可能收到半个包或多个包, 必须循环拆包
    while (true) {
        std::uint16_t cmd = 0;
        std::string body;
        const DecodeResult r = decode_one(session.in_buf(), cmd, body);
        if (r == DecodeResult::NeedMore) {
            break;
        }
        if (r == DecodeResult::Invalid) {
            log("server", "invalid packet from id=" +
                              std::to_string(session.id()));
            close_session(session.id());
            return;
        }
        if (!session.logged_in() && !allowed_before_login(cmd)) {
            log("limit", "unauthorized cmd=" + std::to_string(cmd) +
                             " from id=" + std::to_string(session.id()));
            close_session(session.id());
            return;
        }
        if (!session.consume_message_quota(
                now, limits_.max_messages_per_second)) {
            const std::size_t v = session.add_violation();
            if (v == 1) {
                send_to(session.id(), S2C_NOTIFY, "消息频率过高，请放慢操作");
            }
            log("limit", "rate limit, id=" + std::to_string(session.id()) +
                             ", violations=" + std::to_string(v));
            if (v > limits_.max_violations) {
                close_session(session.id());
                return;
            }
            continue;  // 丢弃超限包，连接仍可用
        }
        try {
            dispatcher_.dispatch(session, cmd, body);
        } catch (const DatabaseError& e) {
            log("database", e.what());
            auto reply = static_cast<std::uint16_t>(cmd + 100);
            if (cmd == C2S_REGISTER) reply = S2C_REGISTER_RESP;
            if (cmd == C2S_ACCOUNT_LOGIN) reply = S2C_ACCOUNT_LOGIN_RESP;
            const std::string id = (cmd == C2S_GM_ACTION || cmd == C2S_SALON)
                ? std::to_string(session.account_uid()) + "|" : "";
            send_to(session.id(), reply, "ERR|" + id + "storage_error");
        }
    }
}

void TcpServer::handle_write(Session& session) {
    std::string& out = session.out_buf();
    if (out.empty()) {
        return;
    }
#ifdef _WIN32
    const int n = ::send(session.fd(), out.data(),
                         static_cast<int>(out.size()), 0);
#else
    const ssize_t n = ::send(session.fd(), out.data(), out.size(), 0);
#endif
    if (n <= 0) {
        close_session(session.id());
        return;
    }
    out.erase(0, static_cast<std::size_t>(n));
}

void TcpServer::close_session(std::uint32_t id) {
    auto it = sessions_.find(id);
    if (it == sessions_.end()) {
        return;
    }
    // 先从会话表摘除, 再触发回调: 这样回调里的广播不会把正在退出的玩家算进去。
    std::unique_ptr<Session> session = std::move(it->second);
    sessions_.erase(it);
    if (on_close_) {
        on_close_(*session);
    }
    close_socket(session->fd());
    log("server", "client disconnected, id=" + std::to_string(id) +
                      ", name=" + session->name());
}

void TcpServer::broadcast(std::uint16_t cmd, const std::string& body,
                          std::uint32_t exclude_id) {
    const std::string frame = encode(cmd, body);
    for (auto& kv : sessions_) {
        if (kv.first == exclude_id) {
            continue;
        }
        std::string& out = kv.second->out_buf();
        // 客户端不读数据时不要无限堆积内存，超上限直接丢弃该帧
        if (out.size() + frame.size() > limits_.max_out_bytes) {
            log("limit", "out buffer full, drop frame for id=" +
                             std::to_string(kv.first));
            continue;
        }
        out += frame;
    }
}

void TcpServer::send_to(std::uint32_t session_id, std::uint16_t cmd,
                        const std::string& body) {
    auto it = sessions_.find(session_id);
    if (it == sessions_.end()) {
        return;
    }
    const std::string frame = encode(cmd, body);
    std::string& out = it->second->out_buf();
    if (out.size() + frame.size() > limits_.max_out_bytes) {
        log("limit", "out buffer full, drop frame for id=" +
                         std::to_string(session_id));
        return;
    }
    out += frame;
}

}  // namespace net
