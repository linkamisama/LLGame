# LLGame 客户端 (Unity C#)

客户端只保留 Unity C# 实现，Python 测试客户端已移除。

## 文件

| 文件 | 用途 |
|---|---|
| `GameClient.cs` | Unity C# 客户端，挂到 GameObject 上即可连接服务器 |

## Unity 接入（`GameClient.cs`）

1. 把 `GameClient.cs` 拖进 Unity 工程的 `Assets/Scripts/`。
2. 新建空 GameObject，挂上 `GameClient` 组件。
3. 在 Inspector 填 `host`（默认已设为云服务器公网 IP `106.52.75.214`；连本地服务时改成 `127.0.0.1`）和 `port`（默认 `9000`）。
4. 运行场景，OnGUI 面板上半部分是「账号」区：输入用户名/密码后点「注册」或「账号登录」；也可以点「游客登录」走旧的无密码登录。
5. 下半部分可发聊天、发移动坐标、Ping；收到的消息显示在滚动日志区。
6. 提示：Inspector 里 `autoGuestLogin` 为 true 时连接后会自动游客登录；要用账号系统请取消勾选。
7. 也可订阅 `OnRegisterResult` / `OnAccountLoginResult` / `OnChat` / `OnMove` / `OnPlayerList` / `OnNotice` 等事件驱动游戏对象。

## 手机屏幕适配

界面用 **IMGUI 设计稿坐标 + 等比缩放**：代码里按 `420 × 580` 的逻辑尺寸排版（`OnGUI` 顶部的 `designW` / `designH`），运行时根据 `Screen.safeArea`（刘海屏/状态栏安全区）计算缩放，居中显示。

- 缩放系数 `Mathf.Clamp(..., 1f, 2.4f)`：手机会自动放大到能填满屏幕宽度，桌面也不会小得看不清。
- 按钮高度统一 40px 逻辑像素（实际随缩放放大），输入框 36px，适合手指点击。
- 聊天日志区高度 180px 逻辑像素，横竖屏都不会挤出面板。
- 改版式只改 `OnGUI` 里的 `designW` / `designH` 和各行 `GUILayout.Height(...)`，不用管具体手机分辨率。

> 注意：这是 IMGUI（`OnGUI`）方案，适合调试面板。正式上线建议换成 UGUI / UI Toolkit + Canvas Scaler，做更精细的多分辨率适配。

## 联机验证（不用 Python）

要验证广播是否通，需要**两个客户端同时在线**。Unity 工程同一时间只能开一个 Editor，推荐两种方式：

- **方式 A（推荐）**：Editor 里运行一个客户端，再 `File > Build Settings > Build` 出一个 Windows exe，用不同账号/昵称运行它。
- **方式 B**：把工程复制一份，用两个 Unity Editor 分别打开运行。

验证步骤：

1. 两端都填同一个 `host` / `port`，用**不同**的用户名注册或登录。
2. 任意一端发一条聊天，另一端的滚动日志区应出现 `S2C_CHAT` 记录（格式 `对方名字|内容`）。
3. 服务端日志也能佐证：Linux 上 `journalctl -u llgame -f`，应能看到 `login: xxx` 等记录。
4. 若一端收不到，先确认两端确实登录成功（日志区有登录响应），再检查云服务器防火墙是否放行 TCP 9000。

## 协议

与服务端共用同一套帧协议：

```
[4 字节长度(小端, 含头)] [2 字节 cmd(小端)] [UTF-8 body]
```

消息号定义见 `server/include/packet.h`。C++ 服务端与 C# 客户端的消息号必须保持一致。
