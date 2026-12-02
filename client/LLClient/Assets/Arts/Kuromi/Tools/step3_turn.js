"use strict";
// Codixel: turn-around animation using horizontal squash + mirror (classic 2D spin)
const P = require("C:/Users/Eyu/.workbuddy/skills/codixel/core/pixel.js");
const OUT = "C:/Users/Eyu/WorkBuddy/2026-12-01-11-27-17/codixel-kuromi";
const base = P.load(OUT + "/kuromi_pixel_base.png");
const W = base.w, H = base.h, CX = W / 2;

const N = 12;             // 12-frame full turn
const MIN_W = 0.16;       // narrowest "side view" scale (don't vanish to a line)
const frames = [];
const params = [];
for (let i = 0; i < N; i++) {
  const phase = 2 * Math.PI * i / N;
  const c = Math.cos(phase);
  const sgn = c >= 0 ? 1 : -1;
  const scaleX = sgn * Math.max(MIN_W, Math.abs(c));
  const out = new P.Buf(W, H);
  for (let ty = 0; ty < H; ty++) for (let tx = 0; tx < W; tx++) {
    const sx = Math.round(CX + (tx - CX) / scaleX);
    if (sx >= 0 && sx < W) out.px[ty * W + tx] = base.px[ty * W + sx];
  }
  frames.push(out);
  params.push({ i, scaleX: +scaleX.toFixed(2), view: scaleX > 0.5 ? "front" : scaleX < -0.5 ? "back" : "side" });
}
console.log("turn params:", JSON.stringify(params));

const changed = (a, b) => { let n = 0; for (let i = 0; i < a.px.length; i++) if (a.px[i] !== b.px[i]) n++; return (100 * n / a.px.length).toFixed(2); };
for (let i = 0; i < N; i++) console.log(`changed ${i}->${(i + 1) % N}: ${changed(frames[i], frames[(i + 1) % N])}%`);

for (let i = 0; i < N; i++) P.save(frames[i], `${OUT}/turn_${String(i).padStart(2, "0")}.png`);

const items = frames.map((f, i) => ({ buf: f, label: "T" + i }));
items.push({ buf: frames[0], label: "->T0" });
const sheet = P.sheet(items, { cols: 7, fit: 130, gap: 3 });
P.save(sheet, `${OUT}/preview_turn.png`);
console.log("preview_turn.png:", sheet.w, sheet.h);

const pack = P.pack(frames, { cols: N, pad: 0 });
P.save(pack, `${OUT}/kuromi_turn_sheet.png`);
console.log("turn sheet:", pack.w, pack.h);

const whiteBg = (f) => { const o = new P.Buf(f.w, f.h); for (let i = 0; i < f.px.length; i++) o.px[i] = f.px[i] || P.rgb(255, 255, 255); return o; };
require("fs").writeFileSync(`${OUT}/turn_around.gif`, P.gif(frames.map(whiteBg), { delay: 110, scale: 3, loop: 0 }));
console.log("saved turn_around.gif");
