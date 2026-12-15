using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 技能展示器（运行时 UI）：
/// - 左侧：技能搜索框 + 可滚动技能列表（数据来自原游戏 String.wz 的 SkillCatalog）
/// - 右侧：纸娃娃角色预览，选中技能后按映射动作播放，并显示技能说明
/// 一次点击播放一整套：动作只播一遍（多 action 技能按武器挑一套 / 多段连击按段播），
/// 施法特效、弹道、命中与怪物受击由 SkillEffectPlayer 串行驱动。
/// 挂到场景里任意 GameObject 上即可（自动创建 Canvas）。
/// </summary>
[DisallowMultipleComponent]
public class SkillShowcase : MonoBehaviour
{
    private const int MaxListEntries = 400;

    private MapleCharacterRenderer renderer;
    private MapleCharacterAnimator animator;
    private SkillEffectPlayer effectPlayer;
    private MobRenderer mobRenderer;
    private MapleCharacterLook look;

    private readonly List<int> filtered = new List<int>();
    private int selectedId = -1;
    private string filter = "";

    private Font font;
    private InputField searchField;
    private InputField levelField;
    private Text jobFilterLabel;
    private GameObject jobFilterPopup;
    private RectTransform listContent;
    private Text detailText;
    private Text selectedTitle;
    private RectTransform canvasRoot;
    private JobCatalog.Group selectedGroup = JobCatalog.Group.All;

    private void Start()
    {
        font = LoadFont();
        look = new MapleCharacterLook();
        look.SetDefault(false);
        EnsureCamera();
        EnsureEventSystem();
        BuildUI();
        BuildCharacter();
        RebuildList();
        if (filtered.Count > 0) SelectSkill(filtered[0]);
    }

    /// <summary>场景里没有相机时补一个（Game 视图需要，Overlay Canvas 也依赖它截图）。</summary>
    private static void EnsureCamera()
    {
        if (FindFirstObjectByType<Camera>() != null) return;
        var go = new GameObject("Main Camera", typeof(Camera), typeof(AudioListener));
        go.tag = "MainCamera";
        var cam = go.GetComponent<Camera>();
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = new Color(0.10f, 0.11f, 0.14f, 1f);
        cam.orthographic = true;
        cam.orthographicSize = 5f;
    }

    /// <summary>与 GameClient.EnsureEventSystem 相同：没有 EventSystem 时补一个。</summary>
    private static void EnsureEventSystem()
    {
        if (FindFirstObjectByType<UnityEngine.EventSystems.EventSystem>() != null) return;
        var go = new GameObject("EventSystem");
        go.AddComponent<UnityEngine.EventSystems.EventSystem>();
#if ENABLE_INPUT_SYSTEM && PACKAGE_INPUTSYSTEM
        go.AddComponent<UnityEngine.InputSystem.UI.InputSystemUIInputModule>();
#else
        go.AddComponent<UnityEngine.EventSystems.StandaloneInputModule>();
#endif
    }

    private static Font LoadFont()
    {
        Font f = null;
        try { f = Font.CreateDynamicFontFromOSFont(new[] { "Microsoft YaHei", "SimHei", "Arial" }, 16); } catch { }
        if (f == null) f = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        if (f == null) f = Resources.GetBuiltinResource<Font>("Arial.ttf");
        return f;
    }

    // ------------------------------------------------------------------
    // 角色
    // ------------------------------------------------------------------
    private void BuildCharacter()
    {
        // 纸娃娃的每个部位都是 uGUI Image，必须挂在 Canvas 下才会渲染。
        var go = new GameObject("ShowcaseCharacter", typeof(RectTransform), typeof(MapleCharacterRenderer));
        go.transform.SetParent(canvasRoot, false);
        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.pivot = new Vector2(0.5f, 0.5f);
        // 取景：终极剑(11101002) 的施法特效在 WZ 里最高约 169px（角色本身只有 64px 高），
        // 按 3.2 倍缩放会高出画面 300+px 被裁掉。这里整体缩小并下移，保证整段特效可见，
        // 角色与特效仍是同一缩放（1:1 还原原版比例），只是“镜头”拉远了一点。
        // 节点原点 = 角色 WZ origin（脚下），y=-165 与怪物脚底同一条地面线。
        rt.anchoredPosition = new Vector2(200f, -165f);
        rt.sizeDelta = new Vector2(160f, 160f);
        rt.localScale = new Vector3(2.4f, 2.4f, 1f);
        renderer = go.GetComponent<MapleCharacterRenderer>();
        animator = go.AddComponent<MapleCharacterAnimator>();
        animator.Configure(look);
        effectPlayer = go.AddComponent<SkillEffectPlayer>();
        // 节点原点就是角色 WZ origin（脚下），施法特效/弹道直接放本地零点，不叠加偏移。
        effectPlayer.anchorOffset = Vector2.zero;
        effectPlayer.scale = 1f;

        // 完整还原：角色右侧放置怪物作为命中目标，ball 从角色飞向它、hit 在其身上播放。
        BuildTargetMob();
    }

    /// <summary>在角色左侧创建怪物（默认蘑菇怪 0100100），作为飞行道具/命中目标。</summary>
    private void BuildTargetMob()
    {
        var go = new GameObject("ShowcaseTargetMob", typeof(RectTransform), typeof(MobRenderer));
        go.transform.SetParent(canvasRoot, false);
        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.pivot = new Vector2(0.5f, 0f); // 脚底对齐
        // 角色节点原点就是脚底（WZ origin），同样的 y=-165 即同一条地面线。
        // x 从 -140 收到 -40，命中斩击（约 175px 宽）不会压到左侧技能列表。
        Vector2 mobPos = new Vector2(-40f, -165f);
        rt.anchoredPosition = mobPos;
        rt.sizeDelta = new Vector2(120f, 120f);
        mobRenderer = go.GetComponent<MobRenderer>();
        mobRenderer.mobId = 100100;
        mobRenderer.scale = 1.85f;
        // 怪物在左侧，受击向左击退（原右侧逻辑为向右 +10）。
        mobRenderer.hitKnockback = -10f;
        mobRenderer.SetAnchor(mobPos);
        // MobRenderer.Awake 在 AddComponent 时已按 mobId=100100 载入 stand。

        // 命中特效是角色节点下的子物体，会随角色一起绘制；
        // 怪物必须排在角色之前（先绘制），否则命中斩击会被怪物挡住。
        rt.SetAsFirstSibling();

        effectPlayer.target = mobRenderer.transform;
        effectPlayer.notifyTargetHit = true;
    }

    // ------------------------------------------------------------------
    // UI
    // ------------------------------------------------------------------
    private void BuildUI()
    {
        var canvasGo = new GameObject("ShowcaseCanvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        canvasGo.transform.SetParent(transform, false);
        var canvas = canvasGo.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        var scaler = canvasGo.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1280f, 720f);
        scaler.matchWidthOrHeight = 0.5f;
        var root = canvasGo.GetComponent<RectTransform>();
        canvasRoot = root;

        // 左侧面板
        var panel = CreateRect(root, "LeftPanel", new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(0f, 0f), new Vector2(400f, 0f));
        panel.GetComponent<RectTransform>().sizeDelta = new Vector2(400f, 0f);
        var bg = panel.AddComponent<Image>();
        bg.color = new Color(0.08f, 0.09f, 0.12f, 0.92f);

        // 搜索框
        searchField = CreateInputField(panel.transform, "Search", "搜索技能名称或 ID", new Vector2(10f, -10f), new Vector2(-10f, -48f));
        searchField.onValueChanged.AddListener(OnFilterChanged);

        // 职业筛选下拉（自绘；不用 UnityEngine.UI.Dropdown，避免其模板必须挂内部 DropdownItem 的限制）
        CreateJobFilter(panel.transform, new Vector2(10f, -54f), new Vector2(-10f, -92f));

        // 技能滚动列表（顶部让出搜索框 + 职业下拉空间）
        var scrollGo = CreateRect(panel.transform, "SkillScroll", new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(10f, 10f), new Vector2(-10f, -100f));
        var scrollRt = scrollGo.GetComponent<RectTransform>();
        scrollRt.anchorMin = Vector2.zero;
        scrollRt.anchorMax = Vector2.one;
        scrollRt.offsetMin = new Vector2(10f, 10f);
        scrollRt.offsetMax = new Vector2(-10f, -100f);
        var scroll = scrollGo.AddComponent<ScrollRect>();
        scroll.horizontal = false;
        var viewport = CreateRect(scrollGo.transform, "Viewport", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
        viewport.AddComponent<Image>().color = new Color(0f, 0f, 0f, 0.15f);
        viewport.AddComponent<Mask>().showMaskGraphic = false;
        scroll.viewport = viewport.GetComponent<RectTransform>();

        var contentGo = CreateRect(viewport.transform, "Content", new Vector2(0f, 1f), new Vector2(1f, 1f), Vector2.zero, Vector2.zero);
        listContent = contentGo.GetComponent<RectTransform>();
        listContent.pivot = new Vector2(0.5f, 1f);
        listContent.anchorMin = new Vector2(0f, 1f);
        listContent.anchorMax = new Vector2(1f, 1f);
        listContent.offsetMin = Vector2.zero;
        listContent.offsetMax = Vector2.zero;
        var layout = contentGo.AddComponent<VerticalLayoutGroup>();
        layout.childForceExpandHeight = false;
        layout.childControlHeight = true;
        layout.childControlWidth = true;
        layout.spacing = 2f;
        layout.padding = new RectOffset(4, 4, 4, 4);
        var fitter = contentGo.AddComponent<ContentSizeFitter>();
        fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        scroll.content = listContent;

        // 右侧标题 + 详情
        selectedTitle = CreateText(root, "SelectedTitle", "技能展示器", 30, new Vector2(0f, 1f), new Vector2(400f, -120f), new Vector2(0f, 0f));
        var titleRt = selectedTitle.GetComponent<RectTransform>();
        titleRt.anchorMin = new Vector2(0f, 1f);
        titleRt.anchorMax = new Vector2(1f, 1f);
        titleRt.offsetMin = new Vector2(430f, -60f);
        titleRt.offsetMax = new Vector2(-20f, -10f);

        detailText = CreateText(root, "Detail", "", 16, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0f, 0f));
        var detailRt = detailText.GetComponent<RectTransform>();
        detailRt.anchorMin = new Vector2(0f, 0f);
        detailRt.anchorMax = new Vector2(1f, 0f);
        detailRt.offsetMin = new Vector2(430f, 10f);
        detailRt.offsetMax = new Vector2(-20f, 190f);

        // 播放 / 前后按钮（放在详情文字上方，避免重叠）
        CreateButton(root, "Play", "重新播放", new Vector2(430f, 200f), () => PlaySelected());
        CreateButton(root, "Prev", "上一个", new Vector2(560f, 200f), () => Step(-1));
        CreateButton(root, "Next", "下一个", new Vector2(690f, 200f), () => Step(1));

        // 特效等级输入：0=最高等级；改等级后重播当前技能特效。
        // 与 SelectedTitle 一样用顶部 anchor，放在标题下方右侧。
        levelField = CreateInputField(root, "LevelInput", "等级(0=最高)",
            new Vector2(830f, -62f), new Vector2(940f, -96f));
        var lvText = levelField.textComponent;
        if (lvText != null) lvText.alignment = TextAnchor.MiddleCenter;
        levelField.text = "0";
        levelField.onValueChanged.AddListener(OnLevelChanged);
    }

    private void OnFilterChanged(string value)
    {
        filter = value ?? "";
        RebuildList();
    }

    private void ToggleJobFilterPopup()
    {
        if (jobFilterPopup == null) return;
        bool show = !jobFilterPopup.activeSelf;
        if (show) jobFilterPopup.transform.SetAsLastSibling(); // 展开时置顶，避免被技能列表盖住
        jobFilterPopup.SetActive(show);
    }

    private void SelectJobFilter(int index)
    {
        if (index < 0 || index >= JobCatalog.SelectableGroups.Length) return;
        if (jobFilterLabel != null)
            jobFilterLabel.text = JobCatalog.GroupName(JobCatalog.SelectableGroups[index]);
        if (jobFilterPopup != null) jobFilterPopup.SetActive(false);
        OnJobFilterChanged(index);
    }

    /// <summary>切换职业大类：按大类过滤技能，并把角色换成该职业代表武器。</summary>
    private void OnJobFilterChanged(int index)
    {
        if (index < 0 || index >= JobCatalog.SelectableGroups.Length) return;
        selectedGroup = JobCatalog.SelectableGroups[index];
        int weapon = JobCatalog.WeaponForJob(JobCatalog.RepresentativeJob(selectedGroup));
        look.SetSlot(MapleCharacterRenderer.SlotWeapon, weapon);
        animator.Configure(look);
        RebuildList();
        // 切职业后默认选中列表第一个技能并重播，武器与技能保持一致。
        if (filtered.Count > 0) SelectSkill(filtered[0]);
    }

    /// <summary>按技能所属职业自动切换角色武器（供选中技能时调用）。</summary>
    private void ApplyWeaponForSkill(int skillId)
    {
        int job = SkillCatalog.JobOf(skillId);
        if (job < 0) return;
        int weapon = JobCatalog.WeaponForJob(job);
        if (look.weaponId == weapon) return;
        look.SetSlot(MapleCharacterRenderer.SlotWeapon, weapon);
        animator.Configure(look);
    }

    private void OnLevelChanged(string value)
    {
        int lv;
        if (!int.TryParse((value ?? "").Trim(), out lv)) lv = 0;
        if (effectPlayer != null) effectPlayer.level = lv < 0 ? 0 : lv;
        // 改等级后按当前技能与等级重播整套技能（动作 + 特效 + 命中）。
        if (selectedId >= 0) PlaySelected();
    }

    private void Step(int delta)
    {
        if (filtered.Count == 0) return;
        int idx = Mathf.Clamp(filtered.IndexOf(selectedId) + delta, 0, filtered.Count - 1);
        SelectSkill(filtered[idx]);
    }

    private Coroutine playback;

    /// <summary>
    /// 点一次播放一整套技能：角色动作按 WZ 顺序只播一遍，随后回 stand1；
    /// 施法特效/弹道/命中由 SkillEffectPlayer 串行播放，命中时怪物播放受击。
    /// </summary>
    private void PlaySelected()
    {
        if (selectedId < 0) return;
        if (playback != null) StopCoroutine(playback);
        if (effectPlayer != null) effectPlayer.Stop();
        playback = StartCoroutine(PlaySkillRoutine(selectedId));
    }

    private IEnumerator PlaySkillRoutine(int skillId)
    {
        string[] configured = SkillActions.ActionsForSkill(skillId);
        // 原版：技能 WZ 无 action 节点时走当前武器的基础攻击动作。
        // 不能写死 swingO1——弓/弩/短刀/拳套/指虎等武器的图集里没有 swingO1 帧，会画不出武器。
        string fallback = DefaultAttackAction(look != null ? look.weaponId : 0);

        int variants = effectPlayer != null ? effectPlayer.EffectVariantCount(skillId) : 0;
        int stages = effectPlayer != null ? effectPlayer.HitStageCount(skillId) : 0;

        string[] sequence;
        int variantIndex = -1;   // 施法特效选第几套；-1 = 不选（沿用旧逻辑）
        bool combo = false;      // 多段连击：每段一个 action + 一组 hit

        if (configured == null || configured.Length == 0)
        {
            sequence = new[] { fallback };
        }
        else if (configured.Length == 1)
        {
            sequence = configured;
        }
        else if (stages == configured.Length)
        {
            // 例：4001334 二连击 = stabO1(第1段) + stabO2(第2段)，hit/0、hit/1 各一段。
            sequence = configured;
            combo = true;
        }
        else
        {
            // 例：轻舞飞扬 brandish1/brandish2 是单手/双手两套动画，只播当前武器能画的那套。
            int idx = PickVariantAction(configured);
            sequence = new[] { configured[idx] };
            if (variants == configured.Length) variantIndex = idx;
        }

        for (int i = 0; i < sequence.Length; i++)
        {
            string action = sequence[i];
            float duration = ActionDuration(action);
            int vi = combo && variants == sequence.Length && variants > 0 ? i : variantIndex;
            int hs = combo ? i : -1;

            // 先切动作（会刷新角色的手部锚点），再起特效/弹道：飞行物才能从当前帧的手部出发。
            animator.Play(action, false);
            if (effectPlayer != null) effectPlayer.Play(skillId, duration, vi, hs);
            yield return new WaitForSeconds(duration);

            // 连击：等这一段的命中闪光播完再接下一段，否则会被下一段的 Play() 打断。
            if (combo && i < sequence.Length - 1 && effectPlayer != null)
                while (effectPlayer.IsPlaying) yield return null;
        }

        animator.Play("stand1", true);
        playback = null;
    }

    /// <summary>
    /// 同一技能有多套动作时挑一套：优先「动作类别与武器一致」，其次「该武器图集里真实存在」，
    /// 都不满足就取第一个。例：brandish1=单手(swingOF/stabOF)、brandish2=双手(swingT3/swingTF)。
    /// </summary>
    private int PickVariantAction(string[] acts)
    {
        var book = CharacterActionBook.Instance;
        int weapon = look != null ? look.weaponId : 0;
        string want = WeaponActionClass(weapon);
        int best = 0, bestScore = int.MinValue;
        for (int i = 0; i < acts.Length; i++)
        {
            string baseAction = acts[i];
            int baseFrame = 0;
            book.TryResolve(acts[i], 0, out baseAction, out baseFrame);
            int score = 0;
            if (want.Length > 0 && ActionClass(baseAction) == want) score += 2;
            if (book.Get(weapon, baseAction, 0) != null) score += 1;
            if (score > bestScore) { bestScore = score; best = i; }
        }
        return best;
    }

    /// <summary>武器对应的攻击动作类别：O=单手、T=双手、P=长柄、shoot=射击。</summary>
    private static string WeaponActionClass(int weaponId)
    {
        int cat = weaponId / 10000;
        if (cat == 140 || cat == 141 || cat == 142 || cat == 148) return "T"; // 双手剑/斧/锤、指虎
        if (cat == 143 || cat == 144) return "P";                            // 矛/长枪
        if (cat == 145 || cat == 146 || cat == 149) return "shoot";          // 弓/弩/火枪
        return "O";                                                          // 单手剑/斧/锤/短刀/杖/拳套
    }

    private static string ActionClass(string action)
    {
        if (string.IsNullOrEmpty(action)) return "";
        if (action.StartsWith("swingO") || action.StartsWith("stabO")) return "O";
        if (action.StartsWith("swingT") || action.StartsWith("stabT")) return "T";
        if (action.StartsWith("swingP") || action.StartsWith("stabP")) return "P";
        if (action.StartsWith("shoot")) return "shoot";
        return "";
    }

    /// <summary>动作完整时长 = 各帧 WZ delay 之和（别名动作同样适用）。</summary>
    private static float ActionDuration(string action)
    {
        var book = CharacterActionBook.Instance;
        int count = book.FrameCount(action);
        if (count <= 0) return 0.2f;
        float duration = 0f;
        for (int i = 0; i < count; i++) duration += book.Delay(action, i);
        return Mathf.Max(0.05f, duration);
    }

    // 普攻动作候选统一放在 SkillActions.DefaultAttackAction（展示器与地图战斗共用）
    private static string DefaultAttackAction(int weaponId)
    {
        return SkillActions.DefaultAttackAction(weaponId);
    }

    private void SelectSkill(int skillId)
    {
        selectedId = skillId;
        ApplyWeaponForSkill(skillId);
        var cat = SkillCatalog.Instance;
        var info = cat.Get(skillId);
        string name = info != null ? info.name : "";
        if (selectedTitle != null) selectedTitle.text = skillId + " " + name;
        if (detailText != null)
        {
            string desc = info != null ? (info.desc ?? "").Replace("\\n", "\n").Replace("#", "") : "";
            string help = info != null ? (info.help ?? "").Replace("\\n", "\n").Replace("#", "") : "";
            string[] acts = SkillActions.ActionsForSkill(skillId);
            string actLine = acts != null && acts.Length > 0
                ? "动作: " + string.Join(" / ", acts)
                : "动作: " + DefaultAttackAction(look != null ? look.weaponId : 0) + "（原版武器普攻）";
            int job = SkillCatalog.JobOf(skillId);
            string jobLine = job >= 0
                ? "职业: " + JobCatalog.JobName(job) + "（" + job + "）  武器: " + JobCatalog.WeaponName(look.weaponId)
                : "职业: 通用  武器: " + JobCatalog.WeaponName(look.weaponId);
            detailText.text = (string.IsNullOrEmpty(help) ? desc : desc + "\n\n" + help)
                + "\n\n" + jobLine + "\n" + actLine;
        }
        PlaySelected();
        HighlightSelected();
    }

    private readonly Dictionary<int, Button> buttons = new Dictionary<int, Button>();

    private void RebuildList()
    {
        if (listContent == null) return;
        buttons.Clear();
        for (int i = listContent.childCount - 1; i >= 0; i--)
            Destroy(listContent.GetChild(i).gameObject);

        filtered.Clear();
        var cat = SkillCatalog.Instance;
        string f = (filter ?? "").Trim();
        foreach (int id in cat.AllIds)
        {
            int job = SkillCatalog.JobOf(id);
            if (selectedGroup != JobCatalog.Group.All && JobCatalog.GroupOf(job) != selectedGroup)
                continue;
            var info = cat.Get(id);
            string name = info != null ? info.name : "";
            if (f.Length == 0 || name.Contains(f) || id.ToString().Contains(f))
                filtered.Add(id);
        }
        // 按职业编号分组，组内按技能 ID 排序。
        filtered.Sort((a, b) =>
        {
            int ja = SkillCatalog.JobOf(a), jb = SkillCatalog.JobOf(b);
            if (ja != jb) return ja.CompareTo(jb);
            return a.CompareTo(b);
        });
        if (filtered.Count > MaxListEntries)
            filtered.RemoveRange(MaxListEntries, filtered.Count - MaxListEntries);

        int lastJob = int.MinValue;
        for (int i = 0; i < filtered.Count; i++)
        {
            int skillId = filtered[i];
            int job = SkillCatalog.JobOf(skillId);
            if (job != lastJob)
            {
                lastJob = job;
                string groupName = job >= 0
                    ? JobCatalog.JobName(job) + "（" + job + "）"
                    : "通用技能";
                CreateListHeader(listContent, groupName);
            }
            var info = cat.Get(skillId);
            string label = skillId + "  " + (info != null ? info.name : "");
            int captured = skillId;
            var btn = CreateListButton(listContent, label, () => SelectSkill(captured));
            buttons[skillId] = btn;
        }
        HighlightSelected();
    }

    private void HighlightSelected()
    {
        if (selectedId < 0) return;
        Button selected;
        if (!buttons.TryGetValue(selectedId, out selected)) return;
        foreach (var kv in buttons)
        {
            var img = kv.Value.GetComponent<Image>();
            if (img != null) img.color = kv.Key == selectedId
                ? new Color(0.35f, 0.5f, 0.85f, 0.9f)
                : new Color(1f, 1f, 1f, 0.12f);
        }
    }

    // ------------------------------------------------------------------
    // UI 工具方法
    // ------------------------------------------------------------------
    private static GameObject CreateRect(Transform parent, string name,
        Vector2 anchorMin, Vector2 anchorMax, Vector2 offsetMin, Vector2 offsetMax)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = anchorMin;
        rt.anchorMax = anchorMax;
        rt.offsetMin = offsetMin;
        rt.offsetMax = offsetMax;
        return go;
    }

    private Text CreateText(Transform parent, string name, string value, int size,
        Vector2 anchorMin, Vector2 anchorMax, Vector2 pivot)
    {
        var go = CreateRect(parent, name, anchorMin, anchorMax, Vector2.zero, Vector2.zero);
        var text = go.AddComponent<Text>();
        text.font = font;
        text.fontSize = size;
        text.text = value;
        text.color = Color.white;
        text.alignment = TextAnchor.UpperLeft;
        text.horizontalOverflow = HorizontalWrapMode.Wrap;
        text.verticalOverflow = VerticalWrapMode.Overflow;
        text.raycastTarget = false;
        return text;
    }

    private InputField CreateInputField(Transform parent, string name, string hint,
        Vector2 topLeft, Vector2 bottomRight)
    {
        var go = CreateRect(parent, name, new Vector2(0f, 1f), new Vector2(1f, 1f), Vector2.zero, Vector2.zero);
        var rt = go.GetComponent<RectTransform>();
        rt.offsetMin = new Vector2(topLeft.x, bottomRight.y);
        rt.offsetMax = new Vector2(bottomRight.x, topLeft.y);
        var bg = go.AddComponent<Image>();
        bg.color = new Color(0f, 0f, 0f, 0.35f);
        var input = go.AddComponent<InputField>();

        var textGo = CreateRect(go.transform, "Text", Vector2.zero, Vector2.one, new Vector2(8f, 4f), new Vector2(-8f, -4f));
        var text = textGo.AddComponent<Text>();
        text.font = font;
        text.fontSize = 16;
        text.color = Color.white;
        text.supportRichText = false;
        text.alignment = TextAnchor.MiddleLeft;
        input.textComponent = text;

        var phGo = CreateRect(go.transform, "Placeholder", Vector2.zero, Vector2.one, new Vector2(8f, 4f), new Vector2(-8f, -4f));
        var ph = phGo.AddComponent<Text>();
        ph.font = font;
        ph.fontSize = 16;
        ph.fontStyle = FontStyle.Italic;
        ph.color = new Color(1f, 1f, 1f, 0.4f);
        ph.text = hint;
        ph.alignment = TextAnchor.MiddleLeft;
        input.placeholder = ph;
        return input;
    }

    private Button CreateButton(Transform parent, string name, string label, Vector2 pos, UnityEngine.Events.UnityAction onClick)
    {
        var go = CreateRect(parent, name, new Vector2(0f, 0f), new Vector2(0f, 0f), Vector2.zero, Vector2.zero);
        var rt = go.GetComponent<RectTransform>();
        rt.pivot = new Vector2(0f, 0f);
        rt.anchoredPosition = pos;
        rt.sizeDelta = new Vector2(120f, 36f);
        var img = go.AddComponent<Image>();
        img.color = new Color(0.25f, 0.35f, 0.6f, 0.9f);
        var btn = go.AddComponent<Button>();
        btn.onClick.AddListener(onClick);
        var text = CreateText(go.transform, "Label", label, 16, Vector2.zero, Vector2.one, Vector2.zero);
        var trt = text.GetComponent<RectTransform>();
        trt.offsetMin = Vector2.zero;
        trt.offsetMax = Vector2.zero;
        text.alignment = TextAnchor.MiddleCenter;
        return btn;
    }

    /// <summary>技能列表里的职业分组标题（不可点击）。</summary>
    private void CreateListHeader(Transform parent, string label)
    {
        var go = new GameObject("Group_" + label, typeof(RectTransform), typeof(Image), typeof(LayoutElement));
        go.transform.SetParent(parent, false);
        var le = go.GetComponent<LayoutElement>();
        le.minHeight = 24f;
        le.preferredHeight = 24f;
        var img = go.GetComponent<Image>();
        img.color = new Color(0.22f, 0.30f, 0.45f, 0.9f);
        img.raycastTarget = false;
        var text = CreateText(go.transform, "Label", label, 14, Vector2.zero, Vector2.one, Vector2.zero);
        text.fontStyle = FontStyle.Bold;
        text.color = new Color(0.85f, 0.91f, 1f, 1f);
        var trt = text.GetComponent<RectTransform>();
        trt.offsetMin = new Vector2(8f, 0f);
        trt.offsetMax = new Vector2(-8f, 0f);
        text.alignment = TextAnchor.MiddleLeft;
    }

    /// <summary>自绘职业筛选下拉：按钮 + 展开面板，不依赖 UnityEngine.UI.Dropdown 的内部模板。</summary>
    private void CreateJobFilter(Transform parent, Vector2 topLeft, Vector2 bottomRight)
    {
        var go = CreateRect(parent, "JobFilter", new Vector2(0f, 1f), new Vector2(1f, 1f), Vector2.zero, Vector2.zero);
        var rt = go.GetComponent<RectTransform>();
        rt.offsetMin = new Vector2(topLeft.x, bottomRight.y);
        rt.offsetMax = new Vector2(bottomRight.x, topLeft.y);
        var bg = go.AddComponent<Image>();
        bg.color = new Color(0f, 0f, 0f, 0.45f);
        var btn = go.AddComponent<Button>();
        btn.targetGraphic = bg;
        btn.onClick.AddListener(ToggleJobFilterPopup);

        jobFilterLabel = CreateText(go.transform, "Label",
            JobCatalog.GroupName(JobCatalog.SelectableGroups[0]), 14, Vector2.zero, Vector2.one, Vector2.zero);
        var lrt = jobFilterLabel.GetComponent<RectTransform>();
        lrt.offsetMin = new Vector2(8f, 2f);
        lrt.offsetMax = new Vector2(-28f, -2f);
        jobFilterLabel.alignment = TextAnchor.MiddleLeft;

        var arrowGo = CreateRect(go.transform, "Arrow", new Vector2(1f, 0.5f), new Vector2(1f, 0.5f),
            new Vector2(-28f, -10f), new Vector2(-4f, 10f));
        var arrow = arrowGo.AddComponent<Text>();
        arrow.font = font;
        arrow.fontSize = 14;
        arrow.text = "▾";
        arrow.color = Color.white;
        arrow.alignment = TextAnchor.MiddleCenter;
        arrow.raycastTarget = false;

        // 展开面板：作为 panel 的直接子物体，展开时 SetAsLastSibling 置顶
        var popup = CreateRect(parent, "JobFilterPopup", new Vector2(0f, 1f), new Vector2(1f, 1f),
            Vector2.zero, Vector2.zero);
        var prt = popup.GetComponent<RectTransform>();
        int count = JobCatalog.SelectableGroups.Length;
        float top = bottomRight.y - 2f;
        prt.offsetMin = new Vector2(10f, top - (count * 26f + 8f));
        prt.offsetMax = new Vector2(-10f, top);
        var pimg = popup.AddComponent<Image>();
        pimg.color = new Color(0.12f, 0.13f, 0.17f, 1f);

        for (int i = 0; i < count; i++)
        {
            int idx = i;
            var opt = CreateRect(popup.transform, "Option_" + i,
                new Vector2(0f, 1f), new Vector2(1f, 1f), Vector2.zero, Vector2.zero);
            var ort = opt.GetComponent<RectTransform>();
            ort.offsetMin = new Vector2(4f, -4f - 26f * (i + 1));
            ort.offsetMax = new Vector2(-4f, -4f - 26f * i);
            var oimg = opt.AddComponent<Image>();
            oimg.color = new Color(0.20f, 0.25f, 0.38f, 1f);
            var obtn = opt.AddComponent<Button>();
            obtn.targetGraphic = oimg;
            obtn.onClick.AddListener(() => SelectJobFilter(idx));
            var ot = CreateText(opt.transform, "Label",
                JobCatalog.GroupName(JobCatalog.SelectableGroups[i]), 14, Vector2.zero, Vector2.one, Vector2.zero);
            var otrt = ot.GetComponent<RectTransform>();
            otrt.offsetMin = new Vector2(10f, 0f);
            otrt.offsetMax = new Vector2(-10f, 0f);
            ot.alignment = TextAnchor.MiddleLeft;
        }
        popup.SetActive(false);
        jobFilterPopup = popup;
    }

    private Button CreateListButton(Transform parent, string label, UnityEngine.Events.UnityAction onClick)
    {
        var go = new GameObject("Skill_" + label, typeof(RectTransform), typeof(Image), typeof(LayoutElement));
        go.transform.SetParent(parent, false);
        var le = go.GetComponent<LayoutElement>();
        le.minHeight = 26f;
        le.preferredHeight = 26f;
        var img = go.GetComponent<Image>();
        img.color = new Color(1f, 1f, 1f, 0.12f);
        // Button 是 DisallowMultipleComponent：只能在没有 Button 时添加。
        var btn = go.AddComponent<Button>();
        btn.onClick.AddListener(onClick);
        var text = CreateText(go.transform, "Label", label, 14, Vector2.zero, Vector2.one, Vector2.zero);
        var trt = text.GetComponent<RectTransform>();
        trt.offsetMin = new Vector2(6f, 0f);
        trt.offsetMax = new Vector2(-6f, 0f);
        text.alignment = TextAnchor.MiddleLeft;
        return btn;
    }
}
