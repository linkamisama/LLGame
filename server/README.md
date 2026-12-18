# 游戏服务器最小示例 (C++ 自研 + Unity C# 客户端)

可直接跑通的 TCP 游戏服务器骨架：**select 网络层 + 粘包拆包 + 消息分发 + 逻辑层 + 内存存储**。
单进程起步，结构已按「网关 / 逻辑」分层，后续拆进程无需重写业务逻辑。

## GM 权限和存档

服务端启动时读取环境变量 `LLGAME_GM_UIDS`，多个已注册账号的 UID 用英文逗号分隔，不加空格。未设置时无人拥有 GM 权限。启动时不存在的账号不会被授权。修改名单后重启服务并重新登录。不要用昵称或客户端参数授权。

- 116 → 216 为 GM 聊天，发送者和接收者均按当前已登录会话的 UID 检查。
- 124 → 224 为本人角色操作。命令为 `max`、`job|职业编号`、`equip`。服务端决定属性成长、职业范围和发放清单，保存成功后才回包。操作记录包含 UID 和命令。
- `sync` 只读回本账号已发放的装备，普通账号也可恢复历史领取记录。数据库按账号与装备 ID 去重。普通掉落、穿戴和背包缓存仍沿用原逻辑。
- 导出新的 ItemStats 和 SkillIndex 后，在仓库根目录运行 `python tools/export_gm_catalog.py`，同步生成服务端职业和装备清单并重新编译。装备按类型、职业要求和部分服装的性别分组，各组保留并列最高等级的全部款式。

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
│   ├── account_store.h     # 账号、登录与版本查询
│   ├── profile_store.h     # 角色存档与装备发放
│   ├── database.h          # libpq 参数化查询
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
| 203 | S2C_REGISTER_RESP | 服务端→客户端 | `OK\|uid\|用户名\|0\|hasChar` 或 `ERR\|原因` |
| 106 | C2S_ACCOUNT_LOGIN | 客户端→服务端 | `用户名\|密码` |
| 204 | S2C_ACCOUNT_LOGIN_RESP | 服务端→客户端 | `OK\|uid\|用户名\|gm\|hasChar` 或 `ERR\|原因` |
| 113 | C2S_VERSION_QUERY | 客户端→服务端 | 空 body，登录后主动查一次版本（防丢包） |
| 213 | S2C_VERSION_INFO | 服务端→客户端 | `OK\|latest\|url\|notes\|forced`，登录成功与检测到发新版时**主动推送** |
| 117 | C2S_CHAR_QUERY | 客户端→服务端 | 空 body，登录后查询当前账号的角色 |
| 217 | S2C_CHAR_DATA | 服务端→客户端 | `OK\|name:female:face:hair:coat:pants:shoes:weapon:level:exp:hp:maxHp:mp:maxMp:str:dex:int:luk:ap:job:fame` 或 `ERR\|no_character` |
| 118 | C2S_CHAR_CREATE | 客户端→服务端 | `name\|female\|face\|hair\|coat\|pants\|shoes\|weapon\|level\|exp\|hp\|maxHp\|mp\|maxMp\|str\|dex\|int\|luk\|ap\|job\|fame` |
| 218 | S2C_CHAR_CREATE_RESP | 服务端→客户端 | `OK\|角色名` 或 `ERR\|原因` |
| 115 | C2S_RENAME | 客户端→服务端 | 新角色名 |
| 215 | S2C_RENAME_RESP | 服务端→客户端 | `OK\|新角色名` 或 `ERR\|原因` |

> 字符串 body 只为演示清晰。**生产环境请换成 protobuf / FlatBuffers**，并按实际压测调整下面的限流参数。

## PostgreSQL 存储

游戏进程以系统用户 `llgame` 运行，通过本机 Unix Socket 以同名角色访问数据库。线上不依赖账号、档案或版本文本文件。数据库不可用时，启动检查失败，运行中的写请求会返回错误，不切回文件。在线连接和临时位置保存在进程内存，角色存档的位置字段随角色一起提交。

| 表 | 用途 |
|---|---|
| `accounts` | 用户名唯一，UID 由数据库分配，兼容已有盐和密码摘要 |
| `wallets` | 每个账号一条余额记录。注册时和账号在同一条 SQL 中写入 |
| `characters` | 每账号一个角色，包括属性、外观和地图位置。保存按 UID 和 revision 更新 |
| `equipment_grants` | GM 发放清单。UID 与物品 ID 的联合主键防止重复发放 |
| `client_releases` | 版本登记历史，服务端每秒读取最新一条 |
| `schema_migrations` | 已完成的数据迁移版本 |

### 部署与校验

日常使用根目录的服务端编译部署脚本。数据库迁移仅运行一次，已完成切换的服务器只需使用 Verify。

```powershell
.\server\deploy_server.ps1 -DatabaseStep Verify
```

旧服首次迁移按 Install、Check、Cutover 的顺序执行。Install 配置 PostgreSQL 及低权限角色。Check 保持服务在线，在可回滚事务内导入数据，逐行比对并验证注册、创角、旧版本写入拦截和装备去重。Cutover 先重复预检，再停服读取最新数据并提交，切到新进程后检查端口、数据库连接和角色读取。

保留原始 accounts.txt、profiles.txt、update.txt 与旧二进制。旧档仅代表切换时的数据，不能恢复切换后的进度。新库不导入鱼背包、图鉴和鱼实例计数，历史金币余额保留。旧协议 109–112 已停用。客户端普通地图背包缓存不属于本次服务端旧档。

### 版本登记

使用 `deploy_server.ps1 -RegisterClientVersion` 登记已验证的发布包。脚本向 client_releases 追加版本号、下载地址、说明和强制更新标记。游戏账号只有读取权限。

### 客户端怎么用（Unity）

Inspector 里取消 `autoGuestLogin`，在账号区填用户名/密码，点「注册」或「账号登录」；保持勾选则连接后自动游客登录。

### 角色档案

每个账号只能有一个角色。账号登录回包的第 5 段 `hasChar` 告诉客户端有没有角色：`0` 会先打开创角界面，
`1` 才会拉取 217 角色数据并进入游戏。角色名和登录账号名分开，聊天、排行榜、玩家列表
显示的都是角色名。

创角字段（21 段）：

```
name|female|face|hair|coat|pants|shoes|weapon|level|exp|hp|maxHp|mp|maxMp|str|dex|int|luk|ap|job|fame
```

创角时服务端校验初始等级为 10、职业在一转列表内，四维之和为 70。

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

## 一、Windows 一键编译并部署

仓库根目录双击 `服务端编译部署.bat`，或命令行：

```bat
服务端编译部署.bat
服务端编译部署.bat -SkipLocalBuild
服务端编译部署.bat -ServerHost 1.2.3.4 -RemoteUser root
服务端编译部署.bat -Bootstrap        REM 首次部署：装依赖 + 注册 systemd
```

默认目标（在 `server/deploy_server.ps1` 顶部可改）：

| 项 | 默认值 |
|---|---|
| 服务器 | `106.52.75.214` |
| SSH 用户 | `ubuntu` |
| SSH Key | `%USERPROFILE%\.ssh\id_llgame` |
| 远程目录 | `/opt/LLGame` |
| 服务名 | `llgame` |
| 游戏端口 | `9000` |

若已配置本地 PostgreSQL SDK，先使用 `build.bat` 检查编译。随后 上传 `CMakeLists.txt/include/src` 到远程临时目录 →
远程 Release 编译 → `systemctl restart llgame` → 打印状态和最近日志。

安全点：

- 只覆盖源码，不会动 `accounts.txt` / `profiles.txt` / `update.txt`；
- 远程编译失败不会重启服务，旧二进制继续跑；
- 编译前会把旧 `build/game_server` 备份为 `build/game_server.prev`；
- 首次部署用 `-Bootstrap`，之后日常更新直接双击即可。

## 二、本地编译运行

需安装 libpq 开发包并配置独立的测试数据库。Windows 下可设置 PostgreSQL_ROOT 和 PATH 指向 PostgreSQL SDK 与 bin 目录。通过环境变量 `LLGAME_DATABASE` 指定测试连接，数据库应已应用 database/schema.sql。先用 `game_server --check-db` 验证读取权限和档案兼容性。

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
sudo apt update && sudo apt install -y g++ cmake make git libpq-dev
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

## 三、上传到 GitHub

已推送到 `https://github.com/linkamisama/LLGame`，客户端在 `client/`、服务端在 `server/`。

后续更新：

```bash
git add . && git commit -m "update xxx" && git push
```

国内网络推送慢/失败时，可用 Gitee 做镜像；也可直接用已连接的 GitHub 工具推送。

## 四、部署到云服务器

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

## 五、下一步演进

1. body 换 protobuf，加版本协商与字段兼容。
2. 网关与逻辑拆进程，中间用无锁队列 / ZeroMQ。
3. 根据负载评估异步数据库工作队列和缓存。
4. 战斗用 UDP + KCP / 帧同步，非战斗逻辑继续走 TCP。
5. 接入日志与监控（Prometheus + Grafana），观察 `[limit]` 触发频率并动态调参。
