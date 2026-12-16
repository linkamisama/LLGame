using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 地图里的 NPC / 怪物：一个 SpriteRenderer + 按动作循环播放的帧，
/// 怪物还有 HP、受击（hit1 + 闪白 + 击退）和死亡（die1 → 消失 → 复活）。
///
/// 数据来自 Resources/MSC/Npc|Mob/&lt;id&gt;.json（export_npc.py / export_mob.py）。
/// 排序用 SpriteRenderer.sortingOrder，和地图 tile/obj 共用同一套序号。
/// </summary>
public class MapActor : MonoBehaviour
{
    public string kind = "Npc";     // "Npc" / "Mob"
    public string actorId = "";
    public string action = "stand";
    public float scale = 1f;

    /// <summary>死亡后多久复活（秒）。</summary>
    public float RespawnDelay = 4f;

    private SpriteRenderer sr;
    private List<ActorFrameInfo> frames;
    private Dictionary<string, List<ActorFrameInfo>> groups;
    private int index;
    private float timer;
    private int defaultDelay = 180;
    private bool looping = true;

    private FootholdMap patrolFootholds;
    private float patrolLeft;
    private float patrolRight;
    private float patrolSpeed = 55f;
    private bool movingRight = true;
    private bool patrolling;

    private int maxHp = 100;
    private int hp = 100;
    private bool alive = true;
    private bool reacting;      // 受击/死亡动画期间不做别的
    private bool reactNeedsFull;
    private Vector3 homePos;
    private Color baseColor = Color.white;

    public System.Action<int> reportHit;
    // 服务器大约每 150ms 发送一个位置。用同一段的起点、终点和时钟匀速插值。
    private const float SnapshotPeriod = 0.15f;
    // 留约 1.5 个 60Hz 画面帧的余量，降低网络抖动造成的到点停顿，不越过服务端终点。
    private const float JitterMargin = 0.025f;
    private Vector3 segmentStart, serverTarget;
    private float snapshotTime, segmentDuration;
    private bool targetRight;
    private bool synced;

    public void Offline()
    {
        reportHit = null;
        synced = false;
        if (!alive && gameObject.activeInHierarchy)
        {
            StopAllCoroutines();
            alive = true;
            reacting = reactNeedsFull = false;
            hp = maxHp;
            sr.enabled = true;
            sr.color = baseColor;
            PlayAction(patrolling ? "move" : "stand", true);
        }
    }

    public void SyncPosition(int x, int y, bool right, int health)
    {
        if (!gameObject.activeInHierarchy) return;
        float now = Time.unscaledTime;
        var target = new Vector3(x / GameMapView.PixelsPerUnit, -y / GameMapView.PixelsPerUnit, 0f);
        float interval = now - snapshotTime;
        bool reset = !synced || (!alive && health > 0) || interval > 0.75f ||
                     (target - transform.localPosition).sqrMagnitude > 1f;
        if (reset)
        {
            transform.localPosition = target;
            segmentDuration = SnapshotPeriod + JitterMargin;
        }
        else
        {
            // 收包时先采样旧轨迹。避免 Update 的执行顺序让这一帧没有位移。
            if (alive) SamplePosition(now);
            // 短时间内收到多个积压包时保留原来的播放节奏。
            if (interval >= 0.08f && interval <= 0.35f)
                segmentDuration = Mathf.Lerp(segmentDuration,
                    Mathf.Max(SnapshotPeriod, interval) + JitterMargin, 0.2f);
        }
        snapshotTime = now;
        segmentStart = transform.localPosition;
        serverTarget = target;
        targetRight = right;
        synced = true;
        // 在巡逻端点，转向标记随终点提前到达。走到端点再转身。
        SetFacing(alive && !reacting && Mathf.Abs(target.x - segmentStart.x) > 0.005f
            ? target.x > segmentStart.x : right);
        hp = health;
        if (alive == (health > 0)) return;
        StopAllCoroutines();
        alive = health > 0;
        sr.enabled = alive;
        sr.color = baseColor;
        reactNeedsFull = reacting = !alive;
        if (alive) PlayAction(patrolling ? "move" : "stand", true);
    }

    public void SyncDamage(int health, bool mine)
    {
        if (!alive || !gameObject.activeInHierarchy) return;
        hp = health;
        if (hp == 0)
        {
            StopAllCoroutines();
            alive = false;
            reactNeedsFull = true;
            reacting = false;
            sr.color = baseColor;
            PlayAction("die1", false);
            if (mine) onKilled?.Invoke(this);
            StartCoroutine(HideDead());
        }
        else if (!reacting) StartCoroutine(HitRoutine(0));
    }

    private IEnumerator HideDead()
    {
        yield return new WaitForSeconds(CurrentDuration() + 0.2f);
        sr.enabled = false;
    }

    public bool IsAlive => alive;
    public bool IsMob => kind == "Mob";
    public bool IsNpc => kind == "Npc";
    public string NpcId => actorId;

    /// <summary>击杀奖励（来自 Mob 的 info/exp、info/level）。</summary>
    public int ExpReward { get; private set; }
    public int MobLevel { get; private set; }
    private int contactDamage;
    private float contactWidth, contactHeight;
    public Vector3 HitCenter => sr != null && sr.sprite != null ? sr.bounds.center : transform.position + Vector3.up * 0.3f;
    public Vector3 DamagePosition => new Vector3(transform.position.x,
        sr != null && sr.sprite != null ? sr.bounds.max.y + 0.09f : transform.position.y + 0.6f, transform.position.z);

    public int OfflineContact(Vector2 feet)
    {
        if (reportHit != null || !alive || !isActiveAndEnabled || !IsMob) return 0;
        float dy = MapY - feet.y;
        return Mathf.Abs(MapX - feet.x) <= contactWidth && dy >= -43 && dy <= contactHeight ? contactDamage : 0;
    }

    /// <summary>被打死时回调一次（掉金币、加经验由 GameMapView 接）。</summary>
    public System.Action<MapActor> onKilled;
    public float MapX => transform.localPosition.x * GameMapView.PixelsPerUnit;
    public float MapY => -transform.localPosition.y * GameMapView.PixelsPerUnit;

    public static MapActor Create(Transform parent, string kind, string id, string action, int sortingOrder,
        float scale)
    {
        var go = new GameObject(kind + "_" + id);
        go.transform.SetParent(parent, false);
        var actor = go.AddComponent<MapActor>();
        actor.kind = kind;
        actor.actorId = id;
        actor.Build(action, sortingOrder, scale);
        return actor;
    }

    private void Build(string requestedAction, int sortingOrder, float actorScale)
    {
        sr = gameObject.GetComponent<SpriteRenderer>();
        if (sr == null) sr = gameObject.AddComponent<SpriteRenderer>();
        sr.sortingOrder = sortingOrder;
        scale = actorScale <= 0f ? 1f : actorScale;
        transform.localScale = new Vector3(scale, scale, 1f);

        var sheet = ActorSheets.Load(kind, actorId);
        if (sheet == null)
        {
            // 资源没导出：直接隐藏，避免每帧刷警告
            gameObject.SetActive(false);
            return;
        }
        if (sheet.defaultDelayMs > 0) defaultDelay = sheet.defaultDelayMs;
        if (sheet.maxHp > 0) { maxHp = sheet.maxHp; hp = maxHp; }
        ExpReward = sheet.exp;
        MobLevel = sheet.level;
        if (sheet.contactAttack > 0 && sheet.frames != null && sheet.frames.Length > 0)
        {
            var pose = System.Array.Find(sheet.frames, f => f.path.StartsWith("stand/")) ?? sheet.frames[0];
            contactWidth = 10 + pose.w * 0.38f;
            contactHeight = pose.h * 0.85f;
            contactDamage = Mathf.Max(1, (sheet.contactAttack + 2) / 4);
        }

        groups = ActorSheets.Group(sheet);
        frames = PickGroup(groups, requestedAction);
        if (frames == null || frames.Count == 0)
        {
            gameObject.SetActive(false);
            return;
        }
        action = requestedAction;
        index = 0;
        timer = 0f;
        Show();
    }

    /// <summary>优先用请求的动作，其次 stand / idle / 第一组（NPC 有的只有 "Npc/0" 一组）。</summary>
    private static List<ActorFrameInfo> PickGroup(Dictionary<string, List<ActorFrameInfo>> groups, string requested)
    {
        List<ActorFrameInfo> list;
        if (!string.IsNullOrEmpty(requested) && groups.TryGetValue(requested, out list)) return list;
        string[] fallbacks = { "stand", "idle", "Npc", "move" };
        foreach (var name in fallbacks)
        {
            if (groups.TryGetValue(name, out list) && list.Count > 0) return list;
        }
        foreach (var pair in groups)
        {
            if (pair.Value.Count > 0) return pair.Value;
        }
        return null;
    }

    /// <summary>摆好位置后调用：记下复活点。</summary>
    public void SetHome()
    {
        homePos = transform.localPosition;
    }

    /// <summary>怪物在 rx0..rx1 之间来回走（原版的巡逻范围），并贴着 foothold 走。</summary>
    public void EnablePatrol(FootholdMap footholds, float leftWz, float rightWz, float speed)
    {
        if (footholds == null) return;
        patrolFootholds = footholds;
        patrolLeft = Mathf.Min(leftWz, rightWz);
        patrolRight = Mathf.Max(leftWz, rightWz);
        if (patrolRight - patrolLeft < 8f) return;
        patrolSpeed = speed > 0 ? speed : 55f;
        patrolling = true;
        SetFacing(movingRight);
        if (!reacting) PlayAction("move", true);
    }

    // ---------------------------------------------------------------- 受击 / 死亡
    /// <summary>挨一下。返回是否被打死。knockDir 1 = 向右击退，-1 = 向左。</summary>
    public bool TakeHit(int damage, int knockDir)
    {
        if (!alive || reactNeedsFull) return false;
        if (reportHit != null) { reportHit(damage); return false; }
        hp -= damage;
        if (hp <= 0) { hp = 0; StartCoroutine(DieRoutine(knockDir)); return true; }
        if (!reacting) StartCoroutine(HitRoutine(knockDir));
        return false;
    }

    private IEnumerator HitRoutine(int knockDir)
    {
        reacting = true;
        PlayAction("hit1", false);
        float duration = CurrentDuration();
        sr.color = new Color(1.6f, 1.6f, 1.6f, 1f);   // 闪白
        // 击退：最多离开原位 60 像素，避免被越打越远
        float knockX = transform.localPosition.x + knockDir * 6f / GameMapView.PixelsPerUnit;
        float limit = 60f / GameMapView.PixelsPerUnit;
        if (Mathf.Abs(knockX - homePos.x) <= limit)
            transform.localPosition = new Vector3(knockX, transform.localPosition.y, 0f);
        yield return new WaitForSeconds(duration);
        sr.color = baseColor;
        reacting = false;
        if (patrolling) PlayAction("move", true);
        else PlayAction("stand", true);
    }

    private IEnumerator DieRoutine(int knockDir)
    {
        alive = false;
        reacting = true;
        reactNeedsFull = true;
        PlayAction("die1", false);
        // 死亡也击退一点，但同样不越界
        float dieX = transform.localPosition.x + knockDir * 8f / GameMapView.PixelsPerUnit;
        float dieLimit = 70f / GameMapView.PixelsPerUnit;
        if (Mathf.Abs(dieX - homePos.x) <= dieLimit)
            transform.localPosition = new Vector3(dieX, transform.localPosition.y, 0f);
        if (onKilled != null) onKilled(this);
        yield return new WaitForSeconds(CurrentDuration() + 0.2f);
        sr.enabled = false;

        yield return new WaitForSeconds(RespawnDelay);

        // 复活回原位
        hp = maxHp;
        alive = true;
        reacting = false;
        reactNeedsFull = false;
        transform.localPosition = homePos;
        sr.color = baseColor;
        sr.enabled = true;
        PlayAction(patrolling ? "move" : "stand", true);
        movingRight = true;
        SetFacing(true);
    }

    private void SamplePosition(float now)
    {
        float t = (now - snapshotTime) / segmentDuration;
        transform.localPosition = Vector3.Lerp(segmentStart, serverTarget, t);
        if (t >= 1f && (transform.localScale.x < 0f) != targetRight) SetFacing(targetRight);
    }

    // ---------------------------------------------------------------- 帧播放
    private void Update()
    {
        // 受击只暂停本地巡逻。在线位移由服务器决定，受击和死亡的帧时钟仍需推进。
        if (synced && alive) SamplePosition(Time.unscaledTime);
        else if (!synced && patrolling && !reacting && alive) UpdatePatrol();
        if (frames == null || frames.Count <= 1 || sr == null || !sr.enabled) return;
        if (!looping && index >= frames.Count - 1) return;

        float delay = FrameDelay();
        timer += Time.deltaTime;
        while (timer >= delay)
        {
            timer -= delay;
            index = (index + 1) % frames.Count;
            Show();
            if (!looping && index >= frames.Count - 1) break;
            delay = FrameDelay();
        }
    }

    private float FrameDelay()
    {
        return frames[index].delayMs > 0 ? frames[index].delayMs / 1000f : defaultDelay / 1000f;
    }

    /// <summary>当前这组帧播完一轮需要多久（毫秒累加）。</summary>
    private float CurrentDuration()
    {
        if (frames == null || frames.Count == 0) return 0.2f;
        float total = 0f;
        for (int i = 0; i < frames.Count; i++)
            total += frames[i].delayMs > 0 ? frames[i].delayMs / 1000f : defaultDelay / 1000f;
        return Mathf.Max(0.08f, total);
    }

    private void PlayAction(string name, bool loop)
    {
        if (groups == null) return;
        List<ActorFrameInfo> list;
        if (!groups.TryGetValue(name, out list) || list.Count == 0) return;
        frames = list;
        action = name;
        looping = loop;
        index = 0;
        timer = 0f;
        Show();
    }

    private void Show()
    {
        var f = frames[index];
        var sprite = ActorSheets.GetSprite(kind, actorId, f);
        if (sprite != null) sr.sprite = sprite;
    }

    private void UpdatePatrol()
    {
        float x = MapX;
        float step = patrolSpeed * Time.deltaTime;
        x += movingRight ? step : -step;
        if (x >= patrolRight) { x = patrolRight; movingRight = false; }
        if (x <= patrolLeft) { x = patrolLeft; movingRight = true; }
        // 每次巡逻都按当前移动方向摆朝向：出生朝向来自 life.f，
        // 但开始巡逻后必须跟移动方向一致，否则会「倒着走」。
        SetFacing(movingRight);
        // 贴着脚下的 foothold（找不到就保持原来的高度）
        float unityY = transform.localPosition.y * GameMapView.PixelsPerUnit;
        FootholdMap.Segment seg;
        if (patrolFootholds.FindNear(x, unityY, 6f, 26f, out seg))
            unityY = seg.YAt(Mathf.Clamp(x, seg.minX, seg.maxX));
        transform.localPosition = new Vector3(x / GameMapView.PixelsPerUnit,
            unityY / GameMapView.PixelsPerUnit, 0f);
    }

    public void SetFacing(bool right)
    {
        // 怪物/NPC 的 WZ 原图和纸娃娃一样是**朝左**画的：
        // 朝右必须镜像（scale.x = -1），朝左保持原图（+1）。
        var s = transform.localScale;
        s.x = Mathf.Abs(s.x) * (right ? -1f : 1f);
        transform.localScale = s;
    }
}
