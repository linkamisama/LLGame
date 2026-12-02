"use strict";
// Final clean turn: explicit waypoint schedule. Each frame uses exactly ONE real view (front/side/back),
// squeezed horizontally only when moving between the three real angles. No dissolve, no ghosting.
const P = require("C:/Users/Eyu/.workbuddy/skills/codixel/core/pixel.js");
const OUT = "C:/Users/Eyu/WorkBuddy/2026-12-01-11-27-17/codixel-kuromi";

const front = P.load(OUT + "/view_front_px.png");
const sideR = P.load(OUT + "/view_side_px.png");
const back  = P.load(OUT + "/view_back_px.png");
const CW = front.w, CH = front.h;

function flipH(b) {
  const o = new P.Buf(b.w, b.h);
  for (let y = 0; y < b.h; y++) for (let x = 0; x < b.w; x++) o.px[y * b.w + (b.w - 1 - x)] = b.px[y * b.w + x];
  return o;
}
const sideL = flipH(sideR);

// Horizontal squeeze. scale 1 = untouched, <1 = narrower (approaching profile).
function squeezeX(src, scale) {
  const o = new P.Buf(CW, CH);
  const cx = (CW - 1) / 2;
  for (let y = 0; y < CH; y++) for (let x = 0; x < CW; x++) {
    const sx = Math.round(cx + (x - cx) / scale);
    if (sx >= 0 && sx < CW) o.px[y * CW + x] = src.px[y * CW + sx];
  }
  return o;
}

// 16-frame loop, 4 frames per quarter turn.
// Each quarter: source view squeezed from wide->narrow->wide into the NEXT view.
// front(wide) -> front squeezed -> sideR(narrow) -> sideR
// sideR -> back squeezed -> back(wide) -> back
// back -> back squeezed -> sideL(narrow) -> sideL
// sideL -> front squeezed -> front(wide) -> [loop to front]
const SEQ = [
  { v: front, s: 1.00 },   // F0  front full
  { v: front, s: 0.72 },   // F1  front turning
  { v: sideR, s: 0.92 },   // F2  side right
  { v: sideR, s: 1.00 },   // F3  side right
  { v: back,  s: 0.78 },   // F4  back turning in
  { v: back,  s: 1.00 },   // F5  back full
  { v: back,  s: 1.00 },   // F6  back full (hold)
  { v: back,  s: 0.78 },   // F7  back turning out
  { v: sideL, s: 0.92 },   // F8  side left
  { v: sideL, s: 1.00 },   // F9  side left
  { v: front, s: 0.72 },   // F10 front turning in
  { v: front, s: 0.88 },   // F11 front nearly full
];
const frames = SEQ.map((e) => squeezeX(e.v, e.s));
for (let i = 0; i < frames.length; i++) P.save(frames[i], OUT + "/turn_final_" + String(i).padStart(2, "0") + ".png");

const sheet = P.sheet([
  { buf: front, label: "front" }, { buf: sideR, label: "side" }, { buf: back, label: "back" },
  ...frames.map((f, i) => ({ buf: f, label: "F" + i })),
  { buf: frames[0], label: "loop" },
], { cols: 5, fit: 150, gap: 6 });
P.save(sheet, OUT + "/preview_turn_final.png");
require("fs").writeFileSync(OUT + "/turn_final.gif", P.gif(frames, { delay: 120, scale: 3, loop: 0 }));

const changed = (a, b) => { let n = 0; for (let i = 0; i < a.px.length; i++) if (a.px[i] !== b.px[i]) n++; return (100 * n / a.px.length).toFixed(1); };
console.log("adjacent change %:", frames.slice(1).map((f, i) => changed(frames[i], f)).join(" "));
console.log("loop:", changed(frames[frames.length - 1], frames[0]) + "%");
console.log("saved preview_turn_final.png / turn_final.gif");
