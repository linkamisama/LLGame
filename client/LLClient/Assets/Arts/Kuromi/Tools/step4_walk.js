"use strict";
// Codixel: walk-in-place animation - alternating feet with gradient-weighted displacement
const P = require("C:/Users/Eyu/.workbuddy/skills/codixel/core/pixel.js");
const OUT = "C:/Users/Eyu/WorkBuddy/2026-12-01-11-27-17/codixel-kuromi";
const base = P.load(OUT + "/kuromi_pixel_base.png");
const W = base.w, H = base.h, CX = W / 2;

const N = 8;
// foot lift per frame: positive = LEFT foot up, negative = RIGHT foot up
const LIFT = [0, 4, 7, 4, 0, -4, -7, -4];
const BOB  = [0, 1, 1, 1, 0, 1, 1, 1];    // body settles down when a foot lifts
const SWAY = [0, 1, 2, 1, 0, -1, -2, -1];  // slight left-right sway

// gradient weight: 0 at hip (y=108), 1 at feet (y=122) - concentrated on lower body
function weight(y) {
  if (y <= 108) return 0;
  if (y >= 122) return 1;
  return (y - 108) / 14;
}

const frames = [];
for (let i = 0; i < N; i++) {
  const out = new P.Buf(W, H);
  const liftL = LIFT[i] > 0 ? LIFT[i] : 0;   // left foot up amount
  const liftR = LIFT[i] < 0 ? -LIFT[i] : 0;  // right foot up amount
  const bob = BOB[i], sway = SWAY[i];
  for (let ty = 0; ty < H; ty++) {
    const wgt = weight(ty);
    for (let tx = 0; tx < W; tx++) {
      const c = base.px[ty * W + tx];
      if (!c) continue;
      // horizontal sway affects whole body slightly, more at top
      const topW = 1 - wgt;
      const sx = tx - Math.round(sway * topW * 0.6);
      // To raise foot content upward: dest(y) reads src(y + lift). Bottom rows become empty.
      // Body bob downward reads src(y - bob) at the top (weight 1-wgt there).
      const footLift = tx < CX ? liftL : liftR;
      const sy = ty + Math.round(footLift * wgt) - Math.round(bob * (1 - wgt));
      if (sx >= 0 && sx < W && sy >= 0 && sy < H) out.px[ty * W + sx] = base.px[sy * W + tx];
    }
  }
  frames.push(out);
}

const changed = (a, b) => { let n = 0; for (let i = 0; i < a.px.length; i++) if (a.px[i] !== b.px[i]) n++; return (100 * n / a.px.length).toFixed(2); };
for (let i = 0; i < N; i++) console.log(`changed ${i}->${(i + 1) % N}: ${changed(frames[i], frames[(i + 1) % N])}%`);

for (let i = 0; i < N; i++) P.save(frames[i], `${OUT}/walk_${String(i).padStart(2, "0")}.png`);

const items = frames.map((f, i) => ({ buf: f, label: "W" + i }));
items.push({ buf: frames[0], label: "->W0" });
const sheet = P.sheet(items, { cols: 5, fit: 150, gap: 3 });
P.save(sheet, `${OUT}/preview_walk.png`);
console.log("preview_walk.png:", sheet.w, sheet.h);

const pack = P.pack(frames, { cols: N, pad: 0 });
P.save(pack, `${OUT}/kuromi_walk_sheet.png`);
console.log("walk sheet:", pack.w, pack.h);

const whiteBg = (f) => { const o = new P.Buf(f.w, f.h); for (let i = 0; i < f.px.length; i++) o.px[i] = f.px[i] || P.rgb(255, 255, 255); return o; };
require("fs").writeFileSync(`${OUT}/walk.gif`, P.gif(frames.map(whiteBg), { delay: 125, scale: 3, loop: 0 }));
console.log("saved walk.gif");
