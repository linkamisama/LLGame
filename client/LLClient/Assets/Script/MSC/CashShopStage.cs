using UnityEngine;
using UnityEngine.UI;

// CashShopPreviewNew 的独立试穿场景。原表没有背景，使用射手村的天空、草地和地砖。
internal sealed class CashShopStage
{
    private readonly CashShopData.Stage map;
    private readonly RectTransform viewport, terrain, actor, marker;
    private readonly MapleCharacterRenderer doll;
    private readonly MapleCharacterAnimator animator;
    private float x, altitude, velocity;
    private bool climbing;

    public CashShopStage(RectTransform viewport, CashShopData.Stage map)
    {
        this.map = map;
        this.viewport = viewport;
        viewport.gameObject.AddComponent<RectMask2D>();
        Scenery(viewport, 1, -35, -15, 450, 254);
        Scenery(viewport, 4, -135, 112, 540, 136);
        terrain = MapCashShop.Rect(viewport, "Terrain", 0, 0, 0, 0);
        terrain.localScale = Vector3.one * 2f;
        float height = map.floor - map.top;
        for (int i = 0; i < 2; i++)
            MapCashShop.Box(terrain, "Rail", map.ladder - 10 + 18 * i, -height, 2, height, new Color32(111, 69, 45, 255));
        for (int i = 6; i < height; i += 12)
            MapCashShop.Box(terrain, "Rung", map.ladder - 11, -i, 22, 3, new Color32(206, 146, 86, 255));
        for (float tile = map.left - 90; tile < map.right + 90; tile += 90)
            Scenery(terrain, 13, tile, -2, 90, 32);
        Scenery(terrain, 32, map.left + 25, -42, 115, 52);
        Scenery(terrain, 32, map.right - 72, -36, 100, 45);

        actor = MapCashShop.Rect(terrain, "TryOn", 0, 0, 0, 0);
        doll = actor.gameObject.AddComponent<MapleCharacterRenderer>();
        animator = actor.gameObject.AddComponent<MapleCharacterAnimator>();

        // 左上角按同一组平台、梯子坐标标出试穿角色的位置。
        var mini = MapCashShop.Box(viewport, "MiniMap", 0, 0, 88, 29, new Color32(27, 47, 69, 220));
        MapCashShop.Box(mini, "Floor", 7, 23, 74, 2, new Color32(139, 222, 174, 255));
        MapCashShop.Box(mini, "Ladder", MapX(map.ladder) - 1, 5, 2, 18, Color.white);
        marker = MapCashShop.Box(mini, "Player", 0, 0, 5, 5, new Color32(255, 200, 63, 255));
    }

    private static void Scenery(Transform parent, int frame, float x, float y, float w, float h)
    {
        var rect = MapCashShop.Rect(parent, "Scenery", x, y, w, h);
        var image = rect.gameObject.AddComponent<RawImage>();
        image.texture = Resources.Load<Texture2D>("MSC/Map/100000000/" + frame);
        image.raycastTarget = false;
        image.enabled = image.texture != null;
    }

    public void Show(MapleCharacterLook look)
    {
        x = map.spawn;
        altitude = velocity = 0;
        climbing = false;
        doll.SetFacing(true);
        animator.Configure(look);
        animator.Play("stand1");
        Position();
    }

    public void Refresh(MapleCharacterLook look) => animator.Configure(look);

    public void Turn() => doll.SetFacing(!doll.FacingRight);

    private float MapX(float worldX) => 7 + 74 * Mathf.InverseLerp(map.left, map.right, worldX);

    private void Position()
    {
        marker.anchoredPosition = new Vector2(MapX(x) - 2.5f, -22f + 18f * Mathf.Clamp01(altitude / (map.floor - map.top)));
        actor.anchoredPosition = new Vector2(x, altitude);
        float cameraX = Mathf.Clamp(x, map.left + 45, map.right - 45);
        terrain.anchoredPosition = new Vector2(viewport.rect.width * 0.5f - 2f * cameraX,
            38f - viewport.rect.height - 2f * Mathf.Max(0, altitude - 10));
    }

    public void Tick()
    {
        float dt = Mathf.Min(Time.unscaledDeltaTime, 0.05f);
        int dx = (Input.GetKey(KeyCode.RightArrow) ? 1 : 0) - (Input.GetKey(KeyCode.LeftArrow) ? 1 : 0);
        int dy = (Input.GetKey(KeyCode.UpArrow) ? 1 : 0) - (Input.GetKey(KeyCode.DownArrow) ? 1 : 0);
        if (dy > 0 && velocity <= 0 && Mathf.Abs(map.ladder - x) < 9) climbing = true;
        if (Input.GetKeyDown(KeyCode.Space) && (climbing || altitude <= 0))
        {
            climbing = false;
            velocity = 190;
        }
        if (climbing)
        {
            x = map.ladder;
            velocity = 0;
            altitude = Mathf.Clamp(altitude + dy * dt * 76, 0, map.floor - map.top);
            if (altitude <= 0) climbing = false;
        }
        else
        {
            x = Mathf.Clamp(x + dx * dt * 92, map.left, map.right);
            if (dx != 0) doll.SetFacing(dx < 0);
            velocity -= dt * 650;
            altitude = Mathf.Max(0, altitude + velocity * dt);
            if (altitude == 0) velocity = 0;
        }
        string action = climbing ? "ladder" : altitude > 0 ? "jump" : dx != 0 ? "walk1" : "stand1";
        if (action != animator.currentAction) animator.Play(action);
        animator.playing = !climbing || dy != 0;
        Position();
    }
}
