using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.UI;
using Cmd = GameClient.Cmd;

// 以当前地图为可见范围。坐标在网络上传 WZ 像素，只在显示层反转 Y。
internal sealed class MapOnline
{
    private sealed class Peer
    {
        public RectTransform root;
        public Canvas canvas;
        public MapleCharacterAnimator animator;
        public MapleCharacterRenderer doll;
        public string equipment;
        public Vector3 target;
        public Nameplate tag;
    }

    private sealed class Nameplate
    {
        public RectTransform root, bubble;
        public Text name, words;
        public float expires;
        public Transform actor;

        public void Say(string message)
        {
            words.text = message;
            int width = Mathf.Clamp(Mathf.CeilToInt(words.preferredWidth) + 18, 68, 234);
            words.rectTransform.sizeDelta = new Vector2(width - 14, 180);
            int height = Mathf.Clamp(Mathf.CeilToInt(words.preferredHeight) + 12, 30, 180);
            bubble.sizeDelta = new Vector2(width, height);
            words.rectTransform.sizeDelta = new Vector2(width - 14, height - 10);
            bubble.gameObject.SetActive(true);
            expires = Time.unscaledTime + Mathf.Clamp(message.Length * 0.14f, 4f, 10f);
        }
    }

    private readonly Dictionary<string, Peer> peers = new Dictionary<string, Peer>();
    private readonly RectTransform layer;
    private readonly GameMapView view;
    private readonly PlayerWalker walker;
    private readonly MapleCharacterAnimator animator;
    private readonly GameClient client;
    private readonly Font font;
    private readonly Camera camera;
    private readonly Nameplate local;
    private readonly Dictionary<int,List<int>> hits = new Dictionary<int,List<int>>();
    private readonly MapChat chat;
    private string self, previous;
    private int map = -1;
    private float nextSend, refresh, joinedAt;
    private bool receivedMobs;
    public bool Typing => chat.Typing;

    public MapOnline(GameClient client, GameMapView view, PlayerWalker walker, MapleCharacterAnimator animator,
        RectTransform hud, Font font, Camera camera)
    {
        this.client = client;
        this.view = view;
        this.walker = walker;
        this.animator = animator;
        this.font = font;
        this.camera = camera;
        layer = MapCashShop.Rect(hud, "PlayerNames", 0, 0, 0, 0);
        layer.anchorMin = Vector2.zero;
        layer.anchorMax = Vector2.one;
        local = Tag(walker.transform, client.MapName);
        chat = new MapChat(hud, font, client.Send);
    }

    private Nameplate Tag(Transform actor, string name)
    {
        var root = MapCashShop.Box(layer, "Nameplate", 0, 0, 96, 19, new Color(0,0,0,0.65f));
        root.GetComponent<Image>().raycastTarget = false;
        root.pivot = new Vector2(0.5f, 1);
        var label = MapChat.Label(root, name, font, 0, 0, 96, 19, 13, Color.white);
        float w = Mathf.Clamp(label.preferredWidth + 12, 44, 200);
        root.sizeDelta = label.rectTransform.sizeDelta = new Vector2(w, 19);
        var bubble = MapCashShop.Box(root, "ChatBalloon", 0, 0, 180, 32, new Color(1,1,1,0.96f));
        bubble.GetComponent<Image>().raycastTarget = false;
        bubble.anchorMin = bubble.anchorMax = new Vector2(0.5f,1);
        bubble.pivot = new Vector2(0.5f,0);
        bubble.anchoredPosition = new Vector2(0, 84);
        SkinBalloon(bubble);
        var words = MapChat.Label(bubble, "", font, 7, 5, 166, 22, 14, Color.black);
        words.horizontalOverflow = HorizontalWrapMode.Wrap;
        bubble.gameObject.SetActive(false);
        return new Nameplate { root=root, name=label, actor=actor, bubble=bubble, words=words };
    }

    // LLGame UI/ChatBalloon 第 2 套，九块分散在不同位置，按原始图集坐标拼接。
    private static void SkinBalloon(RectTransform bubble)
    {
        var atlas = Resources.Load<Texture2D>("MSC/UI/ChatBalloon");
        if (atlas == null) return;
        bubble.GetComponent<Image>().enabled = false;
        void Part(int x,int y,int w,int h,Vector2 min,Vector2 max,Vector2 lo,Vector2 hi)
        {
            var rt = MapCashShop.Rect(bubble,"Frame",0,0,0,0);
            rt.anchorMin = min;
            rt.anchorMax = max;
            rt.offsetMin = lo;
            rt.offsetMax = hi;
            var image = rt.gameObject.AddComponent<RawImage>();
            image.raycastTarget = false;
            image.texture = atlas;
            image.uvRect = new Rect((float)x/atlas.width,(float)y/atlas.height,(float)w/atlas.width,(float)h/atlas.height);
        }
        var sw = Vector2.zero;
        var se = Vector2.right;
        var nw = Vector2.up;
        var ne = Vector2.one;
        Part(692,252,12,14,sw,ne,6*ne,-6*ne);
        Part(352,178,6,6,nw,nw,-6*nw,6*se);
        Part(164,169,6,6,ne,ne,-6*ne,sw);
        Part(413,359,6,6,sw,sw,sw,6*ne);
        Part(460,109,6,6,se,se,-6*se,6*nw);
        Part(366,67,12,6,nw,ne,new Vector2(6,-6),-6*se);
        Part(454,505,12,6,sw,se,6*se,new Vector2(-6,6));
        Part(668,109,6,14,sw,nw,6*nw,new Vector2(6,-6));
        Part(665,147,6,14,se,ne,new Vector2(-6,6),-6*nw);
        var center = se * 0.5f;
        Part(690,223,13,13,center,center,new Vector2(-6,-9),new Vector2(7,4));
    }

    private void Place(Nameplate tag)
    {
        var pos = camera.WorldToViewportPoint(tag.actor.position);
        var rect = layer.rect;
        tag.root.anchoredPosition = new Vector2(pos.x*rect.width, (pos.y-1)*rect.height-3);
        if (tag.bubble.gameObject.activeSelf)
        {
            if (Time.unscaledTime >= tag.expires) tag.bubble.gameObject.SetActive(false);
            else
            {
                float half = tag.bubble.rect.width * 0.5f;
                float x = pos.x * rect.width;
                float offset = Mathf.Clamp(x, half, rect.width-half)-x;
                float head = 9f + 76f * rect.height / (camera.orthographicSize * 200f);
                tag.bubble.anchoredPosition = new Vector2(Mathf.Clamp(offset,-half+12,half-12),head);
            }
        }
    }

    public bool InputTick() => chat.Tick();
    public void CancelInput() => chat.Cancel();
    public void Message(string channel, string name, string text, string id = "", string target = "")
    {
        chat.Receive(channel, name, text, id == self, target);
        if (channel != "地图" && channel != "世界") return;
        if (id == self || (id.Length == 0 && name == client.MapName)) local.Say(text);
        else if (peers.TryGetValue(id, out var peer)) peer.tag.Say(text);
        else if (id.Length == 0)
            foreach (var p in peers.Values)
                if (p.tag.name.text == name) p.tag.Say(text);
    }

    private void Remove(string id)
    {
        if (!peers.TryGetValue(id, out var p)) return;
        UnityEngine.Object.Destroy(p.root.gameObject);
        UnityEngine.Object.Destroy(p.tag.root.gameObject);
        peers.Remove(id);
    }

    public void Leave(bool send = true)
    {
        if (send && map >= 0) client.Send(Cmd.C2S_MAP_STATE, "");
        foreach (string id in new List<string>(peers.Keys)) Remove(id);
        map = -1;
        previous = self = null;
        hits.Clear();
        local.bubble.gameObject.SetActive(false);
        chat.Cancel();
        nextSend = 0;
    }

    public void Tick(MapleCharacterLook look)
    {
        if (view.Map == null) return;
        if (map != view.Map.Data.mapId)
        {
            if (map >= 0) Leave();
            map = view.Map.Data.mapId;
            joinedAt = Time.unscaledTime;
            receivedMobs = false;
            for (int i = 0; i < view.Actors.Count; i++) BindMob(i);
        }
        if (!receivedMobs && Time.unscaledTime - joinedAt > 4f)
        {
            receivedMobs = true;
            foreach (var mob in view.Actors) mob.Offline();
            if (self == null) Message("系统","","未收到地图同步数据，请确认服务端已更新");
        }
        local.name.text = client.MapName;
        Place(local);
        foreach (var p in peers.Values)
        {
            p.root.position = Vector3.MoveTowards(p.root.position, p.target,
                Mathf.Max(3f, Vector3.Distance(p.root.position,p.target)*14f) * Time.unscaledDeltaTime);
            Place(p.tag);
        }
        if (Time.unscaledTime < nextSend && hits.Count == 0) return;
        nextSend = Time.unscaledTime + 0.09f;
        var pos = Vector2Int.RoundToInt(walker.Position);
        var payload = new StringBuilder().Append(map).Append('|').Append(pos.x).Append('|').Append(pos.y)
            .Append(walker.FacingRight ? "|1|" : "|0|").Append(animator.currentAction).Append('|').Append(look.female ? 1 : 0);
        for (int i = 0; i < MapleCharacterRenderer.SlotCount; i++)
            payload.Append(',').Append(look.wardrobe == null ? look.GetSlot(i) : look.wardrobe.VisibleSlot(look,i));
        string state = payload.ToString();
        if (state != previous || Time.unscaledTime >= refresh)
        {
            client.Send(Cmd.C2S_MAP_STATE, state);
            previous = state;
            refresh = Time.unscaledTime + 2f;
        }
        if (hits.Count > 0)
        {
            payload.Clear().Append(map);
            foreach (var pair in hits)
            {
                payload.Append('|').Append(pair.Key);
                foreach (var line in pair.Value) payload.Append(',').Append(line);
            }
            client.Send(Cmd.C2S_MAP_HIT, payload.ToString());
            hits.Clear();
        }
    }

    private void BindMob(int index)
    {
        if (view.Actors[index].reportHit != null) return;
        view.Actors[index].reportHit = damage =>
        {
            if (damage <= 0) return;
            if (!hits.TryGetValue(index, out var lines)) hits[index] = lines = new List<int>();
            lines.Add(damage);
        };
    }

    public void Packet(ushort cmd, string body)
    {
        if (cmd == Cmd.S2C_CHANNEL)
        {
            var msg = body.Split(new[]{'|'},5);
            if (msg.Length == 5) Message(msg[0],msg[2],msg[4],msg[1],msg[3]);
            return;
        }
        var f = body.Split('|');
        if (!int.TryParse(f[0], out int area) || map != area || view.Map?.Data.mapId != area) return;
        if (cmd == Cmd.S2C_MAP_SELF && f.Length == 2) self = f[1];
        if (cmd == Cmd.S2C_MAP_LEAVE && f.Length == 2) Remove(f[1]);
        if (cmd == Cmd.S2C_MAP_CONTACT && f.Length == 3 && int.TryParse(f[2], out int loss) && loss > 0)
        {
            if (self == f[1]) walker.ReceiveContact(loss, true);
            else if (peers.TryGetValue(f[1], out var peer)) view.ShowContact(peer.doll, loss);
            return;
        }
        if (cmd == Cmd.S2C_MAP_PEER && f.Length == 8) UpdatePeer(f);
        if (cmd == Cmd.S2C_MAP_MOBS && f.Length == view.Actors.Count + 1)
        {
            receivedMobs = true;
            for (int i = 0; i < view.Actors.Count; i++)
            {
                string[] v = f[i+1].Split(',');
                if (v.Length != 4 || !int.TryParse(v[0],out int x) || !int.TryParse(v[1],out int y) ||
                    !int.TryParse(v[3],out int hp)) continue;
                BindMob(i);
                view.Actors[i].SyncPosition(x,y,v[2]=="1",hp);
            }
        }
        if (cmd == Cmd.S2C_MAP_DAMAGE && f.Length == 5 && int.TryParse(f[1], out int slot)
            && slot >= 0 && slot < view.Actors.Count
            && int.TryParse(f[3],out int remaining))
        {
            var mob = view.Actors[slot];
            var values = f[2].Split(',');
            var lines = new int[values.Length];
            for (int i = 0; i < lines.Length; i++)
                if (!int.TryParse(values[i], out lines[i]) || lines[i] <= 0) return;
            view.ShowHits(mob.DamagePosition, lines);
            mob.SyncDamage(remaining, self == f[4]);
        }
    }

    private void UpdatePeer(string[] f)
    {
        if (f[1] == self || !int.TryParse(f[3], out int x) || !int.TryParse(f[4], out int y)) return;
        var target = new Vector3(x / GameMapView.PixelsPerUnit, -y / GameMapView.PixelsPerUnit, 0);
        if (!peers.TryGetValue(f[1], out var p))
        {
            var root = MapCashShop.Rect(view.transform, "RemotePlayer_" + f[1], 0, 0, 120, 120);
            root.pivot = Vector2.one * 0.5f;
            root.localScale = Vector3.one / GameMapView.PixelsPerUnit;
            root.position = target;
            var canvas = root.gameObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            p = new Peer { root=root, canvas=canvas, tag=Tag(root, f[2]),
                doll=root.gameObject.AddComponent<MapleCharacterRenderer>(),
                animator=root.gameObject.AddComponent<MapleCharacterAnimator>() };
            peers.Add(f[1],p);
        }
        p.tag.name.text = f[2];
        p.target = target;
        if ((target-p.root.position).sqrMagnitude > 9) p.root.position = target;
        p.canvas.sortingOrder = view.ActorOrderAt(x,y,-1);
        if (p.equipment != f[7])
        {
            string[] ids = f[7].Split(',');
            if (ids.Length != MapleCharacterRenderer.SlotCount + 1) return;
            var look = new MapleCharacterLook { female = ids[0]=="1" };
            for (int i=1; i<ids.Length; i++)
                if (int.TryParse(ids[i], out int id)) look.SetSlot(i-1,id);
            p.equipment = f[7];
            p.animator.Configure(look);
        }
        p.doll.SetFacing(f[5] != "1");
        string action = f[6];
        if (p.animator.currentAction != action && CharacterActionBook.Instance.FrameCount(action) > 0)
        {
            bool loop = action == "stand1" || action == "stand2" || action == "walk1" || action == "walk2" ||
                action == "ladder" || action == "rope" || action == "jump" || action == "prone" || action == "sit";
            p.animator.Play(action, loop);
        }
    }
}
