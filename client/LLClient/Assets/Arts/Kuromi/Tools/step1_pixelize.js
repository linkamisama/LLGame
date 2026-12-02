"use strict";
// Codixel step 1+2: load reference, trim, resize to 128, quantize, cleanup, smooth edge
const P = require("C:/Users/Eyu/.workbuddy/skills/codixel/core/pixel.js");
const OUT = "C:/Users/Eyu/WorkBuddy/2026-12-01-11-27-17/codixel-kuromi";
const SRC = "C:/Users/Eyu/.workbuddy/clipboard-images/clipboard-2026-12-01T08-23-17-643Z-f6bc469e.png";

let ref = P.load(SRC);
console.log("loaded:", ref.w, ref.h);
console.log("bounds:", JSON.stringify(P.bounds(ref)));

// Already transparent background: trim to content
let b = P.trim(ref, 2);
console.log("trimmed:", b.w, b.h);

// Resize to 128x128 (averaging). Keep a mode:true variant for detail comparison.
const small = P.resize(b, 128, 128);
const q = P.quantize(small, 6, { dither: true });
let px = P.cleanup(q.buf, { tol: 20 });
px = P.smoothEdge(px);
console.log("palette:", q.palette.map((c) => "#" + (c & 0xffffff).toString(16).padStart(6, "0")).join(" "));
console.log("colors used:", JSON.stringify(P.colorCount(px).slice(0, 10)));
console.log("edgeCheck:", JSON.stringify(P.edgeCheck(px)));

P.save(px, OUT + "/kuromi_pixel_base.png");

// Preview sheet: reference (scaled) next to pixel version
const refSmall = P.resize(ref, 128, 128);
const sheet = P.sheet([
  { buf: refSmall, label: "reference" },
  { buf: px, label: "pixel 128" },
], { fit: 220, gap: 10 });
P.save(sheet, OUT + "/preview_pixel.png");
console.log("saved preview_pixel.png", sheet.w, sheet.h);
