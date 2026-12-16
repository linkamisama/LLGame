using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

// 登录与创角共用 800×600 的逻辑视口，宽屏向两边展示更多原始地图。
public partial class GameClient
{
    private const string LoginArt = "MSC/UI/Login/";
    private const string NewCharArt = "MSC/UI/NewChar/";
    private const string RememberKey = "LLClient.Login.Remember";
    private bool RememberLogin => PlayerPrefs.GetInt(RememberKey, 1) != 0;
    private RectTransform titleScene, createScene, nameBoard, settingsBoard;
    private RawImage titleLogo, driftingCloud;
    private Texture2D logoOpen, logoBlink, loginAtlas;
    private Text genderValue, jobValue;
    private Dictionary<string, object> creationNames;
    private bool choosingAppearance;
    private readonly Dictionary<Rect, Sprite> authSprites = new Dictionary<Rect, Sprite>();

    private static RectTransform Place(Transform node, float x, float y, float w, float h)
    {
        var rt = (RectTransform)node;
        rt.anchorMin = rt.anchorMax = rt.pivot = Vector2.up;
        rt.anchoredPosition = new Vector2(x, -y);
        rt.sizeDelta = new Vector2(w, h);
        rt.localScale = Vector3.one;
        return rt;
    }

    private static RectTransform AuthRoot(GameObject panel)
    {
        var root = (RectTransform)panel.transform;
        root.anchorMin = root.anchorMax = root.pivot = Vector2.one * 0.5f;
        root.anchoredPosition = Vector2.zero;
        root.sizeDelta = new Vector2(800, 600);
        panel.GetComponent<Image>().enabled = false;
        // 底层拦截鼠标，所有装饰图层都不参与射线检测。
        var matte = MapCashShop.Box(root, "Backdrop", -4000, -4000, 8800, 8600, new Color32(23, 36, 38, 255));
        matte.SetAsFirstSibling();
        return root;
    }

    private static RawImage Art(Transform root, string name, float x, float y, float width = 0, float height = 0)
    {
        var texture = Resources.Load<Texture2D>(LoginArt + name);
        var image = MapCashShop.Rect(root, name, x, y, width > 0 ? width : texture.width,
            height > 0 ? height : texture.height).gameObject.AddComponent<RawImage>();
        image.texture = texture;
        image.raycastTarget = false;
        return image;
    }

    private Sprite AtlasSprite(int x, int y, int width, int height)
    {
        var rect = new Rect(x, y, width, height);
        if (!authSprites.TryGetValue(rect, out var sprite))
        {
            sprite = Sprite.Create(loginAtlas, rect, Vector2.one * 0.5f, 100f, 0, SpriteMeshType.FullRect);
            sprite.hideFlags = HideFlags.DontSave;
            authSprites.Add(rect, sprite);
        }
        return sprite;
    }

    private static void SkinButton(Button button, Sprite normal, Sprite hover, Sprite pressed, Sprite disabled)
    {
        foreach (var label in button.GetComponentsInChildren<Text>(true)) label.enabled = false;
        var image = button.GetComponent<Image>();
        image.sprite = normal;
        image.type = Image.Type.Simple;
        image.color = Color.white;
        image.raycastTarget = true;
        button.targetGraphic = image;
        button.transition = Selectable.Transition.SpriteSwap;
        button.spriteState = new SpriteState { highlightedSprite = hover, pressedSprite = pressed,
            selectedSprite = normal, disabledSprite = disabled };
        button.navigation = new Navigation { mode = Navigation.Mode.None };
    }

    private Button LoginButton(string key, int x, int y, int w, int h,
        int nx, int ny, int hx, int hy, int px, int py, int dx, int dy, UnityEngine.Events.UnityAction action = null)
    {
        var child = titleScene.Find(key);
        if (child == null)
        {
            child = MapCashShop.Box(titleScene, key, x, y, w, h, Color.white);
            child.gameObject.AddComponent<Button>();
        }
        Place(child, x, y, w, h).SetAsLastSibling();
        var b = child.GetComponent<Button>();
        SkinButton(b, AtlasSprite(nx, ny, w, h), AtlasSprite(hx, hy, w, h),
            AtlasSprite(px, py, w, h), AtlasSprite(dx, dy, w, h));
        if (action != null) b.onClick.AddListener(action);
        return b;
    }

    private static void Field(InputField input, int x, int y, int w, int h, string placeholder)
    {
        Place(input.transform, x, y, w, h).SetAsLastSibling();
        var image = input.GetComponent<Image>();
        image.sprite = null;
        image.color = new Color(1, 1, 1, 0.005f);
        image.raycastTarget = true;
        input.transition = Selectable.Transition.None;
        input.targetGraphic = image;
        input.lineType = InputField.LineType.SingleLine;
        input.customCaretColor = true;
        input.caretColor = Color.white;
        input.selectionColor = new Color(0.1f, 0.35f, 0.8f, 0.8f);
        input.interactable = true;
        void Style(Text text, Color color)
        {
            if (text == null) return;
            Place(text.transform, 3, 0, w - 6, h);
            text.fontSize = 14;
            text.resizeTextForBestFit = false;
            text.fontStyle = FontStyle.Normal;
            text.alignment = TextAnchor.MiddleLeft;
            text.supportRichText = false;
            text.color = color;
            text.raycastTarget = false;
        }
        Style(input.textComponent, Color.white);
        if (input.placeholder is Text tip)
        {
            Style(tip, new Color(1, 0.9f, 0.7f, 0.8f));
            tip.text = placeholder;
        }
    }

    private static void Caption(Text t, int x, int y, int w, int h, int size, Color color)
    {
        Place(t.transform, x, y, w, h).SetAsLastSibling();
        t.color = color;
        t.raycastTarget = false;
        t.alignment = TextAnchor.MiddleCenter;
        t.fontSize = size;
        t.resizeTextForBestFit = true;
        t.resizeTextMinSize = 9;
        t.resizeTextMaxSize = size;
        t.supportRichText = false;
    }

    private static void Feedback(Text status, Text error)
    {
        Caption(status, 88, 546, 624, 22, 14, Color.white);
        Caption(error, 35, 569, 730, 26, 15, new Color32(255, 224, 138, 255));
        foreach (var label in new[] {status, error})
        {
            var outline = label.GetComponent<Outline>() ?? label.gameObject.AddComponent<Outline>();
            outline.effectColor = new Color(0.12f, 0.05f, 0.01f, 0.94f);
            outline.effectDistance = new Vector2(1, -1);
        }
    }

    private void BuildAccountScreens()
    {
        loginAtlas = Resources.Load<Texture2D>("MSC/UI/UILogin_CN");
        if (loginAtlas == null || Resources.Load<Texture2D>(LoginArt + "Forest") == null) return;
        titleScene = AuthRoot(loginPanel);
        titleScene.Find("Card").gameObject.SetActive(false);
        titleScene.Find("Title").gameObject.SetActive(false);
        Art(titleScene, "Forest", -283, -84);
        titleLogo = Art(titleScene, "Logo", 372, 4);
        logoOpen = (Texture2D)titleLogo.texture;
        logoBlink = Resources.Load<Texture2D>(LoginArt + "LogoBlink");
        const int x = 360, y = 308;
        var board = Art(titleScene, "Sign", x, y).rectTransform;
        // 地图木牌上为韩文，取同一块木纹作底，叠放中文字段名。
        for (int i = 0; i < 2; i++)
        {
            var patch = Art(board, "Sign", 61, 21 + 30*i, 52, 26);
            patch.uvRect = new Rect(272f/368, (189f-30*i)/236, 52f/368, 26f/236);
            MapChat.Label(board, i == 0 ? "账号" : "密码", userInput.textComponent.font,
                60, 20 + i*30, 54, 28, 14, Color.white).gameObject.AddComponent<Shadow>();
        }
        Field(userInput, x+116, y+23, 146, 24, "");
        Field(passInput, x+116, y+52, 146, 24, "");
        passInput.contentType = InputField.ContentType.Password;
        LoginButton("LoginButton", x+265,y+26,95,45, 232,774,105,867,723,457,330,773);
        LoginButton("RegisterButton", x+68,y+136,92,44, 724,506,596,547,462,693,0,914);
        LoginButton("Home", x+166,y+136,93,43, 692,553,429,774,556,647,328,822,
            () => Application.OpenURL("https://github.com/linkamisama/LLGame"));
        LoginButton("Quit", x+267,y+135,84,43, 558,694,612,599,555,740,820,507, Application.Quit);
        var save = LoginButton("Remember", x+119,y+92,51,23, 219,1270,0,1568,592,1021,193,1327);
        var check = MapCashShop.Box(titleScene, "Check", x+103,y+92,15,23, Color.white).GetComponent<Image>();
        void DrawCheck() => check.sprite = RememberLogin ? AtlasSprite(861,228,15,23) : AtlasSprite(279,1184,15,23);
        DrawCheck();
        save.onClick.AddListener(() =>
        {
            PlayerPrefs.SetInt(RememberKey, RememberLogin ? 0 : 1);
            PlayerPrefs.Save();
            DrawCheck();
            loginErrorText.text = RememberLogin ? "登录成功后自动记住此账号" : "已关闭自动保存与填充，不删除已有记录";
        });
        var toggle = check.gameObject.AddComponent<Button>();
        toggle.targetGraphic = check;
        check.raycastTarget = true;
        toggle.onClick.AddListener(save.onClick.Invoke);
        LoginButton("ChangePassword", x+204,y+92,59,23, 157,1246,186,373,0,1514,137,1300,
            () => loginErrorText.text = "当前服务器暂未开放密码修改");
        LoginButton("Recover", x+283,y+92,56,23, 0,1541,459,1094,79,1353,79,1326,
            () => loginErrorText.text = "找回密码请联系服务器管理员");
        Feedback(loginStatusText, loginErrorText);
        if (charCreatePanel != null) BuildCreationScene();
        FitAccountScene();
    }

    private void BuildCreationScene()
    {
        createScene = AuthRoot(charCreatePanel);
        foreach (string key in new[] { "Background", "Scrim" })
            createScene.Find(key)?.gameObject.SetActive(false);
        var names = Resources.Load<TextAsset>(LoginArt + "Names");
        if (names != null) creationNames = MiniJson.Parse(names.text) as Dictionary<string, object>;
        Art(createScene, "Sky", -283, -84, 1366, 768);
        Art(createScene, "CloudWide", 200, 26);
        Art(createScene, "CloudThin", 743, 225);
        driftingCloud = Art(createScene, "Cloud", 522, 403);
        Art(createScene, "Canopy", -283, -220);
        Art(createScene, "House", -283, 273);
        Art(createScene, "Platform", -283, 442);
        Art(createScene, "Trunk", -283, 550);
        Art(createScene, "Classic", 12, 405, 198, 137);
        var stage = Place(createScene.Find("Stage"), 423, 447, 0, 0);
        stage.SetAsLastSibling();
        var actor = Place(stage.Find("CharacterRoot"), 0, 0, 0, 0);
        actor.pivot = Vector2.one * 0.5f;
        charPreviewRenderer.SetFacing(false);

        nameBoard = Place(createScene.Find("CharNameFrame"), 500, 207, 201, 224);
        settingsBoard = Place(createScene.Find("CharSetFrame"), 500, 254, 201, 294);
        void SetBoard(RectTransform board, string sprite)
        {
            board.SetAsLastSibling();
            var image = board.GetComponent<Image>();
            image.sprite = Resources.Load<Sprite>(NewCharArt + sprite);
            image.type = Image.Type.Simple;
            image.color = Color.white;
            image.raycastTarget = false;
        }
        SetBoard(nameBoard, "CharNameFrame");
        SetBoard(settingsBoard, "CharSetFrame");
        var hanger = MapCashShop.Rect(settingsBoard, "Hanger", 0, -47, 201, 51).gameObject.AddComponent<RawImage>();
        hanger.texture = Resources.Load<Texture2D>(NewCharArt + "CharNameFrame");
        hanger.uvRect = new Rect(0, 173f/224, 1, 51f/224);
        hanger.raycastTarget = false;
        hanger.transform.SetAsFirstSibling();
        var card = Place(createScene.Find("NameCard"), 500, 207, 201, 224);
        card.SetAsLastSibling();
        Field(charNameInput, 29, 104, 146, 23, "输入角色名称");
        charNameInput.characterLimit = 12;
        var rows = Place(createScene.Find("Customizer"), 521, 305, 160, 136);
        rows.SetAsLastSibling();
        var layout = rows.GetComponent<LayoutGroup>();
        if (layout != null) layout.enabled = false;
        var ink = new Color32(103, 49, 20, 255);
        for (int i = 0; i < 6; i++)
        {
            var row = Place(rows.Find("Row" + i), 0, 17*i, 160, 17);
            SetBoard(row, "AvatarSel" + i);
            Arrow(row.Find("PrevButton"), false);
            Arrow(row.Find("NextButton"), true);
            Caption(charSlotValueTexts[i], 47, 0, 98, 17, 12, ink);
        }
        var gender = Place(charFemaleToggle.transform, 521, 407, 160, 17);
        gender.SetAsLastSibling();
        SetBoard(gender, "AvatarSel6");
        if (charFemaleToggle.graphic != null) charFemaleToggle.graphic.gameObject.SetActive(false);
        charFemaleToggle.transition = Selectable.Transition.None;
        charFemaleToggle.targetGraphic.raycastTarget = true;
        genderValue = MapChat.Label(gender, "", charNameInput.textComponent.font, 47, 0, 98, 17, 12, ink);
        for (int i = 0; i < 2; ++i)
        {
            var b = MapCashShop.Box(gender, "Switch", 0, 0, 15, 16, Color.white);
            b.gameObject.AddComponent<Button>().onClick.AddListener(() => charFemaleToggle.isOn = !charFemaleToggle.isOn);
            Arrow(b, i == 1);
        }
        var jobRow = MapCashShop.Box(rows, "FirstJob", 0, 119, 160, 17, new Color32(255, 244, 207, 255));
        MapChat.Label(jobRow, "职业", charNameInput.textComponent.font, 0, 0, 30, 17, 12, ink);
        jobValue = MapChat.Label(jobRow, "", charNameInput.textComponent.font, 47, 0, 98, 17, 12, ink);
        for (int i = 0; i < 2; ++i)
        {
            int step = i == 0 ? -1 : 1;
            var arrow = MapCashShop.Box(jobRow, "ChangeJob", 0, 0, 15, 16, Color.white);
            arrow.gameObject.AddComponent<Button>().onClick.AddListener(() => ChooseFirstJob(step));
            Arrow(arrow, i == 1);
        }
        foreach (bool yes in new[] {true, false})
        {
            var b = createScene.Find(yes ? "ConfirmButton" : "CancelButton").GetComponent<Button>();
            b.transform.SetAsLastSibling();
            string path = NewCharArt + (yes ? "BtYes_" : "BtNo_");
            Sprite State(string s) => Resources.Load<Sprite>(path + s);
            SkinButton(b, State("Normal"), State("Mouseover"), State("Pressed"), State("Disabled"));
        }
        Feedback(charCreateStatusText, charCreateErrorText);
        charNameInput.onSubmit.AddListener(_ => { if (!IsUpdatePanelOpen() && !choosingAppearance) OnCharCreateConfirm(); });
    }

    private void Arrow(Transform arrow, bool right)
    {
        Place(arrow, right ? 145 : 31, 0, 15, 16);
        var b = arrow.GetComponent<Button>();
        Sprite A(int x, int y) => AtlasSprite(x, y, 15, 16);
        if (right) SkinButton(b, A(298,1193), A(430,1149), A(379,556), A(186,400));
        else SkinButton(b, A(158,1355), A(317,1193), A(104,1434), A(164,1026));
    }

    private void SetAppearanceStep(bool appearance)
    {
        choosingAppearance = appearance;
        if (createScene == null) return;
        nameBoard.gameObject.SetActive(!appearance);
        createScene.Find("NameCard").gameObject.SetActive(!appearance);
        settingsBoard.gameObject.SetActive(appearance);
        createScene.Find("Customizer").gameObject.SetActive(appearance);
        charFemaleToggle.gameObject.SetActive(appearance);
        int y = appearance ? 501 : 385;
        Place(createScene.Find("ConfirmButton"), 520, y, 81, 41);
        Place(createScene.Find("CancelButton"), 602, y, 81, 41);
        RefreshCharCreateUi();
        if (!appearance && charCreatePanel.activeInHierarchy) charNameInput.ActivateInputField();
    }

    private string AppearanceName(int slot)
    {
        int id = charDraftLook.GetSlot(slot);
        if (creationNames != null && creationNames.TryGetValue(id.ToString(), out var name)) return (string)name;
        return ItemCatalog.NameOf(id) ?? (MakeCharCatalog.SlotLabels[slot] + " " + (charSlotIndices[slot] + 1));
    }

    private void FitAccountScene()
    {
        if (titleScene == null || safeRoot == null || loggedIn) return;
        var active = titleScene.gameObject.activeSelf ? titleScene : createScene;
        if (active == null || !active.gameObject.activeSelf) return;
        var size = safeRoot.rect.size;
        float scale = Mathf.Min(size.x / 800f, size.y / 600f);
        if (scale > 0 && !Mathf.Approximately(active.localScale.x, scale))
            active.localScale = new Vector3(scale, scale, 1);
        if (active == titleScene)
        {
            titleLogo.texture = Time.unscaledTime % 4.5f < 0.14f ? logoBlink : logoOpen;
            if (!IsUpdatePanelOpen() && Input.GetKeyDown(KeyCode.Tab))
            {
                var next = userInput.isFocused ? passInput : userInput;
                next.Select();
                next.ActivateInputField();
            }
        }
        else driftingCloud.rectTransform.anchoredPosition = new Vector2(522 + 45 * Mathf.Sin(Time.unscaledTime * 0.1f), -403);
    }
}
