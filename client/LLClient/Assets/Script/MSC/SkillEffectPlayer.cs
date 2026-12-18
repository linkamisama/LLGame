using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 技能特效播放器（按原游戏机制 + 完整还原弹道/命中）。
/// 数据：Resources/MSC/SkillEffect/{skillId}.json（由 export_skill_effect.py 生成）。
///
/// 三段式播放：
/// 1) 施法特效 effect：帧 origin 对齐到角色 WZ origin（脚下/地面点；本节点原点即 origin），按帧 delay 播放。
/// 2) 飞行道具 ball：从角色位置沿直线飞向 target（怪物），弹丸帧按自身 delay 切换；
///    飞行时长 = max(飞行距离/flightSpeed, ball 帧总时长)。
/// 3) 命中 hit：飞抵后对齐到 target 位置播放，并触发 target 的受击反馈。
///
/// 帧 pivot 用图集 px/py（等价 WZ origin 归一化），每帧用自己的 delay；
/// 带等级组按 level 选择，level<=0 取最高等级。
/// 多套施法特效（effect/0、effect/1…）与多组命中（hit/0、hit/1…）由 Play 的
/// variantIndex / hitStageIndex 选择，供“按武器二选一”和“多段连击”使用。
/// </summary>
public class SkillEffectPlayer : MonoBehaviour
{
    private const float DefaultDelay = 0.06f;

    [Tooltip("兼容字段：仅当某帧缺 delayMs 时使用")]
    public float defaultDelay = DefaultDelay;

    [Tooltip("技能展示等级；0=取最高等级")]
    public int level = 0;

    [Tooltip("是否播放 ball/hit（弹道与命中）")]
    public bool playExtras = true;

    [Tooltip("飞行道具速度（像素/秒），越大飞得越快")]
    public float flightSpeed = 900f;

    [Tooltip("飞行道具最短/最长飞行时长（秒）")]
    public float flightMinSeconds = 0.12f;
    public float flightMaxSeconds = 0.9f;

    [Tooltip("命中目标（怪物）。为空时 ball/hit 退回原地播放")]
    public Transform target;

    [Tooltip("命中时回调目标的受击方法（如 MobRenderer.PlayHit）")]
    public bool notifyTargetHit = true;

    [Tooltip("挂点微调，默认 0：帧 origin 精确落在角色/目标中心")]
    public Vector2 anchorOffset = Vector2.zero;

    [Tooltip("特效整体缩放（角色节点本身已有缩放，这里一般保持 1）")]
    public float scale = 1f;

    private class Frame
    {
        public string path, page, group;
        public float x, y, w, h, px, py;
        public float delay;
    }

    private class FrameGroup
    {
        public int Level;
        public string Key;
        public readonly List<Frame> Frames = new List<Frame>();
    }

    private enum Phase { Idle, Lead, Cast, Flight, Hit }

    private readonly Dictionary<string, Texture2D> _textures = new Dictionary<string, Texture2D>();
    private readonly Dictionary<int, List<Frame>> _frameCache = new Dictionary<int, List<Frame>>();
    private Phase _phase = Phase.Idle;
    private List<Frame> _castFrames = new List<Frame>();
    private List<Frame> _ballFrames = new List<Frame>();
    private List<Frame> _hitFrames = new List<Frame>();
    private int _cursor;
    private float _timer;
    private float _leadDur;
    private float _flightT;
    private float _flightDur;
    private Vector2 _flightFrom, _flightTo;
    private GameObject _current;
    private Sprite _currentSprite;
    private float _targetCenterOffsetY;

    public bool IsPlaying => _phase != Phase.Idle;

    public void Play(int skillId) => Play(skillId, 0f);

    /// <summary>
    /// 播放技能特效。
    /// hitLeadDelay：没有施法特效/弹道时，命中帧延后多久出现（原版由触发攻击的命中时机决定）。
    /// 有施法特效或弹道时忽略该值，命中由施法帧/弹道自然衔接。
    /// variantIndex：多套施法特效时选第几套（-1=沿用旧的合并逻辑）。
    /// hitStageIndex：多组命中时选第几组（-1=沿用旧的合并逻辑）。
    /// </summary>
    public void Play(int skillId, float hitLeadDelay, int variantIndex = -1, int hitStageIndex = -1)
    {
        Stop();
        _castFrames.Clear();
        _ballFrames.Clear();
        _hitFrames.Clear();
        _cursor = 0;
        _timer = 0f;
        _flightT = 0f;
        _phase = Phase.Idle;

        var parsed = LoadFrames(skillId);
        if (parsed.Count == 0) return;

        var effFrames = FilterByGroup(parsed, "effect", variantIndex);
        var main = SelectGroup(effFrames, "effect", level);
        if (main != null) _castFrames.AddRange(main.Frames);

        if (playExtras)
        {
            var ball = SelectGroup(parsed, "ball", level);
            if (ball != null) _ballFrames.AddRange(ball.Frames);
            var hitFrames = FilterByGroup(parsed, "hit", hitStageIndex);
            var hit = SelectGroup(hitFrames, "hit", level);
            if (hit != null) _hitFrames.AddRange(hit.Frames);
        }

        if (_castFrames.Count > 0)
        {
            _phase = Phase.Cast;
            _cursor = 0;
            _timer = 0f;
            ShowFrame(_castFrames[0], CastAnchor());
        }
        else if (_ballFrames.Count > 0)
        {
            BeginFlight();
        }
        else if (_hitFrames.Count > 0)
        {
            if (hitLeadDelay > 0.001f)
            {
                // 纯命中技能（如低级终极剑）：等触发攻击动作挥到命中点后再播命中。
                _phase = Phase.Lead;
                _leadDur = hitLeadDelay;
                _timer = 0f;
            }
            else
            {
                BeginHit();
            }
        }
    }

    private void BeginFlight()
    {
        if (_ballFrames.Count == 0) { BeginHit(); return; }
        _phase = Phase.Flight;
        _cursor = 0;
        _timer = 0f;
        _flightT = 0f;
        _flightFrom = BallAnchor(); // 弹道从手/武器起手（原版飞行物不是从脚下出）

        _targetCenterOffsetY = MeasureTargetCenterOffsetY();
        Vector2 to = Vector2.zero;
        if (target != null)
        {
            // ball/hit 帧挂在本播放器节点（角色）下，anchoredPosition 用的是该节点本地坐标。
            // InverseTransformPoint 已计入角色节点的缩放，结果可直接作为本地坐标使用。
            Vector3 local = transform.InverseTransformPoint(TargetCenterWorld());
            to = new Vector2(local.x, local.y);
        }

        float dist = Vector2.Distance(_flightFrom, to);
        float bySpeed = flightSpeed > 0f ? dist / flightSpeed : flightMaxSeconds;
        // 至少让弹丸帧播一遍
        float ballFramesDur = 0f;
        foreach (var f in _ballFrames) ballFramesDur += f.delay;
        _flightDur = Mathf.Clamp(Mathf.Max(bySpeed, ballFramesDur), flightMinSeconds, flightMaxSeconds);
        _flightTo = to;

        ShowFrame(_ballFrames[0], _flightFrom);
    }

    private void BeginHit()
    {
        if (_hitFrames.Count == 0) { Stop(); return; }
        _phase = Phase.Hit;
        _cursor = 0;
        _timer = 0f;
        _targetCenterOffsetY = MeasureTargetCenterOffsetY();
        Vector2 pos = CastAnchor();
        if (target != null)
        {
            Vector3 local = transform.InverseTransformPoint(TargetCenterWorld());
            pos = new Vector2(local.x, local.y);
        }
        ShowFrame(_hitFrames[0], pos);
        if (notifyTargetHit && target != null) NotifyHit(target);
    }

    /// <summary>
    /// 命中帧的 WZ origin 多在帧中心（py≈0.5），而怪物挂点在脚底，
    /// 因此命中特效要对齐到怪物身体中心：脚底锚点 + 半个渲染身高。
    /// 弹道终点也用同一锚点，避免落在脚底。
    /// </summary>
    private float MeasureTargetCenterOffsetY()
    {
        if (target == null) return 0f;
        var rt = target as RectTransform;
        if (rt == null) rt = target.GetComponent<RectTransform>();
        if (rt != null)
            return rt.rect.height * rt.lossyScale.y * 0.5f;

        // 地图里的怪物是 SpriteRenderer（没有 RectTransform）：用精灵包围盒的半高
        var sr = target.GetComponent<SpriteRenderer>();
        if (sr == null) sr = target.GetComponentInChildren<SpriteRenderer>();
        if (sr != null && sr.sprite != null)
            return sr.bounds.extents.y;
        return 0f;
    }

    private Vector3 TargetCenterWorld()
    {
        Vector3 p = target != null ? target.position : Vector3.zero;
        return p + Vector3.up * _targetCenterOffsetY;
    }

    /// <summary>
    /// 施法特效的锚点：原版技能特效帧的 origin 对齐的是角色 WZ origin（脚下/地面点），
    /// 不是纸娃娃的 navel（本节点中心）。两者差约 (8, -21) 像素，差这一截就会“特效没对上人”。
    /// </summary>
    private Vector2 CastAnchor()
    {
        var r = GetComponent<MapleCharacterRenderer>();
        return r != null ? r.OriginOffset : Vector2.zero;
    }

    /// <summary>
    /// 飞行物起点：原版箭/弹丸从手（武器）出发，而不是脚下。取不到手部锚点时退回 origin。
    /// </summary>
    private Vector2 BallAnchor()
    {
        var r = GetComponent<MapleCharacterRenderer>();
        if (r != null && r.HasHand) return r.HandOffset;
        return CastAnchor();
    }

    private void NotifyHit(Transform t)
    {
        if (t == null) return;
        var mob = t.GetComponent<MobRenderer>();
        if (mob != null) { mob.PlayHit(); return; }
        // 兼容挂在子物体上的情况
        mob = t.GetComponentInChildren<MobRenderer>();
        if (mob != null) { mob.PlayHit(); return; }

        // 地图里的怪物是 MapActor（SpriteRenderer）：只播受击动作，伤害由 PlayerSkills 结算
        var actor = t.GetComponent<MapActor>();
        if (actor == null) actor = t.GetComponentInChildren<MapActor>();
        if (actor != null && actor.reportHit == null) actor.TakeHit(0, 1);
    }

    private void Update()
    {
        if (_phase == Phase.Idle) return;
        float dt = Time.deltaTime;

        if (_phase == Phase.Lead)
        {
            _timer += dt;
            if (_timer >= _leadDur) BeginHit();
            return;
        }

        if (_phase == Phase.Cast)
        {
            _timer += dt;
            float d = Mathf.Max(0.001f, _castFrames[_cursor].delay);
            if (_timer >= d)
            {
                _timer -= d;
                _cursor++;
                if (_cursor >= _castFrames.Count)
                {
                    if (_ballFrames.Count > 0) BeginFlight();
                    else if (_hitFrames.Count > 0) BeginHit();
                    else Stop();
                    return;
                }
                ShowFrame(_castFrames[_cursor], CastAnchor());
            }
            return;
        }

        if (_phase == Phase.Flight)
        {
            _flightT += dt;
            float p = _flightDur > 0f ? Mathf.Clamp01(_flightT / _flightDur) : 1f;
            Vector2 pos = Vector2.Lerp(_flightFrom, _flightTo, p);

            // 弹丸帧按自身 delay 切换
            _timer += dt;
            float d = Mathf.Max(0.001f, _ballFrames[_cursor].delay);
            if (_timer >= d && _cursor < _ballFrames.Count - 1)
            {
                _timer -= d;
                _cursor++;
            }
            ShowFrame(_ballFrames[_cursor], pos);

            if (p >= 1f)
            {
                if (_hitFrames.Count > 0) BeginHit();
                else Stop();
            }
            return;
        }

        if (_phase == Phase.Hit)
        {
            _timer += dt;
            float d = Mathf.Max(0.001f, _hitFrames[_cursor].delay);
            if (_timer >= d)
            {
                _timer -= d;
                _cursor++;
                if (_cursor >= _hitFrames.Count) { Stop(); return; }
                Vector2 pos = CastAnchor();
                if (target != null)
                {
                    Vector3 local = transform.InverseTransformPoint(TargetCenterWorld());
                    pos = new Vector2(local.x, local.y);
                }
                ShowFrame(_hitFrames[_cursor], pos);
            }
        }
    }

    private void ShowFrame(Frame frame, Vector2 pos)
    {
        var tex = GetTexture(frame.page);
        if (tex == null) return;

        if (_current == null)
        {
            _current = new GameObject("SkillEffectFrame", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            _current.transform.SetParent(transform, false);
            var img0 = _current.GetComponent<Image>();
            img0.raycastTarget = false;
        }
        _current.transform.SetAsLastSibling();
        var img = _current.GetComponent<Image>();
        Vector2 pivot = new Vector2(frame.px, frame.py);
        // asset 的 y 已是 Unity 纹理坐标（左下原点），Sprite.Create 的 Rect 同为左下原点，直接用，不能再翻转；
        // 再翻一次会取到图集的其它区域（表现为特效贴图乱掉）。
        var sprite = Sprite.Create(tex, new Rect(frame.x, frame.y, frame.w, frame.h), pivot, 100f);
        img.sprite = sprite;
        // 每帧都会新建 Sprite；旧的要销毁，否则反复播放会持续泄漏 Unity 对象。
        if (_currentSprite != null) Destroy(_currentSprite);
        _currentSprite = sprite;

        var rt = _current.GetComponent<RectTransform>();
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.pivot = pivot;
        rt.sizeDelta = new Vector2(frame.w, frame.h) * scale;
        rt.anchoredPosition = pos + anchorOffset;
        rt.localScale = Vector3.one * scale;
    }

    private Texture2D GetTexture(string page)
    {
        if (string.IsNullOrEmpty(page)) return null;
        if (_textures.TryGetValue(page, out var cached)) return cached;
        string path = page.EndsWith(".png") ? page.Substring(0, page.Length - 4) : page;
        var tex = Resources.Load<Texture2D>("MSC/SkillEffect/" + path);
        if (tex != null) tex.filterMode = FilterMode.Point;
        _textures[page] = tex;
        return tex;
    }

    // 地图中一次施法、在途弹丸和多目标命中可以同时存在。
    private readonly List<RawImage> layers = new List<RawImage>();

    public void SetIcon(RawImage icon, int skillId, string state = "icon")
    {
        var frames = skillId == 0 ? null : LoadFrames(skillId);
        var frame = frames?.Find(f => f.path == state) ?? frames?.Find(f => f.path == "icon");
        icon.enabled = frame != null && SetRegion(icon, frame);
        icon.raycastTarget = false;
    }

    private bool SetRegion(RawImage image, Frame f)
    {
        Texture2D tex = GetTexture(f.page);
        if (tex == null || f.w <= 0 || f.h <= 0) return false;
        image.texture = tex;
        image.uvRect = new Rect(f.x / tex.width, f.y / tex.height, f.w / tex.width, f.h / tex.height);
        return true;
    }

    private List<Frame> Track(MapSkillBook.Entry skill, int characterLevel, string category, int index)
    {
        // 先匹配动作分组，再就近选不超过当前角色/技能等级的帧组。
        var frames = new List<Frame>();
        int best = -1;
        string selected = null;
        foreach (var f in LoadFrames(skill.id))
        {
            if (f.group == null || CategoryOf(f.group.Split('/')[0]) != category) continue;
            int score = f.group == category + "/" + index ? 30000 :
                f.group == category ? 20000 : f.group == category + index ? 10000 : 0;
            if (f.path.StartsWith("CharLevel/") || f.path.StartsWith("level/"))
            {
                int limit = f.path.StartsWith("CharLevel/") ? characterLevel : skill.level;
                if (!int.TryParse(f.path.Split('/')[1], out int n) || n > limit) continue;
                score += n + 1;
            }
            if (score > best)
            {
                best = score;
                selected = f.group;
                frames.Clear();
            }
            if (score == best && selected == f.group) frames.Add(f);
        }
        frames.Sort((a, b) => FrameNumber(a.path).CompareTo(FrameNumber(b.path)));
        return frames;
    }

    private static int FrameNumber(string path)
    {
        int.TryParse(path.Substring(path.LastIndexOf('/') + 1), out int n);
        return n;
    }

    public void CastLayer(MapSkillBook.Entry skill, int characterLevel, int variant, float rate)
    {
        var frames = Track(skill, characterLevel, "effect", variant);
        if (frames.Count > 0) StartCoroutine(Animate(frames, null, 0, rate));
        if (!skill.IsBurster) return;

        // effect0 是起手，effect1..3 分别在 600/750/900ms 出枪。
        // 每层的首帧透明占位自带延时，必须从同一时刻开始播放。
        var source = LoadFrames(skill.id);
        for (int i = 0; i <= skill.attackCount; i++)
        {
            string key = "effect" + i;
            var layer = source.FindAll(f => f.group == key);
            if (layer.Count == 0) continue;
            layer.Sort((a,b) => FrameNumber(a.path).CompareTo(FrameNumber(b.path)));
            StartCoroutine(Animate(layer, null, 0, rate));
        }
    }

    // 目标提供世界坐标，角色移动、转身和目标移动均不改变弹丸的发射点。
    public void Strike(MapSkillBook.Entry skill, int characterLevel, int stage,
        System.Func<Vector3?> targetCenter, System.Action onImpact)
    {
        var ball = Track(skill, characterLevel, "ball", 0);
        if (ball.Count == 0) { Impact(); return; }
        Vector3 from = transform.TransformPoint(BallAnchor());
        Vector3 to = targetCenter?.Invoke() ?? transform.TransformPoint(BallAnchor() + Vector2.left * 270);
        float distance = transform.InverseTransformVector(to - from).magnitude;
        float duration = Mathf.Clamp(distance / Mathf.Max(flightSpeed, 1), flightMinSeconds, flightMaxSeconds);
        Vector3? Position(float t)
        {
            if (targetCenter != null)
            {
                Vector3? current = targetCenter();
                if (!current.HasValue) return null;
                to = current.Value;
            }
            return Vector3.Lerp(from, to, t);
        }
        StartCoroutine(Animate(ball, Position, duration, 1f, Impact));

        void Impact()
        {
            Vector3? point = targetCenter?.Invoke();
            if (!point.HasValue) return;
            var hit = Track(skill, characterLevel, "hit", stage);
            if (hit.Count > 0) StartCoroutine(Animate(hit, _ => targetCenter() ?? point, 0, 1f));
            onImpact?.Invoke();
        }
    }

    private System.Collections.IEnumerator Animate(List<Frame> frames, System.Func<float, Vector3?> position,
        float duration, float rate, System.Action finished = null)
    {
        var image = new GameObject("SkillEffectFrame", typeof(RectTransform), typeof(RawImage)).GetComponent<RawImage>();
        layers.Add(image);
        image.raycastTarget = false;
        var rt = image.rectTransform;
        rt.SetParent(transform, false);
        float initialSign = Mathf.Sign(transform.localScale.x);
        float elapsed = 0, next = 0;
        int cursor = 0;
        bool cancelled = false;
        while (duration <= 0 || elapsed < duration)
        {
            while (elapsed >= next)
            {
                if (cursor == frames.Count)
                {
                    if (duration <= 0) break;
                    cursor = 0;
                }
                Frame f = frames[cursor++];
                image.enabled = SetRegion(image, f);
                rt.pivot = new Vector2(f.px, f.py);
                rt.sizeDelta = new Vector2(f.w, f.h);
                next += Mathf.Max(0.01f, f.delay / rate);
            }
            if (elapsed >= next && duration <= 0) break;
            if (position != null)
            {
                var point = position(duration > 0 ? elapsed / duration : 0);
                if (!point.HasValue) { cancelled = true; break; }
                rt.position = point.Value;
            }
            rt.localScale = new Vector3(initialSign * Mathf.Sign(transform.localScale.x), 1, 1);
            rt.SetAsLastSibling();
            yield return null;
            elapsed += Time.deltaTime;
        }
        layers.Remove(image);
        image.gameObject.SetActive(false);
        Destroy(image.gameObject);
        if (!cancelled) finished?.Invoke();
    }

    public void Stop()
    {
        StopAllCoroutines();
        foreach (var layer in layers)
        {
            if (layer == null) continue;
            layer.gameObject.SetActive(false);
            Destroy(layer.gameObject);
        }
        layers.Clear();
        _phase = Phase.Idle;
        if (_current != null)
        {
            Destroy(_current);
            _current = null;
        }
        if (_currentSprite != null)
        {
            Destroy(_currentSprite);
            _currentSprite = null;
        }
    }

    private void OnDisable() => Stop();

    // ------------------------------------------------------------------
    // 数据：帧解析与“变体组 / 命中段”查询
    // ------------------------------------------------------------------

    /// <summary>读取并解析技能特效 JSON（按技能缓存，播放与变体/段数查询共用一份）。</summary>
    private List<Frame> LoadFrames(int skillId)
    {
        if (_frameCache.TryGetValue(skillId, out var cached)) return cached;

        var parsed = new List<Frame>();
        _frameCache[skillId] = parsed;

        var ta = Resources.Load<TextAsset>("MSC/SkillEffect/" + skillId);
        if (ta == null) return parsed;
        var root = MiniJson.Parse(ta.text) as Dictionary<string, object>;
        if (root == null) return parsed;

        float fallback = defaultDelay;
        if (root.TryGetValue("defaultDelayMs", out var d) && d is long ms && ms > 0)
            fallback = ms * 0.001f;
        if (!root.TryGetValue("frames", out var framesRaw) || !(framesRaw is List<object> list))
            return parsed;

        foreach (var raw in list)
        {
            if (!(raw is Dictionary<string, object> node)) continue;
            float delay = 0f;
            if (node.TryGetValue("delayMs", out var dm))
            {
                long dms = dm is long l ? l : (dm is double dd ? (long)dd : 0);
                if (dms > 0) delay = dms * 0.001f;
            }
            string path = Str(node, "path");
            parsed.Add(new Frame
            {
                path = path,
                group = GroupKey(path),
                page = Str(node, "page"),
                x = Num(node, "x"), y = Num(node, "y"),
                w = Num(node, "w"), h = Num(node, "h"),
                px = Num(node, "px"), py = Num(node, "py"),
                delay = delay > 0 ? delay : fallback,
            });
        }
        return parsed;
    }

    /// <summary>施法特效有几套（effect/0、effect/1… 或 effect、effect0…）。多 action 技能按武器配对用。</summary>
    public int EffectVariantCount(int skillId) => DistinctGroups(LoadFrames(skillId), "effect").Count;

    /// <summary>命中特效有几组（hit/0、hit/1…），即攻击段数。</summary>
    public int HitStageCount(int skillId) => DistinctGroups(LoadFrames(skillId), "hit").Count;

    private static List<string> DistinctGroups(List<Frame> frames, string category)
    {
        var keys = new List<string>();
        foreach (var f in frames)
        {
            if (string.IsNullOrEmpty(f.group)) continue;
            if (CategoryOf(f.group.Split('/')[0]) != category) continue;
            if (!keys.Contains(f.group)) keys.Add(f.group);
        }
        return keys;
    }

    /// <summary>取第 index 套帧；index&lt;0、只有一套或索引无效时原样返回（沿用旧逻辑）。</summary>
    private static List<Frame> FilterByGroup(List<Frame> frames, string category, int index)
    {
        if (index < 0) return frames;
        var keys = DistinctGroups(frames, category);
        if (keys.Count <= 1) return frames;
        string key = keys[Mathf.Clamp(index, 0, keys.Count - 1)];
        var filtered = new List<Frame>();
        foreach (var f in frames)
            if (f.group == key) filtered.Add(f);
        return filtered.Count > 0 ? filtered : frames;
    }

    /// <summary>帧的“组”键：去掉 level/CharLevel 前缀后的 effect/0、effect0、hit/0 等。</summary>
    private static string GroupKey(string path)
    {
        if (string.IsNullOrEmpty(path)) return null;
        var seg = path.Split('/');
        int i = 0;
        while (i + 1 < seg.Length && (seg[i] == "level" || seg[i] == "CharLevel")) i += 2;
        if (i >= seg.Length) return null;
        string top = seg[i];
        if (CategoryOf(top) == null) return null;
        return (seg.Length - i >= 3) ? top + "/" + seg[i + 1] : top;
    }

    /// <summary>按类别选一组帧（等级组优先取精确/最高）。</summary>
    private static FrameGroup SelectGroup(List<Frame> all, string category, int wantLevel)
    {
        var groups = new Dictionary<string, FrameGroup>();
        foreach (var f in all)
        {
            if (!Classify(f.path ?? "", out var cat, out var grpLevel, out var key)) continue;
            if (cat != category) continue;
            if (!groups.TryGetValue(key, out var g))
                groups[key] = g = new FrameGroup { Level = grpLevel, Key = key };
            g.Frames.Add(f);
        }
        if (groups.Count == 0) return null;

        FrameGroup exact = null, noLevel = null, highest = null;
        foreach (var g in groups.Values)
        {
            if (g.Frames.Count == 0) continue;
            if (wantLevel > 0 && g.Level == wantLevel) exact = g;
            if (g.Level < 0 && (noLevel == null || g.Key == "effect" ||
                (noLevel.Key != "effect" && g.Frames.Count > noLevel.Frames.Count)))
                noLevel = g;
            if (g.Level >= 0 && (highest == null || g.Level > highest.Level ||
                (g.Level == highest.Level && g.Frames.Count > highest.Frames.Count)))
                highest = g;
        }
        if (wantLevel > 0 && exact != null) return exact;
        if (highest != null) return highest;
        return noLevel;
    }

    private static bool Classify(string path, out string category, out int level, out string key)
    {
        category = null;
        level = -1;
        key = null;
        if (string.IsNullOrEmpty(path) || path.StartsWith("icon")) return false;

        var seg = path.Split('/');
        if (seg.Length >= 3 && (seg[0] == "CharLevel" || seg[0] == "level") &&
            int.TryParse(seg[1], out level))
        {
            string cat = CategoryOf(seg[2]);
            if (cat != null)
            {
                category = cat;
                key = seg[0] + "/" + seg[1] + "/" + seg[2];
                return true;
            }
        }
        string first = seg[0];
        string topCat = CategoryOf(first);
        if (topCat != null)
        {
            category = topCat;
            key = first;
            level = -1;
            return true;
        }
        return false;
    }

    private static string CategoryOf(string token)
    {
        if (token == "effect" || token == "ball" || token == "hit") return token;
        if (token.StartsWith("effect")) return "effect";
        return null;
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
