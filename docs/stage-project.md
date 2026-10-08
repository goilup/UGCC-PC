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
  stage.extra.json    a difficulty's own stage, instead of stage.json (optional;
                      likewise course.<difficulty>.json, camera.<difficulty>.json)
  audio/song.wav      the music
  art/jacket.png      the jacket (optional)
```

A difficulty's own `course`, `camera` or `stage` file stands for that
difficulty in place of the song's (an import makes them where the game's charts
differ: [Importing a game's song](#importing-a-games-song)). The editor's
COURSE & CAMERA and STAGE tabs edit the ones of the difficulty shown.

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
| `sections` | the song's parts, `[{"beat": 0, "name": "intro"}, ...]` (the editor finds them; the course and camera help uses them) |
| `end` | the beat the stage ends on (default: the end of the music) |
| `genre` | the target game's genre number (default 99: UGCC lists it under CUSTOM) |
| `camera_scale` | Wai Wai Party's per-song camera distance multiplier (1; the games use 1 to 1.4) |
| `se_set`, `fx_skin` | Wai Wai Party's hit sound set (1 to 8) and effect skin (0 none) |
| `target` | what the stage is made for: `"games"` (the default: the real games' limits hold -- their budgets, their model sizes -- so it can go to Wai Wai Party and the arcade), or `"ugcc"`: made for UGCC only, where those limits are notes and bigger models and scenes are allowed; such a stage is never exported to the real games |
| `shot` | each chart's **hit track** (the arcade's `SHOT.wav`: every note's sound in one track that plays with the music and is muted by a miss until the next hit), `{"hard": "make", "extra": "audio/extra_shot.wav"}`: `"make"` is rendered from the chart by the stage editor after each build (`ugcc_build` leaves it out), a file is the author's own (copied into the song). A chart without one plays the player's chosen hit sounds |
| `shot_sounds` | the sound pack a `"make"` hit track is rendered with (default: the skin's sounds) |
| `imported` | (an import) where the project came from: `{"game": "arcade", "song": 1, "short": "merrily", "style": "standard"}`; kept, not used by the build |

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
| `length` | beats, along the tempo map: the note ends where the timeline shows it, across a tempo change too (the build gives the games their own count, at the tempo where it starts) |
| `adlib` | `true` makes any note an AD-LIB (the games play every AD-LIB as a tap: a length or arrow it has is kept, not played) |
| `flyin` | `true`, or `{"dist": 20, "yaw": 90, "elev": 0, "lands": 1}`: the note flies onto the course from `dist` units away (`yaw`/`elev` in world degrees), landing `lands` beats before its time; it sets off as it appears (`appear` beats before its time), as the games' HIT-2 marks do |
| `appear` | beats the note is on screen before its time (default: the way's length, 8); `0` shows it only at its time (GC4 MAX's "ghost" notes) |
| `color` | `"#rrggbb"` or `"#rrggbbaa"` instead of the type's colour |
| `fake` | `true`: a **fake note**, not judged and not counted -- scenery that looks like the note (below) |
| `bounces` | a fly-in that **bounces** in (GC4 MAX's BOUND notes): this many whole hops along the way it flies in, then part of one, landing on the note at its time; `0` (the default) flies straight in |
| `bounce_at` | where it bounces from, as the games store it: that much of the fly-in's distance out (`0` on the note, `1` where it flies in from; above 1 counted down from 2, so the games' default `1.4` is `0.6`); -1 to 3 |

An import keeps what the game's notes have beyond these, and the editor keeps
it through its saves:

| key | meaning |
|---|---|
| `look` | the note's nine sprite and effect ids where they are not its type's (the editor drops them when the note is made another type) |
| `fx_color` | the colour of its hit effect |
| `flags` | the game's AD-LIB flags where they are not 0 or 2 |
| `guide` | the guide line to the note: `false` on a MULTI without it, `true` on a slide or a note without a fly-in that has one |
| flyin `from`, `line` | the fly-in sets off `from` beats after the note appears; `line`, its guide line |
| `arrow` | `[length, yaw, elevation]`: the note's own arrow as the chart has it, where the games use more of it than the build makes -- a slide's (its fly-in path and guide line in 3D; used while it still points `dir` on screen, else the build finds one that does), a guide line's on a note without a fly-in, a MULTI's |
| `flag_18` | the chart's flag 18, kept as it is (the arcade copies it into a judge field nothing reads: no effect) |
| `spin` | a MULTI's turn (the chart's g4f; the build's 112.5 when not given) |
| `partner` | a DUAL SLIDE's second arrow's own values where they are not the note's: `arrow` (always), `look`, `color`, `fx_color`, `appear`, `flyin`, `from`, `lands`, `guide`, `length`, `bounces`, `bounce_at`, `flag_18` (the editor drops them when the note stops being a DUAL SLIDE) |

A chart file can also have, beside `"notes"`: `"timing"`, the chart's own four
timing lists (`[[ms, kind, value], ...]` each, instead of the build's), and
`"tempo_ms"`, the chart's own BPM records (`[[ms, bpm], ...]`: a chart whose
tempo is not the song's, as GC4 MAX's "floor" EXTRA), and `"ends"`, the chart's
own ends in seconds where they are not the project's end -- `{"song": ..., "rail": ...,
"course": ...}`: the song's (where the play ends; a difficulty may end apart from
the others), the rail's, and the course's (mostly a few seconds before the song's:
the stage fades out after it, and the way's last stretch is drawn from it). Numbers a float cannot
hold as a decimal (NaN, infinities) are written `"f32:<hex bits>"`.

**Fake notes** are a gimmick the shipped charts play with: something that
looks like a note and is not one. The build leaves a fake note out of the
judged notes and puts stage objects in the scene instead: a model of the
note's shape (a ring; a slide's diamond and arrow, turned to its `dir`; a
CRITICAL's gear) in the note's colour, at the course where the note would be,
the size of a real one (0.62 units across, 0.82 for a CRITICAL), turned to
face the camera every moment as the games' marks do, with the approach ring
shrinking onto it; from the note's `appear` to its beat. The models are
UGCC's own (`ugcc_fake_*`), written with the song. A fake note draws in UGCC
and in the games alike: it is ordinary scenery.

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
| `extend` | `false`: the points are the course as they are (an import's: no point added at the start or the end, two at one beat kept) |

A segment is sampled every beat and every 3 degrees of turn or climb (the
shipped courses turn under 5 degrees a point).

## camera.json

The camera is **shots** (what the editor's COURSE & CAMERA tab makes) or,
for full control, the games' own **keys**.

```json
{
	"shots": [
		{ "beat": 0, "shot": "follow" },
		{ "beat": 32, "shot": "high", "blend": 2 },
		{ "beat": 48, "shot": "spin" },
		{ "beat": 52, "shot": "side_right", "blend": 2, "dist": 24 }
	]
}
```

A shot lasts until the next one. `blend` is beats of turning into the shot
from the one before (0, the default: a cut). A shot **turns with the course**:
its yaw is from behind the rider and its target offset points along the
course, so a follow shot stays behind the rider through every turn and
spiral (the build puts a key every beat along the course's heading).

| key | meaning |
|---|---|
| `shot` | `follow` (the games' default: distance 20, elevation 120), `near`, `far`, `high`, `low`, `top`, `behind`, `side_right`, `side_left`, `front`, `spin` (a follow shot rolling a full turn over its length), `tripod` (the eye left where the shot starts, turning to follow the rider), `fixed` (the whole view left where it starts), `free` (`eye` and `target` given) |
| `blend` | beats of turning into this shot |
| `course` | false: yaw and offset in world terms instead (default true; false for `free`) |
| `dist`, `yaw`, `elev`, `roll`, `offset` | the shot's own numbers instead of its kind's: as for keys below, `yaw` from behind the rider |
| `spin` | degrees of roll over the shot (the spin shot: 360) |
| `target`, `eye` | `[x, y, z]` for a free shot |

A project with no camera.json gets one follow shot, turning with the course.

**Keys** instead:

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

A key's yaw is in world terms: for a course heading along +z; add the
course's heading (shots do that themselves).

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
| `fog` | on, its density (0.01 the usual) and colour; `keys`, the fog over the song: `[{"beat": 32, "on": true, "density": 0.05, "color": "#401060", "blend": true}]`, each from its beat on, `blend` fading into the next key (Wai Wai Party's fog track; the arcade keeps the stage's fog) |
| `way` | how many beats of the way are drawn ahead, and its colours ahead and passed; `keys`, how far ahead over the song: `[{"beat": 36, "beats": 0}, {"beat": 40, "beats": 8}]` -- 0 hides the path, a gimmick the games use (55 of Wai Wai Party's way keys) |
| `objects` | the scenery (below) |
| `effects` | screen effects: `{ "beat": 32, "effect": "rays", "color": "#ffffff4c" }`; `effect` off, spokes, bands, spectrum, rings, rays, wheel or arcs, each until the next |
| `particles` | particle spawners: `{ "beat": 0, "mode": "scatter", "sprite": 3, "every": 0.5, "life": 8, "drift": [0, 0, 0], "size": 120, "color": "#ffffff7f" }`; `mode` off, scatter, grid or circle; `sprite` one of the game's five particle pictures; `every` and `life` in beats |
| `particle_spread` | how far round the rider the particles are spread |
| `models` | the author's own models (below) |

What an import adds (the game's stage as it is; the editor shows it and keeps
it, and edits the rest):

| key | meaning |
|---|---|
| `scene` | the game's own scene objects, each `{"model", "pos", "scale", "rot", "rgba", ... "vis", "move", "size", "turn", "colors"}`: its transform and its key channels (`[[beat, loop, interp, values...], ...]`), `parent`, `b` and `tag3` as the chart has them, and the editor's `hidden` (`true`: kept, so what moves with it still moves, but never drawn). Built before the author's `objects`; the STAGE tab edits them |
| `table_b` | the scene's second name table, when it is not the one empty name |
| background `grid` | the 3 x 3 background (the arcade's and Wai Wai Party's): `{"b": 1, "colors": [five]}` -- the centre, top, bottom, left and right middles, drawn when `b` is 1 (most official songs; with 0 the four corners only) |
| way `start` | `false`: no way record at beat 0 (the game's first is later) |
| way key `tint`, `tint_b` | the rider's tint from that key on |
| particles `res`, `a` | a spawner whose picture is not one of the five sprites, and the record's flag |

**Scenery.** Every object is a model: one of the game's own, by its name (the
`model/<name>.tumo` files; nothing is copied, so the stage plays for anyone
who has the game, and the DLC when it names a DLC model), or one of the
author's own. The game's names below stand for ones picked from the editor's
library:

```json
"objects": [
	{ "name": "pillars", "model": "<a model>", "at": 0, "every": 2, "until": 31,
	  "offset": [12, 0, 0], "mirror": true, "pulse": 0.15, "near": [16, 4] },
	{ "model": "<another model>", "pos": [0, 40, 300], "scatter": 24, "spread": [200, 40, 200], "seed": 3, "spin": 30 }
]
```

| key | meaning |
|---|---|
| `model` | the game's model |
| `at` | a beat on the course: the object stands where the rider is then (else `pos`, `[x, y, z]` in the world) |
| `every`, `until` | a copy every so many beats, to that beat |
| `offset` | from the rider at that beat: right, up, ahead |
| `mirror` | also on the other side |
| `face` | turned to the course's heading (default: on the course) |
| `scale`, `rotate` | a number or `[x, y, z]`; pitch, yaw, roll in degrees |
| `color`, `wire`, `hue`, `nofade` | its colour; drawn as lines; the colours cycling on the beat; not faded at the course's end |
| `show`, `near`, `fade` | visible from, to (beats); visible this many beats before and after its own beat; fading out from, to |
| `pulse`, `spin`, `bob` | bigger by this much on every beat; degrees a beat about its up axis; up and down this far |
| `scatter`, `spread`, `seed` | (in the world) this many copies scattered round `pos`, over this much |

The behaviours become the scene's own key channels: the build writes what the
games read (section 9 of the chart).

**The author's own models** are files in the project, named in `"models"`;
an object names one as it names one of the game's:

```json
"models": [
	{ "name": "spiral", "file": "models/spiral.obj", "scale": 2, "up": "y", "mirror": false, "tag": "3fa2" }
],
"objects": [ { "model": "spiral", "at": 16, "every": 8, "until": 64, "spin": 45 } ]
```

| key | meaning |
|---|---|
| `name` | what objects call it: 1 to 25 letters, digits, `_` or `-` |
| `file` | the model, in the project folder: `.obj` (faces and `l` lines), `.gltf` / `.glb` (glTF 2.0: every mesh of the scene with its nodes' transforms; triangles, strips, fans, lines), or a `.tumo` |
| `scale` | its size, times this |
| `up` | `"z"` for a model made Z-up (Blender's export usually turns it Y-up already) |
| `mirror` | flipped left to right |
| `tag` | four hex digits the editor gives it, kept so its name in the game stays the same |
| `colors`, `triangles`, `pixels`, `sides` | a **picture** (a `.png` file): at most this many colours (2 to 32, default 16), triangles (default 5,000, both sides counted) and pixels across (default 128); `"sides": 1` makes it one-sided (default 2) |

The build makes each model an object uses into the games' own format (a
`.tumo`: positions welded, triangles and line segments, the edge list for the
wireframe look) and writes it beside the charts as `model/u<tag>_<name>.tumo`,
a name no game model has; UGCC looks for a stage's models there first. A
stage model is unlit and one colour (its object's): textures, vertex colours,
normals and points are left out, with a note.

A **picture** (a `.png` as the model's `file`; its name at most 22 letters) is
made into one flat model per colour, `model/u<tag>_<name>_1.tumo` and on: the
picture cropped to its pixels at least half opaque, scaled down (area
averaged) and its colours reduced (median cut, no dithering) until its
rectangles fit `triangles` -- the largest size first, then the most colours.
Each colour's pixels are covered by rectangles (the fewer of the two scan
orders), a 50th of a pixel wider so no crack shows where they meet, in one
plane that reads as the file does from behind it (looking along +z, the way
a course runs; the stage's right is -x), the longer side 10 units x `scale`;
`"sides": 1` keeps only that front. An object that names the
picture is placed as one object per colour, each that colour times the
object's `color`. The games cannot texture a stage model (GC4 MAX and Wai Wai
Party load a model's pictures only for the player's avatar), so this is how a
picture reaches them.

The checks against the real games (`target` decides whether they are errors
or notes):

| check | |
|---|---|
| more than 65,535 vertices in a model | error: the games number a model's vertices in 16 bits (UGCC does not mind) |
| more than 30,449 (the biggest shipped model) | warning: not proven on the games |
| more than 5,000 | note |
| the stage's own models over 2 MB as `.tumo` (1 MB) | error (warning) |
| a model more than 2,000 units across | warning: the games draw nothing past 1,000 from the camera |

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
  hard_shot.wav   a chart's hit track ("shot"), named in song.ini (ShotHard = ...)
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
| a DUAL SLIDE's arrows within 45 degrees | warning | the judge cannot tell the hands apart |
| the camera's elevation blending through straight above or below the rider | warning | the picture turns over |
| a note off the 1:1 view at its time | warning | the shipped charts keep 99.95 % (Wai Wai Party) and 99.45 % (GC1EX) of notes inside it then |
| no AD-LIB | note | FULL CHAIN needs at least one AD-LIB hit |
| a key the build does not know | warning | a misspelling |
| the scene: models over 32; objects over 700, 1,700 and 2,904; keys over 20,000 and 47,137 | warning | the shipped stages' envelope (2,904 objects and 47,137 keys: Wai Wai Party's biggest) |
| the scene: models over 53, objects over 2,955, keys over 110,135 | error | past the biggest stage any game ships (the arcade's) |
| a model not in the game (an export) | error | the game has nothing to draw |
| a model only in a DLC pack (a Wai Wai Party export) | warning | the stage needs that pack |

The view is only held at the note's own time: over the 0.75 s before it, 15 %
of Wai Wai Party's shipped notes (26 % of GC1EX's) are outside the 1:1 view
(the camera turns onto them), so that is the games' own style, not a mistake.

## Importing a game's song

Any song of the game folder UGCC-PC has open -- the arcade's (GC1EX, GC4 MAX
...) or Wai Wai Party's, Standard or Active -- can be made into a stage project,
to change it or to see how it is made:

- in the editor: the start page's **From a game's song...** (a list to search;
  Shift+click imports a song again as a new project, a plain click opens the
  earlier import), into the editor's Projects folder;
- `build/ugcc_build.exe --import "<the game folder>" --song <id or short name> [--style 1] -o <projects folder>`.

What comes over is everything the game plays and shows: every chart of the
style (each note's time, type, AD-LIB, sustain, the slide's direction on
screen, the fly-in, the colour, the sprite and effect ids, the appear time),
the course as the chart's own points, the camera as its own keys, and the stage
-- background (and Wai Wai Party's 3 x 3 grid), fog and way tracks, the rider's
tint, screen effects, particles and every scene object with its key channels --
plus the levels, the preview, the end, `camera_scale`, `se_set`, `fx_skin`, and
the jacket (a PNG, by the editor). Times become beats on the chart's tempo
(beat 0 at 0 ms); the song's course, camera and stage are the ones most of its
charts share, and a chart that differs gets its own `<file>.<difficulty>.json`.
The music and the arcade's hit tracks are named where they are in the game
folder, not copied: the project plays only where that folder is.

In the editor an imported project is a project like any other: the charts are
edited as usual; the course's points and the camera's keys are edited point by
point and key by key, and those not changed are written back exactly as read
(shaping a new course or camera replaces them); the stage tab edits the
background, fog, way, effects and particles and adds objects beside the game's
scene, which is kept as it is. The COURSE & CAMERA and STAGE tabs show tabs for
the difficulties when some have files of their own.

## Exporting to the real games

```bash
build/ugcc_build.exe "examples/First Stage.ugcproj" --export "<the game folder>" --song <id> -o exports/wwp
```

puts the stage **in place of** one of a game's songs (`--song` lists the ones
that can be replaced when its id is not one). The editor's EXPORT tab does the
same (when UGCC-PC runs with `-realexport`: it is off in the editor until it
has been confirmed on a Switch and a cabinet), and adds the jacket and the
arcade's hit track. A stage made for UGCC only (`"target": "ugcc"`) is refused.
The stage's own models and the fake notes' go into `model/` beside the game's
(under names no game model has).

| | Wai Wai Party (Switch) | the arcade (GC1EX, GC4MAX ...) |
|---|---|---|
| goes under | `<out>/atmosphere/contents/0100EB500D92E000/romfs/` (Atmosphere's LayeredFS: copy `atmosphere` to the SD card) | `<out>/data/` (copy over the game's data folder) |
| charts | every chart slot the song has, `_1` (Standard) and `_2` (Active), gzipped, version 10705 | every slot, the game's newest chart version (GC1EX 10501, GC4MAX 10705) |
| sidecars | `_ext` (the DUAL SLIDE partners), `_clip` (below) | the same, not gzipped |
| music | Nintendo Opus: 48 kHz stereo, CELT 20 ms frames, 320 bytes CBR, pre-skip 120 -- every shipped BGM's format | `<bgm>_BGM.wav`: PCM16 44.1 kHz stereo |
| hit track | (none: the game's sound sets) | `<bgm>[suffix]_SHOT.wav` per file the song names, the hit sounds of its chart (the editor renders it) |
| jacket (optional) | `<asset>_menu.bntx`: 512 x 512 BC7, the English one and the other | `<short>_menu.dds`: the 512 x 256 atlas with the jacket at 160, 48 and 28 pixels; the title and artist pictures it also holds are left blank |

The song's list entry is not changed: the song select keeps its title, artist,
levels, preview and (Wai Wai Party) camera distance multiplier -- the export
warns when that multiplier is not the project's `camera_scale`. A difficulty
the song has and the project lacks gets the project's nearest (a warning).
A song from a Wai Wai Party DLC pack cannot be replaced: the pack is an archive
of its own, out of the LayeredFS folder's reach.

**The `_clip` written is empty** (no objects): the game refuses a bitmap whose
object count is not the chart's and then tests every object's bounds itself --
what it does for every song with a camera distance over 1, 102 of the 144 base
songs (the 3DS research: `stage.md` 3.4, `render-stage.md`). A bitmap of our
own would only save that test, and a frame wrong would hide an object; leaving
the file out would let the replaced song's own bitmap cull the new scene.
(Measured on 71 shipped bitmaps: a scene object's row is its visibility window
cut to a frustum test looser than the 9:16 frame, and objects without a model
are always 1.)

Not yet: adding a song of its own (a new song list record, new ids: unknown
how the games treat them), the title pictures, and the confirmation on a
Switch and a cabinet.

## The proofs

- `build/dat_roundtrip.exe <game folder>...`: every chart, `_ext` and `_clip`
  of a game reads into the writer's model and writes back byte for byte (step
  E0).
- `build/import_roundtrip.exe <game folder> [--style 1]`: the import. Every
  song of a game is imported, read back, built, and each chart built is
  compared with the game's own, section by section: everything the game plays
  and shows comes back the same for all 7,226 charts of GC4 MAX (710 songs,
  2,272 charts), GC1EX (237, 740) and Wai Wai Party Standard and Active (602,
  2,408 and 1,806). It also prints each game's biggest scene (the build's
  limits above).
- `tools/editor_resave/run.ps1 <game folder> [-Style 1]`: the editor's own
  reading and writing (StageProject and its models, compiled outside Unity) on
  every import: each project read and saved again with every course, camera
  and stage written from the editor's models, then built and compared with the
  game's charts as above -- the same for all 7,226.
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
- `build/media_write.exe <folder>...`: the export's media writers against the
  games' own files. Every one of Wai Wai Party's 674 jacket and title-card BNTX
  files is rewritten byte-identical by the BNTX writer (the Tegra layout undone
  and redone the same), every one of GC1EX's 560 uncompressed DDS by the DDS
  writer; BC7 (mode 6) re-encodes them at 43 dB PSNR on average (34 at worst);
  the Nintendo Opus written from a song's music has the shipped header, 320-byte
  packets throughout and decodes in time with the source (lag 0); the resampler
  goes 44.1 -> 48 -> 44.1 kHz at 41 to 64 dB SNR.
- `build/level_fit.exe <game folder>...`: the level model (core/src/difficulty.c,
  the editor's suggested level) fitted on each game's Standard charts and their
  listed levels, and checked by fitting on the songs of even ids and rating the
  odd ones (and back): within one level of the list for 90 % of Wai Wai Party's
  2,408 charts, 92 % of GC1EX's 740 and 86 % of GC4MAX's 2,263; off by 0.7, 0.7
  and 0.8 on average.
- `build/tumo_roundtrip.exe <folder>...`: the model writer. Every one of the
  8,050 distinct `.tumo` files of Wai Wai Party (base, update, DLC), GC1EX and
  GC4MAX reads into the lossless model and writes back byte for byte; and the
  shipped models confirm what a new model is written to: the edge list is the
  unique edges of the faces (8,257 of 8,259 objects), a layer's index count 3 a
  triangle, 6 a quad, 2 a segment (all), the box's fourth values the corners'
  lengths (all but the all-zero boxes).
- `build/model_import.exe [<folder>...]`: the import. Small `.obj`, `.gltf`
  (a data: buffer, a node's transform) and `.glb` (a line strip, mirrored)
  models come out of the stage loader with the counts and bounds written; and
  every shipped model with faces or lines (6,807 of Wai Wai Party's, 1,107 of
  GC1EX's) goes the import's way -- read as a mesh, welded, written anew -- and
  comes back with the same triangles and segments.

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
