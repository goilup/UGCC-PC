# Stage projects: the format and the build

A stage project is a folder of plain JSON files that an author edits, in
beats. `ugcc_build` turns it into the games' own chart files and puts the song
where UGCC-PC lists it. This is step E1 of the stage editor
([chart-editor.md](chart-editor.md)); the editor itself (E2 on) reads and
writes these same files.

```
My Song.ugcproj/
  project.json        the song: title, music, tempo, levels
  charts/easy.json    the notes of each difficulty: easy, normal, hard, extra
  charts/hard.json
  course.json         the course (optional: straight ahead)
  camera.json         the camera (optional: the follow camera)
  stage.json          background, fog, the way's colours (optional)
  audio/song.wav      the music
  art/jacket.png      the jacket (optional)
```

The files are JSON with two allowances for hand-editing: `//` and `/* */`
comments, and a comma before a closing `]` or `}`. A key the build does not
know is reported (a misspelt `"lenght"` would otherwise be silently ignored).

**Beats.** Every time is a beat number, counted from beat 0, which sits at
`offset` milliseconds into the music. Fractions are fine: `10.5` is the
off-beat, `12.25` a sixteenth, `12.3333` a triplet (the build rounds each
note to the nearest millisecond).

## project.json

```json
{
	"format": "ugcproj 1",
	"title": "First Stage",
	"artist": "UGCC-PC",
	"sort": "FIRST STAGE",
	"music": "audio/song.wav",
	"jacket": "art/jacket.png",
	"offset": 0,
	"bpm": 128,
	"preview": { "from": 32, "to": 64 },
	"levels": { "easy": 2, "hard": 7 }
}
```

| key | meaning |
|---|---|
| `title`, `artist`, `sort` | the song list's text; `sort` orders it (default: the title) |
| `music` | the audio file, relative to the project. UGCC plays WAV (PCM or float) and Wai Wai Party's `.wav.opus` |
| `jacket` | a PNG or JPEG, shown square (cut to its central square) |
| `offset` | milliseconds into the music where beat 0 is |
| `bpm` | one tempo for the whole song, a whole number (the games' format has no fractions) |
| `tempo` | instead of `bpm`, tempo changes: `[{"beat": 0, "bpm": 150}, {"beat": 64, "bpm": 160}]`, in beat order |
| `preview` | the stretch the song list plays, in beats |
| `levels` | the level of each difficulty that has a chart file |
| `end` | the beat the stage ends on (default: the end of the music) |
| `genre` | the target game's genre number (default 99: UGCC lists it under CUSTOM) |
| `camera_scale` | Wai Wai Party's per-song camera distance multiplier (1; the games use 1 to 1.4) |
| `se_set`, `fx_skin` | Wai Wai Party's hit sound set (1 to 8) and effect skin (0 none) |

## charts/&lt;difficulty&gt;.json

```json
{
	"notes": [
		{ "beat": 4, "type": "hit" },
		{ "beat": 5, "type": "slide", "dir": "right" },
		{ "beat": 6, "type": "slide", "dir": "left", "dir2": "right" },
		{ "beat": 7, "type": "hold", "length": 2 },
		{ "beat": 10, "type": "critical" },
		{ "beat": 11, "type": "adlib" }
	]
}
```

A note has no position: it sits wherever the course is at its time, and moves
with the course when the course is edited.

| type | input | needs |
|---|---|---|
| `hit` | one press | |
| `slide` | a flick in a direction | `dir` |
| `slide` with `dir2` | DUAL SLIDE: one flick per hand | `dir`, `dir2` |
| `hold` | press and keep holding | `length` |
| `scratch` | keep flicking in changing directions | `length` |
| `beat` | repeated presses | `length` |
| `critical` | both buttons together | |
| `slide_hold` | flick, then hold the direction | `dir`, `length` |
| `dual_hold` | hold both buttons | `length` |
| `multi` | several presses a set number of beats apart (GC1EX's) | `hits`, `spacing` |
| `adlib` | AD-LIB: an invisible HIT; missing it costs nothing but FULL CHAIN | |

| key | meaning |
|---|---|
| `dir`, `dir2` | the direction **on screen**: degrees clockwise from up (0 up, 90 right, 180 down), or `up`, `up-right`, `right`, `down-right`, `down`, `down-left`, `left`, `up-left` |
| `length` | beats |
| `adlib` | `true` makes any note an AD-LIB |
| `flyin` | `true`, or `{"dist": 20, "yaw": 90, "elev": 0, "lands": 1}`: the note flies onto the course from `dist` units away (`yaw`/`elev` in world degrees), landing `lands` beats before its time |
| `appear` | beats the note is on screen before its time (default: the way's length, 8) |
| `color` | `"#rrggbb"` or `"#rrggbbaa"` instead of the type's colour |

**Slides keep the direction they were given.** The games store a slide's arrow
as a vector in the world and show it in whatever direction the camera makes of
it at the note's time, so moving the camera or the course would turn the arrow.
The build therefore solves the vector from the camera every time: the arrow
always points the way `dir` says. (Proved on every slide the three games ship:
`build/slide_solve.exe`, below.)

## course.json

```json
{
	"speed": 7,
	"segments": [
		{ "beats": 16 },
		{ "beats": 8, "turn": 90 },
		{ "beats": 4, "climb": 25 },
		{ "beats": 4, "climb": -25 },
		{ "beats": 16, "turn": -360, "climb": 10 }
	]
}
```

The course starts at the music's start, at `start` (default `[0, 0, 0]`),
heading along +z (`heading` 0; +Y is up), and runs through the segments in
order, then straight on to the end.

| key | meaning |
|---|---|
| `speed` | units per beat (the games: 5 to 9, mostly 6 or 7) |
| segment `beats` | its length |
| segment `turn` | degrees to the right as the rider sees it; negative turns left; `-360` is a full circle left |
| segment `climb` | degrees up; negative dives. A turn with a climb is a spiral; `climb: 360` a loop |
| segment `speed` | units per beat for this segment |
| `points` | instead of segments, the course itself: `[[beat, x, y, z], ...]` |

A segment is sampled every beat and every 3 degrees of turn or climb (the
shipped courses turn under 5 degrees a point).

## camera.json

```json
{
	"keys": [
		{ "beat": 0, "preset": "follow" },
		{ "beat": 16, "preset": "follow", "blend": "params" },
		{ "beat": 24, "preset": "follow", "yaw": -90 }
	]
}
```

Each key is the games' own camera record, in beats. **`blend` is how a key
moves on to the next one**: `cut` holds it until the next key (the default),
`params` turns the distance and angles smoothly into the next key's while
following the rider, `poses` blends the two cameras' positions.

| key | meaning |
|---|---|
| `preset` | the starting values: `follow` (the games' default: distance 20, elevation 120), `near`, `far`, `high`, `low`, `top`, `behind`, `side_right`, `side_left`, `front` |
| `dist` | distance from the target |
| `yaw` | degrees about the vertical, in world terms: a follow camera stays behind the rider when its yaw is the course's heading (0 along +z, -90 after a right turn of 90) |
| `elev` | 90 straight above, 180 level behind, 120 the usual |
| `offset` | `[x, y, z]` from the rider to the point looked at (default `[0, 0, 4]`) |
| `roll` | degrees; 360 over a `params` blend is a full spin |
| `ortho` | `true` for the flat, orthographic view |
| `place` | `follow` (default), `fixed` (frozen at the key's point), `hold` (keep the previous camera), `tripod` (eye fixed, turning to follow), `free`, `free_eye`, `free_target` |
| `target`, `eye` | `[x, y, z]` for the free places |

The presets' yaw is for a course heading along +z: add the course's heading.
(The editor's Camera tab will do that, and offer an automatic follow camera.)

## stage.json

```json
{
	"background": [
		{ "beat": 0, "colors": ["#050510", "#050510", "#102040", "#102040"] },
		{ "beat": 32, "colors": ["#200830", "#401060"], "pulse": true }
	],
	"fog": { "on": true, "density": 0.01, "color": "#000000" },
	"way": { "beats": 8, "ahead": "#00ffff", "passed": "#ffffff" }
}
```

| key | meaning |
|---|---|
| `background` | keys of the background: `colors` one (flat), two (top, bottom) or four (top-left, top-right, bottom-left, bottom-right); `lerp` blends into the next key (default true); `pulse` pulses with the beat |
| `fog` | on, its density (0.01 the usual) and colour |
| `way` | how many beats of the way are drawn ahead, and its colours ahead and passed |

Scenery (the 3D objects) comes with the editor's Stage tab (step E4).

## Building

```bash
build/ugcc_build.exe "examples/First Stage.ugcproj"
```

It reads the project, builds every chart, runs the checks below, and writes
the song to UGCC-PC's own Songs folder (`%USERPROFILE%\AppData\LocalLow\UGCC\UGCC-PC\Songs`;
`-o <folder>` puts it elsewhere; `--check` only checks). UGCC-PC lists songs
from that folder and from a `Songs` folder beside the game, under the genre
CUSTOM, after the game folder's own songs, and plays them under that game's
rules, so a custom song plays like a Wai Wai Party song with a Wai Wai Party
folder and like a GC1EX song with GC1EX's.

```
Songs/First Stage/
  song.ini        the song list entry
  easy.dat        the chart (the games' format: 52-byte header, version 10705)
  easy_ext.dat    its sidecar (the DUAL SLIDE partners)
  hard.dat, hard_ext.dat
  music.wav       the project's music, copied
  jacket.png      the project's jacket, copied
```

Every chart written is read back through UGCC's own chart loader before the
build reports success.

### What the build fills in

Everything the author never types comes from the shipped charts (counted over
Wai Wai Party's 403 base charts and GC1EX's): each note type's sprite and
effect ids and colour (HIT white, SLIDE magenta, HOLD yellow, SCRATCH green,
BEAT cyan, CRITICAL blue, SLIDE HOLD purple, DUAL HOLD orange, the fly-in HIT
cyan), the constant tail fields, the chain numbers, the way's length (8 beats)
and colours, the fog (on, 0.01, black), one black background key, the camera
key at 0 ms, section 7's eight zero bytes, the extension area's blocks, and the
sidecar's end byte. The four timing lists are GC1EX's for the difficulty (its
judge reads its windows from them: Unmute and Limit 0.4 / 0.35 / 0.3 / 0.3
beats from EASY to EXTRA); Wai Wai Party judges by its own fixed windows.

### The checks

An **error** stops the build; a **warning** builds anyway.

| check | | why |
|---|---|---|
| unknown note type, 7 or 8, a slide without `dir`, a sustain without `length` | error | the games crash on a type they do not have; 7 and 8 are invisible |
| two notes on the same millisecond | error | one note per time; chords are CRITICAL, DUAL HOLD and `dir2` |
| a note before the music starts | error | |
| tempo not a whole number, or out of order | error | the format's |
| more than 4,096 course points in the way's window | error | the games draw at most 4,096 |
| a note inside a HOLD, DUAL HOLD, BEAT or SLIDE HOLD | warning | no shipped chart does it |
| a two-hand note during a one-hand hold or scratch | warning | a sure MISS |
| a note less than 1/8 beat after a sustain ends | warning | none of the 403 base charts has one: the hand is still on the button |
| a sustain across a tempo change | warning | the games count its length at the tempo where it starts |
| a DUAL SLIDE's arrows within 45 degrees | warning | the judge cannot tell the hands apart |
| a note off the 1:1 view at its time | warning | the shipped charts keep 99.95 % (Wai Wai Party) and 99.45 % (GC1EX) of notes inside it then |
| no AD-LIB | note | FULL CHAIN needs at least one AD-LIB hit |
| a key the build does not know | warning | a misspelling |

The view is only held at the note's own time: over the 0.75 s before it, 15 %
of Wai Wai Party's shipped notes (26 % of GC1EX's) are outside the 1:1 view
(the camera turns onto them), so that is the games' own style, not a mistake.

## The proofs

- `build/dat_roundtrip.exe <game folder>...`: every chart, `_ext` and `_clip`
  of a game reads into the writer's model and writes back byte for byte (step
  E0).
- `build/slide_solve.exe <game folder>...`: every SLIDE, SLIDE HOLD and DUAL
  SLIDE partner of a game is taken at the direction the game shows it, solved
  back into an arrow vector and projected again. All 510,969 arrows of Wai Wai
  Party (335,735), GC1EX (28,054) and GC4 MAX (147,180) come back within 0.031
  degree, 99.9 % within 0.01 (the game's projection is float arithmetic; the
  judge's sectors are 45 degrees wide). The shipped vectors themselves lie in
  the camera's image plane (99.1 % of Wai Wai Party's within 1 degree), as the
  solver puts them.
- `build/core_test.exe <Songs>/<song>/<diff>.dat`: autoplays a built chart at
  several frame rates; the example's EASY and HARD are PERFECT.

## The example

`examples/First Stage.ugcproj` uses every note type, a course with turns, a
climb, a dive and a spiral, camera blends and background keys. Its music and
jacket are synthesized (no audio is shipped):

```bash
python tools/make_test_song.py "examples/First Stage.ugcproj"
```

```bash
build/ugcc_build.exe "examples/First Stage.ugcproj"
```
