using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// LLGame/Paper Doll Tool：纸娃娃调试工具。
/// - 13 个槽位（脸/发型/上衣/裤/鞋/武器/帽/披风/手套/盾/长袍/饰品/戒指）下拉换装
/// - 动作下拉（读取 actions.json 的全部动作）+ 帧滑条 + 播放/暂停
/// - 左右朝向切换
/// 依赖场景里（或选中对象上）的 MapleCharacterRenderer。
/// </summary>
public class PaperDollToolWindow : EditorWindow
{
    private static readonly string[] SlotFolders =
    {
        "Face", "Hair", "Coat", "Pants", "Shoes", "Weapon",
        "Cap", "Cape", "Glove", "Shield", "Longcoat", "Accessory", "Ring"
    };
    private static readonly string[] SlotLabels =
    {
        "脸型", "发型", "上衣", "裤子", "鞋子", "武器",
        "帽子", "披风", "手套", "盾牌", "长袍", "饰品", "戒指"
    };

    private readonly MapleCharacterLook look = new MapleCharacterLook();
    private readonly List<string> actions = new List<string>();
    private readonly List<int> skillIds = new List<int>();
    private string skillFilter = "";
    private int skillIndex;
    private string lastSkillInfo = "";

    private MapleCharacterRenderer renderer;
    private int actionIndex;
    private int frame;
    private bool playing;
    private bool facingRight = true;
    private double timer;

    [MenuItem("LLGame/Paper Doll Tool")]
    public static void Open()
    {
        var win = GetWindow<PaperDollToolWindow>("纸娃娃工具");
        win.minSize = new Vector2(360f, 520f);
        win.Show();
    }

    private void OnEnable()
    {
        ReloadActions();
        ReloadSkills();
        FindRenderer();
        EditorApplication.update += Tick;
    }

    private void OnDisable()
    {
        EditorApplication.update -= Tick;
    }

    private void ReloadActions()
    {
        actions.Clear();
        var book = CharacterActionBook.Instance;
        if (book != null)
            actions.AddRange(book.ActionNames);
        actions.Sort();
        if (actions.Count > 0 && string.IsNullOrEmpty(CurrentAction))
            actionIndex = Mathf.Max(0, actions.IndexOf("stand1"));
    }

    private string CurrentAction =>
        actionIndex >= 0 && actionIndex < actions.Count ? actions[actionIndex] : null;

    private CharacterActionBook Book => CharacterActionBook.Instance;

    private int FrameCount
    {
        get
        {
            var a = CurrentAction;
            return a == null || Book == null ? 0 : Book.FrameCount(a);
        }
    }

    private void FindRenderer()
    {
        if (renderer != null) return;
        renderer = FindFirstObjectByType<MapleCharacterRenderer>();
    }

    /// <summary>没有现成预览场景时，直接在当前场景里搭一个纸娃娃根节点。</summary>
    private void CreateCharacterInActiveScene()
    {
        var canvas = FindFirstObjectByType<Canvas>();
        if (canvas == null)
        {
            var canvasGo = new GameObject("Canvas", typeof(RectTransform), typeof(Canvas),
                typeof(CanvasScaler), typeof(GraphicRaycaster));
            Undo.RegisterCreatedObjectUndo(canvasGo, "Create Paper Doll Canvas");
            canvas = canvasGo.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            var scaler = canvasGo.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1280f, 720f);
            scaler.matchWidthOrHeight = 0.5f;
        }

        var go = new GameObject("CharacterRoot", typeof(RectTransform), typeof(MapleCharacterRenderer));
        Undo.RegisterCreatedObjectUndo(go, "Create Paper Doll Character");
        go.transform.SetParent(canvas.transform, false);
        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = Vector2.zero;
        rt.sizeDelta = new Vector2(160f, 160f);
        rt.localScale = new Vector3(4f, 4f, 1f);
        renderer = go.GetComponent<MapleCharacterRenderer>();
        Selection.activeGameObject = go;
        Apply();
    }

    private void OnSelectionChange()
    {
        var go = Selection.activeGameObject;
        if (go != null)
        {
            var r = go.GetComponentInParent<MapleCharacterRenderer>();
            if (r != null) renderer = r;
        }
        Repaint();
    }

    private void Tick()
    {
        if (!playing || renderer == null || Book == null) return;
        var action = CurrentAction;
        if (action == null || FrameCount <= 0) return;

        double now = EditorApplication.timeSinceStartup;
        float delay = Mathf.Max(0.01f, Book.Delay(action, frame));
        timer += now - lastTime;
        lastTime = now;
        int guard = 0;
        while (timer >= delay && guard++ < 10)
        {
            timer -= delay;
            frame++;
            if (frame >= FrameCount) frame = 0;
            renderer.Apply(look, action, frame);
            delay = Mathf.Max(0.01f, Book.Delay(action, frame));
        }
        Repaint();
    }

    private double lastTime;

    private void OnGUI()
    {
        EditorGUILayout.Space(4);
        if (renderer == null) FindRenderer();
        using (new EditorGUILayout.HorizontalScope())
        {
            renderer = (MapleCharacterRenderer)EditorGUILayout.ObjectField(
                "渲染器", renderer, typeof(MapleCharacterRenderer), true);
            if (GUILayout.Button("从场景查找", GUILayout.Width(90)))
                renderer = FindFirstObjectByType<MapleCharacterRenderer>();
        }
        if (renderer == null)
        {
            EditorGUILayout.HelpBox("当前打开的场景里没有 MapleCharacterRenderer。可以打开预览场景，或直接在下方创建。", MessageType.Info);
            if (GUILayout.Button("在当前场景创建角色"))
                CreateCharacterInActiveScene();
        }
        if (GUILayout.Button("打开预览场景"))
        {
            PaperDollPreviewScene.Open();
            FindRenderer();
        }
        EditorGUILayout.Space(6);

        EditorGUILayout.LabelField("装备", EditorStyles.boldLabel);
        for (int slot = 0; slot < SlotFolders.Length; slot++)
            DrawSlot(slot);

        EditorGUILayout.Space(6);
        EditorGUILayout.LabelField("动作", EditorStyles.boldLabel);
        if (actions.Count == 0)
        {
            EditorGUILayout.HelpBox("没有动作数据（Resources/MSC/Character/actions.json 缺失？）", MessageType.Warning);
        }
        else
        {
            int newIndex = EditorGUILayout.Popup("动作", actionIndex, actions.ToArray());
            if (newIndex != actionIndex)
            {
                actionIndex = newIndex;
                frame = 0;
                timer = 0;
                Apply();
            }
            int maxFrame = Mathf.Max(1, FrameCount);
            int newFrame = EditorGUILayout.IntSlider("帧", frame, 0, maxFrame - 1);
            if (newFrame != frame)
            {
                frame = newFrame;
                Apply();
            }
        }

        using (new EditorGUILayout.HorizontalScope())
        {
            if (GUILayout.Button("◀ 上一帧")) { frame = Mathf.Max(0, frame - 1); Apply(); }
            if (GUILayout.Button(playing ? "⏸ 暂停" : "▶ 播放"))
            {
                playing = !playing;
                timer = 0;
                lastTime = EditorApplication.timeSinceStartup;
            }
            if (GUILayout.Button("下一帧 ▶")) { frame = Mathf.Min(Mathf.Max(0, FrameCount - 1), frame + 1); Apply(); }
        }

        EditorGUILayout.Space(4);
        bool newFacing = EditorGUILayout.Toggle("朝右", facingRight);
        if (newFacing != facingRight)
        {
            facingRight = newFacing;
            if (renderer != null) renderer.SetFacing(facingRight);
        }

        EditorGUILayout.Space(6);
        DrawSkillSection();

        EditorGUILayout.Space(6);
        using (new EditorGUILayout.HorizontalScope())
        {
            if (GUILayout.Button("应用")) Apply();
            if (GUILayout.Button("清空装备"))
            {
                for (int s = 0; s < SlotFolders.Length; s++) look.SetSlot(s, 0);
                Apply();
            }
        }
    }

    private readonly Dictionary<int, int[]> _options = new Dictionary<int, int[]>();
    private readonly Dictionary<int, string[]> _optionLabels = new Dictionary<int, string[]>();

    private void LoadOptions(int slot)
    {
        if (_options.ContainsKey(slot)) return;
        var ids = new List<int>();
        string folder = SlotFolders[slot];
        string dir = Path.Combine(Application.dataPath, "Resources/MSC/Character", folder);
        if (Directory.Exists(dir))
        {
            foreach (var file in Directory.GetFiles(dir, "*.png"))
            {
                if (int.TryParse(Path.GetFileNameWithoutExtension(file), out int id))
                    ids.Add(id);
            }
        }
        ids.Sort();
        var idArr = new int[ids.Count + 1];
        var labelArr = new string[ids.Count + 1];
        idArr[0] = 0;
        labelArr[0] = "无";
        for (int i = 0; i < ids.Count; i++)
        {
            idArr[i + 1] = ids[i];
            labelArr[i + 1] = ids[i].ToString("D8");
        }
        _options[slot] = idArr;
        _optionLabels[slot] = labelArr;
    }

    private void DrawSlot(int slot)
    {
        LoadOptions(slot);
        var ids = _options[slot];
        var labels = _optionLabels[slot];
        int current = look.GetSlot(slot);
        int index = System.Array.IndexOf(ids, current);
        if (index < 0) index = 0;
        int newIndex = EditorGUILayout.Popup(SlotLabels[slot], index, labels);
        if (newIndex != index)
        {
            look.SetSlot(slot, ids[newIndex]);
            Apply();
        }
    }

    private void Apply()
    {
        FindRenderer();
        if (renderer == null) return;
        string action = CurrentAction ?? "stand1";
        renderer.SetFacing(facingRight);
        renderer.Apply(look, action, frame);
    }

    // ------------------------------------------------------------------
    // 技能区：技能名/描述来自原游戏 String.wz（SkillCatalog.json）。
    // 动作映射是启发式（原版每个技能的 action 在 Skill.wz 里，尚未解析）。
    // ------------------------------------------------------------------
    private void ReloadSkills()
    {
        skillIds.Clear();
        var cat = SkillCatalog.Instance;
        if (cat == null) return;
        string filter = (skillFilter ?? "").Trim();
        foreach (int id in cat.AllIds)
        {
            var info = cat.Get(id);
            string name = info != null ? info.name : "";
            if (filter.Length == 0 || name.Contains(filter) || id.ToString().Contains(filter))
                skillIds.Add(id);
        }
        skillIds.Sort();
        if (skillIndex >= skillIds.Count) skillIndex = 0;
    }

    private void DrawSkillSection()
    {
        EditorGUILayout.LabelField("技能", EditorStyles.boldLabel);
        string newFilter = EditorGUILayout.TextField("搜索", skillFilter);
        if (newFilter != skillFilter)
        {
            skillFilter = newFilter;
            skillIndex = 0;
            ReloadSkills();
        }
        if (skillIds.Count == 0)
        {
            EditorGUILayout.HelpBox("没有技能数据（Resources/MSC/SkillCatalog.json 缺失？）", MessageType.Warning);
            return;
        }

        var cat = SkillCatalog.Instance;
        var labels = new string[skillIds.Count];
        for (int i = 0; i < skillIds.Count; i++)
        {
            var info = cat.Get(skillIds[i]);
            labels[i] = skillIds[i] + " " + (info != null ? info.name : "");
        }
        skillIndex = EditorGUILayout.Popup("技能", skillIndex, labels);
        int selected = skillIds[skillIndex];
        var sel = cat.Get(selected);
        if (sel != null && !string.IsNullOrEmpty(sel.help))
        {
            string help = sel.help.Replace("\\n", "\n").Replace("#", "");
            EditorGUILayout.HelpBox(help, MessageType.None);
        }

        using (new EditorGUILayout.HorizontalScope())
        {
            if (GUILayout.Button("释放技能（播放动作）"))
                CastSkill(selected);
            if (GUILayout.Button("随机技能"))
            {
                skillIndex = Random.Range(0, skillIds.Count);
                CastSkill(skillIds[skillIndex]);
            }
        }
        if (!string.IsNullOrEmpty(lastSkillInfo))
            EditorGUILayout.LabelField(lastSkillInfo, EditorStyles.miniLabel);
    }

    /// <summary>按技能名猜一个纸娃娃动作（真实动作数据待 Skill.wz 解析后可替换）。</summary>
    private void CastSkill(int skillId)
    {
        var cat = SkillCatalog.Instance;
        var info = cat.Get(skillId);
        string action = SkillActions.ActionForSkill(skillId);
        lastSkillInfo = $"技能 {skillId} {info?.name} → 动作 {action}";
        int idx = actions.IndexOf(action);
        if (idx >= 0)
        {
            actionIndex = idx;
            frame = 0;
            timer = 0;
            playing = true;
            lastTime = EditorApplication.timeSinceStartup;
            Apply();
        }
        Repaint();
    }
}
