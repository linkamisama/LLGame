#include "database.h"
#include <libpq-fe.h>
#include <cstdlib>
#include <iostream>
#include <memory>

namespace net {
Database::Database() {
    const char* config = std::getenv("LLGAME_DATABASE");
    connection_ = PQconnectdb(config && *config ? config :
#ifdef _WIN32
        "dbname=llgame user=llgame connect_timeout=3 application_name=llgame"
#else
        "host=/var/run/postgresql dbname=llgame user=llgame connect_timeout=3 application_name=llgame"
#endif
    );
    if (!connection_ || PQstatus(connection_) != CONNECTION_OK) {
        if (connection_) PQfinish(connection_);
        connection_ = nullptr;
        throw DatabaseError("PostgreSQL unavailable");
    }
}
Database::~Database() { PQfinish(connection_); }

Database::Rows Database::query(const char* sql, const Row& values) {
    if (PQstatus(connection_) != CONNECTION_OK) PQreset(connection_);
    if (PQstatus(connection_) != CONNECTION_OK) throw DatabaseError("PostgreSQL unavailable");
    std::vector<const char*> params;
    for (const auto& value : values) {
        if (value.find('\0') != std::string::npos) throw DatabaseError("invalid parameter");
        params.push_back(value.c_str());
    }
    std::unique_ptr<PGresult, decltype(&PQclear)> result(
        PQexecParams(connection_, sql, static_cast<int>(params.size()), nullptr,
                     params.data(), nullptr, nullptr, 0), PQclear);
    auto* r = result.get();
    if (!r || (PQresultStatus(r) != PGRES_TUPLES_OK && PQresultStatus(r) != PGRES_COMMAND_OK)) {
        const char* state = r ? PQresultErrorField(r, PG_DIAG_SQLSTATE) : nullptr;
        // Never print bind values or database credentials.
        throw DatabaseError(std::string("PostgreSQL status ") + (state ? state : "disconnected"));
    }
    Rows rows;
    for (int i = 0; i < PQntuples(r); ++i) {
        Row row;
        for (int j = 0; j < PQnfields(r); ++j) row.emplace_back(PQgetvalue(r, i, j));
        rows.emplace_back(std::move(row));
    }
    return rows;
}
}
