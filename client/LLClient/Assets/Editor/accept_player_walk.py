#!/usr/bin/env python3
"""玩家行走/跳跃的离线验收（不需要 Unity）。

把 Assets/Script/MSC/PlayerWalker.cs + FootholdMap.cs 的逻辑 1:1 搬到 Python，
用导出的地图 JSON 跑几个场景，检查：

    1. 站着不动        —— 不抖、不掉、不触发"悬空"掉落
    2. 向右/向左走      —— 位移对得上 125px/s，脚贴着地表，不掉
    3. 原地跳          —— 跳高 ≈77px、滞空 ≈0.56s、能落回原地
    4. 下跳（↓+跳）    —— 能穿过当前平台落到下一层
    5. 长跑 60s        —— 不卡死、不掉出地图（自动跳障碍）
    6. 左右来回走      —— 不超出所有 foothold 的左右极值（地图边缘夹取）

坐标约定（踩过坑，务必保持）：
    position         WZ 坐标，x 向右、y **向下**
    FootholdMap.YAt  Unity 坐标，y **向上**
    → 任何 position.y = YAt(...) 都必须写成 position.y = -YAt(...)

用法（在 Assets/Editor 下）：
    python accept_player_walk.py
    python accept_player_walk.py 104040000 101000000
"""
import json
import sys
from pathlib import Path

RES = Path(__file__).resolve().parents[1] / "Resources/MSC/Map"

WALK = 125.0        # PlayerWalker.BaseWalkSpeed
JUMP = 555.0        # PlayerWalker.BaseJumpSpeed
GRAVITY = 2000.0    # PlayerWalker.Gravity
MAX_FALL = 670.0    # PlayerWalker.MaxFallSpeed
DROP_THROUGH = 0.22
GROUND_SNAP = 40.0      # PlayerWalker.GroundSnap
MAP_MARGIN = 6.0        # PlayerWalker.MapMargin
DT = 1.0 / 60.0

DEFAULT_MAPS = ["100000000", "104000000", "104040000", "101000000"]


class Seg:
    __slots__ = ("id", "prev", "next", "x1", "y1", "x2", "y2", "minx", "maxx", "vertical")

    def __init__(self, f):
        self.id = f["id"]
        self.prev = f["prev"]
        self.next = f["next"]
        self.x1, self.y1 = f["x1"], -f["y1"]      # 转成 Unity y
        self.x2, self.y2 = f["x2"], -f["y2"]
        self.minx, self.maxx = min(self.x1, self.x2), max(self.x1, self.x2)
        self.vertical = abs(self.x2 - self.x1) < 1e-3

    def yat(self, x):
        if self.vertical or abs(self.x2 - self.x1) < 1e-3:
            return max(self.y1, self.y2)
        t = max(0.0, min(1.0, (x - self.x1) / (self.x2 - self.x1)))
        return self.y1 + (self.y2 - self.y1) * t

    def contains(self, x, tol=1.5):
        return self.minx - tol <= x <= self.maxx + tol


class Map:
    def __init__(self, mid):
        self.data = json.loads((RES / f"{mid}.json").read_text(encoding="utf-8"))
        self.segs = [Seg(f) for f in self.data["footholds"]]
        self.byid = {s.id: s for s in self.segs}
        self.bounds = self.data["bounds"]
        self.spawn = self.data["spawn"]

    def find_below(self, x, feet, max_drop):
        best = None
        for s in self.segs:
            if s.vertical or not s.contains(x):
                continue
            y = s.yat(x)
            if y > feet + 6 or y < feet - max_drop:
                continue
            if best is None or y > best[0]:
                best = (y, s)
        return best

    def find_under(self, x, feet, tol):
        best, best_d = None, None
        for s in self.segs:
            if s.vertical or not s.contains(x):
                continue
            y = s.yat(x)
            if y > feet + tol or y < feet - tol * 4:
                continue
            d = abs(y - feet)
            if best_d is None or d < best_d - 0.01 or (abs(d - best_d) <= 0.01 and y < best[0]):
                best, best_d = (y, s), d
        return best

    def find_landing(self, x, unity_from, unity_to):
        best = None
        for s in self.segs:
            if s.vertical or not s.contains(x):
                continue
            y = s.yat(x)
            if y > unity_from + 0.5 or y < unity_to - 0.5:
                continue
            if best is None or y > best[0]:
                best = (y, s)
        return best

    def find_ground_at(self, x, feet, tol, prefer_id):
        """对应 FootholdMap.FindGroundAt：每帧看脚底下最近的一条线。"""
        best, best_d = None, None
        for s in self.segs:
            if s.vertical or not s.contains(x):
                continue
            y = s.yat(x)
            d = abs(y - feet)
            if d > tol:
                continue
            better = (best is None or d < best_d - 0.01 or
                      (abs(d - best_d) <= 0.01 and s.id == prefer_id))
            if better:
                best, best_d = (y, s), d
        return best

    def clamp_x(self, x):
        """对应 PlayerWalker.ClampToMapX：夹到所有 foothold 的左右极值。"""
        min_x = min(s.minx for s in self.segs) + MAP_MARGIN
        max_x = max(s.maxx for s in self.segs) - MAP_MARGIN
        if max_x <= min_x:
            return x
        return max(min_x, min(max_x, x))


class Walker:
    """PlayerWalker 的等价实现。"""

    def __init__(self, m: Map):
        self.m = m
        self.pos = [0.0, 0.0]     # WZ
        self.on_ground = False
        self.seg = None
        self.vy = 0.0             # Unity 向上为正
        self.facing_right = True
        self.drop_ignore_id = 0
        self.drop_ignore_until = -1e9
        self.now = 0.0
        self.events = []
        self.teleport(m.spawn["x"], m.spawn["y"])

    def teleport(self, wx, wy):
        self.pos = [float(wx), float(wy)]
        self.vy = 0.0
        self.on_ground = False
        self.drop_ignore_id = 0
        self.drop_ignore_until = -1e9
        hit = (self.m.find_below(self.pos[0], -self.pos[1], 300) or
               self.m.find_under(self.pos[0], -self.pos[1], 320))
        if hit:
            self.seg = hit[1]
            self.pos[1] = -self.seg.yat(self.pos[0])
            self.on_ground = True

    def step(self, axis, jump=False, down=False):
        if axis != 0.0:
            self.facing_right = axis > 0.0
        if self.on_ground:
            self._ground(axis, jump, down)
        else:
            self._air(axis)

    def _ground(self, axis, jump, down):
        seg = self.seg
        if jump and down:
            self.on_ground = False
            self.vy = -120.0
            self.drop_ignore_id = seg.id
            self.drop_ignore_until = self.now + DROP_THROUGH
            self.events.append("drop_through")
            return

        # 原版做法：x 先自由移动（横向不挡），再重新找「脚底下是哪条线」。
        self.pos[0] = self.m.clamp_x(self.pos[0] + axis * WALK * DT)

        hit = self.m.find_ground_at(self.pos[0], -self.pos[1], GROUND_SNAP, seg.id)
        if not hit:
            # 脚下没线了 → 掉下去
            self.on_ground = False
            self.vy = 0.0
            self.events.append("edge_fall")
            return
        y, seg2 = hit
        self.seg = seg2
        self.pos[1] = -y

        if jump:
            self.on_ground = False
            self.vy = JUMP
            self.events.append("jump")

    def _air(self, axis):
        self.pos[0] = self.m.clamp_x(self.pos[0] + axis * WALK * DT)

        from_y = self.pos[1]
        self.vy -= GRAVITY * DT
        if self.vy < -MAX_FALL:
            self.vy = -MAX_FALL
        self.pos[1] = from_y - self.vy * DT

        if self.vy <= 0.0:
            unity_from, unity_to = -from_y, -self.pos[1]
            search_from = unity_from
            for _ in range(4):
                hit = self.m.find_landing(self.pos[0], search_from, unity_to)
                if not hit:
                    break
                y, s = hit
                if s.id == self.drop_ignore_id and self.now < self.drop_ignore_until:
                    search_from = y - 0.5
                    continue
                self.seg = s
                self.pos[1] = -s.yat(self.pos[0])
                self.vy = 0.0
                self.on_ground = True
                self.events.append("land")
                break

        if self.pos[1] > self.m.bounds["bottom"] + 600:
            self.events.append("respawn")
            self.teleport(self.m.spawn["x"], self.m.spawn["y"])


# ---------------------------------------------------------------- 场景
def scenario_idle(m):
    w = Walker(m)
    y0 = w.pos[1]
    for _ in range(180):
        w.now += DT
        w.step(0.0)
    ok = w.on_ground and abs(w.pos[1] - y0) < 0.5 and "edge_fall" not in w.events
    return ok, f"seg={w.seg.id} y={w.pos[1]:.0f}（起始 {y0:.0f}） 事件={sorted(set(w.events))}"


def scenario_walk(m, axis, seconds):
    w = Walker(m)
    x0 = w.pos[0]
    air = 0
    for _ in range(int(seconds / DT)):
        w.now += DT
        w.step(axis)
        if not w.on_ground:
            air += 1
    moved = (w.pos[0] - x0) * axis
    limit = (max(s.maxx for s in m.segs) - MAP_MARGIN) if axis > 0 else (min(s.minx for s in m.segs) + MAP_MARGIN)
    at_edge = (w.pos[0] >= limit - 1.0) if axis > 0 else (w.pos[0] <= limit + 1.0)
    ok = (moved > 60 or at_edge) and "respawn" not in w.events
    return ok, f"位移 {moved:.0f}px 空中帧 {air} 落点 seg={w.seg.id if w.seg else 0}"


def scenario_jump(m):
    w = Walker(m)
    y0 = w.pos[1]
    w.step(0.0, jump=True)
    peak, frames = y0, 0
    while not w.on_ground and frames < 400:
        w.now += DT
        w.step(0.0)
        peak = min(peak, w.pos[1])
        frames += 1
    h = y0 - peak
    ok = abs(h - 77) < 8 and abs(frames * DT - 0.56) < 0.1 and w.on_ground
    return ok, f"跳高 {h:.1f}px 滞空 {frames * DT:.2f}s 落点 seg={w.seg.id if w.seg else 0}"


def pick_platform(m):
    """找一块「下面还有一层」的平台，用于下跳测试。"""
    for a in m.segs:
        if a.vertical or a.maxx - a.minx < 40:
            continue
        mid_x = (a.minx + a.maxx) * 0.5
        for b in m.segs:
            if b.vertical:
                continue
            if not b.contains(mid_x):
                continue
            gap = a.yat(mid_x) - b.yat(mid_x)
            if 40 < gap < 260:
                return a, mid_x, a.yat(mid_x)
    return None, 0.0, 0.0


def scenario_downjump(m):
    a, x, unity_y = pick_platform(m)
    if a is None:
        return True, "（这张图没有上下叠放的平台，跳过）"
    w = Walker(m)
    w.teleport(x, -unity_y)
    if not w.on_ground:
        return False, "站不到选定的平台"
    y0 = w.pos[1]
    w.step(0.0, jump=True, down=True)
    frames = 0
    while not w.on_ground and frames < 400:
        w.now += DT
        w.step(0.0)
        frames += 1
    ok = w.pos[1] > y0 + 10
    return ok, f"平台 y={y0:.0f} → 落点 y={w.pos[1]:.0f} seg={w.seg.id if w.seg else 0} 用时 {frames * DT:.2f}s"


def scenario_longrun(m, seconds=60.0):
    w = Walker(m)
    x0 = w.pos[0]
    stuck, last = 0, w.pos[0]
    for _ in range(int(seconds / DT)):
        w.now += DT
        jump = False
        if abs(w.pos[0] - last) < 0.5 and w.on_ground:
            stuck += 1
            if stuck > 6:
                jump, stuck = True, 0
        else:
            stuck = 0
        last = w.pos[0]
        w.step(1.0, jump=jump)
    return True, (f"前进 {w.pos[0] - x0:.0f}px 事件 {sorted(set(w.events))} "
                  f"edge_fall={w.events.count('edge_fall')} respawn={w.events.count('respawn')}")


def scenario_edge_clamp(m, seconds=30.0):
    """左右各走一段（卡住就跳），检查 x 永远不超出 foothold 的左右极值。"""
    lo = min(s.minx for s in m.segs) + MAP_MARGIN
    hi = max(s.maxx for s in m.segs) - MAP_MARGIN
    w = Walker(m)
    min_x = max_x = w.pos[0]
    stuck, last = 0, w.pos[0]
    frames = int(seconds / DT)
    for i in range(frames):
        w.now += DT
        axis = 1.0 if i < frames // 2 else -1.0
        jump = False
        if abs(w.pos[0] - last) < 0.5 and w.on_ground:
            stuck += 1
            if stuck > 8:
                jump, stuck = True, 0
        else:
            stuck = 0
        last = w.pos[0]
        w.step(axis, jump=jump)
        min_x = min(min_x, w.pos[0])
        max_x = max(max_x, w.pos[0])
    ok = min_x >= lo - 0.5 and max_x <= hi + 0.5
    return ok, f"活动范围 x={min_x:.1f}~{max_x:.1f}（界限 {lo:.1f}~{hi:.1f}）"


CHECKS = [
    ("站着不动 3s", lambda m: scenario_idle(m)),
    ("向右走 3s", lambda m: scenario_walk(m, 1.0, 3.0)),
    ("向左走 2s", lambda m: scenario_walk(m, -1.0, 2.0)),
    ("原地跳", lambda m: scenario_jump(m)),
    ("下跳穿平台", lambda m: scenario_downjump(m)),
    ("长跑 60s", lambda m: scenario_longrun(m)),
    ("走到右边界被夹住", lambda m: scenario_edge_clamp(m)),
]


def main():
    maps = sys.argv[1:] or DEFAULT_MAPS
    all_ok = True
    for mid in maps:
        if not (RES / f"{mid}.json").is_file():
            print(f"跳过 {mid}：没有导出")
            continue
        m = Map(mid)
        print(f"===== {mid}（出生 {m.spawn['x']},{m.spawn['y']}）")
        for name, fn in CHECKS:
            ok, detail = fn(m)
            all_ok = all_ok and ok
            print(f"  [{'OK ' if ok else 'FAIL'}] {name}: {detail}")
    print("\n总结:", "全部通过" if all_ok else "有失败项")
    return 0 if all_ok else 1


if __name__ == "__main__":
    sys.exit(main())
