using System.Collections.Generic;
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
    private const string CharCreatePath = PrefabDir + "/CharCreatePanel.prefab";
    private const string CharCreateBgPath = "Assets/Resources/MSC/UI/CharCreateBg.png";
    private const string NewCharUiDir = "Assets/Resources/MSC/UI/NewChar";
    private const string IdleFramesDir = "Assets/Arts/Kuromi/Sequences/Idle_8f";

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
        var idleFrames = LoadIdleFrames();

        EnsureFolder("Assets/Prefabs");

        var login = BuildLogin(resources, font);
        var chat = BuildChat(resources, font);
        var charCreate = BuildCharCreate(resources, font);
        var root = BuildRoot(login, chat, charCreate);

        WireScene(root, idleFrames);

        Debug.Log("[LLGameUIBuilder] 已生成 " + LoginPath + "、" + ChatPath + "、" + CharCreatePath + "、" + RootPath +
                  "，待机序列帧 " + idleFrames.Length + " 帧");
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

    /// <summary>读取 LLGame 导出的创角 UI 贴图，必要时补上 Sprite 导入设置。</summary>
    private static Sprite LoadUiSprite(string path)
    {
        var sprite = AssetDatabase.LoadAssetAtPath<Sprite>(path);
        if (sprite != null) return sprite;
        var importer = AssetImporter.GetAtPath(path) as TextureImporter;
        if (importer == null) return null;
        importer.textureType = TextureImporterType.Sprite;
        importer.spriteImportMode = SpriteImportMode.Single;
        importer.alphaIsTransparency = true;
        importer.mipmapEnabled = false;
        importer.textureCompression = TextureImporterCompression.Uncompressed;
        importer.spritePivot = new Vector2(0.5f, 0.5f);
        importer.filterMode = FilterMode.Bilinear;
        importer.SaveAndReimport();
        return AssetDatabase.LoadAssetAtPath<Sprite>(path);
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

    /// <summary>读取 Kuromi 待机呼吸 8 帧，必要时自动改成 Sprite 导入设置。</summary>
    private static Sprite[] LoadIdleFrames()
    {
        if (!AssetDatabase.IsValidFolder(IdleFramesDir))
        {
            Debug.LogWarning("[LLGameUIBuilder] 未找到 " + IdleFramesDir + "，桌宠将没有动画。");
            return new Sprite[0];
        }

        string[] guids = AssetDatabase.FindAssets("t:Sprite", new[] { IdleFramesDir });
        if (guids.Length == 0)
        {
            // 资源可能是默认 Texture 导入类型，自动转成 Sprite
            string[] texGuids = AssetDatabase.FindAssets("t:Texture2D", new[] { IdleFramesDir });
            foreach (string texGuid in texGuids)
            {
                string path = AssetDatabase.GUIDToAssetPath(texGuid);
                var importer = AssetImporter.GetAtPath(path) as TextureImporter;
                if (importer == null) continue;
                importer.textureType = TextureImporterType.Sprite;
                importer.spriteImportMode = SpriteImportMode.Single;
                importer.alphaIsTransparency = true;
                importer.mipmapEnabled = false;
                importer.textureCompression = TextureImporterCompression.Uncompressed;
                importer.SaveAndReimport();
            }
            guids = AssetDatabase.FindAssets("t:Sprite", new[] { IdleFramesDir });
        }

        var frames = new List<Sprite>();
        foreach (string guid in guids)
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            Sprite sprite = AssetDatabase.LoadAssetAtPath<Sprite>(path);
            if (sprite != null) frames.Add(sprite);
        }
        frames.Sort((a, b) => string.CompareOrdinal(a.name, b.name));

        if (frames.Count == 0)
            Debug.LogWarning("[LLGameUIBuilder] " + IdleFramesDir + " 下没有可用 Sprite。");
        return frames.ToArray();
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
        inputRt.anchoredPosition = new Vector2(-310f, 24f);
        inputRt.sizeDelta = new Vector2(-660f, 52f);

        var send = CreateButton("SendButton", "发送", panel.transform, Primary, resources);
        SetBottomRight(send.GetComponent<RectTransform>(), 24f, 24f, new Vector2(128f, 52f));

        var move = CreateButton("MoveButton", "移动", panel.transform, Secondary, resources);
        SetBottomRight(move.GetComponent<RectTransform>(), 164f, 24f, new Vector2(128f, 52f));

        var ping = CreateButton("PingButton", "心跳", panel.transform, Secondary, resources);
        SetBottomRight(ping.GetComponent<RectTransform>(), 304f, 24f, new Vector2(128f, 52f));

        var back = CreateButton("BackToPetButton", "回到桌宠", panel.transform, Secondary, resources);
        SetBottomRight(back.GetComponent<RectTransform>(), 444f, 24f, new Vector2(156f, 52f));

        ApplyFont(panel, font);
        SetLayer(panel);
        PrefabUtility.SaveAsPrefabAsset(panel, ChatPath);
        Object.DestroyImmediate(panel);
        return AssetDatabase.LoadAssetAtPath<GameObject>(ChatPath);
    }

    private static GameObject BuildCharCreate(DefaultControls.Resources resources, Font font)
    {
        var panel = CreatePanel("CharCreatePanel", resources, Bg);

        // 底图沿用登录地图，叠一层暗化；原版 UINewCharName 的两个框体作为主视觉。
        var bgTex = AssetDatabase.LoadAssetAtPath<Texture2D>(CharCreateBgPath);
        if (bgTex != null)
        {
            var bg = CreateImage("Background", panel.transform, null, Color.white);
            Stretch(bg);
            var bgImg = bg.GetComponent<Image>();
            bgImg.sprite = Sprite.Create(bgTex, new Rect(0, 0, bgTex.width, bgTex.height), new Vector2(0.5f, 0.5f), 100f);
            bgImg.preserveAspect = false;
            bgImg.type = Image.Type.Simple;
        }
        var scrim = CreateImage("Scrim", panel.transform, resources.background, new Color(0f, 0f, 0f, 0.26f));
        Stretch(scrim);
        scrim.GetComponent<Image>().raycastTarget = false;

        var setFrameSprite = LoadUiSprite(NewCharUiDir + "/CharSetFrame.png");
        var nameFrameSprite = LoadUiSprite(NewCharUiDir + "/CharNameFrame.png");
        var rowSprites = new Sprite[7];
        for (int i = 0; i < rowSprites.Length; i++)
            rowSprites[i] = LoadUiSprite(NewCharUiDir + "/AvatarSel" + i + ".png");

        var setFrame = CreateImage("CharSetFrame", panel.transform, setFrameSprite ?? resources.background, Color.white);
        SetBox(setFrame, 0.03f, 0.28f, 0.33f, 0.94f);
        var setFrameImg = setFrame.GetComponent<Image>();
        setFrameImg.type = Image.Type.Simple;
        setFrameImg.raycastTarget = false;

        var nameFrame = CreateImage("CharNameFrame", panel.transform, nameFrameSprite ?? resources.background, Color.white);
        SetBox(nameFrame, 0.66f, 0.36f, 0.96f, 0.88f);
        var nameFrameImg = nameFrame.GetComponent<Image>();
        nameFrameImg.type = Image.Type.Simple;
        nameFrameImg.raycastTarget = false;

        // 角色预览窗：位于“角色设定”框的深色展示区内。
        var stage = CreateImage("Stage", panel.transform, resources.background, new Color(1f, 1f, 1f, 0f));
        SetBox(stage, 0.048f, 0.504f, 0.312f, 0.808f);
        stage.GetComponent<Image>().raycastTarget = false;

        var charRoot = new GameObject("CharacterRoot", typeof(RectTransform), typeof(MapleCharacterRenderer));
        charRoot.transform.SetParent(stage, false);
        var charRt = charRoot.GetComponent<RectTransform>();
        charRt.anchorMin = charRt.anchorMax = new Vector2(0.5f, 0f);
        charRt.pivot = new Vector2(0.5f, 0f);
        charRt.anchoredPosition = new Vector2(0f, 6f);
        charRt.sizeDelta = new Vector2(160f, 160f);
        charRt.localScale = new Vector3(1.4f, 1.4f, 1f);

        // 六个部位行复用原版 AvatarSel0..5（脸/发型/上衣/裤子/鞋子/武器）。
        var customizer = new GameObject("Customizer", typeof(RectTransform));
        customizer.transform.SetParent(panel.transform, false);
        var custRt = customizer.GetComponent<RectTransform>();
        SetBox(custRt, 0.051f, 0.313f, 0.309f, 0.498f);
        var layout = customizer.AddComponent<VerticalLayoutGroup>();
        layout.spacing = 2f;
        layout.padding = new RectOffset(0, 0, 0, 0);
        layout.childControlHeight = true;
        layout.childControlWidth = true;
        layout.childForceExpandHeight = true;
        layout.childForceExpandWidth = true;
        for (int i = 0; i < 6; i++)
        {
            var row = CreateImage("Row" + i, customizer.transform, rowSprites[i], Color.white);
            var rowImg = row.GetComponent<Image>();
            rowImg.type = Image.Type.Simple;
            rowImg.raycastTarget = false;
            var le = row.gameObject.AddComponent<LayoutElement>();
            le.preferredHeight = 24f;
            var prev = CreateButton("PrevButton", "<", row, Secondary, resources);
            SetBox(prev.GetComponent<RectTransform>(), 0.02f, 0.08f, 0.14f, 0.92f);
            var next = CreateButton("NextButton", ">", row, Secondary, resources);
            SetBox(next.GetComponent<RectTransform>(), 0.86f, 0.08f, 0.98f, 0.92f);
            var val = CreateLabel("ValueText", "", row, 15, new Color(0.34f, 0.16f, 0.06f, 1f), TextAnchor.MiddleRight, resources);
            SetBox(val.rectTransform, 0.18f, 0.05f, 0.84f, 0.95f);
        }

        // 性别行复用原版 AvatarSel6。
        var genderRt = CreateImage("GenderToggle", panel.transform, rowSprites[6] ?? resources.checkmark, Color.white);
        SetBox(genderRt, 0.054f, 0.821f, 0.132f, 0.881f);
        var genderImg = genderRt.GetComponent<Image>();
        genderImg.type = Image.Type.Simple;
        var gender = genderRt.gameObject.AddComponent<Toggle>();
        gender.targetGraphic = genderImg;
        var checkGo = new GameObject("Checkmark", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        checkGo.transform.SetParent(genderRt, false);
        var checkRt = checkGo.GetComponent<RectTransform>();
        SetBox(checkRt, 0.78f, 0.10f, 0.96f, 0.90f);
        var checkImg = checkGo.GetComponent<Image>();
        checkImg.sprite = resources.checkmark;
        checkImg.color = new Color(0.28f, 0.10f, 0.04f, 1f);
        checkImg.raycastTarget = false;
        gender.graphic = checkImg;

        // 命名区、按钮直接挂在 panel 下，保持 GameClient 的绑定路径不变。
        var nameCard = CreateImage("NameCard", panel.transform, resources.background, new Color(1f, 1f, 1f, 0f));
        SetBox(nameCard, 0.684f, 0.568f, 0.936f, 0.714f);
        nameCard.GetComponent<Image>().raycastTarget = false;
        var nameInput = CreateInput("NameInput", "", nameCard, false, resources);
        Stretch(nameInput.GetComponent<RectTransform>());
        nameInput.GetComponent<Image>().color = new Color(1f, 1f, 1f, 0.02f);
        nameInput.textComponent.color = new Color(0.28f, 0.12f, 0.05f, 1f);

        var yesNormal = LoadUiSprite(NewCharUiDir + "/BtYes_Normal.png");
        var yesHover = LoadUiSprite(NewCharUiDir + "/BtYes_Mouseover.png");
        var yesPressed = LoadUiSprite(NewCharUiDir + "/BtYes_Pressed.png");
        var yesDisabled = LoadUiSprite(NewCharUiDir + "/BtYes_Disabled.png");
        var noNormal = LoadUiSprite(NewCharUiDir + "/BtNo_Normal.png");
        var noHover = LoadUiSprite(NewCharUiDir + "/BtNo_Mouseover.png");
        var noPressed = LoadUiSprite(NewCharUiDir + "/BtNo_Pressed.png");
        var noDisabled = LoadUiSprite(NewCharUiDir + "/BtNo_Disabled.png");

        var confirm = CreateSpriteButton("ConfirmButton", panel.transform, yesNormal ?? resources.background, resources);
        SetBox(confirm.GetComponent<RectTransform>(), 0.684f, 0.381f, 0.804f, 0.506f);
        SetButtonSprites(confirm.GetComponent<Button>(), yesNormal, yesHover, yesPressed, yesDisabled);

        var cancel = CreateSpriteButton("CancelButton", panel.transform, noNormal ?? resources.background, resources);
        SetBox(cancel.GetComponent<RectTransform>(), 0.816f, 0.381f, 0.936f, 0.506f);
        SetButtonSprites(cancel.GetComponent<Button>(), noNormal, noHover, noPressed, noDisabled);

        var status = CreateLabel("StatusText", "", panel.transform, 18, TextMain, TextAnchor.MiddleLeft, resources);
        SetBox(status.rectTransform, 0.02f, 0.92f, 0.40f, 0.98f);
        var err = CreateLabel("ErrorText", "", panel.transform, 16, TextError, TextAnchor.MiddleCenter, resources);
        SetBox(err.rectTransform, 0.66f, 0.30f, 0.96f, 0.36f);

        ApplyFont(panel, font);
        SetLayer(panel);
        PrefabUtility.SaveAsPrefabAsset(panel, CharCreatePath);
        Object.DestroyImmediate(panel);
        return AssetDatabase.LoadAssetAtPath<GameObject>(CharCreatePath);
    }

    private static GameObject BuildRoot(GameObject loginPrefab, GameObject chatPrefab, GameObject charCreatePrefab)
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

        if (charCreatePrefab != null)
        {
            var charCreate = (GameObject)PrefabUtility.InstantiatePrefab(charCreatePrefab);
            charCreate.transform.SetParent(safeGo.transform, false);
            Stretch(charCreate.GetComponent<RectTransform>());
            charCreate.SetActive(false);
        }

        var pet = BuildPet();
        pet.transform.SetParent(safeGo.transform, false);
        Stretch(pet.GetComponent<RectTransform>());
        pet.SetActive(false);

        SetLayer(root);
        var saved = PrefabUtility.SaveAsPrefabAsset(root, RootPath);
        Object.DestroyImmediate(root);
        return saved;
    }

    /// <summary>桌宠面板：全屏透明底不接收射线，中间 PetImage 负责动画、点击和拖动。</summary>
    private static GameObject BuildPet()
    {
        var panel = new GameObject("PetPanel", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        var bg = panel.GetComponent<Image>();
        bg.color = new Color(0f, 0f, 0f, 0f);
        bg.raycastTarget = false;   // 空白区域点击穿透到桌面
        Stretch(panel.GetComponent<RectTransform>());

        // PetImage 同时挂 Button（单击/双击）和 PetDragHandler（拖动窗口）
        var pet = new GameObject("PetImage", typeof(RectTransform), typeof(CanvasRenderer),
            typeof(Image), typeof(Button), typeof(PetDragHandler));
        pet.transform.SetParent(panel.transform, false);
        var rt = pet.GetComponent<RectTransform>();
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = Vector2.zero;
        rt.sizeDelta = new Vector2(320f, 320f);

        var image = pet.GetComponent<Image>();
        image.color = Color.white;
        image.preserveAspect = true;
        image.raycastTarget = true;

        var button = pet.GetComponent<Button>();
        button.transition = Selectable.Transition.None;   // 别让点击染色盖住贴图

        return panel;
    }

    private static void WireScene(GameObject uiPrefab, Sprite[] idleFrames)
    {
        var scene = EditorSceneManager.OpenScene("Assets/Scenes/SampleScene.unity");
        var client = Object.FindObjectOfType<GameClient>();
        if (client == null)
        {
            var go = new GameObject("GameClient");
            client = go.AddComponent<SampleSceneClient>();
        }
        client.uiPrefab = uiPrefab;
        var serialized = new SerializedObject(client);
        var root = serialized.FindProperty("uiRoot");
        if (root.objectReferenceValue == null)
        {
            root.objectReferenceValue = PrefabUtility.InstantiatePrefab(uiPrefab, scene);
            serialized.ApplyModifiedPropertiesWithoutUndo();
        }
        client.idleFrames = idleFrames;
        client.idleFps = 8f;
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

    /// <summary>无文字按钮：LOL 原版的确定/取消文字已经烘在贴图里。</summary>
    private static GameObject CreateSpriteButton(string name, Transform parent, Sprite sprite, DefaultControls.Resources resources)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Button));
        go.transform.SetParent(parent, false);
        var img = go.GetComponent<Image>();
        img.sprite = sprite;
        img.type = Image.Type.Simple;
        img.color = Color.white;
        img.raycastTarget = true;
        var btn = go.GetComponent<Button>();
        btn.targetGraphic = img;
        btn.transition = Selectable.Transition.SpriteSwap;
        return go;
    }

    private static void SetButtonSprites(Button button, Sprite normal, Sprite hover, Sprite pressed, Sprite disabled)
    {
        if (button == null) return;
        button.spriteState = new SpriteState
        {
            highlightedSprite = hover,
            pressedSprite = pressed,
            selectedSprite = hover,
            disabledSprite = disabled
        };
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
