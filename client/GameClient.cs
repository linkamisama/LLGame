using System;
using System.Collections.Generic;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using UnityEngine;

/// <summary>
/// Unity C# 客户端, 对应 C++ 服务端的帧协议:
/// [4 字节长度(小端, 含 6 字节头)] [2 字节 cmd(小端)] [UTF-8 body]
///
/// 用法: 新建空 GameObject, 挂上本脚本, 填 host/port, 运行后按 GUI 按钮。
/// 网络收包在后台线程, 通过主线程队列派发, 避免 Unity API 跨线程报错。
/// </summary>
public class GameClient : MonoBehaviour
{
    [Header("服务器地址")]
    public string host = "106.52.75.214";
    public int port = 9000;
    public string playerName = "UnityPlayer";
    public bool autoGuestLogin = true;  // 连接后自动以游客身份登录（旧行为）
    public bool showIMGUI = false;      // 默认关闭旧 IMGUI 面板，改用 UGUI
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

    public event Action<string> OnLoginResult;
    public event Action<string> OnRegisterResult;
    public event Action<string> OnAccountLoginResult;
    public event Action<string, string> OnChat;
    public event Action<uint, float, float> OnMove;
    public event Action<string> OnPlayerList;
    public event Action<string> OnNotice;
    public event Action<bool> OnConnectionChanged;
    public event Action OnPong;  // UGUI 心跳状态用

    private string chatInput = "";
    private string status = "未连接";
    private readonly List<string> chatLog = new List<string>();
    private const int MaxChatLog = 8;
    private Vector2 chatScroll;

    // 账号界面输入
    private string accountUser = "";
    private string accountPass = "";

    // 自动心跳：服务端 60 秒无收包会踢人，这里每 15 秒发一次 Ping
    private float lastPingTime;
    private float lastPongTime = -1f;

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
            lastPingTime = Time.realtimeSinceStartup;
            lastPongTime = -1f;
            recvThread = new Thread(RecvLoop) { IsBackground = true };
            recvThread.Start();
            SetStatus("已连接 " + host + ":" + port);
            Enqueue(() => OnConnectionChanged?.Invoke(true));
            if (autoGuestLogin)
                Send(Cmd.C2S_LOGIN, playerName);
        }
        catch (Exception e)
        {
            SetStatus("连接失败: " + e.Message);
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
            Enqueue(() => OnConnectionChanged?.Invoke(false));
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

    private void AppendLog(string line)
    {
        lock (chatLog)
        {
            chatLog.Add(line);
            while (chatLog.Count > MaxChatLog) chatLog.RemoveAt(0);
        }
    }

    private void Dispatch(ushort cmd, string body)
    {
        switch (cmd)
        {
            case Cmd.S2C_LOGIN_RESP:
                AppendLog("[系统] 登录: " + body);
                OnLoginResult?.Invoke(body);
                break;
            case Cmd.S2C_REGISTER_RESP:
                AppendLog("[注册] " + body);
                OnRegisterResult?.Invoke(body);
                break;
            case Cmd.S2C_ACCOUNT_LOGIN_RESP:
                AppendLog("[账号登录] " + body);
                OnAccountLoginResult?.Invoke(body);
                break;
            case Cmd.S2C_CHAT:
            {
                int sep = body.IndexOf('|');
                if (sep > 0)
                {
                    string who = body.Substring(0, sep);
                    string text = body.Substring(sep + 1);
                    AppendLog(who + ": " + text);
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
                        OnMove?.Invoke(id, x, y);
                }
                break;
            }
            case Cmd.S2C_PLAYER_LIST:
                AppendLog("[在线] " + body);
                OnPlayerList?.Invoke(body);
                break;
            case Cmd.S2C_NOTIFY:
                AppendLog("[系统] " + body);
                OnNotice?.Invoke(body);
                break;
            case Cmd.S2C_PONG:
                lastPongTime = Time.realtimeSinceStartup;
                OnPong?.Invoke();
                break;
        }
    }

    void Update()
    {
        lock (queueLock)
        {
            while (mainThreadQueue.Count > 0)
                mainThreadQueue.Dequeue()();
        }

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

    /// <summary>供 UGUI 面板读取当前连接状态文本。</summary>
    public string Status { get { return status; } }

    void OnGUI()
    {
        if (!showIMGUI) return;  // UGUI 模式下不绘制旧 IMGUI 面板
        // 设计稿坐标系：按屏幕/安全区等比缩放，手机竖屏、横屏和桌面都能完整显示
        const float designW = 420f;
        const float designH = 580f;
        Rect safe = new Rect(0f, 0f, Screen.width, Screen.height);
#if UNITY_2017_2_OR_NEWER
        safe = Screen.safeArea;  // 避开刘海、状态栏等不可见区域
#endif
        float scale = Mathf.Clamp(
            Mathf.Min(safe.width / designW, safe.height / designH), 1f, 2.4f);
        float offsetX = safe.x + (safe.width - designW * scale) * 0.5f;
        float offsetY = safe.y + (safe.height - designH * scale) * 0.5f;

        Matrix4x4 oldMatrix = GUI.matrix;
        GUI.matrix = Matrix4x4.TRS(new Vector3(offsetX, offsetY, 0f),
            Quaternion.identity, new Vector3(scale, scale, 1f));
        try
        {
            GUILayout.BeginArea(new Rect(0f, 0f, designW, designH), GUI.skin.box);
            GUILayout.Space(6f);
            GUILayout.Label("状态: " + status);
            GUILayout.Label("玩家: " + playerName);
            GUILayout.Label("心跳: " + (lastPongTime < 0f
                ? "等待中"
                : Mathf.FloorToInt(Time.realtimeSinceStartup - lastPongTime) + " 秒前 PONG"));

            GUILayout.Space(4f);
            GUILayout.Label("--- 账号 ---");
            GUILayout.BeginHorizontal();
            GUILayout.Label("用户名", GUILayout.Width(64f));
            accountUser = GUILayout.TextField(accountUser, GUILayout.Height(36f));
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            GUILayout.Label("密码", GUILayout.Width(64f));
            accountPass = GUILayout.PasswordField(accountPass, '*', GUILayout.Height(36f));
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("注册", GUILayout.Height(40f)))
                Register(accountUser, accountPass);
            if (GUILayout.Button("账号登录", GUILayout.Height(40f)))
                AccountLogin(accountUser, accountPass);
            if (GUILayout.Button("游客登录", GUILayout.Height(40f)))
                Send(Cmd.C2S_LOGIN, playerName);
            GUILayout.EndHorizontal();

            GUILayout.Space(4f);
            GUILayout.Label("--- 消息 ---");
            chatScroll = GUILayout.BeginScrollView(chatScroll, GUILayout.Height(180f));
            lock (chatLog)
            {
                foreach (string line in chatLog) GUILayout.Label(line);
            }
            GUILayout.EndScrollView();

            GUILayout.BeginHorizontal();
            chatInput = GUILayout.TextField(chatInput, GUILayout.Height(36f));
            if (GUILayout.Button("发送", GUILayout.Width(72f), GUILayout.Height(40f)))
            {
                if (!string.IsNullOrEmpty(chatInput))
                    Send(Cmd.C2S_CHAT, chatInput);
                chatInput = "";
            }
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("发送移动坐标 (10,20)", GUILayout.Height(40f)))
                Send(Cmd.C2S_MOVE, "10,20");
            if (GUILayout.Button("Ping", GUILayout.Width(80f), GUILayout.Height(40f)))
                Send(Cmd.C2S_PING, "");
            GUILayout.EndHorizontal();
            GUILayout.EndArea();
        }
        finally
        {
            GUI.matrix = oldMatrix;
        }
    }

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
