using UnityEngine;

/// <summary>
/// 在 Foothold 上走动的角色控制器（不用物理引擎，原版就是按 foothold 直线算的）。
/// 支持：走 / 跳 / 下跳 / 下台阶 / 爬梯子绳子 / 踩传送门换图。
///
/// 物理参数按原版量级（地图像素 = 世界像素）：
///   走速 100% = 125 px/s，跳跃初速 555 px/s，重力 2000 px/s²，最大下落 670 px/s
///   → 跳高约 77px，滞空约 0.55s（原版就是这样：跳得高、滞空长、走速不快）
///
/// 内部位置一律用 WZ 坐标（x 向右、y 向下、单位 = 地图像素），写回 Unity 时换算成
/// 世界坐标 (x/100, -y/100)，与地图和纸娃娃的 100 PPU 对齐。
/// </summary>
[DisallowMultipleComponent]
public class PlayerWalker : MonoBehaviour
{
    /// <summary>100% 移动速度对应的地图像素/秒。</summary>
    public const float BaseWalkSpeed = 125f;
    /// <summary>100% 跳跃力对应的起跳初速（px/s）。</summary>
    public const float BaseJumpSpeed = 555f;
    /// <summary>重力（px/s²）。</summary>
    public const float Gravity = 2000f;
    /// <summary>最大下落速度（px/s）。</summary>
    public const float MaxFallSpeed = 670f;

    [Header("手感微调")]
    /// <summary>下跳后多长时间内不吃 foothold（穿过当前平台）。</summary>
    public float DropThroughTime = 0.22f;
    /// <summary>撞竖直 foothold（墙）时的角色高度。</summary>
    public float BodyHeight = 46f;
    /// <summary>传送门的触发半径。</summary>
    public float PortalRadius = 45f;
    /// <summary>梯子/绳子的横向吸附距离。</summary>
    public float LadderRadiusX = 16f;
    /// <summary>和 NPC 搭话的距离。</summary>
    public float NpcRadius = 60f;
    /// <summary>爬梯速度（px/s）。</summary>
    public float ClimbSpeed = 130f;
    /// <summary>站在地上时，脚下 foothold 允许的高度差（px）；超过就判定悬空、开始下落。</summary>
    public float GroundSnap = 40f;
    /// <summary>地图左右边界再往里收多少像素（原版 VR 边界）。</summary>
    public float MapMargin = 6f;

    private GameMapView view;
    private MapleCharacterRenderer characterRenderer;
    private MapleCharacterAnimator animator;
    private PlayerStats stats;
    private FootholdMap Footholds => view != null ? view.Footholds : null;

    private Vector2 position;
    private bool onGround;
    private FootholdMap.Segment currentSegment;
    private float verticalSpeed;
    private string playingAction;
    private bool facingRight = true;

    private bool climbing;
    private float grabAfter;
    private float immuneUntil;

    public void ReceiveContact(int damage, bool server)
    {
        if (damage <= 0 || stats == null || (!server && Time.time < immuneUntil)) return;
        int loss = Mathf.Min(damage, stats.hp);
        stats.hp -= loss;
        immuneUntil = Time.time + 1.5f;
        view.ShowContact(characterRenderer, loss);
        if (stats.hp == 0)
        {
            Respawn();
            stats.hp = stats.maxHp;
            view.ShowText(transform.position + Vector3.up, "已在出生点复活", Color.white);
        }
    }

    public void CheckOfflineContact()
    {
        if (Time.time < immuneUntil) return;
        foreach (var mob in view.Actors)
        {
            int damage = mob.OfflineContact(position);
            if (damage <= 0) continue;
            ReceiveContact(damage, false);
            break;
        }
    }
    private MapLadderInfo currentLadder;

    private MapPortalInfo pendingPortal;
    private MapActor pendingNpc;

    private float animLockUntil;
    private bool animLocked;
    private PlayerSkills skillPlayer;
    private bool Casting => skillPlayer != null && skillPlayer.Casting;
    private bool inputBlocked;
    /// <summary>下跳时要穿过的平台（只忽略这一条，不是所有 foothold）。</summary>
    private int dropIgnoreId;
    private float dropIgnoreUntil;

    /// <summary>当前走路速度（px/s），受角色 speed 影响。</summary>
    public float WalkSpeed => BaseWalkSpeed * (stats != null ? stats.MoveSpeedFactor : 1f);
    /// <summary>当前起跳初速（px/s），受角色 jump 影响。</summary>
    public float JumpSpeed => BaseJumpSpeed * Mathf.Sqrt(stats != null ? stats.JumpPowerFactor : 1f);

    public Vector2 Position => position;
    public bool OnGround => onGround;
    public bool Climbing => climbing;
    public bool FacingRight => facingRight;
    public bool ActionLocked => Casting || (animLocked && Time.time < animLockUntil);
    public bool InputBlocked => inputBlocked;
    public MapPortalInfo PendingPortal => pendingPortal;
    public MapActor PendingNpc => pendingNpc;

    /// <summary>当前站在哪条 foothold 上（0 = 不在任何线上），调试 HUD 用。</summary>
    public int GroundSegmentId => onGround ? currentSegment.id : 0;

    /// <summary>对话/菜单期间锁住移动（保持站立，不响应任何操作）。</summary>
    public void SetInputBlocked(bool blocked)
    {
        inputBlocked = blocked;
        if (blocked && animator != null && !climbing && !ActionLocked)
        {
            animLocked = false;
            playingAction = null;
            Play("stand1", true);
        }
    }

    /// <summary>攻击动画期间锁住动作与移动，避免走路帧把攻击帧顶掉。</summary>
    public void LockAction(float seconds)
    {
        animLockUntil = Time.time + Mathf.Max(0.05f, seconds);
        animLocked = true;
    }

    public void Configure(GameMapView mapView, MapleCharacterRenderer renderer,
        MapleCharacterAnimator characterAnimator, PlayerStats playerStats)
    {
        view = mapView;
        characterRenderer = renderer;
        animator = characterAnimator;
        skillPlayer = GetComponent<PlayerSkills>();
        stats = playerStats;
        // 进图先把朝向应用一次（原图朝左，默认朝右要镜像）
        lastFacing = facingRight;
        ApplyFacing(facingRight);
    }

    /// <summary>回到当前地图的出生点（pt = 0 的传送门）。</summary>
    public void Respawn()
    {
        if (view == null || view.Map == null) return;
        var spawn = view.Map.Data.spawn;
        TeleportTo(spawn.x, spawn.y);
    }

    /// <summary>换图后把角色放到指定 WZ 坐标，并吸附到脚下最近的 foothold。</summary>
    public void TeleportTo(float wzX, float wzY, bool resume = false)
    {
        position = new Vector2(wzX, wzY);
        grabAfter = 0;
        animLocked = false;
        playingAction = null;
        if (animator != null) animator.playing = true;
        climbing = false;
        currentLadder = null;
        verticalSpeed = 0f;
        onGround = false;
        currentSegment = default(FootholdMap.Segment);
        clampReady = false;

        FootholdMap.Segment seg;
        // 出生优先往下落（原版落地就是站到脚下的地面），实在没有才用"最近"
        if (Footholds != null && (resume
            ? Footholds.FindUnderFoot(position.x, -position.y, 0.6f, out seg)
            : (Footholds.FindBelow(position.x, -position.y, 300f, out seg) ||
               Footholds.FindUnderFoot(position.x, -position.y, 320f, out seg))))
        {
            currentSegment = seg;
            position.y = -seg.YAt(position.x);
            onGround = true;
        }
        if (view != null) view.SetPlayerSegment(currentSegment);
        ApplyTransform();
        Play(onGround ? "stand1" : "jump", true);
    }

    private void Update()
    {
        if (view == null || view.Map == null || Footholds == null) return;

        float dt = Mathf.Min(Time.deltaTime, 0.05f);
        if (inputBlocked)
        {
            ApplyTransform();
            return;
        }
        if (animLocked)
        {
            if (!ActionLocked)
            {
                animLocked = false;
                if (animator != null) animator.playRate = 1f;
                playingAction = null;   // 解锁后让下一次 Play 重新接管
            }
            else
            {
                // 出招中：不接受移动/跳跃输入，但空中还是要继续下落的
                if (!onGround && !climbing) StepInAir(0f, dt);
                ApplyTransform();
                return;
            }
        }

        float axis = 0f;
        if (Input.GetKey(KeyCode.LeftArrow) || Input.GetKey(KeyCode.A)) axis -= 1f;
        if (Input.GetKey(KeyCode.RightArrow) || Input.GetKey(KeyCode.D)) axis += 1f;
        float vertical = 0f;
        if (Input.GetKey(KeyCode.UpArrow) || Input.GetKey(KeyCode.W)) vertical += 1f;
        if (Input.GetKey(KeyCode.DownArrow) || Input.GetKey(KeyCode.S)) vertical -= 1f;

        bool upPressed = Input.GetKeyDown(KeyCode.UpArrow) || Input.GetKeyDown(KeyCode.W);
        bool jump = Input.GetKeyDown(KeyCode.Space) || Input.GetKeyDown(KeyCode.LeftAlt) ||
                    Input.GetKeyDown(KeyCode.RightAlt);
        if (Input.GetKeyDown(KeyCode.R)) Respawn();

        if (axis != 0f)
        {
            facingRight = axis > 0f;
        }

        if (climbing)
            StepClimbing(axis, vertical, jump);
        else if (!jump && vertical != 0 && Time.time >= grabAfter &&
                 view.TryFindLadder(position.x, position.y, LadderRadiusX, vertical > 0, onGround, out var ladder))
            BeginClimb(ladder);
        else if (onGround)
            StepOnGround(axis, vertical, upPressed, jump, dt);
        else
            StepInAir(axis, dt);

        if (facingRight != lastFacing)
        {
            lastFacing = facingRight;
            ApplyFacing(facingRight);
        }

        ApplyTransform();
    }

    private bool lastFacing = true;

    // ---------------------------------------------------------------- 地面
    private void StepOnGround(float axis, float vertical, bool upPressed, bool jump, float dt)
    {
        if (upPressed)
        {
            // 已优先处理攀爬，剩余上键交给传送门和 NPC。
            var portal = view.FindPortalNear(position.x, position.y, PortalRadius);
            if (portal != null)
            {
                pendingPortal = portal;
                return;
            }
            // 没有传送门也没有梯子：看看脚下有没有 NPC 可以搭话
            var npc = view.FindNpcNear(position.x, position.y, NpcRadius);
            if (npc != null)
            {
                pendingNpc = npc;
                return;
            }
        }

        // 下跳：站在地上按 ↓ + 跳 → 穿过当前这一块平台往下掉
        if (jump && vertical < 0f && onGround)
        {
            onGround = false;
            verticalSpeed = -120f;
            dropIgnoreId = currentSegment.id;
            dropIgnoreUntil = Time.time + DropThroughTime;
            Play("jump", true);
            return;
        }

        // 原版做法：x 先自由移动（横向不挡），再重新找「脚底下是哪条线」。
        // 不依赖 foothold 的 next/prev 链条，所以不会因为链条断裂而卡住。
        position.x = ClampToMapX(position.x + axis * WalkSpeed * dt);

        FootholdMap.Segment under;
        if (!Footholds.FindGroundAt(position.x, -position.y, GroundSnap, currentSegment.id, out under))
        {
            // 脚下没线了 → 掉下去
            onGround = false;
            verticalSpeed = 0f;
            Play("jump", true);
            return;
        }
        currentSegment = under;
        position.y = -under.YAt(position.x);
        view.SetPlayerSegment(currentSegment);

        if (jump)
        {
            onGround = false;
            verticalSpeed = JumpSpeed;
            Play("jump", true);
            if (animator != null) animator.playRate = 1f;
            return;
        }

        Play(axis != 0f ? "walk1" : "stand1", true);
        // 走路时动画倍速跟移动速度走（speed>100% 才不打滑）
        if (animator != null)
            animator.playRate = axis != 0f ? Mathf.Max(0.5f, (stats != null ? stats.MoveSpeedFactor : 1f)) : 1f;
    }

    /// <summary>把 x 夹在可走范围（所有 foothold 的左右极值）里：走到地图边缘贴住，不会走出去。</summary>
    private float ClampToMapX(float x)
    {
        if (Footholds == null || Footholds.Segments == null || Footholds.Segments.Length == 0)
            return x;
        if (!clampReady)
        {
            float lo = float.MaxValue, hi = float.MinValue;
            var segs = Footholds.Segments;
            for (int i = 0; i < segs.Length; i++)
            {
                if (segs[i].minX < lo) lo = segs[i].minX;
                if (segs[i].maxX > hi) hi = segs[i].maxX;
            }
            clampMinX = lo + MapMargin;
            clampMaxX = hi - MapMargin;
            clampReady = true;
        }
        if (clampMaxX <= clampMinX) return x;
        return Mathf.Clamp(x, clampMinX, clampMaxX);
    }

    private bool clampReady;
    private float clampMinX, clampMaxX;

    // ---------------------------------------------------------------- 空中
    private void StepInAir(float axis, float dt)
    {
        position.x = ClampToMapX(position.x + axis * WalkSpeed * dt);

        float fromY = position.y;
        verticalSpeed -= Gravity * dt;
        if (verticalSpeed < -MaxFallSpeed) verticalSpeed = -MaxFallSpeed;
        // WZ 的 y 向下：Unity 里「向上为正」的速度换算成地图坐标要取反
        position.y = fromY - verticalSpeed * dt;

        // 下跳的穿平台窗口内不落地
        // 落地判定：下跳期间只跳过「起跳时脚下那一块」，其它平台照常接住
        if (verticalSpeed <= 0f)
        {
            float unityFrom = -fromY;
            float unityTo = -position.y;
            float searchFrom = unityFrom;
            for (int probe = 0; probe < 4; probe++)
            {
                FootholdMap.Segment seg;
                if (!Footholds.FindLanding(position.x, searchFrom, unityTo, out seg)) break;
                if (seg.id == dropIgnoreId && Time.time < dropIgnoreUntil)
                {
                    // 正在穿这块：从它下面再找一层
                    searchFrom = seg.YAt(position.x) - 0.5f;
                    continue;
                }
                currentSegment = seg;
                position.y = -seg.YAt(position.x);
                verticalSpeed = 0f;
                onGround = true;
                view.SetPlayerSegment(currentSegment);
                Play("stand1", true);
                break;
            }
        }

        if (position.y > view.Map.Data.bounds.bottom + 600f)
            Respawn();
    }

    // ---------------------------------------------------------------- 爬
    private void BeginClimb(MapLadderInfo ladder)
    {
        climbing = true;
        currentLadder = ladder;
        onGround = false;
        verticalSpeed = 0f;
        position.x = ladder.x;
        if (animator != null) animator.playRate = 1f;
        float top = Mathf.Min(ladder.y1, ladder.y2);
        float bottom = Mathf.Max(ladder.y1, ladder.y2);
        position.y = Mathf.Clamp(position.y, top, bottom);
        Play(ladder.l == 1 ? "ladder" : "rope", true);
    }

    private void StepClimbing(float axis, float vertical, bool jump)
    {
        var ladder = currentLadder;
        if (ladder == null) { climbing = false; return; }

        float top = Mathf.Min(ladder.y1, ladder.y2);
        float bottom = Mathf.Max(ladder.y1, ladder.y2);

        if (jump)
        {
            grabAfter = Time.time + 0.28f;
            climbing = false;
            currentLadder = null;
            verticalSpeed = axis == 0 ? 0f : JumpSpeed * 0.65f;
            onGround = false;
            Play("jump", true);
            return;
        }

        if (animator != null) animator.playing = vertical != 0;
        if (vertical == 0) return;
        position.y -= vertical * ClimbSpeed * Mathf.Min(Time.deltaTime, 0.05f);
        position.x = ladder.x;
        if (vertical > 0 && position.y <= top)
        {
            position.y = top;
            if (ladder.uf == 0) return;
        }
        else if (vertical < 0 && position.y >= bottom)
            position.y = bottom;
        else return;

        climbing = false;
        currentLadder = null;
        grabAfter = Time.time + 0.18f;
        StandAtCurrent();
    }

    /// <summary>从梯子顶部/底部下来时，找附近能站的 foothold（找不到就掉落回地面）。</summary>
    private void StandAtCurrent()
    {
        FootholdMap.Segment seg;
        if (Footholds.FindNear(position.x, -position.y, 40f, 50f, out seg))
        {
            currentSegment = seg;
            position.x = Mathf.Clamp(position.x, seg.minX, seg.maxX);
            position.y = -seg.YAt(position.x);
            onGround = true;
            view.SetPlayerSegment(currentSegment);
            Play("stand1", true);
        }
        else
        {
            onGround = false;
            verticalSpeed = 0f;
            Play("jump", true);
        }
    }

    // ---------------------------------------------------------------- 其它
    /// <summary>取走一次传送请求（换图由 GameMapBootstrap 处理）。</summary>
    public MapPortalInfo ConsumePortalRequest()
    {
        var p = pendingPortal;
        pendingPortal = null;
        return p;
    }

    /// <summary>取走一次 NPC 搭话请求。</summary>
    public MapActor ConsumeNpcRequest()
    {
        var npc = pendingNpc;
        pendingNpc = null;
        return npc;
    }

    private void ApplyTransform()
    {
        transform.localPosition = new Vector3(position.x / GameMapView.PixelsPerUnit,
            -position.y / GameMapView.PixelsPerUnit, 0f);
    }

    private void ApplyFacing(bool faceRight)
    {
        // WZ 纸娃娃的原图是**朝左**的：MapleCharacterRenderer.SetFacing(true) 表示"不镜像"。
        // 所以「想朝右」要传 false 让它镜像，否则左右会反。
        // 只在地图里按这个约定走，不动渲染器本身——桌宠没有调用 SetFacing，方向保持不变。
        if (characterRenderer != null) characterRenderer.SetFacing(!faceRight);
    }

    private void Play(string action, bool loop)
    {
        if (animator == null) return;
        if (animLocked) return;
        if (playingAction == action) return;
        playingAction = action;
        animator.Play(action, loop);
    }
}
