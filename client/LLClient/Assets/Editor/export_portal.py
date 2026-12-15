#!/usr/bin/env python3
"""导出传送点特效（MapHelper/portal/game/pv）到 Resources/MSC/Portal。

数据来源：LLGame 的 Addressables 包
    <Maplestory_Classic_Data>/StreamingAssets/aa/w/
        spriteset_b70292fe87e9beb015e88611a397645a.bundle
这个包里装的是 Common/Map/MapHelper 下的全部 SpriteSet（portal/ph/psh/pv/weather…）。
SpriteSet 本身是 IL2CPP MonoBehaviour，字段读不出来，所以按帧的 path_id 取图；
帧顺序 = WZ 里的 pv/0..pv/7（8 帧竖直光柱，底部锚定）。

用法（源数据不在默认位置时）：
    python export_portal.py --src "E:/.../Maplestory_Classic_Data"
"""
import argparse
import json
from pathlib import Path

import UnityPy

BUNDLE_NAME = "spriteset_b70292fe87e9beb015e88611a397645a.bundle"

# MapHelper/portal/game/pv 的 8 帧（按动画顺序），path_id 来自 Unity Sprite 对象。
# 是「光柱」：每帧底部锚定（pivot py≈0.03~0.05），站在传送点地面向上冒。
PV_FRAMES = [
    -7845514916836502776,   # pv/0  87x182
    -3982938063069816834,   # pv/1  85x182
    -3981547859935653419,   # pv/2  87x201
    -6628013910778251788,   # pv/3  88x201
    -5144042702790478931,   # pv/4  87x217
    4187071618454138988,    # pv/5  86x217
    2853923692825184278,    # pv/6  85x256
    -8797568091829502063,   # pv/7  84x255
]
DELAY_MS = 120


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--src", default=r"E:/冒险岛online/mxdclassic/Maplestory_Classic_Data")
    ap.add_argument("--client", default=r"d:/LLClient/client/LLClient")
    args = ap.parse_args()

    bundle = Path(args.src) / "StreamingAssets" / "aa" / "w" / BUNDLE_NAME
    if not bundle.is_file():
        raise SystemExit(f"找不到精灵包：{bundle}")

    env = UnityPy.load(str(bundle))
    by_id = {}
    for obj in env.objects:
        if obj.type.name == "Sprite":
            by_id[obj.path_id] = obj

    out_dir = Path(args.client) / "Assets/Resources/MSC/Portal"
    out_dir.mkdir(parents=True, exist_ok=True)

    frames = []
    for i, pid in enumerate(PV_FRAMES):
        obj = by_id.get(pid)
        if obj is None:
            raise SystemExit(f"找不到 pv 帧 path_id={pid}")
        data = obj.read()
        img = data.image
        name = f"pv_{i}"
        img.save(out_dir / f"{name}.png")
        frames.append({
            "file": name,
            "w": img.width,
            "h": img.height,
            "px": round(float(data.m_Pivot.x), 6),
            "py": round(float(data.m_Pivot.y), 6),
        })
        print(f"{name}: {img.width}x{img.height} pivot=({data.m_Pivot.x:.3f},{data.m_Pivot.y:.3f})")

    meta = {"defaultDelayMs": DELAY_MS, "frames": frames}
    (out_dir / "pv.json").write_text(
        json.dumps(meta, ensure_ascii=False, separators=(",", ":")), encoding="utf-8")
    print(f"→ {out_dir/'pv.json'}")


if __name__ == "__main__":
    main()
