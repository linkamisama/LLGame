"use strict";
// Step 5: pixelize front/side/back to ONE palette + shared canvas, then build a TRUE turn animation.
// Uses real side & back views instead of mirrored front.
const P = require("C:/Users/Eyu/.workbuddy/skills/codixel/core/pixel.js");
const OUT = "C:/Users/Eyu/WorkBuddy/2026-12-01-11-27-17/codixel-kuromi";
const RV = "C:/Users/Eyu/WorkBuddy/2026-12-01-11-27-17/reference-views";
const FRONT_SRC = RV + "/kuromi_front_std.png";

// --- shared palette from the approved front pixel base ---
const base = P.load(OUT + "/kuromi_pixel_base.png");
const palette = P.quantize(base, 6).palette;
console.log("palette:", palette.map((c) => "#" + c.map((v) => Math.round(v).toString(16).padStart(2, "0")).join("")).join(" "));

const CW = 160, CH = 128, FH = 112;   // canvas, figure height (feet at bottom)

function pixelView(src) {
  const raw = P.trim(P.load(src), 1);
  // quantize at full size to the shared palette, then shrink with mode:true to keep details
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

function flipH(b) {
  const o = new P.Buf(b.w, b.h);
  for (let y = 0; y < b.h; y++) for (let x = 0; x < b.w; x++) o.px[y * b.w + (b.w - 1 - x)] = b.px[y * b.w + x];
  return o;
}

const front = pixelView(FRONT_SRC);
const side  = pixelView(RV + "/kuromi_side_ai_std.png");
const back  = pixelView(RV + "/kuromi_back_wiki_std.png");
const sideL = flipH(side);

P.save(front, OUT + "/view_front_px.png");
P.save(side,  OUT + "/view_side_px.png");
P.save(back,  OUT + "/view_back_px.png");

// --- ordered-dither dissolve between two views (pixel-style, no alpha ghosting) ---
const BAYER = [[0,8,2,10],[12,4,14,6],[3,11,1,9],[15,7,13,5]];
function dissolve(a, b, t) {
  const o = new P.Buf(CW, CH);
  for (let y = 0; y < CH; y++) for (let x = 0; x < CW; x++) {
    const i = y * CW + x;
    const th = (BAYER[y & 3][x & 3] + 0.5) / 16;
    o.px[i] = th < t ? b.px[i] : a.px[i];
  }
  return o;
}

// waypoints: front -> side(right-facing) -> back -> side-mirror(left-facing) -> front
const way = [front, side, back, sideL, front];
const SUB = 3;                       // 3 inbetweens per quarter turn -> 12 frames
const frames = [];
for (let seg = 0; seg < 4; seg++) {
  for (let k = 0; k < SUB; k++) {
    frames.push(dissolve(way[seg], way[seg + 1], k / SUB));
  }
}

// save frames (intermediate for preview / later game pack)
for (let i = 0; i < frames.length; i++) P.save(frames[i], OUT + "/turn_v3_" + String(i).padStart(2, "0") + ".png");

// frame sheet: 3 source views + all 12 turn frames, reference at start
const sheetItems = [
  { buf: front, label: "front" },
  { buf: side, label: "side" },
  { buf: back, label: "back" },
  ...frames.map((f, i) => ({ buf: f, label: "F" + i })),
  { buf: frames[0], label: "loop" },
];
const sheet = P.sheet(sheetItems, { cols: 5, fit: 150, gap: 6 });
P.save(sheet, OUT + "/preview_turn_v3.png");
require("fs").writeFileSync(OUT + "/turn_v3.gif", P.gif(frames, { delay: 120, scale: 3, loop: 0 }));

// validation: adjacent-frame change rate (dither dissolve should be gradual, not full pops)
const changed = (a, b) => {
  let n = 0;
  for (let i = 0; i < a.px.length; i++) if (a.px[i] !== b.px[i]) n++;
  return (100 * n / a.px.length).toFixed(1);
};
console.log("views content widths:", [front, side, back].map((v) => {
  let xs = [];
  for (let y = 0; y < v.h; y++) for (let x = 0; x < v.w; x++) if (v.px[y * v.w + x]) xs.push(x);
  return Math.min(...xs) + "-" + Math.max(...xs);
}).join(" | "));
console.log("turn frames:", frames.length);
console.log("adjacent change %:", frames.slice(1).map((f, i) => changed(frames[i], f)).join(" "));
console.log("loop F11->F0:", changed(frames[frames.length - 1], frames[0]) + "%");
console.log("saved preview_turn_v3.png / turn_v3.gif");
