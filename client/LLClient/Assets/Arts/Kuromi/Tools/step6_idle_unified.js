"use strict";
// Unified idle breathing on the SAME 160x128 canvas as turn/jump/walk.
// Squash & stretch about the feet, 8-frame sine loop. No blink (eyes merge with hood after pixelization).
const P = require("C:/Users/Eyu/.workbuddy/skills/codixel/core/pixel.js");
const OUT = "C:/Users/Eyu/WorkBuddy/2026-12-01-11-27-17/codixel-kuromi";
const src = P.load(OUT + "/view_front_px.png");
const CW = src.w, CH = src.h, FLOOR = CH - 1;

function breathing(phase) {
  // phase 0..2pi; stretch on inhale, squash on exhale
  const t = Math.sin(phase);
  const sy = 1 + 0.035 * t;         // vertical stretch
  const sx = 1 - 0.020 * t;         // horizontal counter-squash
  const dy = -Math.round(2 * t);    // slight rise on inhale
  const o = new P.Buf(CW, CH);
  const cx = (CW - 1) / 2;
  for (let y = 0; y < CH; y++) {
    const srcY = Math.round(FLOOR + (y - FLOOR - dy) / sy);
    if (srcY < 0 || srcY >= CH) continue;
    for (let x = 0; x < CW; x++) {
      const srcX = Math.round(cx + (x - cx) / sx);
      if (srcX < 0 || srcX >= CW) continue;
      o.px[y * CW + x] = src.px[srcY * CW + srcX];
    }
  }
  return o;
}

const N = 8, frames = [];
for (let i = 0; i < N; i++) frames.push(breathing((i / N) * Math.PI * 2));
frames.forEach((f, i) => P.save(f, `${OUT}/idle_u_${String(i).padStart(2, "0")}.png`));
const sheet = P.sheet([
  ...frames.map((f, i) => ({ buf: f, label: "F" + i })),
  { buf: frames[0], label: "loop" },
], { cols: 5, fit: 150, gap: 6 });
P.save(sheet, `${OUT}/preview_idle_unified.png`);
require("fs").writeFileSync(`${OUT}/idle_unified.gif`, P.gif(frames, { delay: 140, scale: 3, loop: 0 }));
const changed = (a, b) => { let n = 0; for (let i = 0; i < a.px.length; i++) if (a.px[i] !== b.px[i]) n++; return (100 * n / a.px.length).toFixed(1); };
console.log("idle_u adjacent:", frames.slice(1).map((f, i) => changed(frames[i], f)).join(" "), "| loop:", changed(frames[frames.length - 1], frames[0]) + "%");
console.log("saved preview_idle_unified.png / idle_unified.gif");
