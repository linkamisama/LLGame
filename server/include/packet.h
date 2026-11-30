#pragma once

#include <cstddef>
#include <cstdint>
#include <cstring>
#include <string>

#include "common.h"

namespace net {

// 帧格式: [4 字节长度(含自身, 小端)] [2 字节 cmd(小端)] [body]
// 长度字段最小为 6, 最大 1MB, 超过视为非法包并断开连接。
constexpr std::size_t kHeaderSize = 6;
constexpr std::uint32_t kMaxPacket = 1024 * 1024;

// 消息号: 1xx 客户端请求, 2xx 服务器响应, 3xx 服务器广播
enum Cmd : std::uint16_t {
    C2S_LOGIN = 101,
    S2C_LOGIN_RESP = 201,
    C2S_CHAT = 102,
    S2C_CHAT = 301,
    C2S_MOVE = 103,
    S2C_MOVE = 302,
    S2C_PLAYER_LIST = 303,
    S2C_NOTIFY = 304,
    C2S_PING = 104,
    S2C_PONG = 202,
    // 账号系统: body 均为 "用户名|密码"
    C2S_REGISTER = 105,
    S2C_REGISTER_RESP = 203,
    C2S_ACCOUNT_LOGIN = 106,
    S2C_ACCOUNT_LOGIN_RESP = 204,
};

inline std::uint32_t read_u32_le(const char* p) {
    return static_cast<std::uint32_t>(static_cast<unsigned char>(p[0])) |
           (static_cast<std::uint32_t>(static_cast<unsigned char>(p[1])) << 8) |
           (static_cast<std::uint32_t>(static_cast<unsigned char>(p[2])) << 16) |
           (static_cast<std::uint32_t>(static_cast<unsigned char>(p[3])) << 24);
}

inline std::uint16_t read_u16_le(const char* p) {
    return static_cast<std::uint16_t>(
        static_cast<unsigned char>(p[0]) |
        (static_cast<unsigned char>(p[1]) << 8));
}

inline void write_u32_le(char* p, std::uint32_t v) {
    p[0] = static_cast<char>(v & 0xFF);
    p[1] = static_cast<char>((v >> 8) & 0xFF);
    p[2] = static_cast<char>((v >> 16) & 0xFF);
    p[3] = static_cast<char>((v >> 24) & 0xFF);
}

inline void write_u16_le(char* p, std::uint16_t v) {
    p[0] = static_cast<char>(v & 0xFF);
    p[1] = static_cast<char>((v >> 8) & 0xFF);
}

inline std::string encode(std::uint16_t cmd, const std::string& body) {
    const std::uint32_t len =
        static_cast<std::uint32_t>(kHeaderSize + body.size());
    std::string out(len, '\0');
    write_u32_le(&out[0], len);
    write_u16_le(&out[4], cmd);
    if (!body.empty()) {
        std::memcpy(&out[kHeaderSize], body.data(), body.size());
    }
    return out;
}

// 从缓冲区尝试取出一个完整帧。返回 Ok 表示成功并已消费该帧字节;
// NeedMore 表示数据不足; Invalid 表示非法长度(由调用方关闭连接)。
enum class DecodeResult { Ok, NeedMore, Invalid };

inline DecodeResult decode_one(std::string& buf, std::uint16_t& cmd,
                               std::string& body) {
    if (buf.size() < kHeaderSize) {
        return DecodeResult::NeedMore;
    }
    const std::uint32_t len = read_u32_le(buf.data());
    if (len < kHeaderSize || len > kMaxPacket) {
        return DecodeResult::Invalid;
    }
    if (buf.size() < len) {
        return DecodeResult::NeedMore;
    }
    cmd = read_u16_le(buf.data() + 4);
    body.assign(buf.data() + kHeaderSize, len - kHeaderSize);
    buf.erase(0, len);
    return DecodeResult::Ok;
}

}  // namespace net
