"use strict";
// Common actions from the unified pixel views: jump (front), wave (front), side-walk (side view).
// All use whole-sprite squash/stretch + displacement -> clean, no ghosting, no AI drift.
const P = require("C:/Users/Eyu/.workbuddy/skills/codixel/core/pixel.js");
const OUT = "C:/Users/Eyu/WorkBuddy/2026-12-01-11-27-17/codixel-kuromi";

const front = P.load(OUT + "/view_front_px.png");
const side  = P.load(OUT + "/view_side_px.png");
const CW = front.w, CH = front.h;

// Generic warp: vertical scale about the feet (bottom row), horizontal scale about center, plus x/y offset.
function warp(src, opt = {}) {
  const { sx = 1, sy = 1, dx = 0, dy = 0, shear = 0, anchor = "feet" } = opt;
  const o = new P.Buf(CW, CH);
  const cx = (CW - 1) / 2;
  const ay = anchor === "feet" ? CH - 1 : (CH - 1) / 2;
  for (let y = 0; y < CH; y++) {
    const srcY = Math.round(ay + (y - ay - dy) / sy);
    if (srcY < 0 || srcY >= CH) continue;
    for (let x = 0; x < CW; x++) {
      // shear: tilt the upper body sideways, pivot at feet (no shift at bottom)
      const lean = (ay - y) * shear;
      const srcX = Math.round(cx + (x - cx - dx - lean) / sx);
      if (srcX < 0 || srcX >= CW) continue;
      o.px[y * CW + x] = src.px[srcY * CW + srcX];
    }
  }
  return o;
}

function build(name, src, spec) {
  const frames = spec.map((s) => warp(src, s));
  frames.forEach((f, i) => P.save(f, `${OUT}/${name}_${String(i).padStart(2, "0")}.png`));
  const sheet = P.sheet([
    ...frames.map((f, i) => ({ buf: f, label: i + "" })),
    { buf: frames[0], label: "loop" },
  ], { cols: 6, fit: 150, gap: 6 });
  P.save(sheet, `${OUT}/preview_${name}.png`);
  require("fs").writeFileSync(`${OUT}/${name}.gif`, P.gif(frames, { delay: 120, scale: 3, loop: 0 }));
  const changed = (a, b) => { let n = 0; for (let i = 0; i < a.px.length; i++) if (a.px[i] !== b.px[i]) n++; return (100 * n / a.px.length).toFixed(1); };
  console.log(name, "frames", frames.length, "| adjacent:", frames.slice(1).map((f, i) => changed(frames[i], f)).join(" "), "| loop:", changed(frames[frames.length - 1], frames[0]) + "%");
  return frames;
}

// JUMP: crouch -> stretch -> airborne -> apex -> fall -> land squash -> recover (8 frames)
build("jump", front, [
  { sy: 0.90, sx: 1.08, dy: 0 },      // 0 crouch
  { sy: 1.12, sx: 0.92, dy: -4 },     // 1 launch stretch
  { sy: 1.00, sx: 1.00, dy: -12 },    // 2 up
  { sy: 0.98, sx: 1.02, dy: -17 },    // 3 apex
  { sy: 1.00, sx: 1.00, dy: -12 },    // 4 down
  { sy: 1.08, sx: 0.94, dy: -3 },     // 5 pre-land
  { sy: 0.88, sx: 1.10, dy: 0 },      // 6 land squash
  { sy: 1.00, sx: 1.00, dy: 0 },      // 7 recover
]);

// WAVE: greeting - lean the upper body side to side, pivoting at the feet (reads as a cheerful wave)
build("wave", front, [
  { shear: 0 },
  { shear: 0.10 },
  { shear: 0.18 },
  { shear: 0.10 },
  { shear: 0 },
  { shear: -0.10 },
  { shear: -0.18 },
  { shear: -0.10 },
]);

// SIDE WALK: side view, body bob + slight lean; feet are short so motion is subtle (8 frames)
build("sidewalk", side, [
  { dy: 0, sy: 1.00, dx: 0 },
  { dy: -1, sy: 1.02, dx: 1 },
  { dy: -2, sy: 1.00, dx: 2 },
  { dy: -1, sy: 0.99, dx: 1 },
  { dy: 0, sy: 1.00, dx: 0 },
  { dy: -1, sy: 1.02, dx: -1 },
  { dy: -2, sy: 1.00, dx: -2 },
  { dy: -1, sy: 0.99, dx: -1 },
]);

console.log("saved jump.gif / wave.gif / sidewalk.gif and previews");
