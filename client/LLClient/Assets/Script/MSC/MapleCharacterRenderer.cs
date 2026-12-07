using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 按官服部位顺序叠层渲染 Maple 纸娃娃（Resources/MSC/Character 下 PNG）。
/// </summary>
[DisallowMultipleComponent]
[ExecuteAlways]
public class MapleCharacterRenderer : MonoBehaviour
{
    private const float MaplePixelsPerUnit = 100f;

    [SerializeField] private Image bodyImage;
    [SerializeField] private Image pantsImage;
    [SerializeField] private Image shoesImage;
    [SerializeField] private Image coatImage;
    [SerializeField] private Image weaponImage;
    [SerializeField] private Image hairImage;
    [SerializeField] private Image faceImage;

    // 官服纸娃娃层级：身体/衣服在下，头部皮肤居中，脸和头发在上。
    private static readonly string[] DrawOrder =
    {
        "weapon", "body", "arm", "shoes", "pants", "mail", "mailArm", "head", "face", "hair"
    };

    private const int HeadItemId = 12000;

    private void OnEnable()
    {
#if UNITY_EDITOR
        if (!Application.isPlaying)
            ApplyEditorPreview();
#endif
    }

#if UNITY_EDITOR
    private void ApplyEditorPreview()
    {
        var look = new MapleCharacterLook();
        look.SetDefault(false);
        Apply(look);
    }
#endif

    public void Apply(MapleCharacterLook look)
    {
        if (look == null) return;
        ClearPieces();
        var book = StandFrameBook.Instance;
        int bodyId = look.BodyId;
        if (!book.HasBody(bodyId))
            bodyId = 2000;

        var pending = new List<PendingPiece>();
        DrawItem(pending, book, bodyId);
        // 头部皮肤不在 Body/00002000 图集里，实际来自 Body/00012000。
        DrawItem(pending, book, HeadItemId);
        DrawItem(pending, book, look.GetSlot(4));
        DrawItem(pending, book, look.GetSlot(3));
        DrawItem(pending, book, look.GetSlot(2));
        DrawItem(pending, book, look.GetSlot(0));
        DrawItem(pending, book, look.GetSlot(1));
        DrawItem(pending, book, look.GetSlot(5));

        Vector2 bodyNavel = Vector2.zero;
        Vector2 bodyNeck = Vector2.zero;
        Vector2 armNavel = Vector2.zero;
        Vector2 armHand = Vector2.zero;
        Vector2 headNeck = Vector2.zero;
        Vector2 headBrow = Vector2.zero;
        bool hasHead = false;
        for (int i = 0; i < pending.Count; i++)
        {
            var piece = pending[i].piece;
            if (piece.role == "body")
            {
                bodyNavel = new Vector2(piece.mx, piece.my);
                bodyNeck = new Vector2(piece.nx, piece.ny);
            }
            else if (piece.role == "arm")
            {
                armNavel = new Vector2(piece.mx, piece.my);
                armHand = new Vector2(piece.nx, piece.ny);
            }
            else if (piece.role == "head" && !hasHead)
            {
                headNeck = new Vector2(piece.mx, piece.my);
                headBrow = new Vector2(piece.nx, piece.ny);
                hasHead = true;
            }
        }

        // 官服：map 是 origin 指向锚点的向量（y 向下）。身体 navel 放在父节点中心。
        Vector2 neck = new Vector2(-bodyNavel.x + bodyNeck.x, -bodyNavel.y + bodyNeck.y);
        Vector2 hand = new Vector2(-armNavel.x + armHand.x, -armNavel.y + armHand.y);
        // 脸/发型对齐头部的 brow，而不是身体 neck；否则五官会掉到胸口。
        Vector2 brow = hasHead
            ? new Vector2(neck.x - headNeck.x + headBrow.x, neck.y - headNeck.y + headBrow.y)
            : neck;
        for (int i = 0; i < pending.Count; i++)
            CreatePiece(pending[i], neck, hand, brow);
        SortPieces();
    }

    private struct PendingPiece
    {
        public Texture2D tex;
        public StandPiece piece;
    }

    private void DrawItem(List<PendingPiece> pending, StandFrameBook book, int itemId)
    {
        var entry = book.Get(itemId);
        if (entry == null) return;
        var tex = Resources.Load<Texture2D>(MakeCharCatalog.SpriteResourcePath(entry.folder, itemId));
        if (tex == null) return;
        tex.filterMode = FilterMode.Point;
        for (int i = 0; i < entry.pieces.Count; i++)
            pending.Add(new PendingPiece { tex = tex, piece = entry.pieces[i] });
    }

    private void CreatePiece(PendingPiece pending, Vector2 neck, Vector2 hand, Vector2 brow)
    {
        var piece = pending.piece;
        var tex = pending.tex;
        var go = new GameObject("Piece_" + piece.role, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        go.hideFlags = HideFlags.DontSave;
        go.transform.SetParent(transform, false);
        var img = go.GetComponent<Image>();
        img.raycastTarget = false;
        // 图集 y 与 Unity 贴图像素一致，原点在左下。宽高就是这张图的 size。
        var sprite = Sprite.Create(
            tex,
            new Rect(piece.x, piece.y, piece.w, piece.h),
            new Vector2(piece.px, piece.py),
            MaplePixelsPerUnit);
        sprite.hideFlags = HideFlags.DontSave;
        img.sprite = sprite;
        var map = new Vector2(piece.mx, piece.my);
        Vector2 originMaple;
        if (piece.anchor == "neck")
            originMaple = neck - map;
        else if (piece.anchor == "brow")
            originMaple = brow - map;
        else if (piece.anchor == "hand")
            originMaple = hand - map;
        else
            originMaple = -map;
        var rt = go.GetComponent<RectTransform>();
        var pivot = new Vector2(piece.px, piece.py);
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.pivot = pivot;
        rt.sizeDelta = new Vector2(piece.w, piece.h);
        rt.anchoredPosition = new Vector2(originMaple.x, -originMaple.y);
        rt.localScale = Vector3.one;
    }

    private void ClearPieces()
    {
        for (int i = transform.childCount - 1; i >= 0; i--)
        {
            var child = transform.GetChild(i);
            var image = child.GetComponent<Image>();
            if (image != null && image.sprite != null)
                DestroyNow(image.sprite);
            DestroyNow(child.gameObject);
        }
    }

    private void SortPieces()
    {
        var children = new List<Transform>();
        for (int i = 0; i < transform.childCount; i++)
            children.Add(transform.GetChild(i));
        children.Sort((a, b) => RoleRank(a.name).CompareTo(RoleRank(b.name)));
        for (int i = 0; i < children.Count; i++)
            children[i].SetSiblingIndex(i);
    }

    private static void DestroyNow(Object target)
    {
        if (target == null) return;
        if (Application.isPlaying)
            Destroy(target);
        else
            DestroyImmediate(target);
    }

    private static int RoleRank(string pieceName)
    {
        string role = pieceName.StartsWith("Piece_") ? pieceName.Substring(6) : pieceName;
        for (int i = 0; i < DrawOrder.Length; i++)
        {
            if (DrawOrder[i] == role) return i;
        }
        return 50;
    }

    public static void EnsureLayerImages(Transform root, MapleCharacterRenderer renderer)
    {
    }

    private static Image EnsureImage(Transform root, string name)
    {
        var t = root.Find(name);
        if (t == null)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            go.transform.SetParent(root, false);
            t = go.transform;
        }

        var img = t.GetComponent<Image>();
        img.raycastTarget = false;
        var rt = t.GetComponent<RectTransform>();
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0f);
        rt.pivot = new Vector2(0.5f, 0f);
        rt.anchoredPosition = Vector2.zero;
        rt.localScale = Vector3.one;
        return img;
    }
}

public class StandPiece
{
    public string role;
    public string anchor;
    public float x, y, w, h, px, py, mx, my, nx, ny;
}

public class StandEntry
{
    public string folder;
    public List<StandPiece> pieces = new List<StandPiece>();
}

public class StandFrameBook
{
    private static StandFrameBook _instance;
    private readonly Dictionary<int, StandEntry> _items = new Dictionary<int, StandEntry>();

    public static StandFrameBook Instance
    {
        get
        {
            if (_instance == null)
                _instance = Load();
            return _instance;
        }
    }

    public StandEntry Get(int itemId)
    {
        StandEntry entry;
        return _items.TryGetValue(itemId, out entry) ? entry : null;
    }

    public bool HasBody(int itemId)
    {
        var entry = Get(itemId);
        if (entry == null) return false;
        for (int i = 0; i < entry.pieces.Count; i++)
        {
            if (entry.pieces[i].role == "body") return true;
        }
        return false;
    }

    private static StandFrameBook Load()
    {
        var book = new StandFrameBook();
        var ta = Resources.Load<TextAsset>("MSC/Character/stand");
        if (ta == null)
        {
            Debug.LogWarning("[StandFrameBook] 缺少 Resources/MSC/Character/stand.json");
            return book;
        }

        var root = MiniJson.Parse(ta.text) as Dictionary<string, object>;
        if (root == null) return book;
        foreach (var kv in root)
        {
            int id;
            if (!int.TryParse(kv.Key, out id)) continue;
            var node = kv.Value as Dictionary<string, object>;
            if (node == null) continue;
            var entry = new StandEntry();
            object folder;
            if (node.TryGetValue("folder", out folder) && folder is string)
                entry.folder = (string)folder;
            object pieces;
            if (node.TryGetValue("pieces", out pieces) && pieces is List<object>)
            {
                foreach (var raw in (List<object>)pieces)
                {
                    var p = raw as Dictionary<string, object>;
                    if (p == null) continue;
                    entry.pieces.Add(new StandPiece
                    {
                        role = p.ContainsKey("role") ? p["role"] as string : "",
                        x = Num(p, "x"),
                        y = Num(p, "y"),
                        w = Num(p, "w"),
                        h = Num(p, "h"),
                        px = Num(p, "px"),
                        py = Num(p, "py"),
                        mx = Num(p, "mx"),
                        my = Num(p, "my"),
                        nx = Num(p, "nx"),
                        ny = Num(p, "ny"),
                        anchor = p.ContainsKey("anchor") ? p["anchor"] as string : "navel"
                    });
                }
            }
            book._items[id] = entry;
        }
        return book;
    }

    private static float Num(Dictionary<string, object> p, string key)
    {
        if (!p.ContainsKey(key) || p[key] == null) return 0f;
        object v = p[key];
        if (v is double) return (float)(double)v;
        if (v is long) return (float)(long)v;
        if (v is int) return (float)(int)v;
        return 0f;
    }
}

[System.Serializable]
public class MapleCharacterLook
{
    public bool female;
    public int faceId;
    public int hairId;
    public int coatId;
    public int pantsId;
    public int shoesId;
    public int weaponId;

    public int BodyId => MakeCharCatalog.DefaultBodyId(female);

    public int GetSlot(int slot)
    {
        switch (slot)
        {
            case 0: return faceId;
            case 1: return hairId;
            case 2: return coatId;
            case 3: return pantsId;
            case 4: return shoesId;
            case 5: return weaponId;
            default: return 0;
        }
    }

    public void SetSlot(int slot, int itemId)
    {
        switch (slot)
        {
            case 0: faceId = itemId; break;
            case 1: hairId = itemId; break;
            case 2: coatId = itemId; break;
            case 3: pantsId = itemId; break;
            case 4: shoesId = itemId; break;
            case 5: weaponId = itemId; break;
        }
    }

    public void SetDefault(bool isFemale)
    {
        female = isFemale;
        var cat = MakeCharCatalog.Instance;
        for (int s = 0; s < 6; s++)
        {
            var opts = cat.GetOptions(female, s);
            if (opts != null && opts.Count > 0)
                SetSlot(s, opts[0]);
        }
    }
}