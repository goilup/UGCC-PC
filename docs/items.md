# Play items

The items are picked on SELECT MODE's ITEM tab, as in the games. The rules
are Wai Wai Party's, read from its code (`main`, addresses below) and both
games' `boot/item.dat`; the arcade's executable was not read, and its items
are taken to work the same (the data formats and item ids are the same, and
Wai Wai Party inherits the arcade's code). What UGCC implements:
`PlayItems.cs` (the lists, what a play gets), `core/src/judge.c` and
`core/src/items.c` (the judge and chart items), `PlayfieldRenderer.cs`,
`GameMain.cs` (the camera), `Hud.cs`, `HitSounds.cs`.

## 1. Which items

`boot/item.dat` records: u32 id, name, display name, u8 A, u8 B, u32 C,
the Japanese and English descriptions. In Wai Wai Party **A** is the menu
class, **B** = owned from the start, **C** = the price in GC.

* **The arcade** (one byte of properties): one item a play. GC1EX's 16 records:
  NONE, SAFE, EASY TARGET, MUSIC PLAYER, MIRROR, NO WAY, REVERSE, HIDDEN,
  SUDDEN, JUST, STEALTH, SUPER SAFE, NOTHING, IMPOSSIBLE (and EXP BOOSTER /
  MAX BOOSTER, which only change the arcade's currency: not offered).
  GC4MAX's 22 add ALONE (multiplayer only: not offered), ONE HAND, PERFECT
  PLAYER, NO INFO, BREAK and VISIBLE ("shows a hint marker on AD-LIB
  point"); UGCC offers them when the game's `boot/item.dat` has VISIBLE, and
  all of them with no game data.
* **Wai Wai Party** (22): one **slot item** (A = 1: NONE, SAFE, EASY TARGET,
  SUPER SAFE, ONE HAND, PERFECT PLAYER, BREAK, VISIBLE) and any of the free
  **on / off items** (A = 2: MIRROR, NO WAY, REVERSE, HIDDEN, SUDDEN, JUST,
  STEALTH). Switching one on switches off: MIRROR / REVERSE each other, NO
  WAY / NOTHING each other, HIDDEN / SUDDEN / STEALTH the other two
  (.rodata 0x508220). MUSIC PLAYER, NO INFO and ALONE (A = 3) became options;
  NOTHING, IMPOSSIBLE and the boosters (A = 0) are not offered. UGCC has
  Options -> Gameplay -> "Auto song playback" (MUSIC PLAYER) and "Show game
  info" (off = NO INFO) for both games.

No item changes the mark scale, the gauge or the scoring formulas, and every
play is recorded (the game keeps a per-item record too). The judge effects
the 3DS port's docs gave ids 11 / 13 / 17 are the versus mode's "Wai Wai
Star" effects, not items.

## 2. The judge

* **JUST** (and IMPOSSIBLE): anything but a GREAT is a MISS (per side, right
  after the grading; 0x340a4, 0x34358).
* **SAFE / SUPER SAFE**: the first 10 / 20 MISSes of the song become GOODs
  (an AD-LIB's MISS neither turns nor counts); after JUST, so SAFE + JUST
  turns JUST's MISSes back (func_345b0 0x346ec..0x347d8). The HUD counts
  the uses left.
* **BREAK**: 10 MISSes (AD-LIBs aside) count down; 2 s (120 frames) after
  the 10th the play is cut (0x54074..0x54110), judged on its gauge then.

## 3. The chart: EASY TARGET and ONE HAND

As the chart is read (0x4feac..0x50300), after the judge windows are worked
out from the chart's types -- a SLIDE turned HIT keeps the SLIDE's window:

| chart | EASY TARGET | ONE HAND |
|---|---|---|
| SLIDE | HIT | -- |
| SCRATCH, BEAT, SLIDE HOLD, DUAL HOLD | HOLD | DUAL HOLD: HOLD |
| CRITICAL | -- | HIT |
| DUAL SLIDE | one CRITICAL | one SLIDE (the first arrow) |

AD-LIBs, colours and hit effects stay. (The game then skips its all-GREAT
850,000 snap, so a PERFECT may be out of reach there; UGCC's sums reach it.)

## 4. The picture

* **MIRROR**: the whole picture mirrored left to right (the projection's x
  row and the play field's 2D layer negated, 0x842a8..0x845e8); **REVERSE**:
  turned 180 degrees. The stick is mapped back (the direction pushed as
  seen: mirrored 1-3, 4-6, 7-9; reversed d -> 10 - d). The HUD's layout is
  mirrored (each element's box x' = W - x - w, REVERSE y too) but reads
  normally.
* **HIDDEN**: a mark (head, ring, band, beat train, scratch helix) vanishes
  0.2 s before the rider; **SUDDEN**: appears 0.5 s before; **STEALTH**
  (NOTHING, IMPOSSIBLE): no unjudged mark shows. No fades. The hit effects
  still play.
* **NO WAY** (NOTHING): no rail.
* **VISIBLE**: an AD-LIB shows the approach ring of a normal mark (even
  under HIDDEN / STEALTH).
* **NO INFO**: no score, gauge, item or judgements.

## 5. The sound: MUSIC PLAYER and PERFECT PLAYER

Not autoplay: the player is judged as ever. The marks' sounds play at the
chart's times instead of on the player's hits (0x849c0..0x84b58); PERFECT
PLAYER plays the AD-LIBs' sound at their times too. The arcade's hit track
is never muted.

## 6. The HUD

The slot item's icon (`2d_boost/item_small/<name>` in Wai Wai Party,
`2d_boost/item/<name>` in the arcade), 32 x 32 centred at (el48.x - 19,
el48.y + 10), and for SAFE / SUPER SAFE / BREAK the uses left at (el48.x +
21, el48.y); layout element 48 is at (403, 120) of the 720 x 1280 frame
(mirrored (301, 120), reversed (301, 1136)). The on / off items get no icon.

## Open

The JUST GREAT's own popup (effect clip 81) is not drawn; the arcade's
executable, its menu order and whether a BREAK-cut play counts as failed
were not read.
