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

    // 官服纸娃娃层级：从底到顶。涵盖创建角色 6 槽位之外的装备部位。
    // 动作帧的 z 层决定遮挡，挂点仍按部件的原始 role 解算。
    private static readonly string[] DrawOrder =
    {
        "characterStart", "backWing", "backHair", "backHairBelowCap", "backHairBelowCapNarrow",
        "backHairBelowCapWide", "backCape", "cape", "backHairOverCape", "hairBelowBody",
        "capeBelowBody", "capBelowBody", "capAccessoryBelowBody", "shieldBelowBody", "shield",
        "backWeapon", "backWeaponOverShield", "mailChestBelowBody", "weaponBelowBody", "body", "backBody",
        "pantsBelowShoes", "backPantsBelowShoes", "shoes", "backShoes", "mailChestBelowPants",
        "backMailChestBelowPants", "pants", "backPants", "shoesOverPants", "pantsOverShoesBelowMailChest",
        "backPantsOverShoesBelowMailChest", "mail", "mailChest", "backMailChest", "pantsOverMailChest",
        "backPantsOverMailChest", "mailChestOverPants", "backMailChestOverPants", "shoesTop", "mailChestTop",
        "mailChestOverHighest", "weaponOverBody", "handBelowWeapon", "gloveBelowWeapon",
        "weaponBelowArm", "weapon", "arm", "armBelowHead", "armBelowHeadOverMailChest",
        "gloveBelowMailArm", "gloveWristBelowMailArm", "mailArm", "mailArmBelowHead",
        "mailArmBelowHeadOverMailChest", "weaponOverArm", "glove", "backGlove", "gloveWrist",
        "hand", "lHand", "rHand", "lWrist", "rWrist", "lGlove", "rGlove", "weaponOverHand",
        "gloveOverBody", "gloveWristOverBody", "gloveOverHand", "weaponOverGlove", "backWeaponOverGlove",
        "weaponWristOverGlove", "gloveBelowHead", "gloveWristBelowHead", "head", "backHead",
        "accessoryFaceBelowFace", "face", "accessoryFace", "hair", "hairShade", "hairOverHead",
        "accessoryFaceOverFaceBelowCap", "accessoryEye", "capBelowAccessory", "cap", "backCap",
        "capOverHair", "backCapOverHair", "backCapAccessory", "accessoryEar", "backAccessoryEar",
        "accessoryEyeOverCap", "accessory", "ring", "capeOverHead", "backWeaponOverHead", "shieldOverHair",
        "armOverHairBelowWeapon", "mailArmOverHairBelowWeapon", "armOverHair", "handOverHair",
        "mailArmOverHair", "gloveArmOverHair", "gloveOverHead", "gloveOverHair", "gloveWristOverHair",
        "weaponArmOverHair", "characterEnd"
    };

    // 纸娃娃槽位编号：0-5 与创建角色界面一致（历史编号，勿改），6+ 为装备槽。
    public const int SlotFace = 0, SlotHair = 1, SlotCoat = 2, SlotPants = 3, SlotShoes = 4, SlotWeapon = 5;
    public const int SlotCap = 6, SlotCape = 7, SlotGlove = 8, SlotShield = 9, SlotLongcoat = 10;
    public const int SlotAccessory = 11, SlotRing = 12;
    public const int SlotCount = 13;

    private const int HeadItemId = 12000;

    [Header("朝向")]
    [SerializeField] private bool facingRight = true;

    public bool FacingRight => facingRight;

    /// <summary>
    /// 本节点原点就是角色 WZ origin（脚下/地面点）：所有部件按 origin 摆放，stand1 换帧时脚底不会上下漂。
    /// 施法特效/弹道直接放在本地零点即可（不需要再加偏移）。
    /// </summary>
    public Vector2 OriginOffset => Vector2.zero;

    /// <summary>当前帧的右手位置（节点本地单位，y 向上为正）；弹道/飞行物从手部起手。</summary>
    public Vector2 HandOffset { get; private set; }

    /// <summary>当前帧是否解析出了手部锚点（有 arm / body map.hand / 邻近帧可借）。</summary>
    public bool HasHand { get; private set; }

    private void OnEnable()
    {
#if UNITY_EDITOR
        if (!Application.isPlaying)
            ApplyEditorPreview();
#endif
    }

    /// <summary>左右朝向：镜像根节点，等价于原版对 x 坐标取负。</summary>
    public void SetFacing(bool right)
    {
        facingRight = right;
        ApplyFacing();
    }

    private void ApplyFacing()
    {
        var s = transform.localScale;
        s.x = Mathf.Abs(s.x) * (facingRight ? 1f : -1f);
        transform.localScale = s;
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
        Apply(look, "stand1", 0);
    }

    public void Apply(MapleCharacterLook look, string action, int frame)
    {
        if (look == null) return;
        ClearPieces();
        var standBook = StandFrameBook.Instance;
        var actionBook = CharacterActionBook.Instance;
        // 双手武器、长柄和弩有独立的待机/走路帧，整套纸娃娃一起切换。
        if ((action == "stand1" || action == "walk1") && look.weaponId > 0)
        {
            string alternate = action == "stand1" ? "stand2" : "walk2";
            if (actionBook.Get(look.weaponId, action, 0) == null &&
                actionBook.Get(look.weaponId, alternate, 0) != null) action = alternate;
        }
        bool transformed = actionBook.Pose(action, frame, out var offset, out var rotation, out var scale);
        // 技能动作（alert2/brandish1/...）先解析到真正带图的 base 动作。
        string baseAction;
        int baseFrame;
        if (actionBook.TryResolve(action, frame, out baseAction, out baseFrame))
        {
            action = baseAction;
            frame = baseFrame;
        }
        int bodyId = look.BodyId;
        if (actionBook.Get(bodyId, "stand1", 0) == null && standBook.Get(bodyId) == null)
            bodyId = 2000;

        var pending = new List<PendingPiece>();
        DrawItem(pending, standBook, actionBook, action, frame, bodyId);
        // 头部皮肤不在 Body/00002000 图集里，实际来自 Body/00012000。
        DrawItem(pending, standBook, actionBook, action, frame, HeadItemId);
        // 按层级从底到顶取物品；同 role 的部件靠稳定排序保持这里的先后。
        int[] drawSlots =
        {
            SlotCape, SlotShield, SlotShoes, SlotPants, SlotCoat, SlotLongcoat,
            SlotGlove, SlotWeapon, SlotFace, SlotHair, SlotCap, SlotAccessory, SlotRing
        };
        for (int i = 0; i < drawSlots.Length; i++)
        {
            int slot = drawSlots[i];
            int id = look.wardrobe != null ? look.wardrobe.VisibleSlot(look, slot) : look.GetSlot(slot);
            DrawItem(pending, standBook, actionBook, action, frame, id, slot == SlotWeapon ? look.weaponId : 0);
        }

        Vector2 bodyNavel = Vector2.zero;
        Vector2 bodyNeck = Vector2.zero;
        Vector2 armNavel = Vector2.zero;
        Vector2 armHand = Vector2.zero;
        Vector2 bodyHandMap = Vector2.zero;
        Vector2 headNeck = Vector2.zero;
        Vector2 headBrow = Vector2.zero;
        Vector2 headEar = Vector2.zero;
        bool hasHead = false;
        bool hasArm = false;
        bool hasBody = false;
        bool hasBodyHand = false;
        for (int i = 0; i < pending.Count; i++)
        {
            var piece = pending[i].piece;
            if (piece.role == "body")
            {
                bodyNavel = new Vector2(piece.mx, piece.my);
                bodyNeck = new Vector2(piece.nx, piece.ny);
                hasBody = true;
                // 手臂画进身体贴图的帧（如 swingOF/0..2）会带 WZ map/hand，手部位置以它为准。
                if (piece.hasHand)
                {
                    bodyHandMap = new Vector2(piece.hx, piece.hy);
                    hasBodyHand = true;
                }
            }
            else if (piece.role == "arm")
            {
                armNavel = new Vector2(piece.mx, piece.my);
                armHand = new Vector2(piece.nx, piece.ny);
                hasArm = true;
            }
            else if (piece.role == "head" && !hasHead)
            {
                headNeck = new Vector2(piece.mx, piece.my);
                headBrow = new Vector2(piece.nx, piece.ny);
                headEar = new Vector2(piece.ex, piece.ey);
                hasHead = true;
            }
        }

        // 官服：map 是 origin 指向锚点的向量（y 向下）。原版角色在世界里的位置就是 WZ origin（脚下），
        // 所以这里把 body 的 navel 从节点中心挪开，让 origin 落在节点原点上：
        // 这样 stand1 换帧时（navel 每帧会上下变一点）脚底钉住不动，和原版一致。
        Vector2 origin = hasBody ? new Vector2(-bodyNavel.x, bodyNavel.y) : Vector2.zero;
        Vector2 neck = new Vector2(-bodyNavel.x + bodyNeck.x, -bodyNavel.y + bodyNeck.y);
        // RQ-003：缺手臂的帧不再把手偏移塌成 (0,0)，否则武器会飘到身体中心且不跟动作。
        // 1) 本帧有 arm → 用本帧偏移
        // 2) 本帧无 arm 但 body 带 map/hand（手臂画进身体贴图）→ 用身体的手部偏移，且不再补画手臂
        // 3) 本帧无 arm、同动作其它帧有 → 取最近有效帧的偏移并补画那条手臂（如 walk1/0）
        Vector2 hand;
        bool handValid;
        if (hasArm)
        {
            hand = new Vector2(-armNavel.x + armHand.x, -armNavel.y + armHand.y);
            handValid = true;
        }
        else if (hasBodyHand)
        {
            hand = new Vector2(-bodyNavel.x + bodyHandMap.x, -bodyNavel.y + bodyHandMap.y);
            handValid = true;
        }
        else
        {
            handValid = TryFindArmHandOffset(actionBook, bodyId, action, frame, out hand, out StandEntry armDonor);
            // 该帧原始数据缺 arm 部件（如 walk1/0）：借用最近帧的 arm 一起画出来。
            if (armDonor != null)
                AddArmFromEntry(pending, armDonor, bodyId);
        }
        // 手部锚点给弹道用：飞行物从手/武器位置起手，而不是脚下。锚点相对节点原点（=origin）。
        HasHand = handValid;
        if (handValid) HandOffset = new Vector2(hand.x, -hand.y) - origin;
        // 脸/发型对齐头部的 brow，而不是身体 neck；否则五官会掉到胸口。
        Vector2 brow = hasHead
            ? new Vector2(neck.x - headNeck.x + headBrow.x, neck.y - headNeck.y + headBrow.y)
            : neck;
        // 耳饰等 ear 锚点部件对齐头部的 ear。
        Vector2 ear = hasHead
            ? new Vector2(neck.x - headNeck.x + headEar.x, neck.y - headNeck.y + headEar.y)
            : neck;
        bool turned = pending.Exists(p => p.piece.layer == "backHead" || p.piece.layer == "backBody");
        for (int i = 0; i < pending.Count; i++)
        {
            if (turned && pending[i].piece.role == "face") continue;
            CreatePiece(pending[i], neck, hand, brow, ear, handValid, origin);
        }
        // 以脚底为原点变换整套纸娃娃。地图碰撞、头顶标签和施法特效不参与。
        if (transformed)
        {
            Vector2 TransformPoint(Vector2 p) => offset + (Vector2)(rotation * Vector3.Scale(scale, p));
            foreach (Transform child in transform)
            {
                if (!(child is RectTransform part) || !part.name.StartsWith("Piece_")) continue;
                part.anchoredPosition = TransformPoint(part.anchoredPosition);
                part.localRotation = rotation;
                part.localScale = scale;
            }
            if (HasHand) HandOffset = TransformPoint(HandOffset);
        }
        SortPieces();
        ApplyFacing();
    }

    /// <summary>
    /// RQ-003：在同动作内向外找最近一帧带 arm 部件的帧，取其手偏移（hand - navel）。
    /// 找不到返回 false，调用方把 hand 锚点按 navel 语义摆放。
    /// donor 返回带 arm 的那一帧，供调用方补齐缺失的 arm 部件。
    /// </summary>
    private static bool TryFindArmHandOffset(CharacterActionBook book, int itemId,
        string action, int frame, out Vector2 hand, out StandEntry donor)
    {
        hand = Vector2.zero;
        donor = null;
        int count = book.FrameCount(action);
        if (count <= 1) return false;

        for (int step = 1; step < count; step++)
        {
            for (int side = 0; side < 2; side++)
            {
                int probe = side == 0 ? frame + step : frame - step;
                if (probe < 0 || probe >= count || probe == frame) continue;

                var entry = book.Get(itemId, action, probe);
                if (entry == null) continue;

                Vector2 navel = Vector2.zero;
                Vector2 handPoint = Vector2.zero;
                bool found = false;
                for (int i = 0; i < entry.pieces.Count; i++)
                {
                    var piece = entry.pieces[i];
                    if (piece.role != "arm") continue;
                    navel = new Vector2(piece.mx, piece.my);
                    handPoint = new Vector2(piece.nx, piece.ny);
                    found = true;
                }
                if (!found) continue;

                hand = new Vector2(-navel.x + handPoint.x, -navel.y + handPoint.y);
                donor = entry;
                return true;
            }
        }
        return false;
    }

    /// <summary>把 donor 帧里的 arm 部件连同贴图加入绘制队列。</summary>
    private void AddArmFromEntry(List<PendingPiece> pending, StandEntry entry, int itemId)
    {
        var tex = Resources.Load<Texture2D>(MakeCharCatalog.SpriteResourcePath(entry.folder, itemId));
        if (tex == null) return;
        tex.filterMode = FilterMode.Point;
        for (int i = 0; i < entry.pieces.Count; i++)
        {
            if (entry.pieces[i].role == "arm")
                pending.Add(new PendingPiece { tex = tex, piece = entry.pieces[i] });
        }
    }

    private struct PendingPiece
    {
        public Texture2D tex;
        public StandPiece piece;
        // 排序/命名用角色覆盖：头发只有后层时把它提到头发层，避免背面帧整头变秃。
        public string roleOverride;
    }

    private void DrawItem(List<PendingPiece> pending, StandFrameBook standBook,
        CharacterActionBook actionBook, string action, int frame, int itemId, int weaponId = 0)
    {
        if (itemId <= 0) return;
        StandEntry entry = null;
        if (itemId / 10000 == 170)
        {
            string family = (weaponId / 10000 % 100) + "/";
            entry = actionBook.Get(itemId, family + action, frame)
                ?? actionBook.Get(itemId, action, frame);
            // 点装没有对应攻击姿势时沿用实装，不拿站立图代替刺击。
            if (entry == null && weaponId > 0 && action != "stand1" && action != "stand2")
                itemId = weaponId;
        }
        entry = entry ?? actionBook.Get(itemId, action, frame);
        if (entry == null && (action == "ladder" || action == "rope"))
            entry = actionBook.Get(itemId, "backDefault", 0);
        if (entry == null) entry = actionBook.Get(itemId, action, 0);
        if (entry == null) entry = actionBook.Get(itemId, "default", 0);
        // 全部装备是按需加载的，某些动作没图：退回这件装备自己的站立帧，别整件消失。
        if (entry == null) entry = actionBook.Get(itemId, "stand1", 0);
        if (entry == null) entry = actionBook.Get(itemId, "stand2", 0);
        // 少数装备（部分现金武器/鞋）没有 stand1 帧，用 walk1 兜底，至少能看见。
        if (entry == null) entry = actionBook.Get(itemId, "walk1", 0);
        if (entry == null) entry = actionBook.Get(itemId, "walk2", 0);
        if (entry == null) entry = standBook.Get(itemId);
        if (entry == null) return;

        var tex = Resources.Load<Texture2D>(MakeCharCatalog.SpriteResourcePath(entry.folder, itemId));
        if (tex == null) return;
        tex.filterMode = FilterMode.Point;

        // 头发：有些动作帧（如 swingOF/1 转身背对）只有后发，没有前发。
        // 后发本来排在最底层会被身体/头挡住，导致这一帧看起来“头发消失”；此时把它提到头发层。
        bool liftBackHair = false;
        if (entry.folder == "Hair")
        {
            bool hasFront = false;
            for (int i = 0; i < entry.pieces.Count; i++)
            {
                string r = entry.pieces[i].role;
                if (r == "hair" || r == "hairOverHead") { hasFront = true; break; }
            }
            liftBackHair = !hasFront;
        }

        for (int i = 0; i < entry.pieces.Count; i++)
        {
            var piece = entry.pieces[i];
            string role = piece.layer != null && LayerRanks.ContainsKey(piece.layer) ? piece.layer : null;
            // 时装图集常用 default 作层名，按部位归层，避免帽子遮住面饰。
            if (role == null && entry.folder == "Cap") role = "cap";
            if (role == null && entry.folder == "Accessory" && piece.role == "default") role = "accessory";
            if (liftBackHair && (piece.role == "backHair" || piece.role == "backHairBelowCap"))
                role = "hair";
            var page = piece.page == 0 ? tex : Resources.Load<Texture2D>(
                MakeCharCatalog.SpriteResourcePath(entry.folder, itemId) + "_" + piece.page);
            if (page == null) continue;
            page.filterMode = FilterMode.Point;
            pending.Add(new PendingPiece { tex = page, piece = piece, roleOverride = role });
        }
    }

    private void CreatePiece(PendingPiece pending, Vector2 neck, Vector2 hand, Vector2 brow, Vector2 ear, bool handValid, Vector2 origin)
    {
        var piece = pending.piece;
        var tex = pending.tex;
        // 防御：脏帧（宽高 0 / 越界）会让 Sprite.Create 抛异常，整张地图都起不来
        if (piece.w <= 0f || piece.h <= 0f) return;
        if (tex != null && (piece.x < 0f || piece.y < 0f ||
            piece.x + piece.w > tex.width + 0.5f || piece.y + piece.h > tex.height + 0.5f))
        {
            return;
        }
        string pieceRole = string.IsNullOrEmpty(pending.roleOverride) ? piece.role : pending.roleOverride;
        var go = new GameObject("Piece_" + pieceRole, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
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
        else if (piece.anchor == "ear")
            originMaple = ear - map;
        else if (piece.anchor == "hand")
            originMaple = handValid ? hand - map : -map;
        else
            originMaple = -map;
        var rt = go.GetComponent<RectTransform>();
        var pivot = new Vector2(piece.px, piece.py);
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.pivot = pivot;
        rt.sizeDelta = new Vector2(piece.w, piece.h);
        rt.anchoredPosition = new Vector2(originMaple.x, -originMaple.y) - origin;
        rt.localScale = Vector3.one;
    }

    private CanvasGroup hitOverlay;
    private Coroutine hitBlink;

    public void FlashHit()
    {
        if (hitOverlay == null) hitOverlay = gameObject.AddComponent<CanvasGroup>();
        if (hitBlink != null) StopCoroutine(hitBlink);
        hitBlink = StartCoroutine(Blink());
    }

    private System.Collections.IEnumerator Blink()
    {
        float until = Time.time + 1.5f;
        while (Time.time < until)
        {
            hitOverlay.alpha = Mathf.Repeat(until - Time.time, 0.18f) < 0.09f ? 0.35f : 1f;
            yield return null;
        }
        hitOverlay.alpha = 1f;
        hitBlink = null;
    }

    private void OnDisable()
    {
        if (hitOverlay != null) hitOverlay.alpha = 1f;
        hitBlink = null;
    }

    internal void ClearPieces()
    {
        for (int i = transform.childCount - 1; i >= 0; i--)
        {
            var child = transform.GetChild(i);
            // 只清理纸娃娃部件（Piece_*）。技能特效帧（SkillEffectFrame）也挂在这个节点下，
            // 不能被换动作时清掉，否则每次角色换帧特效都会消失一瞬再重建。
            if (!child.name.StartsWith("Piece_")) continue;
            var image = child.GetComponent<Image>();
            if (image != null && image.sprite != null)
                DestroyNow(image.sprite);
            if (Application.isPlaying)
            {
                // 播放模式下 Destroy 延迟到帧末：先停用并脱离父节点，
                // 避免本帧新建的部件与旧部件叠在一起。
                child.gameObject.SetActive(false);
                child.SetParent(null, false);
                Destroy(child.gameObject);
            }
            else
            {
                DestroyImmediate(child.gameObject);
            }
        }
    }

    private void SortPieces()
    {
        var children = new List<Transform>();
        for (int i = 0; i < transform.childCount; i++)
            children.Add(transform.GetChild(i));
        // List.Sort 不稳定：同 rank 时用原始索引保证 Apply 里的绘制顺序。
        var order = new int[children.Count];
        for (int i = 0; i < order.Length; i++) order[i] = i;
        System.Array.Sort(order, (a, b) =>
        {
            int r = RoleRank(children[a].name).CompareTo(RoleRank(children[b].name));
            return r != 0 ? r : a.CompareTo(b);
        });
        for (int i = 0; i < order.Length; i++)
            children[order[i]].SetSiblingIndex(i);
    }

    private static void DestroyNow(Object target)
    {
        if (target == null) return;
        if (Application.isPlaying)
            Destroy(target);
        else
            DestroyImmediate(target);
    }

    private static readonly Dictionary<string, int> LayerRanks = BuildLayerRanks();

    private static Dictionary<string, int> BuildLayerRanks()
    {
        var result = new Dictionary<string, int>(DrawOrder.Length);
        for (int i = 0; i < DrawOrder.Length; i++) result.Add(DrawOrder[i], i);
        return result;
    }

    private static int RoleRank(string pieceName)
    {
        string role = pieceName.StartsWith("Piece_") ? pieceName.Substring(6) : pieceName;
        return LayerRanks.TryGetValue(role, out int rank) ? rank : DrawOrder.Length;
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
    public string role, layer;
    public int page;
    public string anchor;
    public float x, y, w, h, px, py, mx, my, nx, ny;
    // 头部专用：ear 锚点向量（旧数据缺省为 0）。
    public float ex, ey;
    // body 专用：WZ map/hand（该帧手部位置，手臂已画进身体贴图时提供）。
    public float hx, hy;
    public bool hasHand;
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
                        ex = Num(p, "ex"),
                        ey = Num(p, "ey"),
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

/// <summary>
/// 全部纸娃娃动作帧。数据由 Assets/Editor/export_character_actions.py 从
/// LLGame 的 Character SpriteSheet 生成，包含 body/head/face/hair/coat/pants/shoes/weapon。
/// </summary>
public class CharacterActionBook
{
    private static CharacterActionBook _instance;
    private readonly Dictionary<string, StandEntry> _entries = new Dictionary<string, StandEntry>();
    private readonly Dictionary<string, int> _frameCounts = new Dictionary<string, int>();
    private readonly Dictionary<string, float[]> _delays = new Dictionary<string, float[]>();
    // 技能动作别名：alert2 -> alert 的某些帧；brandish1 -> swingOF/stabOF 帧序列。
    private readonly Dictionary<string, AliasFrame[]> _aliases = new Dictionary<string, AliasFrame[]>();

    private struct AliasFrame
    {
        public string action;
        public int frame;
        public int delayMs, dx, dy, rotate, flip;
    }

    public static CharacterActionBook Instance
    {
        get
        {
            if (_instance == null)
                _instance = Load();
            return _instance;
        }
    }

    public StandEntry Get(int itemId, string action, int frame)
    {
        StandEntry entry;
        if (_entries.TryGetValue(Key(itemId, action, frame), out entry)) return entry;
        // 全部装备是按需加载的（Resources/MSC/Character/item/<id>.json），
        // 第一次查这只 item 时读一次，之后走上面的字典。
        if (TryLoadItem(itemId) && _entries.TryGetValue(Key(itemId, action, frame), out entry))
            return entry;
        return null;
    }

    private readonly System.Collections.Generic.HashSet<int> _itemLoadTried =
        new System.Collections.Generic.HashSet<int>();

    private bool TryLoadItem(int itemId)
    {
        if (itemId <= 0 || _itemLoadTried.Contains(itemId)) return false;
        _itemLoadTried.Add(itemId);
        var ta = Resources.Load<TextAsset>("MSC/Character/item/" + itemId);
        if (ta == null) return false;
        var root = MiniJson.Parse(ta.text) as Dictionary<string, object>;
        if (root == null) return false;
        ParseItem(itemId, root);
        return true;
    }

    public IList<string> ActionNames
    {
        get
        {
            var names = new List<string>(_frameCounts.Keys);
            // 技能动作别名（alert2/brandish1/...）也要出现在动作列表里。
            names.AddRange(_aliases.Keys);
            names.Sort();
            return names;
        }
    }

    public int FrameCount(string action)
    {
        AliasFrame[] alias;
        if (_aliases.TryGetValue(action ?? "", out alias)) return alias.Length;
        int count;
        return _frameCounts.TryGetValue(action ?? "", out count) ? count : 0;
    }

    /// <summary>解析动作相对脚底的位移、旋转和镜像。</summary>
    public bool Pose(string action, int frame, out Vector2 offset, out Quaternion rotation, out Vector3 scale)
    {
        offset = Vector2.zero;
        rotation = Quaternion.identity;
        scale = Vector3.one;
        if (!_aliases.TryGetValue(action ?? "", out var frames) || frames.Length == 0) return false;
        var f = frames[Mathf.Clamp(frame, 0, frames.Length - 1)];
        offset = new Vector2(f.dx, -f.dy);
        rotation = Quaternion.Euler(0, 0, -f.rotate);
        if (f.flip != 0) scale.x = -1;
        return f.dx != 0 || f.dy != 0 || f.rotate != 0 || f.flip != 0;
    }

    public int StrikeFrame(string action)
    {
        int count = FrameCount(action);
        if (count < 2) return 0;
        if (!_aliases.TryGetValue(action, out var seq))
            return action == "swingOF" ? count - 1 : count / 2;
        // 负延时为起手，0 为过渡姿势。没有标记的动作取中间的发力帧。
        int i = 0;
        while (i < count && seq[i].delayMs <= 0) i++;
        return i > 0 && i < count && seq[i - 1].delayMs < 0 ? i : count / 2;
    }

    public bool TryResolve(string action, int frame, out string baseAction, out int baseFrame)
    {
        baseAction = action;
        baseFrame = frame;
        AliasFrame[] alias;
        if (!_aliases.TryGetValue(action ?? "", out alias) || alias.Length == 0) return false;
        int index = Mathf.Clamp(frame, 0, alias.Length - 1);
        baseAction = alias[index].action;
        baseFrame = alias[index].frame;
        return true;
    }

    /// <summary>actions.json 的 delays 以毫秒书写，播放层按秒消费，这里统一换算成秒。</summary>
    public float Delay(string action, int frame)
    {
        AliasFrame[] alias;
        if (_aliases.TryGetValue(action ?? "", out alias) && alias.Length > 0)
        {
            int index = Mathf.Clamp(frame, 0, alias.Length - 1);
            float ms = alias[index].delayMs;
            return Mathf.Max(MinDelaySeconds, Mathf.Abs(ms) * 0.001f);
        }
        float[] delays;
        if (!_delays.TryGetValue(action ?? "", out delays) || delays == null || delays.Length == 0)
            return FallbackDelayMs * 0.001f;
        if (frame < 0) frame = 0;
        if (frame >= delays.Length) frame = delays.Length - 1;
        return Mathf.Max(MinDelaySeconds, delays[frame] * 0.001f);
    }

    private const float FallbackDelayMs = 160f;
    private const float MinDelaySeconds = 0.01f;


    private static string Key(int itemId, string action, int frame)
    {
        return itemId + "|" + (action ?? "") + "|" + frame;
    }

    private static CharacterActionBook Load()
    {
        var book = new CharacterActionBook();
        var ta = Resources.Load<TextAsset>("MSC/Character/actions");
        if (ta == null)
        {
            Debug.LogWarning("[CharacterActionBook] 缺少 Resources/MSC/Character/actions.json");
            return book;
        }

        var root = MiniJson.Parse(ta.text) as Dictionary<string, object>;
        if (root == null) return book;

        book.LoadAliases();

        object actionsRaw;
        if (root.TryGetValue("actions", out actionsRaw))
        {
            var actions = actionsRaw as Dictionary<string, object>;
            if (actions != null)
            {
                foreach (var kv in actions)
                {
                    var meta = kv.Value as Dictionary<string, object>;
                    if (meta == null) continue;
                    book._frameCounts[kv.Key] = Int(meta, "frames");
                    var delaysRaw = meta.ContainsKey("delays") ? meta["delays"] as List<object> : null;
                    if (delaysRaw != null)
                    {
                        var delays = new float[delaysRaw.Count];
                        for (int i = 0; i < delaysRaw.Count; i++)
                            delays[i] = ToFloat(delaysRaw[i], 0.16f);
                        book._delays[kv.Key] = delays;
                    }
                }
            }
        }

        object itemsRaw;
        if (!root.TryGetValue("items", out itemsRaw)) return book;
        var items = itemsRaw as Dictionary<string, object>;
        if (items == null) return book;

        foreach (var itemKv in items)
        {
            int itemId;
            if (!int.TryParse(itemKv.Key, out itemId)) continue;
            var item = itemKv.Value as Dictionary<string, object>;
            if (item == null) continue;
            book.ParseItem(itemId, item);
            // 内联物品已含完整动作和挂点。缺少某个姿势时不能再用旧的单件表覆盖。
            book._itemLoadTried.Add(itemId);
        }
        return book;
    }

    /// <summary>把一件装备的 {folder, actions} 解析进 _entries（actions.json 内联与按需加载共用）。</summary>
    private void ParseItem(int itemId, Dictionary<string, object> item)
    {
        if (item == null) return;
        string folder = item.ContainsKey("folder") ? item["folder"] as string : "";
        var itemActions = item.ContainsKey("actions") ? item["actions"] as Dictionary<string, object> : null;
        if (itemActions == null) return;

        item.TryGetValue("parts", out var rawParts);
        var parts = rawParts as List<object>;
        foreach (var actionKv in itemActions)
        {
            var framesRaw = actionKv.Value as List<object>;
            if (framesRaw == null) continue;
            for (int frame = 0; frame < framesRaw.Count; frame++)
            {
                var piecesRaw = framesRaw[frame] as List<object>;
                if (piecesRaw == null || piecesRaw.Count == 0) continue;
                var entry = new StandEntry { folder = folder };
                for (int i = 0; i < piecesRaw.Count; i++)
                {
                    var pieceRaw = piecesRaw[i] as Dictionary<string, object>;
                    if (pieceRaw == null && parts != null)
                    {
                        int index = (int)ToFloat(piecesRaw[i], -1);
                        if (index >= 0 && index < parts.Count) pieceRaw = parts[index] as Dictionary<string, object>;
                    }
                    if (pieceRaw == null) continue;
                    entry.pieces.Add(new StandPiece
                    {
                        page = Int(pieceRaw, "page"),
                        layer = pieceRaw.ContainsKey("layer") ? pieceRaw["layer"] as string : null,
                        role = pieceRaw.ContainsKey("role") ? pieceRaw["role"] as string : "",
                        anchor = pieceRaw.ContainsKey("anchor") ? pieceRaw["anchor"] as string : "navel",
                        x = Num(pieceRaw, "x"),
                        y = Num(pieceRaw, "y"),
                        w = Num(pieceRaw, "w"),
                        h = Num(pieceRaw, "h"),
                        px = Num(pieceRaw, "px"),
                        py = Num(pieceRaw, "py"),
                        mx = Num(pieceRaw, "mx"),
                        my = Num(pieceRaw, "my"),
                        nx = Num(pieceRaw, "nx"),
                        ny = Num(pieceRaw, "ny"),
                        ex = Num(pieceRaw, "ex"),
                        ey = Num(pieceRaw, "ey"),
                        hx = Num(pieceRaw, "hx"),
                        hy = Num(pieceRaw, "hy"),
                        // 用键是否存在判断，不用布尔值（极简 JSON 解析器原先不认 true，会卡死）。
                        hasHand = pieceRaw.ContainsKey("hx") && pieceRaw.ContainsKey("hy")
                    });
                }
                _entries[Key(itemId, actionKv.Key, frame)] = entry;
                // 通用点装常把共用动画只放在一种武器目录中。精确类型优先。
                int slash = actionKv.Key.IndexOf('/');
                if (itemId / 10000 == 170 && slash > 0 && int.TryParse(actionKv.Key.Substring(0, slash), out _))
                {
                    string shared = Key(itemId, actionKv.Key.Substring(slash + 1), frame);
                    if (!_entries.ContainsKey(shared)) _entries[shared] = entry;
                }
            }
        }
    }

    /// <summary>加载 body 动作别名（由 export_skill_actions.py 生成）。</summary>
    private void LoadAliases()
    {
        var ta = Resources.Load<TextAsset>("MSC/Character/action_aliases");
        if (ta == null) return;
        var root = MiniJson.Parse(ta.text) as Dictionary<string, object>;
        if (root == null) return;
        object aliasesRaw;
        if (!root.TryGetValue("aliases", out aliasesRaw)) return;
        var aliases = aliasesRaw as Dictionary<string, object>;
        if (aliases == null) return;

        foreach (var kv in aliases)
        {
            var framesRaw = kv.Value as List<object>;
            if (framesRaw == null || framesRaw.Count == 0) continue;
            var frames = new AliasFrame[framesRaw.Count];
            for (int i = 0; i < framesRaw.Count; i++)
            {
                var fr = framesRaw[i] as Dictionary<string, object>;
                if (fr == null) continue;
                frames[i] = new AliasFrame
                {
                    action = fr.ContainsKey("action") ? fr["action"] as string : null,
                    frame = Int(fr, "frame"),
                    delayMs = Int(fr, "delay"),
                    dx = Int(fr, "dx"), dy = Int(fr, "dy"),
                    rotate = Int(fr, "rotate"), flip = Int(fr, "flip")
                };
            }
            _aliases[kv.Key] = frames;
        }
    }

    private static int Int(Dictionary<string, object> dict, string key)
    {
        if (!dict.ContainsKey(key) || dict[key] == null) return 0;
        object v = dict[key];
        if (v is long) return (int)(long)v;
        if (v is double) return (int)(double)v;
        if (v is int) return (int)v;
        return 0;
    }

    private static float ToFloat(object v, float fallback)
    {
        if (v is double) return (float)(double)v;
        if (v is long) return (float)(long)v;
        if (v is int) return (float)(int)v;
        return fallback;
    }

    private static float Num(Dictionary<string, object> p, string key)
    {
        if (!p.ContainsKey(key) || p[key] == null) return 0f;
        return ToFloat(p[key], 0f);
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
    // 装备槽：帽子/披风/手套/盾牌/长袍/饰品/戒指
    public int capId;
    public int capeId;
    public int gloveId;
    public int shieldId;
    public int longcoatId;
    public int accessoryId;
    public int ringId;

    [System.NonSerialized] public CashWardrobe wardrobe = new CashWardrobe();

    public MapleCharacterLook CopyForPreview()
    {
        var copy = (MapleCharacterLook)MemberwiseClone();
        copy.wardrobe = wardrobe.Preview();
        return copy;
    }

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
            case 6: return capId;
            case 7: return capeId;
            case 8: return gloveId;
            case 9: return shieldId;
            case 10: return longcoatId;
            case 11: return accessoryId;
            case 12: return ringId;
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
            case 6: capId = itemId; break;
            case 7: capeId = itemId; break;
            case 8: gloveId = itemId; break;
            case 9: shieldId = itemId; break;
            case 10: longcoatId = itemId; break;
            case 11: accessoryId = itemId; break;
            case 12: ringId = itemId; break;
        }
    }

    public void SetDefault(bool isFemale)
    {
        female = isFemale;
        for (int s = 6; s < MapleCharacterRenderer.SlotCount; s++) SetSlot(s, 0);
        var cat = MakeCharCatalog.Instance;
        for (int s = 0; s < 6; s++)
        {
            var opts = cat.GetOptions(female, s);
            if (opts != null && opts.Count > 0)
                SetSlot(s, opts[0]);
        }
    }
}