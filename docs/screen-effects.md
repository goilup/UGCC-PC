# The stage's screen effects (section 6), spawner (section 5) and the FEVER shell

Two chart sections decorate a stage beyond its models: section 6 picks one
of seven procedural **screen effects** at a time, and section 5 **spawns
particles** (sparkles, dots, stars) that drift through the scene. The
**FEVER / TRANCE shell** of coloured streaks (section 4) is the play's own,
whatever the chart. Both are
read by the core (`core/src/stage.c`: `StS5` / `StS6`, `stage_fx`;
`ugcc_stage_env().fx_*`, `ugcc_stage_spawners`) and drawn by
`ScreenFx.cs` / `Particles.cs`.

The rules are the game's own, read from Wai Wai Party 2.12's code (`main`,
disassembled with `D:/WWP/tools/dis.py`; addresses below). The same code
drives the arcade release's charts: both games share the section formats
and `effect.dat` is byte-identical in both. What each rule is established
by:

* kind 3 was compared frame by frame with an arcade recording (a PERFECT
  run of Play merrily EXTRA): same bars, widths, colours, timing -- and the
  one change below;
* kinds 5, 6 and 7 were additionally executed in a harness from the game's
  own functions and matched the models here bit-exactly (kind 7 to 5e-5);
* kinds 1, 2, 4 and the spawner are from the code alone (no capture yet).

## 1. Common

* **Event and fades** (0x6e020): the last section-6 record with `time <= t`;
  its alpha (the colour's low byte) fades in over the beat after it and out
  over the beat before the next -- except the last-but-one record, which the
  game never fades out (its bound is `count - 2`). Under 1: nothing. Kind 0:
  nothing.
* **Dispatch** (0x7cd80, table 0x4fa75c): kinds 1 and 2 get `(colour, t,
  mspb)`; 3 gets `(colour, stage, view, projection, 2D view, t, mspb, bp)`;
  4, 5 and 7 get `(colour, t, bp)`; 6 gets `(colour, t)`. `t` is scene+0x24
  (whole ms), `mspb = 60000 / bpm`, **`bp = 1 - frac(beat)`** (scene+0x38:
  1.0 on the beat, falling to 0 before the next).
* **Space**: the 720 x 1280 portrait frame, origin top-left, y down
  (ortho `0xa2480(0, 720, 1280, 0, 0, 1000)`, the size tables at
  0x506b6c / 0x506b80), everything centred on (360, 640). Here the frame is
  laid over the play viewport's centre at `min(w, h) / 720` of our pixels
  per frame pixel (every screen mode keeps the frame's width).
* **When**: after the section-8 background, before the stage models, the
  spawner's particles, the way and the marks (0x6d440).
* **State**: alpha blending (the default blend state 3) except kind 6
  (additive, state 4); no depth; no culling; nothing kept between frames --
  every effect is a function of `(t, mspb, bp, colour)`.
* `L(x) = x * 1103515245 + 12345 (mod 2^32)`; `seed(n) = n` when `n % 8 ==
  0`, else `L` applied `n % 8` times to `n & ~7`. `F = trunc(t * 60 /
  1000)` (the 60 Hz frame).

## 2. The seven kinds

**1 (0x80870) spokes.** `q = F >> 2`, `ph = F & 3`. For rings `i = 0..15`:
generation `n = q - i`, `k = trunc(sin(n * 418.87894 / mspb) * (seed(n) >>
27))`; radii `r0 = 4i + ph`, `r1 = r0 + 4` (units of 12.5 px); for `j` in
`[max(1 - k, -4), min(k, 4))` a bar at angle `(0.5n + (j & 15)) * 2pi/16`
and its mirror (+pi), 0.8 units wide, clear at `r0`, the event alpha at
`r1`. A generation is born every 4 frames at the centre and moves out 12.5
px a frame.

**2 (0x80cb0) bands.** Rings `j = 0..8` at radius `(ph + 4j) * 25` px (ring 8
at `ph + 32`), 16-gons; ring `m` carries generation `g = q - m`, amplitude
`trunc((sin(g * 418.87894 / mspb) * 0.5 + 0.5) * A)`, and 16 sector alphas
`((L^k(g) >> 24) * amp) >> 8`; ring 0 is clear. Quads between rings `j` and
`j + 1`, Gouraud alpha.

**3 (0x81490 -> 0x45400, `visualizer_shader`) the spectrum along the rail.**
`d` = the view-space xy direction of the rail from `ta` to `tb`,
`ta = max(min(P, t) - mspb/2, 0)`, `tb = min(P, ta + mspb/2)` with `P` =
section 0's first float x 1000. Bars `i = 0..31`: `n = F - i`, half-width
`w = 0.75 * (sin(n * 104.71973 / mspb) + 1) * ((seed(n) >> 24) + 128) * bp`,
spanning `50i - 800 .. 50i - 750` px along the axis `(-d.x, d.y)` through
the frame's centre, `+-w` across `(d.y, d.x)`; alpha the event's on the
centre line, 0 at the tips. **Change against the code:** the arcade
recording's bands follow the half beat *centred* on t (twelve frames
checked; the code's window lies along the rail behind the rider where the
recording's does not), so the core takes the window a quarter beat later.
Past 32 bars the band is continued the same way when a wide window needs
it.

**4 (0x816f0) beat rings.** `alpha = trunc(A * sin(bp * pi/2))`, `f = 1 -
bp`; annuli from inner (clear) to outer (alpha): `(224f, 224f + 14)`, `(224f
+ 56, 224f + 70)`, `(224f + 112, 224f + 126)` and the glow `(256, 0)`; 32
segments.

**5 (0x81c50) rays.** Model `rotZ(t * 0.01 deg)`; `seed = F`; for `i =
0..31`: `seed = L(seed)`, `Lg = trunc((seed >> 24) * bp) & ~15`; a spoke at
`i * 2pi/32` through the points `P/Q(r, w) = (1.5 r cos -/+ w sin, 1.5 r sin
+/- w cos)` at `(40, 4.5)` clear, `(80, 9)` and `(0.625 Lg + 80, 0.046875 Lg
+ 9)` solid, `(0.625 Lg + 120, 0.046875 Lg + 13.5)` clear.

**6 (0x82060) colour wheel, additive.** A 1D midpoint-displacement noise
over 33 slots x RGB from two LCG streams keyed every 64 frames and blended
between keys (`sA = F & ~63`, `sB = sA + 64`, weight `(F & 63) * 4`); slots
0/8/16/24, then 4/12/20/28, then the even, then the odd ones (the exact
formulas in `ScreenFx.Wheel`); tinted `x' = avg * K / 256 + x / 4` toward
the event colour K and scaled by its alpha; 32 sectors out to 800 px; plus
a white octagonal glow, alpha `A >> j` at `30j` px.

**7 (0x82f30) arcs and rings.** `A1 = trunc((0.5 bp + 0.5) A)`, `A2 = A1 /
2`; arcs (radius 50 / 90 / 160 / 200, 25 px wide) turning `t * 0.06 +
{100, 225, 305, 445}` deg, and for radii 90 and 200 a second arc at `{225,
445} + 90 + t * 0.06 * {1.55, 1.35}` deg; rings of radius 70, 140, 220 and
`220 bp`, 3 px wide. The game's arc helper (0x12b90) builds `2(n + 1)`
strip vertices and draws only the first `n + 1`: an arc shows under half its
span with its alpha ramping to about half -- reproduced.

## 3. The spawner (section 5)

Records `{time; a; mode; c; rgba; f0, f1, f2; f3; f4; d}` (44 bytes; the
loader stores `(int)(d * 1.8)`).

* `c` is **entry c of `effect/game/effect.dat`** (file 1 of the effect
  manager, 0x49e40); 34..38 are one-element sprite flipbooks drawing the skin
  UV lists 23..27 on `skin/common/common(_big)`: a tiny blue plus, a soft
  dot, a 4-point sparkle, a tall star, a rayed glint (38 plays once and
  holds). Rectangles (1x texels on the 512 x 512 sheet): 34 `(8|40|72|104,
  328) 16x16`, 35 `(136..232, 328) 16x16`, 36 `(260..356, 324) 24x24`, 37
  `(392..488, 320) 16x32`, 38 `(4..100, 356) 24x24`; frame `floor(age /
  16.667)`, rectangle `min((f % 8) / 2, 3)` (38: `min(f / 2, 3)`).
* Spawns (0x4a890; the arcade's 0x5ef870): from the record's time until
  the next record, on the games' 60 Hz frames (`now = (int)(frames x
  16.667)`): a frame spawns when `floor(e / p) != floor((e - dt) / p)`, `e =
  now - t_i`, `p = f3 * mspb(now)` -- at most once a frame, the record's
  first frame always; `f3 = 0` spawns once, on that frame. Mode 1 one point
  at `rand() % 720, rand() % 1280`; mode 2 a grid of pitch `d` centred on
  the frame, rows outer, top-left first; mode 3 six points at 0, 60 .. 300
  deg on a circle of radius `d`; mode 0 nothing (the record still becomes
  the current one). 64 slots, the lowest free first; a spawn stops when
  they are full.
* A particle lives `f4 * mspb`; its frame point is unprojected, with the
  chart's camera at mid-life (fov 75, aspect 9:16, without the song's
  distance multiplier), onto the plane through the camera's target; it
  moves along the world axes at `(f0, f1, f2)` x the rail's speed at
  mid-life, passing that point at mid-life.
* Drawn (0x4b1d0) after the stage models: camera-facing, 0.025 world units
  per texel, additive, no depth, colour = the record's rgba, faded in over
  its first beat and out over its last. Every live particle shows the
  **current** record's sprite (the pools are per record), so a following
  mode-0 record with `c = 34` turns the survivors into near-invisible blue
  crosses -- reproduced.
* Here the spawns are planned once from the records (a hash in place of
  `rand()`), so they do not depend on the frame rate or on pauses.
* Nothing reads a record's `a` (the arcade: only its loader 0x5ecc00, the
  pools' set-up 0x5f0080 and the spawner touch the records). No fog.
* The arcade's code is the same rule for rule (2026-10-04, game.decrypted.exe
  0x5ecc00 / 0x5ef870 / 0x5f01f0, and the same `effect.dat` and uv lists).
  The coloured comets of a GC2 recording are not section 5: they are the
  FEVER shell (section 4).

## 4. The FEVER / TRANCE shell

Not a chart section: the arcade draws it whenever the chain is 10 or more
(game.decrypted.exe 0x6450f0; drawn by `FeverEffect.cs`, with the hit
effects -- none when they are off):

* It starts when the chain reaches 10 (FEVER) or 100 (TRANCE) (0x5cfa17)
  and goes the moment the chain breaks. `t` = the 60 Hz frames since it
  started; nothing on its first frame.
* The centre: `C = rail(now) (1 - k) + (eye + 10 x the view's direction) k`,
  `k = min(t / 180, 1)` -- out of the rider, to just in front of the
  camera over three seconds.
* The points: every frame from the seed 555 (`r = r x 1103515245 + 12345`,
  a value `(r >> 23) - 256`), 160 candidates `(x, y, z)` in the 512 cube;
  the 21 with `50176 <= |p|^2 < 65536` are kept, each coloured by three more
  draws (`r >> 24`).
* `M(t)`: a scale `s(t) = (32400 - (180 - min(t, 90))^2) / 512000` (0.0475,
  a shell about 11 units across, from a second and a half on), then a turn
  of `4t` degrees about `normalize(0, 0.02t, 1)`. Each point is a streak
  from `M(t - 2) p` (its tail) to `M(t) p` (its head), in the camera's axes
  (x right, y up, z towards the viewer) about `C`, reaching `w` past both
  ends and `w` to either side (`w` 0.3; TRANCE 0.6).
* The pictures: FEVER `common(_big).png`'s comet (texels 128..192 x
  480..512 of the 512 sheet), TRANCE `common2(_big).png`'s three sparkles
  (256..320 x 96..128), the head at the streak's head; the vertex colour the
  point's at alpha 160; added (SRC_ALPHA, ONE), no depth, no fog, after
  every effect of the marks and before the HUD. UGCC draws its own comet and
  sparkles without the game's pictures.
