using System;
using System.Collections;
using UnityEngine;
using UnityEngine.UI;

public partial class GameClient
{
    private GameObject charCreatePanel;
    private InputField charNameInput;
    private Text charCreateStatusText;
    private Text charCreateErrorText;
    private Toggle charFemaleToggle;
    private MapleCharacterRenderer charPreviewRenderer;
    private MapleCharacterAnimator charPreviewAnimator;
    private bool charPreviewAnimating;
    private readonly MapleCharacterLook charDraftLook = new MapleCharacterLook();
    private readonly CharacterStats charDraftStats = new CharacterStats();
    private readonly MapleCharacterLook currentCharLook = new MapleCharacterLook();
    /// <summary>当前角色的职业 / 等级 / 数值（地图技能栏和战斗要用）。</summary>
    private int currentJob;
    private int currentLevel = 1;
    private readonly CharacterStats currentStats = new CharacterStats();
    private MapInitialStats mapStats;

    /// <summary>把账号角色数值转成地图用的 DTO（避免地图代码依赖 GameClient）。</summary>
    private void RefreshMapStats()
    {
        mapStats = new MapInitialStats
        {
            level = currentStats.level,
            exp = currentStats.exp,
            ap = currentStats.ap,
            job = currentStats.job,
            hp = currentStats.hp,
            maxHp = currentStats.maxHp,
            mp = currentStats.mp,
            maxMp = currentStats.maxMp,
            str = currentStats.str,
            dex = currentStats.dex,
            intStat = currentStats.intStat,
            luk = currentStats.luk,
        };
    }
    private readonly int[] charSlotIndices = new int[6];
    private readonly Text[] charSlotValueTexts = new Text[6];
    private MapleCharacterAnimator petCharacterAnimator;

    // 登录成功后等待服务端返回角色档案；没有角色就把登录页留在后面，直接开创角。
    private string pendingAuthBody;
    private string pendingAuthAccount;
    private bool waitingCharData;
    private CharProfileDto pendingCreateProfile;
    private string pendingCreateAccount;
    private Coroutine charCreateWait;

    private void BindCharCreateUI(ref bool ok)
    {
        bool localOk = true;
        charCreatePanel = BindGo("SafeAreaRoot/CharCreatePanel", ref localOk);
        if (charCreatePanel == null)
        {
            ok = false;
            return;
        }

        charNameInput = BindInput("SafeAreaRoot/CharCreatePanel/NameCard/NameInput", ref localOk);
        charCreateStatusText = BindText("SafeAreaRoot/CharCreatePanel/StatusText", ref localOk);
        charCreateErrorText = BindText("SafeAreaRoot/CharCreatePanel/ErrorText", ref localOk);
        charFemaleToggle = BindComp<Toggle>("SafeAreaRoot/CharCreatePanel/GenderToggle", ref localOk);

        var previewRoot = BindRect("SafeAreaRoot/CharCreatePanel/Stage/CharacterRoot", ref localOk);
        if (previewRoot != null)
        {
            charPreviewRenderer = previewRoot.GetComponent<MapleCharacterRenderer>();
            if (charPreviewRenderer == null)
                charPreviewRenderer = previewRoot.gameObject.AddComponent<MapleCharacterRenderer>();
            MapleCharacterRenderer.EnsureLayerImages(previewRoot, charPreviewRenderer);
            charPreviewAnimator = previewRoot.GetComponent<MapleCharacterAnimator>();
            if (charPreviewAnimator == null)
                charPreviewAnimator = previewRoot.gameObject.AddComponent<MapleCharacterAnimator>();
        }

        for (int i = 0; i < 6; i++)
        {
            string row = "SafeAreaRoot/CharCreatePanel/Customizer/Row" + i;
            charSlotValueTexts[i] = BindText(row + "/ValueText", ref localOk);
            int slot = i;
            BindClick(row + "/PrevButton", () => CycleCharSlot(slot, -1), ref localOk);
            BindClick(row + "/NextButton", () => CycleCharSlot(slot, 1), ref localOk);
        }

        BindClick("SafeAreaRoot/CharCreatePanel/ConfirmButton", OnCharCreateConfirm, ref localOk);
        BindClick("SafeAreaRoot/CharCreatePanel/CancelButton", OnCharCreateCancel, ref localOk);

        if (charFemaleToggle != null)
            charFemaleToggle.onValueChanged.AddListener(OnCharGenderChanged);

        if (!localOk)
        {
            charCreatePanel = null;
            ok = false;
        }
    }

    /// <summary>把桌宠的 Kuromi 贴图替换成当前角色纸娃娃，并播放 stand1。</summary>
    private void SetupPetCharacter()
    {
        if (petImage == null || petCharacterAnimator != null) return;

        var go = new GameObject("CharacterRoot", typeof(RectTransform),
            typeof(MapleCharacterRenderer), typeof(MapleCharacterAnimator));
        go.transform.SetParent(petImage.transform, false);
        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = new Vector2(0f, -30f);
        rt.sizeDelta = new Vector2(120f, 120f);
        rt.localScale = new Vector3(1.6f, 1.6f, 1f);

        petCharacterAnimator = go.GetComponent<MapleCharacterAnimator>();

        // 保留 PetImage 作为点击/拖动热区，只把 Kuromi 图隐藏。
        petImage.sprite = null;
        petImage.color = new Color(1f, 1f, 1f, 0f);

        currentCharLook.SetDefault(false);
        petCharacterAnimator.Configure(currentCharLook);
        petCharacterAnimator.Play("stand1", true);
    }

    private void ApplyProfileToCurrentLook(CharProfileDto profile)
    {
        if (profile == null) return;
        currentCharLook.SetDefault(profile.female);
        currentCharLook.female = profile.female;
        int[] ids = { profile.faceId, profile.hairId, profile.coatId, profile.pantsId, profile.shoesId, profile.weaponId };
        for (int slot = 0; slot < ids.Length; slot++)
        {
            int id = ids[slot];
            if (id <= 0) continue;
            string folder = MakeCharCatalog.SlotFolders[slot];
            if (Resources.Load<Texture2D>(MakeCharCatalog.SpriteResourcePath(folder, id)) != null)
                currentCharLook.SetSlot(slot, id);
        }
        entryMapId = profile.hasPosition ? profile.mapId : 100000000;
        loginPosition = profile.hasPosition ? new Vector2(profile.mapX, profile.mapY) : (Vector2?)null;
        // 地图里按职业出技能栏、按等级取技能特效、按数值算伤害
        if (profile.stats != null)
        {
            currentJob = profile.stats.job;
            currentLevel = Mathf.Max(1, profile.stats.level);
            currentStats.CopyFrom(profile.stats);
        }
    }

    private void ApplyPetCharacter()
    {
        if (petCharacterAnimator == null) return;
        petCharacterAnimator.Configure(currentCharLook);
        petCharacterAnimator.Play("stand1", true);
        RefreshMapLook();
    }

    /// <summary>供调试/后续动作切换使用：stand1、walk1、jump、swingO1 等。</summary>
    public void PlayCharacterAction(string action, bool loop = true)
    {
        if (petCharacterAnimator != null)
            petCharacterAnimator.Play(action, loop);
    }

    private void InitCharCreateState()
    {
        if (charCreatePanel == null) return;
        charDraftLook.SetDefault(false);
        charDraftStats.StartAtTen(JobCatalog.FirstJobs[0]);
        charDraftLook.weaponId = JobCatalog.InitialWeapon(charDraftStats.job);
        for (int i = 0; i < 6; i++)
            charSlotIndices[i] = 0;
        if (charFemaleToggle != null)
            charFemaleToggle.isOn = false;
        if (charNameInput != null)
            charNameInput.text = "";
        RefreshCharCreateUi();
    }

    /// <summary>没有角色时强制进创角；创角面板缺失也不能放人进游戏。</summary>
    private void ShowCharCreate(string loginBody)
    {
        loggedIn = false;

        if (charCreatePanel == null)
        {
            if (loginPanel != null) loginPanel.SetActive(true);
            if (loginStatusText != null) loginStatusText.text = "";
            if (loginErrorText != null)
                loginErrorText.text = "创角界面缺失，无法创建角色，请检查 CharCreatePanel prefab";
            return;
        }

        string[] parts = loginBody != null ? loginBody.Split('|') : new string[0];
        string account = userInput != null ? userInput.text : "";
        string name = parts.Length > 2 && !string.IsNullOrEmpty(parts[2]) ? parts[2] : account;

        // 创角完成后要用原始登录回包进游戏，保留 uid / GM 标记。
        pendingAuthBody = loginBody;
        pendingAuthAccount = account;

        if (loginPanel != null) loginPanel.SetActive(false);
        if (chatPanel != null) chatPanel.SetActive(false);
        if (petPanel != null) petPanel.SetActive(false);
        charCreatePanel.SetActive(true);

        InitCharCreateState();
        SetAppearanceStep(false);
        FitAccountScene();
        // 没有旧档时用账号名做默认角色名，玩家可以直接改。
        if (charNameInput != null && string.IsNullOrEmpty(charNameInput.text) && !string.IsNullOrEmpty(name))
            charNameInput.text = name;
        if (charCreateErrorText != null) charCreateErrorText.text = "";
    }

    private void RouteAfterAccountAuth(string body)
    {
        if (!IsOk(body))
        {
            if (loginErrorText != null) loginErrorText.text = body.StartsWith("ERR|") ? body : "失败: " + body;
            return;
        }

        string account = userInput != null ? userInput.text : "";

        if (loggedIn || waitingCharData) return;
        // 缺少角色标记时也向服务端查询，本地缓存不能决定账号是否已创角。
        if (TryGetHasCharacter(body, out bool hasChar) && !hasChar)
            ShowCharCreate(body);
        else
            RequestCharProfile(body, account);
    }

    private static bool TryGetHasCharacter(string body, out bool hasChar)
    {
        hasChar = false;
        if (string.IsNullOrEmpty(body)) return false;
        string[] parts = body.Split('|');
        if (parts.Length < 5) return false;
        int flag;
        if (!int.TryParse(parts[4], out flag)) return false;
        hasChar = flag != 0;
        return true;
    }

    private void RequestCharProfile(string loginBody, string account)
    {
        pendingAuthBody = loginBody;
        pendingAuthAccount = account;
        waitingCharData = true;
        if (loginErrorText != null) loginErrorText.text = "";
        if (loginStatusText != null) loginStatusText.text = "正在读取角色…";
        Send(Cmd.C2S_CHAR_QUERY);
    }

    /// <summary>217 回包："OK|name:female:face:...:fame" 或 "ERR|no_character"。</summary>
    private void OnCharacterData(string body)
    {
        if (!waitingCharData) return;
        waitingCharData = false;

        if (loginStatusText != null) loginStatusText.text = "";

        if (!string.IsNullOrEmpty(body) && body.StartsWith("ERR|", StringComparison.Ordinal))
        {
            string reason = body.Substring(4);
            if (reason == "no_character")
            {
                ShowCharCreate(pendingAuthBody);
                return;
            }

            if (loginErrorText != null) loginErrorText.text = "读取角色失败: " + reason;
            return;
        }

        var profile = ParseCharacterWire(body);
        if (profile == null)
        {
            if (loginErrorText != null) loginErrorText.text = "角色数据格式错误";
            return;
        }

        SaveCharProfile(pendingAuthAccount, profile);
        ApplyProfileToCurrentLook(profile);
        playerName = profile.displayName;
        ShowPet(pendingAuthBody, profile.displayName);
    }

    private void RefreshCharCreateUi()
    {
        if (charPreviewRenderer != null)
            charPreviewRenderer.Apply(charDraftLook);

        // 预览也播站立动作：只配置一次，之后按钮改部件会直接反映到正在播放的帧上。
        if (charPreviewAnimator != null && !charPreviewAnimating)
        {
            charPreviewAnimator.Configure(charDraftLook);
            charPreviewAnimator.Play("stand1", true);
            charPreviewAnimating = true;
        }

        for (int s = 0; s < 6; s++)
        {
            if (charSlotValueTexts[s] == null) continue;
            charSlotValueTexts[s].text = AppearanceName(s);
        }

        if (jobValue != null) jobValue.text = MapSkillUI.JobName(charDraftStats.job);
        if (genderValue != null) genderValue.text = charDraftLook.female ? "女" : "男";
        if (charCreateStatusText != null)
            charCreateStatusText.text = choosingAppearance
                ? charNameInput.text.Trim() + "    " + FormatStats(charDraftStats) : "角色名称需为 2 至 12 个字符";

        if (charCreateErrorText != null)
            charCreateErrorText.text = "";
    }

    private static string FormatStats(CharacterStats stats)
    {
        if (stats == null) return "";
        return "Lv." + stats.level
            + "  HP " + stats.hp + "/" + stats.maxHp
            + "  MP " + stats.mp + "/" + stats.maxMp
            + "  STR " + stats.str
            + "  DEX " + stats.dex
            + "  INT " + stats.intStat
            + "  LUK " + stats.luk;
    }

    private void ChooseFirstJob(int step)
    {
        if (pendingCreateProfile != null) return;
        var jobs = JobCatalog.FirstJobs;
        int index = Array.IndexOf(jobs, charDraftStats.job);
        int job = jobs[(index + step + jobs.Length) % jobs.Length];
        charDraftStats.StartAtTen(job);
        charDraftLook.weaponId = JobCatalog.InitialWeapon(job);
        SyncSlotIndicesFromLook();
        RefreshCharCreateUi();
    }

    private void CycleCharSlot(int slot, int dir)
    {
        var opts = MakeCharCatalog.Instance.GetOptions(charDraftLook.female, slot);
        if (opts == null || opts.Count == 0) return;
        charSlotIndices[slot] = (charSlotIndices[slot] + dir + opts.Count) % opts.Count;
        charDraftLook.SetSlot(slot, opts[charSlotIndices[slot]]);
        RefreshCharCreateUi();
    }

    private void OnCharGenderChanged(bool female)
    {
        charDraftLook.female = female;
        charDraftLook.SetDefault(female);
        charDraftLook.weaponId = JobCatalog.InitialWeapon(charDraftStats.job);
        for (int s = 0; s < 6; s++) charSlotIndices[s] = 0;
        RefreshCharCreateUi();
    }

    private void OnCharCreateCancel()
    {
        if (choosingAppearance && pendingCreateProfile == null)
        {
            SetAppearanceStep(false);
            return;
        }
        if (charCreateWait != null)
        {
            StopCoroutine(charCreateWait);
            charCreateWait = null;
        }
        pendingCreateProfile = null;

        if (charCreatePanel != null) charCreatePanel.SetActive(false);
        if (loginPanel != null) loginPanel.SetActive(true);
        FitAccountScene();
        loggedIn = false;
    }

    private void OnCharCreateConfirm()
    {
        if (pendingCreateProfile != null) return;
        string name = charNameInput != null ? charNameInput.text.Trim() : "";
        if (string.IsNullOrEmpty(name))
        {
            SetCharCreateError("请输入角色名称");
            return;
        }
        if (name.Length < 2 || name.Length > 12)
        {
            SetCharCreateError("名称长度 2–12 字");
            return;
        }
        if (!IsValidNickname(name))
        {
            SetCharCreateError("名称不能包含竖线、冒号或控制字符");
            return;
        }

        if (!choosingAppearance && createScene != null)
        {
            SetAppearanceStep(true);
            return;
        }

        var profile = BuildCharProfile(name, charDraftLook, charDraftStats);
        pendingCreateProfile = profile;
        pendingCreateAccount = pendingAuthAccount;

        if (charCreateErrorText != null) charCreateErrorText.text = "";
        if (charCreateStatusText != null) charCreateStatusText.text = "创建中…";

        // 等服务端确认建档后再进入地图。
        Send(Cmd.C2S_CHAR_CREATE, BuildCharacterWire(profile));
        if (charCreateWait != null) StopCoroutine(charCreateWait);
        charCreateWait = StartCoroutine(CharCreateTimeout(profile));
    }

    private IEnumerator CharCreateTimeout(CharProfileDto profile)
    {
        yield return new WaitForSecondsRealtime(10f);
        if (pendingCreateProfile != profile) yield break;
        charCreateWait = null;
        SetCharCreateError("等待创建确认超时，请返回登录页重新查询角色");
    }

    /// <summary>218 回包："OK|角色名" 或 "ERR|原因"。</summary>
    private void OnCharacterCreateResponse(string body)
    {
        if (pendingCreateProfile == null) return;

        if (charCreateWait != null)
        {
            StopCoroutine(charCreateWait);
            charCreateWait = null;
        }

        if (string.IsNullOrEmpty(body) || !body.StartsWith("OK|", StringComparison.Ordinal))
        {
            string reason = !string.IsNullOrEmpty(body) && body.StartsWith("ERR|", StringComparison.Ordinal)
                ? body.Substring(4)
                : (body ?? "");
            pendingCreateProfile = null;
            SetAppearanceStep(false);
            SetCharCreateError(CharCreateErrorText(reason));
            return;
        }

        FinalizeCharCreate(pendingCreateProfile);
    }

    private void FinalizeCharCreate(CharProfileDto profile)
    {
        if (profile == null) return;
        pendingCreateProfile = null;
        charCreateWait = null;

        SaveCharProfile(pendingCreateAccount, profile);
        ApplyProfileToCurrentLook(profile);
        playerName = profile.displayName;

        if (charCreatePanel != null) charCreatePanel.SetActive(false);
        loggedIn = false;
        string authBody = !string.IsNullOrEmpty(pendingAuthBody)
            ? pendingAuthBody
            : ("OK|0|" + profile.displayName);
        ShowPet(authBody, profile.displayName);
    }

    private void SetCharCreateError(string message)
    {
        if (charCreateErrorText == null) return;
        charCreateErrorText.text = message ?? "";
    }

    private static string CharCreateErrorText(string reason)
    {
        if (reason == "already_exists") return "该账号已经有角色了";
        if (reason == "invalid_character") return "角色数据不合法，请重试";
        if (reason == "save_failed") return "服务器保存失败，稍后再试";
        if (reason == "need_account") return "请先登录账号";
        if (reason == "not_logged_in") return "登录状态已失效，请重新登录";
        return "创建失败：" + reason;
    }

    private static string CharProfileKey(string account)
    {
        return "LLGame.CharProfile." + (account ?? "");
    }

    private CharProfileDto LoadCharProfile(string account)
    {
        if (string.IsNullOrEmpty(account)) return null;
        string key = CharProfileKey(account);
        if (!PlayerPrefs.HasKey(key)) return null;

        string json = PlayerPrefs.GetString(key, "");
        if (string.IsNullOrEmpty(json)) return null;

        try
        {
            var profile = JsonUtility.FromJson<CharProfileDto>(json);
            if (profile == null) return null;
            profile.EnsureValid();
            return profile;
        }
        catch (Exception e)
        {
            Debug.LogWarning("[GameClient] 读取创角存档失败: " + e.Message);
            return null;
        }
    }

    private void LoadCharProfileForAccount(string account)
    {
        var profile = LoadCharProfile(account);
        if (profile == null) return;

        charDraftLook.female = profile.female;
        charDraftLook.faceId = profile.faceId;
        charDraftLook.hairId = profile.hairId;
        charDraftLook.coatId = profile.coatId;
        charDraftLook.pantsId = profile.pantsId;
        charDraftLook.shoesId = profile.shoesId;
        charDraftLook.weaponId = profile.weaponId;
        charDraftStats.CopyFrom(profile.stats);

        if (charNameInput != null && !string.IsNullOrEmpty(profile.displayName))
            charNameInput.text = profile.displayName;
        if (charFemaleToggle != null)
            charFemaleToggle.isOn = profile.female;

        SyncSlotIndicesFromLook();
        RefreshCharCreateUi();
    }

    private void SyncSlotIndicesFromLook()
    {
        var cat = MakeCharCatalog.Instance;
        for (int s = 0; s < 6; s++)
        {
            var opts = cat.GetOptions(charDraftLook.female, s);
            int id = charDraftLook.GetSlot(s);
            int idx = 0;
            if (opts != null)
            {
                for (int i = 0; i < opts.Count; i++)
                {
                    if (opts[i] == id) { idx = i; break; }
                }
            }
            charSlotIndices[s] = idx;
        }
    }

    private static CharProfileDto BuildCharProfile(string displayName, MapleCharacterLook look, CharacterStats stats)
    {
        var profile = new CharProfileDto
        {
            displayName = displayName,
            female = look.female,
            faceId = look.faceId,
            hairId = look.hairId,
            coatId = look.coatId,
            pantsId = look.pantsId,
            shoesId = look.shoesId,
            weaponId = look.weaponId,
            stats = stats != null ? stats.Clone() : new CharacterStats()
        };
        profile.EnsureValid();
        return profile;
    }

    private void SaveCharProfile(string account, CharProfileDto profile)
    {
        if (string.IsNullOrEmpty(account) || profile == null) return;
        profile.EnsureValid();
        PlayerPrefs.SetString(CharProfileKey(account), JsonUtility.ToJson(profile));
        PlayerPrefs.Save();
    }

    // 与服务端 C2S_CHAR_CREATE 的 21 段字段顺序保持一致。
    private static string BuildCharacterWire(CharProfileDto profile)
    {
        profile.EnsureValid();
        return string.Join("|", new string[]
        {
            profile.displayName,
            profile.female ? "1" : "0",
            profile.faceId.ToString(),
            profile.hairId.ToString(),
            profile.coatId.ToString(),
            profile.pantsId.ToString(),
            profile.shoesId.ToString(),
            profile.weaponId.ToString(),
            profile.stats.level.ToString(),
            profile.stats.exp.ToString(),
            profile.stats.hp.ToString(),
            profile.stats.maxHp.ToString(),
            profile.stats.mp.ToString(),
            profile.stats.maxMp.ToString(),
            profile.stats.str.ToString(),
            profile.stats.dex.ToString(),
            profile.stats.intStat.ToString(),
            profile.stats.luk.ToString(),
            profile.stats.ap.ToString(),
            profile.stats.job.ToString(),
            profile.stats.fame.ToString()
        });
    }

    // 217 回包："OK|name:female:face:...:fame"
    private static CharProfileDto ParseCharacterWire(string body)
    {
        if (string.IsNullOrEmpty(body)) return null;
        int sep = body.IndexOf('|');
        if (sep < 0 || sep + 1 >= body.Length) return null;

        string[] f = body.Substring(sep + 1).Split(':');
        if (f.Length < 21) return null;

        var profile = new CharProfileDto
        {
            displayName = f[0],
            female = f[1] == "1",
            faceId = ParseInt(f[2]),
            hairId = ParseInt(f[3]),
            coatId = ParseInt(f[4]),
            pantsId = ParseInt(f[5]),
            shoesId = ParseInt(f[6]),
            weaponId = ParseInt(f[7]),
            stats = new CharacterStats
            {
                level = ParseInt(f[8], 1),
                exp = ParseInt(f[9]),
                hp = ParseInt(f[10], 50),
                maxHp = ParseInt(f[11], 50),
                mp = ParseInt(f[12], 10),
                maxMp = ParseInt(f[13], 10),
                str = ParseInt(f[14], 4),
                dex = ParseInt(f[15], 4),
                intStat = ParseInt(f[16], 4),
                luk = ParseInt(f[17], 4),
                ap = ParseInt(f[18]),
                job = ParseInt(f[19]),
                fame = ParseInt(f[20])
            }
        };
        profile.hasPosition = f.Length >= 24 && int.TryParse(f[21], out profile.mapId) &&
            profile.mapId >= 0 && int.TryParse(f[22], out profile.mapX) && int.TryParse(f[23], out profile.mapY);
        profile.EnsureValid();
        return profile;
    }

    private static int ParseInt(string text, int fallback = 0)
    {
        int value;
        return int.TryParse(text, out value) ? value : fallback;
    }

    [Serializable]
    private class CharProfileDto
    {
        public string displayName;
        public bool female;
        public int faceId;
        public int hairId;
        public int coatId;
        public int pantsId;
        public int shoesId;
        public int weaponId;
        public bool hasPosition;
        public int mapId, mapX, mapY;
        public CharacterStats stats = new CharacterStats();

        public void EnsureValid()
        {
            if (stats == null) stats = new CharacterStats();
            stats.EnsureValid();
        }
    }
}

/// <summary>
/// 兼容旧档的基础属性。新建角色通过 StartAtTen 设置职业和初始值。
/// 与纸娃娃外观一起写进账号角色档案。
/// </summary>
[Serializable]
public class CharacterStats
{
    public int level = 1;
    public int exp = 0;
    public int hp = 50;
    public int maxHp = 50;
    public int mp = 10;
    public int maxMp = 10;
    public int str = 4;
    public int dex = 4;
    public int intStat = 4;
    public int luk = 4;
    public int ap = 0;
    public int job = 0;
    public int fame = 0;

    public void StartAtTen(int firstJob)
    {
        Reset();
        job = firstJob;
        level = 10;
        // 25 点初始属性，加上 9 次升级的 45 点。按职业分配主副属性。
        switch (JobCatalog.Family(job))
        {
            case 2: intStat = 49; luk = 13; maxHp = 140; maxMp = 250; break;
            case 3: dex = 52; str = 10; maxHp = 200; maxMp = 110; break;
            case 4: luk = 37; dex = 25; maxHp = 200; maxMp = 110; break;
            case 5: str = 42; dex = 20; maxHp = 240; maxMp = 100; break;
            default: str = 42; dex = 20; maxHp = 300; maxMp = 60; break;
        }
        hp = maxHp;
        mp = maxMp;
    }

    public void Reset()
    {
        level = 1;
        exp = 0;
        hp = 50;
        maxHp = 50;
        mp = 10;
        maxMp = 10;
        str = 4;
        dex = 4;
        intStat = 4;
        luk = 4;
        ap = 0;
        job = 0;
        fame = 0;
    }

    public void EnsureValid()
    {
        if (level < 1) level = 1;
        if (level > 200) level = 200;
        if (exp < 0) exp = 0;
        if (maxHp < 1) maxHp = 50;
        if (maxMp < 1) maxMp = 10;
        if (hp < 0 || hp > maxHp) hp = maxHp;
        if (mp < 0 || mp > maxMp) mp = maxMp;
        if (str < 0) str = 0;
        if (dex < 0) dex = 0;
        if (intStat < 0) intStat = 0;
        if (luk < 0) luk = 0;
        if (str > 9999) str = 9999;
        if (dex > 9999) dex = 9999;
        if (intStat > 9999) intStat = 9999;
        if (luk > 9999) luk = 9999;
        if (ap < 0) ap = 0;
        if (job < 0) job = 0;
        if (ap > 1000) ap = 1000;
        // 保留服务器返回的转职编号，技能树按完整职业编号查找。
        if (job > 100 && job != 1000 && job != 2000 && job != 2001 && !MapSkillBook.IsPlayerJob(job)) job = 0;
        if (fame < 0) fame = 0;
        if (fame > 1000) fame = 1000;
    }

    public CharacterStats Clone()
    {
        return new CharacterStats
        {
            level = level,
            exp = exp,
            hp = hp,
            maxHp = maxHp,
            mp = mp,
            maxMp = maxMp,
            str = str,
            dex = dex,
            intStat = intStat,
            luk = luk,
            ap = ap,
            job = job,
            fame = fame
        };
    }

    public void CopyFrom(CharacterStats other)
    {
        if (other == null)
        {
            Reset();
            return;
        }
        level = other.level;
        exp = other.exp;
        hp = other.hp;
        maxHp = other.maxHp;
        mp = other.mp;
        maxMp = other.maxMp;
        str = other.str;
        dex = other.dex;
        intStat = other.intStat;
        luk = other.luk;
        ap = other.ap;
        job = other.job;
        fame = other.fame;
        EnsureValid();
    }
}
