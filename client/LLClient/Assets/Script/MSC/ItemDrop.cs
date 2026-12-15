using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 打怪掉的道具。和金币一样掉在地上、走近自动捡，捡起来飘「拾取：名字」并记账。
///
/// 注意：本项目的 WZ 导出里没有 Reward.wz（掉落表），Item 图集也没导，
/// 所以「哪只怪掉什么」暂时按「怪物等级 → 道具价格上限」随机挑一个杂项道具，
/// 图标用程序画的布袋。等 Reward.wz 补齐后把 DropTable 换成真实表即可。
/// </summary>
public class ItemDrop : MonoBehaviour
{
    public int ItemId;
    public string ItemName;

    private const float PickupRadius = 38f;
    private const float LifeSeconds = 60f;

    private SpriteRenderer sr;
    private Vector3 velocity;
    private bool grounded;
    private float bornAt;
    private float bob;

    private static Sprite pouchSprite;

    public static ItemDrop Create(Transform parent, Vector3 worldPos, int itemId, string itemName,
        int sortingOrder)
    {
        var go = new GameObject("ItemDrop_" + itemId);
        go.transform.SetParent(parent, false);
        go.transform.position = worldPos;
        var drop = go.AddComponent<ItemDrop>();
        drop.ItemId = itemId;
        drop.ItemName = itemName;
        drop.sr = go.AddComponent<SpriteRenderer>();
        drop.sr.sprite = PouchSprite();
        drop.sr.sortingOrder = sortingOrder;
        drop.velocity = new Vector3(Random.Range(-0.45f, 0.45f), Random.Range(1.8f, 2.6f), 0f);
        drop.bornAt = Time.time;
        return drop;
    }

    private void Update()
    {
        float dt = Time.deltaTime;
        if (!grounded)
        {
            velocity.y -= 9.5f * dt;
            transform.position += velocity * dt;
            if (velocity.y < 0f && transform.position.y <= GroundY() + 0.12f)
            {
                var p = transform.position;
                p.y = GroundY() + 0.12f;
                transform.position = p;
                grounded = true;
            }
        }
        else
        {
            bob += dt * 3.4f;
            var p = transform.position;
            p.y = GroundY() + 0.12f + Mathf.Abs(Mathf.Sin(bob)) * 0.05f;
            transform.position = p;
        }

        if (Time.time - bornAt > LifeSeconds) Destroy(gameObject);
    }

    private float GroundY()
    {
        var view = GetComponentInParent<GameMapView>();
        if (view == null || view.Footholds == null) return transform.position.y;
        float wzX = transform.position.x * GameMapView.PixelsPerUnit;
        FootholdMap.Segment seg;
        if (view.Footholds.FindNear(wzX, -transform.position.y * GameMapView.PixelsPerUnit, 8f, 400f, out seg))
            return -seg.YAt(Mathf.Clamp(wzX, seg.minX, seg.maxX)) / GameMapView.PixelsPerUnit;
        return transform.position.y;
    }

    /// <summary>走近就捡起来。</summary>
    public static void CollectAll(List<ItemDrop> drops, Vector3 playerWorld, System.Action<ItemDrop> onCollected)
    {
        for (int i = drops.Count - 1; i >= 0; i--)
        {
            var drop = drops[i];
            if (drop == null) { drops.RemoveAt(i); continue; }
            Vector2 delta = drop.transform.position - playerWorld;
            if (delta.sqrMagnitude > PickupRadius * PickupRadius / (GameMapView.PixelsPerUnit * GameMapView.PixelsPerUnit))
                continue;
            if (onCollected != null) onCollected(drop);
            Destroy(drop.gameObject);
            drops.RemoveAt(i);
        }
    }

    /// <summary>程序画一个 14×14 的布袋精灵。</summary>
    private static Sprite PouchSprite()
    {
        if (pouchSprite != null) return pouchSprite;
        const int size = 14;
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
        tex.filterMode = FilterMode.Point;
        tex.wrapMode = TextureWrapMode.Clamp;
        var clear = new Color(0f, 0f, 0f, 0f);
        var body = new Color(0.55f, 0.36f, 0.16f, 1f);
        var light = new Color(0.78f, 0.56f, 0.28f, 1f);
        var tie = new Color(0.32f, 0.20f, 0.08f, 1f);
        var pixels = new Color[size * size];
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                Color col = clear;
                // 袋子本体：下面圆、上面收口
                float dx = (x - 6.5f) / 5.2f;
                float dy = (y - 5.0f) / 4.6f;
                bool insideBody = dx * dx + dy * dy <= 1f && y <= 9 && y >= 1;
                bool neck = Mathf.Abs(x - 6.5f) <= 1.6f && y > 9 && y <= 12;
                if (insideBody) col = body;
                if (insideBody && y >= 6 && x <= 6) col = light;   // 左上高光
                if (neck) col = body;
                if (y == 9 && Mathf.Abs(x - 6.5f) <= 2.6f) col = tie;
                if (y >= 11 && Mathf.Abs(x - 6.5f) <= 2.2f) col = tie;
                pixels[y * size + x] = col;
            }
        }
        tex.SetPixels(pixels);
        tex.Apply();
        pouchSprite = Sprite.Create(tex, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.35f),
            GameMapView.PixelsPerUnit);
        pouchSprite.hideFlags = HideFlags.DontSave;
        return pouchSprite;
    }
}
