# LLGame
噜噜

## 下载客户端（Windows）

不想自己用 Unity 编译？直接去 [Releases](https://github.com/linkamisama/LLGame/releases) 下载现成的 Windows x64 客户端：

- **最新版（外网）**：[v1.0.9 — LLClient_v1.0.9_win64.zip](https://github.com/linkamisama/LLGame/releases/download/v1.0.9/LLClient_v1.0.9_win64.zip)
- 外网包启动时自动检查 GitHub 新版本，后台下载完成后弹窗确认即可重启更新；内网包（目录含 `internal.txt`）不检查更新，聊天栏版本号带 `-internal` 后缀
- 解压后双击 `LLClient.exe` 运行；客户端默认连接服务器 `106.52.75.214:9000`
- 先注册/登录账号，登录后变成桌宠；双击宠物打开聊天，右键单击宠物弹出菜单（设置 / 关于 / 退出），选中菜单项才打开对应界面；右键双击宠物退出；聊天栏状态行显示版本号
- **Ctrl+H**：最小化游戏窗口，再按一次还原并置回顶层；全局生效，窗口没焦点或被别的程序挡住时也能用（不拦截按键，别的程序照样收到 Ctrl+H）
- 右键菜单「设置…」打开标准设置窗口（360×470，贴在宠物头顶），可调聊天栏透明度：整个聊天界面（背景、文字、输入框、发送/收起按钮）由 CanvasGroup 统一淡入淡出；低于 45% 自动切换白底黑字，也可用 `[` `]` 或 Ctrl+滚轮调整。后续设置项统一加在这个面板里
- 程序图标为库洛米头部；包内已剔除构建日志和账号缓存，不含任何个人数据

源码、Unity 工程和服务端部署见 [client](client/README.md) 与 [server](server/README.md)。
