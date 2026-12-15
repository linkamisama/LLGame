using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 打怪掉的金币。掉在地上、走路靠近自动捡，捡到给 PlayerStats.mesos 加钱并飘一个数字。
///
/// 没有道具掉落：原版掉落表在 Reward.wz，这次的导出里没有这份数据，
/// 而且 Item 图集也没导，所以先只做金币（真道具等补 Reward.wz + Item 图集）。
/// </summary>
public class MesosDrop : MonoBehaviour
{
    public int Amount = 1;

    private const float PickupRadius = 34f;
    private const float LifeSeconds = 45f;

    private SpriteRenderer sr;
    private Vector3 velocity;
    private bool grounded;
    private float bornAt;
    private float bob;

    private static Sprite coinSprite;

    public static MesosDrop Create(Transform parent, Vector3 worldPos, int amount, int sortingOrder)
    {
        var go = new GameObject("MesosDrop");
        go.transform.SetParent(parent, false);
        go.transform.position = worldPos;
        var drop = go.AddComponent<MesosDrop>();
        drop.Amount = Mathf.Max(1, amount);
        drop.sr = go.AddComponent<SpriteRenderer>();
        drop.sr.sprite = CoinSprite();
        drop.sr.sortingOrder = sortingOrder;
        // 掉落时往上抛一点，落地后上下浮动
        drop.velocity = new Vector3(Random.Range(-0.35f, 0.35f), Random.Range(1.6f, 2.4f), 0f);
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
            bob += dt * 4f;
            var p = transform.position;
            p.y = GroundY() + 0.12f + Mathf.Abs(Mathf.Sin(bob)) * 0.04f;
            transform.position = p;
        }

        if (Time.time - bornAt > LifeSeconds) Destroy(gameObject);
    }

    private float GroundY()
    {
        // 用同一张地图的 foothold 找脚下的地面（取不到就原地）
        var view = GetComponentInParent<GameMapView>();
        if (view == null || view.Footholds == null) return transform.position.y;

        float wzX = transform.position.x * GameMapView.PixelsPerUnit;
        float wzY = -transform.position.y * GameMapView.PixelsPerUnit;
        FootholdMap.Segment seg;
        if (view.Footholds.FindNear(wzX, -wzY, 8f, 400f, out seg))
            return -seg.YAt(Mathf.Clamp(wzX, seg.minX, seg.maxX)) / GameMapView.PixelsPerUnit;
        return transform.position.y;
    }

    /// <summary>玩家走到范围内就捡起来。</summary>
    public static int CollectAll(List<MesosDrop> drops, Vector3 playerWorld, System.Action<int> onCollected)
    {
        int total = 0;
        for (int i = drops.Count - 1; i >= 0; i--)
        {
            var drop = drops[i];
            if (drop == null) { drops.RemoveAt(i); continue; }
            Vector2 delta = drop.transform.position - playerWorld;
            if (delta.sqrMagnitude > PickupRadius * PickupRadius / (GameMapView.PixelsPerUnit * GameMapView.PixelsPerUnit))
                continue;
            total += drop.Amount;
            if (onCollected != null) onCollected(drop.Amount);
            Destroy(drop.gameObject);
            drops.RemoveAt(i);
        }
        return total;
    }

    /// <summary>程序画一个铜钱样子的 12×12 精灵（不想为这个再加一套美术资源）。</summary>
    private static Sprite CoinSprite()
    {
        if (coinSprite != null) return coinSprite;
        const int size = 12;
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
        tex.filterMode = FilterMode.Point;
        tex.wrapMode = TextureWrapMode.Clamp;
        var clear = new Color(0f, 0f, 0f, 0f);
        var gold = new Color(1f, 0.84f, 0.25f, 1f);
        var edge = new Color(0.72f, 0.52f, 0.08f, 1f);
        var shine = new Color(1f, 0.98f, 0.75f, 1f);
        var pixels = new Color[size * size];
        Vector2 c = new Vector2((size - 1) * 0.5f, (size - 1) * 0.5f);
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float d = Vector2.Distance(new Vector2(x, y), c);
                Color col = clear;
                if (d <= 5.6f) col = edge;
                if (d <= 4.6f) col = gold;
                if (d <= 1.8f) col = clear;                      // 中间的方孔
                if (y >= 6 && x >= 5 && x <= 7 && d <= 4.6f) col = shine;
                pixels[y * size + x] = col;
            }
        }
        tex.SetPixels(pixels);
        tex.Apply();
        coinSprite = Sprite.Create(tex, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f),
            GameMapView.PixelsPerUnit);
        coinSprite.hideFlags = HideFlags.DontSave;
        return coinSprite;
    }
}
