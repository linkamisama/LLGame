#pragma once

#include <cstdint>
#include <random>
#include "database.h"
#include "sha256.h"

namespace net {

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

// Hash compatibility is preserved for existing logins. PostgreSQL owns UID allocation.
class AccountStore {
public:
    explicit AccountStore(Database& db) : db_(db) {}

    AccountResult register_account(const std::string& username, const std::string& password,
                                   std::uint32_t& out_uid) {
        if (!valid_username(username)) return AccountResult::InvalidName;
        if (!valid_password(password)) return AccountResult::InvalidPassword;
        const auto salt = random_hex(16);
        auto rows = db_.query(
            "WITH created AS (INSERT INTO accounts(username,salt_hex,hash_hex) VALUES($1,$2,$3) "
            "ON CONFLICT(username) DO NOTHING RETURNING uid) "
            "INSERT INTO wallets(uid) SELECT uid FROM created RETURNING uid",
            {username, salt, sha256_hex(salt + ":" + password)});
        if (rows.empty()) return AccountResult::NameTaken;
        out_uid = static_cast<std::uint32_t>(std::stoul(rows[0][0]));
        return AccountResult::Ok;
    }

    AccountResult login(const std::string& username, const std::string& password,
                        std::uint32_t& out_uid) const {
        if (!valid_username(username)) return AccountResult::InvalidName;
        if (!valid_password(password)) return AccountResult::InvalidPassword;
        auto rows = db_.query("SELECT uid,salt_hex,hash_hex FROM accounts WHERE username=$1", {username});
        if (rows.empty()) return AccountResult::NotFound;
        if (sha256_hex(rows[0][1] + ":" + password) != rows[0][2]) return AccountResult::WrongPassword;
        out_uid = static_cast<std::uint32_t>(std::stoul(rows[0][0]));
        return AccountResult::Ok;
    }

    bool contains_uid(std::uint32_t uid) const {
        return !db_.query("SELECT 1 FROM accounts WHERE uid=$1", {std::to_string(uid)}).empty();
    }

    Database::Rows latest_release() const {
        return db_.query("SELECT version,url,notes,forced FROM client_releases ORDER BY id DESC LIMIT 1");
    }

private:
    Database& db_;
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

};

}  // namespace net
