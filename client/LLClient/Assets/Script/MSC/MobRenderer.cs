using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 怪物渲染播放器（展示用）。
/// 数据：Resources/MSC/Mob/&lt;mobId:D7&gt;.json（由 export_mob.py 生成）。
///
/// 按原游戏机制：
/// - 每帧 Sprite 的 pivot 用图集自带 px/py（等价 WZ origin 归一化），RectTransform 原点对齐到怪物挂点。
/// - 帧矩形 y 是 Unity 纹理坐标（左下原点），直接用，不要再翻转。
/// - 动作分组：stand 待机循环；hit1 受击（播完回 stand）；move/die1 可用 PlayAction 指定。
/// - 每帧用各自 delay（WZ delay，毫秒），缺失回退 defaultDelayMs。
/// - 受击反馈：短暂闪白 + 轻微击退位移（展示用，非原版多目标效果）。
/// </summary>
[DisallowMultipleComponent]
public class MobRenderer : MonoBehaviour
{
    private const int DefaultDelayMs = 100;

    [Tooltip("怪物 ID，如 100100=蘑菇怪")]
    public int mobId = 100100;

    [Tooltip("整体缩放（uGUI 单位）")]
    public float scale = 2.0f;

    [Tooltip("受击闪白颜色与时长")]
    public Color hitFlashColor = new Color(1f, 0.55f, 0.55f, 1f);
    public float hitFlashSeconds = 0.16f;

    [Tooltip("受击时轻微击退幅度（像素，向右）")]
    public float hitKnockback = 10f;

    private class Frame
    {
        public string path, action, page;
        public float x, y, w, h, px, py, delay;
    }

    private readonly Dictionary<string, Texture2D> _textures = new Dictionary<string, Texture2D>();
    private readonly Dictionary<string, List<Frame>> _actions = new Dictionary<string, List<Frame>>();
    private List<Frame> _frames;
    private GameObject _current;
    private Image _img;
    private RectTransform _rt;
    private int _cursor;
    private float _timer;
    private string _curAction = "stand";
    private bool _loop = true;
    private bool _playing;
    private float _flashTimer;
    private float _knockTimer;
    private Vector2 _basePos;

    public bool IsPlaying => _playing;
    public string CurrentAction => _curAction;

    /// <summary>设置怪物站立锚点（受击击退以此为基准）。</summary>
    public void SetAnchor(Vector2 pos)
    {
        _basePos = pos;
        if (_rt != null) _rt.anchoredPosition = pos;
    }

    private void Awake()
    {
        _rt = GetComponent<RectTransform>();
        if (_rt == null) _rt = gameObject.AddComponent<RectTransform>();
        _img = GetComponent<Image>();
        if (_img == null) _img = gameObject.AddComponent<Image>();
        _img.raycastTarget = false;
        _basePos = _rt.anchoredPosition;
        Load(mobId);
    }

    public void Load(int id)
    {
        mobId = id;
        _actions.Clear();
        var ta = Resources.Load<TextAsset>("MSC/Mob/" + id.ToString("D7"));
        if (ta == null) { Debug.LogWarning("[MobRenderer] 找不到怪物资源: " + id); return; }

        var root = MiniJson.Parse(ta.text) as Dictionary<string, object>;
        if (root == null) return;
        float fallback = DefaultDelayMs * 0.001f;
        if (root.TryGetValue("defaultDelayMs", out var dv))
        {
            long ms = dv is long l ? l : (dv is double dd ? (long)dd : 0);
            if (ms > 0) fallback = ms * 0.001f;
        }
        if (!root.TryGetValue("frames", out var fr) || !(fr is List<object> list)) return;

        foreach (var raw in list)
        {
            if (!(raw is Dictionary<string, object> node)) continue;
            string path = Str(node, "path");
            if (string.IsNullOrEmpty(path)) continue;
            float delay = 0f;
            if (node.TryGetValue("delayMs", out var dm))
            {
                long dms = dm is long l ? l : (dm is double dd ? (long)dd : 0);
                if (dms > 0) delay = dms * 0.001f;
            }
            string action = path.Split('/')[0];
            var frame = new Frame
            {
                path = path,
                action = action,
                page = Str(node, "page"),
                x = Num(node, "x"), y = Num(node, "y"),
                w = Num(node, "w"), h = Num(node, "h"),
                px = Num(node, "px"), py = Num(node, "py"),
                delay = delay > 0 ? delay : fallback,
            };
            if (!_actions.TryGetValue(action, out var group))
                _actions[action] = group = new List<Frame>();
            group.Add(frame);
        }
        PlayAction("stand", true);
    }

    /// <summary>播放指定动作；loop=true 时循环，否则播完回 stand。</summary>
    public void PlayAction(string action, bool loop = false)
    {
        if (_actions == null || !_actions.TryGetValue(action, out var group) || group.Count == 0)
        {
            // 没有该动作时回退到 stand
            if (action != "stand" && _actions != null && _actions.ContainsKey("stand"))
            {
                _curAction = "stand";
                _loop = true;
                _frames = _actions["stand"];
            }
            else
            {
                _playing = false;
                return;
            }
        }
        else
        {
            _curAction = action;
            _loop = loop;
            _frames = group;
        }
        _cursor = 0;
        _timer = 0f;
        _playing = _frames != null && _frames.Count > 0;
        if (_playing) ShowFrame(_cursor);
    }

    /// <summary>受击：播放 hit1 动作 + 闪白 + 击退。</summary>
    public void PlayHit()
    {
        PlayAction("hit1", false);
        _flashTimer = hitFlashSeconds;
        _knockTimer = hitFlashSeconds * 1.6f;
    }

    private void Update()
    {
        float dt = Time.deltaTime;

        // 受击反馈（UI 层）
        if (_flashTimer > 0f)
        {
            _flashTimer -= dt;
            float t = Mathf.Clamp01(_flashTimer / Mathf.Max(0.001f, hitFlashSeconds));
            _img.color = Color.Lerp(Color.white, hitFlashColor, t);
        }
        else if (_img != null && _img.color != Color.white)
        {
            _img.color = Color.white;
        }

        if (_knockTimer > 0f)
        {
            _knockTimer -= dt;
            float t = Mathf.Clamp01(_knockTimer / Mathf.Max(0.001f, hitFlashSeconds * 1.6f));
            _rt.anchoredPosition = _basePos + new Vector2(hitKnockback * t, 0f);
        }
        else if (_rt != null && _rt.anchoredPosition != _basePos)
        {
            _rt.anchoredPosition = _basePos;
        }

        if (!_playing || _frames == null || _frames.Count == 0) return;
        _timer += dt;
        float d = _frames[_cursor].delay;
        if (d <= 0f) d = DefaultDelayMs * 0.001f;
        if (_timer < d) return;
        _timer -= d;
        _cursor++;
        if (_cursor >= _frames.Count)
        {
            if (_loop) _cursor = 0;
            else
            {
                if (_curAction != "stand") { PlayAction("stand", true); return; }
                _cursor = 0;
            }
        }
        ShowFrame(_cursor);
    }

    private void ShowFrame(int index)
    {
        var frame = _frames[index];
        var tex = GetTexture(frame.page);
        if (tex == null || _img == null) return;
        Vector2 pivot = new Vector2(frame.px, frame.py);
        // asset 的 y 已是 Unity 纹理坐标（左下原点），直接用，不能再翻转。
        _img.sprite = Sprite.Create(tex, new Rect(frame.x, frame.y, frame.w, frame.h), pivot, 100f);
        _img.SetNativeSize();
        _rt.pivot = pivot;
        _rt.sizeDelta = new Vector2(frame.w, frame.h) * scale;
        _rt.localScale = Vector3.one * scale;
        // pivot 不变时 origin 落在挂点；basePos 即怪物站立锚点。
    }

    private Texture2D GetTexture(string page)
    {
        if (string.IsNullOrEmpty(page)) return null;
        if (_textures.TryGetValue(page, out var cached)) return cached;
        string path = page.EndsWith(".png") ? page.Substring(0, page.Length - 4) : page;
        var tex = Resources.Load<Texture2D>("MSC/Mob/" + path);
        if (tex != null) tex.filterMode = FilterMode.Point;
        _textures[page] = tex;
        return tex;
    }

    private void OnDisable()
    {
        _playing = false;
    }

    private static string Str(Dictionary<string, object> node, string key)
        => node.TryGetValue(key, out var v) ? v as string ?? "" : "";

    private static float Num(Dictionary<string, object> node, string key)
    {
        if (!node.TryGetValue(key, out var v)) return 0f;
        if (v is double d) return (float)d;
        if (v is long l) return l;
        return 0f;
    }
}
