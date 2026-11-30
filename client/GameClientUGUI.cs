using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// LLGame 的 UGUI 面板：运行时自动创建 Canvas / 安全区 / 控件，不依赖 prefab。
/// 用法：新建空 GameObject，挂上本脚本即可（会自动添加 GameClient 并关闭游客登录）。
/// 只保留账号注册、账号登录、聊天、移动、Ping。
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(GameClient))]
public class GameClientUGUI : MonoBehaviour
{
    [Header("字体（留空自动选系统中文字体）")]
    public Font uiFont;

    [Header("设计分辨率（CanvasScaler）")]
    public Vector2 referenceResolution = new Vector2(720f, 1280f);

    private GameClient client;
    private Font font;
    private RectTransform safeRoot;
    private InputField userInput;
    private InputField passInput;
    private InputField chatInput;
    private Text statusText;
    private Text heartbeatText;
    private Text chatText;
    private ScrollRect chatScroll;

    private readonly List<string> lines = new List<string>();
    private const int MaxLines = 40;
    private float lastPong = -1f;

    private Action<bool> connHandler;
    private Action<string> regHandler;
    private Action<string> loginHandler;
    private Action<string> listHandler;
    private Action<string> noticeHandler;
    private Action<string, string> chatHandler;
    private Action pongHandler;

    void Awake()
    {
        client = GetComponent<GameClient>();
        if (client == null) client = gameObject.AddComponent<GameClient>();

        // 只用账号体系：关掉游客登录，也关掉旧的 IMGUI 面板
        client.autoGuestLogin = false;
        client.showIMGUI = false;

        font = uiFont != null ? uiFont : PickFont();
        BuildUI();
    }

    void OnEnable()
    {
        if (client == null) return;
        connHandler = OnConnectionChanged;
        regHandler = r => Append("[注册] " + r);
        loginHandler = r => Append("[账号登录] " + r);
        chatHandler = (who, msg) => Append(who + ": " + msg);
        listHandler = list => Append("[在线] " + list);
        noticeHandler = n => Append("[系统] " + n);
        pongHandler = () => lastPong = Time.realtimeSinceStartup;

        client.OnConnectionChanged += connHandler;
        client.OnRegisterResult += regHandler;
        client.OnAccountLoginResult += loginHandler;
        client.OnChat += chatHandler;
        client.OnPlayerList += listHandler;
        client.OnNotice += noticeHandler;
        client.OnPong += pongHandler;
    }

    void OnDisable()
    {
        if (client == null) return;
        client.OnConnectionChanged -= connHandler;
        client.OnRegisterResult -= regHandler;
        client.OnAccountLoginResult -= loginHandler;
        client.OnChat -= chatHandler;
        client.OnPlayerList -= listHandler;
        client.OnNotice -= noticeHandler;
        client.OnPong -= pongHandler;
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
        scaler.matchWidthOrHeight = 0.5f;
        canvasGo.AddComponent<GraphicRaycaster>();
        EnsureEventSystem();

        // 安全区根节点：Update 里按 Screen.safeArea 改 anchor，避开刘海/状态栏
        safeRoot = Rect("SafeAreaRoot", canvasGo.transform);
        Stretch(safeRoot);
        Image safeBg = safeRoot.gameObject.AddComponent<Image>();
        safeBg.color = new Color(0f, 0f, 0f, 0.35f);
        safeBg.raycastTarget = false;

        RectTransform panel = Rect("Panel", safeRoot);
        panel.anchorMin = panel.anchorMax = new Vector2(0.5f, 0.5f);
        panel.pivot = new Vector2(0.5f, 0.5f);
        panel.sizeDelta = new Vector2(680f, 1160f);
        Image panelBg = panel.gameObject.AddComponent<Image>();
        panelBg.color = new Color(0.08f, 0.09f, 0.12f, 0.96f);

        VerticalLayoutGroup v = panel.gameObject.AddComponent<VerticalLayoutGroup>();
        v.padding = new RectOffset(24, 24, 20, 20);
        v.spacing = 12f;
        v.childAlignment = TextAnchor.UpperCenter;
        v.childControlWidth = true;
        v.childControlHeight = true;
        v.childForceExpandWidth = true;
        v.childForceExpandHeight = false;

        statusText = AddText(panel, "状态: 未连接", 24, 34f);
        heartbeatText = AddText(panel, "心跳: 等待中", 22, 30f);

        AddText(panel, "--- 账号 ---", 26, 34f);
        AddInputRow(panel, "用户名", false, out userInput);
        AddInputRow(panel, "密码", true, out passInput);

        RectTransform loginRow = AddRow(panel, 60f);
        AddButton(loginRow, "注册", OnRegisterClick);
        AddButton(loginRow, "账号登录", OnLoginClick);

        AddText(panel, "--- 消息 ---", 26, 34f);
        chatScroll = AddChatScroll(panel, 440f);

        RectTransform inputRow = AddRow(panel, 64f);
        chatInput = AddInput(inputRow, "输入消息", false);
        AddButton(inputRow, "发送", OnSendClick, 140f);

        RectTransform actionRow = AddRow(panel, 60f);
        AddButton(actionRow, "发送移动坐标 (10,20)", OnMoveClick);
        AddButton(actionRow, "Ping", OnPingClick, 160f);
    }

    private static RectTransform Rect(string name, Transform parent)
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
        RectTransform rt = Rect("Text", parent);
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
        RectTransform rt = Rect("Row", parent);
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
        RectTransform rt = Rect("InputField", parent);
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
        RectTransform rt = Rect("Button", parent);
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
        RectTransform rt = Rect("ChatScroll", parent);
        LayoutElement le = rt.gameObject.AddComponent<LayoutElement>();
        le.preferredHeight = height;

        Image bg = rt.gameObject.AddComponent<Image>();
        bg.color = new Color(0f, 0f, 0f, 0.35f);

        ScrollRect sr = rt.gameObject.AddComponent<ScrollRect>();
        sr.horizontal = false;
        sr.vertical = true;
        sr.movementType = ScrollRect.MovementType.Clamped;

        RectTransform viewport = Rect("Viewport", rt);
        Stretch(viewport);
        viewport.offsetMin = new Vector2(8f, 8f);
        viewport.offsetMax = new Vector2(-8f, -8f);
        Image maskImg = viewport.gameObject.AddComponent<Image>();
        maskImg.color = new Color(1f, 1f, 1f, 0.01f);
        Mask mask = viewport.gameObject.AddComponent<Mask>();
        mask.showMaskGraphic = false;
        sr.viewport = viewport;

        RectTransform content = Rect("Content", viewport);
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

    // ---------------------------------------------------------------- 事件

    void Update()
    {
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

        if (statusText != null && client != null)
            statusText.text = "状态: " + client.Status;
        if (heartbeatText != null)
            heartbeatText.text = "心跳: " + (lastPong < 0f
                ? "等待中"
                : Mathf.FloorToInt(Time.realtimeSinceStartup - lastPong) + " 秒前 PONG");
    }

    private void Append(string line)
    {
        lines.Add(line);
        while (lines.Count > MaxLines) lines.RemoveAt(0);
        if (chatText == null) return;

        chatText.text = string.Join("\n", lines.ToArray());
        Canvas.ForceUpdateCanvases();
        if (chatScroll != null) chatScroll.verticalNormalizedPosition = 0f;
    }

    private void OnConnectionChanged(bool connected)
    {
        Append(connected ? "[系统] 已连接" : "[系统] 连接断开");
    }

    private void OnRegisterClick()
    {
        client.Register(userInput.text, passInput.text);
    }

    private void OnLoginClick()
    {
        client.AccountLogin(userInput.text, passInput.text);
    }

    private void OnSendClick()
    {
        string msg = chatInput.text;
        if (string.IsNullOrEmpty(msg)) return;
        client.Send(GameClient.Cmd.C2S_CHAT, msg);
        chatInput.text = "";
    }

    private void OnMoveClick()
    {
        client.Send(GameClient.Cmd.C2S_MOVE, "10,20");
    }

    private void OnPingClick()
    {
        client.Send(GameClient.Cmd.C2S_PING, "");
    }
}
