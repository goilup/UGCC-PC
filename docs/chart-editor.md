# The stage editor: research and design

Status: branch `chart-editor`, 2026-10-02. Steps E0 to E7 are built
(section 13; the editor: [stage-editor.md](stage-editor.md)). E5's last
condition is the player's: the exports played on a Switch and on a cabinet;
until then they are off in the editor.

A "stage" in Groove Coaster is the whole thing a song plays as: the notes,
the course the avatar rides, the camera, the 3D scenery, the colours and
effects, the music and the song's entry in the song list. The aim is an
editor that makes a stage as easy to build as possible, and writes files
that play in UGCC-PC and can also be dropped into the real games: Groove
Coaster: Wai Wai Party!!!! on Switch and the arcade releases (GC1EX,
GC4MAX).

Part 1 is what we know about the formats and rules, condensed from the
3DS project's reverse-engineering notes (`D:\WWP\3ds\docs`: chart-format,
chart-sections, marks, note-looks, game-rules, camera, stage, tumo,
safe-geometry, audio, assets) and UGCC's core, with new corpus counts taken
for this document. Part 2 is the editor. The screen mockups are on the
canvas linked at the end.

Tags, as in the 3DS docs: **CODE** read from the game's binary, **STAT**
counted over the shipped files, **GUESS** inferred and not yet proven.

---

# Part 1: what a stage is made of

## 1. The files

| | Wai Wai Party (Switch) | Arcade (GC1EX, GC4MAX) |
|---|---|---|
| chart | `stage/data_gz/sw_<song>_<diff>_<1\|2>.dat.gz` | `data/stage/ac_<song>_<diff>.dat` |
| partner lane, misc | `..._ext.dat.gz` | `..._ext.dat` |
| visibility bitmap | `..._clip.dat.gz` | `..._clip.dat` |
| difficulties | `easy`, `normal`, `hard`, `mas`; `_1` Standard controls, `_2` Active (motion) | `easy`, `normal`, `hard`, `ex` |
| music | `stage/sound/<bgm>_bgm.wav.opus` (Nintendo Opus, one track) | `stage/sound/<bgm>_BGM.wav` + `<bgm>_SHOT.wav` (PCM16 44.1 kHz) |
| jacket, title card | `stage/2d/<asset>_menu.bntx`, `_start.bntx` (BC7, Tegra swizzle) | `stage/2d/<short>_menu.dds`, `_start.dds` |
| song list | `boot/stage_param.dat` | `boot/stage_param.dat` (another layout per version) |
| scenery models | `model/<name>.tumo` | `data/model/<name>.tumo` |

**One chart format serves both games.** It is big-endian and sectioned.
The Switch copy is just gzipped (the community converter gzips arcade
files verbatim and they play). The header is 52 bytes with version 10705
on Wai Wai Party; the arcade ships 44-byte legacy headers and 52-byte ones
with versions 10201 to 10501.

| section | holds | notes for a writer |
|---|---|---|
| 0 | song length, rail end, course end; the **BPM map** (integer BPM); four **timing lists** (Miss, Unmute, Limit, Mute); way lookahead, way colours, fog defaults | BPM map must be non-empty, sorted, no 0 |
| 1 | way lookahead over time (beats) | may be empty |
| 2 | **rail**: `{ms, x, y, z}` points | at least 2; times non-decreasing |
| 3 | **notes**: 99-byte records | times strictly increasing |
| 4 | **camera keys**: 59-byte records | every shipped chart has one at t = 0 |
| 5 | particle spawners | may be empty |
| 6 | screen effects (8 procedural kinds) | may be empty |
| 7 | never read | write 8 zero bytes |
| 8 | background gradient keys | may be empty |
| 9 | **scene**: model name table, objects with key channels | identical across a song's difficulties |
| ext | avatar tint, 3x3 background, object parents, fog track | blocks 2 and 3 need version >= 10703 |

The `_ext` file carries the **partner lane** (tag 2: the second arrow of
every DUAL SLIDE) and one inert byte per scene object (tag 3, count must
match). The `_clip` file is one byte per object per 60 Hz frame, made for
the shipped camera; the game ignores it when its object count does not
match, and when the camera distance multiplier is above 1.

## 2. The notes

A note is a 99-byte record: time, type, flags, sprite and hit-effect ids,
an arrow vector, appear and fly-in settings, a sustain length in beats,
two colours, and a display-only chain number. **A note has no position or
lane**: it sits wherever the rail is at its time. Either hand can take any
one-hand note.

| id | name | input | look | share of shipped notes (STAT) |
|---|---|---|---|---|
| 1 | HIT | one press | white ring | 58 % |
| 1 + fly-in | HIT (fly-in) | one press | star in a ring, flies onto the rail | (in HIT) |
| flags != 0 | AD-LIB | one press, judged as HIT | **invisible** | 4.1 % |
| 2 | SLIDE | a fresh flick in the arrow's screen direction | magenta diamond and arrow | 23 % |
| 2 + partner | DUAL SLIDE | one flick per hand, two arrows | two diamonds | (in SLIDE) |
| 3 | HOLD | press and keep holding | yellow head, band along the rail | 8.2 % |
| 4 | SCRATCH | keep flicking in changing directions | green crosshair, double helix | 1.4 % |
| 5 | BEAT | repeated presses | cyan diamond train | 0.45 % |
| 6 | MULTI | several presses, a set number of beats apart | a row of heads | 120 notes, DLC and arcade |
| 7, 8 | (unnamed) | one press | invisible, scores 0 | avoid |
| 9 | CRITICAL | both buttons within 66 ms | blue gear | 8.1 % |
| 10 | SLIDE HOLD | flick, then hold the direction | purple sheet | 0.36 % |
| 15 | DUAL HOLD | hold both buttons | orange gear, two bands | 0.43 % |

Any other type id crashes the real game (an assert) and is refused by
UGCC.

**Judging, in short.**
- The window is about +-120 ms on Wai Wai Party (buttons), 202/168/134/134
  ms by difficulty on GC4MAX, and on GC1EX it comes from the chart's own
  timing lists at the song's tempo. SLIDEs get 34 ms more each side.
- GREAT is the inner 35 % of the window (never under 34 ms), COOL 65 %,
  else GOOD. An early press is ignored; MISS only comes from timing out.
- The earliest pending note takes a press: a later note waits.
- Sustained notes get one grade by how much of them was held (80 % GREAT,
  60 % COOL, 40 % GOOD) plus a tick every 100 ms. One dropped frame ends a
  HOLD.
- CRITICAL and DUAL HOLD take the worse of the two hands; the second hand
  has 66 ms.
- **A SLIDE's required direction is a screen angle computed from the
  camera at that note's time** (section 4 below). The judge accepts the
  45-degree sector of that angle, and its neighbour when within 20
  degrees.
- An AD-LIB miss costs nothing but FULL CHAIN. (CODE: FULL CHAIN also
  needs at least one AD-LIB hit, so a chart without AD-LIBs can never
  award it.)

**Scoring.** 850,000 shared over the notes by weight (HIT 1, SLIDE 2,
CRITICAL 2, HOLD 0.5, AD-LIB 0.5, ticks 0.1-0.2), 100,000 for the chain,
50,000 for a clear (gauge 70 or more). Long sustains carry a lot of weight:
a 10-second HOLD is worth ten HITs.

**What the shipped charts do** (STAT): 95 % of notes sit on a 1/24-beat
grid; no note starts inside a HOLD, DUAL HOLD, BEAT or SLIDE HOLD; notes
may follow a SCRATCH early. True chords exist only as CRITICAL, DUAL HOLD
and DUAL SLIDE. A two-hand note during a one-hand hold is a sure MISS (the
holding hand is busy). The densest base chart has 888 notes; Lemon is
88/133/(HARD)/258 notes from EASY to MASTER.

**What the editor fills in for the author** (the corpus defaults): the
sprite and hit-effect ids per type, the colours per type, the appear lead
(8 beats, the way's length), the chain numbers, and the constant tail
fields (`g43 1.4`, `g4b 1.0`, `g4f 45.0`, `g57 1.0`, the rest 0).

## 3. Timing and music

- Chart time 0 is the first sample of the music (Opus pre-skip
  subtracted). There is **no per-song offset field**: a song's offset is
  baked into where its notes sit.
- Tempo is a list of `{ms, integer BPM}`. Hold lengths are in beats at the
  BPM where the hold starts (the game does not integrate across a tempo
  change, so the editor should warn on holds that cross one).
- The arcade draws 32 ms ahead of its judge, Wai Wai Party draws and
  judges together (UGCC already models both).
- **Wai Wai Party audio** must be Nintendo Opus with fixed-size 20 ms CBR
  packets at 48 kHz, one track (the converter mixes the arcade's hit track
  into it). The loader rejects anything else.
- **The arcade** has two tracks: the music, and `_SHOT`, a pre-rendered
  hit track (hit sounds plus parts of the arrangement) that a MISS mutes
  until the next hit. A custom arcade song needs a `_SHOT`; UGCC can
  render one from the chart (its synthesized hit sounds, `SynthHits`).
- Preview: a start and end in the song list.

## 4. The course (rail) and the camera

**The rail** is a polyline of `{ms, x, y, z}` points, interpolated
linearly in time; the avatar is at `rail(now)`. There is no speed field,
no banking, no width, no branches: speed is simply distance over time.
+Y is up, the course runs mostly along +z and starts at (0, 0, 0).

STAT over 793 Wai Wai Party charts: 268 to 1,625 points (median 795);
the speed is nearly constant within a chart, and **measured per beat it
lands on round numbers: 6 or 7 units per beat in most charts** (5, 8, 9
also common). With tempo changes the speed follows the beat, not the
second. Curves are dense polylines (79 % of points turn under 5 degrees).
The game draws at most 4,096 points of the way at once.

**The camera** is chart section 4, a keyframe list. Each key has a
placement mode, an interpolation, a distance, yaw and elevation from the
target, a target offset, perspective or orthographic, an absolute
target/eye for the fixed modes, and a roll.

| mode | target | eye | use |
|---|---|---|---|
| 0 | follows the rider | target + polar | the follow camera (94 % of keys) |
| 1 | frozen at the key's rail point | target + polar | a fixed shot |
| 2 | holds the previous pose | | |
| 3 | follows the rider | fixed at the key's rail point | a tripod |
| 4 | absolute | absolute | a free camera |
| 5 | follows the rider | absolute | |
| 6 | absolute | follows the rider | |

- Interpolation: cut, blend the computed poses, or blend the parameters
  and keep tracking the rider (40 %). **There is no easing**, and angles
  blend as plain numbers (0 to 360 is a full spin; 1,442 keys use it).
- The field of view is fixed at 75 degrees, 9:16; zoom is distance only.
  Wai Wai Party scales the distance per song (1.0 to 1.4, in the song
  list); the arcade is 1.0.
- Typical: about 23 keys a minute, a key every ~1.3 s, 63 % of them on a
  note. The follow default: distance 20, elevation 120, offset (0, 0, 4).

**The SLIDE arrow comes from the camera.** The note stores a world vector;
the game projects the note's rail point and the point plus that vector
with the camera at the note's time, and the screen angle between them is
the direction to flick. So **editing the camera or the rail around a slide
silently changes which way it must be flicked.** The editor must therefore
store the direction the author *wants on screen* and solve the world
vector from the camera every time either changes (worked out in Part 2).

## 5. The scenery

**What the chart holds** (section 9): a table of model names (up to 31
bytes; the models themselves are files the game already has), then
objects. Each object has a model index (or none: a group node), three
flags (draw as wireframe, hue-cycle with the beat, ignore the end fade), a
static position, scale and rotation, a colour, and five key channels
(visibility, position, scale, rotation, colour), each key with a loop and
an interpolate flag. Children may have a parent (one level deep in the
shipped data). Objects live in world space, the rail's space; nothing ties
them to the rail.

**Environment**: a background gradient over time (2x2 or 3x3 colours,
beat pulse), exp2 fog over time (colour, density), 8 kinds of procedural
screen effect over time, particle spawners (5 sprite effects). Stage
models are **unlit, flat-coloured, alpha-blended**; there are no lights.

**The .tumo model**: big-endian, positions only (no normals, no vertex
colours), layers of triangles/quads or line segments, an edge list for the
wireframe look, optional skeleton with `.tusc` animation clips. Textures
only work on skinned models (a textured unskinned layer asserts), and no
shipped stage uses a textured model. The arcade uses the same format:
1,103 of GC1EX's 1,108 models are byte-identical to Wai Wai Party's.

**Limits.** Hard: under 65,536 vertices per model (16-bit indices).
Proven on real hardware (STAT, every shipped stage):

| per stage | median | p99 | max |
|---|---|---|---|
| objects (Wai Wai Party) | 424 | 1,710 | 2,904 |
| objects (GC1EX) | 138 | 692 | 1,776 |
| objects (GC4 MAX, the arcade) | -- | -- | 2,955 |
| model slots (WWP / GC1EX) | 31 / 9 | 48 / -- | 53 / 37 |
| vertices of one model (WWP / GC1EX) | 140 / 78 | 3,690 / 1,671 | 30,449 / 7,496 |
| keys per chart (Wai Wai Party) | 3,822 | 20,482 | 47,137 |
| keys per chart (GC1EX / GC4 MAX) | -- | -- | 45,984 / 110,135 |

The 3DS port, the weakest target, needed a 12,000-segment line budget,
256 drawn objects and 64 models per frame. **Recommended budget for a
stage meant to run everywhere:**

| | target | ceiling |
|---|---|---|
| model slots | 32 | 48 |
| objects | 700 | 1,700 |
| drawn at once | 60 objects, 20k triangles, 10k line segments | 256 objects, 12k segments |
| vertices per model | 5,000 | 30,449 (proven) |
| sum of vertices over all objects | 500k | 1.78M |
| new model bytes per song | 1 MB | 2 MB |
| keys per chart / per channel | 20k / 500 | 47k / 498 |
| placement | within ~1,000 units of the camera path, scale <= 100 | far plane 1,000 |

## 6. Getting a stage into the real games

- **Wai Wai Party**: through the Switch's LayeredFS mod folder
  (`atmosphere/contents/0100EB500D92E000/romfs/...`), the route the
  community converter uses. **Replacing an existing song** needs no list
  edit: overwrite its charts, audio and jackets. **Adding a song** means a
  new `stage_param.dat` record in the update's layout. How the game treats
  new ids for saves and unlocks is unknown.
- **Arcade**: replace or add files in `data/stage` (+ `sound`, `2d`) and a
  song list record in that version's layout. Integrity or network checks
  are unknown.
- **Known to crash or be refused**: an illegal note type; a partner lane
  slot over 1; Opus that is not fixed-size CBR; duplicate note times;
  unpaired partner notes; more than 4,096 way points in view.
- **Unknown, to test on real hardware**: a missing `_ext`; new
  song ids (saves, unlocks); GC4MAX's stage format (assumed the same);
  Switch performance numbers. (A `_clip` whose object count is not the
  chart's is refused, and the game then tests each object's bounds itself:
  CODE, the 3DS research; the export writes such an empty one.)
- Nothing from the games is ever copied into a stage: models are referenced
  by name and stay in the player's own game files. A shared stage plays
  for anyone who owns the game (and the DLC, if it names DLC models).

## 7. What UGCC already has, and what is missing

UGCC's core reads all of it: charts and `_ext` (`src_chart.c`), the scene
and models (`stage.c`), Opus/WAV/BNTX/DDS (`media.c`), the song lists
(`gamedir.c`), and it evaluates the rail, the camera and the slide angle
(`render_project.c`). It plays any chart, which makes it the editor's
playtest engine for free.

Missing for an editor: a **writer** for the `.dat` sections, `_ext` and
`_clip`; gzip deflate (only inflate exists); song list writers for both
games; a Nintendo Opus encoder; BNTX and DDS writers (jackets); a `.tumo`
writer (only if authors bring their own models). The 3DS `.wch` format is
not a fit for an editor: it drops sections, the timing lists and the
scenery, and stores derived values.

---

# Part 2: the editor

## 8. Goals

1. **Easy first.** Someone who knows the game but not its formats can make
   a playable, good-looking stage in an evening: music in, notes tapped
   in, course and camera from presets, scenery from kits, play it.
2. **Never write anything the real games reject.** Every rule in Part 1
   is checked live, with the reason and a fix.
3. **Round-trip.** Any shipped chart opens in the editor and saves back
   byte-for-byte. That is the proof the writer is right, without a
   Switch or a cabinet.
4. **Nothing shipped.** The editor reads the player's game data for models
   and reference, and writes only what the author made.

Not goals for now: a model editor (stages use the games' own models and
simple shapes); online sharing.

## 9. Where it lives

Inside UGCC-PC, as an **Editor** entry on the title screen, not a separate
program. It reuses everything that already works: the core's readers, the
judge, the rail and camera maths, the stage renderer, the audio clock and
UGCC's hit sounds. Playtesting is the real game running the real chart,
from any point, instantly.

The core gains the pieces in section 7 as C, so the same writer serves the
editor, a command-line `ugcc-build` (for scripts and CI), and tests.

## 10. The project: what the author edits

The author never edits ms, 99-byte records or polar vectors. The editor
keeps a **project folder** in plain JSON and builds the game files from it.

```
My Song.ugcproj/
  project.json     title, artist, genre, BPM map, offset, preview, levels,
                   targets, effect skin, sound set
  audio/song.wav   the author's music (WAV for now: what UGCC decodes)
  charts/hard.json notes, in beats
  course.json      the rail, as segments
  camera.json      shots
  stage.json       scenery: kits, objects, environment cues
  art/jacket.png   jacket and title card
```

Everything is in **beats** (beat numbers in the files; the editor shows
bar:beat:tick on a 1/24 grid, triplets included); the build turns beats
into ms through the BPM map. The format as built in E1:
[stage-project.md](stage-project.md). A note is
`{beat, type, dir?, length?, adlib?, flyin?}`, where `dir` is the screen
direction the author chose for a slide (0, 45, ... 315). Sections 0 to 9,
the partner lane, the defaults and the chain numbers are all generated.

Opening a shipped chart turns it into a project (directions recovered from
the camera, sustains into beats), so official charts can be studied,
remixed for personal play, or used as a starting point.

## 11. The workflow

The editor is five tabs, left to right, in the order a stage is made:
Song, Chart, Course & camera (11.3 and 11.4 share one tab: the course map
above, the camera shots below), Stage, Export. Each tab works on its own;
nothing forces the order.

### 11.1 Song
- Drop in the music. The editor finds the **tempo and the first downbeat**
  itself (onset detection plus tempo estimation), shows the beat grid over
  the waveform, and plays a metronome over the music to check.
- Fix it by **tapping along** (tap tempo), dragging the first downbeat, or
  adding tempo changes. Integer BPM only (the format's), with a warning
  when the song drifts from it.
- Mark sections (intro, verse, chorus ...); the editor suggests them from
  the energy curve. Sections drive course, camera and scenery presets.
- Title, artist, genre, the preview window (drag it on the waveform),
  jacket and title card (from any picture; the editor makes the game's
  sizes and formats).

### 11.2 Chart
- A **timeline** of the song (waveform, beat grid, sections) with one
  lane of notes, the sustains drawn as bars, beside a **live 3D view** of
  the stage at the cursor through the chart's camera, exactly as it will
  play.
- **Record mode**: play the song and play the notes with the game's
  controls. Presses become HITs, both buttons a CRITICAL, flicks SLIDEs in
  the direction flicked, holds HOLDs. Snapped to the grid, cleaned up
  afterwards. This is the fastest way to a first draft, and it feels right
  because it is played.
- **Paint mode**: pick a note type from the palette (keys 1-9), click the
  grid; drag for sustains; click the arrow wheel for a slide's direction.
- **Patterns**: select, copy, paste, mirror the directions, shift by a
  beat. Stamps of common figures (alternating slides, trills, a
  CRITICAL on every downbeat of a section).
- **Difficulties**: build HARD (or EXTRA), then **derive** NORMAL and
  SIMPLE by thinning to the strong beats, merging slides into HITs,
  shortening runs; then adjust by hand. Level is suggested from note
  density and kinds, set by the author.
- The inspector shows the selected note's time, type, direction, length,
  AD-LIB and fly-in, and every check that concerns it.

### 11.3 Course
- The course is a list of **segments in beats**: straight, turn left/right
  by an angle, climb, dive, spiral, S-curve, loop. Speed is units per beat,
  with the games' own presets (5 to 9; 6 or 7 is typical). The editor
  samples curves into the polyline at 3-5 degrees a point, as the games do.
- **Shape from the music**: one button lays segments on the sections and
  accents (straight in the verse, sweeping turns in the chorus, a climb
  into the drop), which the author then edits.
- A top-down map and a side profile beside the 3D view; drag a segment's
  handle to change its turn or length.
- Because notes have no position, editing the course moves them with it:
  nothing has to be re-placed.

### 11.4 Camera
- The camera is a lane of **shots**, not raw keys: Follow (near / mid /
  far), High, Low, Side left / right, Top-down, Spin (a timed roll or
  yaw sweep), Tripod (fixed point), Free. Each shot spans beats and has a
  blend in (cut or a number of beats).
- **Auto-camera**: a Follow shot that turns with the course heading, with
  blends where the course turns. Most stages start here and add a few
  shots for the chorus.
- The build turns shots into keys (one at t = 0, blends as parameter
  blends so the rider stays in frame), and keeps angles unwrapped so spins
  are deliberate.
- **Slides are kept as the author drew them.** For each slide the build
  takes the camera at the note's time and solves the world vector so the
  arrow points the chosen way on screen:
  `D = fA (right * sin(dir) + up * cos(dir))`, `fB = atan2(Dx, Dz)`,
  `fC = asin(Dy / fA)`. The vector lies in the image plane, so the
  projected angle is exact. (Worked out for this document; it will be
  tested against every shipped slide.) A slide is flagged when the camera
  makes its arrow ambiguous (pointing into the screen) or when a later
  change moves it.
- Checks: notes and course behind the camera or inside the near plane;
  notes outside the 1:1 square at their own time (the reference crop: the
  shipped charts keep 99.95 % of notes inside it then, but only 85 % over
  the 0.75 s before, so earlier is the games' style, not a mistake);
  the picture flipping when elevation crosses straight down.

### 11.5 Stage (scenery)
- **Kits**: ready-made scenery built from the games' own models, applied to
  a section in one click: Starfield, Wireframe city, Pulse cubes, Rings
  tunnel, Clouds, Grid floor, Neon pillars. A kit places objects along the
  course, animates them on the beat, and sets a background and fog.
- **Library**: every model in the player's game data, by name, with its
  size and counts, filtered to what the targets have ("arcade-safe": the
  GC1EX set; "Wai Wai Party"; "needs DLC x"). Nothing is copied.
- **Placing** an object: at a beat on the course plus an offset (left,
  right, above, ahead), or free in world space. Repeat along the course
  every N beats.
- **Behaviours** instead of keyframes: Pulse on the beat, Spin, Bob, Appear
  at a section, Fade out, Colour cycle (the hue-cycle flag), Wireframe.
  They build the key channels; raw keys stay editable for those who want
  them.
- **Environment lane**: background colours, fog, screen effects (spokes,
  bands, spectrum, rings, rays, colour wheel, arcs) and particles, each a
  cue at a beat with presets.
- **Budget meters**, live, against the target (section 5's table): model
  slots, objects, drawn at once (simulated along the whole song at 60 Hz),
  triangles, segments, memory. They go amber at the target and red at the
  ceiling, and name the worst moment.

### 11.6 Export
- **Targets**, each a card with its checks:
  - **UGCC-PC**: a custom song folder (`Songs/<name>/`) UGCC lists beside
    the game data. Anything that passes the rules plays.
  - **Wai Wai Party (Switch)**: a LayeredFS folder, either replacing a
    chosen song's slot or adding a new song; gzipped charts, `_1` and `_2`
    (or Active disabled), `_ext`, `_clip`, Opus CBR audio, BC7 BNTX
    jackets, the song list record. Wai Wai Party-only features allowed
    (parents, fog track).
  - **Arcade**: the chart in that version's header, parents and fog baked
    into the objects, GC1EX's model set (levels 1-10 on GC1EX, 1-15 on
    GC4MAX), WAV music, a rendered `_SHOT` hit track, DDS jackets, the
    song list record for GC1EX or GC4MAX.
- Every check names the rule, the beat and a fix ("SLIDE at 32:3:00:
  arrow points into the screen under this camera: Fix: turn it 45
  degrees"). Errors block a target; warnings do not.
- **Playtest** from any beat, at any speed, on autoplay or by hand, in each
  screen mode; practice-loop a section.

## 12. Checks the build runs

| rule | from | severity |
|---|---|---|
| note type in {1..10, 15}; no 7/8 | crash in the game | error |
| note times strictly increasing; no two notes on the same ms | game, UGCC | error |
| DUAL SLIDE: partner at the same time as a main SLIDE, one each | game | error |
| BPM map non-empty, sorted, integer, no 0 | game | error |
| rail >= 2 points, times non-decreasing, reaching past the last sustain | game | error |
| way window under 4,096 points | game buffer | error |
| camera key at t = 0 | every shipped chart | error |
| no note starts inside a HOLD / DUAL HOLD / BEAT / SLIDE HOLD | shipped charts | warning |
| no two-hand note during a one-hand hold | judging | warning |
| no note within 1/8 beat after a sustain ends | shipped charts (none of 403) | warning |
| hold crossing a tempo change | game vs UGCC disagree | warning |
| slide arrow ambiguous or moved by a camera edit | judging | warning |
| notes behind the camera / in the near plane / out of the 1:1 crop at their time | camera | warning |
| model names exist in the target game, <= 31 bytes; DLC-only noted | game | error / note |
| scene budgets (section 5) | shipped envelope | warning / error at the ceiling |
| keys sorted; scale (0,0,0) means unscaled | game | error / note |
| parents only on Wai Wai Party targets (baked for the arcade) | version gate | auto-fixed |
| `_ext` tag 3 and `_clip` counts match the objects | game | auto-fixed |
| audio: Opus CBR 20 ms 48 kHz (Switch); PCM16 44.1 kHz (arcade) | loader | auto-fixed by export |

## 13. Building it, in steps

| step | what | done when |
|---|---|---|
| E0 | **The writer** in the core: sections 0-9 and the extension area, `_ext`, `_clip`, gzip deflate | every one of the 4,995 Wai Wai Party and 872 GC1EX charts reads and writes back **byte-identical** |
| E1 | The project format and the build (beats to ms, defaults, slide solving, checks); `ugcc-build`; UGCC loads custom song folders | a hand-written project builds and plays in UGCC; slide solving reproduces every shipped slide's direction |
| E2 | The editor shell: Song and Chart tabs, record and paint, playtest | a chart is made and played without touching a file |
| E3 | Course and Camera tabs: segments, shape from the music, shots, auto-camera, the camera checks | a stage with a custom course and camera |
| E4 | Stage tab: library, kits, behaviours, environment, budget meters | a dressed stage within budget |
| E5 | Export: Wai Wai Party (Opus encoder, BNTX writer, song list), arcade (`_SHOT` render, DDS, song lists) | the player confirms it plays on a Switch and on GC4MAX |
| E6 | Help: difficulty derivation, suggested levels, auto-chart from the music as a starting point | |
| E7 | A stage of one's own: made for the games or UGCC only, the author's own models (OBJ, glTF, .tumo) checked against the games' limits, fake notes, camera stops, the way and fog over the song | a stage with its own models and gimmicks plays in UGCC; the real games' limits hold unless it is UGCC only |

E0 comes first because everything rests on it and the corpus can prove it
without hardware.

**E0 is done** (`core/src/datfile.c`, proved by `build/dat_roundtrip.exe <folder>...`):
every distinct chart, `_ext` and `_clip` file of Wai Wai Party (4,280 / 1,287 / 832),
GC1EX (878 / 289 / 345) and GC4 MAX (2,624 / 1,549 / 1,121) reads into the model and
writes back byte-identical, and Wai Wai Party's 6,399 gzipped files compress again and
read back. Only section 7 (52 arcade charts, 7 Wai Wai Party ones) is still kept as
bytes; nothing else is. Found on the way: every sidecar ends with one 0 byte (an end
tag), and every tag 3 block states its size as 4 n + 1 for its 4 + n bytes; one GC4
chart's own name ends in `_ext` (`SW_marianne_hard_ext`), so a file is a sidecar only
when its chart is beside it. Our gzip is one fixed-code block, about 130 % of the
shipped size; a dynamic-code block would close that if it ever matters.

**E1 is done** ([stage-project.md](stage-project.md)): the project format
(`core/src/project.c`, JSON read by `json.c`), the build (`stagebuild.c`:
beats to ms, the course from segments, the camera keys, every field from the
corpus, the checks), `build/ugcc_build.exe`, and custom songs in UGCC-PC
(`gamedir_add_custom`: `Songs` folders listed under CUSTOM, PNG / JPEG
jackets). The example project builds with no warnings and autoplays PERFECT
in the game. Slide solving reproduces all 510,969 shipped arrows of the three
games within 0.031 degree (`build/slide_solve.exe`). Corrections it made to
this plan: the view check holds a note at its own time only (above), and a
new check, no note within 1/8 beat after a sustain ends, comes from the
corpus too.

**E2 is done** ([stage-editor.md](stage-editor.md)): the editor is a screen of
UGCC-PC (`unity/Assets/Scripts/StageEditor/`), reached from the title. SONG:
the song's details, the charts and levels, the preview; the tempo found from
the music (`BeatDetect.cs`: spectral flux, a comb over every whole BPM, the
attacks to the millisecond -- 128 BPM and the first beat at 2 ms on the
example's music, where the truth is 0), checked by ear against the metronome,
tapped, nudged by a beat. CHART: the timeline over the waveform, painting with
the mouse and keys, RECORD with the game's controls, undo, copy and paste,
the checks of every background build, and a preview of the course and notes
through the chart's camera at the cursor. Playtest (F5) builds the chart from
the cursor's beat and plays it in the game, back to the editor after. Proved
by `UGCC-PC -editortest <folder> -editormusic <wav>`: a project made from the
music, the tempo found, a chart painted with every note kind, undo and redo,
saved and read back the same, playtests from the start and from beat 32
(PERFECT on autoplay), a take recorded from a virtual pad (HIT, CRITICAL,
SLIDE, a face button as a HIT, HOLD, DUAL SLIDE, each on its beat) and taken
back with one undo, and the mouse and keys sent as events (place, drag out a
HOLD, move, delete; the tools, an arrow, Enter, mirror, copy, paste, delete).
The engine now takes a play that starts part way into a song.

**E3 is done**: COURSE & CAMERA. The course is segments, the camera shots that
turn with it; *Shape from the music* finds the sections (loudness on the 4-bar
grid) and lays a course on them in three styles, *Auto camera* a shot per
section. Map, profile, lanes with drag handles, the camera checks (the picture
turning over). Proved by the autotest: sections found on the example's music
(intro, chorus, outro), the shaped course and camera built with no warning,
lane drags undone, a playtest on it PERFECT.

**E4 is done**: STAGE. The library of the game's models (a turning preview,
counts, the sizes), six kits, objects on the course or in the world with
behaviours that build the key channels, background / effect / particle cues,
the fog and the way, the budget over the whole song in the 9:16 frame, and the
3D scene itself in the preview. Proved by the autotest: three entries, 88
objects, built with no warning, 13 drawn at once at worst, a playtest PERFECT.

**E5 is done, up to the hardware** (`core/src/export.c`, `mediaw.c`; the
EXPORT tab; `ugcc_build --export`): in place of a song of Wai Wai Party (a
LayeredFS folder: gzipped charts for every slot, `_1` and `_2`, the sidecars,
Nintendo Opus music, BC7 BNTX jackets) or of an arcade version (charts in the
game's newest version -- GC1EX 10501, GC4MAX 10705 --, WAV music, the hit track
rendered from the chart, the DDS jacket atlas), or as a custom song of
UGCC-PC. The song list is not edited: replacing needs none. Proofs: the BNTX
writer rewrites all 674 of Wai Wai Party's jacket and title-card files
byte-identical and the DDS writer all 560 of GC1EX's (`build/media_write.exe`);
the Opus has the shipped header and 320-byte packets throughout and decodes in
time with the source; the autotest exports over a Wai Wai Party song and a
GC1EX one, reads every file back with UGCC's own readers (notes, versions, the
music's rate and length, the jacket's four test colours where they belong) and
plays both exports in UGCC on autoplay, PERFECT. Corrections to the plan: the
`_clip` written is empty, so the game culls by bounds itself as it does for 102
of the 144 base songs (stage-project.md says why); a DLC song cannot be
replaced through LayeredFS; the arcade jacket file holds the title and artist
as pictures, so replacing it blanks them (off by default). Not done: adding a
new song (a list record), the title pictures.

**E6 is done**: the CHART tab's help. The suggested level is a linear model of
seven measures and the slot, fitted per game on its own charts and listed
levels (`core/src/difficulty.c`, `build/level_fit.exe`): rating the songs held
out of the fit, it is within one level of the list for 90 % of Wai Wai Party's
charts, 92 % of GC1EX's and 86 % of GC4MAX's. *From the music* makes a chart of
the difficulty from the music's attacks on the beat grid; *From HARD* thins a
harder chart to an easier one (ChartHelp.cs). Both are ordinary edits.

**E7** (2026-10-02): UGCC-PC is a game of its own that can play the official
charts, so a stage need not stop at what the shipped ones use.
- **Made for**: a project is made for the games (the default: their limits
  hold, as errors) or for UGCC only (`"target": "ugcc"`): the limits become
  notes, bigger models and scenes are allowed, and such a stage is never
  exported to the games. The build counts the games' limits a project breaks
  either way (`pj_game_limit`), so the editor always says whether it fits them.
- **The author's own models**: `.obj`, glTF (`.gltf`, `.glb`) or `.tumo`,
  imported into the project and made into the games' `.tumo` by the build
  (`core/src/mesh.c`, `tumo.c`), written beside the song as
  `model/u<tag>_<name>.tumo` (never a game model's name), where UGCC looks
  first. The `.tumo` writer is proved byte-identical on all 8,050 distinct
  shipped models and the import keeps the shape of every one of them
  (stage-project.md, "The proofs"). Checked per model and per song: 16-bit
  vertex numbers (65,535), the biggest shipped model (30,449), 2 MB of new
  models a song, the far plane.
- **Gimmicks** the shipped charts use, all ordinary chart data: **fake notes**
  (a note marked `fake` is scenery that looks like it, facing the camera with
  its approach ring: it plays in the games too), the **camera stop** (a FIXED
  shot, then the previous one blended back), and the **way and fog over the
  song** (section 1 with its extension blocks: 0 beats ahead hides the path).
- The **real-game exports are off** in the editor (`-realexport` turns them
  on) until they are confirmed on hardware.

## 14. Open questions

- New song ids on real hardware (saves, unlocks), and whether a missing
  `_ext` is tolerated: to test with the player on a Switch. (The `_clip`
  question is settled: the export writes an empty one, which the game refuses,
  falling back to its own bounds test.)
- Whether the exports play on a Switch (LayeredFS) and on GC4MAX: the
  player's test.
- GC4MAX's stage format (assumed the arcade's) and any integrity checks.
- Switch performance: the shipped stages are the proven ceiling; nothing
  measured beyond them.
- Type 6 (MULTI) and fly-in HITs are rare; offer them, but test them.
- Whether the editor should ever bring in models of the author's own
  (a `.tumo` writer exists only as a community tool, untextured).

The mockup: https://claude.ai/artifact/5im1GDQWY6Wd3sGvbbRtoK
