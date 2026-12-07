using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 聊天频道：世界频道（所有人）+ GM 频道（只给白名单账号）。
///
/// 谁能看到 GM 频道由服务端判定：登录回包第 4 段为 "1" 才是 GM，
/// 普通玩家连 GM 按钮都不会建，也收不到 216 包。客户端这边只做表现，
/// 不能作为权限依据。
///
/// 两个频道各存一份聊天记录，切换时只换渲染源，不重建节点。
/// </summary>
public partial class GameClient
{
    private const int ChatChannelWorld = 0;
    private const int ChatChannelGm = 1;

    private int chatChannel = ChatChannelWorld;
    private bool isGmAccount;                 // 服务端下发的身份标记
    private readonly List<string> gmLines = new List<string>();   // 世界频道用原来的 lines
    private bool worldChannelFlag;            // 不在该频道时来了新消息
    private bool gmChannelFlag;
    private Button chatWorldTab;
    private Button chatGmTab;

    // ---------------------------------------------------------------- 频道数据

    /// <summary>登录成功时调用：重置频道、按身份决定要不要建频道栏。</summary>
    private void SetGmAccount(bool gm)
    {
        isGmAccount = gm;
        chatChannel = ChatChannelWorld;
        worldChannelFlag = false;
        gmChannelFlag = false;
        // 换账号时两边记录都清掉：GM 频道的内容绝不能留给下一个登录的人
        lines.Clear();
        gmLines.Clear();

        if (gm) BuildChatChannelTabs();
        else HideChatChannelTabs();

        RefreshChatTabs();
        RenderChannel();
    }

    /// <summary>追加一条消息到指定频道；正在看这个频道才重排文字。</summary>
    private void AppendToChannel(int channel, string line)
    {
        List<string> buf = ChannelLines(channel);
        buf.Add(line);
        while (buf.Count > MaxLines) buf.RemoveAt(0);

        if (channel == chatChannel)
        {
            RenderChannel();
        }
        else if (channel == ChatChannelGm)
        {
            gmChannelFlag = true;
            RefreshChatTabs();
        }
        else
        {
            worldChannelFlag = true;
            RefreshChatTabs();
        }
    }

    private List<string> ChannelLines(int channel)
    {
        return channel == ChatChannelGm ? gmLines : lines;
    }

    /// <summary>把当前频道的记录铺到聊天区。</summary>
    private void RenderChannel()
    {
        if (chatText == null) return;
        List<string> buf = ChannelLines(chatChannel);
        chatText.text = buf.Count == 0 ? "" : string.Join("\n", buf.ToArray());
        ScrollChatToBottom();
    }

    // ---------------------------------------------------------------- 切换

    private void SetChatChannel(int channel)
    {
        if (channel == ChatChannelGm && !isGmAccount) return;
        if (chatChannel == channel) return;

        chatChannel = channel;
        ClearChannelFlag(channel);

        RenderChannel();
        RefreshChatTabs();

        // 切完保持输入框焦点，接着打字就能发到新频道
        if (chatInput != null)
        {
            chatInput.ActivateInputField();
            chatInput.Select();
        }
    }

    /// <summary>进入某个频道就把它的新消息标记清掉。</summary>
    private void ClearChannelFlag(int channel)
    {
        if (channel == ChatChannelGm) gmChannelFlag = false;
        else worldChannelFlag = false;
        RefreshChatTabs();
    }

    // ---------------------------------------------------------------- 频道栏 UI

    /// <summary>
    /// 频道栏塞在顶部用户行的右边（UserText 只占 2%~62%）。
    /// 那块原本被心跳文字占着，所以把心跳往下挪一行给它让位。
    /// </summary>
    private void BuildChatChannelTabs()
    {
        if (chatPanel == null) return;

        // 心跳文字原位置 y = -14 起、高 68，正好压住频道栏；往下挪到第二行。
        if (heartbeatText != null)
        {
            SetRect(heartbeatText.rectTransform, new Vector2(0.64f, 1f), new Vector2(0.98f, 1f),
                new Vector2(0f, -78f), new Vector2(0f, -44f), new Vector2(0.5f, 1f));
        }

        if (chatWorldTab == null)
        {
            chatWorldTab = CreateChatTab(chatPanel.transform, "WorldTab", "世界",
                new Vector2(0.63f, 1f), new Vector2(0.81f, 1f),
                delegate { SetChatChannel(ChatChannelWorld); });
        }
        if (chatGmTab == null)
        {
            chatGmTab = CreateChatTab(chatPanel.transform, "GmTab", "GM",
                new Vector2(0.82f, 1f), new Vector2(1f, 1f),
                delegate { SetChatChannel(ChatChannelGm); });
        }
        chatWorldTab.gameObject.SetActive(true);
        chatGmTab.gameObject.SetActive(true);
    }

    private void HideChatChannelTabs()
    {
        if (chatWorldTab != null) chatWorldTab.gameObject.SetActive(false);
        if (chatGmTab != null) chatGmTab.gameObject.SetActive(false);
    }

    private Button CreateChatTab(Transform parent, string name, string label,
        Vector2 anchorMin, Vector2 anchorMax, UnityEngine.Events.UnityAction action)
    {
        GameObject go = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(Button));
        go.transform.SetParent(parent, false);
        RectTransform rt = go.GetComponent<RectTransform>();
        SetRect(rt, anchorMin, anchorMax,
            new Vector2(0f, -26f), new Vector2(-6f, -6f), new Vector2(0.5f, 1f));

        Image img = go.GetComponent<Image>();
        img.color = new Color(0.22f, 0.26f, 0.34f, 1f);
        img.raycastTarget = true;

        Text text = CreateMenuText(go.transform, "Label", label, 11, TextAnchor.MiddleCenter);
        SetRect(text.rectTransform, Vector2.zero, Vector2.one,
            Vector2.zero, Vector2.zero, new Vector2(0.5f, 0.5f));

        Button button = go.GetComponent<Button>();
        button.targetGraphic = img;
        button.onClick.AddListener(action);
        AssignMenuFont(go);
        return button;
    }

    private void RefreshChatTabs()
    {
        if (chatWorldTab == null) return;
        ApplyChatTab(chatWorldTab, chatChannel == ChatChannelWorld, worldChannelFlag,
            new Color(0.30f, 0.52f, 0.82f, 1f), "世界");
        if (chatGmTab != null)
            ApplyChatTab(chatGmTab, chatChannel == ChatChannelGm, gmChannelFlag,
                new Color(0.80f, 0.44f, 0.22f, 1f), "GM");
    }

    private static void ApplyChatTab(Button tab, bool active, bool unread, Color activeColor,
        string label)
    {
        if (tab == null) return;
        Image bg = tab.GetComponent<Image>();
        if (bg != null)
        {
            bg.color = active
                ? activeColor
                : (unread ? new Color(0.36f, 0.31f, 0.24f, 1f) : new Color(0.20f, 0.24f, 0.32f, 1f));
        }
        Text text = tab.GetComponentInChildren<Text>();
        if (text != null) text.text = unread ? label + " •" : label;
    }

    // ---------------------------------------------------------------- 收消息

    /// <summary>216：GM 频道消息，body = "名字|内容"。非 GM 收到也不显示。</summary>
    private void OnGmChat(string body)
    {
        if (!isGmAccount) return;

        int sep = body.IndexOf('|');
        if (sep <= 0) return;

        string who = body.Substring(0, sep);
        string text = body.Substring(sep + 1);
        AppendToChannel(ChatChannelGm, "[GM] " + who + ": " + text);
        NotifyPetNewMessage(who, "[GM] " + text);
    }

    /// <summary>发送时按当前频道选命令：GM 频道走 116，其余都走原来的世界聊天。</summary>
    private void SendChatByChannel(string msg)
    {
        if (chatChannel == ChatChannelGm && isGmAccount)
            Send(Cmd.C2S_GM_CHAT, msg);
        else
            Send(Cmd.C2S_CHAT, msg);
    }
}
