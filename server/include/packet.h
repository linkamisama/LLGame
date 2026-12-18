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

    // 109-112 retired. Do not reuse with old clients.
    // 113 -> 213: 版本查询 / 服务器主动推送。body:
    //   "OK|latest|downloadUrl|notes|forced"
    //   latest  最新版本号（"1.2.5"），空表示没有登记新版本
    //   notes   更新说明，体内换行统一转义成字面量 \n
    //   forced  "1" 表示强制更新（客户端不给「稍后」）
    C2S_VERSION_QUERY = 113,
    S2C_VERSION_INFO = 213,

    // 角色档案：登录后先查一次；没有角色就由客户端打开创角界面。
    // 117 -> 217: 查询, 回 "OK|name:female:face:...:fame[:mapId:x:y]" 或 "ERR|no_character"
    C2S_CHAR_QUERY = 117,
    S2C_CHAR_DATA = 217,
    // 118 -> 218: 创建, body 为 21 段竖线分隔字段（与 character 序列化顺序一致）
    //   回 "OK|角色名" 或 "ERR|原因"
    C2S_CHAR_CREATE = 118,
    S2C_CHAR_CREATE_RESP = 218,
    // 115 -> 215: 改名（角色名），回 "OK|新名字" 或 "ERR|原因"
    C2S_RENAME = 115,
    S2C_RENAME_RESP = 215,
    C2S_GM_CHAT = 116, S2C_GM_CHAT = 216,
    C2S_GM_ACTION = 124, S2C_GM_RESULT = 224,
    // 120 -> 220: 地图里打怪升级后回写角色数值（等级/经验/HP/MP/四维/AP/职业）
    //   body: "level|exp|hp|maxHp|mp|maxMp|str|dex|int|luk|ap|job[|mapId|x|y]"
    //   回 "OK|level|exp" 或 "ERR|原因"
    C2S_SAVE_CHAR = 120,
    S2C_SAVE_CHAR_RESP = 220,
    // 125 -> 225: 美发店，发送目标发型 ID，回 OK|uid|发型ID 或 ERR|uid|原因
    C2S_SALON = 125, S2C_SALON_RESULT = 225,
    C2S_MAP_STATE = 121, C2S_MAP_HIT = 122, C2S_CHANNEL = 123,
    S2C_MAP_SELF = 321, S2C_MAP_PEER = 322, S2C_MAP_LEAVE = 323,
    S2C_MAP_MOBS = 324, S2C_MAP_DAMAGE = 325, S2C_CHANNEL = 326, S2C_MAP_CONTACT = 327,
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
