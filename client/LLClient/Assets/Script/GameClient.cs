using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Networking;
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
public partial class GameClient : MonoBehaviour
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
    [Tooltip("桌宠态收到新消息时让宠物抖一下（不再弹文字气泡，只亮未读感叹号）")]
    public bool bounceOnMessage = true;
    [Tooltip("每轮弹跳之间的停顿（秒）")]
    public float messageBounceInterval = 0.7f;

    [Header("聊天窗口")]
    [Tooltip("聊天窗口整体透明度（含背景、文字和按钮；0.15=很透，1=不透明）。运行时在设置面板或按 [ ] / Ctrl+滚轮调整，自动记住")]
    [Range(0.15f, 1f)]
    public float chatOpacity = 0.82f;
    [Tooltip("启动时不读取上次记住的透明度，始终用上面的默认值")]
    public bool resetChatOpacityOnStart;

    [Header("自动更新")]
    // 版本号用常量而非序列化字段：场景里残留的旧值会让客户端一直误判为旧版本
    private const string ClientVersion = "1.2.10";
    private const string InternalFlagFileName = "internal.txt";
    /// <summary>内网包目录里带 internal.txt，构建脚本生成；外网包没有，才检查更新。</summary>
    private static bool IsInternalBuild
    {
        get { return File.Exists(Path.Combine(Application.dataPath, "..", InternalFlagFileName)); }
    }
    /// <summary>聊天栏显示用：内网包带 -internal 后缀，便于区分。</summary>
    private static string DisplayVersion
    {
        get { return ClientVersion + (IsInternalBuild ? "-internal" : ""); }
    }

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

        // 钓鱼与背包：计时和抽鱼都由服务端裁决
        public const ushort C2S_FISH_CAST = 109;
        public const ushort S2C_FISH_CAST_RESP = 209;
        public const ushort C2S_FISH_SETTLE = 110;
        public const ushort S2C_FISH_RESULT = 210;
        public const ushort C2S_BAG_QUERY = 111;
        public const ushort S2C_BAG_DATA = 211;
        public const ushort C2S_FISH_SELL = 112;
        public const ushort S2C_FISH_SELL_RESP = 212;

        // 版本推送：登录成功时服务器主动下发，检测到发新版时再推一次
        public const ushort C2S_VERSION_QUERY = 113;
        public const ushort S2C_VERSION_INFO = 213;

        // 排行榜：body 发 "coins" / "dex"，回 "OK|type|myRank|myValue|total|name:value;..."
        public const ushort C2S_RANK_QUERY = 114;
        public const ushort S2C_RANK_DATA = 214;

        // 改名：body 发新名字，回 "OK|新名字" 或 "ERR|原因"
        public const ushort C2S_RENAME = 115;
        public const ushort S2C_RENAME_RESP = 215;

        // 角色档案：登录后先查一次；没有角色就打开创角界面。
        public const ushort C2S_CHAR_QUERY = 117;
        public const ushort S2C_CHAR_DATA = 217;
        public const ushort C2S_CHAR_CREATE = 118;
        public const ushort S2C_CHAR_CREATE_RESP = 218;

        // 地图里升级后回写角色数值：body "level|exp|hp|maxHp|mp|maxMp|str|dex|int|luk|ap|job"
        public const ushort C2S_MAP_STATE = 121, C2S_MAP_HIT = 122, C2S_CHANNEL = 123;
        public const ushort S2C_MAP_SELF = 321, S2C_MAP_PEER = 322, S2C_MAP_LEAVE = 323,
            S2C_MAP_MOBS = 324, S2C_MAP_DAMAGE = 325, S2C_CHANNEL = 326, S2C_MAP_CONTACT = 327;
        public const ushort C2S_SAVE_CHAR = 120;
        public const ushort S2C_SAVE_CHAR_RESP = 220;

        // GM 频道：只有白名单账号（服务端按账号名判定）能发能收
        public const ushort C2S_GM_CHAT = 116;
        public const ushort S2C_GM_CHAT = 216;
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
    [SerializeField, Tooltip("场景中的 UI 实例。留空时运行时从 uiPrefab 创建。")]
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
    private CanvasGroup chatCanvasGroup;   // 统一控制整个聊天界面（含按钮）的透明度
    private Image chatBgImage;
    private Image chatScrollImage;   // ChatScroll 自带一张不透明底图，必须一起处理才能真正透明
    private Image chatInputImage;
    private Coroutine scrollCoroutine;
    private Coroutine focusInputCoroutine;
    private const string ChatOpacityKey = "LLGame_ChatOpacity";

    // 右键宠物弹出的菜单（Windows 风格：先列菜单项，选中才打开对应功能界面）
    private GameObject petMenu;
    private GameObject settingsPanel;
    private GameObject aboutPanel;
    private Slider settingsOpacitySlider;
    private Text settingsOpacityValueText;
    private Text aboutText;
    private Coroutine menuOpenCoroutine;
    // 点菜单项打开面板的那一帧，鼠标按下事件还没结束，不能让「点外面关闭」把它立刻关掉
    private int overlayOpenedFrame = -1;
    private float overlayOpenedTime = -1f;

    // ---------------------------------------------------------------- 自动更新
    private const string LatestReleaseApi = "https://api.github.com/repos/linkamisama/LLGame/releases/latest";
    private const string UpdateTagKey = "LLGame.UpdateTag";
    private const string UpdateZipName = "update.zip";

    [Serializable]
    private class GithubRelease
    {
        public string tag_name;
        public GithubAsset[] assets;
    }

    [Serializable]
    private class GithubAsset
    {
        public string name;
        public string browser_download_url;
        public long size;
    }

    private string UpdateDirectory { get { return Path.Combine(Application.persistentDataPath, "LLGameUpdate"); } }
    private string UpdateZipPath { get { return Path.Combine(UpdateDirectory, UpdateZipName); } }
    private string UpdateLogPath { get { return Path.Combine(UpdateDirectory, "update.log"); } }

    // ---- 服务端版本推送（113/213）----
    // 服务器读 update.txt 登记最新版本，登录成功和心跳时主动推过来；
    // 客户端拿版本号比本地 ClientVersion，高的就弹更新窗，点了才下载。
    private const float UpdatePanelWidth = 420f;
    private const float UpdatePanelHeight = 250f;

    private GameObject updatePanel;
    private Text updateTitleText;
    private Text updateNotesText;
    private Text updateStatusText;
    private Button updateNowButton;     // 更新窗只有一个操作：立即更新
    private bool updateDownloading;
    private bool gotServerVersion;      // 收到过服务端的有效版本号，GitHub 兜底就不用跑了
    private string updateRemoteVersion = "";
    private string updateDownloadUrl = "";
    private string updateNotes = "";

#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int MessageBoxW(IntPtr hWnd, string text, string caption, uint type);
#endif

    private readonly List<string> lines = new List<string>();
    private const int MaxLines = 40;

    // 桌宠动画 / 交互状态
    private int idleFrameIndex;
    private float idleFrameTimer;
    private Sprite[] typingFrames;
    private int typingFrameIndex;
    private float typingFrameTimer;
    private float typingUntil;
    private bool typingPose;
    private float lastPetTapTime = -10f;
    private Coroutine petFeedback;
    private Vector3 petBaseScale = Vector3.one;
    private int unreadChatCount;   // 仅桌宠态收到、尚未在聊天页看过的消息数
    private GameObject unreadBadge;      // 宠物右上角的未读感叹号
    private RectTransform unreadBadgeRt;
    private Coroutine unreadBadgePulse;
    private float lastMessageBounceAt = -10f;
    private SavedAccountFile rememberedAccounts;

    /// <summary>供外部读取当前连接状态文本。</summary>
    public string Status { get { return status; } }

    protected virtual void Awake()
    {
        if (!BindUI())
        {
            Debug.LogError("[GameClient] UI prefab 绑定失败，请检查 uiPrefab 与节点命名（见 client/README.md）。");
            enabled = false;
            return;
        }
    }

    protected IEnumerator Start()
    {
        if (!enabled) yield break;
        // 读取上次记住的聊天窗口透明度
        if (!resetChatOpacityOnStart && PlayerPrefs.HasKey(ChatOpacityKey))
            chatOpacity = PlayerPrefs.GetFloat(ChatOpacityKey, chatOpacity);
        ApplyChatOpacity(chatOpacity);
        ApplyCommandLineOverrides();
        BuildPetMenu();
        // 等待场景的 EventSystem 和 Canvas 完成初始化。
        yield return null;
        Connect();
        if (!IsInternalBuild) StartCoroutine(CheckUpdateRoutine());
        // 临时自测：LLGAME_AUTOTEST=1 时自动登录并打开图鉴，方便截图验证布局
        if (System.Environment.GetEnvironmentVariable("LLGAME_AUTOTEST") == "1")
            Invoke("DebugAutoLogin", 1.5f);
    }

    /// <summary>
    /// 支持 LLClient.exe -host 127.0.0.1 -port 9000 临时改连别的服务器，
    /// 方便本机联调，不用改动 prefab 里的正式地址。
    /// </summary>
    private void ApplyCommandLineOverrides()
    {
        string[] args = System.Environment.GetCommandLineArgs();
        for (int i = 0; i < args.Length - 1; i++)
        {
            if (args[i] == "-host" && !string.IsNullOrEmpty(args[i + 1]))
                host = args[i + 1];
            else if (args[i] == "-port" && int.TryParse(args[i + 1], out int p) && p > 0 && p < 65536)
                port = p;
        }
    }

    // ---------------------------------------------------------------- 宠物右键菜单

    /// <summary>右键单击宠物：等过了双击判定窗口再弹菜单，避免挡住右键双击退出。</summary>
    public void OnPetRightClick()
    {
        if (!loggedIn) return;
        if (IsUpdatePanelOpen()) return;                 // 更新窗期间不给开菜单
        if (petMenu != null && petMenu.activeSelf) return;

        // 这一下先什么都不要动，等过了双击判定窗口、确定真要弹菜单了再收界面。
        // 原来在这里就先 ShowPetAgain() 收聊天，窗口会先缩回 135×150 的宠物小窗，
        // 0.45 秒后菜单再弹出来，看起来就像宠物「切到 idle 又切回来」闪了一下。
        if (menuOpenCoroutine != null) StopCoroutine(menuOpenCoroutine);
        menuOpenCoroutine = StartCoroutine(OpenPetMenuAfterDelay());
    }

    /// <summary>右键双击 / 左键点击 / 打开聊天时调用，取消待弹的菜单。</summary>
    public void CancelPetRightClickMenu()
    {
        if (menuOpenCoroutine == null) return;
        StopCoroutine(menuOpenCoroutine);
        menuOpenCoroutine = null;
    }

    private IEnumerator OpenPetMenuAfterDelay()
    {
        yield return new WaitForSecondsRealtime(0.45f);
        menuOpenCoroutine = null;
        if (!loggedIn) yield break;
        if (IsUpdatePanelOpen()) yield break;            // 更新窗优先级最高
        if (settingsPanel != null && settingsPanel.activeSelf) yield break;
        if (aboutPanel != null && aboutPanel.activeSelf) yield break;
        if (petMenu == null) BuildPetMenu();
        if (petMenu == null) yield break;

        // 真要弹菜单了才收界面：聊天条/图鉴/背包/设置都比菜单大，叠加会把菜单压住
        // 或把窗口撑成错的尺寸。放在这里收，整个右键过程只 resize 一次窗口，不会闪。
        CollapseChatPanel();
        HideBestiaryPanel();
        HideBackpackPanel();
        HideRankPanel();
        HideRenamePanel();
        HideSettingsPanel();
        HideAboutPanel();

        petMenu.SetActive(true);
        SetWindowMode(true, true);
    }

    private void ClosePetMenu()
    {
        CancelPetRightClickMenu();
        if (HidePetMenu()) SetWindowMode(true, true);
    }

    private bool HidePetMenu()
    {
        if (petMenu == null || !petMenu.activeSelf) return false;
        petMenu.SetActive(false);
        return true;
    }

    /// <summary>菜单项「设置…」：选中后才打开设置面板。</summary>
    private void OpenSettingsPanel()
    {
        HidePetMenu();     // 只藏菜单，不立刻缩窗，避免设置面板先被压进宠物小窗再弹出来
        HideAboutPanel();
        HideRankPanel();
        HideRenamePanel();
        if (settingsPanel == null) BuildSettingsPanel();
        if (settingsPanel == null) return;
        if (settingsOpacitySlider != null) settingsOpacitySlider.SetValueWithoutNotify(chatOpacity);
        UpdateOpacityLabel();
        settingsPanel.SetActive(true);
        overlayOpenedFrame = Time.frameCount;
        overlayOpenedTime = Time.unscaledTime;
        SetWindowMode(true, true);
    }

    private void CloseSettingsPanel()
    {
        if (HideSettingsPanel()) SetWindowMode(true, true);
    }

    private bool HideSettingsPanel()
    {
        if (settingsPanel == null || !settingsPanel.activeSelf) return false;
        settingsPanel.SetActive(false);
        return true;
    }

    /// <summary>菜单项「关于…」：选中后才打开关于面板。</summary>
    private void OpenAboutPanel()
    {
        HidePetMenu();
        HideSettingsPanel();
        HideRankPanel();
        HideRenamePanel();
        if (aboutPanel == null) BuildAboutPanel();
        if (aboutPanel == null) return;
        if (aboutText != null)
            aboutText.text = "LLGame 桌宠客户端\n版本 v" + DisplayVersion
                + "\n服务器 " + host + ":" + port
                + "\n状态 " + status
                + "\n\n双击宠物打开聊天\n有新消息时右上角出现感叹号，点它即可查看\n右键双击宠物退出\nCtrl+H 最小化 / 还原窗口";
        aboutPanel.SetActive(true);
        overlayOpenedFrame = Time.frameCount;
        SetWindowMode(true, true);
    }

    private void CloseAboutPanel()
    {
        if (HideAboutPanel()) SetWindowMode(true, true);
    }

    private bool HideAboutPanel()
    {
        if (aboutPanel == null || !aboutPanel.activeSelf) return false;
        aboutPanel.SetActive(false);
        return true;
    }

    private void UpdateOpacityLabel()
    {
        if (settingsOpacityValueText != null)
            settingsOpacityValueText.text = Mathf.RoundToInt(chatOpacity * 100f) + "%";
    }

    private static RectTransform CreateRect(Transform parent, string name)
    {
        GameObject go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        return go.GetComponent<RectTransform>();
    }

    private static Image CreateImage(Transform parent, string name, Color color, bool raycast)
    {
        GameObject go = new GameObject(name, typeof(RectTransform), typeof(Image));
        go.transform.SetParent(parent, false);
        Image img = go.GetComponent<Image>();
        img.color = color;
        img.raycastTarget = raycast;
        return img;
    }

    private static void SetRect(RectTransform rt, Vector2 amin, Vector2 amax, Vector2 omin, Vector2 omax, Vector2 pivot)
    {
        rt.anchorMin = amin;
        rt.anchorMax = amax;
        rt.pivot = pivot;
        rt.offsetMin = omin;
        rt.offsetMax = omax;
    }

    private static Text CreateMenuText(Transform parent, string name, string value, int size, TextAnchor align)
    {
        GameObject go = new GameObject(name, typeof(RectTransform), typeof(Text));
        go.transform.SetParent(parent, false);
        Text text = go.GetComponent<Text>();
        text.text = value;
        text.fontSize = size;
        text.alignment = align;
        text.color = new Color(0.92f, 0.93f, 0.96f, 1f);
        text.raycastTarget = false;
        text.horizontalOverflow = HorizontalWrapMode.Overflow;
        text.verticalOverflow = VerticalWrapMode.Overflow;
        return text;
    }

    /// <summary>
    /// 宠物头顶的浮层。宽高直接按像素写死（Canvas 参考分辨率就等于窗口像素），
    /// 这样宠物小窗怎么变，面板都不会跟着一起缩放变形。
    /// </summary>
    private GameObject CreateOverlayPanel(string name, float width, float height)
    {
        GameObject go = new GameObject(name, typeof(RectTransform), typeof(Image));
        go.transform.SetParent(uiRoot.transform, false);
        RectTransform rt = go.GetComponent<RectTransform>();
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0f);
        rt.pivot = new Vector2(0.5f, 0f);
        rt.anchoredPosition = new Vector2(0f, PetWindowHeight);
        rt.sizeDelta = new Vector2(width, height);
        Image bg = go.GetComponent<Image>();
        bg.color = new Color(0.1f, 0.11f, 0.14f, 0.97f);
        bg.raycastTarget = true;
        return go;
    }

    /// <summary>Windows 风格菜单项：一整行可点，点中才执行对应功能。</summary>
    private static Button CreateMenuItem(Transform parent, string name, string label, float top, float height,
        UnityEngine.Events.UnityAction action)
    {
        GameObject go = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(Button));
        go.transform.SetParent(parent, false);
        RectTransform rt = go.GetComponent<RectTransform>();
        SetRect(rt, new Vector2(0f, 1f), new Vector2(1f, 1f),
            new Vector2(8f, -top - height), new Vector2(-8f, -top), new Vector2(0.5f, 1f));
        Image img = go.GetComponent<Image>();
        img.color = new Color(0.17f, 0.19f, 0.24f, 1f);
        img.raycastTarget = true;
        Text text = CreateMenuText(go.transform, "Label", label, 15, TextAnchor.MiddleLeft);
        SetRect(text.rectTransform, Vector2.zero, Vector2.one,
            new Vector2(14f, 0f), new Vector2(-14f, 0f), new Vector2(0.5f, 0.5f));
        Button button = go.GetComponent<Button>();
        button.targetGraphic = img;
        button.onClick.AddListener(action);
        return button;
    }

    private static Button CreatePanelCloseButton(Transform parent)
    {
        GameObject go = new GameObject("CloseButton", typeof(RectTransform), typeof(Image), typeof(Button));
        go.transform.SetParent(parent, false);
        RectTransform rt = go.GetComponent<RectTransform>();
        SetRect(rt, new Vector2(1f, 0f), new Vector2(1f, 0f),
            new Vector2(-100f, 12f), new Vector2(-12f, 42f), new Vector2(1f, 0f));
        Image img = go.GetComponent<Image>();
        img.color = new Color(0.22f, 0.26f, 0.34f, 1f);
        img.raycastTarget = true;
        Text label = CreateMenuText(go.transform, "Label", "关闭", 14, TextAnchor.MiddleCenter);
        SetRect(label.rectTransform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, new Vector2(0.5f, 0.5f));
        Button button = go.GetComponent<Button>();
        button.targetGraphic = img;
        return button;
    }

    /// <summary>动态 Text 不会自动带字体，从现有 UI 借一个，避免文字空白。</summary>
    private void AssignMenuFont(GameObject root)
    {
        Font font = chatText != null ? chatText.font : null;
        if (font == null && uiRoot != null)
        {
            Text any = uiRoot.GetComponentInChildren<Text>();
            if (any != null) font = any.font;
        }
        Text[] texts = root.GetComponentsInChildren<Text>(true);
        for (int i = 0; i < texts.Length; i++)
            if (font != null) texts[i].font = font;
    }

    /// <summary>在 Canvas 下动态建菜单和面板；只用代码，不需要改 prefab 或新增脚本文件。</summary>
    private void BuildPetMenu()
    {
        if (petMenu != null || uiRoot == null) return;

        petMenu = CreateOverlayPanel("PetMenu", ChatWindowWidth - 12f, PetMenuHeight);
        Text title = CreateMenuText(petMenu.transform, "Title", "菜单", 16, TextAnchor.MiddleLeft);
        SetRect(title.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f),
            new Vector2(12f, -30f), new Vector2(-12f, -6f), new Vector2(0.5f, 1f));

        Button fishItem = CreateMenuItem(petMenu.transform, "FishingItem", "钓鱼…", 36f, 46f, OpenFishingPanel);
        fishingMenuLabel = fishItem.GetComponentInChildren<Text>();
        CreateMenuItem(petMenu.transform, "BestiaryItem", "鱼图鉴…", 86f, 46f, OpenBestiaryPanel);
        CreateMenuItem(petMenu.transform, "BackpackItem", "鱼背包…", 136f, 46f, OpenBackpackPanel);
        CreateMenuItem(petMenu.transform, "RankItem", "排行榜…", 186f, 46f, OpenRankPanel);
        CreateMenuItem(petMenu.transform, "RenameItem", "改名…", 236f, 46f, OpenRenamePanel);
        CreateMenuItem(petMenu.transform, "SettingsItem", "设置…", 286f, 46f, OpenSettingsPanel);
        CreateMenuItem(petMenu.transform, "AboutItem", "关于…", 336f, 46f, OpenAboutPanel);
        CreateMenuItem(petMenu.transform, "EnterGameItem", "进入游戏", 386f, 46f, EnterGameFromMenu);
        CreateMenuItem(petMenu.transform, "QuitItem", "退出", 432f, 36f, Application.Quit);
        AssignMenuFont(petMenu);
        petMenu.SetActive(false);

        BuildSettingsPanel();
        BuildAboutPanel();
    }

    /// <summary>
    /// 菜单项「设置…」对应的通用设置界面。
    /// 这是一个固定尺寸的正常窗口，开在宠物头顶，不会跟着宠物小窗缩放。
    /// 以后新增设置项：在卡片里按同样的行布局继续往下排即可。
    /// </summary>
    private void BuildSettingsPanel()
    {
        if (settingsPanel != null || uiRoot == null) return;
        GameObject go = CreateOverlayPanel("SettingsPanel", PanelWindowWidth - 12f, PanelWindowHeight - 12f);
        settingsPanel = go;

        // 标题栏 + 分隔线
        Text title = CreateMenuText(go.transform, "Title", "设置", 16, TextAnchor.MiddleLeft);
        SetRect(title.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f),
            new Vector2(16f, -42f), new Vector2(-16f, -6f), new Vector2(0.5f, 1f));

        Image divider = CreateImage(go.transform, "Divider", new Color(1f, 1f, 1f, 0.08f), false);
        SetRect(divider.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f),
            new Vector2(12f, -46f), new Vector2(-12f, -45f), new Vector2(0.5f, 1f));

        // 分组标题：以后可以继续加「通用」「消息」「快捷键」等分组
        Text section = CreateMenuText(go.transform, "SectionUI", "界面", 11, TextAnchor.MiddleLeft);
        section.color = new Color(0.62f, 0.66f, 0.74f, 1f);
        SetRect(section.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f),
            new Vector2(16f, -70f), new Vector2(-16f, -54f), new Vector2(0.5f, 1f));

        // 设置项卡片
        Image card = CreateImage(go.transform, "InterfaceCard", new Color(0.145f, 0.16f, 0.195f, 1f), false);
        SetRect(card.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f),
            new Vector2(12f, -168f), new Vector2(-12f, -76f), new Vector2(0.5f, 1f));

        Text label = CreateMenuText(card.transform, "OpacityLabel", "聊天栏透明度", 13, TextAnchor.MiddleLeft);
        SetRect(label.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f),
            new Vector2(12f, -30f), new Vector2(-64f, -6f), new Vector2(0.5f, 1f));

        settingsOpacityValueText = CreateMenuText(card.transform, "Value", chatOpacity.ToString("P0"), 13, TextAnchor.MiddleRight);
        settingsOpacityValueText.color = new Color(0.55f, 0.78f, 1f, 1f);
        SetRect(settingsOpacityValueText.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f),
            new Vector2(-64f, -30f), new Vector2(-12f, -6f), new Vector2(0.5f, 1f));

        // Slider 根节点自带透明 Image 负责接收拖动
        Image sliderRoot = CreateImage(card.transform, "OpacitySlider", new Color(0f, 0f, 0f, 0f), true);
        SetRect(sliderRoot.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f),
            new Vector2(12f, -68f), new Vector2(-12f, -38f), new Vector2(0.5f, 1f));
        Slider slider = sliderRoot.gameObject.AddComponent<Slider>();
        slider.minValue = 0.15f;
        slider.maxValue = 1f;
        slider.wholeNumbers = false;
        slider.direction = Slider.Direction.LeftToRight;

        RectTransform fillArea = CreateRect(sliderRoot.transform, "Fill Area");
        SetRect(fillArea, Vector2.zero, Vector2.one, new Vector2(6f, 8f), new Vector2(-6f, -8f), new Vector2(0.5f, 0.5f));
        Image fill = CreateImage(fillArea, "Fill", new Color(0.3f, 0.6f, 0.95f, 0.95f), false);
        SetRect(fill.rectTransform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, new Vector2(0.5f, 0.5f));

        RectTransform handleArea = CreateRect(sliderRoot.transform, "Handle Slide Area");
        SetRect(handleArea, Vector2.zero, Vector2.one, new Vector2(6f, 0f), new Vector2(-6f, 0f), new Vector2(0.5f, 0.5f));
        Image handle = CreateImage(handleArea, "Handle", new Color(0.9f, 0.93f, 1f, 1f), false);
        handle.rectTransform.anchorMin = handle.rectTransform.anchorMax = new Vector2(0f, 0.5f);
        handle.rectTransform.pivot = new Vector2(0.5f, 0.5f);
        handle.rectTransform.sizeDelta = new Vector2(14f, 22f);

        slider.fillRect = fill.rectTransform;
        slider.handleRect = handle.rectTransform;
        slider.targetGraphic = handle;
        settingsOpacitySlider = slider;
        slider.SetValueWithoutNotify(chatOpacity);
        slider.onValueChanged.AddListener(delegate (float value)
        {
            ApplyChatOpacity(value, true);
            UpdateOpacityLabel();
        });

        Text hint = CreateMenuText(go.transform, "Hint", "整个聊天界面（含按钮）一起变透明，低于 45% 自动白底黑字。", 11, TextAnchor.UpperLeft);
        hint.color = new Color(0.55f, 0.58f, 0.66f, 1f);
        hint.horizontalOverflow = HorizontalWrapMode.Wrap;
        SetRect(hint.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f),
            new Vector2(14f, -216f), new Vector2(-14f, -176f), new Vector2(0.5f, 1f));

        Text shortcut = CreateMenuText(go.transform, "ShortcutHint", "快捷键  Ctrl+H  最小化 / 还原窗口", 11, TextAnchor.MiddleLeft);
        shortcut.color = new Color(0.55f, 0.58f, 0.66f, 1f);
        SetRect(shortcut.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f),
            new Vector2(14f, -244f), new Vector2(-14f, -220f), new Vector2(0.5f, 1f));

        Text footer = CreateMenuText(go.transform, "Footer", "LLGame v" + DisplayVersion, 10, TextAnchor.MiddleLeft);
        footer.color = new Color(0.5f, 0.53f, 0.6f, 1f);
        SetRect(footer.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 0f),
            new Vector2(14f, 12f), new Vector2(-110f, 30f), new Vector2(0.5f, 0f));

        CreatePanelCloseButton(go.transform).onClick.AddListener(CloseSettingsPanel);
        AssignMenuFont(go);
        go.SetActive(false);
    }

    /// <summary>菜单项「关于…」对应的信息界面。</summary>
    private void BuildAboutPanel()
    {
        if (aboutPanel != null || uiRoot == null) return;
        GameObject go = CreateOverlayPanel("AboutPanel", PanelWindowWidth - 12f, PanelWindowHeight - 12f);
        aboutPanel = go;

        Text title = CreateMenuText(go.transform, "Title", "关于", 16, TextAnchor.MiddleLeft);
        SetRect(title.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f),
            new Vector2(16f, -42f), new Vector2(-16f, -6f), new Vector2(0.5f, 1f));

        Image divider = CreateImage(go.transform, "Divider", new Color(1f, 1f, 1f, 0.08f), false);
        SetRect(divider.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f),
            new Vector2(12f, -46f), new Vector2(-12f, -45f), new Vector2(0.5f, 1f));

        aboutText = CreateMenuText(go.transform, "Body", "", 13, TextAnchor.UpperLeft);
        SetRect(aboutText.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 1f),
            new Vector2(18f, 54f), new Vector2(-18f, -58f), new Vector2(0.5f, 0.5f));
        aboutText.horizontalOverflow = HorizontalWrapMode.Wrap;

        CreatePanelCloseButton(go.transform).onClick.AddListener(CloseAboutPanel);
        AssignMenuFont(go);
        go.SetActive(false);
    }

    // ---------------------------------------------------------------- 自动更新

    // ---------------------------------------------------------------- 版本推送与更新弹窗

    /// <summary>
    /// 服务端版本通知：body = "OK|latest|url|notes|forced"。
    /// 只有比本地 ClientVersion 新才弹窗；同版本或空版本直接忽略。
    /// </summary>
    private void OnVersionInfo(string body)
    {
        if (!IsOk(body)) return;

        string[] p = body.Split('|');
        string remote = NormalizeVersion(p.Length > 1 ? p[1] : "");
        if (string.IsNullOrEmpty(remote)) return;      // 服务端没登记版本

        gotServerVersion = true;                        // 有效版本，GitHub 兜底不用跑了

        string local = NormalizeVersion(ClientVersion);
        if (CompareVersion(remote, local) <= 0) return; // 已是最新
        if (updateDownloading) return;
        if (updatePanel != null && updatePanel.activeSelf) return;  // 已经弹着了

        updateRemoteVersion = remote;
        updateDownloadUrl = p.Length > 2 ? p[2] : "";
        updateNotes = p.Length > 3 ? p[3].Replace("\\n", "\n") : "";
        // 第 5 位 forced 保留在协议里但客户端不再区分：更新窗一律只有「立即更新」。

        Debug.Log("[Update] 服务端推送新版本 " + remote + "，本地 " + local + "，弹出强制更新");
        ShowUpdatePanel();
        // 极端情况：推送比 UI 初始化还早（uiRoot 还没建），稍后补弹一次
        if (updatePanel == null) Invoke("RetryShowUpdatePanel", 1f);
    }

    private void RetryShowUpdatePanel()
    {
        if (updatePanel != null && updatePanel.activeSelf) return;
        if (string.IsNullOrEmpty(updateRemoteVersion)) return;
        ShowUpdatePanel();
    }

    private void BuildUpdatePanel()
    {
        if (updatePanel != null || uiRoot == null) return;

        // 铺满整条 strip（不像设置面板那样留 6px 缝）：窗口是透明的，
        // 留缝会把桌面内容露出来，看着像面板没对齐。
        GameObject go = CreateOverlayPanel("UpdatePanel", UpdatePanelWidth, UpdatePanelHeight);
        updatePanel = go;

        updateTitleText = CreateMenuText(go.transform, "Title", "发现新版本", 16, TextAnchor.MiddleLeft);
        updateTitleText.color = new Color(1f, 0.86f, 0.45f, 1f);
        SetRect(updateTitleText.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f),
            new Vector2(18f, -42f), new Vector2(-18f, -6f), new Vector2(0.5f, 1f));

        Image divider = CreateImage(go.transform, "Divider", new Color(1f, 1f, 1f, 0.08f), false);
        SetRect(divider.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f),
            new Vector2(12f, -46f), new Vector2(-12f, -45f), new Vector2(0.5f, 1f));

        updateNotesText = CreateMenuText(go.transform, "Notes", "", 13, TextAnchor.UpperLeft);
        updateNotesText.color = new Color(0.88f, 0.90f, 0.94f, 1f);
        updateNotesText.horizontalOverflow = HorizontalWrapMode.Wrap;
        // 底部锚点 + 固定高度：更新说明区域从按钮上方一直到分隔线
        SetRect(updateNotesText.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 1f),
            new Vector2(18f, 86f), new Vector2(-18f, -56f), new Vector2(0.5f, 0.5f));

        updateStatusText = CreateMenuText(go.transform, "Status", "", 12, TextAnchor.MiddleLeft);
        updateStatusText.color = new Color(0.66f, 0.86f, 1f, 1f);
        SetRect(updateStatusText.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 0f),
            new Vector2(18f, 58f), new Vector2(-18f, 84f), new Vector2(0.5f, 0f));

        // 更新窗只提供「立即更新」一个操作，按钮横跨整条宽度，没有「稍后」可点。
        updateNowButton = MakePanelButton(go.transform, "NowButton", "立即更新",
            new Vector2(18f, 18f), new Vector2(UpdatePanelWidth - 18f, 50f),
            new Color(0.42f, 0.31f, 0.12f, 1f), () => StartUpdateDownload());

        AssignMenuFont(go);
        go.SetActive(false);
    }

    private void ShowUpdatePanel()
    {
        if (updatePanel == null) BuildUpdatePanel();
        if (updatePanel == null) return;

        if (updateTitleText != null)
            updateTitleText.text = "发现新版本 v" + updateRemoteVersion;
        if (updateNotesText != null)
            updateNotesText.text = string.IsNullOrEmpty(updateNotes)
                ? "新版本已发布，点击下方按钮升级。"
                : (updateNotes.Length > 220 ? updateNotes.Substring(0, 220) + "…" : updateNotes);
        if (updateStatusText != null)
            updateStatusText.text = "必须更新到最新版本才能继续游戏";
        if (updateNowButton != null)
            updateNowButton.interactable = true;

        // 弹更新时把其它界面全收起来，玩家只能面对这一个按钮
        StopFishing("强制更新弹窗");
        HideBestiaryPanel();
        HideBackpackPanel();
        HideRankPanel();
        HideRenamePanel();
        CloseSettingsPanel();
        CloseAboutPanel();
        ClosePetMenu();
        if (chatPanel != null && chatPanel.activeSelf) ShowPetAgain();

        updatePanel.SetActive(true);
        updatePanel.transform.SetAsLastSibling();
        SetWindowMode(true, true);
        if (System.Environment.GetEnvironmentVariable("LLGAME_AUTOTEST") == "1")
        {
            RectTransform rt = updatePanel.GetComponent<RectTransform>();
            RectTransform nowRt = updateNowButton != null
                ? updateNowButton.GetComponent<RectTransform>() : null;
            Debug.Log("[Update] 弹窗显示 active=" + updatePanel.activeSelf +
                      " panel=" + rt.rect + " uiRoot=" + (uiRoot != null) +
                      " window=" + (canvasScaler != null ? canvasScaler.referenceResolution.ToString() : "?") +
                      " nowMin=" + (nowRt != null ? nowRt.offsetMin.ToString() : "?") +
                      " nowMax=" + (nowRt != null ? nowRt.offsetMax.ToString() : "?") +
                      " nowRect=" + (nowRt != null ? nowRt.rect.ToString() : "?"));
            if (uiRoot != null)
            {
                for (int i = 0; i < uiRoot.transform.childCount; i++)
                {
                    Transform ch = uiRoot.transform.GetChild(i);
                    if (!ch.gameObject.activeSelf) continue;
                    RectTransform crt = ch as RectTransform;
                    Debug.Log("[UI] 子节点 " + ch.name + " rect=" + (crt != null ? crt.rect.ToString() : "?") +
                              " pos=" + (crt != null ? crt.anchoredPosition.ToString() : "?"));
                }
            }
        }
    }

    /// <summary>更新窗打开期间不允许任何其它操作，这里只判断它是否正占据界面。</summary>
    private bool IsUpdatePanelOpen()
    {
        return updatePanel != null && updatePanel.activeSelf;
    }

    private void StartUpdateDownload()
    {
        if (updateDownloading) return;
        if (string.IsNullOrEmpty(updateDownloadUrl))
        {
            if (updateStatusText != null)
                updateStatusText.text = "服务端没有提供下载地址，请稍后再试";
            return;
        }
        StartCoroutine(DownloadUpdateRoutine());
    }

    private IEnumerator DownloadUpdateRoutine()
    {
        updateDownloading = true;
        if (updateNowButton != null) updateNowButton.interactable = false;
        if (updateStatusText != null) updateStatusText.text = "正在下载 0.0 MB";

        Directory.CreateDirectory(UpdateDirectory);
        try
        {
            if (File.Exists(UpdateZipPath)) File.Delete(UpdateZipPath);
        }
        catch (Exception e)
        {
            Debug.LogWarning("[Update] 清理旧安装包失败: " + e.Message);
        }

        using (var dl = UnityWebRequest.Get(updateDownloadUrl))
        {
            dl.timeout = 600;
            dl.downloadHandler = new DownloadHandlerFile(UpdateZipPath);
            var op = dl.SendWebRequest();
            while (!op.isDone)
            {
                if (updateStatusText != null)
                    updateStatusText.text = "正在下载 " +
                        (dl.downloadedBytes / 1048576f).ToString("0.0") + " MB";
                yield return null;
            }

            if (dl.result != UnityWebRequest.Result.Success || !IsDownloadedZipValid())
            {
                string err = dl.result == UnityWebRequest.Result.Success
                    ? "安装包校验失败" : dl.error;
                Debug.LogWarning("[Update] 下载失败: " + err);
                if (updateStatusText != null) updateStatusText.text = "下载失败：" + err + "（可点上方按钮重试）";
                if (updateNowButton != null) updateNowButton.interactable = true;
                updateDownloading = false;
                yield break;
            }
        }

        PlayerPrefs.SetString(UpdateTagKey, updateRemoteVersion);
        PlayerPrefs.Save();
        if (updateStatusText != null) updateStatusText.text = "下载完成，正在重启并应用更新…";
        yield return new WaitForSecondsRealtime(0.6f);
        ApplyUpdateAndRestart();
    }

    /// <summary>
    /// 启动时的兜底检查：登录后如果服务端没有推版本（或没连上游戏服），
    /// 再从 GitHub 最新 Release 兜一层，避免服务端漏推就完全收不到更新。
    /// 服务端已经推了有效版本号时直接跳过。
    /// </summary>
    private IEnumerator CheckUpdateRoutine()
    {
        // 先等登录：正常流程是服务端在登录成功时推 213，比这里更及时
        float waited = 0f;
        while (!loggedIn && waited < 20f)
        {
            waited += Time.unscaledDeltaTime;
            yield return null;
        }
        if (gotServerVersion) yield break;

        string local = NormalizeVersion(ClientVersion);
        if (string.IsNullOrEmpty(local)) yield break;

        GithubRelease release = null;
        using (var req = UnityWebRequest.Get(LatestReleaseApi))
        {
            req.timeout = 10;
            req.SetRequestHeader("User-Agent", "LLGame-Unity-Client");
            req.SetRequestHeader("Accept", "application/vnd.github+json");
            yield return req.SendWebRequest();
            if (req.result != UnityWebRequest.Result.Success)
            {
                Debug.LogWarning("[Update] 检查版本失败: " + req.error);
                yield break;
            }
            try { release = JsonUtility.FromJson<GithubRelease>(req.downloadHandler.text); }
            catch (Exception e) { Debug.LogWarning("[Update] 解析版本失败: " + e.Message); yield break; }
        }

        if (release == null || string.IsNullOrEmpty(release.tag_name)) yield break;
        string remote = NormalizeVersion(release.tag_name);
        if (string.IsNullOrEmpty(remote)) yield break;
        if (CompareVersion(remote, local) <= 0) yield break;

        string url = FindWindowsAssetUrl(release);
        if (string.IsNullOrEmpty(url))
        {
            Debug.LogWarning("[Update] 新版本 " + remote + " 没有找到 Windows 客户端附件");
            yield break;
        }

        if (PlayerPrefs.GetString(UpdateTagKey, "") != remote || !IsDownloadedZipValid())
        {
            Directory.CreateDirectory(UpdateDirectory);
            using (var dl = UnityWebRequest.Get(url))
            {
                dl.timeout = 300;
                dl.downloadHandler = new DownloadHandlerFile(UpdateZipPath);
                yield return dl.SendWebRequest();
                if (dl.result != UnityWebRequest.Result.Success)
                {
                    Debug.LogWarning("[Update] 下载失败: " + dl.error);
                    yield break;
                }
            }
            if (!IsDownloadedZipValid())
            {
                Debug.LogWarning("[Update] 下载文件校验失败");
                yield break;
            }
            PlayerPrefs.SetString(UpdateTagKey, remote);
            PlayerPrefs.Save();
        }

        if (AskRestartForUpdate("发现新版本 v" + remote + "，已下载完成。\n是否立即重启并更新？"))
            ApplyUpdateAndRestart();
    }

    private static string NormalizeVersion(string v)
    {
        if (string.IsNullOrEmpty(v)) return "";
        v = v.Trim();
        if (v.StartsWith("v", StringComparison.OrdinalIgnoreCase)) v = v.Substring(1);
        return v;
    }

    /// <summary>比较 1.0.1 / v1.2 这类版本号，返回 1 表示 a 更新。</summary>
    private static int CompareVersion(string a, string b)
    {
        int[] pa = ParseVersion(a);
        int[] pb = ParseVersion(b);
        int n = Mathf.Max(pa.Length, pb.Length);
        for (int i = 0; i < n; i++)
        {
            int x = i < pa.Length ? pa[i] : 0;
            int y = i < pb.Length ? pb[i] : 0;
            if (x != y) return x > y ? 1 : -1;
        }
        return 0;
    }

    private static int[] ParseVersion(string v)
    {
        string[] parts = v.Split(new[] { '.', '-', '+' }, StringSplitOptions.RemoveEmptyEntries);
        var nums = new List<int>();
        for (int i = 0; i < parts.Length; i++)
        {
            int num;
            if (int.TryParse(parts[i], out num)) nums.Add(num);
        }
        return nums.ToArray();
    }

    private static string FindWindowsAssetUrl(GithubRelease release)
    {
        if (release.assets == null) return "";
        for (int i = 0; i < release.assets.Length; i++)
        {
            GithubAsset a = release.assets[i];
            if (a != null && !string.IsNullOrEmpty(a.browser_download_url) && a.name != null &&
                a.name.IndexOf("win64", StringComparison.OrdinalIgnoreCase) >= 0 &&
                a.name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                return a.browser_download_url;
        }
        return "";
    }

    private bool IsDownloadedZipValid()
    {
        try
        {
            if (!File.Exists(UpdateZipPath)) return false;
            if (new FileInfo(UpdateZipPath).Length < 1024 * 1024) return false;
            using (var fs = File.OpenRead(UpdateZipPath))
                return fs.ReadByte() == 0x50 && fs.ReadByte() == 0x4B; // PK
        }
        catch { return false; }
    }

    private static bool AskRestartForUpdate(string message)
    {
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
        const uint MB_YESNO = 0x0004;
        const uint MB_ICONQUESTION = 0x0020;
        const uint MB_TOPMOST = 0x00040000;
        return MessageBoxW(IntPtr.Zero, message, "LLGame 更新", MB_YESNO | MB_ICONQUESTION | MB_TOPMOST) == 6; // IDYES
#else
        Debug.Log("[Update] " + message);
        return false;
#endif
    }

    private void ApplyUpdateAndRestart()
    {
        if (!IsDownloadedZipValid()) return;
        string app = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "LLClient.exe"));
        string dir = Path.GetDirectoryName(app);
        string ps = BuildUpdateScript(System.Diagnostics.Process.GetCurrentProcess().Id, app, dir, UpdateZipPath, UpdateLogPath);
        try
        {
            var psi = new System.Diagnostics.ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = "-NoProfile -ExecutionPolicy Bypass -Command " + "\"" + ps.Replace("\"", "\\\"") + "\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = dir
            };
            System.Diagnostics.Process.Start(psi);
            Application.Quit();
        }
        catch (Exception e)
        {
            Debug.LogError("[Update] 启动更新程序失败: " + e);
        }
    }

    /// <summary>内联 PowerShell：等主程序退出 → 解压 → 覆盖 → 删除临时包 → 重启。无需额外 updater 文件。</summary>
    private static string BuildUpdateScript(int pid, string app, string dir, string zip, string log)
    {
        Func<string, string> q = s => "'" + (s ?? "").Replace("'", "''") + "'";
        return "$ErrorActionPreference='Stop';" +
            "try {" +
            "Add-Content -LiteralPath " + q(log) + " -Value ('start ' + (Get-Date));" +
            "while (Get-Process -Id " + pid + " -ErrorAction SilentlyContinue) { Start-Sleep -Milliseconds 200 };" +
            "$tmp=Join-Path $env:TEMP 'llgame_update_extract';" +
            "if (Test-Path -LiteralPath $tmp) { Remove-Item -LiteralPath $tmp -Recurse -Force };" +
            "Expand-Archive -LiteralPath " + q(zip) + " -DestinationPath $tmp -Force;" +
            "$src=Join-Path $tmp 'LLClient';" +
            "if (-not (Test-Path -LiteralPath $src)) { throw 'zip 内没有 LLClient 目录' };" +
            "Copy-Item -Path (Join-Path $src '*') -Destination " + q(dir) + " -Recurse -Force;" +
            "Remove-Item -LiteralPath $tmp -Recurse -Force;" +
            "Remove-Item -LiteralPath " + q(zip) + " -Force;" +
            "Add-Content -LiteralPath " + q(log) + " -Value ('done ' + (Get-Date));" +
            "Start-Process -FilePath " + q(app) + ";" +
            "} catch { Add-Content -LiteralPath " + q(log) + " -Value ('error ' + $_.Exception.Message) }";
    }

    /// <summary>把 chatOpacity 应用到整个聊天界面（CanvasGroup 统管），并记住设置。</summary>
    private void ApplyChatOpacity(float value, bool save = false)
    {
        chatOpacity = Mathf.Clamp(value, 0.15f, 1f);

        // 统一透明度：背景、文字、输入框、发送/收起按钮全部一起淡，不再各管各的
        if (chatCanvasGroup != null)
        {
            chatCanvasGroup.alpha = chatOpacity;
            chatCanvasGroup.interactable = true;
            chatCanvasGroup.blocksRaycasts = true;
        }

        // 透明度很低时桌面本身可能是浅色，自动切成白底黑字，保证还能看清
        bool light = chatOpacity < 0.45f;
        Color panelColor = light
            ? new Color(0.97f, 0.97f, 0.98f, 1f)
            : new Color(0.1f, 0.11f, 0.14f, 1f);
        Color fg = light
            ? new Color(0.08f, 0.08f, 0.1f, 1f)
            : new Color(0.92f, 0.93f, 0.96f, 1f);

        // 各元素自身的 alpha 保持 1，最终透明度统一由 ChatPanel 的 CanvasGroup 决定
        if (chatBgImage != null) chatBgImage.color = panelColor;

        // 中间消息区自带的实心底图是「调不透明」的元凶：直接全透明，由 ChatPanel 统一提供底色
        if (chatScrollImage != null)
        {
            Color c = chatScrollImage.color;
            c.a = 0f;
            chatScrollImage.color = c;
        }

        if (chatInputImage != null)
            chatInputImage.color = light ? new Color(0.93f, 0.94f, 0.96f, 1f) : new Color(0.09f, 0.1f, 0.13f, 1f);

        if (chatText != null) chatText.color = fg;
        if (chatUserText != null) chatUserText.color = fg;
        if (statusText != null) statusText.color = fg;
        if (chatInput != null)
        {
            if (chatInput.textComponent != null) chatInput.textComponent.color = fg;
            Text placeholder = chatInput.placeholder as Text;
            if (placeholder != null)
            {
                Color pc = fg;
                pc.a = 0.55f;
                placeholder.color = pc;
            }
        }

        if (save)
        {
            PlayerPrefs.SetFloat(ChatOpacityKey, chatOpacity);
            PlayerPrefs.Save();
        }
    }

    // ---------------------------------------------------------------- prefab 绑定

    /// <summary>实例化 prefab 并按约定名字找控件。缺任一必要节点都会报错并返回 false。</summary>
    private bool BindUI()
    {
        if (uiRoot == null && uiPrefab == null)
            uiRoot = GameObject.Find("LLGameUI");
        if (uiRoot == null && uiPrefab == null)
        {
            Debug.LogError("[GameClient] uiPrefab 为空，请把 UI prefab 拖到 Inspector 的 uiPrefab 字段。");
            return false;
        }

        if (uiRoot == null)
        {
            uiRoot = Instantiate(uiPrefab);
            uiRoot.name = "LLGame_UI";
        }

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
        chatBgImage = chatPanel != null ? chatPanel.GetComponent<Image>() : null;
        chatScrollImage = chatScroll != null ? chatScroll.GetComponent<Image>() : null;
        chatInputImage = chatInput != null ? chatInput.GetComponent<Image>() : null;

        // 聊天界面统一用 CanvasGroup 控透明度：背景、文字、输入框、按钮一起淡入淡出
        if (chatPanel != null)
        {
            chatCanvasGroup = chatPanel.GetComponent<CanvasGroup>();
            if (chatCanvasGroup == null) chatCanvasGroup = chatPanel.AddComponent<CanvasGroup>();
        }

        BindClick("SafeAreaRoot/LoginPanel/RegisterButton", OnRegisterClick, ref ok);
        BindClick("SafeAreaRoot/LoginPanel/LoginButton", OnLoginClick, ref ok);
        BindClick("SafeAreaRoot/ChatPanel/SendButton", OnSendClick, ref ok);
        if (chatInput != null) chatInput.onSubmit.AddListener(OnSubmitChat);
        HideNode("SafeAreaRoot/ChatPanel/MoveButton");
        HideNode("SafeAreaRoot/ChatPanel/PingButton");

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
        SetupPetCharacter();

        bool charOk = true;
        BindCharCreateUI(ref charOk);
        if (!charOk)
        {
            Debug.LogWarning("[GameClient] 创角面板节点不完整，将跳过创角流程。");
            charCreatePanel = null;
        }
        else if (charCreatePanel != null)
            charCreatePanel.SetActive(false);

        LoadIdleFrames();
        LoadTypingFrames();
        LoadRememberedAccount();
        if (userInput != null)
            userInput.onEndEdit.AddListener(OnRememberedUserEdited);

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
            Debug.LogWarning("[GameClient] 旧 Kuromi 待机帧为空；纸娃娃桌宠仍会使用 actions.json 播放站立动作。");
        }
    }

    private void LoadTypingFrames()
    {
        typingFrames = Resources.LoadAll<Sprite>("Kuromi/Typing");
        if (typingFrames == null || typingFrames.Length == 0) return;
        Array.Sort(typingFrames, (a, b) => string.Compare(a.name, b.name, StringComparison.Ordinal));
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

    private bool connecting;

    public async void Connect()
    {
        if (running || connecting) return;
        connecting = true;
        try
        {
            tcp = new TcpClient();
            SetStatus("连接中…");
            await tcp.ConnectAsync(host, port);
            if (this == null) return;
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
            tcp?.Close();
            if (this == null) return;
            SetStatus("连接失败: " + e.Message);
            Enqueue(() =>
            {
                if (loginErrorText != null) loginErrorText.text = "连接失败: " + e.Message;
            });
        }
        finally { connecting = false; }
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
                if (mapMode != null) mapMode.Disconnected();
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
                if (IsOk(body)) RouteAfterAccountAuth(body);
                else if (loginErrorText != null) loginErrorText.text = "注册失败: " + body;
                OnRegisterResult?.Invoke(body);
                break;
            case Cmd.S2C_ACCOUNT_LOGIN_RESP:
                Append("[账号登录] " + body);
                if (IsOk(body)) RouteAfterAccountAuth(body);
                else if (loginErrorText != null) loginErrorText.text = "登录失败: " + body;
                OnAccountLoginResult?.Invoke(body);
                break;
            case Cmd.S2C_LOGIN_RESP:
                Append("[系统] 登录: " + body);
                OnLoginResult?.Invoke(body);
                break;
            case Cmd.S2C_MAP_SELF:
            case Cmd.S2C_MAP_PEER:
            case Cmd.S2C_MAP_LEAVE:
            case Cmd.S2C_MAP_MOBS:
            case Cmd.S2C_MAP_CONTACT:
            case Cmd.S2C_MAP_DAMAGE:
            case Cmd.S2C_CHANNEL:
                if (InMapMode) mapMode.OnMapPacket(cmd, body);
                break;
            case Cmd.S2C_CHAT:
            {
                int sep = body.IndexOf('|');
                if (sep > 0)
                {
                    string who = body.Substring(0, sep);
                    string text = body.Substring(sep + 1);
                    AppendToChannel(ChatChannelWorld, who + ": " + text);
                    if (InMapMode) mapMode.MapMessage("世界", who, text);
                    NotifyPetNewMessage(who, text);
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
                // 系统公告（上线/离开等）只提示气泡，不计入未读
                NotifyPetNewMessage("系统", body, false);
                if (InMapMode) mapMode.MapMessage("系统", "", body);
                OnNotice?.Invoke(body);
                break;
            case Cmd.S2C_PONG:
                lastPongTime = Time.realtimeSinceStartup;
                OnPong?.Invoke();
                break;
            case Cmd.S2C_FISH_CAST_RESP:
                OnFishCastResp(body);
                break;
            case Cmd.S2C_FISH_RESULT:
                OnFishResult(body);
                break;
            case Cmd.S2C_BAG_DATA:
                OnBagData(body);
                break;
            case Cmd.S2C_FISH_SELL_RESP:
                OnFishSellResp(body);
                break;
            case Cmd.S2C_VERSION_INFO:
                OnVersionInfo(body);
                break;
            case Cmd.S2C_RANK_DATA:
                OnRankData(body);
                break;
            case Cmd.S2C_RENAME_RESP:
                OnRenameResponse(body);
                break;
            case Cmd.S2C_SAVE_CHAR_RESP:
                OnSaveCharResponse(body);
                break;
            case Cmd.S2C_CHAR_DATA:
                OnCharacterData(body);
                break;
            case Cmd.S2C_CHAR_CREATE_RESP:
                OnCharacterCreateResponse(body);
                break;
            case Cmd.S2C_GM_CHAT:
                OnGmChat(body);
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
    private void ShowPet(string body, string displayNameOverride = null)
    {
        if (loggedIn) return;
        loggedIn = true;

        string[] parts = body.Split('|');
        string uid = parts.Length > 1 ? parts[1] : "?";
        string name = !string.IsNullOrEmpty(displayNameOverride)
            ? displayNameOverride
            : (parts.Length > 2
                ? parts[2]
                : (userInput != null ? userInput.text : "玩家"));
        playerUid = uid;
        playerName = name;
        currentCharLook.wardrobe = CashWardrobe.Load(pendingAuthAccount);
        if (mapMode != null)
        {
            mapMode.gameObject.SetActive(false);
            Destroy(mapMode.gameObject);
            mapMode = null;
        }
        lastProgress = null;
        legacySave = false;
        // 登录回包第 4 段是 GM 标记：只有服务端认的白名单账号才有 "1"
        SetGmAccount(parts.Length > 3 && parts[3] == "1");
        UpdateChatUserLabel();
        if (loginErrorText != null) loginErrorText.text = "";
        if (userInput != null)
            RememberAccount(userInput.text, passInput != null ? passInput.text : "");
        if (loginPanel != null) loginPanel.SetActive(false);
        // 登录页输入框可能还持有键盘焦点：清掉，否则桌宠态按回车会触发旧输入框的提交
        if (userInput != null) userInput.DeactivateInputField();
        if (passInput != null) passInput.DeactivateInputField();
        if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);

        if (petPanel != null)
        {
            chatPanel.SetActive(false);
            petPanel.SetActive(true);
            ApplyPetCharacter();
            SetUnreadCount(0);
            idleFrameIndex = 0;
            idleFrameTimer = 0f;
            SetWindowMode(true, false);
            OnEnterPetMode?.Invoke();
            // 登录后拉一次背包与金币，钓鱼界面/图鉴打开时直接有数据
            ResetFishingState();
            Send(Cmd.C2S_BAG_QUERY);
            // 主动问一次版本：服务器登录时也会推，这里防丢包
            Send(Cmd.C2S_VERSION_QUERY);
            Append("[系统] 登录成功: " + name + "（双击桌宠打开聊天）");
            if (System.Environment.GetEnvironmentVariable("LLGAME_AUTOTEST") == "1")
                Invoke("DebugOpenBestiary", 4f);
        }
        else
        {
            if (chatPanel != null) chatPanel.SetActive(true);
            Append("[系统] 登录成功: " + name);
        }

        // 初始玩家进游戏：直接进射手村地图（enterMapOnLogin 可关）
        if (enterMapOnLogin) EnterMapMode();
    }

    /// <summary>双击桌宠 → 打开聊天窗口。</summary>
    public void OpenChat()
    {
        if (!loggedIn) return;
        ClosePetMenu();
        CloseSettingsPanel();
        CloseAboutPanel();
        // 图鉴/背包/排行榜比聊天窗口大：不收起来窗口会按面板尺寸撑开，聊天条被塞进大窗里错位
        HideBestiaryPanel();
        HideBackpackPanel();
        HideRankPanel();
        HideRenamePanel();
        // 打开聊天即视为已读：清掉未读计数，右上角感叹号随之收起
        SetUnreadCount(0);
        ClearChannelFlag(chatChannel);   // 当前频道的新消息标记也一起清
        StopPetFeedback();
        if (petPanel != null) petPanel.SetActive(true);
        if (chatPanel != null) chatPanel.SetActive(true);
        if (petPanel != null) SetWindowMode(false, true);
        OnOpenChat?.Invoke();
        ScrollChatToBottom();
        // 进聊天就默认把光标放进输入框，直接打字即可
        FocusChatInput();
    }

    /// <summary>收起聊天窗口回到桌宠。按钮 / ESC / 点聊天背景空白处都会走这里。</summary>
    public void ShowPetAgain()
    {
        if (!loggedIn) return;
        if (!CollapseChatPanel()) return;
        if (petPanel != null)
        {
            petPanel.SetActive(true);
            ApplyPetCharacter();
            SetWindowMode(true, true);
            OnEnterPetMode?.Invoke();
        }
    }

    /// <summary>
    /// 只把聊天条收掉，不动窗口尺寸；返回是否真的收过。
    /// 右键弹菜单要的是「先收界面再一次性 resize」，所以拆出来单独用。
    /// </summary>
    private bool CollapseChatPanel()
    {
        if (chatPanel == null || !chatPanel.activeSelf) return false;
        if (focusInputCoroutine != null)
        {
            StopCoroutine(focusInputCoroutine);
            focusInputCoroutine = null;
        }
        if (chatInput != null) chatInput.DeactivateInputField();
        if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);
        chatPanel.SetActive(false);
        return true;
    }

    /// <summary>打开聊天后延迟一帧聚焦输入框：SetActive 当帧 InputField 还收不到键盘。</summary>
    private void FocusChatInput()
    {
        if (focusInputCoroutine != null) StopCoroutine(focusInputCoroutine);
        focusInputCoroutine = StartCoroutine(FocusChatInputRoutine());
    }

    private IEnumerator FocusChatInputRoutine()
    {
        yield return null;
        if (chatInput == null || !chatInput.gameObject.activeInHierarchy)
        {
            focusInputCoroutine = null;
            yield break;
        }
        chatInput.ActivateInputField();
        chatInput.Select();
        yield return null;
        if (chatInput != null && chatInput.gameObject.activeInHierarchy)
            chatInput.caretPosition = chatInput.text == null ? 0 : chatInput.text.Length;
        focusInputCoroutine = null;
    }

    /// <summary>
    /// 桌宠态回车打开聊天；聊天态 ESC 或点击聊天背景空白处收起。
    /// 只把「背景空白」当空白：消息区、输入框、按钮都不误触。
    /// </summary>
    private void HandleChatShortcuts()
    {
        // 更新窗是模态的：只有「立即更新」可用，ESC / 回车 / 点背景一律不响应
        if (IsUpdatePanelOpen()) return;

        // 调试入口：创角态 loggedIn 仍为 false，必须在登录判定之前接管（RQ-001）
        if (TryHandleActionDebugKeys()) return;

        if (!loggedIn) return;

        // 菜单/设置/图鉴/背包开着时：ESC 或点面板外关闭；此时不响应回车打开聊天
        bool menuOn = petMenu != null && petMenu.activeSelf;
        bool settingsOn = settingsPanel != null && settingsPanel.activeSelf;
        bool aboutOn = aboutPanel != null && aboutPanel.activeSelf;
        bool bestiaryOn = bestiaryPanel != null && bestiaryPanel.activeSelf;
        bool backpackOn = backpackPanel != null && backpackPanel.activeSelf;
        bool rankOn = rankPanel != null && rankPanel.activeSelf;
        bool renameOn = renamePanel != null && renamePanel.activeSelf;
        if (menuOn || settingsOn || aboutOn || bestiaryOn || backpackOn || rankOn || renameOn)
        {
            GameObject overlay = settingsOn ? settingsPanel
                : (aboutOn ? aboutPanel
                : (bestiaryOn ? bestiaryPanel
                : (backpackOn ? backpackPanel
                : (rankOn ? rankPanel : (renameOn ? renamePanel : petMenu)))));
            bool dialogOn = settingsOn || aboutOn || bestiaryOn || backpackOn || rankOn || renameOn;
            bool outside = false;
            // 刚弹出的这一小段时间内不放行「点外面关闭」：菜单项是鼠标抬起时才回调的，
            // 这一下点击会被误判成“点在外面”，面板会瞬间被关掉。
            bool justOpened = Time.frameCount == overlayOpenedFrame
                || Time.unscaledTime - overlayOpenedTime < 0.4f;
            if (Input.GetMouseButtonDown(0) && !justOpened)
            {
                RectTransform overlayRt = overlay.GetComponent<RectTransform>();
                outside = overlayRt != null && !RectTransformUtility.RectangleContainsScreenPoint(overlayRt, Input.mousePosition);
                // 设置/关于/图鉴/背包是宠物头顶的正常窗口：只有点到宠物身上才收起，别被误点一下关掉
                if (dialogOn) outside = outside && Input.mousePosition.y <= PetWindowHeight + 6f;
            }
            if (Input.GetKeyDown(KeyCode.Escape) || outside)
            {
                if (settingsOn) CloseSettingsPanel();
                else if (aboutOn) CloseAboutPanel();
                else if (bestiaryOn) CloseBestiaryPanel();
                else if (backpackOn) CloseBackpackPanel();
                else if (rankOn) CloseRankPanel();
                else if (renameOn) CloseRenamePanel();
                else ClosePetMenu();
            }
            return;
        }

        bool chatOpen = chatPanel != null && chatPanel.activeSelf;
        bool petMode = petPanel != null && petPanel.activeSelf && !chatOpen;

        // F6/F7 动作调试已统一到 HandleChatShortcuts 开头（GameClient.ActionDebug.cs）

        // 桌宠态：回车直接打开聊天窗口
        if (petMode && (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter)))
        {
            OpenChat();
            return;
        }

        if (!chatOpen) return;

        // 聊天态：ESC 收起
        if (Input.GetKeyDown(KeyCode.Escape))
        {
            ShowPetAgain();
            return;
        }

        // 聊天态：点到聊天面板自身的背景（空白区域）就收起
        if (Input.GetMouseButtonDown(0) && EventSystem.current != null)
        {
            var pointer = new PointerEventData(EventSystem.current) { position = Input.mousePosition };
            var hits = new List<RaycastResult>();
            EventSystem.current.RaycastAll(pointer, hits);
            if (hits.Count > 0 && hits[0].gameObject == chatPanel)
                ShowPetAgain();
        }
    }

    // 桌宠是上一档 270×300 的一半。聊天是贴在宠物头顶的小条，不另开大窗口。
    const float PetWindowWidth = 135f;
    const float PetWindowHeight = 150f;
    // 钓鱼不再放大窗口：帧图和 idle 一样是 316×316，宠物格尺寸保持不变，
    // 否则一抛竿宠物会突然变大三倍。所有动作统一按 idle 的格子显示。
    const float ChatWindowWidth = 260f;
    const float ChatStripHeight = 190f;
    // 未读感叹号：贴在宠物右上角内侧，尺寸取窗口的 1/5 左右，够醒目又不挡脸
    const float UnreadBadgeSize = 26f;
    // 设置/关于这类「正常窗口」开在宠物头顶，尺寸固定，不跟着宠物小窗一起缩放
    const float PanelWindowWidth = 360f;
    const float PanelWindowHeight = 320f;
    // 右键菜单：标题 + 钓鱼/鱼图鉴/鱼背包/排行榜/改名/设置/关于/进入游戏/退出 九项
    const float PetMenuHeight = 484f;

    /// <summary>桌宠小窗，或在宠物头顶展开聊天条。编辑器里只改布局，不改系统窗口。</summary>
    private void SetWindowMode(bool petOnly, bool keepBottom)
    {
        LayoutPetChrome(petOnly);
        bool settingsOn = settingsPanel != null && settingsPanel.activeSelf;
        bool aboutOn = aboutPanel != null && aboutPanel.activeSelf;
        bool bestiaryOn = bestiaryPanel != null && bestiaryPanel.activeSelf;
        bool backpackOn = backpackPanel != null && backpackPanel.activeSelf;
        bool rankOn = rankPanel != null && rankPanel.activeSelf;
        bool renameOn = renamePanel != null && renamePanel.activeSelf;
        bool updateOn = updatePanel != null && updatePanel.activeSelf;
        bool dialogOn = settingsOn || aboutOn || bestiaryOn || backpackOn || rankOn || renameOn || updateOn;
        bool chatOn = chatPanel != null && chatPanel.activeSelf;
        bool menuOn = (petMenu != null && petMenu.activeSelf) || dialogOn;
        float stage = StageSize;
#if !UNITY_EDITOR && UNITY_STANDALONE_WIN
        // 每个界面占「宠物头顶」那一条的高度各不一样：
        // 设置/关于 320、图鉴/背包 560、排行榜 500、改名 250、右键菜单 436、聊天条 190。
        float strip;
        float width;
        if (fishingActive)
        {
            // 钓鱼和 idle 共用同一个宠物格，不放大；浮层打开时按浮层本身撑开。
            // 这里必须走 CurrentDialog*，不能一律用菜单尺寸：图鉴/背包是 480×560，
            // 塞进 260 宽的窗口只会露出一条，看起来就像面板被放大又错位了。
            if (dialogOn)
            {
                strip = CurrentDialogStripHeight();
                width = CurrentDialogWidth();
            }
            else if (chatOn)
            {
                // 钓鱼中双击宠物：聊天条要照常展开，否则 260×190 的聊天 UI
                // 被塞进 135×150 的宠物小窗，整块界面就挤炸了。
                strip = ChatStripHeight;
                width = ChatWindowWidth;
            }
            else if (menuOn)
            {
                strip = PetMenuHeight;
                width = ChatWindowWidth;
            }
            else
            {
                strip = 0f;
                width = PetWindowWidth;
            }
        }
        else if (dialogOn)
        {
            strip = CurrentDialogStripHeight();
            width = CurrentDialogWidth();
        }
        else if (chatOn)
        {
            strip = ChatStripHeight;
            width = ChatWindowWidth;
        }
        else if (menuOn)
        {
            strip = PetMenuHeight;
            width = ChatWindowWidth;
        }
        else if (!petOnly)
        {
            strip = ChatStripHeight;
            width = ChatWindowWidth;
        }
        else
        {
            strip = 0f;
            width = PetWindowWidth;
        }

        float height = stage + strip;
        if (canvasScaler != null)
            canvasScaler.referenceResolution = new Vector2(width, height);
        TransparentWindow tw = FindObjectOfType<TransparentWindow>();
        if (tw != null)
        {
            tw.SetFrameless(true);
            tw.Resize(Mathf.RoundToInt(width), Mathf.RoundToInt(height), keepBottom);
        }
#endif
    }

    /// <summary>宠物区域高度：钓鱼和 idle 一样，不再放大。</summary>
    private float StageSize
    {
        get { return PetWindowHeight; }
    }

    /// <summary>当前打开的面板需要多高的一条（不含宠物本身）。</summary>
    private float CurrentDialogStripHeight()
    {
        if (updatePanel != null && updatePanel.activeSelf) return UpdatePanelHeight;
        if (bestiaryPanel != null && bestiaryPanel.activeSelf) return BestiaryPanelHeight;
        if (backpackPanel != null && backpackPanel.activeSelf) return BackpackPanelHeight;
        if (rankPanel != null && rankPanel.activeSelf) return RankPanelHeight;
        if (renamePanel != null && renamePanel.activeSelf) return RenamePanelHeight;
        return PanelWindowHeight;   // 设置 / 关于
    }

    private float CurrentDialogWidth()
    {
        if (updatePanel != null && updatePanel.activeSelf) return UpdatePanelWidth;
        if (bestiaryPanel != null && bestiaryPanel.activeSelf) return BestiaryPanelWidth;
        if (backpackPanel != null && backpackPanel.activeSelf) return BackpackPanelWidth;
        if (rankPanel != null && rankPanel.activeSelf) return RankPanelWidth;
        if (renamePanel != null && renamePanel.activeSelf) return RenamePanelWidth;
        return PanelWindowWidth;    // 设置 / 关于
    }

    /// <summary>宠物钉在窗口底部；聊天条占宠物上方的区域。</summary>
    private void LayoutPetChrome(bool petOnly)
    {
        if (petPanel != null)
        {
            RectTransform rt = petPanel.GetComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0f);
            rt.pivot = new Vector2(0.5f, 0f);
            rt.anchoredPosition = Vector2.zero;
            rt.sizeDelta = new Vector2(PetWindowWidth, PetWindowHeight);
        }
        if (petImage != null)
        {
            RectTransform rt = petImage.rectTransform;
            rt.anchorMin = new Vector2(0.02f, 0.02f);
            rt.anchorMax = new Vector2(0.98f, 0.98f);
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
        }
        if (petOnly || chatPanel == null) return;

        RectTransform chatRt = chatPanel.GetComponent<RectTransform>();
        chatRt.anchorMin = Vector2.zero;
        chatRt.anchorMax = Vector2.one;
        chatRt.pivot = new Vector2(0.5f, 0.5f);
        chatRt.offsetMin = new Vector2(0f, StageSize);
        chatRt.offsetMax = Vector2.zero;

        Image chatBg = chatPanel.GetComponent<Image>();
        if (chatBg != null)
        {
            chatBgImage = chatBg;
            chatBg.raycastTarget = true;
        }
        // 每次布局都重新应用一次，避免刷新布局时把透明/白底黑字设置覆盖掉
        ApplyChatOpacity(chatOpacity);

        Transform root = chatPanel.transform;
        SetActive(root, "TopBar", false);
        SetActive(root, "HeartbeatText", false);

        PlaceTopLeft(root, "UserText", 8f, -4f, ChatWindowWidth - 80f, 22f, 14);
        PlaceTopLeft(root, "StatusText", 8f, -26f, ChatWindowWidth - 16f, 16f, 12);
        // 这两行文字所在区域也算「空白」：让射线穿透到聊天背景，点它们同样收起窗口
        SetRaycastTarget(root, "UserText", false);
        SetRaycastTarget(root, "StatusText", false);

        RectTransform back = FindRt(root, "BackToPetButton");
        if (back != null)
        {
            back.gameObject.SetActive(true);
            back.anchorMin = back.anchorMax = new Vector2(1f, 1f);
            back.pivot = new Vector2(1f, 1f);
            back.anchoredPosition = new Vector2(-6f, -4f);
            back.sizeDelta = new Vector2(60f, 24f);
            Text label = back.GetComponentInChildren<Text>();
            if (label != null)
            {
                label.text = "收起";
                label.fontSize = 14;
            }
        }

        RectTransform scroll = chatScroll != null ? chatScroll.GetComponent<RectTransform>() : FindRt(root, "ChatScroll");
        if (scroll != null)
        {
            scroll.anchorMin = Vector2.zero;
            scroll.anchorMax = Vector2.one;
            scroll.offsetMin = new Vector2(6f, 40f);
            scroll.offsetMax = new Vector2(-6f, -44f);
        }
        if (chatText != null) chatText.fontSize = 14;

        PlaceBottomLeft(root, "ChatInput", 6f, 6f, ChatWindowWidth - 84f, 30f);
        PlaceBottomRight(root, "SendButton", -6f, 6f, 60f, 30f, 14);
        SetActive(root, "PingButton", false);
        SetActive(root, "MoveButton", false);
    }

    private static RectTransform FindRt(Transform root, string name)
    {
        Transform t = root.Find(name);
        return t as RectTransform;
    }

    private static void SetActive(Transform root, string name, bool value)
    {
        Transform t = root.Find(name);
        if (t != null) t.gameObject.SetActive(value);
    }

    private static void SetRaycastTarget(Transform root, string name, bool value)
    {
        Transform t = root.Find(name);
        if (t == null) return;
        Graphic graphic = t.GetComponent<Graphic>();
        if (graphic != null) graphic.raycastTarget = value;
    }

    private static void PlaceTopLeft(Transform root, string name, float x, float y, float width, float height, int fontSize)
    {
        RectTransform rt = FindRt(root, name);
        if (rt == null) return;
        rt.gameObject.SetActive(true);
        rt.anchorMin = rt.anchorMax = new Vector2(0f, 1f);
        rt.pivot = new Vector2(0f, 1f);
        rt.anchoredPosition = new Vector2(x, y);
        rt.sizeDelta = new Vector2(width, height);
        Text text = rt.GetComponent<Text>();
        if (text != null) text.fontSize = fontSize;
    }

    private static void PlaceBottomLeft(Transform root, string name, float x, float y, float width, float height, int fontSize = 0)
    {
        RectTransform rt = FindRt(root, name);
        if (rt == null) return;
        rt.gameObject.SetActive(true);
        rt.anchorMin = rt.anchorMax = new Vector2(0f, 0f);
        rt.pivot = new Vector2(0f, 0f);
        rt.anchoredPosition = new Vector2(x, y);
        rt.sizeDelta = new Vector2(width, height);

        // 输入框：prefab 里 Text/Placeholder 是 22 号字、VerticalOverflow=Truncate，
        // 聊天条把框压到 30px 高（内容区只剩 18px），22 号字会被裁掉，打字看不到。
        // 这里按新高度重算字号并改为 Overflow，保证输入的文字和占位符都可见。
        InputField input = rt.GetComponent<InputField>();
        if (input != null)
        {
            int fit = Mathf.Clamp(Mathf.FloorToInt(height * 0.55f), 12, 22);
            Text[] texts = rt.GetComponentsInChildren<Text>(true);
            for (int i = 0; i < texts.Length; i++)
            {
                texts[i].fontSize = fit;
                texts[i].verticalOverflow = VerticalWrapMode.Overflow;
                RectTransform trt = texts[i].rectTransform;
                trt.offsetMin = new Vector2(6f, 2f);
                trt.offsetMax = new Vector2(-6f, -2f);
            }
        }
        else if (fontSize > 0)
        {
            Text text = rt.GetComponentInChildren<Text>();
            if (text != null) text.fontSize = fontSize;
        }
    }

    private static void PlaceBottomRight(Transform root, string name, float x, float y, float width, float height, int fontSize)
    {
        RectTransform rt = FindRt(root, name);
        if (rt == null) return;
        rt.gameObject.SetActive(true);
        rt.anchorMin = rt.anchorMax = new Vector2(1f, 0f);
        rt.pivot = new Vector2(1f, 0f);
        rt.anchoredPosition = new Vector2(x, y);
        rt.sizeDelta = new Vector2(width, height);
        Text text = rt.GetComponentInChildren<Text>();
        if (text != null) text.fontSize = fontSize;
    }

    protected void Update()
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

        // 纸娃娃桌宠自己按 actions.json 播放；旧 Kuromi 序列帧只作为兜底。
        if (petPanel != null && petPanel.activeSelf && petImage != null && !fishingActive)
        {
            if (petCharacterAnimator != null)
            {
                KeyboardTypingWatch.ConsumeKeyDowns();
            }
            else
            {
                int keys = KeyboardTypingWatch.ConsumeKeyDowns();
                if (keys > 0 && typingFrames != null && typingFrames.Length > 0)
                    typingUntil = Time.unscaledTime + 0.55f;

                bool typing = typingFrames != null && typingFrames.Length > 0 &&
                              Time.unscaledTime < typingUntil;
                if (typing)
                {
                    if (!typingPose)
                    {
                        typingPose = true;
                        typingFrameIndex = 0;
                        typingFrameTimer = 0f;
                        petImage.sprite = typingFrames[0];
                    }
                    typingFrameTimer += Time.deltaTime;
                    float typingInterval = 1f / 12f;
                    while (typingFrameTimer >= typingInterval)
                    {
                        typingFrameTimer -= typingInterval;
                        typingFrameIndex = (typingFrameIndex + 1) % typingFrames.Length;
                        petImage.sprite = typingFrames[typingFrameIndex];
                    }
                }
                else if (idleFrames != null && idleFrames.Length > 0)
                {
                    if (typingPose)
                    {
                        typingPose = false;
                        idleFrameIndex = 0;
                        idleFrameTimer = 0f;
                        petImage.sprite = idleFrames[0];
                    }
                    idleFrameTimer += Time.deltaTime;
                    float interval = 1f / Mathf.Max(1f, idleFps);
                    while (idleFrameTimer >= interval)
                    {
                        idleFrameTimer -= interval;
                        idleFrameIndex = (idleFrameIndex + 1) % idleFrames.Length;
                        petImage.sprite = idleFrames[idleFrameIndex];
                    }
                }
            }
        }

        // 聊天窗口透明度快捷键： [ 更透明 / ] 更不透明（每次 0.05），Ctrl+滚轮微调
        if (chatPanel != null && chatPanel.activeSelf)
        {
            float delta = 0f;
            if (Input.GetKeyDown(KeyCode.LeftBracket)) delta = -0.05f;
            if (Input.GetKeyDown(KeyCode.RightBracket)) delta = 0.05f;
            if (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl))
            {
                float wheel = Input.mouseScrollDelta.y;
                if (Mathf.Abs(wheel) > 0.01f) delta = wheel * 0.05f;
            }
            if (Mathf.Abs(delta) > 0.0001f)
                ApplyChatOpacity(chatOpacity + delta, true);
        }

        if (!InMapMode) HandleChatShortcuts();

        if (statusText != null)
            statusText.text = "状态: " + status + "  v" + DisplayVersion;
        if (loginStatusText != null)
            loginStatusText.text = "连接状态: " + status;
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

    protected void OnDestroy()
    {
        running = false;
        try { stream?.Close(); tcp?.Close(); } catch { }
    }

    // ---------------------------------------------------------------- UI 事件

    private void Append(string line)
    {
        // 系统提示进当前频道；世界/频道消息由 AppendToChannel 指定目标
        AppendToChannel(chatChannel, line);
    }

    /// <summary>滚到聊天最新一行。ContentSizeFitter 的高度下一帧才更新，必须延迟到帧末再滚。</summary>
    private void ScrollChatToBottom()
    {
        if (chatScroll == null) return;
        if (scrollCoroutine != null) StopCoroutine(scrollCoroutine);
        scrollCoroutine = StartCoroutine(ScrollChatToBottomRoutine());
    }

    private System.Collections.IEnumerator ScrollChatToBottomRoutine()
    {
        // 等一帧让 ContentSizeFitter 按新文本重算高度，再滚到底部
        yield return null;
        Canvas.ForceUpdateCanvases();
        if (chatScroll != null) chatScroll.verticalNormalizedPosition = 0f;
        // 再等一帧兜底：某些布局在第二次重建后才稳定
        yield return null;
        if (chatScroll != null) chatScroll.verticalNormalizedPosition = 0f;
        scrollCoroutine = null;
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
        // 新消息另有一次自动弹跳（PlayPetBounce），这里只负责手动单击的反馈
        PlayPetBounce();
    }

    /// <summary>让宠物弹一下；已有弹跳在进行时不叠加，避免缩放抖动。</summary>
    private void PlayPetBounce()
    {
        if (!reactOnClick || petImage == null) return;
        if (petFeedback != null) return;
        petFeedback = StartCoroutine(PetBounce());
    }

    /// <summary>
    /// 桌宠态收到新消息：宠物轻抖一下，右上角亮起未读感叹号。聊天条已打开时消息直接进列表。
    /// 不再弹头顶文字气泡（玩家嫌挡脸），未读感叹号已经够用。
    /// countUnread 为 false 时不留未读——「XX 上线 / 离开」这类系统公告
    /// 不计入未读，否则玩家进出频道就会把感叹号一直点亮。
    /// </summary>
    private void NotifyPetNewMessage(string who, string text, bool countUnread = true)
    {
        if (petPanel == null || !petPanel.activeSelf) return;
        if (chatPanel != null && chatPanel.activeSelf) return;

        if (countUnread) SetUnreadCount(unreadChatCount + 1);
        if (!bounceOnMessage) return;

        // 连发消息只抖一次，间隔由 messageBounceInterval 控制，避免宠物一直在抖
        if (Time.unscaledTime - lastMessageBounceAt >= Mathf.Max(0.05f, messageBounceInterval))
        {
            lastMessageBounceAt = Time.unscaledTime;
            PlayPetBounce();
        }
    }

    /// <summary>更新未读数并刷新感叹号；0 表示已读，隐藏标记。</summary>
    private void SetUnreadCount(int value)
    {
        unreadChatCount = Mathf.Max(0, value);
        RefreshUnreadBadge();
    }

    private void RefreshUnreadBadge()
    {
        bool show = unreadChatCount > 0 && petPanel != null && petPanel.activeSelf;
        if (!show)
        {
            if (unreadBadgePulse != null)
            {
                StopCoroutine(unreadBadgePulse);
                unreadBadgePulse = null;
            }
            if (unreadBadge != null)
            {
                if (unreadBadgeRt != null) unreadBadgeRt.localScale = Vector3.one;
                unreadBadge.SetActive(false);
            }
            return;
        }

        EnsureUnreadBadge();
        if (unreadBadge == null) return;
        if (unreadBadge.activeSelf) return;
        unreadBadge.SetActive(true);
        unreadBadge.transform.SetAsLastSibling();   // 压在宠物图上，点击优先命中
        if (unreadBadgePulse != null) StopCoroutine(unreadBadgePulse);
        unreadBadgePulse = StartCoroutine(UnreadBadgePulse());
    }

    private void EnsureUnreadBadge()
    {
        if (unreadBadge != null || petPanel == null) return;

        unreadBadge = new GameObject("UnreadBadge", typeof(RectTransform), typeof(CanvasRenderer),
                                     typeof(Image), typeof(Button));
        // 挂在 PetPanel 而不是 PetImage 下：宠物图上有 Button + 拖拽脚本，
        // 挂成兄弟节点才能让感叹号先吃到点击，同时不触发宠物自己的单击/拖拽
        unreadBadge.transform.SetParent(petPanel.transform, false);

        unreadBadgeRt = unreadBadge.GetComponent<RectTransform>();
        unreadBadgeRt.anchorMin = unreadBadgeRt.anchorMax = new Vector2(1f, 1f);
        unreadBadgeRt.pivot = new Vector2(1f, 1f);
        unreadBadgeRt.sizeDelta = new Vector2(UnreadBadgeSize, UnreadBadgeSize);
        unreadBadgeRt.anchoredPosition = new Vector2(-1f, -1f);

        Image img = unreadBadge.GetComponent<Image>();
        img.sprite = CreateUnreadBadgeSprite();
        img.color = Color.white;
        img.raycastTarget = true;

        Button button = unreadBadge.GetComponent<Button>();
        button.transition = Selectable.Transition.None;
        button.targetGraphic = img;
        button.onClick.AddListener(OnUnreadBadgeClick);

        unreadBadge.SetActive(false);
    }

    /// <summary>黑底白边白感叹号，32×32 像素图；跟宠物同为黑白像素风，不抢视线。</summary>
    private static Sprite CreateUnreadBadgeSprite()
    {
        const int size = 32;
        Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
        tex.filterMode = FilterMode.Point;
        tex.wrapMode = TextureWrapMode.Clamp;

        Color clear = new Color(0f, 0f, 0f, 0f);
        Color edge = new Color(1f, 1f, 1f, 1f);        // 白色描边 + 感叹号
        Color fill = new Color(0.11f, 0.11f, 0.13f, 1f); // 近黑底色
        const float cx = 15.5f, cy = 15.5f;
        const float rEdge = 15.2f, rFill = 12.6f;

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float dx = x - cx, dy = y - cy;
                float d = Mathf.Sqrt(dx * dx + dy * dy);
                Color col = clear;
                if (d <= rEdge) col = edge;
                if (d <= rFill) col = fill;

                // 感叹号：竖条 + 方点，都居中在 x=15.5
                bool bar = Mathf.Abs(x - cx) <= 1.6f && y >= 18 && y <= 25;
                bool dot = Mathf.Abs(x - cx) <= 1.8f && y >= 10 && y <= 14;
                if ((bar || dot) && d <= rFill) col = edge;

                tex.SetPixel(x, y, col);
            }
        }
        tex.Apply();
        return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f);
    }

    private IEnumerator UnreadBadgePulse()
    {
        if (unreadBadgeRt == null) yield break;

        // 先弹一下引起注意
        const float pop = 0.16f;
        float t = 0f;
        while (t < pop)
        {
            t += Time.unscaledDeltaTime;
            unreadBadgeRt.localScale = Vector3.one * Mathf.Lerp(0.4f, 1f, Mathf.Clamp01(t / pop));
            yield return null;
        }
        unreadBadgeRt.localScale = Vector3.one;

        // 之后缓慢呼吸，直到点击读掉
        while (unreadChatCount > 0 && unreadBadge != null && unreadBadge.activeSelf)
        {
            float k = (Mathf.Sin(Time.unscaledTime * 3.2f) + 1f) * 0.5f;
            unreadBadgeRt.localScale = Vector3.one * (1f + 0.09f * k);
            yield return null;
        }
        unreadBadgeRt.localScale = Vector3.one;
        unreadBadgePulse = null;
    }

    private void OnUnreadBadgeClick()
    {
        // 点感叹号 = 打开聊天；未读会在 OpenChat 里清零，标记随之消失
        OpenChat();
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

    private void HideNode(string path)
    {
        if (uiRoot == null) return;
        Transform t = uiRoot.transform.Find(path);
        if (t != null) t.gameObject.SetActive(false);
    }

    private void OnSendClick()
    {
        SendChatMessage();
    }

    /// <summary>InputField 回车提交（onSubmit）也走同一条发送逻辑。</summary>
    private void OnSubmitChat(string text)
    {
        SendChatMessage();
    }

    private void SendChatMessage()
    {
        if (chatInput == null) return;
        string msg = chatInput.text;
        if (string.IsNullOrEmpty(msg)) return;
        SendChatByChannel(msg);
        chatInput.text = "";
        // 发送后保持输入框聚焦，方便连续回车发送
        chatInput.ActivateInputField();
        chatInput.Select();
    }

    private void OnBackToPetClick()
    {
        ShowPetAgain();
    }

    // ---------------------------------------------------------------- 本地账号

    private string AccountFilePath
    {
        get { return Path.Combine(Application.persistentDataPath, "llclient-accounts.json"); }
    }

    private void LoadRememberedAccount()
    {
        try
        {
            if (!File.Exists(AccountFilePath)) return;
            rememberedAccounts = JsonUtility.FromJson<SavedAccountFile>(File.ReadAllText(AccountFilePath));
            SavedAccount pick = FindRemembered(userInput != null ? userInput.text : null);
            if (pick == null && rememberedAccounts != null && !string.IsNullOrEmpty(rememberedAccounts.lastUser))
                pick = FindRemembered(rememberedAccounts.lastUser);
            if (pick == null) return;
            if (userInput != null) userInput.text = pick.user ?? "";
            if (passInput != null) passInput.text = pick.pass ?? "";
        }
        catch (Exception e)
        {
            Debug.LogWarning("[GameClient] 读取本地账号失败: " + e.Message);
        }
    }

    private void OnRememberedUserEdited(string value)
    {
        SavedAccount pick = FindRemembered(value);
        if (pick != null && passInput != null)
            passInput.text = pick.pass ?? "";
    }

    private SavedAccount FindRemembered(string user)
    {
        if (rememberedAccounts == null || rememberedAccounts.accounts == null || string.IsNullOrEmpty(user))
            return null;
        for (int i = 0; i < rememberedAccounts.accounts.Count; i++)
        {
            if (rememberedAccounts.accounts[i].user == user)
                return rememberedAccounts.accounts[i];
        }
        return null;
    }

    private void RememberAccount(string user, string pass)
    {
        user = user == null ? "" : user.Trim();
        if (user.Length == 0) return;
        if (rememberedAccounts == null) rememberedAccounts = new SavedAccountFile();
        if (rememberedAccounts.accounts == null)
            rememberedAccounts.accounts = new List<SavedAccount>();

        SavedAccount found = FindRemembered(user);
        if (found == null)
        {
            found = new SavedAccount();
            rememberedAccounts.accounts.Add(found);
        }
        found.user = user;
        found.pass = pass ?? "";
        rememberedAccounts.lastUser = user;
        SaveRememberedAccounts();
    }

    /// <summary>把记住的账号写回本地文件。记住账号 / 改名都走这里。</summary>
    private void SaveRememberedAccounts()
    {
        if (rememberedAccounts == null) return;
        try
        {
            File.WriteAllText(AccountFilePath, JsonUtility.ToJson(rememberedAccounts));
        }
        catch (Exception e)
        {
            Debug.LogWarning("[GameClient] 保存本地账号失败: " + e.Message);
        }
    }

    [Serializable]
    private class SavedAccount
    {
        public string user;
        public string pass;
    }

    [Serializable]
    private class SavedAccountFile
    {
        public string lastUser;
        public List<SavedAccount> accounts = new List<SavedAccount>();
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
