# Sound packs

A sound pack is a folder of hit sounds with a name and an icon. Packs show
on SELECT MODE's SOUND tab beside the game's own sets (each with its icon),
and under Options -> Audio -> Hit sounds.

## Making one

1. Options -> Audio -> **Write the built-in sounds out as a sound pack**.
   This writes a folder called "My sounds" into the SoundPacks folder beside
   UGCC-PC.exe (or into UGCC-PC's data folder when that one cannot be
   written): `pack.ini`, `icon.png`, UGCC's sounds and a README.
2. Change the sounds you want to change; delete the ones you do not (UGCC's
   own plays for a sound a pack leaves out). Draw your own `icon.png`.
3. Pick it on the SOUND tab. Options -> Audio -> **Open the sound packs
   folder** opens the folder; a pack can be shared by zipping its folder.

## The folder

| file | |
|---|---|
| `pack.ini` | `Name = ...` (what the list shows; else the folder's name), `Author = ...` |
| `icon.png` | its icon in the list: square, any size, transparency is fine. Without one UGCC draws a badge with the name's initials |
| `hit.wav` | a HIT |
| `critical.wav` | a CRITICAL |
| `slide.wav` / `dual_slide.wav` | a SLIDE / a DUAL SLIDE |
| `adlib.wav` | an AD-LIB (only when it is hit) |
| `beat.wav` | each tick of a BEAT run |
| `hold.wav`, `slide_hold.wav`, `dual_hold.wav`, `scratch.wav` | the runs (looped for as long as the mark lasts) |
| `tap_left.wav`, `tap_right.wav` | a press that hits no mark (optional) |

WAV: 8/16/24/32-bit PCM or 32-bit float, any rate, mono or stereo (mixed to
mono).

## How a pack plays

The marks' sounds are put together into one track at the marks' own times,
which plays with the music (so they are never late) and is muted by a miss
until the next hit -- the way the arcade's hit track works. On the arcade's
data the song's own hit track (`_SHOT.wav`) plays as well. The taps sound
when a press hits nothing, but not within 200 ms of a judgement nor after a
MISS until the next hit -- the games' free-tap rules.

Packs are looked for in `SoundPacks/` beside UGCC-PC.exe and in
`%USERPROFILE%\AppData\LocalLow\UGCC\UGCC-PC\SoundPacks` (Linux:
`~/.config/unity3d/UGCC/UGCC-PC/SoundPacks`); a folder is a pack when it
holds `pack.ini`. The code: `SoundPacks.cs`, `SynthHits.cs`, `HitSounds.cs`.

## The icons of the lists

SELECT MODE's ITEM, SKIN and SOUND tabs show the games' own icons from their
`2d_boost` folders -- `item/` and `item_small/` by the item's key, `skin/` by
the effect skin's `skin.dat` key, `se/` by the sound set's `se.dat` key
(GC4MAX's 25 sets, Wai Wai Party's 8 and its DEFAULT) -- each a 256 x 128
sheet whose left square is the icon. Where a game has none (GC1EX's sound
set, UGCC's SKIN and NONE choices) UGCC draws a badge (`Icons.cs`).
