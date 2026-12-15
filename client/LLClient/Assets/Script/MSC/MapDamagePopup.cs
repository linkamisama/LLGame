using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 伤害数字：世界空间 Canvas 上飘一段再淡出。
/// 由 GameMapView 懒创建（换图时跟着一起销毁）。
/// </summary>
public class MapDamagePopup : MonoBehaviour
{
    private RectTransform canvasRect;

    public static MapDamagePopup Create(Transform parent)
    {
        var go = new GameObject("FxCanvas", typeof(RectTransform), typeof(Canvas));
        go.transform.SetParent(parent, false);
        var canvas = go.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.sortingOrder = GameMapView.EffectOrder;   // 伤害数字画在所有地图前景之上（16 位上限内）
        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.sizeDelta = new Vector2(10f, 10f);
        // 1 世界单位 = 100 地图像素，和地图/纸娃娃一致
        rt.localScale = new Vector3(1f / GameMapView.PixelsPerUnit, 1f / GameMapView.PixelsPerUnit, 1f);

        var popup = go.AddComponent<MapDamagePopup>();
        popup.canvasRect = rt;
        return popup;
    }

    /// <summary>在 worldPos 生成一个数字，向上飘、淡出后自动销毁。</summary>
    public void Show(Vector3 worldPos, string text, Color color)
    {
        if (canvasRect == null) return;
        var go = new GameObject("Damage", typeof(RectTransform), typeof(CanvasRenderer), typeof(Text));
        go.transform.SetParent(canvasRect, false);
        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.sizeDelta = new Vector2(200f, 60f);
        rt.position = worldPos;

        var label = go.GetComponent<Text>();
        label.font = LoadFont();
        label.fontSize = 34;
        label.fontStyle = FontStyle.Bold;
        label.alignment = TextAnchor.MiddleCenter;
        label.color = color;
        label.raycastTarget = false;
        label.horizontalOverflow = HorizontalWrapMode.Overflow;
        label.verticalOverflow = VerticalWrapMode.Overflow;
        label.text = text;

        var anim = go.AddComponent<MapDamageFloat>();
        anim.Life = 0.75f;
    }

    [System.Serializable]
    private class DigitBook { public Glyph[] frames; }
    [System.Serializable]
    private class Glyph { public float x, y, w, h, px, py; }
    private static Sprite[] digits;

    // BasicEff 的 NoRed / NoViolet 各有首位大字和后续小字。
    private static bool LoadDigits()
    {
        if (digits != null) return true;
        var atlas = Resources.Load<Texture2D>("MSC/UI/DamageDigits");
        var json = Resources.Load<TextAsset>("MSC/UI/DamageDigitsLayout");
        if (atlas == null || json == null) return false;
        var data = JsonUtility.FromJson<DigitBook>(json.text);
        if (data?.frames == null || data.frames.Length != 40) return false;
        var sprites = new Sprite[40];
        for (int i = 0; i < sprites.Length; i++)
        {
            var r = data.frames[i];
            sprites[i] = Sprite.Create(atlas, new Rect(r.x, r.y, r.w, r.h), new Vector2(r.px, r.py), 100);
        }
        digits = sprites;
        return true;
    }

    public System.Collections.IEnumerator ShowLines(Vector3 point, int[] lines)
    {
        // 同时最多显示四行，长连击分批飘出，避免超出屏幕。
        for (int i = 0; i < lines.Length; i++)
        {
            if (i > 0) yield return new WaitForSeconds(i % 4 == 0 ? 0.52f : 0.08f);
            Number(point + Vector3.up * (i % 4 * 0.35f), lines[i], false);
        }
    }

    public void Number(Vector3 position, int amount, bool incoming)
    {
        string number = amount.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (amount <= 0 || !LoadDigits())
        {
            Show(position, number, incoming ? Color.magenta : Color.yellow);
            return;
        }
        var root = new GameObject("DamageDigits", typeof(RectTransform), typeof(CanvasGroup));
        root.transform.SetParent(canvasRect, false);
        root.transform.position = position;
        var row = (RectTransform)root.transform;
        row.pivot = new Vector2(0.5f, 0);
        float x = 0;
        for (int i = 0; i < number.Length; i++)
        {
            int slot = (incoming ? 20 : 0) + (i == 0 ? 10 : 0) + number[i] - '0';
            var sprite = digits[slot];
            var rect = MapCashShop.Rect(row, "Digit", 0, 0, sprite.rect.width, sprite.rect.height);
            rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.zero;
            rect.anchoredPosition = new Vector2(x, (i % 2) * 3f);
            var image = rect.gameObject.AddComponent<Image>();
            image.sprite = sprite;
            image.raycastTarget = false;
            x += sprite.rect.width - 8;
        }
        row.sizeDelta = new Vector2(x + 8, 45);
        root.AddComponent<MapDamageFloat>();
    }

    private static Font cachedFont;

    private static Font LoadFont()
    {
        if (cachedFont != null) return cachedFont;
        try { cachedFont = Font.CreateDynamicFontFromOSFont(new[] { "Microsoft YaHei", "SimHei", "Arial" }, 20); } catch { }
        if (cachedFont == null) cachedFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        if (cachedFont == null) cachedFont = Resources.GetBuiltinResource<Font>("Arial.ttf");
        return cachedFont;
    }
}

/// <summary>单个伤害数字：向上飘 + 淡出。</summary>
public class MapDamageFloat : MonoBehaviour
{
    public float Life = 0.75f;
    public float Rise = 0.55f;   // 世界单位

    private Text label;
    private CanvasGroup group;
    private float elapsed;
    private Vector3 start;
    private Color startColor;

    private void Start()
    {
        label = GetComponent<Text>();
        group = GetComponent<CanvasGroup>();
        start = transform.position;
        if (label != null) startColor = label.color;
    }

    private void Update()
    {
        elapsed += Time.deltaTime;
        float t = Mathf.Clamp01(elapsed / Mathf.Max(0.01f, Life));
        // 先快后慢地往上飘
        transform.position = start + Vector3.up * (Rise * Mathf.Sqrt(t));
        if (label != null)
        {
            var c = startColor;
            c.a = 1f - t * t;
            label.color = c;
        }
        if (group != null)
        {
            group.alpha = Mathf.Clamp01((1f - t) * 3f);
            transform.localScale = Vector3.one * Mathf.Lerp(1.2f, 0.84f, Mathf.Clamp01(t * 5));
        }
        if (t >= 1f) Destroy(gameObject);
    }
}
