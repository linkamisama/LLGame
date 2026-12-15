#!/usr/bin/env python3
"""从 LLGame 导出「可走动的横版地图」(Back / Tile / Obj / Foothold) 到客户端。

输出：
    Assets/Resources/MSC/Map/<mapId>.json        地图布局（WZ 原坐标，y 向下）
    Assets/Resources/MSC/Map/<mapId>/<n>.png     只裁出本图用到的帧（去重）

坐标约定（与 AGENTS.md 第九节一致）：
    - SpriteSheet asset 记录 = [pageBits, x, y, w, h, px, py]
    - x/y 就是 Unity 纹理坐标（左下原点），px/py 是 WZ origin 归一化（px=originX/w, py=1-originY/h）
    - 所以裁剪时 PIL 的左上原点要换算：y_pil = texH - y - h

地图数据（Json/Map/Map/Map*/<id>.wzjson）节点：
    info / back / foothold / ladderRope / life / portal / reactor / seat
    <layer 0-7>/{back?,tile,obj}     tile 与 obj 按层分组
      tile: no(帧号) u(图集名) x y zM      → Tile/<u>.asset 的 <u>/<no>
      obj : oS z zM x y f l0 l1 l2         → Obj/<oS>.asset 的 <l0>/<l1>/<l2>/<f>
      back: bS no x y rx ry cx cy type ani front f → Back/<bS>.asset 的 back/<no> 或 ani/<no>/<f>

用法：
    python export_map.py                          # 默认 100000000（射手村）
    python export_map.py --map 100000000 100000001
"""
import argparse
import json
import re
import struct
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
from export_skill_effect import page_index, png_size  # noqa: E402

sys.path.insert(0, str(Path(__file__).resolve().parent.parent.parent.parent / ".tmp"))

MAGIC = b"WZJS"

KIND_INT = 6
KIND_STRING = 11
KIND_VECTOR2 = 14


# ----------------------------------------------------------------------
# WZJS 读取（与 .tmp/wzjs_read2.py 同源，自带一份避免依赖 .tmp）
# ----------------------------------------------------------------------
def _align4(n):
    return (n + 3) // 4 * 4


class WzJson:
    """Map wzjson → 扁平 (path, kind, value) 列表。

    记录 32 字节，从 blob+8 开始；字段见 .tmp/wzjs_read2.py 注释。
    """

    def __init__(self, path):
        raw = Path(path).read_bytes()
        wz = raw.find(MAGIC)
        if wz < 0:
            raise ValueError(f"no WZJS magic in {path}")
        name_len = struct.unpack_from("<i", raw, 0x1C)[0]
        self.field_base = 0x24 + _align4(name_len)
        self.blob = raw[wz:]
        self.raw = raw

        def field(obj_off):
            return struct.unpack_from("<i", raw, self.field_base + (obj_off - 0x1C))[0]

        self.node_names = self._strings(field, 0x8C, 0x90, 0x94)
        self.dictionary = self._strings(field, 0x80, 0x84, 0x88)
        self.secondary = self._strings(field, 0x98, 0x9C, 0xA0)
        self.vectors = self._vectors(field, 0x58, 0x54)
        self.ints = self._ints(field, 0x40, 0x44)
        self.name = struct.unpack_from(f"<{name_len}s", raw, 0x20)[0].decode("utf-8", "replace")
        self.count = field(0x18)
        self.records = [struct.unpack_from("<8i", self.blob, 8 + i * 32) for i in range(self.count)]

    def _span(self, field, c_off, b_off, i_off):
        count = field(c_off)
        base = field(b_off)
        index = field(i_off)
        offs = struct.unpack_from(f"<{count + 1}I", self.blob, index)
        return count, base, offs

    def _strings(self, field, c_off, b_off, i_off):
        count, base, offs = self._span(field, c_off, b_off, i_off)
        return [self.blob[base + offs[i]: base + offs[i + 1]].rstrip(b"\x00").decode("utf-8", "replace")
                for i in range(count)]

    def _vectors(self, field, c_off, b_off):
        count = field(c_off)
        base = field(b_off)
        return [struct.unpack_from("<2f", self.blob, base + i * 8) for i in range(count)]

    def _ints(self, field, c_off, b_off):
        count = field(c_off)
        base = field(b_off)
        return [struct.unpack_from("<i", self.blob, base + i * 4)[0] for i in range(count)]

    def nodes(self):
        for kind, name_id, value_id, first_child, child_count, parent, path_id, _ in self.records:
            if not (0 <= path_id < len(self.node_names)):
                continue
            yield self.node_names[path_id], kind, self._value(kind, value_id)

    def _value(self, kind, vid):
        if kind == KIND_STRING:
            return self.secondary[vid] if 0 <= vid < len(self.secondary) else None
        if kind == KIND_INT:
            return self.ints[vid] if 0 <= vid < len(self.ints) else None
        if kind == KIND_VECTOR2:
            return self.vectors[vid] if 0 <= vid < len(self.vectors) else None
        return None


def read_map(map_id, wzroot):
    """把一张地图解析成 {相对路径: 值} + 分组结构。"""
    path = wzroot / f"{map_id:09d}.wzjson"
    if not path.is_file():
        raise FileNotFoundError(path)
    wz = WzJson(path)
    props = {}
    for p, kind, val in wz.nodes():
        # 去掉根前缀 "Map/Map/MapX/<id>/"（根节点自身剥完为空）
        parts = p.split("/")
        if len(parts) >= 4 and parts[0] == "Map" and parts[1] == "Map":
            p = "/".join(parts[4:])
        if p and p != str(map_id):
            props[p] = val
    return props


# ----------------------------------------------------------------------
# SpriteSheet asset：<len><name><pad><7 floats>
# ----------------------------------------------------------------------
_HEADER_RECORD = re.compile(r"^(Map|Mob|Npc|Character|Item|Skill|Reactor|Effect|UI|Sound|Etc|Morph|TamingMob)/\d+$")


def _sane_rect(x, y, w, h, px, py):
    """过滤掉「图集头记录」和解析错位产生的垃圾记录。

    - 头记录形如 `Npc/1002004`（分类/纯数字 id），宽高常常是 0 或极小值，y 是天文数字；
    - 真实帧的矩形一定在图集范围内。
    - 注意 pivot（px/py）在原版里可以是负数、也可以大于 1（origin 落在图外，
      例如斜放/超长的 obj），所以这里只挡天文数字，不要收得太紧。
    """
    if not (1 <= w <= 4096 and 1 <= h <= 4096):
        return False
    if not (0 <= x <= 8192 and 0 <= y <= 8192):
        return False
    if not (-100 <= px <= 100 and -100 <= py <= 100):
        return False
    return True


def _try_chain(data, start):
    recs = {}
    p = start
    while p + 4 <= len(data):
        n = struct.unpack_from("<i", data, p)[0]
        if not (1 <= n < 400) or p + 4 + n > len(data):
            break
        name = data[p + 4:p + 4 + n]
        if b"/" not in name or not all(32 <= c < 127 for c in name):
            break
        text = name.decode("ascii")
        q = p + 4 + n
        q += (-q) % 4
        if q + 28 > len(data):
            break
        vals = struct.unpack_from("<7f", data, q)
        _z, x, y, w, h, px, py = vals
        if _HEADER_RECORD.match(text) or not _sane_rect(x, y, w, h, px, py):
            break
        recs[text] = vals
        p = q + 28
    return recs


def parse_sprite_asset(path):
    """解析 sprite 图集 asset，返回 {key: (pageBits,x,y,w,h,px,py)}。

    Back/Tile/Obj/Mob 的记录布局一致，但文件头长度随 m_Name / 资源路径变化，
    这里用「从任意起点试链、取最长」的办法定位记录区，比写死偏移稳。
    """
    data = Path(path).read_bytes()
    best = {}
    limit = min(len(data) - 32, 0x400)
    for start in range(0, limit):
        n = struct.unpack_from("<i", data, start)[0]
        if not (1 <= n < 400) or start + 4 + n > len(data):
            continue
        head = data[start + 4:start + 4 + n]
        if b"/" not in head or not all(32 <= c < 127 for c in head):
            continue
        chain = _try_chain(data, start)
        if len(chain) > len(best):
            best = chain
    return best


# ----------------------------------------------------------------------
# 导出
# ----------------------------------------------------------------------
class FramePool:
    """按 (类别, 图集名, 帧键) 去重裁剪 PNG，并给出 sprite 索引。"""

    def __init__(self, sheet_root, out_dir):
        self.sheet_root = sheet_root
        self.out_dir = out_dir
        self.sprites = []
        self.index = {}
        self._assets = {}
        self._pages = {}
        self._written = set()

    @staticmethod
    def _page_index(page_bits):
        try:
            return page_index(page_bits)
        except Exception:
            return 0

    def _asset(self, kind, name):
        key = (kind, name)
        if key not in self._assets:
            path = self.sheet_root / kind / f"{name}.asset"
            self._assets[key] = parse_sprite_asset(path) if path.is_file() else {}
        return self._assets[key]

    def _page_image(self, kind, name, idx):
        key = (kind, name, idx)
        if key not in self._pages:
            from PIL import Image
            path = self.sheet_root / kind / f"{name}_{idx}.png"
            if not path.is_file():
                pages = sorted((self.sheet_root / kind).glob(f"{name}_*.png"))
                path = pages[0] if pages else None
            self._pages[key] = Image.open(path).convert("RGBA") if path else None
        return self._pages[key]

    def add(self, kind, set_name, frame_key):
        """返回 sprite 索引；帧不存在返回 -1。"""
        cache_key = (kind, set_name, frame_key)
        if cache_key in self.index:
            return self.index[cache_key]

        rec = self._asset(kind, set_name).get(frame_key)
        if rec is None:
            self.index[cache_key] = -1
            return -1

        page_bits, x, y, w, h, px, py = rec
        w, h = int(round(w)), int(round(h))
        if w <= 0 or h <= 0:
            self.index[cache_key] = -1
            return -1

        img = self._page_image(kind, set_name, self._page_index(page_bits))
        if img is None:
            self.index[cache_key] = -1
            return -1

        tex_h = img.height
        # PIL 左上原点，Unity/asset 左下原点
        top = tex_h - int(round(y)) - h
        crop = img.crop((int(round(x)), top, int(round(x)) + w, top + h))

        seq = len(self.sprites)
        file_name = f"{seq}.png"
        self.out_dir.mkdir(parents=True, exist_ok=True)
        crop.save(self.out_dir / file_name)

        self.sprites.append({
            "file": file_name[:-4],
            "w": w, "h": h,
            "px": round(px, 5), "py": round(py, 5),
        })
        self.index[cache_key] = seq
        return seq

    def page_sizes(self):
        return {k: v.size for k, v in self._pages.items() if v is not None}


def _int(props, key, default=0):
    v = props.get(key)
    return int(v) if isinstance(v, int) else default


def _str(props, key, default=""):
    v = props.get(key)
    return v if isinstance(v, str) else default


def _group(props, prefix):
    """把 <prefix>/<i>/<field> 收成 [ {field: value} ... ]（prefix 允许多段，如 "0/tile"）。"""
    depth = prefix.count("/") + 1
    out = {}
    for p, v in props.items():
        parts = p.split("/")
        if len(parts) != depth + 2:
            continue
        if "/".join(parts[:depth]) != prefix:
            continue
        try:
            idx = int(parts[depth])
        except ValueError:
            continue
        out.setdefault(idx, {})[parts[depth + 1]] = v
    return [out[i] for i in sorted(out)]


def export_map(map_id, sheet_root, wzroot, out_root, frames):
    props = read_map(map_id, wzroot)

    info = {
        "bgm": _str(props, "info/bgm"),
        "mapMark": _str(props, "info/mapMark"),
        "town": _int(props, "info/town"),
        "returnMap": _int(props, "info/returnMap"),
        "swim": _int(props, "info/swim"),
        "fly": _int(props, "info/fly"),
    }

    backs = []
    for b in _group(props, "back"):
        set_name = b.get("bS")
        if not isinstance(set_name, str):
            continue
        no = int(b.get("no", 0))
        ani = int(b.get("ani", 0))
        f = int(b.get("f", 0))
        key = f"back/{no}"
        sp = frames.add("Back", set_name, key)
        if sp < 0 and ani:
            sp = frames.add("Back", set_name, f"ani/{no}/1")
        if sp < 0 and ani:
            sp = frames.add("Back", set_name, f"ani/{no}/{f}")
        if sp < 0:
            continue
        backs.append({
            "sp": sp,
            "front": int(b.get("front", 0)),
            "type": int(b.get("type", 0)),
            "x": int(b.get("x", 0)), "y": int(b.get("y", 0)),
            "rx": int(b.get("rx", 0)), "ry": int(b.get("ry", 0)),
            "cx": int(b.get("cx", 0)), "cy": int(b.get("cy", 0)),
            "a": int(b.get("a", 255)),
        })

    # tile / obj 按层 0..7 收集
    tiles, objs = [], []
    layer_ids = set()
    for p in props:
        parts = p.split("/")
        if len(parts) == 3 and parts[0].isdigit() and parts[1] in ("tile", "obj"):
            layer_ids.add(int(parts[0]))

    # tile 的图集名来自 <layer>/info/tS，帧键是 <u>/<no>
    tileset_by_layer = {}
    for layer in layer_ids:
        tS = props.get(f"{layer}/info/tS")
        if isinstance(tS, str) and tS:
            tileset_by_layer[layer] = tS

    for layer in sorted(layer_ids):
        tileset = tileset_by_layer.get(layer)
        if tileset:
            for t in _group(props, f"{layer}/tile"):
                u = t.get("u")
                if not isinstance(u, str):
                    continue
                sp = frames.add("Tile", tileset, f"{u}/{int(t.get('no', 0))}")
                if sp < 0:
                    continue
                tiles.append({
                    "sp": sp, "layer": layer, "zM": int(t.get("zM", 0)),
                    "x": int(t.get("x", 0)), "y": int(t.get("y", 0)),
                })
        for o in _group(props, f"{layer}/obj"):
            set_name = o.get("oS")
            if not isinstance(set_name, str):
                continue
            key = f"{o.get('l0', '')}/{o.get('l1', '')}/{o.get('l2', '')}/{int(o.get('f', 0))}"
            sp = frames.add("Obj", set_name, key)
            if sp < 0:
                continue
            objs.append({
                "sp": sp, "layer": layer,
                "z": int(o.get("z", 0)), "zM": int(o.get("zM", 0)),
                "x": int(o.get("x", 0)), "y": int(o.get("y", 0)),
            })

    # foothold：<layer>/<group>/<seg>/{x1,y1,x2,y2,prev,next}
    footholds = []
    foothold_index = {}
    for p in props:
        parts = p.split("/")
        if len(parts) != 5 or parts[0] != "foothold":
            continue
        field = parts[4]
        if field not in ("x1", "y1", "x2", "y2", "prev", "next"):
            continue
        val = props.get(p)
        if not isinstance(val, int):
            continue
        try:
            layer_id, group_id, seg_id = int(parts[1]), int(parts[2]), int(parts[3])
        except ValueError:
            continue
        rec = foothold_index.setdefault((group_id, seg_id),
                                        {"group": group_id, "id": seg_id, "layer": layer_id})
        rec["layer"] = layer_id
        rec[field] = val
    for (group_id, seg_id), rec in sorted(foothold_index.items()):
        if not all(k in rec for k in ("x1", "y1", "x2", "y2")):
            continue
        footholds.append({
            "id": seg_id, "group": group_id, "layer": rec.get("layer", 0),
            "prev": rec.get("prev", 0), "next": rec.get("next", 0),
            "x1": rec["x1"], "y1": rec["y1"],
            "x2": rec["x2"], "y2": rec["y2"],
        })

    portals = []
    for p in _group(props, "portal"):
        portals.append({
            "pn": p.get("pn", ""), "pt": int(p.get("pt", 0)),
            "x": int(p.get("x", 0)), "y": int(p.get("y", 0)),
            # tm = 目标地图 ID，tn = 目标地图里的传送门名；pt=2 的脚本门没有 tm
            "tm": int(p.get("tm", 0)) if isinstance(p.get("tm"), int) else 0,
            "tn": p.get("tn", "") if isinstance(p.get("tn"), str) else "",
            "script": p.get("script", "") if isinstance(p.get("script"), str) else "",
            "h": int(p.get("h", 0)) if isinstance(p.get("h"), int) else 0,
        })

    life = []
    for r in _group(props, "life"):
        life.append({
            "type": r.get("type", ""), "id": str(r.get("id", "")),
            "x": int(r.get("x", 0)), "y": int(r.get("y", 0)),
            "f": int(r.get("f", 0)),
            # mob 用 fh 落到对应 foothold；rx0/rx1 是巡逻范围
            "fh": int(r.get("fh", 0)) if isinstance(r.get("fh"), int) else 0,
            "hide": int(r.get("hide", 0)) if isinstance(r.get("hide"), int) else 0,
            "cy": int(r.get("cy", 0)) if isinstance(r.get("cy"), int) else 0,
            "rx0": int(r.get("rx0", 0)) if isinstance(r.get("rx0"), int) else 0,
            "rx1": int(r.get("rx1", 0)) if isinstance(r.get("rx1"), int) else 0,
        })

    ladders = []
    for l in _group(props, "ladderRope"):
        ladders.append({
            "x": int(l.get("x", 0)),
            "y1": int(l.get("y1", 0)), "y2": int(l.get("y2", 0)),
            # l: 1 = 梯子，0 = 绳子；uf: 1 = 从上面也能上
            "l": int(l.get("l", 0)),
            "uf": int(l.get("uf", 0)) if isinstance(l.get("uf"), int) else 0,
        })

    # 地图可视范围：优先用 WZ 的 info/VR*（原版镜头边界），
    # 没有 VR 时用 geometry 包围盒 + 原版 fallback（左右 20、上 60、下 100）。
    # 注意 VRTop 可能比 geometry 高很多（天空/背景树），不能只按地形算，
    # 否则镜头会被夹太低，天空和背景树都被裁掉。
    xs, ys = [], []
    for s in footholds:
        xs += [s["x1"], s["x2"]]
        ys += [s["y1"], s["y2"]]
    for p in portals:
        xs.append(p["x"])
        ys.append(p["y"])
    for t in tiles:
        xs.append(t["x"])
        ys.append(t["y"])

    vr = {k: props.get("info/VR" + k) for k in ("Left", "Right", "Top", "Bottom")}
    if all(isinstance(v, int) for v in vr.values()):
        bounds = {"left": vr["Left"], "right": vr["Right"],
                  "top": vr["Top"], "bottom": vr["Bottom"]}
    elif xs:
        bounds = {"left": min(xs) - 20, "right": max(xs) + 20,
                  "top": min(ys) - 60, "bottom": max(ys) + 100}
    else:
        bounds = {"left": 0, "right": 1920, "top": 0, "bottom": 1080}

    start = next((p for p in portals if p["pt"] == 0), portals[0] if portals else None)
    spawn = {"x": start["x"], "y": start["y"]} if start else {"x": 0, "y": 0}

    return {
        "mapId": map_id,
        "spriteDir": f"MSC/Map/{map_id}",
        "info": info,
        "sprites": frames.sprites,
        "backs": backs,
        "tiles": tiles,
        "objs": objs,
        "footholds": footholds,
        "portals": portals,
        "life": life,
        "ladders": ladders,
        "bounds": bounds,
        "spawn": spawn,
    }


def main():
    ap = argparse.ArgumentParser(description="导出可走动横版地图")
    ap.add_argument("--llgame", default=r"d:/LLClient/LLGame")
    ap.add_argument("--client", default=r"d:/LLClient/client/LLClient")
    ap.add_argument("--map", type=int, action="append", default=[], help="地图 ID，可重复")
    args = ap.parse_args()
    if not args.map:
        args.map = [100000000]

    llgame = Path(args.llgame)
    sheet_root = llgame / "Extracted/Assets/WzAssets/SpriteSheet/CN/Map"
    wzroot = llgame / "Extracted/Assets/WzAssets/Json/Map/Map" / "Map1"
    out_root = Path(args.client) / "Assets/Resources/MSC/Map"
    out_root.mkdir(parents=True, exist_ok=True)

    for map_id in args.map:
        # wzjson 分散在 Map0/Map1/... 里，按 id 前缀找
        folder = None
        for cand in sorted((wzroot.parent).glob("Map[0-9]")):
            if (cand / f"{map_id:09d}.wzjson").is_file():
                folder = cand
                break
        if folder is None:
            print(f"跳过 {map_id}：找不到 wzjson")
            continue
        out_dir = out_root / str(map_id)
        frames = FramePool(sheet_root, out_dir)
        data = export_map(map_id, sheet_root, folder, out_dir, frames)
        if not data["tiles"] and not data["objs"]:
            print(f"跳过 {map_id}：图层为空")
            continue
        out_json = out_root / f"{map_id}.json"
        out_json.write_text(json.dumps(data, ensure_ascii=False, separators=(",", ":")), encoding="utf-8")
        size = sum(f.stat().st_size for f in out_dir.glob("*.png")) if out_dir.is_dir() else 0
        print(f"{map_id}: back {len(data['backs'])} / tile {len(data['tiles'])} / obj {len(data['objs'])} "
              f"/ foothold {len(data['footholds'])} / portal {len(data['portals'])} / life {len(data['life'])} "
              f"| sprite {len(data['sprites'])} 帧 {size / 1e6:.1f} MB → {out_json}")


if __name__ == "__main__":
    main()
