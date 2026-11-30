#!/usr/bin/env bash
# LLGame 一键部署脚本（Ubuntu 22.04 / 24.04，root 权限运行）
# 用法: sudo bash deploy.sh [端口]，默认 9000
set -euo pipefail

PORT="${1:-9000}"
SRC="$(cd "$(dirname "$0")" && pwd)"
DEST="/opt/LLGame"

echo "==> [1/5] 安装编译依赖"
export DEBIAN_FRONTEND=noninteractive
apt-get update -y
apt-get install -y build-essential cmake git

echo "==> [2/5] 同步代码到 $DEST"
SRC_REAL="$(cd "$SRC" && pwd)"
if [ "$SRC_REAL" = "$DEST" ]; then
    echo "    源码已在 $DEST，跳过复制"
else
    mkdir -p "$DEST/include" "$DEST/src"
    cp -f "$SRC"/CMakeLists.txt "$DEST/"
    cp -f "$SRC"/include/*.h "$DEST/include/"
    cp -f "$SRC"/src/*.cpp "$DEST/src/"
fi

echo "==> [3/5] 编译（Release）"
cmake -S "$DEST" -B "$DEST/build" -DCMAKE_BUILD_TYPE=Release
cmake --build "$DEST/build" -j"$(nproc)"

echo "==> [4/5] 注册 systemd 服务"
cat > /etc/systemd/system/llgame.service <<EOF
[Unit]
Description=LLGame TCP Server
After=network-online.target
Wants=network-online.target

[Service]
Type=simple
User=root
WorkingDirectory=$DEST
ExecStart=$DEST/build/game_server $PORT
Restart=always
RestartSec=2
LimitNOFILE=65535

[Install]
WantedBy=multi-user.target
EOF
systemctl daemon-reload
systemctl enable llgame >/dev/null 2>&1 || true
systemctl restart llgame

echo "==> [5/5] 检查状态"
sleep 1
systemctl --no-pager status llgame || true
echo
echo "部署完成。请在腾讯云控制台 防火墙 放行 TCP $PORT"
echo "Unity 客户端填写: 公网IP + 端口 $PORT"
echo "验证: 两个 Unity 客户端填公网IP + 端口 $PORT (见 client/README.md)"
echo "账号数据存于 $DEST/accounts.txt (服务以 root 运行, 目录可写)"
echo "注意: 更新代码时勿删除 accounts.txt, 否则账号丢失"
