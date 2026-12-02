"use strict";
// Codixel step 4: breathing idle animation with squash & stretch + blink
const P = require("C:/Users/Eyu/.workbuddy/skills/codixel/core/pixel.js");
const OUT = "C:/Users/Eyu/WorkBuddy/2026-12-01-11-27-17/codixel-kuromi";
const base = P.load(OUT + "/kuromi_pixel_base.png");
const W = base.w, H = base.h;
const INK = P.rgb(37, 27, 24);
const WHITE = P.rgb(254, 254, 254);

// --- blink version: turn the two dark pupils into closed-eye lines ---
const blink = new P.Buf(W, H);
blink.px.set(base.px);
function closeEye(x0, x1, y0, y1, lineY) {
  // wipe the whole eye box (pupil + pink eyeshadow + highlights) to face white
  for (let y = y0; y <= y1; y++) for (let x = x0; x <= x1; x++) {
    blink.px[y * W + x] = WHITE;
  }
  // clean closed eyelid: a gentle upward arc (smiling blink)
  for (let x = x0 + 1; x < x1; x++) {
    const t = Math.abs(x - (x0 + x1) / 2);
    const y = lineY - (t < 1.5 ? 1 : 0);
    blink.px[y * W + x] = INK;
  }
}
closeEye(41, 50, 62, 76, 69);  // left eye (box widened past eyeshadow)
closeEye(79, 89, 62, 76, 69);  // right eye

// --- breathing frames: squash & stretch anchored at the feet ---
const N = 8;
const ANCHOR_Y = H - 3;   // feet stay planted
const CX = W / 2;
const AMP = 0.03;         // 3% vertical stretch
const frames = [];
const params = [];
for (let i = 0; i < N; i++) {
  const breath = Math.sin(2 * Math.PI * i / N);
  const scaleY = 1 + breath * AMP;
  const scaleX = 1 - breath * AMP * 0.5;   // volume preserving
  const src = (i === 4) ? blink : base;     // blink at mid cycle
  const out = new P.Buf(W, H);
  for (let ty = 0; ty < H; ty++) for (let tx = 0; tx < W; tx++) {
    const sx = Math.round(CX + (tx - CX) / scaleX);
    const sy = Math.round(ANCHOR_Y + (ty - ANCHOR_Y) / scaleY);
    if (sx >= 0 && sx < W && sy >= 0 && sy < H) out.px[ty * W + tx] = src.px[sy * W + sx];
  }
  frames.push(out);
  params.push({ i, breath: +breath.toFixed(2), scaleY: +scaleY.toFixed(3), blink: i === 4 });
}
console.log("frame params:", JSON.stringify(params));

// --- self-check: frame-to-frame change ratio (must be small & gradual) ---
const changed = (a, b) => { let n = 0; for (let i = 0; i < a.px.length; i++) if (a.px[i] !== b.px[i]) n++; return (100 * n / a.px.length).toFixed(2); };
for (let i = 0; i < N; i++) console.log(`changed frame ${i}->${(i + 1) % N}: ${changed(frames[i], frames[(i + 1) % N])}%`);
console.log("edgeCheck base:", JSON.stringify(P.edgeCheck(base)));

// save frames
for (let i = 0; i < N; i++) P.save(frames[i], OUT + `/frame_${String(i).padStart(2, "0")}.png`);

// preview sheet: reference + all 8 numbered frames + first frame again (loop check)
const items = [{ buf: base, label: "base" }];
for (let i = 0; i < N; i++) items.push({ buf: frames[i], label: "F" + i });
items.push({ buf: frames[0], label: "loop->F0" });
const sheet = P.sheet(items, { cols: 5, fit: 150, gap: 3 });
P.save(sheet, OUT + "/preview_frames.png");
console.log("preview_frames.png:", sheet.w, sheet.h);

// GIF preview (white background for clarity, 8 fps)
const whiteBg = (f) => { const o = new P.Buf(f.w, f.h); for (let i = 0; i < f.px.length; i++) { const c = f.px[i]; o.px[i] = c ? c : P.rgb(255, 255, 255); } return o; };
P.gif(frames.map(whiteBg), { delay: 125, scale: 3, loop: 0 });
const gif = P.gif(frames.map(whiteBg), { delay: 125, scale: 3, loop: 0 });
require("fs").writeFileSync(OUT + "/idle_breathing.gif", gif);
console.log("saved idle_breathing.gif");
