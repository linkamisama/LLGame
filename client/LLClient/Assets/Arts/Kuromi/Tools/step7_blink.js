"use strict";
// Blink frame: pixelize the AI closed-eye image with the SAME pipeline/palette/canvas as view_front_px,
// then rebuild the idle breathing with a blink inserted (open x5 -> closed -> open x2).
const P = require("C:/Users/Eyu/.workbuddy/skills/codixel/core/pixel.js");
const OUT = "C:/Users/Eyu/WorkBuddy/2026-12-01-11-27-17/codixel-kuromi";
const RV = "C:/Users/Eyu/WorkBuddy/2026-12-01-11-27-17/reference-views";

// exact same palette as step5
const base = P.load(OUT + "/kuromi_pixel_base.png");
const palette = P.quantize(base, 6).palette;
const CW = 160, CH = 128, FH = 112;

function pixelView(src) {
  const raw = P.trim(P.load(src), 1);
  const q = P.quantize(raw, 6, { palette, dither: true }).buf;
  const w = Math.max(2, Math.round(raw.w * FH / raw.h));
  let r = P.resize(q, w, FH, { mode: true });
  r = P.cleanup(r, { tol: 20 });
  r = P.smoothEdge(r);
  const c = new P.Buf(CW, CH);
  const ox = Math.round((CW - r.w) / 2), oy = CH - FH;
  for (let y = 0; y < r.h; y++) for (let x = 0; x < r.w; x++) {
    const col = r.px[y * r.w + x];
    if (col) c.px[(y + oy) * CW + (x + ox)] = col;
  }
  return c;
}

const open  = P.load(OUT + "/view_front_px.png");
const close = pixelView(RV + "/kuromi_blink_std.png");
P.save(close, OUT + "/view_blink_px.png");

// Compare open vs closed: count differences OUTSIDE the eye band to check alignment.
// Eyes are around y=40..60 in this canvas; body (y>70) should be near-identical if aligned.
const un = (c) => [c & 255, (c >> 8) & 255, (c >> 16) & 255, (c >>> 24) & 255];
let diffEye = 0, diffBody = 0, totEye = 0, totBody = 0;
for (let y = 0; y < CH; y++) for (let x = 0; x < CW; x++) {
  const i = y * CW + x;
  const same = open.px[i] === close.px[i];
  if (y >= 38 && y <= 62) { totEye++; if (!same) diffEye++; }
  if (y >= 75) { totBody++; if (!same) diffBody++; }
}
console.log("eye band diff:", (100 * diffEye / totEye).toFixed(1) + "%", "| body diff:", (100 * diffBody / totBody).toFixed(1) + "% (should be low if aligned)");

// side-by-side preview of open vs closed
const cmp = P.sheet([
  { buf: open, label: "eyes OPEN" },
  { buf: close, label: "eyes CLOSED" },
], { fit: 220, gap: 12 });
P.save(cmp, OUT + "/preview_blink_pair.png");

// Breathing with blink: use the close frame at breathing phase pi (frame index 4 of 8)
function warpBlend(phase, useClose) {
  const src = useClose ? close : open;
  const t = Math.sin(phase);
  const sy = 1 + 0.035 * t, sx = 1 - 0.020 * t, dy = -Math.round(2 * t);
  const o = new P.Buf(CW, CH);
  const cx = (CW - 1) / 2, ay = CH - 1;
  for (let y = 0; y < CH; y++) {
    const srcY = Math.round(ay + (y - ay - dy) / sy);
    if (srcY < 0 || srcY >= CH) continue;
    for (let x = 0; x < CW; x++) {
      const srcX = Math.round(cx + (x - cx) / sx);
      if (srcX < 0 || srcX >= CW) continue;
      o.px[y * CW + x] = src.px[srcY * CW + srcX];
    }
  }
  return o;
}
// 10 frames: breathing cycle with a 1-frame blink; blink at F5
const BLINK_AT = 5, N = 10;
const frames = [];
for (let i = 0; i < N; i++) {
  frames.push(warpBlend((i / 8) * Math.PI * 2, i === BLINK_AT));
}
frames.forEach((f, i) => P.save(f, `${OUT}/idle_blink_${String(i).padStart(2, "0")}.png`));
const sheet = P.sheet([
  ...frames.map((f, i) => ({ buf: f, label: i === BLINK_AT ? "F" + i + "(blink)" : "F" + i })),
  { buf: frames[0], label: "loop" },
], { cols: 6, fit: 150, gap: 6 });
P.save(sheet, OUT + "/preview_idle_blink.png");
require("fs").writeFileSync(OUT + "/idle_blink.gif", P.gif(frames, { delay: 130, scale: 3, loop: 0 }));
console.log("saved preview_blink_pair.png / view_blink_px.png / preview_idle_blink.png / idle_blink.gif");
