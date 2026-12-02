"use strict";
// Clean turn: each frame comes from ONE source view, warped horizontally.
// No cross-fade / dissolve => no ghosting. Key angles: front(full) -> side(narrow) -> back(full) -> sideMirror -> front.
const P = require("C:/Users/Eyu/.workbuddy/skills/codixel/core/pixel.js");
const OUT = "C:/Users/Eyu/WorkBuddy/2026-12-01-11-27-17/codixel-kuromi";

const front = P.load(OUT + "/view_front_px.png");
const side  = P.load(OUT + "/view_side_px.png");
const back  = P.load(OUT + "/view_back_px.png");
const CW = front.w, CH = front.h;
const FLOOR = CH - 1;   // feet baseline (bottom row)

function flipH(b) {
  const o = new P.Buf(b.w, b.h);
  for (let y = 0; y < b.h; y++) for (let x = 0; x < b.w; x++) o.px[y * b.w + (b.w - 1 - x)] = b.px[y * b.w + x];
  return o;
}
const sideL = flipH(side);

// Horizontal squeeze around the vertical center axis; vertical unchanged. scale<1 = turning away.
function squeezeX(src, scale) {
  const o = new P.Buf(CW, CH);
  const cx = (CW - 1) / 2;
  for (let y = 0; y < CH; y++) for (let x = 0; x < CW; x++) {
    const sx = Math.round(cx + (x - cx) / scale);
    if (sx >= 0 && sx < CW) o.px[y * CW + x] = src.px[y * CW + sx];
  }
  return o;
}

// 4 turns of 3 frames each = 12 frames. Each frame is ONE view squeezed by a factor.
// Sequence: front@1.0 -> front@0.72 -> front@0.5 -> side(narrow,its own) -> sideL -> back@0.5 -> back@0.72 -> back@1.0 -> back@0.72 -> back@0.5 -> sideL -> side
// We instead do symmetric: 0 front,1 front-squeeze,2 side,3 sideL-mid,4 back-squeeze,5 back,6 back-squeeze,7 sideL,8 front-squeeze,9 front
// Simpler readable 12-frame loop built from 8 distinct source-squeezes:
const N = 12;
const frames = [];
for (let i = 0; i < N; i++) {
  // angle 0..2pi; decide nearest representation & squeeze
  const t = i / N;                 // 0..1
  const a = t * Math.PI * 2;       // radians
  // map angle to a face: 0 front, PI/2 side(right), PI back, 3PI/2 side(left)
  const c = Math.cos(a), s = Math.sin(a);
  let src, sc;
  if (c >= 0 && s >= 0) { src = front; sc = 0.45 + 0.55 * (1 - s); }        // front -> side
  else if (c < 0 && s >= 0) { src = back; sc = 0.45 + 0.55 * s; }            // side -> back
  else if (c < 0 && s < 0) { src = back; sc = 0.45 + 0.55 * (-s); }          // back -> sideL
  else { src = front; sc = 0.45 + 0.55 * (1 + s); }                          // sideL -> front
  frames.push(squeezeX(src, Math.max(0.35, Math.min(1, sc))));
}

for (let i = 0; i < frames.length; i++) P.save(frames[i], OUT + "/turn_clean_" + String(i).padStart(2, "0") + ".png");

const sheet = P.sheet([
  { buf: front, label: "front" }, { buf: side, label: "side" }, { buf: back, label: "back" },
  ...frames.map((f, i) => ({ buf: f, label: "F" + i })),
  { buf: frames[0], label: "loop" },
], { cols: 5, fit: 150, gap: 6 });
P.save(sheet, OUT + "/preview_turn_clean.png");
require("fs").writeFileSync(OUT + "/turn_clean.gif", P.gif(frames, { delay: 120, scale: 3, loop: 0 }));

const changed = (a, b) => { let n = 0; for (let i = 0; i < a.px.length; i++) if (a.px[i] !== b.px[i]) n++; return (100 * n / a.px.length).toFixed(1); };
console.log("adjacent change %:", frames.slice(1).map((f, i) => changed(frames[i], f)).join(" "));
console.log("loop:", changed(frames[frames.length - 1], frames[0]) + "%");
console.log("saved preview_turn_clean.png / turn_clean.gif");
