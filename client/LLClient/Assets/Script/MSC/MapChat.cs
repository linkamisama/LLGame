using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

internal sealed class MapChat
{
    private static readonly string[] Channels = { "全部", "地图", "世界", "密语", "好友", "队伍", "公会", "联盟", "系统" };
    private static readonly string[] Colors = { "FFFFFF","FFFFFF","FFE980","FFADDF","FFBB87","90D8FF","ABEE92","C4AEFF","ADD4DE" };
    private readonly Action<ushort,string> send;
    private readonly Text[] tabs = new Text[Channels.Length];
    private readonly bool[] unread = new bool[Channels.Length];
    private readonly List<KeyValuePair<int,string>> history = new List<KeyValuePair<int,string>>();
    private readonly InputField input;
    private readonly Text transcript, destination, hint;
    private readonly ScrollRect scroll;
    private readonly RectTransform panel;
    private readonly GameObject body;
    private readonly Font font;
    private int filter, channel = 1;
    private string partner = "", lastWhisper = "";
    private int closeFrame = -1;
    private bool collapsed;
    public bool Typing => input.isFocused || EventSystem.current?.currentSelectedGameObject == input.gameObject;

    internal static Text Label(Transform parent, string value, Font font, float x, float y, float w, float h, int size, Color color)
    {
        var label = MapCashShop.Rect(parent, "Text", x, y, w, h).gameObject.AddComponent<Text>();
        label.font = font;
        label.fontSize = size;
        label.color = color;
        label.text = value;
        label.raycastTarget = false;
        label.supportRichText = false;
        label.alignment = TextAnchor.MiddleCenter;
        return label;
    }

    private Text ButtonAt(Transform parent, string title, float x, float y, float w, float h, Action click)
    {
        var rect = MapCashShop.Box(parent, "ChatButton", x,y,w,h,new Color32(47,74,99,240));
        var button = rect.gameObject.AddComponent<Button>();
        button.targetGraphic = rect.GetComponent<Image>();
        button.navigation = new Navigation { mode = Navigation.Mode.None };
        button.onClick.AddListener(() => click());
        return Label(rect,title,font,0,0,w,h,13,Color.white);
    }

    public MapChat(RectTransform hud, Font font, Action<ushort,string> send)
    {
        this.font = font;
        this.send = send;
        panel = MapCashShop.Rect(hud,"MapChat",0,0,436,174);
        panel.anchorMin = panel.anchorMax = panel.pivot = Vector2.zero;
        panel.anchoredPosition = new Vector2(10,48);
        body = MapCashShop.Box(panel,"History",0,0,436,142,new Color(0.025f,0.05f,0.09f,0.72f)).gameObject;
        for (int i=0; i<tabs.Length; i++)
        {
            int index = i;
            tabs[i] = ButtonAt(body.transform, Channels[i], 2+i*48,2,47,23,() => Switch(index));
        }

        var viewport = MapCashShop.Box(body.transform,"Messages",5,28,426,110,Color.clear);
        viewport.gameObject.AddComponent<RectMask2D>();
        scroll = viewport.gameObject.AddComponent<ScrollRect>();
        scroll.viewport = viewport;
        scroll.horizontal = false;
        scroll.scrollSensitivity = 24;
        scroll.movementType = ScrollRect.MovementType.Clamped;
        transcript = Label(viewport,"",font,0,0,422,110,14,Color.white);
        transcript.alignment = TextAnchor.LowerLeft;
        transcript.supportRichText = true;
        transcript.verticalOverflow = VerticalWrapMode.Overflow;
        scroll.content = transcript.rectTransform;
        destination = ButtonAt(panel,"地图",0,144,87,28,() => Switch(channel % 7 + 1));
        var box = MapCashShop.Box(panel,"Input",89,144,236,28,new Color32(245,248,251,245));
        input = box.gameObject.AddComponent<InputField>();
        input.targetGraphic = box.GetComponent<Image>();
        input.textComponent = Label(box,"",font,5,0,226,28,14,Color.black);
        input.textComponent.alignment = TextAnchor.MiddleLeft;
        input.textComponent.horizontalOverflow = HorizontalWrapMode.Overflow;
        hint = Label(box,"回车聊天   /帮助",font,5,0,226,28,13,new Color32(86,99,116,255));
        hint.alignment = TextAnchor.MiddleLeft;
        input.placeholder = hint;
        input.characterLimit = 135;
        input.lineType = InputField.LineType.SingleLine;
        input.onSubmit.AddListener(_ => Submit());
        ButtonAt(panel,"发送",327,144,51,28,Submit);
        ButtonAt(panel,"?",380,144,26,28,Help);
        ButtonAt(panel,"±",408,144,28,28,() => Collapse(!collapsed));
        Redraw();
    }

    private void Collapse(bool value)
    {
        collapsed = value;
        body.SetActive(!value);
    }

    private void Help()
    {
        Switch(0);
        Receive("系统","","/w 角色名 内容 发送密语，/r 内容 回复。选择好友、队伍、公会或联盟，输入 /邀请 角色名、/接受、/拒绝、/成员、/退出。移除好友用 /退出 角色名。/清屏 清除聊天记录。",false,"");
    }

    private void Switch(int index)
    {
        Collapse(false);
        filter = index;
        if (index > 0 && index < 8) channel = index;
        if (index == 3 && lastWhisper.Length > 0) partner = lastWhisper;
        if (index == 0) Array.Clear(unread,0,unread.Length);
        unread[index] = false;
        Redraw();
    }

    public void Receive(string kind, string name, string text, bool mine, string target)
    {
        int index = Array.IndexOf(Channels,kind);
        if (index <= 0) return;
        if (index == 3)
        {
            if (!mine) lastWhisper = name;
            name = mine ? "发给 " + target : "来自 " + name;
        }
        string line = "[" + kind + "] " + (name.Length > 0 ? name + "：": "") + text;
        line = line.Replace("<","＜").Replace(">","＞").Replace("\r"," ").Replace("\n"," ");
        history.Add(new KeyValuePair<int,string>(index,"<color=#" + Colors[index] + ">" + line + "</color>"));
        if (history.Count > 120) history.RemoveAt(0);
        if (filter != 0 && filter != index && index != 8) unread[index] = true;
        if (index == 3 && !mine) Collapse(false);
        Redraw();
    }

    private void Redraw()
    {
        var lines = new List<string>();
        foreach (var row in history)
            if (filter == 0 || filter == row.Key || row.Key == 8) lines.Add(row.Value);
        transcript.text = string.Join("\n",lines);
        float height = Mathf.Max(110,transcript.preferredHeight + 4);
        transcript.rectTransform.sizeDelta = new Vector2(422,height);
        scroll.StopMovement();
        transcript.rectTransform.anchoredPosition = new Vector2(0,height-110);
        for (int i=0; i<tabs.Length; i++)
        {
            tabs[i].text = Channels[i] + (unread[i] ? "•" : "");
            tabs[i].color = i == filter ? Color.yellow : unread[i] ? Color.cyan : Color.white;
        }
        destination.text = channel == 3 && partner.Length > 0 ? "→" + partner : Channels[channel];
        hint.text = channel == 3 ? "角色名 内容，或 /r 回复" : "回车聊天   /帮助";
    }

    public void Cancel()
    {
        if (Typing) { input.DeactivateInputField(); EventSystem.current?.SetSelectedGameObject(null); }
        closeFrame = Time.frameCount;
    }

    public bool Tick()
    {
        if (closeFrame == Time.frameCount) return true;
        if (Typing)
        {
            if (Input.GetKeyDown(KeyCode.Escape)) Cancel();
            return true;
        }
        if (!Input.GetKeyDown(KeyCode.Return) && !Input.GetKeyDown(KeyCode.KeypadEnter)) return false;
        Collapse(false);
        input.Select();
        input.ActivateInputField();
        return true;
    }

    private void Submit()
    {
        if (!string.IsNullOrEmpty(Input.compositionString)) return;
        string message = input.text.Trim();
        input.text = "";
        Cancel();
        if (message == "") return;
        if (message == "/帮助" || message == "/?") { Help(); return; }
        if (message == "/清屏") { history.Clear(); Redraw(); return; }
        string target = "";
        if (message.StartsWith("/w ") || message.StartsWith("/密语 "))
        {
            message = message.Substring(message.IndexOf(' ')+1).Trim();
            Switch(3);
            partner = "";
        }
        else if (message.StartsWith("/r "))
        {
            if (lastWhisper == "") { Receive("系统","","还没有收到密语",false,""); return; }
            partner = lastWhisper;
            message = message.Substring(3).Trim();
            Switch(3);
        }
        if (channel == 3)
        {
            if (partner.Length == 0)
            {
                int sep = message.IndexOf(' ');
                if (sep <= 0) { Receive("系统","","用 /w 角色名 内容 发密语",false,""); return; }
                partner = message.Substring(0,sep);
                message = message.Substring(sep+1).Trim();
            }
            target = partner;
        }
        else if (channel >= 4 && (message.StartsWith("/邀请 ") || message.StartsWith("/退出 ")))
        {
            int sep = message.IndexOf(' ');
            target = message.Substring(sep+1).Trim();
            message = message.Substring(0,sep);
        }
        if (target.Contains("|") || message.Length == 0) return;
        if (filter == 8) Switch(channel);
        if (channel == 2) send(GameClient.Cmd.C2S_CHAT, message);
        else send(GameClient.Cmd.C2S_CHANNEL, Channels[channel]+"|"+target+"|"+message);
        Redraw();
    }
}
