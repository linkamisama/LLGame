# LLGame 客户端 (Unity C#)

客户端只保留 Unity C# 实现，Python 测试客户端已移除。网络层与 UGUI 面板都在**同一个脚本** `GameClient.cs` 里，没有第二个文件。

## 文件

| 文件 | 用途 |
|---|---|
| `GameClient.cs` | 网络通信 + UGUI 面板合一，挂到 GameObject 上即可 |

## 接入方法

1. 把 `GameClient.cs` 拖进 Unity 工程的 `Assets/Scripts/`。
2. 新建空 GameObject，**只挂 `GameClient` 一个脚本**。
3. 运行时会自动创建 Canvas、CanvasScaler、EventSystem 和全部控件，**不需要手动摆 UI、不需要 prefab**。
4. Inspector 里 `host` 默认是云服务器公网 IP `106.52.75.214`（连本地服务改成 `127.0.0.1`），`port` 默认 `9000`。
5. **两阶段界面**：启动只显示登录页（用户名 / 密码 →「注册」「账号登录」，失败显示在红色提示行）；收到服务端 `OK` 响应后登录页隐藏、自动切到聊天页（玩家名+uid、聊天输入+发送、移动坐标、Ping、连接状态/心跳、滚动消息日志）。**没有游客功能**。
6. `Start()` 会自动连接。心跳默认每 15 秒一次 Ping，服务端 60 秒无收包会踢人，`heartbeatIntervalSeconds` 可调。

## 屏幕适配（等宽）

- `CanvasScaler.ScaleWithScreenSize` + `matchWidthOrHeight = 0`：**按宽度匹配**，画布逻辑宽度恒等于参考宽 `720`，分辨率 / 宽高比怎么变，控件宽度都不变；高度随屏幕比例伸缩。
- 面板宽度固定 680 逻辑像素，高度按安全区自动拉伸；聊天区设 `flexibleHeight = 1` 吸收高度变化，横竖屏都不会挤出面板。
- 根节点按 `Screen.safeArea` 改 anchor，自动避开刘海和状态栏。
- 按钮 / 输入框高度按参考分辨率写死，由 Canvas 统一缩放；改版式只动 `BuildUI()` 里的尺寸。

## 字体

`uiFont` 留空时自动按 `Microsoft YaHei → SimHei → Noto Sans CJK SC → PingFang SC → Arial` 顺序找系统字体；显示方块就手动拖一个含中文的字体进去。

## 事件（可选）

外部脚本可订阅 `OnRegisterResult` / `OnAccountLoginResult` / `OnChat` / `OnMove` / `OnPlayerList` / `OnNotice` / `OnConnectionChanged` / `OnPong` 来驱动自己的游戏对象。

## 联机验证（不用 Python）

要验证广播是否通，需要**两个客户端同时在线**。Unity 工程同一时间只能开一个 Editor，推荐两种方式：

- **方式 A（推荐）**：Editor 里运行一个客户端，再 `File > Build Settings > Build` 出一个 Windows exe，用不同账号运行它。
- **方式 B**：把工程复制一份，用两个 Unity Editor 分别打开运行。

验证步骤：

1. 两端都填同一个 `host` / `port`，用**不同**的用户名注册或登录。
2. 任意一端发一条聊天，另一端的滚动日志区应出现消息（格式 `对方名字|内容`）。
3. 服务端日志也能佐证：Linux 上 `journalctl -u llgame -f`，应能看到 `login: xxx` 等记录。
4. 若一端收不到，先确认两端确实登录成功（日志区有注册/登录响应），再检查云服务器防火墙是否放行 TCP 9000。

## 协议

与服务端共用同一套帧协议：

```
[4 字节长度(小端, 含头)] [2 字节 cmd(小端)] [UTF-8 body]
```

消息号定义见 `server/include/packet.h`。C++ 服务端与 C# 客户端的消息号必须保持一致。
