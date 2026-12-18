#pragma once
#include <stdexcept>
#include <string>
#include <vector>

struct pg_conn;
namespace net {
struct DatabaseError : std::runtime_error {
    using std::runtime_error::runtime_error;
};

// One persistent connection per game event loop. Never replay a statement on disconnect.
class Database {
public:
    using Row = std::vector<std::string>;
    using Rows = std::vector<Row>;
    Database();
    ~Database();
    Database(const Database&) = delete;
    Database& operator=(const Database&) = delete;
    Rows query(const char* sql, const Row& values = {});
private:
    pg_conn* connection_ = nullptr;
};
}
