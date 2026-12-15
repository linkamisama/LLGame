using System;
using System.Collections;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// 改名：只改游戏内显示名（昵称），登录名不变。
/// 聊天、排行榜、玩家列表用的都是昵称；下次登录仍然用原来的账号名。
///
/// 协议：
///   115 客户端 -> 服务端：新昵称（1-16 个字，中文可以，禁 | 与控制字符）
///   215 服务端 -> 客户端："OK|新昵称" 或 "ERR|原因"
///
/// 密码、uid、金币、背包、图鉴都由服务端按 uid 保存，改昵称不动它们。
/// 游客（uid=0）没有账号记录，面板里直接提示去注册，不发请求。
/// </summary>
public partial class GameClient
{
    const float RenamePanelWidth = 380f;
    const float RenamePanelHeight = 250f;

    private GameObject renamePanel;
    private InputField renameInput;
    private Text renameStatusText;
    private Text renameCurrentText;
    private Coroutine renameFocusCoroutine;

    // 当前昵称与 uid：登录成功时记下来，改名成功后同步更新
    // （playerName 是显示名，不是登录名，不能拿去填登录框）
    private string playerName = "";
    private string playerUid = "";

    // ---------------------------------------------------------------- 打开 / 关闭

    /// <summary>右键菜单「改名…」。</summary>
    private void OpenRenamePanel()
    {
        HidePetMenu();
        HideBestiaryPanel();
        HideBackpackPanel();
        HideRankPanel();
        HideSettingsPanel();
        HideAboutPanel();
        if (renamePanel == null) BuildRenamePanel();
        if (renamePanel == null) return;

        renamePanel.SetActive(true);
        overlayOpenedFrame = Time.frameCount;
        overlayOpenedTime = Time.unscaledTime;
        RefreshRenameInfo();
        SetWindowMode(true, true);
        FocusRenameInput();
    }

    private void CloseRenamePanel()
    {
        if (HideRenamePanel()) SetWindowMode(true, true);
    }

    private bool HideRenamePanel()
    {
        if (renamePanel == null || !renamePanel.activeSelf) return false;
        if (renameFocusCoroutine != null)
        {
            StopCoroutine(renameFocusCoroutine);
            renameFocusCoroutine = null;
        }
        if (renameInput != null) renameInput.DeactivateInputField();
        renamePanel.SetActive(false);
        return true;
    }

    // ---------------------------------------------------------------- 面板构建

    private void BuildRenamePanel()
    {
        if (renamePanel != null || uiRoot == null) return;

        renamePanel = CreateOverlayPanel("RenamePanel", RenamePanelWidth, RenamePanelHeight);
        Transform root = renamePanel.transform;

        Text title = CreateMenuText(root, "Title", "修改昵称", 16, TextAnchor.MiddleLeft);
        SetRect(title.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f),
            new Vector2(16f, -38f), new Vector2(200f, -8f), new Vector2(0f, 1f));

        Image divider = CreateImage(root, "Divider", new Color(1f, 1f, 1f, 0.08f), false);
        SetRect(divider.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f),
            new Vector2(12f, -44f), new Vector2(-12f, -43f), new Vector2(0.5f, 1f));

        renameCurrentText = CreateMenuText(root, "Current", "当前昵称：—", 12, TextAnchor.MiddleLeft);
        renameCurrentText.color = new Color(0.66f, 0.86f, 1f, 1f);
        SetRect(renameCurrentText.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f),
            new Vector2(16f, -72f), new Vector2(-16f, -46f), new Vector2(0.5f, 1f));

        Text tip = CreateMenuText(root, "Tip",
            "只影响游戏内显示（聊天、排行榜、玩家列表）。登录名和密码不变，下次照旧用原账号登录。",
            11, TextAnchor.UpperLeft);
        tip.color = new Color(0.55f, 0.58f, 0.66f, 1f);
        tip.horizontalOverflow = HorizontalWrapMode.Wrap;
        SetRect(tip.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f),
            new Vector2(16f, -118f), new Vector2(-16f, -76f), new Vector2(0.5f, 1f));

        // 输入框：一张深色底 + InputField，文本和占位符都拉伸铺满
        Image field = CreateImage(root, "NameInput", new Color(0.06f, 0.07f, 0.09f, 1f), true);
        SetRect(field.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f),
            new Vector2(16f, -160f), new Vector2(-16f, -124f), new Vector2(0.5f, 1f));

        Text text = CreateMenuText(field.transform, "Text", "", 13, TextAnchor.MiddleLeft);
        text.supportRichText = false;
        text.horizontalOverflow = HorizontalWrapMode.Wrap;
        text.verticalOverflow = VerticalWrapMode.Truncate;
        SetRect(text.rectTransform, Vector2.zero, Vector2.one,
            new Vector2(10f, 2f), new Vector2(-10f, -2f), new Vector2(0.5f, 0.5f));

        Text placeholder = CreateMenuText(field.transform, "Placeholder",
            "1-16 个字，中文也可以", 13, TextAnchor.MiddleLeft);
        placeholder.color = new Color(1f, 1f, 1f, 0.28f);
        SetRect(placeholder.rectTransform, Vector2.zero, Vector2.one,
            new Vector2(10f, 2f), new Vector2(-10f, -2f), new Vector2(0.5f, 0.5f));

        InputField input = field.gameObject.AddComponent<InputField>();
        input.lineType = InputField.LineType.SingleLine;
        input.characterLimit = 16;
        input.textComponent = text;
        input.placeholder = placeholder;
        input.targetGraphic = field;
        input.onEndEdit.AddListener(OnRenameInputEndEdit);
        renameInput = input;

        renameStatusText = CreateMenuText(root, "Status", "", 11, TextAnchor.MiddleLeft);
        renameStatusText.color = new Color(0.58f, 0.62f, 0.70f, 1f);
        SetRect(renameStatusText.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f),
            new Vector2(16f, -192f), new Vector2(-16f, -164f), new Vector2(0.5f, 1f));

        MakePanelButton(root, "SaveButton", "保存",
            new Vector2(16f, 12f), new Vector2(120f, 44f),
            new Color(0.26f, 0.48f, 0.80f, 1f), SubmitRename);
        MakePanelButton(root, "CloseButton", "关闭",
            new Vector2(RenamePanelWidth - 120f, 12f), new Vector2(RenamePanelWidth - 16f, 44f),
            new Color(0.22f, 0.26f, 0.34f, 1f), CloseRenamePanel);

        AssignMenuFont(renamePanel);
        renamePanel.SetActive(false);
    }

    // ---------------------------------------------------------------- 交互

    /// <summary>打开时刷新一次：当前昵称、输入框是否可用、状态提示。</summary>
    private void RefreshRenameInfo()
    {
        bool guest = IsGuestAccount();

        if (renameCurrentText != null)
        {
            renameCurrentText.text = "当前昵称："
                + (string.IsNullOrEmpty(playerName) ? "—" : playerName)
                + (guest ? "（游客）" : "");
        }
        if (renameInput != null)
        {
            renameInput.text = "";
            renameInput.interactable = !guest;   // 游客没有账号可改，直接禁掉输入
        }
        SetRenameStatus(guest ? "游客模式不能改名，请先注册账号" : "输入新昵称后点保存（回车也能提交）", guest ? false : true);
    }

    /// <summary>
    /// 等一帧再聚焦：面板刚打开时窗口还在 SetWindowPos，立刻 Activate 会丢焦点。
    /// 聊天输入框当年也是这么处理的。
    /// </summary>
    private void FocusRenameInput()
    {
        if (renameFocusCoroutine != null) StopCoroutine(renameFocusCoroutine);
        renameFocusCoroutine = StartCoroutine(FocusRenameInputRoutine());
    }

    private IEnumerator FocusRenameInputRoutine()
    {
        yield return null;
        if (renameInput == null || !renameInput.interactable
            || !renameInput.gameObject.activeInHierarchy)
        {
            renameFocusCoroutine = null;
            yield break;
        }
        if (EventSystem.current != null)
            EventSystem.current.SetSelectedGameObject(renameInput.gameObject);
        renameInput.ActivateInputField();
        renameInput.Select();
        renameFocusCoroutine = null;
    }

    /// <summary>输入框结束编辑：只认回车，避免关闭面板时误提交。</summary>
    private void OnRenameInputEndEdit(string value)
    {
        if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter))
            SubmitRename();
    }

    private void SubmitRename()
    {
        if (!loggedIn) return;
        if (IsGuestAccount())
        {
            SetRenameStatus("游客模式不能改名，请先注册账号", false);
            return;
        }

        string name = renameInput != null ? renameInput.text.Trim() : "";
        if (!IsValidNickname(name))
        {
            SetRenameStatus("昵称需 1-16 个字，不能用竖线、冒号或控制字符", false);
            return;
        }
        if (name == playerName)
        {
            SetRenameStatus("新昵称和当前一样，不用改", false);
            return;
        }

        SetRenameStatus("正在提交…", true);
        Send(Cmd.C2S_RENAME, name);
    }

    /// <summary>215 回包："OK|新昵称" 或 "ERR|原因"。</summary>
    private void OnRenameResponse(string body)
    {
        if (string.IsNullOrEmpty(body)) return;

        if (body.StartsWith("OK|", StringComparison.Ordinal))
        {
            playerName = body.Substring(3).Trim();
            UpdateChatUserLabel();
            if (renameCurrentText != null) renameCurrentText.text = "当前昵称：" + playerName;
            if (renameInput != null)
            {
                renameInput.text = "";
                renameInput.DeactivateInputField();
            }
            if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);
            SetRenameStatus("已改名为 " + playerName, true);
            Append("[系统] 昵称已改为 " + playerName);
            return;
        }

        string reason = body.StartsWith("ERR|", StringComparison.Ordinal)
            ? body.Substring(4)
            : body;
        SetRenameStatus(RenameErrorText(reason), false);
    }

    private void SetRenameStatus(string msg, bool normal)
    {
        if (renameStatusText == null) return;
        renameStatusText.text = msg ?? "";
        renameStatusText.color = normal
            ? new Color(0.58f, 0.62f, 0.70f, 1f)
            : new Color(1f, 0.62f, 0.45f, 1f);
    }

    /// <summary>把服务端的英文原因翻成能看懂的一句话。</summary>
    private static string RenameErrorText(string reason)
    {
        if (reason == null) return "改名失败，请稍后再试";
        if (reason.StartsWith("invalid nickname", StringComparison.Ordinal))
            return "昵称需 1-16 个字，不能用竖线、冒号或控制字符";
        if (reason == "guest account cannot rename")
            return "游客模式不能改名，请先注册账号";
        if (reason == "storage error")
            return "服务器保存失败，稍后再试";
        if (reason.StartsWith("too frequent", StringComparison.Ordinal))
            return "改得太频繁了，等几秒再试";
        if (reason == "not_logged_in")
            return "登录状态已失效，请重新登录";
        if (reason == "no_character")
            return "该账号还没有角色，请先创角";
        return "改名失败：" + reason;
    }

    private bool IsGuestAccount()
    {
        return string.IsNullOrEmpty(playerUid) || playerUid == "0" || playerUid == "?";
    }

    /// <summary>
    /// 昵称规则与服务端一致：1-16 个字（中文算 1 个），首尾不能是空格，
    /// 禁竖线（协议/存档分隔符）与控制字符。昵称不与登录名绑定，不查重。
    /// </summary>
    private static bool IsValidNickname(string s)
    {
        if (string.IsNullOrEmpty(s)) return false;
        if (s.Length > 16) return false;
        if (s[0] == ' ' || s[s.Length - 1] == ' ') return false;
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (c == '|' || c == ':' || c == '\n' || c == '\r' || c == '\t') return false;
            if (char.IsControl(c)) return false;
        }
        return true;
    }

    /// <summary>聊天条顶部那行「玩家: 名字 uid=xx」，改名后要跟着换。</summary>
    private void UpdateChatUserLabel()
    {
        if (chatUserText == null) return;
        string uid = string.IsNullOrEmpty(playerUid) ? "?" : playerUid;
        chatUserText.text = "玩家: " + playerName + "   uid=" + uid;
    }
}
