# 游戏服务器最小示例 (C++ 自研 + Unity C# 客户端)

可直接跑通的 TCP 游戏服务器骨架：**select 网络层 + 粘包拆包 + 消息分发 + 逻辑层 + 内存存储**。
单进程起步，结构已按「网关 / 逻辑」分层，后续拆进程无需重写业务逻辑。

## 目录结构

```
client/                     # 客户端代码 (仅 Unity)
├── GameClient.cs           # Unity C# 客户端 (挂到 GameObject 上)
└── README.md               # 客户端说明与联机验证步骤

server/                     # 服务端代码
├── CMakeLists.txt
├── deploy.sh               # 云服务器一键部署脚本 (装依赖+编译+systemd)
├── include/
│   ├── common.h            # 跨平台 socket 封装 (Windows Winsock / Linux POSIX)
│   ├── packet.h            # 帧协议编解码 + 粘包拆包
│   ├── session.h           # 连接会话 (含 account_uid / 心跳 / 频率计数)
│   ├── server_limits.h            # 限流与心跳配置 (支持环境变量覆盖)
│   ├── dispatcher.h        # cmd -> handler 分发
│   ├── tcp_server.h        # 网络层
│   ├── storage.h           # 在线玩家存储接口 + 内存实现
│   ├── account_store.h     # 账号存储: 本地文件 + 加盐哈希
│   ├── profile_store.h     # 玩家档案: 金币 / 图鉴 / 鱼背包，带旧格式迁移
│   ├── fish_catalog.h      # 150 种鱼表 + 售价 + 体长区间
│   ├── sha256.h            # 自包含 SHA-256 (无第三方依赖)
│   └── game_logic.h        # 游戏逻辑
└── src/
    ├── main.cpp
    ├── tcp_server.cpp
    └── game_logic.cpp
```

## 帧协议

```
[4 字节长度(小端, 含头)] [2 字节 cmd(小端)] [UTF-8 body]
```

| cmd | 名称 | 方向 | body |
|---|---|---|---|
| 101 | C2S_LOGIN | 客户端→服务端 | 玩家名 |
| 201 | S2C_LOGIN_RESP | 服务端→客户端 | `OK\|id` 或 `ERR\|原因` |
| 102 | C2S_CHAT | → | 聊天文本 |
| 301 | S2C_CHAT | →所有 | `名字\|文本` |
| 103 | C2S_MOVE | → | `x,y` |
| 302 | S2C_MOVE | →广播 | `id\|x,y` |
| 303 | S2C_PLAYER_LIST | →广播 | `id:名字;id:名字` |
| 304 | S2C_NOTIFY | →广播 | 系统提示 |
| 104 / 202 | PING / PONG | 双向 | 空 |
| 105 | C2S_REGISTER | 客户端→服务端 | `用户名\|密码` |
| 203 | S2C_REGISTER_RESP | 服务端→客户端 | `OK\|uid` 或 `ERR\|原因` |
| 106 | C2S_ACCOUNT_LOGIN | 客户端→服务端 | `用户名\|密码` |
| 204 | S2C_ACCOUNT_LOGIN_RESP | 服务端→客户端 | `OK\|uid\|用户名` 或 `ERR\|原因` |
| 109 | C2S_FISH_CAST | 客户端→服务端 | 空 |
| 209 | S2C_FISH_CAST_RESP | 服务端→客户端 | `OK\|waitSec\|coins\|reused` 或 `ERR\|原因` |
| 110 | C2S_FISH_SETTLE | 客户端→服务端 | 空 |
| 210 | S2C_FISH_RESULT | 服务端→客户端 | `OK\|fishId\|stars\|isNew\|coins\|total\|inst\|len\|maxLen\|isRecord` 或 `ERR\|too_soon\|remainSec` |
| 111 | C2S_BAG_QUERY | 客户端→服务端 | 空 |
| 112 | C2S_FISH_SELL | 客户端→服务端 | `inst\|<实例号>` / `all` / `<fishId>\|<count>`（旧格式） |
| 211 | S2C_BAG_DATA | 服务端→客户端 | `OK\|coins\|dex\|bag`，或 `ERR\|原因` |
| 212 | S2C_FISH_SELL_RESP | 服务端→客户端 | `OK\|gained\|coins\|soldCount` 或 `ERR\|原因` |
| 113 | C2S_VERSION_QUERY | 客户端→服务端 | 空 body，登录后主动查一次版本（防丢包） |
| 213 | S2C_VERSION_INFO | 服务端→客户端 | `OK\|latest\|url\|notes\|forced`，登录成功与检测到发新版时**主动推送** |

> 字符串 body 只为演示清晰。**生产环境请换成 protobuf / FlatBuffers**，并按实际压测调整下面的限流参数。

## 客户端版本推送（发新版流程）

服务端不硬编码版本号，读工作目录下的 `update.txt`（可用环境变量
`LLGAME_UPDATE_FILE` 指到别处）。文件改动按 mtime 热加载，**改文件即生效，不用重启进程**。

文件格式（一行，竖线分隔，`#` 开头为注释）：

```
1.2.5|https://github.com/linkamisama/LLGame/releases/download/v1.2.5/LLClient_v1.2.5_win64.zip|修复图鉴遮挡\n新增版本推送|0
```

| 字段 | 说明 |
| --- | --- |
| version | 最新版本号，空文件 = 不推送 |
| url | win64 zip 直链，客户端点了才开始下 |
| notes | 更新说明，换行写字面量 `\n`，客户端会还原成换行 |
| forced | `1` = 强制更新（客户端不给「稍后」），`0` = 可选 |

推送时机：
1. 账号/游客登录成功 → 点对点推一次；
2. 客户端每 60 秒心跳 → 服务端顺带 stat 一次文件，版本或 forced 变了就 `broadcast` 给所有在线玩家，**在线玩家一分钟内就能收到**。

发版操作（服务器上）：

```bash
# 1. 先把 zip 传到 GitHub Release，拿到直链
# 2. 覆盖 update.txt 即可，无需重启
echo '1.2.5|https://.../LLClient_v1.2.5_win64.zip|修复图鉴显示|0' | sudo tee /opt/LLGame/update.txt
```

客户端收到 213 后自己比版本号（`ClientVersion`），更高才弹更新窗；同版本静默忽略。
客户端启动时还会兜底查一次 GitHub Release，服务端已推过有效版本号就跳过。

## 账号系统（本地存盘，不入库）

账号数据保存在服务端启动目录下的 `accounts.txt`，每行一条：

```
uid|用户名|salt_hex|sha256_hex
1|alice|9f2c...|b3d1...
```

- **密码不明文落盘**：存的是 `SHA-256(盐 + ":" + 密码)`，盐为每账号随机 16 字节。
- 用户名规则：3–32 位字母/数字/下划线；密码：6–64 字符，禁止 `|` 和控制字符。
- 注册成功后服务端**直接视为已登录**（不必再发一次登录包）。
- 服务重启后账号仍在（从文件加载）。
- 启动可指定账号文件路径：`./game_server 9000 /path/to/accounts.txt`。

> **安全提醒**：自带 SHA-256 + 盐仅用于本地示例，能防明文泄露和彩虹表，但**抗暴力破解能力有限**。正式上线请改为 argon2id / bcrypt / scrypt，并把密码传输放到 TLS 之后。

### 客户端怎么用（Unity）

Inspector 里取消 `autoGuestLogin`，在账号区填用户名/密码，点「注册」或「账号登录」；保持勾选则连接后自动游客登录。

## 钓鱼：图鉴与背包

两者是**两套独立数据**，最容易写错的地方就在这：

| | 存什么 | 卖鱼影响 |
|---|---|---|
| 图鉴 `dex` | 每种鱼一条记录：累计钓到条数、首次钓到时间、历史最大体长 | **完全不动** |
| 背包 `bag` | 每条鱼一个实例：实例号、鱼种、体长、上钩时间 | 卖掉就少一条 |

同一种鱼钓两条，背包里就是两个实例、两个不同长度；图鉴里仍是一条记录，只把累计数 +1、最大体长刷新。

- **长度**统一用 `厘米 × 10` 的整数（`len_cm10`，425 表示 42.5cm），避免浮点。
- 体长按星级区间随机：1★ 4–30cm、2★ 8–55、3★ 15–100、4★ 35–200、5★ 70–450；另有 12% 概率出「大物」，在基础上再放大 15%~35%。
- **鱼种与长度在抛竿时就定死**，和等待秒数一起由服务端裁决；结算只校验服务器时间是否真的到了。重复抛竿不会重新随机（回包里 `reused=1`），改客户端改不了这一竿的渔获。
- 背包售出单价仍按星级；长度目前只记录与展示，不参与定价。

档案文件 `profiles.txt`（默认启动目录，可用第三个命令行参数指定）：

```
uid|coins|nextInst|dex|bag
1|120|8|10019:1:1796285849:425;10027:3:1796285865:880|3:10019:425:1796285849;4:10027:880:1796285865
```

- `dex`：`fishId:count:firstTs:maxLenCm10`，多条用 `;` 分隔
- `bag`：`inst:fishId:lenCm10:caughtTs`，多条用 `;` 分隔
- 旧的 3 段格式（`uid|coins|fishId:count:firstTs;...`）**会自动迁移**：按旧数量补出实例，长度取该星级中位值，不用手工改线上档案。

典型交互：

```
C2S 109                    ->  S2C 209  OK|12|120|0         # 等 12 秒
C2S 110 (12 秒后)          ->  S2C 210  OK|10019|5|1|120|1|3|425|425|1
                                        # 5星 10019, 新收录, 42.5cm, 破纪录, 实例号 3
C2S 111                    ->  S2C 211  OK|120|dex|bag
C2S 112  inst|3            ->  S2C 212  OK|200|320|1        # 单条卖出
C2S 112  all               ->  S2C 212  OK|...|...|N        # 全部卖出（图鉴不受影响）
```

## 限流与心跳（防刷 / 防慢速攻击）

服务端在网络层统一做防护，业务逻辑不用改：

| 机制 | 默认值 | 行为 |
|---|---|---|
| 全局连接上限 | 200 | 超过直接拒绝新连接 |
| 单 IP 连接上限 | 5 | 同一 IP 第 6 条连接直接拒绝（日志 `rejected: per-IP connection limit`） |
| 消息频率 | 40 包/秒/连接 | 1 秒窗口，超限的包丢弃并提示一次；累计超过 5 次断开 |
| 心跳超时 | 60 秒 | 60 秒没有任何收包就断开客户端 |
| 收包缓冲 | 512 KB | 半截包把缓冲撑爆就断开（防慢速粘包攻击） |
| 发包缓冲 | 2 MB | 客户端不读数据导致堆积时丢弃新帧（防内存打满） |
| 未登录命令白名单 | 101/105/106/104 | 未登录只能注册/登录/心跳，其他命令直接断开 |

Unity 客户端默认每 15 秒自动发一次 `C2S_PING`（Inspector 里可改 `heartbeatIntervalSeconds`），保证正常在线不会被心跳踢掉；GUI 上会显示距上次 PONG 的时间。

**调参不用改代码**，启动时用环境变量覆盖（systemd 里写在 `[Service]` 的 `Environment=` 即可）：

```bash
LLGAME_MAX_SESSIONS=200 \
LLGAME_MAX_IP_CONN=5 \
LLGAME_MSG_PER_SEC=40 \
LLGAME_MAX_VIOLATIONS=5 \
LLGAME_HEARTBEAT_SEC=60 \
LLGAME_MAX_PENDING_KB=512 \
LLGAME_MAX_OUT_KB=2048 \
./build/game_server 9000
```

启动日志会打印实际生效的 `limits: ...`。日志 tag 为 `[limit]`，可用 `journalctl -u llgame -f | grep limit` 观察触发情况。

> 注意：单 IP 连接上限按**服务端看到的 IP**计数。如果大量玩家在同一个 NAT/公司出口后面，需要调大 `LLGAME_MAX_IP_CONN`；更精细的防护应放在云厂商安全组 / CDN 层。

### 联机验证（不用 Python）

需要两个客户端同时在线：Editor 跑一个，再 Build 出一个 Windows exe 用另一个账号跑；或两个工程副本各开一个 Editor。

- 任意一端发聊天，另一端日志区应出现 `对方名字|内容`；
- 服务端 `journalctl -u llgame -f` 应能看到 `login: xxx` 记录；
- 具体步骤见 `client/README.md`。

## 一、本地编译运行

### Windows（推荐：MinGW-w64 + VSCode）

本机已安装 MinGW-w64 GCC 16.2.0（WinLibs 发行版，自带 cmake / make / gdb），工具链在
`%LOCALAPPDATA%\LLGameToolchain\mingw64\bin`，并已加入用户 PATH（重启终端/VSCode 后生效）。

最省事的方式：在仓库根目录双击 `build.bat`，或在 VSCode 里按 **Ctrl+Shift+B**
（需先安装 C/C++ 扩展），即可配置并编译出 `server/build/game_server.exe`。

命令行等价操作：

```powershell
cmake -S server -B server/build -G "MinGW Makefiles" -DCMAKE_BUILD_TYPE=Debug
cmake --build server/build -j 4
$env:PATH = "$env:LOCALAPPDATA\LLGameToolchain\mingw64\bin;$env:PATH"
.\server\build\game_server.exe 9000
```

> 直接运行 exe 需要 MinGW 的运行库 DLL；`build.bat` 已自动把工具链 bin 加入 PATH。
> 若在其他终端直接运行 exe，先执行上面那行 `$env:PATH = ...`。

也可以用 MSVC（Visual Studio Developer Prompt）：

```powershell
mkdir build; cd build
cmake ..
cmake --build . --config Release
.\Release\game_server.exe 9000
```

### Linux / 云服务器

```bash
sudo apt update && sudo apt install -y g++ cmake make git
mkdir -p build && cd build
cmake .. && make -j2
./game_server 9000
```

### 冒烟测试

用两个 Unity 客户端（Editor + Build 出的 exe）连 `127.0.0.1:9000`，分别用不同昵称/账号登录：

- 一端点「发送」，另一端日志区出现 `S2C_CHAT` 记录；
- 点 Ping，日志区出现 `PONG`；点「发送移动坐标」，另一端出现 `S2C_MOVE`。

说明粘包拆包、消息分发和广播都通了。具体见 `client/README.md`。

### Unity 接入

1. 把 `client/GameClient.cs` 拖进 Unity 工程的 `Assets/Scripts/`。
2. 新建空 GameObject，挂上 `GameClient` 组件，填 `host`（本机 `127.0.0.1`，云服务器填公网 IP）和 `port`。
3. 运行场景，用 OnGUI 按钮测试发包；订阅 `OnChat`、`OnMove` 等事件驱动游戏对象。
4. 真机连云服务器时，记得在云厂商控制台的安全组放行对应端口。

## 二、上传到 GitHub

已推送到 `https://github.com/linkamisama/LLGame`，客户端在 `client/`、服务端在 `server/`。

后续更新：

```bash
git add . && git commit -m "update xxx" && git push
```

国内网络推送慢/失败时，可用 Gitee 做镜像；也可直接用已连接的 GitHub 工具推送。

## 三、部署到云服务器

### 买什么套餐（2026-11 活动价参考）

| 场景 | 推荐 | 参考价 | 说明 |
|---|---|---|---|
| 本地联调/入门 | 腾讯云轻量 2核2G 4M / 阿里云轻量 2核2G | 99 元/年（续费同价）、68 元/年（新客） | 够跑示例 + 几十人在线 |
| **推荐长期用** | 腾讯云轻量 2核4G 5M / 6M | 188~199 元/年，续费同价/免费升 4核4G | 编译 + 服务 + Redis 都不卡 |
| 正规弹性业务 | 阿里云 ECS 99 计划 | 99 元/年，续费同价锁到 2030 | 不限流量、可弹性升级 |

低价多为「新人首单」，续费可能恢复原价，优先选标注**续费同价**的套餐；轻量超流量按量计费（腾讯约 0.8 元/GB）。
玩家在国内选内地节点（北京/上海/广州）；免备案需求才选香港/新加坡。

### 一键部署（推荐）

SSH 登录后依次执行：

```bash
# 1. 登录服务器
ssh root@<公网IP>

# 2. 装 git 并拉代码（Ubuntu 24.04 默认可能没有 git）
apt update && apt install -y git
git clone https://github.com/linkamisama/LLGame.git
cd LLGame/server

# 3. 一键部署：装依赖 + 编译 + 注册 systemd 服务
sudo bash deploy.sh 9000
```

脚本会把编译产物放到 `/opt/LLGame/build/`，并创建开机自启的 `llgame` 服务。
**最后仍需去腾讯云控制台 → 轻量服务器 → 防火墙 → 添加规则 TCP 9000**（系统内 ufw 另外放行：`sudo ufw allow 9000/tcp`）。

常用运维命令：

```bash
systemctl status llgame          # 查看状态
journalctl -u llgame -f          # 看日志
systemctl restart llgame         # 重启
# 冒烟测试: 用两个 Unity 客户端填公网 IP + 9000, 详见 client/README.md
```

### 手动部署（不用脚本）

```bash
sudo apt update && sudo apt install -y g++ cmake make git
git clone https://github.com/linkamisama/LLGame.git
cd LLGame/server
cmake -S . -B build && cmake --build build -j2
./build/game_server 9000
```

确认能连上后，用 systemd 守护（避免断开 SSH 就退出）：

```bash
sudo tee /etc/systemd/system/llgame.service > /dev/null <<'EOF'
[Unit]
Description=LLGame TCP Server
After=network-online.target

[Service]
WorkingDirectory=/root/LLGame/server/build
ExecStart=/root/LLGame/server/build/game_server 9000
Restart=always
RestartSec=3

[Install]
WantedBy=multi-user.target
EOF

sudo systemctl daemon-reload
sudo systemctl enable --now llgame
journalctl -u llgame -f
```

### 快速上传代码到服务器

1. **GitHub 中转（推荐）**：本地 `git push` → 服务器 `git pull` → `cmake --build`。
2. **scp 直接传**：
   ```bash
   scp -r ./src ./include CMakeLists.txt root@<公网IP>:/root/LLGame/server/
   ```
3. **rsync 增量同步**：
   ```bash
   rsync -avz --exclude build/ ./ root@<公网IP>:/root/LLGame/server/
   ```

## 四、下一步演进

1. body 换 protobuf，加版本协商与字段兼容。
2. 网关与逻辑拆进程，中间用无锁队列 / ZeroMQ。
3. 接入 Redis（在线状态、排行榜、匹配），MySQL 落盘。
4. 战斗用 UDP + KCP / 帧同步，非战斗逻辑继续走 TCP。
5. 接入日志与监控（Prometheus + Grafana），观察 `[limit]` 触发频率并动态调参。
