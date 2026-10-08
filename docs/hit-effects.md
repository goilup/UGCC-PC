# Hit effects: what a judged mark shows

Every mark of a chart names its own hit effect. Most marks ask for one
burst at the mark; some ask for a ring or a line of copies of it (the
"cascades"); some ask for nothing. UGCC plays what the chart asks for and
nothing else. The core hands the fields over (`UgccNote.fx_*`, API 7); the
effects are drawn by `HitEffects.cs` over the sprites of `FxArt.cs`.

The rules are the games' own, read from Wai Wai Party 2.12's code (`main`;
the mark renderer `0x73990`, the objects' creator `0x68c40`, the per-frame
update `0x847f0`; addresses below) and from the data of both games
(`effect.dat` is byte-identical in the arcade and Wai Wai Party). They were
then compared with the arcade recording of a PERFECT Play merrily EXTRA
(section 5), which settled the size, the anchor and the lifetime.

## 1. What plays, and where

A mark's note record carries nine small numbers (`s16[0..8]`) and two
colours. The hit effect is:

| field | meaning |
|---|---|
| `s16[1]` | the sprite list the effect draws (14..21 of the skin's `uv.dat`); < 0: no effect |
| `s16[3]`, else `s16[2]` | the effect's clip (an `effect.dat` entry, 4..26) |
| `s16[7]` | the direction of the line clips 25 / 26: 0 none, 1 the rail's way turned 45..314 degrees at random about the view axis, 2 across the rail on screen |
| `s16[5]`, `s16[6]` | a held mark's sparks: their list and clip |
| `color2` | the effect's tint (white on 99 % of marks) |

(`UgccNote`: `fx_list`, `fx_clip` -- already resolved from `s16[3]` / `s16[2]`
-- `fx_dir`, `spark_list`, `spark_clip`, `fx_rgba`.)

### 1.1 When (0x75660..0x75e4c)

* **GOOD, COOL or GREAT** (all three alike): the effect plays from the
  judgement until the mark vanishes -- its window's end (t + 120 ms, a
  SLIDE's + 154), or a sustained mark's end, **+ 4 beats** -- fading out
  over the last half beat. Frame `f = floor((now - judged) / 16.667) - 1` of
  the clip (the judging frame itself shows nothing). A mark resolves once:
  a HOLD when it is released or ends.
* **MISS**: the grey **MISS puff** (clip 2 on list 13, white, added) for the
  same span; an AD-LIB let pass shows nothing.
* A **SLIDE**'s head first flies 128 texels along its arrow's screen angle
  over 50 ms; its effect then plays where the head stopped (its frames
  counted from there). A SLIDE HOLD's does the same from the hold's end.

### 1.2 Where

At the mark's point on the rail, for its whole life -- the recording shows
no move to the window's end (the code's 0x7542c jump did not show). A
sustained mark's effect, once past its end, at the rail's point there; a
SLIDE HOLD's at its end. World size: texels x **0.025** x the mark scale S
(Wai Wai Party's target size option: 1.0, 1.5 or 2.0; 1.0 is the default
and what the arcade recording shows) -- list 14's bursts are 3.2 units
across, a SLIDE's head flies 3.2 units. UGCC draws its marks larger than
the games do; the effects keep the games' size regardless. Camera-facing,
drawn under the marks, **never fogged** (the play draw turns the fog off
before any effect layer, 0x6f654). Every effect is cleared as the end's
banner (PERFECT, FULL CHAIN ...) comes up.

## 2. The clips

Each list is four frames. "Loop" = frames 0 1 2 3 every 2 frames, round and
round; "once" = the same, then frame 3 stays.

| clip | draws | blend |
|---|---|---|
| 4 | the list, looping | alpha |
| 5 | once | alpha |
| 6, 7 | looping, spinning a turn every 7 frames from frame 8 | alpha |
| 8, 9 | once, then stepping 45 degrees a frame (8 one way, 9 the other) | alpha |
| 10, 11 | looping / once, zooming 0.33 -> 1 over 7 frames | alpha |
| 12..15 | 10 / 11 with 8's or 9's spin | alpha |
| 16, 18 | looping, drifting along the direction over 29 frames as it fades out | added |
| 17 | looping, fading and shrinking to half over 14 frames | added |
| 19 | looping, moving one unit and popping (0.75, 1.5, 1, 1.2, 0.75) as it dims to a quarter | added |
| 20, 21 | 8 copies on a ring 64 texels out, clockwise from the top (21 the other way), started 2 frames apart, looping | alpha |
| 22, 23 | the same, each copy playing once | alpha |
| 24 | 8 copies on the ring, all at once, looping | alpha |
| **25** | **7 copies on a line along the direction: 0, +2, +4, +6, -2, -4, -6 world units, started at frames 0, 4, 8, 12, 4, 8, 12, once each** | alpha |
| **26** | **4 copies at 0, +2, +4, +6, started 4 frames apart, once each** | alpha |

The copies of 20..26 are drawn untinted and unfaded (the art's own
colours). What the charts ask for (both games, ~470,000 marks): clip 4 on
85 % of marks; 25 / 26 / 22 on most of the rest (AD-LIBs are all 25 along a
random line; HOLDs 25, SLIDE HOLDs 26); a SLIDE usually 4 or 22.

## 3. Sparks of a held mark (0x847f0)

While a HOLD, SLIDE HOLD or DUAL HOLD is held (until its end): a sparkle
(clip 16, list 18) every 4 frames at the rider, drifting 4 units back along
the rail over 29 frames as it fades. A SCRATCH: a star (clip 18, list 20)
every 6 frames, flung 4 units out to the side at the helix's phase (45
degrees a rail point) and back. A BEAT: two sparks (clip 19, list 21) every
5 frames, at a random point beside the rail with a random size and speed.
Sparks are 0.025 world units a texel (no mark scale), tinted `color2`,
added, on the games' 60 Hz frame grid.

## 4. The pictures

The lists are the **effect skin**'s: `skin/<dir>/img.dat` (a container whose
last entry is the 512 x 1024 sheet: a PNG in the arcade, BNTX in Wai Wai
Party), lists 14..21 at fixed rects, and list 13 on `skin/common`. Which
skin: the player's choice, or the song's own -- the song list's byte after
the preview times in the arcade (`u1[0]`), StageParam+0xe4 in Wai Wai Party
-- mapped to a folder by `boot/skin.dat` (1 BASIC skin1, 2 FLOWER skin2, 3
FIREWORKS skin4 ...; the same in both games; the core: `UgccSong.fx_skin`,
`ugcc_game_fx_skin`). BASIC's are white-to-orange rings (14), rainbow rings
(15), a cyan gear ring (16), a magenta dotted ring (17), a sparkle (18), a
streak (19), a star (20) and a burst into a star (21); other skins replace
14..17 with their theme (flowers, hearts, notes ...).

UGCC plays either those pictures (SELECT MODE's SKIN tab, or Options ->
Display -> Hit effects: the game's pictures; Effect skin: each song's own
or one for all) or its own, drawn by `FxArt.cs` in BASIC's manner, which a
skin can replace (`effects/*.png`, [skins.md](skins.md)). The FEVER / TRANCE
shell of coloured streaks ([screen-effects.md](screen-effects.md) 4) goes
with them: the game's pictures or UGCC's, and none when Hit effects is Off.

## 6. The flare at the rider

Every judgement also flares at the rider (not the mark), one flare at a
time -- a new judgement restarts it (Wai Wai Party `sub_73260`; the kind is
set for every resolved mark, 0x2cc3c): effect.dat clip 29 + the result on
skin/common list 0 -- MISS rect 11 (a soft white disc, 32 texels), GOOD 8 (a
thin green four-point star), COOL 9 (a purple glow with short rays), GREAT
10 (an orange starburst: a yellow core, fine rays, a long cross), each 96
texels -- at **0.03** units a texel, camera-facing, added, drawn after the
marks, spun by a random angle per judgement, following the rider:

| | frames | scale | alpha |
|---|---|---|---|
| GREAT | 12 | 1 -> 2.25 at frame 2 -> 2.75 at 11 | 0.882 to frame 2, -> 0 at 11 |
| COOL | 12 | 1 -> 2 -> 2.5 | 1 -> 0.882 at 2, -> 0 at 11 |
| GOOD | 12 | 1 -> 2 -> 2.25 | as COOL |
| MISS | 20 | 0.25 -> 0.5 | 0.47 -> 0.78 |

On the recording a GREAT's flare is ~125-140 px across for frames 1-6 and
gone ~160 ms after the hit, as the model (frame by frame at 42.667 s, one
frame after the judging frame). The rider's own glow pulses with the beat:
largest on it, half the size before the next (clip 28). The pictures are the
game's (skin/common) or UGCC's, which a skin can replace
(`effects/flare_great.png` ...).

## 5. Checked against the arcade recording

A PERFECT run of Play merrily EXTRA (effect skin BASIC), synchronised by the
stage's chart-timed flashes (video frame n = song ms (n - 974) x 16.667; the
chart's camera reproduces the arcade's view, 52.1 px per world unit at 5.5
s):

* **Size**: a SLIDE's head flies 166.7 px = 3.20 units = 128 x 0.025; a
  CRITICAL's outer ring (list 15) is 2.70 units = 108 texels at 0.025,
  as drawn in the art. S = 1.
* **Blend**: the sheet is straight alpha (the ring lines near-opaque, 5-16 %
  of a cell covered); Wai Wai Party's render state 3 (element mode 0) is
  SrcAlpha / OneMinusSrcAlpha, state 4 (mode 1) SrcAlpha / One (the state
  builder 0x1e7eb0). The recording's orange rings stay orange over the
  white stage flash at 127.9 s: alpha, not added.
* **Lifetime**: the SLIDE rings of the marks at 66.667 and 66.833 s loop
  until about 68.13 and 68.30 s (the model: 68.154, 68.320).
* **Anchor**: the first SLIDE's ring stays at its own rail point past its
  window's end.
* Notes flagged with bit 0 (not only bit 1) are AD-LIBs: hidden, and
  labelled AD-LIB when hit (the games' `flags != 0`).
* **The cascades** (clips 25 / 26 on list 17 after the AD-LIBs, 78.0-78.45
  s frame by frame): the same dotted rings, the same size and brightness,
  copies 2 units apart along random lines, 4 frames apart -- the positions
  differ only by the random directions.

The play field was then sized to the same measure (`PlayfieldRenderer.cs`,
NoteScale 1 = the arcade's): a 32-texel head (HIT, SLIDE, HOLD, SCRATCH,
BEAT, SLIDE HOLD) ~0.62 units across (a SLIDE's diamond 32 px), a 64-texel
one (CRITICAL, DUAL HOLD) ~0.82 (44 px); the approach ring on every mark
from its appearance, 0.5 f + 0.11 units in radius (0.61, shrinking over its
window), white at half alpha; the slide's arrow nine chevrons ~0.28 apart
and an arrowhead ~3 units out; a hold band ~0.3 wide, a DUAL HOLD's two 0.3
at +-0.35; the rider ~0.3 across. A mark takes the chart's own colour where
the chart recoloured it (16 of Play merrily's HITs are cyan).
