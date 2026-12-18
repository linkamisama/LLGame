#!/bin/bash
set -Eeuo pipefail
stage="$(cd "$(dirname "$0")/.." && pwd)"
cd /opt/LLGame
mode="$1"
psql_admin() { sudo -n -u postgres psql -X -v ON_ERROR_STOP=1 -At -d llgame "$@"; }
check_ready() {
    systemctl is-active --quiet llgame
    local pid
    pid=$(systemctl show llgame -p MainPID --value)
    test "$pid" -gt 1
    sudo -n ss -Hltpn 'sport = :9000' | grep -Fq "pid=$pid,"
    test "$(psql_admin -c "SELECT count(*) FROM pg_stat_activity WHERE datname='llgame' AND usename='llgame' AND application_name='llgame'")" -ge 1
}
verify() {
    check_ready
    sudo -n -u llgame ./build/game_server --check-db
    psql_admin <<'SQL'
SELECT 'accounts',count(*) FROM accounts UNION ALL SELECT 'characters',count(*) FROM characters
UNION ALL SELECT 'wallets',count(*) FROM wallets UNION ALL SELECT 'grants',count(*) FROM equipment_grants
UNION ALL SELECT 'releases',count(*) FROM client_releases;
SELECT 'access',usename,application_name,coalesce(client_addr::text,'unix-socket') FROM pg_stat_activity WHERE datname='llgame' AND usename='llgame';
SHOW listen_addresses;
SQL
    systemctl show llgame -p User -p ActiveState -p MainPID
}
if [[ "$mode" == Verify ]]; then verify; exit; fi
[[ "$mode" == Check || "$mode" == Cutover ]]
sudo -n true
systemctl is-active --quiet llgame
cmake -S "$stage" -B "$stage/build" -DCMAKE_BUILD_TYPE=Release
cmake --build "$stage/build" -j2
test -x "$stage/build/game_server"
sudo -n /usr/bin/python3 "$stage/database/migrate.py" Check
if [[ "$mode" == Check ]]; then exit; fi

# Verify the current legacy unit and keep an exact executable for pre-activation recovery.
test "$(systemctl show llgame -p User --value)" = root
test "$(systemctl show llgame -p WorkingDirectory --value)" = /opt/LLGame
drop=/etc/systemd/system/llgame.service.d/30-llgame-postgres.conf
sudo -n test ! -e "$drop"
backup="/opt/LLGame/build/game_server.legacy.$(date +%Y%m%d%H%M%S)"
sudo -n cp -p build/game_server "$backup"
sudo -n install -m755 "$stage/build/game_server" build/game_server.pg
sudo -n install -d -m755 /etc/systemd/system/llgame.service.d
sudo -n install -m644 "$stage/CMakeLists.txt" .
sudo -n install -m644 "$stage"/include/*.h include/
sudo -n install -m644 "$stage"/src/*.cpp src/
sudo -n install -d -m755 database
sudo -n install -m644 "$stage"/database/schema.sql "$stage"/database/migrate.py database/
recover() {
    trap - ERR
    echo 'Activation not complete. Restoring legacy binary; database retained for diagnosis.' >&2
    sudo -n install -m755 "$backup" build/game_server.restored
    sudo -n mv -f build/game_server.restored build/game_server
    if sudo -n test -f "$drop"; then sudo -n mv "$drop" "$backup.override"; fi
    sudo -n systemctl daemon-reload
    sudo -n systemctl start llgame
    exit 1
}
sudo -n systemctl stop llgame
trap recover ERR
sudo -n /usr/bin/python3 "$stage/database/migrate.py" Cutover
sudo -n -u llgame ./build/game_server.pg --check-db
sudo -n chmod 600 accounts.txt profiles.txt
printf '%s\n' '[Unit]' 'After=postgresql.service' 'Wants=postgresql.service' '[Service]' 'User=llgame' 'Group=llgame' 'NoNewPrivileges=yes' | sudo -n tee "$drop" >/dev/null
sudo -n systemctl daemon-reload
sudo -n mv -f build/game_server.pg build/game_server
sudo -n systemctl start llgame
# Never return to old files after the database service has accepted players.
trap - ERR
sleep 2
verify
