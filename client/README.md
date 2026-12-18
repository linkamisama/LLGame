# LLGame 客户端 (Unity C#)

客户端只保留 Unity C# 实现，Python 测试客户端已移除。网络层在 `GameClient.cs`，**界面由你在 Unity 里做好的 prefab 提供（纯 prefab 驱动）**。

## 文件

| 路径 | 用途 |
|---|---|
| `GameClient.cs` | 网络通信 + prefab 控件绑定 + 桌宠逻辑（单文件版，供直接引用） |
| `LLClient/` | **完整 Unity 工程**（Assets / ProjectSettings / Packages），可直接用 Unity 打开；含做好的 prefab、场景、字体、编辑器脚本、透明窗口脚本和纸娃娃动作数据 |

`LLClient/` 是从本地 Unity 工程同步来的完整源码，`Library/`、`Build/`、`Logs/`、`UserSettings/` 等生成物已在 `.gitignore` 排除。

## 桌宠行为（先跑一次菜单）

**重要**：当前已保存的 `LLGameUI.prefab` 是旧版（没有桌宠节点）。打开工程后先执行：

```
菜单 LLGame > Build UI Prefabs
```

它会重建三个 prefab，额外生成 `PetPanel`。运行时 `GameClient` 会在 `PetImage` 下创建角色纸娃娃，读取 `Resources/MSC/Character/actions.json` 播放 `stand1`；旧 Kuromi 序列帧只作为资源缺失时的兜底。

### 操作流程

| 阶段 | 表现 |
|---|---|
| 启动 | 只显示登录页（用户名 / 密码 → 注册 / 账号登录），**没有游客功能** |
| 登录成功 | 登录页消失，**初始玩家直接进射手村地图**（横版地图，窗口 960×600 带边框）：角色用当前账号的纸娃娃，站在地图 pt=0 出生点，`←/A` `→/D` 走、空格/Alt 跳、`↑/W` 传送门/爬梯/对话、`Ctrl/Z` 普攻、`1~6` 技能、`I` 背包换装、Q/E 缩放、R 回出生点；升级会回写服务端，右上角「回桌宠」回桌宠态 |
| 桌宠态 | 透明无边框小窗（360×400），置顶，播放当前角色纸娃娃的 `stand1` 站立动画 |
| 单击宠物 | 轻微弹跳反馈（可在 Inspector 关 `reactOnClick`） |
| 拖动宠物 | 整个窗口跟着移动 |
| 双击宠物 | 打开聊天窗口（900×640），恢复可拉伸边框；消息日志、输入、发送、移动、Ping 都在 |
| 聊天页「回到桌宠」 | 收起聊天，回到桌宠态 |
| 空白处 | 鼠标事件穿透到桌面，不挡你操作其他程序 |

- 不想登录后直接进地图：`GameClient` 的 `enterMapOnLogin` 取消勾选，就退回旧流程（登录后先显示桌宠）。
- 进哪张图由 `entryMapId` 决定（默认 `100000000` 射手村），地图数据见 `Assets/GameMapPreview_README.md`。
- 从地图点「回桌宠」回到桌宠后，**右键菜单里有「进入游戏」**可以再进地图，不用重新登录。

未登录时不会连上就弹聊天，必须先登录/注册成功。

### 聊天窗口操作

- 输入框**按回车即可发送**（也可点「发送」按钮），发送后保持聚焦可连续回车发送。
- 打开聊天时消息日志**自动滚到最新一行**。
- **透明度可调**：聊天窗口打开时按 `[` 更透明、`]` 更不透明（每次 0.05）；也可按住 Ctrl 滚动鼠标滚轮微调。设置会自动记住，下次启动沿用。
- Inspector 里 `chatOpacity` 可改默认值（0.15~1，默认 0.82）；勾 `resetChatOpacityOnStart` 则每次启动都用默认值、忽略记住的设置。

### 消息提醒（只提醒未读）

- 桌宠态收到聊天消息 → **头顶弹出气泡**显示「谁: 内容」，6 秒后自动消失；点气泡也可进聊天。
- 同时**循环弹跳提醒**：每轮跳一下，停顿 `messageBounceInterval`（默认 0.7 秒）再跳，直到你双击进聊天看过。
- **打开聊天即视为已读**：未读计数清零、弹跳立刻停止；之后回到桌宠不会再为看过的消息重复提醒。
- 聊天窗口已经打开时收到的消息不算新提醒（你本来就看着）。
- Inspector 里 `bounceOnMessage` 可关掉提醒，`messageBounceInterval` 可调节奏；有未读时单击不再叠加单次弹跳，避免节奏打架。

### 其他功能

- **记住账号**：登录过的用户名/密码保存在本机（`SavedAccountFile`，JSON 文件），再次输入用户名开头会自动补全对应账号。
- **纸娃娃动作**：桌宠使用当前账号角色的纸娃娃，默认循环 `stand1`；`MapleCharacterAnimator.Play("walk1" / "jump" / "swingO1" ...)` 可切到其他动作。
- **输入框自适应字号**：聊天条把输入框压到 30px 高时，会自动重算字号并把内部 Text/Placeholder 的垂直溢出设为 Overflow，避免 22 号字被裁掉看不见。

### 纸娃娃动作资源

- 数据：`Assets/Resources/MSC/Character/actions.json`，由 `Assets/Editor/export_character_actions.py` 从 LLGame 的 Character SpriteSheet 生成。
- 动作：42 个（含 8 个 ghost 变体），每个动作的帧延迟在 `actions.json` 的 `actions` 段里。
- 部位：Body / Head / Face / Hair / Coat / Pants / Shoes / Weapon，均使用现有 `Resources/MSC/Character/<Folder>/<itemId>.png` 图集。
- 重新生成：Unity 菜单 `LLGame > Export Game Data > Export Character Actions`。
- 验证：Unity 菜单 `LLGame > Validate Character Actions` 会逐个动作、逐帧 Apply，检查每帧是否至少出一个图层；运行游戏时在桌宠态按 `F6` 可依次切换全部动作，`F7` 回到站立。
- 旧 Kuromi 资源仍保留，仅在 `actions.json` 或角色数据缺失时兜底；库洛米版权限制不变。

## 快速接入（直接用完整工程）

用 Unity 打开 `client/LLClient/`，先执行 `LLGame > Build UI Prefabs`（见上），场景 `Assets/Scenes/SampleScene.unity` 里已挂好 `GameClient` 并绑定 `LLGameUI.prefab`。

## 快速接入（只引用脚本）

1. 把 `GameClient.cs` 和 `TransparentWindow.cs` 拖进工程 `Assets/Scripts/`。
2. 按下面的层级在 Unity 里搭好 UI，做成 prefab（例如 `Assets/Prefabs/LLGameUI.prefab`）。
3. 新建空 GameObject，挂上 `GameClient`，把 prefab 拖到 Inspector 的 `uiPrefab` 字段；填 `host`（默认 `106.52.75.214`）/`port`（默认 `9000`）。纸娃娃动作资源已包含在 `Assets/Resources/MSC/Character/`，不需要再拖 Kuromi 序列帧。
4. 运行：启动只显示登录页；登录成功后进桌宠态；双击宠物开聊天。**没有游客功能**。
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
    ├── PetPanel                ← 桌宠页根节点（可选；缺了就退回旧行为，登录后直接进聊天）
    │   └── PetImage            ← Image + Button + PetDragHandler：待机动画 / 单击 / 双击 / 拖动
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
        ├── PingButton          ← Button：Ping
        └── BackToPetButton     ← Button：回到桌宠
```

### 各节点组件要点

- **CanvasRoot**：`Canvas` = Screen Space - Overlay；`CanvasScaler` = Scale With Screen Size，参考分辨率 `720×1280`，`Match Width Or Height = 0`（等宽）；`GraphicRaycaster`。代码在桌宠/聊天切换时会临时改参考分辨率为 `360×400` / `1200×800`（仅 Windows 独立包）。
- **SafeAreaRoot**：全屏 Stretch 的 RectTransform。
- **PetPanel**：Image 底色全透明且 `Raycast Target = false`，这样空白处点击能穿透；铺满 SafeAreaRoot。
- **PetImage**：Image 设 `Preserve Aspect = true`、`Raycast Target = true`；挂 `Button`（Transition = None，避免点击染色盖住贴图）和 `PetDragHandler`（拖动窗口）。大小 320×320，居中。
- **LoginPanel / ChatPanel**：用 Image 做半透明底 + VerticalLayoutGroup 排版，尺寸随你设计；两个 Panel 都铺在 SafeAreaRoot 下（代码控制显隐）。
- **ChatScroll**：`ScrollRect`（Horizontal 关、Vertical 开）；`Viewport` 上挂 `Mask`；`Content` 上挂 `VerticalLayoutGroup` + `ContentSizeFitter`（Vertical Fit = Preferred Size），`ChatText` 放 Content 里。
- 所有 Text 用支持中文的字体（如微软雅黑），否则显示方块。
- 缺任一**必需**节点或组件，Console 会打印 `[GameClient] prefab 缺少节点: ...` 并禁用脚本，按报错补齐即可；桌宠节点缺失只会警告并退回旧行为。

## 屏幕适配（等宽）

- CanvasScaler 用 `Match Width Or Height = 0`：画布逻辑宽度恒等于参考宽 `720`，分辨率/宽高比怎么变控件宽度都不变，高度随屏幕比例伸缩。
- `SafeAreaRoot` 的 anchor 由代码按 `Screen.safeArea` 更新，自动避开刘海和状态栏。
- 聊天内容撑开 `Content`，`ScrollRect` 自动滚动到底部。

## Windows 透明窗口（桌宠）

`TransparentWindow.cs` 仅在 Windows 独立包生效，编辑器里不改窗口。依赖 Player Settings：

- `Windowed` 模式，关闭 **DXGI Flip Model**（否则透明失效），开启 **Preserve Framebuffer Alpha**。
- 登录时保留标题栏/边框方便拉伸；进桌宠后切成无边框 `WS_POPUP` + 置顶 + 空白点击穿透；回聊天恢复边框。
- 拖动宠物通过窗口位置增量移动，单击/双击仍由 UGUI Button 处理。

## 事件（可选）

外部脚本可订阅 `OnRegisterResult` / `OnAccountLoginResult` / `OnChat` / `OnMove` / `OnPlayerList` / `OnNotice` / `OnConnectionChanged` / `OnPong` / `OnEnterPetMode` / `OnOpenChat` 来驱动自己的游戏对象。

## 联机验证（不用 Python）

要验证广播是否通，需要**两个客户端同时在线**：Editor 里跑一个，再 Build 出 Windows exe 用另一个账号跑；或开两个 Unity Editor。

1. 两端填同一个 `host` / `port`，用**不同**用户名注册或登录。
2. 双击宠物进聊天，任意一端发消息，另一端应出现（格式 `对方名字|内容`）。
3. 服务端日志佐证：Linux 上 `journalctl -u llgame -f`。
4. 收不到先确认两端都登录成功，再查云服务器防火墙是否放行 TCP 9000。

## 协议

```
[4 字节长度(小端, 含头)] [2 字节 cmd(小端)] [UTF-8 body]
```

消息号定义见 `server/include/packet.h`，C++ 服务端与 C# 客户端必须一致。
