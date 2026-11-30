# LLGame 客户端 (Client)

客户端代码集中放在本目录，与服务端 `server/` 分离。

## 文件

| 文件 | 用途 |
|---|---|
| `GameClient.cs` | Unity C# 客户端，挂到 GameObject 上即可连接服务器 |
| `client.py` | Python 命令行测试客户端，用于快速冒烟测试 |
| `verify.py` | 自动双客户端验证脚本，一键检查登录/聊天/广播/PING 全链路 |

## Unity 接入（`GameClient.cs`）

1. 把 `GameClient.cs` 拖进 Unity 工程的 `Assets/Scripts/`。
2. 新建空 GameObject，挂上 `GameClient` 组件。
3. 在 Inspector 填 `host`（本地 `127.0.0.1`，云服务器填公网 IP）和 `port`（默认 `9000`）。
4. 运行场景，OnGUI 面板可输入昵称登录、发聊天、发移动坐标、Ping；收到的聊天和系统消息会显示在滚动日志区。
5. 也可订阅 `OnChat` / `OnMove` / `OnPlayerList` / `OnNotice` 等事件驱动自己的游戏对象。

## Python 冒烟测试（`client.py`）

```bash
# 连接本地服务器
python client.py 127.0.0.1 9000 Alice

# 连接云服务器
python client.py 106.52.75.214 9000 Alice
```

开两个终端用不同昵称连接，一端发言另一端应能收到 `S2C_CHAT` 广播。

## 自动验证（`verify.py`）

模拟两个玩家登录、发言、Ping，打印每项检查结果：

```bash
python verify.py 106.52.75.214 9000
```

看到全部「OK」说明整条链路（登录响应、玩家列表、加入通知、聊天广播、PONG）正常。

## 协议

与服务端共用同一套帧协议：

```
[4 字节长度(小端, 含头)] [2 字节 cmd(小端)] [UTF-8 body]
```

消息号定义见 `server/include/packet.h`。三端（C++ / Python / C#）消息号必须保持一致。
