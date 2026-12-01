using System;
using System.Collections;
using System.Collections.Generic;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// Unity C# 客户端（网络层 + 纯 prefab 驱动的 UGUI）。
/// 协议: [4 字节长度(小端, 含 6 字节头)] [2 字节 cmd(小端)] [UTF-8 body]
///
/// 用法: 新建空 GameObject 挂上本脚本，把做好的 UI prefab 拖到 uiPrefab 字段。
/// prefab 根节点需挂 Canvas；节点命名必须按 README 的层级约定，代码按名字找控件绑定。
/// 启动只显示登录页；登录成功后进入桌宠态（播放待机序列帧），双击宠物才打开聊天页。
/// 网络收包在后台线程，通过主线程队列派发，避免 Unity API 跨线程报错。
/// </summary>
[DisallowMultipleComponent]
public class GameClient : MonoBehaviour
{
    [Header("服务器地址")]
    public string host = "106.52.75.214";
    public int port = 9000;

    [Header("UI Prefab")]
    [Tooltip("拖入做好的 UI prefab（根节点需挂 Canvas），控件命名见 client/README.md")]
    public GameObject uiPrefab;

    [Tooltip("自动心跳间隔（秒），需小于服务端 heartbeat 超时，默认服务端为 60 秒")]
    public float heartbeatIntervalSeconds = 15f;

    [Header("桌宠")]
    [Tooltip("待机序列帧，留空则自动从 Resources/Kuromi/Idle 加载；运行 LLGame > Build UI Prefabs 会自动绑定")]
    public Sprite[] idleFrames;
    [Tooltip("待机动画帧率")]
    [Range(1f, 30f)]
    public float idleFps = 8f;
    [Tooltip("双击宠物打开聊天窗口")]
    public bool doubleClickOpensChat = true;
    [Tooltip("单击宠物时的轻微弹跳反馈")]
    public bool reactOnClick = true;
    [Tooltip("双击判定时间窗口（秒）")]
    public float doubleClickThreshold = 0.35f;

    [Header("消息提醒")]
    [Tooltip("桌宠态收到聊天消息时循环弹跳提醒，直到双击打开聊天查看")]
    public bool bounceOnMessage = true;
    [Tooltip("每轮弹跳之间的停顿（秒）")]
    public float messageBounceInterval = 0.7f;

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
    public event Action OnEnterPetMode;
    public event Action OnOpenChat;

    private string status = "未连接";
    private float lastPingTime;
    private float lastPongTime = -1f;
    private bool loggedIn;

    // ---- 从 prefab 绑定的控件 ----
    private GameObject uiRoot;
    private RectTransform safeRoot;
    private CanvasScaler canvasScaler;
    private GameObject loginPanel;
    private GameObject chatPanel;
    private GameObject petPanel;
    private Image petImage;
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

    // 桌宠动画 / 交互状态
    private int idleFrameIndex;
    private float idleFrameTimer;
    private float lastPetTapTime = -10f;
    private Coroutine petFeedback;
    private Vector3 petBaseScale = Vector3.one;
    private int unreadChatCount;   // 仅桌宠态收到、尚未在聊天页看过的消息数

    /// <summary>供外部读取当前连接状态文本。</summary>
    public string Status { get { return status; } }

    void Awake()
    {
        if (!BindUI())
        {
            Debug.LogError("[GameClient] UI prefab 绑定失败，请检查 uiPrefab 与节点命名（见 client/README.md）。");
            enabled = false;
            return;
        }
    }

    void Start()
    {
        if (enabled) Connect();
    }

    // ---------------------------------------------------------------- prefab 绑定

    /// <summary>实例化 prefab 并按约定名字找控件。缺任一必要节点都会报错并返回 false。</summary>
    private bool BindUI()
    {
        if (uiPrefab == null)
        {
            Debug.LogError("[GameClient] uiPrefab 为空，请把 UI prefab 拖到 Inspector 的 uiPrefab 字段。");
            return false;
        }

        uiRoot = Instantiate(uiPrefab, transform);
        uiRoot.name = "LLGame_UI";

        // 根节点必须是 Canvas
        if (uiRoot.GetComponent<Canvas>() == null)
            Debug.LogError("[GameClient] uiPrefab 根节点需要挂 Canvas 组件。");
        canvasScaler = uiRoot.GetComponent<CanvasScaler>();

        EnsureEventSystem();

        bool ok = true;
        safeRoot = BindRect("SafeAreaRoot", ref ok);
        loginPanel = BindGo("SafeAreaRoot/LoginPanel", ref ok);
        chatPanel = BindGo("SafeAreaRoot/ChatPanel", ref ok);

        loginStatusText = BindText("SafeAreaRoot/LoginPanel/StatusText", ref ok);
        loginErrorText   = BindText("SafeAreaRoot/LoginPanel/ErrorText", ref ok);
        chatUserText     = BindText("SafeAreaRoot/ChatPanel/UserText", ref ok);
        statusText       = BindText("SafeAreaRoot/ChatPanel/StatusText", ref ok);
        heartbeatText    = BindText("SafeAreaRoot/ChatPanel/HeartbeatText", ref ok);
        chatText         = BindText("SafeAreaRoot/ChatPanel/ChatScroll/Viewport/Content/ChatText", ref ok);

        userInput  = BindInput("SafeAreaRoot/LoginPanel/UserInput", ref ok);
        passInput  = BindInput("SafeAreaRoot/LoginPanel/PassInput", ref ok);
        chatInput  = BindInput("SafeAreaRoot/ChatPanel/ChatInput", ref ok);

        chatScroll = BindComp<ScrollRect>("SafeAreaRoot/ChatPanel/ChatScroll", ref ok);

        BindClick("SafeAreaRoot/LoginPanel/RegisterButton", OnRegisterClick, ref ok);
        BindClick("SafeAreaRoot/LoginPanel/LoginButton", OnLoginClick, ref ok);
        BindClick("SafeAreaRoot/ChatPanel/SendButton", OnSendClick, ref ok);
        BindClick("SafeAreaRoot/ChatPanel/MoveButton", OnMoveClick, ref ok);
        BindClick("SafeAreaRoot/ChatPanel/PingButton", OnPingClick, ref ok);

        // 桌宠节点是可选的：旧 prefab 没有也能正常用（登录后直接进聊天）
        bool petOk = true;
        petPanel = BindGo("SafeAreaRoot/PetPanel", ref petOk);
        if (petPanel != null)
        {
            petImage = BindComp<Image>("SafeAreaRoot/PetPanel/PetImage", ref petOk);
            if (petImage != null) petBaseScale = petImage.rectTransform.localScale;
            BindClick("SafeAreaRoot/PetPanel/PetImage", OnPetClick, ref petOk);
        }
        BindClick("SafeAreaRoot/ChatPanel/BackToPetButton", OnBackToPetClick, ref petOk);
        petPanel = petOk ? petPanel : null;
        if (!petOk)
            Debug.LogWarning("[GameClient] 桌宠节点不完整，将退回旧行为：登录后直接打开聊天页。");

        LoadIdleFrames();

        if (!ok) return false;

        loginPanel.SetActive(true);
        chatPanel.SetActive(false);   // 启动只显示登录页
        if (petPanel != null) petPanel.SetActive(false);
        Append("[系统] 界面已就绪");
        return true;
    }

    private void LoadIdleFrames()
    {
        if (idleFrames != null && idleFrames.Length > 0) return;
        idleFrames = Resources.LoadAll<Sprite>("Kuromi/Idle");
        if (idleFrames != null && idleFrames.Length > 0)
        {
            Array.Sort(idleFrames, (a, b) => string.Compare(a.name, b.name, StringComparison.Ordinal));
            Debug.Log("[GameClient] 从 Resources/Kuromi/Idle 加载了 " + idleFrames.Length + " 帧待机动画");
        }
        else if (petPanel != null)
        {
            Debug.LogWarning("[GameClient] 待机序列帧为空，桌宠不会动。运行 LLGame > Build UI Prefabs 可自动绑定，或手动拖 8 张 idle_*.png 到 idleFrames。");
        }
    }

    private Transform Find(string path, ref bool ok)
    {
        if (uiRoot == null) { ok = false; return null; }
        Transform t = uiRoot.transform.Find(path);
        if (t == null)
        {
            Debug.LogError("[GameClient] prefab 缺少节点: " + path);
            ok = false;
        }
        return t;
    }

    private GameObject BindGo(string path, ref bool ok)
    {
        Transform t = Find(path, ref ok);
        return t != null ? t.gameObject : null;
    }

    private RectTransform BindRect(string path, ref bool ok)
    {
        Transform t = Find(path, ref ok);
        if (t == null) return null;
        RectTransform rt = t.GetComponent<RectTransform>();
        if (rt == null) { Debug.LogError("[GameClient] 节点缺少 RectTransform: " + path); ok = false; }
        return rt;
    }

    private Text BindText(string path, ref bool ok)
    {
        Transform t = Find(path, ref ok);
        return t != null ? BindComp<Text>(t, path, ref ok) : null;
    }

    private InputField BindInput(string path, ref bool ok)
    {
        Transform t = Find(path, ref ok);
        return t != null ? BindComp<InputField>(t, path, ref ok) : null;
    }

    private T BindComp<T>(string path, ref bool ok) where T : Component
    {
        Transform t = Find(path, ref ok);
        return t != null ? BindComp<T>(t, path, ref ok) : null;
    }

    private T BindComp<T>(Transform t, string path, ref bool ok) where T : Component
    {
        T c = t.GetComponent<T>();
        if (c == null)
        {
            Debug.LogError("[GameClient] 节点缺少 " + typeof(T).Name + " 组件: " + path);
            ok = false;
        }
        return c;
    }

    private void BindClick(string path, UnityEngine.Events.UnityAction action, ref bool ok)
    {
        Button btn = BindComp<Button>(path, ref ok);
        if (btn != null) btn.onClick.AddListener(action);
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

    // ---------------------------------------------------------------- 网络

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
                if (IsOk(body)) ShowPet(body);
                else if (loginErrorText != null) loginErrorText.text = "注册失败: " + body;
                OnRegisterResult?.Invoke(body);
                break;
            case Cmd.S2C_ACCOUNT_LOGIN_RESP:
                Append("[账号登录] " + body);
                if (IsOk(body)) ShowPet(body);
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
                    NotifyPetNewMessage();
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

    /// <summary>登录/注册成功后：隐藏登录页，进入桌宠态（或旧 prefab 直接进聊天）。</summary>
    private void ShowPet(string body)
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

        if (petPanel != null)
        {
            chatPanel.SetActive(false);
            petPanel.SetActive(true);
            idleFrameIndex = 0;
            idleFrameTimer = 0f;
            SetWindowMode(true);
            OnEnterPetMode?.Invoke();
            Append("[系统] 登录成功: " + name + "（双击桌宠打开聊天）");
        }
        else
        {
            if (chatPanel != null) chatPanel.SetActive(true);
            Append("[系统] 登录成功: " + name);
        }
    }

    /// <summary>双击桌宠 → 打开聊天窗口。</summary>
    public void OpenChat()
    {
        if (!loggedIn) return;
        // 打开聊天即视为已读：清掉未读计数并停止弹跳提醒
        unreadChatCount = 0;
        StopPetFeedback();
        if (petPanel != null) petPanel.SetActive(false);
        if (chatPanel != null) chatPanel.SetActive(true);
        if (petPanel != null) SetWindowMode(false);
        OnOpenChat?.Invoke();
        Canvas.ForceUpdateCanvases();
        if (chatScroll != null) chatScroll.verticalNormalizedPosition = 0f;
    }

    /// <summary>聊天页的「回到桌宠」按钮。</summary>
    public void ShowPetAgain()
    {
        if (!loggedIn) return;
        if (chatPanel != null) chatPanel.SetActive(false);
        if (petPanel != null)
        {
            petPanel.SetActive(true);
            SetWindowMode(true);
            OnEnterPetMode?.Invoke();
        }
    }

    /// <summary>切换桌宠小窗口 / 聊天大窗口。编辑器下不改窗口尺寸。</summary>
    private void SetWindowMode(bool pet)
    {
#if !UNITY_EDITOR && UNITY_STANDALONE_WIN
        if (canvasScaler != null)
            canvasScaler.referenceResolution = pet ? new Vector2(360f, 400f) : new Vector2(1200f, 800f);
        TransparentWindow tw = FindObjectOfType<TransparentWindow>();
        if (tw != null)
        {
            tw.SetFrameless(pet);
            tw.Resize(pet ? 360 : 900, pet ? 400 : 640);
        }
#endif
    }

    void Update()
    {
        // 主线程队列：把后台线程收到的包派发到主线程
        lock (queueLock)
        {
            while (mainThreadQueue.Count > 0)
                mainThreadQueue.Dequeue()();
        }

        if (!enabled) return;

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

        // 桌宠待机序列帧
        if (petPanel != null && petPanel.activeSelf && petImage != null &&
            idleFrames != null && idleFrames.Length > 0)
        {
            idleFrameTimer += Time.deltaTime;
            float interval = 1f / Mathf.Max(1f, idleFps);
            while (idleFrameTimer >= interval)
            {
                idleFrameTimer -= interval;
                idleFrameIndex = (idleFrameIndex + 1) % idleFrames.Length;
                petImage.sprite = idleFrames[idleFrameIndex];
            }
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

    private void OnPetClick()
    {
        if (!loggedIn) return;
        float now = Time.realtimeSinceStartup;

        if (doubleClickOpensChat && now - lastPetTapTime <= doubleClickThreshold)
        {
            lastPetTapTime = -10f;
            OpenChat();
            return;
        }

        lastPetTapTime = now;
        // 有未读消息时由提醒循环接管弹跳，不再叠加单击反馈
        if (reactOnClick && petImage != null && unreadChatCount == 0)
        {
            StopPetFeedback();
            petFeedback = StartCoroutine(PetBounce());
        }
    }

    /// <summary>桌宠态收到新消息：记一笔未读，启动循环弹跳。已在聊天页看过的不算。</summary>
    private void NotifyPetNewMessage()
    {
        if (!bounceOnMessage) return;
        if (petPanel == null || !petPanel.activeSelf || petImage == null) return;
        unreadChatCount++;
        if (petFeedback == null)
            petFeedback = StartCoroutine(PetNotifyLoop());
    }

    /// <summary>未读期间持续弹跳；一旦打开聊天（未读清零）就退出。</summary>
    private IEnumerator PetNotifyLoop()
    {
        RectTransform rt = petImage.rectTransform;
        const float hopDuration = 0.2f;
        float pause = Mathf.Max(0.05f, messageBounceInterval);

        while (unreadChatCount > 0 && petPanel != null && petPanel.activeSelf)
        {
            // 一次弹跳
            float t = 0f;
            while (t < hopDuration && unreadChatCount > 0)
            {
                t += Time.deltaTime;
                float k = Mathf.Sin(Mathf.Clamp01(t / hopDuration) * Mathf.PI);
                rt.localScale = petBaseScale * (1f + 0.14f * k);
                yield return null;
            }
            rt.localScale = petBaseScale;

            // 停顿后再跳下一轮
            float wait = 0f;
            while (wait < pause && unreadChatCount > 0)
            {
                wait += Time.deltaTime;
                yield return null;
            }
        }
        rt.localScale = petBaseScale;
        petFeedback = null;
    }

    /// <summary>停止当前弹跳协程并把宠物缩放回初始大小。</summary>
    private void StopPetFeedback()
    {
        if (petFeedback != null)
        {
            StopCoroutine(petFeedback);
            petFeedback = null;
        }
        if (petImage != null) petImage.rectTransform.localScale = petBaseScale;
    }

    private IEnumerator PetBounce()
    {
        RectTransform rt = petImage.rectTransform;
        const float duration = 0.18f;
        float t = 0f;
        while (t < duration)
        {
            t += Time.deltaTime;
            float k = Mathf.Sin(Mathf.Clamp01(t / duration) * Mathf.PI);
            rt.localScale = petBaseScale * (1f + 0.08f * k);
            yield return null;
        }
        rt.localScale = petBaseScale;
        petFeedback = null;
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

    private void OnBackToPetClick()
    {
        ShowPetAgain();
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

/// <summary>
/// 挂在桌宠 PetImage 上：按住宠物拖动即可移动整个窗口（Windows 独立包）。
/// 与 Button 的点击互不冲突：拖动走 OnDrag，单击/双击仍由 Button.onClick 处理。
/// </summary>
public class PetDragHandler : MonoBehaviour, IDragHandler
{
    public void OnDrag(PointerEventData eventData)
    {
        TransparentWindow tw = FindObjectOfType<TransparentWindow>();
        if (tw == null) return;
        // UGUI 的 delta.y 向上为正，Windows 屏幕坐标向下为正，所以取反
        tw.MoveBy(Mathf.RoundToInt(eventData.delta.x), Mathf.RoundToInt(-eventData.delta.y));
    }
}
