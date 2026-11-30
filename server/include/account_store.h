#pragma once

#include <cstdint>
#include <fstream>
#include <mutex>
#include <random>
#include <sstream>
#include <string>
#include <unordered_map>
#include <utility>
#include <vector>

#include "sha256.h"

namespace net {

// 账号记录：用户名 + 随机盐 + 加盐哈希。绝不保存明文密码。
struct AccountRecord {
    std::uint32_t uid = 0;
    std::string username;
    std::string salt_hex;
    std::string hash_hex;
};

// 操作结果，便于逻辑层把具体原因回给客户端。
enum class AccountResult {
    Ok,
    InvalidName,
    InvalidPassword,
    NameTaken,
    NotFound,
    WrongPassword,
    StorageError,
};

inline const char* account_result_message(AccountResult r) {
    switch (r) {
        case AccountResult::Ok:            return "OK";
        case AccountResult::InvalidName:   return "invalid username (3-32 chars, letters/digits/_)";
        case AccountResult::InvalidPassword: return "invalid password (6-64 chars)";
        case AccountResult::NameTaken:     return "username already taken";
        case AccountResult::NotFound:      return "user not found";
        case AccountResult::WrongPassword: return "wrong password";
        case AccountResult::StorageError:  return "storage error";
    }
    return "unknown error";
}

// 本地文件账号存储，单文件存盘，不依赖数据库。
// 文件格式（每行一条，字段用 | 分隔）：
//   uid|username|salt_hex|hash_hex
// 哈希算法：SHA-256(salt_hex + ":" + password)
//
// 注意：单进程单线程事件循环使用；如未来多线程访问，已内置 mutex 保护。
class AccountStore {
public:
    explicit AccountStore(std::string path) : path_(std::move(path)) {}

    // 启动时从文件加载账号。文件不存在则视为空账号库，返回 true。
    bool load() {
        std::lock_guard<std::mutex> lock(mu_);
        accounts_.clear();
        by_name_.clear();

        std::ifstream in(path_);
        if (!in) {
            // 首次运行：文件不存在属正常情况
            return true;
        }

        std::string line;
        while (std::getline(in, line)) {
            if (line.empty() || line[0] == '#') {
                continue;
            }
            const ParsedLine parsed = parse_line_ex(line);
            if (!parsed.ok) {
                // 跳过损坏行而不中断启动，生产环境应记录日志
                continue;
            }
            const AccountRecord& rec = parsed.rec;
            if (by_name_.count(rec.username)) {
                continue;  // 重复用户名，保留第一条
            }
            if (rec.uid >= next_uid_) {
                next_uid_ = rec.uid + 1;
            }
            by_name_[rec.username] = rec.uid;
            accounts_[rec.uid] = rec;
        }
        return true;
    }

    AccountResult register_account(const std::string& username,
                                   const std::string& password,
                                   std::uint32_t& out_uid) {
        std::lock_guard<std::mutex> lock(mu_);

        if (!valid_username(username)) {
            return AccountResult::InvalidName;
        }
        if (!valid_password(password)) {
            return AccountResult::InvalidPassword;
        }
        if (by_name_.count(username)) {
            return AccountResult::NameTaken;
        }

        const std::string salt_hex = random_hex(16);
        const std::string hash_hex = sha256_hex(salt_hex + ":" + password);
        const std::uint32_t uid = next_uid_;

        // 先写盘再更新内存：写盘失败就不产生"幽灵账号"
        std::ofstream out(path_, std::ios::app);
        if (!out) {
            return AccountResult::StorageError;
        }
        out << uid << '|' << username << '|' << salt_hex << '|' << hash_hex
            << '\n';
        out.flush();
        if (!out) {
            return AccountResult::StorageError;
        }

        AccountRecord rec;
        rec.uid = uid;
        rec.username = username;
        rec.salt_hex = salt_hex;
        rec.hash_hex = hash_hex;
        accounts_[uid] = rec;
        by_name_[username] = uid;
        ++next_uid_;

        out_uid = uid;
        return AccountResult::Ok;
    }

    AccountResult login(const std::string& username,
                        const std::string& password,
                        std::uint32_t& out_uid) const {
        std::lock_guard<std::mutex> lock(mu_);

        const auto it = by_name_.find(username);
        if (it == by_name_.end()) {
            return AccountResult::NotFound;
        }
        const auto rec_it = accounts_.find(it->second);
        if (rec_it == accounts_.end()) {
            return AccountResult::StorageError;
        }
        const AccountRecord& rec = rec_it->second;
        if (sha256_hex(rec.salt_hex + ":" + password) != rec.hash_hex) {
            return AccountResult::WrongPassword;
        }
        out_uid = rec.uid;
        return AccountResult::Ok;
    }

    std::size_t size() const {
        std::lock_guard<std::mutex> lock(mu_);
        return accounts_.size();
    }

private:
    static bool valid_username(const std::string& s) {
        if (s.size() < 3 || s.size() > 32) {
            return false;
        }
        for (char ch : s) {
            const unsigned char c = static_cast<unsigned char>(ch);
            const bool alnum = (c >= 'a' && c <= 'z') ||
                               (c >= 'A' && c <= 'Z') ||
                               (c >= '0' && c <= '9');
            if (!alnum && c != '_') {
                return false;  // 禁止 | 等分隔符，防止文件注入
            }
        }
        return true;
    }

    static bool valid_password(const std::string& s) {
        if (s.size() < 6 || s.size() > 64) {
            return false;
        }
        for (char ch : s) {
            const unsigned char c = static_cast<unsigned char>(ch);
            if (c < 0x20 || c == '|' || c == '\n' || c == '\r') {
                return false;  // 控制字符与分隔符禁止
            }
        }
        return true;
    }

    static std::string random_hex(std::size_t bytes) {
        std::random_device rd;
        std::mt19937 gen(rd());
        std::uniform_int_distribution<int> dist(0, 255);
        std::string out;
        out.reserve(bytes * 2);
        static const char* digits = "0123456789abcdef";
        for (std::size_t i = 0; i < bytes; ++i) {
            const unsigned char v = static_cast<unsigned char>(dist(gen));
            out.push_back(digits[v >> 4]);
            out.push_back(digits[v & 0x0F]);
        }
        return out;
    }

    static std::vector<std::string> split(const std::string& s, char sep) {
        std::vector<std::string> parts;
        std::string cur;
        for (char ch : s) {
            if (ch == sep) {
                parts.push_back(cur);
                cur.clear();
            } else {
                cur.push_back(ch);
            }
        }
        parts.push_back(cur);
        return parts;
    }

    static bool parse_field(const std::string& s, std::uint32_t& out) {
        if (s.empty() || s.size() > 10) {
            return false;
        }
        std::uint32_t v = 0;
        for (char ch : s) {
            if (ch < '0' || ch > '9') {
                return false;
            }
            v = v * 10 + static_cast<std::uint32_t>(ch - '0');
        }
        out = v;
        return true;
    }

    static bool is_hex(const std::string& s, std::size_t expect_len) {
        if (s.size() != expect_len) {
            return false;
        }
        for (char ch : s) {
            const bool ok = (ch >= '0' && ch <= '9') ||
                            (ch >= 'a' && ch <= 'f') ||
                            (ch >= 'A' && ch <= 'F');
            if (!ok) {
                return false;
            }
        }
        return true;
    }

    // load() 内部用的解析结果（C++14 无 optional，用结构体替代）
    struct ParsedLine {
        bool ok = false;
        AccountRecord rec;
    };
    static ParsedLine parse_line_ex(const std::string& line) {
        ParsedLine result;
        const auto parts = split(line, '|');
        if (parts.size() != 4) {
            return result;
        }
        if (!parse_field(parts[0], result.rec.uid) ||
            !valid_username(parts[1]) ||
            !is_hex(parts[2], 32) ||
            !is_hex(parts[3], 64)) {
            return result;
        }
        result.rec.username = parts[1];
        result.rec.salt_hex = parts[2];
        result.rec.hash_hex = parts[3];
        result.ok = true;
        return result;
    }

    std::string path_;
    mutable std::mutex mu_;
    std::unordered_map<std::uint32_t, AccountRecord> accounts_;
    std::unordered_map<std::string, std::uint32_t> by_name_;
    std::uint32_t next_uid_ = 1;
};

}  // namespace net
