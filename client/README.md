# LLGame 客户端 (Unity C#)

客户端只保留 Unity C# 实现，Python 测试客户端已移除。网络层在 `GameClient.cs`，**界面由你在 Unity 里做好的 prefab 提供（纯 prefab 驱动）**。

## 文件

| 路径 | 用途 |
|---|---|
| `GameClient.cs` | 网络通信 + prefab 控件绑定（单文件版，供直接引用） |
| `LLClient/` | **完整 Unity 工程**（Assets / ProjectSettings / Packages），可直接用 Unity 打开；含做好的 prefab、场景、字体、编辑器脚本和透明窗口脚本 |

`LLClient/` 是从本地 Unity 工程同步来的完整源码，`Library/`、`Build/`、`Logs/`、`UserSettings/` 等生成物已在 `.gitignore` 排除。

## 快速接入（直接用完整工程）

用 Unity 打开 `client/LLClient/` 即可，场景 `Assets/Scenes/SampleScene.unity` 里已挂好 `GameClient` 并绑定 `LLGameUI.prefab`。菜单 `LLGame > Build UI Prefabs` 可重新生成三个 prefab。

## 快速接入（只引用脚本）

1. 把 `GameClient.cs` 拖进工程 `Assets/Scripts/`。
2. 按下面的层级在 Unity 里搭好 UI，做成 prefab（例如 `Assets/Prefabs/LLGameUI.prefab`）。
3. 新建空 GameObject，挂上 `GameClient`，把 prefab 拖到 Inspector 的 `uiPrefab` 字段；填 `host`（默认 `106.52.75.214`）/`port`（默认 `9000`）。
4. 运行：启动只显示登录页；服务端返回 `OK` 后自动切到聊天页。**没有游客功能**。
5. EventSystem 由代码自动补，不用手动建。

## prefab 层级与组件（必须按此命名，代码按名字找控件）

```
CanvasRoot                      ← 根节点：挂 Canvas + CanvasScaler + GraphicRaycaster
└── SafeAreaRoot                ← RectTransform，铺满；代码按 Screen.safeArea 改 anchor
    ├── LoginPanel              ← 登录页根节点
    │   ├── StatusText          ← Text：连接状态
    │   ├── ErrorText           ← Text：红色错误提示
    │   ├── UserInput           ← InputField：用户名
    │   ├── PassInput           ← InputField：密码
    │   ├── RegisterButton      ← Button：注册
    │   └── LoginButton         ← Button：账号登录
    └── ChatPanel               ← 聊天页根节点（初始会被代码隐藏）
        ├── StatusText          ← Text：状态
        ├── UserText            ← Text：玩家名 + uid
        ├── HeartbeatText       ← Text：心跳
        ├── ChatScroll          ← ScrollRect：聊天滚动区
        │   └── Viewport        ← RectTransform + Image + Mask（showMaskGraphic=false）
        │       └── Content     ← RectTransform + VerticalLayoutGroup + ContentSizeFitter
        │           └── ChatText ← Text：消息日志（代码往这里写）
        ├── ChatInput           ← InputField：聊天输入
        ├── SendButton          ← Button：发送
        ├── MoveButton          ← Button：发送移动坐标
        └── PingButton          ← Button：Ping
```

### 各节点组件要点

- **CanvasRoot**：`Canvas` = Screen Space - Overlay；`CanvasScaler` = Scale With Screen Size，参考分辨率 `720×1280`，`Match Width Or Height = 0`（等宽）；`GraphicRaycaster`。
- **SafeAreaRoot**：全屏 Stretch 的 RectTransform。
- **LoginPanel / ChatPanel**：用 Image 做半透明底 + VerticalLayoutGroup 排版，尺寸随你设计；两个 Panel 都铺在 SafeAreaRoot 下（代码控制显隐）。
- **ChatScroll**：`ScrollRect`（Horizontal 关、Vertical 开）；`Viewport` 上挂 `Mask`；`Content` 上挂 `VerticalLayoutGroup` + `ContentSizeFitter`（Vertical Fit = Preferred Size），`ChatText` 放 Content 里。
- 所有 Text 用支持中文的字体（如微软雅黑），否则显示方块。
- 缺任一节点或组件，Console 会打印 `[GameClient] prefab 缺少节点: ...` 并禁用脚本，按报错补齐即可。

## 屏幕适配（等宽）

- CanvasScaler 用 `Match Width Or Height = 0`：画布逻辑宽度恒等于参考宽 `720`，分辨率/宽高比怎么变控件宽度都不变，高度随屏幕比例伸缩。
- `SafeAreaRoot` 的 anchor 由代码按 `Screen.safeArea` 更新，自动避开刘海和状态栏。
- 聊天内容撑开 `Content`，`ScrollRect` 自动滚动到底部。

## 事件（可选）

外部脚本可订阅 `OnRegisterResult` / `OnAccountLoginResult` / `OnChat` / `OnMove` / `OnPlayerList` / `OnNotice` / `OnConnectionChanged` / `OnPong` 来驱动自己的游戏对象。

## 联机验证（不用 Python）

要验证广播是否通，需要**两个客户端同时在线**：Editor 里跑一个，再 Build 出 Windows exe 用另一个账号跑；或开两个 Unity Editor。

1. 两端填同一个 `host` / `port`，用**不同**用户名注册或登录。
2. 任意一端发聊天，另一端日志区应出现消息（格式 `对方名字|内容`）。
3. 服务端日志佐证：Linux 上 `journalctl -u llgame -f`。
4. 收不到先确认两端都登录成功，再查云服务器防火墙是否放行 TCP 9000。

## 协议

```
[4 字节长度(小端, 含头)] [2 字节 cmd(小端)] [UTF-8 body]
```

消息号定义见 `server/include/packet.h`，C++ 服务端与 C# 客户端必须一致。
