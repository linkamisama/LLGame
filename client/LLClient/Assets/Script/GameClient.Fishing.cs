using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 钓鱼、鱼图鉴与鱼背包。钓鱼不弹面板：右键菜单点「钓鱼」后，宠物窗口临时放大成
/// 一块方形小舞台，库洛米直接在窗口里演 抛竿 -> 等待(循环) -> 上鱼 三段帧动画。
///
/// 判定仍然全在服务端：等待秒数、抽到哪条鱼、这条鱼多长都由服务端给，客户端只负责播。
///
/// 图鉴与背包是两回事：
///   图鉴 = 历史记录，按鱼种统计累计钓到多少条、首次时间、历史最大体长；卖鱼不会清空。
///   背包 = 鱼的实例，每钓到一条就多一条记录，同种鱼长度各不相同，卖鱼卖的是实例。
/// </summary>
public partial class GameClient
{
    const float BestiaryPanelWidth = 480f;
    const float BestiaryPanelHeight = 560f;
    const float BackpackPanelWidth = 480f;
    const float BackpackPanelHeight = 560f;

    // ---- 三段帧动画 ----
    private Sprite[] castFrames;
    private Sprite[] waitFrames;
    private Sprite[] catchFrames;
    private bool fishingActive;
    private Coroutine fishLoopCoroutine;
    private Text fishingHintText;
    private Image fishingHintBg;
    private Text fishingMenuLabel;
    private int hintRemainShown = -1;

    // ---- 协议握手状态 ----
    private bool castReplied;
    private bool castOk;
    private string castError = "";
    private int castWaitSeconds;
    private bool settleReplied;
    private string settleBody = "";

    // ---- 背包实例 / 图鉴历史 / 钱包 ----
    private class FishInstance
    {
        public int inst;
        public int fishId;
        public int lenCm10;      // 体长，0.1cm 为单位
        public long caughtTs;    // 上钩时间（unix 秒）
    }

    private class FishDexEntry
    {
        public int count;        // 累计钓到条数
        public long firstTs;     // 首次钓到时间
        public int maxLenCm10;   // 历史最大体长
    }

    private readonly List<FishInstance> fishBag = new List<FishInstance>();
    private readonly Dictionary<int, FishDexEntry> fishDex = new Dictionary<int, FishDexEntry>();
    private long walletCoins;

    // ---- 图鉴界面 ----
    private GameObject bestiaryPanel;
    private Text bestiaryProgressText;
    private Text bestiaryCoinsText;
    private Text bestiaryPageText;
    private Text bestiaryDetailText;
    private RectTransform bestiaryGrid;
    private int bestiaryFilter;            // 0=全部，1..5=按星级
    private int bestiaryPage;
    private int selectedDexFishId;
    private bool bestiaryJumpToSelected;
    private readonly List<GameObject> bestiaryCells = new List<GameObject>();

    // ---- 背包界面 ----
    private GameObject backpackPanel;
    private Text backpackCoinsText;
    private Text backpackSummaryText;
    private Text backpackPageText;
    private Text backpackSellLabel;
    private Text backpackTipText;
    private RectTransform backpackList;
    private int backpackPage;
    private readonly List<GameObject> backpackRows = new List<GameObject>();
    private readonly List<FishInstance> backpackView = new List<FishInstance>();
    private long lastSellPreview;

    // ================================================================ 公共入口

    /// <summary>右键菜单「钓鱼…」：开始自动连钓；已经在钓就收竿。</summary>
    private void OpenFishingPanel()
    {
        HidePetMenu();
        if (fishingActive)
        {
            StopFishing("点菜单里的钓鱼开关");
            return;
        }

        HideBestiaryPanel();
        HideBackpackPanel();
        HideRankPanel();
        HideRenamePanel();
        HideSettingsPanel();
        HideAboutPanel();
        if (!LoadFishingFrames()) return;

        fishingActive = true;
        EnsureFishingHint();
        SetFishingHint("抛竿…");
        UpdateFishingMenuLabel();
        SetWindowMode(true, true);
        Send(Cmd.C2S_BAG_QUERY);
        fishLoopCoroutine = StartCoroutine(FishingLoop());
    }

    private void StopFishing(string reason = null)
    {
        // 先收鱼再判断状态：切换账号之类的场景可能没在钓但鱼还挂着
        HideFishingFish();
        if (!fishingActive) return;
        if (!string.IsNullOrEmpty(reason)) Debug.Log("[Fishing] 收竿：" + reason);
        fishingActive = false;
        if (fishLoopCoroutine != null)
        {
            StopCoroutine(fishLoopCoroutine);
            fishLoopCoroutine = null;
        }
        if (fishingHintText != null) HideFishingHint();

        // 立刻回到待机第一帧，别让窗口缩小时还卡在钓鱼动作上
        if (petImage != null && idleFrames != null && idleFrames.Length > 0)
        {
            idleFrameIndex = 0;
            idleFrameTimer = 0f;
            petImage.sprite = idleFrames[0];
        }
        UpdateFishingMenuLabel();
        if (loggedIn) SetWindowMode(true, true);
    }

    private void UpdateFishingMenuLabel()
    {
        if (fishingMenuLabel != null) fishingMenuLabel.text = fishingActive ? "收竿" : "钓鱼…";
    }

    private bool LoadFishingFrames()
    {
        if (castFrames == null)
            castFrames = Resources.LoadAll<Sprite>("Kuromi/Fishing/Cast");
        if (waitFrames == null)
            waitFrames = Resources.LoadAll<Sprite>("Kuromi/Fishing/Wait");
        if (catchFrames == null)
            catchFrames = Resources.LoadAll<Sprite>("Kuromi/Fishing/Catch");

        // LoadAll 不保证顺序，按文件名排一遍（cast_00, cast_01, ...）
        System.Array.Sort(castFrames, (a, b) => string.CompareOrdinal(a.name, b.name));
        System.Array.Sort(waitFrames, (a, b) => string.CompareOrdinal(a.name, b.name));
        System.Array.Sort(catchFrames, (a, b) => string.CompareOrdinal(a.name, b.name));

        if (castFrames == null || castFrames.Length == 0 ||
            waitFrames == null || waitFrames.Length == 0 ||
            catchFrames == null || catchFrames.Length == 0)
        {
            Debug.LogError("[Fishing] 缺少 Resources/Kuromi/Fishing 帧动画");
            return false;
        }
        return true;
    }

    // 钓鱼提示条：Canvas 参考分辨率就等于窗口像素（135×150），字号 8 在桌面上
    // 就是 8px，玩家根本看不清。这里放到 12px，并加一层深色底，压在宠物头顶。
    private const int FishingHintFontSize = 12;
    private const float FishingHintMaxWidth = 127f;

    private void EnsureFishingHint()
    {
        if (fishingHintText != null || petPanel == null) return;

        // 底：半透明深色，跟着文案自适应，保证压在任何宠物姿势上都读得清
        GameObject bgGo = new GameObject("FishingHintBg", typeof(RectTransform), typeof(Image));
        bgGo.transform.SetParent(petPanel.transform, false);
        fishingHintBg = bgGo.GetComponent<Image>();
        fishingHintBg.color = new Color(0.04f, 0.05f, 0.08f, 0.82f);
        fishingHintBg.raycastTarget = false;
        RectTransform bgRt = bgGo.GetComponent<RectTransform>();
        bgRt.anchorMin = bgRt.anchorMax = new Vector2(0.5f, 1f);
        bgRt.pivot = new Vector2(0.5f, 1f);
        bgRt.anchoredPosition = new Vector2(0f, -1f);
        bgRt.sizeDelta = new Vector2(FishingHintMaxWidth, 20f);

        Text t = CreateMenuText(petPanel.transform, "FishingHint", "", FishingHintFontSize, TextAnchor.MiddleCenter);
        t.color = Color.white;
        // 长鱼名换行，别冲出宠物格；行数不设上限，高度自己撑
        t.horizontalOverflow = HorizontalWrapMode.Wrap;
        t.verticalOverflow = VerticalWrapMode.Overflow;
        Outline ol = t.gameObject.AddComponent<Outline>();
        ol.effectColor = new Color(0f, 0f, 0f, 0.9f);
        ol.effectDistance = new Vector2(1f, -1f);
        t.lineSpacing = 0.95f;
        RectTransform rt = t.rectTransform;
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 1f);
        rt.pivot = new Vector2(0.5f, 1f);
        rt.anchoredPosition = new Vector2(0f, -4f);
        rt.sizeDelta = new Vector2(FishingHintMaxWidth - 8f, 20f);
        AssignMenuFont(t.gameObject);
        fishingHintText = t;
        HideFishingHint();
    }

    /// <summary>提示条宽高跟着文案走：一行短话就一小块，长鱼名换行后自动变高。</summary>
    private void FitFishingHint()
    {
        if (fishingHintText == null) return;
        RectTransform rt = fishingHintText.rectTransform;
        float maxW = FishingHintMaxWidth - 8f;
        rt.sizeDelta = new Vector2(maxW, 20f);
        float h = fishingHintText.preferredHeight;
        float w = Mathf.Clamp(fishingHintText.preferredWidth, 40f, maxW);
        rt.sizeDelta = new Vector2(w, h);
        if (fishingHintBg != null)
        {
            RectTransform bgRt = fishingHintBg.rectTransform;
            bgRt.sizeDelta = new Vector2(w + 8f, h + 6f);
        }
    }

    private void HideFishingHint()
    {
        if (fishingHintText != null) fishingHintText.gameObject.SetActive(false);
        if (fishingHintBg != null) fishingHintBg.gameObject.SetActive(false);
    }

    private void SetFishingHint(string text)
    {
        if (fishingHintText == null) return;
        if (string.IsNullOrEmpty(text))
        {
            HideFishingHint();
            return;
        }
        fishingHintText.text = text;
        fishingHintText.gameObject.SetActive(true);
        if (fishingHintBg != null) fishingHintBg.gameObject.SetActive(true);
        FitFishingHint();
    }

    /// <summary>右键菜单「鱼图鉴…」：只看历史收录记录。钓鱼中打开不收竿，宠物在下面继续演。</summary>
    private void OpenBestiaryPanel()
    {
        HidePetMenu();
        HideBackpackPanel();
        HideRankPanel();
        HideRenamePanel();
        HideSettingsPanel();
        HideAboutPanel();
        if (bestiaryPanel == null) BuildBestiaryPanel();
        if (bestiaryPanel == null) return;

        bestiaryPanel.SetActive(true);
        overlayOpenedFrame = Time.frameCount;
        overlayOpenedTime = Time.unscaledTime;
        bestiaryJumpToSelected = true;      // 打开就翻到已收录的那条所在的页
        SetWindowMode(true, true);
        Send(Cmd.C2S_BAG_QUERY);
        RebuildBestiary();
        Debug.Log("[FishDex] 打开图鉴，鱼图可加载 " + FishCatalog.CountLoadableSprites()
            + "/" + FishCatalog.Count + "，已收录 " + fishDex.Count + " 种");
    }

    private void CloseBestiaryPanel()
    {
        if (HideBestiaryPanel()) SetWindowMode(true, true);
    }

    private bool HideBestiaryPanel()
    {
        if (bestiaryPanel == null || !bestiaryPanel.activeSelf) return false;
        bestiaryPanel.SetActive(false);
        return true;
    }

    /// <summary>右键菜单「鱼背包…」：看具体每一条鱼，可以单条卖。钓鱼中打开同样不收竿。</summary>
    private void OpenBackpackPanel()
    {
        HidePetMenu();
        HideBestiaryPanel();
        HideRankPanel();
        HideRenamePanel();
        HideSettingsPanel();
        HideAboutPanel();
        if (backpackPanel == null) BuildBackpackPanel();
        if (backpackPanel == null) return;

        backpackPanel.SetActive(true);
        overlayOpenedFrame = Time.frameCount;
        overlayOpenedTime = Time.unscaledTime;
        if (backpackTipText != null) backpackTipText.text = "";
        SetWindowMode(true, true);
        Send(Cmd.C2S_BAG_QUERY);
        RebuildBackpack();
    }

    private void CloseBackpackPanel()
    {
        if (HideBackpackPanel()) SetWindowMode(true, true);
    }

    private bool HideBackpackPanel()
    {
        if (backpackPanel == null || !backpackPanel.activeSelf) return false;
        backpackPanel.SetActive(false);
        return true;
    }

    /// <summary>换账号登录时清掉上一个账号的背包与钓鱼状态。</summary>
    private void ResetFishingState()
    {
        fishBag.Clear();
        fishDex.Clear();
        walletCoins = 0;
        StopFishing("切换账号");
        castReplied = false;
        settleReplied = false;
        bestiaryFilter = 0;
        bestiaryPage = 0;
        selectedDexFishId = 0;
        backpackPage = 0;
        lastSellPreview = 0;
        if (bestiaryPanel != null) bestiaryPanel.SetActive(false);
        if (backpackPanel != null) backpackPanel.SetActive(false);
        if (rankPanel != null) rankPanel.SetActive(false);
        if (renamePanel != null) renamePanel.SetActive(false);
    }

    // ================================================================ 协议回包

    private void OnFishCastResp(string body)
    {
        castReplied = true;
        castOk = body.StartsWith("OK|", System.StringComparison.Ordinal);
        if (!castOk)
        {
            castError = body.Length > 3 ? body.Substring(3) : "unknown";
            return;
        }
        // OK|waitSeconds|coins|resumed
        string[] p = body.Split('|');
        castWaitSeconds = p.Length > 1 && int.TryParse(p[1], out int w) ? w : 60;
        if (p.Length > 2 && long.TryParse(p[2], out long c)) walletCoins = c;
        RefreshCoinLabels();
    }

    private void OnFishResult(string body)
    {
        settleReplied = true;
        settleBody = body;

        if (!body.StartsWith("OK|", System.StringComparison.Ordinal))
        {
            // too_soon 说明本地计时偏快，按服务端给的剩余秒数纠正即可
            if (body.StartsWith("ERR|too_soon|", System.StringComparison.Ordinal))
            {
                string[] q = body.Split('|');
                if (q.Length > 2 && int.TryParse(q[2], out int remain))
                    castWaitSeconds = remain;
            }
            return;
        }

        // OK|fishId|stars|isNew|coins|totalCaught|instId|lenCm10|maxLenCm10|isRecord
        string[] p = body.Split('|');
        if (p.Length < 5) return;
        int fishId = 0;
        int.TryParse(p[1], out fishId);
        bool isNew = p[3] == "1";
        if (long.TryParse(p[4], out long coins)) walletCoins = coins;

        if (fishId != 0)
        {
            // 背包里多一条实例
            FishInstance fish = new FishInstance();
            fish.fishId = fishId;
            fish.inst = p.Length > 6 && int.TryParse(p[6], out int inst) ? inst : 0;
            fish.lenCm10 = p.Length > 7 && int.TryParse(p[7], out int len) ? len : 0;
            fish.caughtTs = NowUnixSeconds();
            if (fish.inst == 0) fish.inst = NextLocalInst();
            fishBag.Add(fish);

            // 图鉴累计（服务端已算好，这里同步一份给界面）
            FishDexEntry entry;
            if (!fishDex.TryGetValue(fishId, out entry))
            {
                entry = new FishDexEntry();
                entry.firstTs = fish.caughtTs;
                fishDex[fishId] = entry;
            }
            entry.count++;
            if (p.Length > 8 && int.TryParse(p[8], out int maxLen) && maxLen > 0)
                entry.maxLenCm10 = maxLen;
            else if (fish.lenCm10 > entry.maxLenCm10)
                entry.maxLenCm10 = fish.lenCm10;
        }

        RefreshCoinLabels();
        if (bestiaryPanel != null && bestiaryPanel.activeSelf) RebuildBestiary();
        if (backpackPanel != null && backpackPanel.activeSelf) RebuildBackpack();
    }

    private void OnBagData(string body)
    {
        if (!body.StartsWith("OK|", System.StringComparison.Ordinal)) return;
        // OK|coins|dex|bag
        string[] p = body.Split('|');
        if (p.Length < 2) return;
        if (long.TryParse(p[1], out long coins)) walletCoins = coins;

        fishDex.Clear();
        if (p.Length > 2 && p[2].Length > 0)
        {
            foreach (string item in p[2].Split(';'))
            {
                if (string.IsNullOrEmpty(item)) continue;
                string[] f = item.Split(':');
                if (f.Length < 2) continue;
                if (!int.TryParse(f[0], out int id) || id == 0) continue;
                if (!int.TryParse(f[1], out int cnt) || cnt <= 0) continue;

                FishDexEntry e = new FishDexEntry();
                e.count = cnt;
                if (f.Length > 2) long.TryParse(f[2], out e.firstTs);
                if (f.Length > 3) int.TryParse(f[3], out e.maxLenCm10);
                fishDex[id] = e;
            }
        }

        fishBag.Clear();
        if (p.Length > 3 && p[3].Length > 0)
        {
            foreach (string item in p[3].Split(';'))
            {
                if (string.IsNullOrEmpty(item)) continue;
                string[] f = item.Split(':');
                if (f.Length < 2) continue;
                if (!int.TryParse(f[0], out int inst) || inst == 0) continue;
                if (!int.TryParse(f[1], out int id) || id == 0) continue;

                FishInstance fish = new FishInstance();
                fish.inst = inst;
                fish.fishId = id;
                if (f.Length > 2) int.TryParse(f[2], out fish.lenCm10);
                if (f.Length > 3) long.TryParse(f[3], out fish.caughtTs);
                fishBag.Add(fish);
            }
        }

        RefreshCoinLabels();
        if (bestiaryPanel != null && bestiaryPanel.activeSelf) RebuildBestiary();
        if (backpackPanel != null && backpackPanel.activeSelf) RebuildBackpack();
    }

    private void OnFishSellResp(string body)
    {
        if (!body.StartsWith("OK|", System.StringComparison.Ordinal))
        {
            if (backpackTipText != null)
                backpackTipText.text = body.StartsWith("ERR|nothing_to_sell", System.StringComparison.Ordinal)
                    ? "背包是空的" : "卖出失败";
            return;
        }
        // OK|gained|coins|soldCount
        string[] p = body.Split('|');
        long gained = 0;
        int sold = 0;
        if (p.Length > 1) long.TryParse(p[1], out gained);
        if (p.Length > 2) long.TryParse(p[2], out walletCoins);
        if (p.Length > 3) int.TryParse(p[3], out sold);

        if (backpackTipText != null)
            backpackTipText.text = "卖出 " + sold + " 条  +" + gained;

        // 卖了哪些以服务端为准，重新拉一次档案，别让本地猜
        Send(Cmd.C2S_BAG_QUERY);
        RefreshCoinLabels();
    }

    private void RefreshCoinLabels()
    {
        if (bestiaryCoinsText != null) bestiaryCoinsText.text = "金币 " + walletCoins;
        if (backpackCoinsText != null) backpackCoinsText.text = "金币 " + walletCoins;
    }

    private static long NowUnixSeconds()
    {
        return (long)(System.DateTime.UtcNow - new System.DateTime(1970, 1, 1, 0, 0, 0, System.DateTimeKind.Utc)).TotalSeconds;
    }

    /// <summary>服务端没给实例号时（旧服务端）本地兜一个，保证列表里能区分。</summary>
    private int localInstSeed;

    private int NextLocalInst()
    {
        localInstSeed--;
        return localInstSeed;
    }

    // ================================================================ 钓鱼流程（动画驱动）

    /// <summary>挂机循环：抛竿动画 -> 等服务端 -> 等待(循环) -> 结算 -> 上鱼动画 -> 再来一竿。</summary>
    private IEnumerator FishingLoop()
    {
        while (fishingActive)
        {
            // ---- 抛竿：先播完甩杆动作，再等服务端确认 ----
            SetFishingHint("抛竿…");
            yield return StartCoroutine(PlayFrames(castFrames, 12f, false));
            if (!fishingActive) break;

            castReplied = false;
            castWaitSeconds = 0;
            Send(Cmd.C2S_FISH_CAST);

            float waitReply = 0f;
            while (!castReplied && waitReply < 6f)
            {
                waitReply += Time.unscaledDeltaTime;
                yield return null;
            }
            if (!fishingActive) break;

            if (!castReplied)
            {
                SetFishingHint("服务器没有响应");
                yield return new WaitForSecondsRealtime(2.5f);
                continue;
            }
            if (!castOk)
            {
                SetFishingHint(CastErrorMessage(castError));
                yield return new WaitForSecondsRealtime(2.5f);
                continue;
            }

            // ---- 等待：等待帧循环 + 倒计时 ----
            hintRemainShown = -1;
            yield return StartCoroutine(WaitPhase(Mathf.Max(1f, castWaitSeconds)));
            if (!fishingActive) break;

            // ---- 结算 ----
            SetFishingHint("收线…");
            settleReplied = false;
            settleBody = "";
            Send(Cmd.C2S_FISH_SETTLE);

            float waitSettle = 0f;
            while (!settleReplied && waitSettle < 8f)
            {
                waitSettle += Time.unscaledDeltaTime;
                yield return null;
            }
            if (!fishingActive) break;

            if (!settleReplied)
            {
                SetFishingHint("结算超时，重新抛竿");
                yield return new WaitForSecondsRealtime(2f);
                continue;
            }

            if (!settleBody.StartsWith("OK|", System.StringComparison.Ordinal))
            {
                if (settleBody.StartsWith("ERR|too_soon|", System.StringComparison.Ordinal))
                {
                    SetFishingHint("还差一点，继续等…");
                    hintRemainShown = -1;
                    yield return StartCoroutine(WaitPhase(Mathf.Max(1f, castWaitSeconds)));
                    continue;
                }
                SetFishingHint("空竿了…");
                yield return new WaitForSecondsRealtime(2f);
                continue;
            }

            // ---- 上鱼 ----
            int fishId = 0, stars = 1, lenCm10 = 0;
            bool isNew = false, isRecord = false;
            string[] p = settleBody.Split('|');
            if (p.Length >= 4)
            {
                int.TryParse(p[1], out fishId);
                int.TryParse(p[2], out stars);
                isNew = p[3] == "1";
                if (p.Length > 7) int.TryParse(p[7], out lenCm10);
                if (p.Length > 9) isRecord = p[9] == "1";
            }

            SetFishingHint("");
            yield return StartCoroutine(PlayCatch(fishId));
            if (!fishingActive) break;

            SetFishingHint(FishResultText(fishId, stars, lenCm10, isNew, isRecord));
            yield return new WaitForSecondsRealtime(2.8f);
            HideFishingFish();
            if (!fishingActive) break;

            yield return new WaitForSecondsRealtime(0.4f);
        }

        fishLoopCoroutine = null;
    }

    private static string CastErrorMessage(string code)
    {
        if (code.StartsWith("need_account")) return "游客不能存档，先登录再钓";
        if (code.StartsWith("not_logged_in")) return "未登录，请重新登录";
        return "抛竿失败：" + code;
    }

    private string FishResultText(int fishId, int stars, int lenCm10, bool isNew, bool isRecord)
    {
        FishInfo info = FishCatalog.Get(fishId);
        string name = info != null ? info.name : "神秘鱼";
        long price = FishCatalog.SellPrice(Mathf.Clamp(stars, 1, 5));
        string starsText = new string('★', Mathf.Clamp(stars, 1, 5));
        string tag = isNew ? " 新收录" : (isRecord ? " 新纪录" : "");
        string len = lenCm10 > 0 ? (" " + LenText(lenCm10)) : "";
        return starsText + " " + name + len + "\n+" + price + tag;
    }

    /// <summary>体长显示：0.1cm 整数 -> "42.6cm"。</summary>
    private static string LenText(int lenCm10)
    {
        return (lenCm10 / 10f).ToString("0.0") + "cm";
    }

    private static string TimeText(long unixSeconds)
    {
        if (unixSeconds <= 0) return "—";
        System.DateTime dt = System.DateTimeOffset.FromUnixTimeSeconds(unixSeconds).LocalDateTime;
        return dt.ToString("MM-dd HH:mm");
    }

    /// <summary>按固定帧率播一套帧；loop=true 时首尾相接无限循环（等待动画用）。</summary>
    private IEnumerator PlayFrames(Sprite[] frames, float fps, bool loop)
    {
        if (frames == null || frames.Length == 0 || petImage == null) yield break;

        float interval = 1f / Mathf.Max(1f, fps);
        float acc = 0f;
        int i = 0;
        petImage.sprite = frames[0];

        while (true)
        {
            acc += Time.unscaledDeltaTime;
            while (acc >= interval)
            {
                acc -= interval;
                i++;
                if (i >= frames.Length)
                {
                    if (!loop)
                    {
                        petImage.sprite = frames[frames.Length - 1];
                        yield break;
                    }
                    i = 0;
                }
                petImage.sprite = frames[i];
            }
            if (!fishingActive) yield break;
            yield return null;
        }
    }

    /// <summary>等待上鱼：循环播放等待帧，同时把剩余时间显示在舞台顶部。</summary>
    private IEnumerator WaitPhase(float total)
    {
        if (waitFrames == null || waitFrames.Length == 0 || petImage == null) yield break;

        float interval = 1f / 8f;
        float acc = 0f;
        float elapsed = 0f;
        int i = 0;
        petImage.sprite = waitFrames[0];

        while (elapsed < total && fishingActive)
        {
            float dt = Time.unscaledDeltaTime;
            elapsed += dt;
            acc += dt;
            while (acc >= interval)
            {
                acc -= interval;
                i = (i + 1) % waitFrames.Length;
            }
            petImage.sprite = waitFrames[i];

            int remain = Mathf.Max(0, Mathf.CeilToInt(total - elapsed));
            if (remain != hintRemainShown)
            {
                hintRemainShown = remain;
                int m = remain / 60;
                int sec = remain % 60;
                SetFishingHint("静候鱼讯  " + m + ":" + (sec < 10 ? "0" + sec : sec.ToString()));
            }
            yield return null;
        }
    }

    // ================================================================ 上鱼段的真鱼叠图
    //
    // 收线帧里不画鱼（鱼就是图鉴里的真鱼，钓到哪条显示哪条），
    // 这里按烘焙好的 22 个关键点把鱼摆到竿下。每行 5 个数：
    // x, y, 角度, 缩放, 是否可见；坐标是 316×316 帧图画布、y 向下。
    private static readonly float[] FishCurve =
    {
        259.06f, 270.46f, -30.00f, 0.356f, 0f,
        259.06f, 270.46f, -30.00f, 0.356f, 0f,
        259.06f, 270.46f, -30.00f, 0.356f, 0f,
        259.06f, 270.46f, -30.00f, 0.356f, 0f,
        259.06f, 270.46f, -30.00f, 0.356f, 0f,
        259.06f, 270.46f, -30.00f, 0.356f, 0f,
        257.12f, 269.51f, -31.45f, 0.374f, 1f,
        253.02f, 230.02f, -24.88f, 0.419f, 1f,
        249.48f, 191.38f, -15.90f, 0.482f, 1f,
        248.16f, 178.23f,  -6.10f, 0.550f, 1f,
        249.11f, 192.88f,   2.88f, 0.613f, 1f,
        251.00f, 215.09f,   9.45f, 0.658f, 1f,
        251.99f, 225.08f,  12.00f, 0.676f, 1f,
        251.54f, 223.88f,   9.95f, 0.676f, 1f,
        246.20f, 220.87f,   4.69f, 0.676f, 1f,
        248.79f, 221.01f,   2.85f, 0.676f, 1f,
        258.50f, 228.04f,   8.22f, 0.676f, 1f,
        258.38f, 234.07f,   8.10f, 0.676f, 1f,
        249.28f, 229.14f,   3.33f, 0.676f, 1f,
        246.52f, 217.65f,   5.01f, 0.676f, 1f,
        250.24f, 214.63f,   8.67f, 0.676f, 1f,
        259.06f, 225.08f,   6.00f, 0.676f, 1f,
    };

    // 帧图画布边长：和 Resources/Kuromi 里的 316×316 帧图一致（idle 也是这个尺寸）
    const float FishCanvasSize = 316f;

    // 鱼图的最大显示框，和烘焙脚本里的 FISH_BOX 一致（316 画布单位）
    const float FishBoxW = 103.9f;
    const float FishBoxH = 74.0f;

    private Image fishingFish;

    private void EnsureFishingFish()
    {
        if (fishingFish != null || petImage == null) return;

        GameObject go = new GameObject("FishingFish", typeof(RectTransform), typeof(Image));
        // 挂在宠物图底下：鱼的位置可以直接用帧图 316 画布坐标算，
        // 窗口缩放和 preserveAspect 带来的偏移都由父级自动带上。
        go.transform.SetParent(petImage.transform, false);
        go.transform.SetAsLastSibling();          // 压在角色和鱼线之上

        RectTransform rt = go.GetComponent<RectTransform>();
        rt.anchorMin = rt.anchorMax = new Vector2(0f, 0f);
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.sizeDelta = new Vector2(FishBoxW, FishBoxH);
        rt.anchoredPosition = Vector2.zero;

        Image img = go.GetComponent<Image>();
        img.preserveAspect = true;                // 鱼图长宽比 0.9~1.7 都有，不能拉伸
        img.raycastTarget = false;
        fishingFish = img;
        fishingFish.gameObject.SetActive(false);
    }

    private void ApplyFishKey(int index)
    {
        if (fishingFish == null || petImage == null) return;
        int n = FishCurve.Length / 5;
        if (n == 0) return;

        index = Mathf.Clamp(index, 0, n - 1);
        int b = index * 5;
        bool visible = FishCurve[b + 4] > 0.5f;
        if (fishingFish.gameObject.activeSelf != visible)
            fishingFish.gameObject.SetActive(visible);
        if (!visible) return;

        // 帧图是正方形，preserveAspect 之后真正画出来的是 rect 内居中的正方形，
        // 把 316 画布坐标折算成这个正方形里的像素位置。
        Rect pr = petImage.rectTransform.rect;
        float side = Mathf.Min(pr.width, pr.height);
        float k = side / FishCanvasSize;
        float ox = (pr.width - side) * 0.5f;
        float oy = (pr.height - side) * 0.5f;

        RectTransform rt = fishingFish.rectTransform;
        rt.anchoredPosition = new Vector2(
            ox + FishCurve[b] * k,
            oy + (FishCanvasSize - FishCurve[b + 1]) * k);
        float sc = FishCurve[b + 3] * k;
        rt.sizeDelta = new Vector2(FishBoxW * sc, FishBoxH * sc);
        rt.localEulerAngles = new Vector3(0f, 0f, FishCurve[b + 2]);
    }

    private void ShowFishingFish(int fishId)
    {
        EnsureFishingFish();
        if (fishingFish == null) return;

        Sprite sp = FishCatalog.GetSprite(fishId);
        fishingFish.sprite = sp;
        // 取不到鱼图时给个暖黄占位，至少能看出有东西被钓上来
        fishingFish.color = sp != null ? Color.white : new Color(1f, 0.85f, 0.4f, 0.9f);
        ApplyFishKey(0);
    }

    private void HideFishingFish()
    {
        if (fishingFish != null) fishingFish.gameObject.SetActive(false);
    }

    /// <summary>上鱼：播 22 帧收线动作，同时按曲线把真鱼摆到竿下，末帧停住。</summary>
    private IEnumerator PlayCatch(int fishId)
    {
        if (catchFrames == null || catchFrames.Length == 0 || petImage == null) yield break;

        ShowFishingFish(fishId);

        const float interval = 1f / 12f;
        int n = catchFrames.Length;
        int last = -1;
        float elapsed = 0f;

        petImage.sprite = catchFrames[0];
        ApplyFishKey(0);

        while (fishingActive)
        {
            elapsed += Time.unscaledDeltaTime;
            int idx = Mathf.Min(n - 1, Mathf.FloorToInt(elapsed / interval));
            if (idx != last)
            {
                last = idx;
                petImage.sprite = catchFrames[idx];
                ApplyFishKey(idx);
            }
            if (idx >= n - 1) yield break;      // 停在最后一帧，鱼挂在竿下等玩家看
            yield return null;
        }
    }

    // ================================================================ 图鉴界面构建

    private const int BestiaryColumns = 6;
    private const int BestiaryRows = 4;
    private const int BestiaryPageSize = BestiaryColumns * BestiaryRows;

    private void BuildBestiaryPanel()
    {
        if (bestiaryPanel != null || uiRoot == null) return;

        bestiaryPanel = CreateOverlayPanel("BestiaryPanel", BestiaryPanelWidth, BestiaryPanelHeight);
        Transform root = bestiaryPanel.transform;

        Text title = CreateMenuText(root, "Title", "鱼图鉴", 16, TextAnchor.MiddleLeft);
        SetRect(title.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f),
            new Vector2(16f, -36f), new Vector2(160f, -8f), new Vector2(0f, 1f));

        bestiaryProgressText = CreateMenuText(root, "Progress", "0/150", 13, TextAnchor.MiddleLeft);
        bestiaryProgressText.color = new Color(0.66f, 0.86f, 1f, 1f);
        SetRect(bestiaryProgressText.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f),
            new Vector2(96f, -36f), new Vector2(240f, -8f), new Vector2(0f, 1f));

        bestiaryCoinsText = CreateMenuText(root, "Coins", "金币 0", 13, TextAnchor.MiddleRight);
        bestiaryCoinsText.color = new Color(1f, 0.83f, 0.42f, 1f);
        SetRect(bestiaryCoinsText.rectTransform, new Vector2(1f, 1f), new Vector2(1f, 1f),
            new Vector2(-200f, -36f), new Vector2(-16f, -8f), new Vector2(1f, 1f));

        // 稀有度筛选：全部 / 1★..5★
        string[] labels = { "全部", "1★", "2★", "3★", "4★", "5★" };
        for (int i = 0; i < labels.Length; i++)
        {
            int filter = i;
            float x = 16f + i * 75f;
            MakePanelButton(root, "Filter" + i, labels[i],
                new Vector2(x, 486f), new Vector2(x + 67f, 516f),
                new Color(0.18f, 0.21f, 0.27f, 1f), () => SetBestiaryFilter(filter));
        }

        // 网格区（面板高 560：顶部留 82 给标题/筛选，底部 128 给详情条和底栏）
        Image gridBg = CreateImage(root, "GridBg", new Color(0.09f, 0.10f, 0.13f, 1f), false);
        SetRect(gridBg.rectTransform, Vector2.zero, Vector2.one,
            new Vector2(12f, 128f), new Vector2(-12f, -82f), new Vector2(0.5f, 0.5f));
        bestiaryGrid = gridBg.rectTransform;

        BuildBestiaryCells();

        // 详情条：选中哪条鱼，这里显示它的历史记录
        // 用底边锚点 + 固定高度（92→126），别再跟着上下拉伸：
        // 之前用 stretch + offsetMax，高度会算成 346，把网格下面三行整片盖住。
        Image detailBg = CreateImage(root, "DetailBg", new Color(0.145f, 0.16f, 0.20f, 1f), false);
        SetRect(detailBg.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 0f),
            new Vector2(12f, 92f), new Vector2(-12f, 126f), new Vector2(0.5f, 0.5f));

        bestiaryDetailText = CreateMenuText(detailBg.transform, "Detail", "点一条鱼查看记录", 11,
            TextAnchor.MiddleLeft);
        bestiaryDetailText.color = new Color(0.86f, 0.89f, 0.94f, 1f);
        // 记录一长串（星级+名字+累计+最大体长+首次时间）容易超宽，允许换行别冲出去
        bestiaryDetailText.horizontalOverflow = HorizontalWrapMode.Wrap;
        SetRect(bestiaryDetailText.rectTransform, Vector2.zero, Vector2.one,
            new Vector2(10f, 0f), new Vector2(-10f, 0f), new Vector2(0.5f, 0.5f));

        // 底栏：翻页 / 关闭（卖鱼在背包里，图鉴只做记录）
        bestiaryPageText = CreateMenuText(root, "Page", "1/1", 13, TextAnchor.MiddleCenter);
        SetRect(bestiaryPageText.rectTransform, new Vector2(0f, 0f), new Vector2(0f, 0f),
            new Vector2(150f, 32f), new Vector2(250f, 60f), new Vector2(0f, 0f));

        MakePanelButton(root, "PrevPage", "上一页",
            new Vector2(16f, 30f), new Vector2(140f, 62f), new Color(0.20f, 0.24f, 0.32f, 1f),
            () => TurnBestiaryPage(-1));

        MakePanelButton(root, "NextPage", "下一页",
            new Vector2(258f, 30f), new Vector2(382f, 62f), new Color(0.20f, 0.24f, 0.32f, 1f),
            () => TurnBestiaryPage(1));

        MakePanelButton(root, "CloseButton", "关闭",
            new Vector2(390f, 30f), new Vector2(464f, 62f), new Color(0.22f, 0.26f, 0.34f, 1f),
            CloseBestiaryPanel);

        AssignMenuFont(bestiaryPanel);
        bestiaryPanel.SetActive(false);
    }

    /// <summary>预建一页格子，翻页时只改内容，避免每次翻页重建 24 个节点。</summary>
    private void BuildBestiaryCells()
    {
        bestiaryCells.Clear();
        const float cellW = 70f;    // 6 列 × 70 + 5 × 4 = 440，加 2×6 边距刚好放进 456 的网格
        const float cellH = 82f;
        const float gapX = 4f;
        const float gapY = 3f;
        const float startX = 6f;
        const float startY = 6f;

        for (int row = 0; row < BestiaryRows; row++)
        {
            for (int col = 0; col < BestiaryColumns; col++)
            {
                GameObject cell = new GameObject("Cell", typeof(RectTransform), typeof(Image), typeof(Button));
                cell.transform.SetParent(bestiaryGrid, false);
                RectTransform rt = cell.GetComponent<RectTransform>();
                rt.anchorMin = rt.anchorMax = new Vector2(0f, 1f);
                rt.pivot = new Vector2(0f, 1f);
                rt.sizeDelta = new Vector2(cellW, cellH);
                rt.anchoredPosition = new Vector2(
                    startX + col * (cellW + gapX),
                    -(startY + row * (cellH + gapY)));

                Image bg = cell.GetComponent<Image>();
                bg.color = new Color(0.14f, 0.16f, 0.20f, 1f);
                bg.raycastTarget = true;

                int cellIndex = bestiaryCells.Count;
                Button button = cell.GetComponent<Button>();
                button.targetGraphic = bg;
                button.onClick.AddListener(() => OnBestiaryCellClick(cellIndex));

                // 选中描边（默认关掉）
                Outline sel = cell.AddComponent<Outline>();
                sel.effectColor = new Color(1f, 0.85f, 0.42f, 1f);
                sel.effectDistance = new Vector2(2f, -2f);
                sel.enabled = false;

                Image pic = CreateImage(cell.transform, "Pic", Color.white, false);
                RectTransform picRt = pic.rectTransform;
                picRt.anchorMin = picRt.anchorMax = new Vector2(0.5f, 1f);
                picRt.pivot = new Vector2(0.5f, 1f);
                picRt.sizeDelta = new Vector2(52f, 52f);
                picRt.anchoredPosition = new Vector2(0f, -4f);
                pic.preserveAspect = true;

                Text name = CreateMenuText(cell.transform, "Name", "", 9, TextAnchor.MiddleCenter);
                SetRect(name.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 0f),
                    new Vector2(2f, 14f), new Vector2(-2f, 29f), new Vector2(0.5f, 0f));
                name.horizontalOverflow = HorizontalWrapMode.Wrap;

                Text count = CreateMenuText(cell.transform, "Count", "", 10, TextAnchor.MiddleRight);
                count.color = new Color(1f, 0.86f, 0.42f, 1f);
                SetRect(count.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 0f),
                    new Vector2(2f, 0f), new Vector2(-5f, 14f), new Vector2(0.5f, 0f));

                bestiaryCells.Add(cell);
            }
        }
    }

    private void OnBestiaryCellClick(int cellIndex)
    {
        List<FishInfo> list = FilteredFish();
        int idx = bestiaryPage * BestiaryPageSize + cellIndex;
        if (idx < 0 || idx >= list.Count) return;
        selectedDexFishId = list[idx].id;
        RebuildBestiary();
    }

    private void SetBestiaryFilter(int filter)
    {
        bestiaryFilter = filter;
        bestiaryPage = 0;
        RebuildBestiary();
    }

    private void TurnBestiaryPage(int delta)
    {
        bestiaryPage += delta;
        RebuildBestiary();
    }

    private List<FishInfo> FilteredFish()
    {
        List<FishInfo> list = new List<FishInfo>();
        for (int i = 0; i < FishCatalog.All.Length; i++)
        {
            FishInfo f = FishCatalog.All[i];
            if (bestiaryFilter == 0 || f.stars == bestiaryFilter) list.Add(f);
        }
        return list;
    }

    /// <summary>刷新图鉴：填当前页格子、进度、页码、选中详情。</summary>
    private void RebuildBestiary()
    {
        if (bestiaryPanel == null) return;

        // 第一次打开时自动选最近收录的那条，详情条不至于空着
        if (selectedDexFishId == 0 && fishDex.Count > 0)
        {
            int newestId = 0;
            long newestTs = -1;
            foreach (KeyValuePair<int, FishDexEntry> kv in fishDex)
            {
                if (kv.Value.firstTs >= newestTs)
                {
                    newestTs = kv.Value.firstTs;
                    newestId = kv.Key;
                }
            }
            selectedDexFishId = newestId;
        }

        List<FishInfo> list = FilteredFish();
        int pages = Mathf.Max(1, Mathf.CeilToInt(list.Count / (float)BestiaryPageSize));

        // 打开时直接翻到选中那条鱼所在页：默认停在第一页的话，
        // 玩家钓到的鱼往往在后面几页，一眼全是未收录，会以为图鉴是空的。
        if (bestiaryJumpToSelected && selectedDexFishId != 0)
        {
            int idx = list.FindIndex(f => f.id == selectedDexFishId);
            if (idx >= 0) bestiaryPage = idx / BestiaryPageSize;
        }
        // 数据还没到时（刚发 BAG_QUERY）别把标记用掉，等第一次带数据的刷新再跳页
        if (fishDex.Count > 0) bestiaryJumpToSelected = false;

        bestiaryPage = Mathf.Clamp(bestiaryPage, 0, pages - 1);
        int start = bestiaryPage * BestiaryPageSize;

        for (int i = 0; i < bestiaryCells.Count; i++)
        {
            GameObject cell = bestiaryCells[i];
            int idx = start + i;
            if (idx >= list.Count)
            {
                cell.SetActive(false);
                continue;
            }
            cell.SetActive(true);

            FishInfo info = list[idx];
            FishDexEntry entry;
            bool recorded = fishDex.TryGetValue(info.id, out entry) && entry.count > 0;

            Image bg = cell.GetComponent<Image>();
            Color rarity = FishCatalog.RarityColor(info.stars);

            Image pic = cell.transform.Find("Pic").GetComponent<Image>();
            Text nameText = cell.transform.Find("Name").GetComponent<Text>();
            Text countText = cell.transform.Find("Count").GetComponent<Text>();

            // 图鉴按"整本图鉴"来做：150 条鱼的图全都摆出来，靠两种状态区分。
            //   已解锁 = 星级色亮底 + 原色鱼图，一眼是"点亮"
            //   未解锁 = 中灰槽位 + 纯黑剪影，轮廓看得清，但明显是"还没钓到"
            Sprite fishSprite = FishCatalog.GetSprite(info.id);
            pic.sprite = fishSprite;
            if (recorded)
            {
                bg.color = new Color(rarity.r * 0.30f + 0.13f, rarity.g * 0.30f + 0.14f,
                    rarity.b * 0.30f + 0.18f, 1f);
                pic.color = fishSprite != null ? Color.white : rarity;
                nameText.text = info.name;
                nameText.color = Color.Lerp(rarity, Color.white, 0.32f);
                countText.text = "累计" + entry.count;
            }
            else
            {
                bg.color = new Color(0.30f, 0.318f, 0.365f, 1f);
                // 乘色压暗 => 保留鱼形轮廓的剪影；留一点亮度，暗屏上也能看出是条鱼
                pic.color = fishSprite != null
                    ? new Color(0.10f, 0.108f, 0.128f, 1f)
                    : new Color(0.20f, 0.215f, 0.25f, 1f);
                // 未解锁也写鱼名，靠灰字 + 暗影区分状态，别让整页只剩"未收录"三个字
                nameText.text = info.name;
                nameText.color = new Color(0.56f, 0.59f, 0.65f, 1f);
                countText.text = "";
            }

            Outline sel = cell.GetComponent<Outline>();
            if (sel != null) sel.enabled = info.id == selectedDexFishId;
        }

        if (bestiaryProgressText != null)
            bestiaryProgressText.text = fishDex.Count + "/" + FishCatalog.Count + " 种";
        if (bestiaryPageText != null)
            bestiaryPageText.text = (bestiaryPage + 1) + "/" + pages;
        if (bestiaryDetailText != null)
            bestiaryDetailText.text = DexDetailText();

        LogBestiaryLayout(list.Count);
    }

    /// <summary>诊断：只有 LLGAME_AUTOTEST=1 才输出布局数据，正常玩家不写日志。</summary>
    private void LogBestiaryLayout(int listCount)
    {
        if (System.Environment.GetEnvironmentVariable("LLGAME_AUTOTEST") != "1") return;
        if (bestiaryGrid == null || bestiaryCells.Count == 0) return;
        int visible = 0;
        for (int i = 0; i < bestiaryCells.Count; i++) if (bestiaryCells[i].activeSelf) visible++;

        GameObject c0 = bestiaryCells[0];
        RectTransform c0rt = c0.GetComponent<RectTransform>();
        Image c0img = c0.GetComponent<Image>();
        Image pic0 = c0.transform.Find("Pic") != null ? c0.transform.Find("Pic").GetComponent<Image>() : null;
        Text name0 = c0.transform.Find("Name") != null ? c0.transform.Find("Name").GetComponent<Text>() : null;
        RectTransform prt = bestiaryPanel != null ? bestiaryPanel.GetComponent<RectTransform>() : null;

        Debug.Log("[FishDex] panel=" + (prt != null ? prt.rect.ToString() : "?")
            + " panelPos=" + (prt != null ? prt.anchoredPosition.ToString() : "?")
            + " grid=" + bestiaryGrid.rect + " gridPos=" + bestiaryGrid.anchoredPosition
            + " gridColor=" + bestiaryGrid.GetComponent<Image>().color
            + " | cell0=" + c0rt.rect + " pos=" + c0rt.anchoredPosition + " bg=" + c0img.color
            + " pic=" + (pic0 != null ? pic0.rectTransform.rect.ToString() : "null")
            + " picSprite=" + (pic0 != null && pic0.sprite != null)
            + " picColor=" + (pic0 != null ? pic0.color.ToString() : "?")
            + " name=" + (name0 != null ? ("'" + name0.text + "'@" + name0.rectTransform.rect) : "null")
            + " | visible=" + visible + "/" + bestiaryCells.Count
            + " detailBg=" + (bestiaryPanel != null && bestiaryPanel.transform.Find("DetailBg") != null
                ? bestiaryPanel.transform.Find("DetailBg").GetComponent<RectTransform>().rect.ToString() : "?")
            + " page=" + bestiaryPage + " list=" + listCount
            + " selected=" + selectedDexFishId);
    }

    /// <summary>图鉴详情文字：累计条数、历史最大体长、首次钓到时间。</summary>
    private string DexDetailText()
    {
        if (selectedDexFishId == 0) return "点一条鱼查看记录";
        FishInfo info = FishCatalog.Get(selectedDexFishId);
        if (info == null) return "";

        string stars = new string('★', Mathf.Clamp(info.stars, 1, 5));
        FishDexEntry e;
        bool recorded = fishDex.TryGetValue(info.id, out e) && e.count > 0;
        if (!recorded) return stars + "  未收录    这条鱼还没钓到过";

        string maxLen = e.maxLenCm10 > 0 ? LenText(e.maxLenCm10) : "—";
        return stars + "  " + info.name + "    累计 " + e.count + " 条    最大 " + maxLen
            + "    首次 " + TimeText(e.firstTs);
    }

    // ================================================================ 背包界面构建

    private const int BackpackRows = 6;

    private void BuildBackpackPanel()
    {
        if (backpackPanel != null || uiRoot == null) return;

        backpackPanel = CreateOverlayPanel("BackpackPanel", BackpackPanelWidth, BackpackPanelHeight);
        Transform root = backpackPanel.transform;

        Text title = CreateMenuText(root, "Title", "鱼背包", 16, TextAnchor.MiddleLeft);
        SetRect(title.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f),
            new Vector2(16f, -36f), new Vector2(160f, -8f), new Vector2(0f, 1f));

        backpackCoinsText = CreateMenuText(root, "Coins", "金币 0", 13, TextAnchor.MiddleRight);
        backpackCoinsText.color = new Color(1f, 0.83f, 0.42f, 1f);
        SetRect(backpackCoinsText.rectTransform, new Vector2(1f, 1f), new Vector2(1f, 1f),
            new Vector2(-200f, -36f), new Vector2(-16f, -8f), new Vector2(1f, 1f));

        // 统计行：背包里有多少条实例（不是多少种）
        backpackSummaryText = CreateMenuText(root, "Summary", "共 0 条", 12, TextAnchor.MiddleLeft);
        backpackSummaryText.color = new Color(0.66f, 0.86f, 1f, 1f);
        SetRect(backpackSummaryText.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f),
            new Vector2(16f, -66f), new Vector2(244f, -44f), new Vector2(0f, 1f));

        backpackTipText = CreateMenuText(root, "Tip", "", 12, TextAnchor.MiddleRight);
        backpackTipText.color = new Color(1f, 0.84f, 0.48f, 1f);
        SetRect(backpackTipText.rectTransform, new Vector2(1f, 1f), new Vector2(1f, 1f),
            new Vector2(-240f, -66f), new Vector2(-16f, -44f), new Vector2(1f, 1f));

        // 列表区：顶部 78，底部 128（给底栏留位置）
        Image listBg = CreateImage(root, "ListBg", new Color(0.09f, 0.10f, 0.13f, 1f), false);
        SetRect(listBg.rectTransform, Vector2.zero, Vector2.one,
            new Vector2(12f, 128f), new Vector2(-12f, -78f), new Vector2(0.5f, 0.5f));
        backpackList = listBg.rectTransform;

        BuildBackpackRows();

        // 底栏
        backpackPageText = CreateMenuText(root, "Page", "1/1", 13, TextAnchor.MiddleCenter);
        SetRect(backpackPageText.rectTransform, new Vector2(0f, 0f), new Vector2(0f, 0f),
            new Vector2(200f, 32f), new Vector2(280f, 60f), new Vector2(0f, 0f));

        Button sell = MakePanelButton(root, "SellAll", "卖出全部",
            new Vector2(16f, 30f), new Vector2(176f, 62f), new Color(0.42f, 0.30f, 0.12f, 1f),
            SellAllFish);
        backpackSellLabel = sell.GetComponentInChildren<Text>();

        MakePanelButton(root, "PrevPage", "上一页",
            new Vector2(186f, 30f), new Vector2(266f, 62f), new Color(0.20f, 0.24f, 0.32f, 1f),
            () => TurnBackpackPage(-1));

        MakePanelButton(root, "NextPage", "下一页",
            new Vector2(272f, 30f), new Vector2(352f, 62f), new Color(0.20f, 0.24f, 0.32f, 1f),
            () => TurnBackpackPage(1));

        MakePanelButton(root, "CloseButton", "关闭",
            new Vector2(388f, 30f), new Vector2(464f, 62f), new Color(0.22f, 0.26f, 0.34f, 1f),
            CloseBackpackPanel);

        AssignMenuFont(backpackPanel);
        backpackPanel.SetActive(false);
    }

    /// <summary>预建 6 行；每行固定绑定行号，翻页只换内容。</summary>
    private void BuildBackpackRows()
    {
        backpackRows.Clear();
        const float rowW = 452f;
        const float rowH = 55f;
        const float gapY = 4f;
        const float startX = 4f;
        const float startY = 4f;

        for (int i = 0; i < BackpackRows; i++)
        {
            GameObject row = new GameObject("Row", typeof(RectTransform), typeof(Image));
            row.transform.SetParent(backpackList, false);
            RectTransform rt = row.GetComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.sizeDelta = new Vector2(rowW, rowH);
            rt.anchoredPosition = new Vector2(startX, -(startY + i * (rowH + gapY)));

            Image bg = row.GetComponent<Image>();
            bg.color = new Color(0.135f, 0.15f, 0.185f, 1f);
            bg.raycastTarget = false;

            Image pic = CreateImage(row.transform, "Pic", Color.white, false);
            RectTransform picRt = pic.rectTransform;
            picRt.anchorMin = picRt.anchorMax = new Vector2(0f, 0.5f);
            picRt.pivot = new Vector2(0f, 0.5f);
            picRt.sizeDelta = new Vector2(42f, 42f);
            picRt.anchoredPosition = new Vector2(8f, 0f);
            pic.preserveAspect = true;

            Text name = CreateMenuText(row.transform, "Name", "", 12, TextAnchor.MiddleLeft);
            SetRect(name.rectTransform, new Vector2(0f, 0f), new Vector2(0f, 1f),
                new Vector2(56f, 0f), new Vector2(196f, 0f), new Vector2(0f, 0.5f));

            Text len = CreateMenuText(row.transform, "Len", "", 12, TextAnchor.MiddleLeft);
            len.color = new Color(1f, 0.87f, 0.52f, 1f);
            SetRect(len.rectTransform, new Vector2(0f, 0f), new Vector2(0f, 1f),
                new Vector2(198f, 0f), new Vector2(282f, 0f), new Vector2(0f, 0.5f));

            Text time = CreateMenuText(row.transform, "Time", "", 9, TextAnchor.MiddleLeft);
            time.color = new Color(0.56f, 0.60f, 0.68f, 1f);
            SetRect(time.rectTransform, new Vector2(0f, 0f), new Vector2(0f, 1f),
                new Vector2(284f, 0f), new Vector2(378f, 0f), new Vector2(0f, 0.5f));

            int rowIndex = backpackRows.Count;
            GameObject sellGo = new GameObject("Sell", typeof(RectTransform), typeof(Image), typeof(Button));
            sellGo.transform.SetParent(row.transform, false);
            RectTransform sellRt = sellGo.GetComponent<RectTransform>();
            sellRt.anchorMin = sellRt.anchorMax = new Vector2(1f, 0.5f);
            sellRt.pivot = new Vector2(1f, 0.5f);
            sellRt.sizeDelta = new Vector2(66f, 32f);
            sellRt.anchoredPosition = new Vector2(-6f, 0f);
            Image sellBg = sellGo.GetComponent<Image>();
            sellBg.color = new Color(0.40f, 0.31f, 0.14f, 1f);
            sellBg.raycastTarget = true;
            Text sellText = CreateMenuText(sellGo.transform, "Label", "卖出", 11, TextAnchor.MiddleCenter);
            sellText.color = new Color(1f, 0.90f, 0.62f, 1f);
            SetRect(sellText.rectTransform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero,
                new Vector2(0.5f, 0.5f));
            Button sellBtn = sellGo.GetComponent<Button>();
            sellBtn.targetGraphic = sellBg;
            sellBtn.onClick.AddListener(() => SellBagRow(rowIndex));

            backpackRows.Add(row);
        }
    }

    private void SellBagRow(int rowIndex)
    {
        int idx = backpackPage * BackpackRows + rowIndex;
        if (idx < 0 || idx >= backpackView.Count) return;
        Send(Cmd.C2S_FISH_SELL, "inst|" + backpackView[idx].inst);
    }

    private void TurnBackpackPage(int delta)
    {
        backpackPage += delta;
        RebuildBackpack();
    }

    /// <summary>背包按实例号倒序（最新钓到的在最上面）。</summary>
    private void RefreshBackpackView()
    {
        backpackView.Clear();
        for (int i = 0; i < fishBag.Count; i++) backpackView.Add(fishBag[i]);
        backpackView.Sort((a, b) => b.inst.CompareTo(a.inst));
    }

    private void RebuildBackpack()
    {
        if (backpackPanel == null) return;

        RefreshBackpackView();
        int pages = Mathf.Max(1, Mathf.CeilToInt(backpackView.Count / (float)BackpackRows));
        backpackPage = Mathf.Clamp(backpackPage, 0, pages - 1);
        int start = backpackPage * BackpackRows;

        for (int i = 0; i < backpackRows.Count; i++)
        {
            GameObject row = backpackRows[i];
            int idx = start + i;
            if (idx >= backpackView.Count)
            {
                row.SetActive(false);
                continue;
            }
            row.SetActive(true);

            FishInstance fish = backpackView[idx];
            FishInfo info = FishCatalog.Get(fish.fishId);
            Color rarity = info != null ? FishCatalog.RarityColor(info.stars) : Color.white;

            Image pic = row.transform.Find("Pic").GetComponent<Image>();
            Text nameText = row.transform.Find("Name").GetComponent<Text>();
            Text lenText = row.transform.Find("Len").GetComponent<Text>();
            Text timeText = row.transform.Find("Time").GetComponent<Text>();
            Text sellText = row.transform.Find("Sell/Label").GetComponent<Text>();

            pic.sprite = FishCatalog.GetSprite(fish.fishId);
            pic.color = pic.sprite != null ? Color.white : rarity;

            string stars = info != null ? new string('★', Mathf.Clamp(info.stars, 1, 5)) + " " : "";
            nameText.text = stars + (info != null ? info.name : fish.fishId.ToString());
            nameText.color = rarity;

            lenText.text = fish.lenCm10 > 0 ? LenText(fish.lenCm10) : "—";
            timeText.text = TimeText(fish.caughtTs);

            long price = info != null ? FishCatalog.SellPrice(info.stars) : 0;
            sellText.text = "+" + price;
        }

        long total = 0;
        for (int i = 0; i < backpackView.Count; i++)
        {
            FishInfo info = FishCatalog.Get(backpackView[i].fishId);
            if (info == null) continue;
            total += FishCatalog.SellPrice(info.stars);
        }
        lastSellPreview = total;

        if (backpackSummaryText != null)
            backpackSummaryText.text = "共 " + backpackView.Count + " 条 · 点 + 单条卖出";
        if (backpackPageText != null)
            backpackPageText.text = (backpackPage + 1) + "/" + pages;
        if (backpackSellLabel != null)
            backpackSellLabel.text = total > 0 ? ("卖出全部 +" + total) : "卖出全部";
    }

    private void SellAllFish()
    {
        if (lastSellPreview <= 0)
        {
            if (backpackTipText != null) backpackTipText.text = "背包是空的";
            return;
        }
        Send(Cmd.C2S_FISH_SELL, "all");
    }

    // ================================================================ 小工具

    /// <summary>面板内的按钮：min/max 是相对面板左下角的矩形（像素）。</summary>
    private Button MakePanelButton(Transform parent, string name, string label,
        Vector2 min, Vector2 max, Color bg, UnityEngine.Events.UnityAction action)
    {
        GameObject go = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(Button));
        go.transform.SetParent(parent, false);
        RectTransform rt = go.GetComponent<RectTransform>();
        rt.anchorMin = rt.anchorMax = Vector2.zero;
        rt.pivot = Vector2.zero;
        rt.offsetMin = min;
        rt.offsetMax = max;

        Image img = go.GetComponent<Image>();
        img.color = bg;
        img.raycastTarget = true;

        Text text = CreateMenuText(go.transform, "Label", label, 13, TextAnchor.MiddleCenter);
        SetRect(text.rectTransform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero,
            new Vector2(0.5f, 0.5f));

        Button button = go.GetComponent<Button>();
        button.targetGraphic = img;
        button.onClick.AddListener(action);
        return button;
    }

    // ---------------------------------------------------------------- 临时自测入口
    // 只有设置环境变量 LLGAME_AUTOTEST=1 才会触发，正常玩家启动不受影响。
    private void DebugAutoLogin()
    {
        Debug.Log("[SelfTest] 自动登录");
        OnLoginClick();
    }

    private void DebugOpenBestiary()
    {
        // 更新弹窗优先，别用图鉴盖住它（自测时也按真实优先级来）
        if (updatePanel != null && updatePanel.activeSelf) return;
        Debug.Log("[SelfTest] 自动打开图鉴");
        OpenBestiaryPanel();
    }
}
