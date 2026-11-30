#pragma once

#include <cstdint>
#include <iostream>
#include <string>

#ifdef _WIN32
#ifndef WIN32_LEAN_AND_MEAN
#define WIN32_LEAN_AND_MEAN
#endif
#include <winsock2.h>
#include <ws2tcpip.h>
using socket_t = SOCKET;
static const socket_t kInvalidSocket = INVALID_SOCKET;
using socklen_type = int;
inline void close_socket(socket_t s) { closesocket(s); }
#else
#include <arpa/inet.h>
#include <netinet/in.h>
#include <sys/socket.h>
#include <unistd.h>
using socket_t = int;
static const socket_t kInvalidSocket = -1;
using socklen_type = socklen_t;
inline void close_socket(socket_t s) { close(s); }
#endif

namespace net {

inline void log(const std::string& tag, const std::string& msg) {
    std::cout << "[" << tag << "] " << msg << std::endl;
}

// s_addr 是网络字节序的 IPv4 地址；手动拆字节避免各平台 inet_ntop 差异。
inline std::string ip_to_string(std::uint32_t addr) {
    // 注意：Windows 下 s_addr 是宏，参数不能叫这个名字
    const std::uint32_t v = ntohl(addr);
    return std::to_string((v >> 24) & 0xFF) + "." +
           std::to_string((v >> 16) & 0xFF) + "." +
           std::to_string((v >> 8) & 0xFF) + "." +
           std::to_string(v & 0xFF);
}

}  // namespace net
