#!/bin/bash
set -euo pipefail
cd /opt/LLGame
export DEBIAN_FRONTEND=noninteractive NEEDRESTART_MODE=l
apt-get -qq update
apt-get -y --no-install-recommends install postgresql libpq-dev python3-psycopg2
systemctl enable --now postgresql
pg_isready -h /var/run/postgresql
if ! getent passwd llgame >/dev/null; then
    useradd --system --no-create-home --home-dir /opt/LLGame --shell /usr/sbin/nologin llgame
fi
test "$(id -u llgame)" != 0
runuser -u postgres -- psql -X -v ON_ERROR_STOP=1 <<'SQL'
SELECT 'CREATE ROLE llgame LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION'
 WHERE NOT EXISTS (SELECT FROM pg_roles WHERE rolname='llgame') \gexec
SELECT 'CREATE DATABASE llgame' WHERE NOT EXISTS (SELECT FROM pg_database WHERE datname='llgame') \gexec
REVOKE ALL ON DATABASE llgame FROM PUBLIC;
GRANT CONNECT ON DATABASE llgame TO llgame;
ALTER ROLE llgame IN DATABASE llgame SET statement_timeout='1500ms';
ALTER ROLE llgame IN DATABASE llgame SET lock_timeout='500ms';
ALTER ROLE llgame IN DATABASE llgame SET idle_in_transaction_session_timeout='5s';
SQL
runuser -u llgame -- psql -X -d llgame -At -c 'SELECT current_user,current_database(),inet_server_addr() IS NULL'
runuser -u postgres -- psql -X -At -c 'SHOW listen_addresses'
systemctl is-active postgresql
