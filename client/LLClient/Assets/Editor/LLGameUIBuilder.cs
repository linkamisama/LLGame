using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 菜单 LLGame/Build UI Prefabs 可重新生成登录页、聊天页和 LLGameUI。
/// 节点路径必须与 GameClient.BindUI 一致。
/// </summary>
public static class LLGameUIBuilder
{
    private const string FontPath = "Assets/Fonts/simhei.ttf";
    private const string PrefabDir = "Assets/Prefabs";
    private const string LoginPath = PrefabDir + "/LoginPanel.prefab";
    private const string ChatPath = PrefabDir + "/ChatPanel.prefab";
    private const string RootPath = PrefabDir + "/LLGameUI.prefab";

    private static readonly Color Bg = new Color(0.07f, 0.08f, 0.11f, 1f);
    private static readonly Color Card = new Color(0.13f, 0.15f, 0.19f, 1f);
    private static readonly Color InputBg = new Color(0.09f, 0.10f, 0.13f, 1f);
    private static readonly Color Primary = new Color(0.25f, 0.48f, 0.86f, 1f);
    private static readonly Color Secondary = new Color(0.22f, 0.25f, 0.31f, 1f);
    private static readonly Color TextMain = new Color(0.93f, 0.94f, 0.96f, 1f);
    private static readonly Color TextMuted = new Color(0.62f, 0.66f, 0.74f, 1f);
    private static readonly Color TextError = new Color(0.95f, 0.38f, 0.38f, 1f);

    [MenuItem("LLGame/Build UI Prefabs")]
    public static void Build()
    {
        var resources = LoadSkin();
        var font = LoadFont();

        EnsureFolder("Assets/Prefabs");

        var login = BuildLogin(resources, font);
        var chat = BuildChat(resources, font);
        var root = BuildRoot(login, chat);

        WireScene(root);

        Debug.Log("[LLGameUIBuilder] 已生成 " + LoginPath + "、" + ChatPath + "、" + RootPath);
    }

    private static DefaultControls.Resources LoadSkin()
    {
        return new DefaultControls.Resources
        {
            standard = LoadSprite("UI/Skin/UISprite.psd"),
            background = LoadSprite("UI/Skin/Background.psd"),
            inputField = LoadSprite("UI/Skin/InputFieldBackground.psd"),
            knob = LoadSprite("UI/Skin/Knob.psd"),
            checkmark = LoadSprite("UI/Skin/Checkmark.psd"),
            dropdown = LoadSprite("UI/Skin/DropdownArrow.psd"),
            mask = LoadSprite("UI/Skin/UIMask.psd")
        };
    }

    private static Sprite LoadSprite(string path)
    {
        return AssetDatabase.GetBuiltinExtraResource<Sprite>(path);
    }

    private static Font LoadFont()
    {
        if (!File.Exists(FontPath))
        {
            EnsureFolder("Assets/Fonts");
            File.Copy(@"C:\Windows\Fonts\simhei.ttf", FontPath, true);
            AssetDatabase.ImportAsset(FontPath, ImportAssetOptions.ForceUpdate);
        }

        var font = AssetDatabase.LoadAssetAtPath<Font>(FontPath);
        if (font == null)
            Debug.LogWarning("[LLGameUIBuilder] 未找到中文字体，界面中文可能显示为方块。");
        return font;
    }

    private static GameObject BuildLogin(DefaultControls.Resources resources, Font font)
    {
        var panel = CreatePanel("LoginPanel", resources, Bg);
        var card = CreateImage("Card", panel.transform, resources.background, Card);
        Stretch(card);

        var title = CreateLabel("Title", "LLGame", panel.transform, 48, TextMain, TextAnchor.MiddleCenter, resources);
        SetBox(title.rectTransform, 0.06f, 0.82f, 0.94f, 0.94f);

        var status = CreateLabel("StatusText", "连接状态: 未连接", panel.transform, 18, TextMuted, TextAnchor.MiddleCenter, resources);
        SetBox(status.rectTransform, 0.06f, 0.74f, 0.94f, 0.82f);

        var user = CreateInput("UserInput", "用户名", panel.transform, false, resources);
        SetBox(user.GetComponent<RectTransform>(), 0.08f, 0.56f, 0.92f, 0.70f);

        var pass = CreateInput("PassInput", "密码", panel.transform, true, resources);
        SetBox(pass.GetComponent<RectTransform>(), 0.08f, 0.40f, 0.92f, 0.54f);

        var error = CreateLabel("ErrorText", "", panel.transform, 18, TextError, TextAnchor.MiddleCenter, resources);
        SetBox(error.rectTransform, 0.08f, 0.30f, 0.92f, 0.38f);

        var register = CreateButton("RegisterButton", "注册", panel.transform, Secondary, resources);
        SetBox(register.GetComponent<RectTransform>(), 0.08f, 0.08f, 0.48f, 0.24f);

        var login = CreateButton("LoginButton", "登录", panel.transform, Primary, resources);
        SetBox(login.GetComponent<RectTransform>(), 0.52f, 0.08f, 0.92f, 0.24f);

        ApplyFont(panel, font);
        SetLayer(panel);
        PrefabUtility.SaveAsPrefabAsset(panel, LoginPath);
        Object.DestroyImmediate(panel);
        return AssetDatabase.LoadAssetAtPath<GameObject>(LoginPath);
    }

    private static GameObject BuildChat(DefaultControls.Resources resources, Font font)
    {
        var panel = CreatePanel("ChatPanel", resources, Bg);

        var topBar = CreateImage("TopBar", panel.transform, resources.background, Card);
        SetTopStretch(topBar, 0f, 96f, 0f, 0f);

        var user = CreateLabel("UserText", "玩家: 未登录", panel.transform, 22, TextMain, TextAnchor.MiddleLeft, resources);
        SetTopStretch(user.rectTransform, 14f, 36f, 28f, 420f);

        var status = CreateLabel("StatusText", "状态: 未连接", panel.transform, 16, TextMuted, TextAnchor.MiddleLeft, resources);
        SetTopStretch(status.rectTransform, 52f, 28f, 28f, 420f);

        var heartbeat = CreateLabel("HeartbeatText", "心跳: 等待中", panel.transform, 16, TextMuted, TextAnchor.MiddleRight, resources);
        SetTopRight(heartbeat.rectTransform, 24f, -14f, new Vector2(380f, 68f));

        var scrollGo = DefaultControls.CreateScrollView(resources);
        scrollGo.name = "ChatScroll";
        scrollGo.transform.SetParent(panel.transform, false);
        var scrollRt = scrollGo.GetComponent<RectTransform>();
        scrollRt.anchorMin = Vector2.zero;
        scrollRt.anchorMax = Vector2.one;
        scrollRt.offsetMin = new Vector2(24f, 100f);
        scrollRt.offsetMax = new Vector2(-24f, -112f);
        var scroll = scrollGo.GetComponent<ScrollRect>();
        scroll.horizontal = false;
        scroll.movementType = ScrollRect.MovementType.Clamped;
        scrollGo.GetComponent<Image>().color = new Color(0.05f, 0.06f, 0.08f, 1f);

        var content = scroll.content;
        content.anchorMin = new Vector2(0f, 1f);
        content.anchorMax = new Vector2(1f, 1f);
        content.pivot = new Vector2(0.5f, 1f);
        content.anchoredPosition = Vector2.zero;
        content.sizeDelta = new Vector2(0f, 0f);

        var layout = content.gameObject.AddComponent<VerticalLayoutGroup>();
        layout.padding = new RectOffset(16, 16, 12, 12);
        layout.spacing = 4f;
        layout.childAlignment = TextAnchor.UpperLeft;
        layout.childControlWidth = true;
        layout.childControlHeight = true;
        layout.childForceExpandWidth = true;
        layout.childForceExpandHeight = false;

        var fitter = content.gameObject.AddComponent<ContentSizeFitter>();
        fitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
        fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        var chat = CreateLabel("ChatText", "", content, 20, TextMain, TextAnchor.UpperLeft, resources);
        chat.horizontalOverflow = HorizontalWrapMode.Wrap;
        chat.verticalOverflow = VerticalWrapMode.Overflow;
        var chatRt = chat.rectTransform;
        chatRt.anchorMin = new Vector2(0f, 1f);
        chatRt.anchorMax = new Vector2(1f, 1f);
        chatRt.pivot = new Vector2(0.5f, 1f);
        chatRt.sizeDelta = new Vector2(0f, 28f);

        var input = CreateInput("ChatInput", "输入消息", panel.transform, false, resources);
        var inputRt = input.GetComponent<RectTransform>();
        inputRt.anchorMin = new Vector2(0f, 0f);
        inputRt.anchorMax = new Vector2(1f, 0f);
        inputRt.pivot = new Vector2(0.5f, 0f);
        inputRt.anchoredPosition = new Vector2(-216f, 24f);
        inputRt.sizeDelta = new Vector2(-480f, 52f);

        var send = CreateButton("SendButton", "发送", panel.transform, Primary, resources);
        SetBottomRight(send.GetComponent<RectTransform>(), 24f, 24f, new Vector2(128f, 52f));

        var move = CreateButton("MoveButton", "移动", panel.transform, Secondary, resources);
        SetBottomRight(move.GetComponent<RectTransform>(), 164f, 24f, new Vector2(128f, 52f));

        var ping = CreateButton("PingButton", "心跳", panel.transform, Secondary, resources);
        SetBottomRight(ping.GetComponent<RectTransform>(), 304f, 24f, new Vector2(128f, 52f));

        ApplyFont(panel, font);
        SetLayer(panel);
        PrefabUtility.SaveAsPrefabAsset(panel, ChatPath);
        Object.DestroyImmediate(panel);
        return AssetDatabase.LoadAssetAtPath<GameObject>(ChatPath);
    }

    private static GameObject BuildRoot(GameObject loginPrefab, GameObject chatPrefab)
    {
        var root = new GameObject("LLGameUI", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        var canvas = root.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.pixelPerfect = false;

        var scaler = root.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1200f, 800f);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = 0.5f;

        var safeGo = new GameObject("SafeAreaRoot", typeof(RectTransform));
        safeGo.transform.SetParent(root.transform, false);
        Stretch(safeGo.GetComponent<RectTransform>());

        var login = (GameObject)PrefabUtility.InstantiatePrefab(loginPrefab);
        login.transform.SetParent(safeGo.transform, false);
        Stretch(login.GetComponent<RectTransform>());

        var chat = (GameObject)PrefabUtility.InstantiatePrefab(chatPrefab);
        chat.transform.SetParent(safeGo.transform, false);
        Stretch(chat.GetComponent<RectTransform>());
        chat.SetActive(false);

        SetLayer(root);
        var saved = PrefabUtility.SaveAsPrefabAsset(root, RootPath);
        Object.DestroyImmediate(root);
        return saved;
    }

    private static void WireScene(GameObject uiPrefab)
    {
        var scene = EditorSceneManager.OpenScene("Assets/Scenes/SampleScene.unity");
        var client = Object.FindObjectOfType<GameClient>();
        if (client == null)
        {
            var go = new GameObject("GameClient");
            client = go.AddComponent<GameClient>();
        }
        client.uiPrefab = uiPrefab;
        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
    }

    private static GameObject CreatePanel(string name, DefaultControls.Resources resources, Color color)
    {
        var go = DefaultControls.CreatePanel(resources);
        go.name = name;
        go.GetComponent<Image>().color = color;
        Stretch(go.GetComponent<RectTransform>());
        return go;
    }

    private static RectTransform CreateImage(string name, Transform parent, Sprite sprite, Color color)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        go.transform.SetParent(parent, false);
        var image = go.GetComponent<Image>();
        image.sprite = sprite;
        image.type = Image.Type.Sliced;
        image.color = color;
        return go.GetComponent<RectTransform>();
    }

    private static Text CreateLabel(string name, string content, Transform parent, int size, Color color, TextAnchor align, DefaultControls.Resources resources)
    {
        var go = DefaultControls.CreateText(resources);
        go.name = name;
        go.transform.SetParent(parent, false);
        var text = go.GetComponent<Text>();
        text.text = content;
        text.fontSize = size;
        text.color = color;
        text.alignment = align;
        text.raycastTarget = false;
        text.horizontalOverflow = HorizontalWrapMode.Wrap;
        text.verticalOverflow = VerticalWrapMode.Truncate;
        return text;
    }

    private static InputField CreateInput(string name, string placeholder, Transform parent, bool password, DefaultControls.Resources resources)
    {
        var go = DefaultControls.CreateInputField(resources);
        go.name = name;
        go.transform.SetParent(parent, false);
        var image = go.GetComponent<Image>();
        image.color = InputBg;

        var input = go.GetComponent<InputField>();
        input.textComponent.fontSize = 22;
        input.textComponent.color = TextMain;
        input.textComponent.supportRichText = false;
        if (password)
            input.contentType = InputField.ContentType.Password;

        var hint = input.placeholder as Text;
        if (hint != null)
        {
            hint.text = placeholder;
            hint.fontSize = 22;
            hint.fontStyle = FontStyle.Normal;
            hint.color = new Color(0.45f, 0.48f, 0.55f, 1f);
        }
        return input;
    }

    private static GameObject CreateButton(string name, string label, Transform parent, Color color, DefaultControls.Resources resources)
    {
        var go = DefaultControls.CreateButton(resources);
        go.name = name;
        go.transform.SetParent(parent, false);
        go.GetComponent<Image>().color = color;
        var text = go.GetComponentInChildren<Text>();
        text.text = label;
        text.fontSize = 22;
        text.color = Color.white;
        return go;
    }

    private static void ApplyFont(GameObject root, Font font)
    {
        if (font == null) return;
        var texts = root.GetComponentsInChildren<Text>(true);
        for (int i = 0; i < texts.Length; i++)
            texts[i].font = font;
    }

    private static void SetLayer(GameObject root)
    {
        var transforms = root.GetComponentsInChildren<Transform>(true);
        for (int i = 0; i < transforms.Length; i++)
            transforms[i].gameObject.layer = 5;
    }

    private static void Stretch(RectTransform rt)
    {
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = Vector2.zero;
        rt.sizeDelta = Vector2.zero;
        rt.localScale = Vector3.one;
    }

    private static void SetBox(RectTransform rt, float xMin, float yMin, float xMax, float yMax)
    {
        rt.anchorMin = new Vector2(xMin, yMin);
        rt.anchorMax = new Vector2(xMax, yMax);
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = Vector2.zero;
        rt.sizeDelta = Vector2.zero;
    }

    private static void SetCenter(RectTransform rt, Vector2 pos, Vector2 size)
    {
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = pos;
        rt.sizeDelta = size;
    }

    private static void SetTopStretch(RectTransform rt, float top, float height, float left, float right)
    {
        rt.anchorMin = new Vector2(0f, 1f);
        rt.anchorMax = new Vector2(1f, 1f);
        rt.pivot = new Vector2(0.5f, 1f);
        rt.offsetMin = new Vector2(left, -(top + height));
        rt.offsetMax = new Vector2(-right, -top);
    }

    private static void SetTopRight(RectTransform rt, float right, float top, Vector2 size)
    {
        rt.anchorMin = rt.anchorMax = new Vector2(1f, 1f);
        rt.pivot = new Vector2(1f, 1f);
        rt.anchoredPosition = new Vector2(-right, top);
        rt.sizeDelta = size;
    }

    private static void SetBottomRight(RectTransform rt, float right, float bottom, Vector2 size)
    {
        rt.anchorMin = rt.anchorMax = new Vector2(1f, 0f);
        rt.pivot = new Vector2(1f, 0f);
        rt.anchoredPosition = new Vector2(-right, bottom);
        rt.sizeDelta = size;
    }

    private static void EnsureFolder(string path)
    {
        if (AssetDatabase.IsValidFolder(path)) return;
        string parent = Path.GetDirectoryName(path).Replace('\\', '/');
        string name = Path.GetFileName(path);
        if (!AssetDatabase.IsValidFolder(parent))
            EnsureFolder(parent);
        AssetDatabase.CreateFolder(parent, name);
    }
}
