using System;
using System.Collections.Generic;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// Unity C# 客户端（网络层 + 两阶段 UGUI）。
/// 协议: [4 字节长度(小端, 含 6 字节头)] [2 字节 cmd(小端)] [UTF-8 body]
///
/// 用法: 新建空 GameObject, 挂上本脚本即可。运行时自动创建 Canvas 与全部控件。
/// 界面分两步：启动只显示登录页（注册 / 账号登录）；收到 OK 响应后切到聊天页。
/// 网络收包在后台线程, 通过主线程队列派发, 避免 Unity API 跨线程报错。
/// </summary>
[DisallowMultipleComponent]
public class GameClient : MonoBehaviour
{
    [Header("服务器地址")]
    public string host = "106.52.75.214";
    public int port = 9000;

    [Header("UGUI 外观")]
    [Tooltip("留空则自动选系统中文字体")]
    public Font uiFont;
    public Vector2 referenceResolution = new Vector2(720f, 1280f);

    [Tooltip("自动心跳间隔（秒），需小于服务端 heartbeat 超时，默认服务端为 60 秒")]
    public float heartbeatIntervalSeconds = 15f;

    // 与服务端 packet.h 保持一致
    public static class Cmd
    {
        public const ushort C2S_LOGIN = 101;
        public const ushort S2C_LOGIN_RESP = 201;
        public const ushort C2S_CHAT = 102;
        public const ushort S2C_CHAT = 301;
        public const ushort C2S_MOVE = 103;
        public const ushort S2C_MOVE = 302;
        public const ushort S2C_PLAYER_LIST = 303;
        public const ushort S2C_NOTIFY = 304;
        public const ushort C2S_PING = 104;
        public const ushort S2C_PONG = 202;
        // 账号系统
        public const ushort C2S_REGISTER = 105;
        public const ushort S2C_REGISTER_RESP = 203;
        public const ushort C2S_ACCOUNT_LOGIN = 106;
        public const ushort S2C_ACCOUNT_LOGIN_RESP = 204;
    }

    private TcpClient tcp;
    private NetworkStream stream;
    private Thread recvThread;
    private volatile bool running;
    private readonly byte[] readBuf = new byte[8192];
    private readonly List<byte> packetBuffer = new List<byte>(8192);
    private readonly object bufferLock = new object();
    private readonly Queue<Action> mainThreadQueue = new Queue<Action>();
    private readonly object queueLock = new object();

    // 对外事件（外部脚本可订阅；UI 自身在 Dispatch 里直接刷新）
    public event Action<string> OnLoginResult;
    public event Action<string> OnRegisterResult;
    public event Action<string> OnAccountLoginResult;
    public event Action<string, string> OnChat;
    public event Action<uint, float, float> OnMove;
    public event Action<string> OnPlayerList;
    public event Action<string> OnNotice;
    public event Action<bool> OnConnectionChanged;
    public event Action OnPong;

    private string status = "未连接";
    private float lastPingTime;
    private float lastPongTime = -1f;
    private bool loggedIn;

    // ---- UGUI 控件 ----
    private Font font;
    private RectTransform safeRoot;
    private GameObject loginPanel;
    private GameObject chatPanel;
    private Text loginStatusText;
    private Text loginErrorText;
    private Text chatUserText;
    private InputField userInput;
    private InputField passInput;
    private InputField chatInput;
    private Text statusText;
    private Text heartbeatText;
    private Text chatText;
    private ScrollRect chatScroll;
    private readonly List<string> lines = new List<string>();
    private const int MaxLines = 40;

    /// <summary>供外部读取当前连接状态文本。</summary>
    public string Status { get { return status; } }

    void Awake()
    {
        font = uiFont != null ? uiFont : PickFont();
        BuildUI();
    }

    void Start()
    {
        Connect();
    }

    public void Connect()
    {
        if (running) return;
        try
        {
            tcp = new TcpClient();
            tcp.Connect(host, port);
            stream = tcp.GetStream();
            running = true;
            loggedIn = false;
            lastPingTime = Time.realtimeSinceStartup;
            lastPongTime = -1f;
            recvThread = new Thread(RecvLoop) { IsBackground = true };
            recvThread.Start();
            SetStatus("已连接 " + host + ":" + port);
            Enqueue(() =>
            {
                Append("[系统] 已连接");
                OnConnectionChanged?.Invoke(true);
            });
        }
        catch (Exception e)
        {
            SetStatus("连接失败: " + e.Message);
            Enqueue(() =>
            {
                if (loginErrorText != null) loginErrorText.text = "连接失败: " + e.Message;
            });
        }
    }

    public void Send(ushort cmd, string body = "")
    {
        if (!running || stream == null) return;
        try
        {
            byte[] payload = string.IsNullOrEmpty(body)
                ? new byte[0]
                : Encoding.UTF8.GetBytes(body);
            int len = 6 + payload.Length;
            byte[] frame = new byte[len];
            WriteU32LE(frame, 0, (uint)len);
            WriteU16LE(frame, 4, cmd);
            Buffer.BlockCopy(payload, 0, frame, 6, payload.Length);
            stream.Write(frame, 0, frame.Length);
        }
        catch (Exception e)
        {
            SetStatus("发送失败: " + e.Message);
        }
    }

    /// <summary>注册账号（成功后服务端会直接视为已登录）。</summary>
    public void Register(string username, string password)
    {
        if (!running) { SetStatus("未连接, 无法注册"); return; }
        if (string.IsNullOrEmpty(username) || string.IsNullOrEmpty(password))
        {
            SetStatus("用户名或密码为空");
            return;
        }
        Send(Cmd.C2S_REGISTER, username + "|" + password);
    }

    /// <summary>用已有账号登录。</summary>
    public void AccountLogin(string username, string password)
    {
        if (!running) { SetStatus("未连接, 无法登录"); return; }
        if (string.IsNullOrEmpty(username) || string.IsNullOrEmpty(password))
        {
            SetStatus("用户名或密码为空");
            return;
        }
        Send(Cmd.C2S_ACCOUNT_LOGIN, username + "|" + password);
    }

    private void RecvLoop()
    {
        try
        {
            while (running)
            {
                int n = stream.Read(readBuf, 0, readBuf.Length);
                if (n <= 0) break;

                lock (bufferLock)
                {
                    for (int i = 0; i < n; i++) packetBuffer.Add(readBuf[i]);
                }
                ParsePackets();
            }
        }
        catch (Exception e)
        {
            SetStatus("连接断开: " + e.Message);
        }
        finally
        {
            running = false;
            Enqueue(() =>
            {
                Append("[系统] 连接断开");
                OnConnectionChanged?.Invoke(false);
            });
        }
    }

    private void ParsePackets()
    {
        while (true)
        {
            byte[] frame;
            lock (bufferLock)
            {
                if (packetBuffer.Count < 6) return;
                uint len = ReadU32LE(packetBuffer, 0);
                if (len < 6 || len > 1024 * 1024)
                {
                    packetBuffer.Clear();
                    SetStatus("非法包长, 已清空缓冲");
                    return;
                }
                if (packetBuffer.Count < len) return;

                frame = new byte[len];
                for (int i = 0; i < len; i++) frame[i] = packetBuffer[i];
                packetBuffer.RemoveRange(0, (int)len);
            }

            ushort cmd = ReadU16LE(frame, 4);
            string body = frame.Length > 6
                ? Encoding.UTF8.GetString(frame, 6, frame.Length - 6)
                : "";
            Enqueue(() => Dispatch(cmd, body));
        }
    }

    private void Dispatch(ushort cmd, string body)
    {
        switch (cmd)
        {
            case Cmd.S2C_REGISTER_RESP:
                Append("[注册] " + body);
                if (IsOk(body)) ShowChat(body);
                else if (loginErrorText != null) loginErrorText.text = "注册失败: " + body;
                OnRegisterResult?.Invoke(body);
                break;
            case Cmd.S2C_ACCOUNT_LOGIN_RESP:
                Append("[账号登录] " + body);
                if (IsOk(body)) ShowChat(body);
                else if (loginErrorText != null) loginErrorText.text = "登录失败: " + body;
                OnAccountLoginResult?.Invoke(body);
                break;
            case Cmd.S2C_LOGIN_RESP:
                Append("[系统] 登录: " + body);
                OnLoginResult?.Invoke(body);
                break;
            case Cmd.S2C_CHAT:
            {
                int sep = body.IndexOf('|');
                if (sep > 0)
                {
                    string who = body.Substring(0, sep);
                    string text = body.Substring(sep + 1);
                    Append(who + ": " + text);
                    OnChat?.Invoke(who, text);
                }
                break;
            }
            case Cmd.S2C_MOVE:
            {
                string[] parts = body.Split('|');
                if (parts.Length == 2)
                {
                    string[] xy = parts[1].Split(',');
                    if (xy.Length == 2 &&
                        uint.TryParse(parts[0], out uint id) &&
                        float.TryParse(xy[0], out float x) &&
                        float.TryParse(xy[1], out float y))
                    {
                        Append("[移动] " + id + " -> " + x + "," + y);
                        OnMove?.Invoke(id, x, y);
                    }
                }
                break;
            }
            case Cmd.S2C_PLAYER_LIST:
                Append("[在线] " + body);
                OnPlayerList?.Invoke(body);
                break;
            case Cmd.S2C_NOTIFY:
                Append("[系统] " + body);
                OnNotice?.Invoke(body);
                break;
            case Cmd.S2C_PONG:
                lastPongTime = Time.realtimeSinceStartup;
                OnPong?.Invoke();
                break;
        }
    }

    private static bool IsOk(string body)
    {
        // 服务端成功响应为 "OK|uid" 或 "OK|uid|username"，失败为 "ERR|..."
        return !string.IsNullOrEmpty(body) &&
               body.StartsWith("OK|", StringComparison.Ordinal);
    }

    /// <summary>登录/注册成功后：隐藏登录页，显示聊天页。</summary>
    private void ShowChat(string body)
    {
        if (loggedIn) return;
        loggedIn = true;

        string[] parts = body.Split('|');
        string uid = parts.Length > 1 ? parts[1] : "?";
        string name = parts.Length > 2
            ? parts[2]
            : (userInput != null ? userInput.text : "玩家");
        if (chatUserText != null)
            chatUserText.text = "玩家: " + name + "   uid=" + uid;
        if (loginErrorText != null) loginErrorText.text = "";
        if (loginPanel != null) loginPanel.SetActive(false);
        if (chatPanel != null) chatPanel.SetActive(true);
        Append("[系统] 登录成功: " + name);
    }

    void Update()
    {
        // 主线程队列：把后台线程收到的包派发到主线程
        lock (queueLock)
        {
            while (mainThreadQueue.Count > 0)
                mainThreadQueue.Dequeue()();
        }

        // 安全区：避开刘海 / 状态栏
        if (safeRoot != null && Screen.width > 0 && Screen.height > 0)
        {
            Rect s = Screen.safeArea;
            safeRoot.anchorMin = new Vector2(
                Mathf.Clamp01(s.x / Screen.width),
                Mathf.Clamp01(s.y / Screen.height));
            safeRoot.anchorMax = new Vector2(
                Mathf.Clamp01((s.x + s.width) / Screen.width),
                Mathf.Clamp01((s.y + s.height) / Screen.height));
        }

        if (statusText != null)
            statusText.text = "状态: " + status;
        if (loginStatusText != null)
            loginStatusText.text = "连接状态: " + status;
        if (heartbeatText != null)
            heartbeatText.text = "心跳: " + (lastPongTime < 0f
                ? "等待中"
                : Mathf.FloorToInt(Time.realtimeSinceStartup - lastPongTime) + " 秒前 PONG");

        // 保活：服务端超过 heartbeat 秒没收到任何包会断开连接
        if (running && stream != null && heartbeatIntervalSeconds > 0f &&
            Time.realtimeSinceStartup - lastPingTime >= heartbeatIntervalSeconds)
        {
            lastPingTime = Time.realtimeSinceStartup;
            Send(Cmd.C2S_PING);
        }
    }

    private void Enqueue(Action a)
    {
        lock (queueLock) mainThreadQueue.Enqueue(a);
    }

    private void SetStatus(string s)
    {
        string v = s;
        Enqueue(() => status = v);
    }

    void OnDestroy()
    {
        running = false;
        try { stream?.Close(); tcp?.Close(); } catch { }
    }

    // ---------------------------------------------------------------- UI 构建

    private void BuildUI()
    {
        GameObject canvasGo = new GameObject("LLGame_UGUI_Canvas");
        Canvas canvas = canvasGo.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 100;

        CanvasScaler scaler = canvasGo.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = referenceResolution;
        // 0 = 完全按宽度匹配：分辨率/宽高比怎么变，画布逻辑宽度恒等于参考宽，控件宽度不变。
        scaler.matchWidthOrHeight = 0f;
        canvasGo.AddComponent<GraphicRaycaster>();
        EnsureEventSystem();

        // 安全区根节点：Update 里按 Screen.safeArea 改 anchor，避开刘海/状态栏
        safeRoot = CreateRect("SafeAreaRoot", canvasGo.transform);
        Stretch(safeRoot);
        Image safeBg = safeRoot.gameObject.AddComponent<Image>();
        safeBg.color = new Color(0f, 0f, 0f, 0.35f);
        safeBg.raycastTarget = false;

        loginPanel = CreatePanel("LoginPanel", safeRoot);
        BuildLoginUI(loginPanel.transform);

        chatPanel = CreatePanel("ChatPanel", safeRoot);
        BuildChatUI(chatPanel.transform);
        chatPanel.SetActive(false);   // 启动只显示登录页
    }

    private static GameObject CreatePanel(string name, Transform parent)
    {
        RectTransform rt = CreateRect(name, parent);
        Stretch(rt);
        Image bg = rt.gameObject.AddComponent<Image>();
        bg.color = new Color(0.04f, 0.05f, 0.07f, 0.98f);
        return rt.gameObject;
    }

    /// <summary>面板里居中的卡片：宽度固定 680，高度按安全区拉伸。</summary>
    private static RectTransform CreateCard(Transform parent)
    {
        RectTransform card = CreateRect("Card", parent);
        card.anchorMin = new Vector2(0.5f, 0f);
        card.anchorMax = new Vector2(0.5f, 1f);
        card.pivot = new Vector2(0.5f, 0.5f);
        card.anchoredPosition = Vector2.zero;
        card.sizeDelta = new Vector2(680f, -80f);

        Image bg = card.gameObject.AddComponent<Image>();
        bg.color = new Color(0.08f, 0.09f, 0.12f, 0.96f);

        VerticalLayoutGroup v = card.gameObject.AddComponent<VerticalLayoutGroup>();
        v.padding = new RectOffset(24, 24, 20, 20);
        v.spacing = 12f;
        v.childAlignment = TextAnchor.UpperCenter;
        v.childControlWidth = true;
        v.childControlHeight = true;
        v.childForceExpandWidth = true;
        v.childForceExpandHeight = false;
        return card;
    }

    private void BuildLoginUI(Transform parent)
    {
        RectTransform card = CreateCard(parent);

        AddText(card, "LLGame 登录", 34, 60f);
        loginStatusText = AddText(card, "连接状态: 未连接", 22, 34f);
        loginErrorText = AddText(card, "", 20, 0f);
        loginErrorText.color = new Color(1f, 0.5f, 0.5f);

        AddText(card, "--- 账号 ---", 26, 34f);
        AddInputRow(card, "用户名", false, out userInput);
        AddInputRow(card, "密码", true, out passInput);

        RectTransform row = AddRow(card, 60f);
        AddButton(row, "注册", OnRegisterClick);
        AddButton(row, "账号登录", OnLoginClick);

        AddText(card, "没有账号？填好用户名和密码后点「注册」", 18, 40f);
    }

    private void BuildChatUI(Transform parent)
    {
        RectTransform card = CreateCard(parent);

        statusText = AddText(card, "状态: 未连接", 24, 34f);
        chatUserText = AddText(card, "玩家: ", 22, 30f);
        heartbeatText = AddText(card, "心跳: 等待中", 22, 30f);

        AddText(card, "--- 消息 ---", 26, 34f);
        chatScroll = AddChatScroll(card, 440f);

        RectTransform inputRow = AddRow(card, 64f);
        chatInput = AddInput(inputRow, "输入消息", false);
        AddButton(inputRow, "发送", OnSendClick, 140f);

        RectTransform actionRow = AddRow(card, 60f);
        AddButton(actionRow, "发送移动坐标 (10,20)", OnMoveClick);
        AddButton(actionRow, "Ping", OnPingClick, 160f);
    }

    private static RectTransform CreateRect(string name, Transform parent)
    {
        GameObject go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        return (RectTransform)go.transform;
    }

    private static void Stretch(RectTransform rt)
    {
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
    }

    private Text AddText(Transform parent, string content, int size, float height)
    {
        RectTransform rt = CreateRect("Text", parent);
        LayoutElement le = rt.gameObject.AddComponent<LayoutElement>();
        // height <= 0 时不覆盖 Text 自身的 preferredHeight（聊天内容要能撑开 ScrollRect）
        if (height > 0f) le.preferredHeight = height;

        Text t = rt.gameObject.AddComponent<Text>();
        t.font = font;
        t.fontSize = size;
        t.text = content;
        t.color = Color.white;
        t.alignment = TextAnchor.MiddleLeft;
        t.horizontalOverflow = HorizontalWrapMode.Wrap;
        t.verticalOverflow = VerticalWrapMode.Overflow;
        t.raycastTarget = false;
        return t;
    }

    private static RectTransform AddRow(Transform parent, float height)
    {
        RectTransform rt = CreateRect("Row", parent);
        LayoutElement le = rt.gameObject.AddComponent<LayoutElement>();
        le.preferredHeight = height;

        HorizontalLayoutGroup h = rt.gameObject.AddComponent<HorizontalLayoutGroup>();
        h.spacing = 12f;
        h.childAlignment = TextAnchor.MiddleCenter;
        h.childControlWidth = true;
        h.childControlHeight = true;
        h.childForceExpandWidth = true;
        h.childForceExpandHeight = true;
        return rt;
    }

    private void AddInputRow(Transform parent, string label, bool password,
                             out InputField field)
    {
        RectTransform row = AddRow(parent, 60f);
        Text lab = AddText(row, label, 24, 60f);
        LayoutElement labLe = lab.GetComponent<LayoutElement>();
        labLe.preferredWidth = 110f;
        labLe.flexibleWidth = 0f;
        field = AddInput(row, password ? "输入密码" : "输入用户名", password);
    }

    private InputField AddInput(Transform parent, string placeholder, bool password)
    {
        RectTransform rt = CreateRect("InputField", parent);
        LayoutElement le = rt.gameObject.AddComponent<LayoutElement>();
        le.preferredHeight = 56f;
        le.flexibleWidth = 1f;

        Image bg = rt.gameObject.AddComponent<Image>();
        bg.color = new Color(1f, 1f, 1f, 0.14f);

        InputField field = rt.gameObject.AddComponent<InputField>();
        field.lineType = InputField.LineType.SingleLine;
        field.contentType = password
            ? InputField.ContentType.Password
            : InputField.ContentType.Standard;

        Text text = AddText(rt, "", 24, 0f);
        Stretch(text.rectTransform);
        text.rectTransform.offsetMin = new Vector2(12f, 4f);
        text.rectTransform.offsetMax = new Vector2(-12f, -4f);
        text.alignment = TextAnchor.MiddleLeft;
        text.supportRichText = false;
        field.textComponent = text;

        Text ph = AddText(rt, placeholder, 22, 0f);
        Stretch(ph.rectTransform);
        ph.rectTransform.offsetMin = new Vector2(12f, 4f);
        ph.rectTransform.offsetMax = new Vector2(-12f, -4f);
        ph.color = new Color(1f, 1f, 1f, 0.45f);
        field.placeholder = ph;

        return field;
    }

    private Button AddButton(Transform parent, string label,
                             UnityEngine.Events.UnityAction action,
                             float preferredWidth = -1f)
    {
        RectTransform rt = CreateRect("Button", parent);
        LayoutElement le = rt.gameObject.AddComponent<LayoutElement>();
        le.preferredHeight = 56f;
        if (preferredWidth > 0f)
        {
            le.preferredWidth = preferredWidth;
            le.flexibleWidth = 0f;
        }
        else
        {
            le.flexibleWidth = 1f;
        }

        Image bg = rt.gameObject.AddComponent<Image>();
        bg.color = new Color(0.20f, 0.45f, 0.85f, 0.95f);

        Button btn = rt.gameObject.AddComponent<Button>();
        btn.targetGraphic = bg;
        btn.onClick.AddListener(action);

        Text t = AddText(rt, label, 24, 0f);
        Stretch(t.rectTransform);
        t.alignment = TextAnchor.MiddleCenter;
        return btn;
    }

    private ScrollRect AddChatScroll(Transform parent, float height)
    {
        RectTransform rt = CreateRect("ChatScroll", parent);
        LayoutElement le = rt.gameObject.AddComponent<LayoutElement>();
        le.preferredHeight = height;
        le.flexibleHeight = 1f;  // 面板高度变化时，聊天区吸收多余/不足的高度

        Image bg = rt.gameObject.AddComponent<Image>();
        bg.color = new Color(0f, 0f, 0f, 0.35f);

        ScrollRect sr = rt.gameObject.AddComponent<ScrollRect>();
        sr.horizontal = false;
        sr.vertical = true;
        sr.movementType = ScrollRect.MovementType.Clamped;

        RectTransform viewport = CreateRect("Viewport", rt);
        Stretch(viewport);
        viewport.offsetMin = new Vector2(8f, 8f);
        viewport.offsetMax = new Vector2(-8f, -8f);
        Image maskImg = viewport.gameObject.AddComponent<Image>();
        maskImg.color = new Color(1f, 1f, 1f, 0.01f);
        Mask mask = viewport.gameObject.AddComponent<Mask>();
        mask.showMaskGraphic = false;
        sr.viewport = viewport;

        RectTransform content = CreateRect("Content", viewport);
        content.anchorMin = new Vector2(0f, 1f);
        content.anchorMax = new Vector2(1f, 1f);
        content.pivot = new Vector2(0.5f, 1f);
        content.anchoredPosition = Vector2.zero;
        content.sizeDelta = Vector2.zero;

        VerticalLayoutGroup vl = content.gameObject.AddComponent<VerticalLayoutGroup>();
        vl.padding = new RectOffset(4, 4, 4, 4);
        vl.spacing = 4f;
        vl.childControlWidth = true;
        vl.childControlHeight = true;
        vl.childForceExpandWidth = true;
        vl.childForceExpandHeight = false;

        ContentSizeFitter fitter = content.gameObject.AddComponent<ContentSizeFitter>();
        fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        sr.content = content;

        chatText = AddText(content, "", 22, 0f);
        chatText.alignment = TextAnchor.UpperLeft;
        return sr;
    }

    private static void EnsureEventSystem()
    {
        if (UnityEngine.Object.FindObjectOfType<EventSystem>() != null) return;
        GameObject go = new GameObject("EventSystem");
        go.AddComponent<EventSystem>();
#if ENABLE_INPUT_SYSTEM && PACKAGE_INPUTSYSTEM
        go.AddComponent<UnityEngine.InputSystem.UI.InputSystemUIInputModule>();
#else
        go.AddComponent<StandaloneInputModule>();
#endif
    }

    private static Font PickFont()
    {
        // 中文字体优先，否则内置 Arial 会显示方块
        string[] names = { "Microsoft YaHei", "SimHei", "Noto Sans CJK SC",
                           "PingFang SC", "Arial" };
        Font f = Font.CreateDynamicFontFromOSFont(names, 24);
        return f != null ? f : Resources.GetBuiltinResource<Font>("Arial.ttf");
    }

    // ---------------------------------------------------------------- UI 事件

    private void Append(string line)
    {
        lines.Add(line);
        while (lines.Count > MaxLines) lines.RemoveAt(0);
        if (chatText == null) return;

        chatText.text = string.Join("\n", lines.ToArray());
        Canvas.ForceUpdateCanvases();
        if (chatScroll != null) chatScroll.verticalNormalizedPosition = 0f;
    }

    private void OnRegisterClick()
    {
        if (userInput != null && passInput != null)
            Register(userInput.text, passInput.text);
    }

    private void OnLoginClick()
    {
        if (userInput != null && passInput != null)
            AccountLogin(userInput.text, passInput.text);
    }

    private void OnSendClick()
    {
        if (chatInput == null) return;
        string msg = chatInput.text;
        if (string.IsNullOrEmpty(msg)) return;
        Send(Cmd.C2S_CHAT, msg);
        chatInput.text = "";
    }

    private void OnMoveClick()
    {
        Send(Cmd.C2S_MOVE, "10,20");
    }

    private void OnPingClick()
    {
        Send(Cmd.C2S_PING, "");
    }

    // ---------------------------------------------------------------- 字节工具

    private static void WriteU32LE(byte[] b, int off, uint v)
    {
        b[off] = (byte)(v & 0xFF);
        b[off + 1] = (byte)((v >> 8) & 0xFF);
        b[off + 2] = (byte)((v >> 16) & 0xFF);
        b[off + 3] = (byte)((v >> 24) & 0xFF);
    }

    private static void WriteU16LE(byte[] b, int off, ushort v)
    {
        b[off] = (byte)(v & 0xFF);
        b[off + 1] = (byte)((v >> 8) & 0xFF);
    }

    private static uint ReadU32LE(List<byte> b, int off)
    {
        // 先转 uint 再位移, 避免 byte 经 int 符号扩展导致高字节被污染
        return (uint)b[off]
             | ((uint)b[off + 1] << 8)
             | ((uint)b[off + 2] << 16)
             | ((uint)b[off + 3] << 24);
    }

    private static ushort ReadU16LE(byte[] b, int off)
    {
        return (ushort)(b[off] | (b[off + 1] << 8));
    }
}
