using System.Collections.Generic;
using UnityEngine;

/// <summary>金币和物品共用抛出、落地、拾取和过期逻辑。所有地形计算用 Unity 向上为正的像素。</summary>
public sealed class ItemDrop : MonoBehaviour
{
    public int ItemId { get; private set; }
    public int Amount { get; private set; }
    private const float Flight = 0.48f;
    private const float Ppu = GameMapView.PixelsPerUnit;
    private static readonly Dictionary<int, Sprite> icons = new Dictionary<int, Sprite>();
    private SpriteRenderer display;
    private Vector3 start, ground, target;
    private float born, collected;
    private bool collecting;
    private Sprite[] coins;

    public static ItemDrop Create(GameMapView map, Vector3 feet, float offset, int id, int amount, int order)
    {
        var obj = new GameObject("Drop_" + id);
        obj.transform.SetParent(map.transform, false);
        var drop = obj.AddComponent<ItemDrop>();
        drop.ItemId = id;
        drop.Amount = amount;
        drop.born = Time.time;
        drop.display = obj.AddComponent<SpriteRenderer>();
        if (amount > 0)
        {
            drop.coins = MesosDrop.Frames(amount);
            drop.display.sprite = drop.coins[0];
        }
        else
        {
            if (!icons.TryGetValue(id, out var icon) || icon == null)
                icons[id] = icon = LoadIcon(id.ToString());
            drop.display.sprite = icon;
        }
        drop.display.sortingOrder = order;
        drop.start = obj.transform.position = feet + Vector3.up * 0.2f;
        float x = feet.x * Ppu + offset, y = feet.y * Ppu;
        // 不跨平台边缘掉到深坑；坡面按实际落点插值。
        if (map.Footholds != null && map.Footholds.FindNear(x, y, 3f, 32f, out var segment))
        {
            x = Mathf.Clamp(x, segment.minX, segment.maxX);
            y = segment.YAt(x);
        }
        else
        {
            x = feet.x * Ppu;
            if (map.Footholds != null && map.Footholds.FindBelow(x, y, 400f, out var below))
                y = below.YAt(x);
        }
        drop.ground = new Vector3(x / Ppu, y / Ppu, feet.z);
        return drop;
    }

    internal static Sprite LoadIcon(string name)
    {
        var texture = Resources.Load<Texture2D>("MSC/ItemIcon/" + name);
        if (texture == null) return null;
        var sprite = Sprite.Create(texture, new Rect(0, 0, texture.width, texture.height),
            new Vector2(0.5f, 0.5f), Ppu);
        sprite.hideFlags = HideFlags.DontSave;
        return sprite;
    }

    public float PickupDistance(Vector3 feet)
    {
        float age = Time.time - born;
        if (collecting || age < Flight || age >= 120f) return float.MaxValue;
        var delta = (feet - ground) * Ppu;
        if (Mathf.Abs(delta.x) > 42 || Mathf.Abs(delta.y) > 32) return float.MaxValue;
        return delta.sqrMagnitude;
    }

    public void Collect(Vector3 feet)
    {
        collecting = true;
        collected = Time.time;
        start = transform.position;
        target = feet + Vector3.up * 0.42f;
    }

    private void Update()
    {
        float age = Time.time - born;
        if (collecting)
        {
            float t = Mathf.Clamp01((Time.time - collected) / 0.16f);
            transform.position = Vector3.Lerp(start, target, t);
            display.color = new Color(1, 1, 1, 1 - t);
            if (t >= 1) Destroy(gameObject);
            return;
        }
        if (age >= 120f) { Destroy(gameObject); return; }
        if (coins != null) display.sprite = coins[(int)(age * 8) % coins.Length];
        float progress = Mathf.Clamp01(age / Flight);
        float height = Amount > 0 ? 0.10f : 0.18f;
        float arc = 1.8f * progress * (1 - progress);
        float bob = age > Flight ? 0.026f * Mathf.Sin((age - Flight) * 4f) : 0f;
        transform.position = Vector3.Lerp(start, ground + Vector3.up * height, progress)
            + Vector3.up * (arc + bob);
    }
}
