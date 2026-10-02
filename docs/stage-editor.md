# The stage editor

UGCC-PC's own editor for custom stages: on the title screen, **STAGE EDITOR**
(or the E key). It edits a stage project (the files are described in
[stage-project.md](stage-project.md)), plays it in the game itself, and
exports it to UGCC-PC, Wai Wai Party and the arcade. Steps E2 to E6 of
[chart-editor.md](chart-editor.md).

## Starting

- **A new stage**: type a name, press *Choose the music...* and pick a WAV.
  The editor copies it into the project, listens for the tempo and opens
  the SONG tab. New projects go in `%USERPROFILE%\AppData\LocalLow\UGCC\UGCC-PC\Projects`.
- **Projects**: the ones in that folder (and in a `Projects` folder beside
  the game), or any project folder with *Open a folder...*.

The editor reopens the last project next time.

## SONG

- Title, artist, the sort name, the music (*Change...*), the jacket (any
  PNG or JPEG, shown square).
- **Charts and levels**: add or remove EASY, NORMAL, HARD and EXTRA, and set
  each one's level.
- **Preview in the song list**: the stretch, in beats (*From cursor* takes
  the cursor's bar).
- **Made for**: *The games too* keeps the stage within the real games'
  limits (Wai Wai Party and the arcade: their budgets, their model sizes):
  going past one is an error, so the stage stays one the games could play.
  *UGCC only* lifts them -- bigger models, more objects -- and the checks
  only note what the games would refuse; such a stage plays in UGCC and is
  never exported to the games. Under it, whether the stage fits the games
  as it stands; the status bar says the same.
- **The beat**: the tempo (a whole BPM, the games' format) and where the
  first beat is in the music (ms). *Find it in the music* works it out;
  press **Space** to play with the metronome and listen. If the clicks run
  ahead or behind, nudge *First beat at*; if the bars start on the wrong
  beat, use *−1 beat* / *+1 beat*. Or tap it: play the music and press
  **T** on every beat (8 taps or more), then *Use the taps*.
- **Tempo changes**: *Add one at the cursor*, then set its BPM.

## CHART

The top row picks the difficulty, PAINT or RECORD, the grid (1/1 to 1/24
of a beat) and whether the ticks and the metronome play. The row under it
is the notes; the square on the left is the stage at the cursor through
the chart's own camera (the 1:1 view); the right is the selected note and
the checks; the timeline is along the bottom.

**Painting**

| | |
|---|---|
| click on the timeline | a note of the chosen kind on the grid line (sustains: drag out the length) |
| click a note | select it (Shift: add to the selection); drag to move |
| drag a sustain's end | its length |
| right click | delete the note |
| Shift + drag on empty space (or the SELECT tool) | a box selection |
| 1 - 9, 0 | HIT, SLIDE, HOLD, CRITICAL, SCRATCH, BEAT, SLIDE HOLD, DUAL HOLD, AD-LIB, MULTI;  V select |
| Enter | the chosen note at the cursor, the cursor moving on |
| W E D C X Z A Q (or the number pad) | the arrow: up, up-right, right ... for the selected slides and the next ones; Shift for a DUAL SLIDE's second arrow |
| M | mirror the selected arrows left to right |
| Delete | delete the selection |
| Shift + Left / Right | move the selection by the grid |
| Alt + Left / Right | the selected sustains longer / shorter |
| Ctrl + C / X / V | copy, cut, paste at the cursor |
| Left / Right, Ctrl, Page Up / Down, Home, End | move the cursor |
| [ and ] | a coarser / finer grid |
| mouse wheel, Ctrl + wheel, + and − | scroll, zoom |
| click the ruler | move the cursor (while playing: play from there) |
| Space | play from the cursor / stop (Shift + Space: stop and go back) |

A slide's arrow is the direction **on screen**: whatever the course and the
camera do, the build solves it so the game shows it pointing that way.

**Fake notes**: *FAKE* on a selected note (or on a selection) makes it a
fake: shown faded with an F on the timeline, not judged, and drawn in the
game as scenery that looks like the note -- the note's shape and colour where
it would be, facing the camera, with its approach ring -- until its beat.
The 3D preview shows them.

**Recording**: RECORD (or Tab) plays the song from a bar before the cursor;
play the notes with the game's controls and they land on the grid. A press
is a HIT, both presses together a CRITICAL, a press held half a beat or
more a HOLD (both: a DUAL HOLD). The sticks and the direction keys are
SLIDEs in their direction, both together a DUAL SLIDE, a direction held a
SLIDE HOLD. A face button or d-pad button is a press and a direction at
once: it records as a HIT. Esc stops; Ctrl+Z takes the whole take back.

**Checks**: every change is built in the background with the same build as
`ugcc_build`, and the game's rules are checked (docs/stage-project.md
lists them). Click a check to go to its note.

**Help** (on the right when no note is selected, and on an empty chart's page):

- **Suggested level**: the level the open game would list for the chart, from
  how it plays (notes a second, the busiest five seconds, the share of slides,
  two-hand notes and sustains, how many come fast) and which difficulty it is.
  The model is fitted on each game's own charts and their listed levels: it
  comes within one level of the list for about 90 % of them. *Use* sets it;
  the other games' levels are beside it.
- **From the music**: a starting chart for this difficulty made from the
  music's attacks on the beat grid -- denser where the music is louder, a HOLD
  where a sound carries on, a CRITICAL into each section, slides on the
  brightest attacks, AD-LIBs in the gaps (about one note in twenty, the
  shipped charts' share). *Another* makes a different
  one. It replaces the chart's notes (Ctrl+Z takes it back): play it, then
  change what you like.
- **From HARD** (or the nearest harder chart): an easier chart from a harder
  one -- the notes on the strongest beats kept first, none closer than the
  difficulty allows, the two-hand and fast kinds made simpler.

## COURSE & CAMERA

The course is a list of **segments** (so many beats, turning so many degrees
right or left, climbing or diving); the camera is a list of **shots** (follow,
near, far, high, low, top, behind, side right / left, front, spin, tripod,
fixed), each lasting to the next and blending into it over so many beats.
Shots turn with the course: a follow shot stays behind the rider through
every turn.

- **Shape from the music**: finds the song's sections (where its loudness
  changes) and lays a course on them: straight and gentle where it is quiet,
  sweeping turns where it is loud, a climb into each drop. GENTLE, LIVELY or
  WILD; *Again* for another one.
- **Auto camera**: a shot per section (closer when quiet, higher or wider
  when loud, a spin into a wild drop, a turn to the side in a long loud part).
- **Find the sections**: the song's parts, named (intro, verse, chorus,
  break, outro) and shown in every timeline's ruler; rename, remove or add
  them on the right.
- The **map** shows the course from above (click: the cursor to that point),
  the **profile** its height along the song, the square on the left the chart
  through the camera at the cursor.
- On the timeline, the COURSE lane and the CAMERA lane: click a block to
  change it on the right (a segment: beats, turn, climb, speed, quick turns,
  insert, split at the cursor, delete; a shot: its kind, the blend, its own
  distance, elevation, yaw, roll, spin); drag a segment's end to lengthen it;
  drag a shot's start to move it; right click a shot to delete it.
- SPEED: units a beat (the games use 5 to 9, mostly 6 or 7).
- **Camera stop** (with nothing selected): the camera holds where it is at
  the cursor for so many beats while the course runs on away from it, then
  follows again -- a FIXED shot, then the shot before it blended back in.

## STAGE

The scenery, made of the game's own models (the stage names them; nothing is
copied). The square on the left is the stage at the cursor, in 3D, through the
chart's camera.

- **+ Object** opens the **library**: every model of the game data, filtered by
  name, turning in a preview with its size and counts. Pick one and it stands
  on the course at the cursor's beat.
- **Your own models**: in the library, *Import a model...* takes an `.obj`,
  a glTF (`.gltf`, `.glb`) or a `.tumo` into the project's `models` folder
  (the stage carries it). The YOUR OWN side lists them, turning, with their
  vertices, triangles and lines, their size as the games' `.tumo`, and the
  verdict: within the real games' limits, or past them (a stage with it is
  then UGCC only). Its scale, *Z up* and *Mirror* are set there; *Use it*
  places it like any model.
- **UGCC's shapes** (under the YOUR OWN list): CUBE, PILLAR, RING, SPHERE,
  STAR, PYRAMID, FRAME -- simple models of UGCC's own, sized for the kits,
  added to the project as an `.obj` like an imported model. With **no game
  data** open (the game playing UGCC's own songs only) the library has no game
  side: a stage is made of these and the author's own models, and the playtest
  uses UGCC's hit sounds, hit effects and particle sprites.
- **Kits** place a pattern of the model you pick over the cursor's section:
  PILLARS either side on every other beat, RINGS round the course, a FLOOR
  under it, ARCHES over it, FLOATERS bobbing by, STARS scattered in the sky.
- The **object list** in the middle; the **inspector** on the right: where
  (a beat on the course and an offset right, up, ahead; repeated every so many
  beats to a beat; mirrored; or a place in the world, scattered), its size,
  turn and colour, and its **behaviours**: pulse on the beat, spin, bob, show
  only near its beat, fade out, colour cycle, wireframe.
- **+ Back**, **+ Effect**, **+ Particles**, **+ Way**, **+ Fog**: cues on the
  timeline's lanes (the background's colours; the screen effects -- spokes,
  bands, spectrum, rings, rays, wheel, arcs; particle spawners; how far ahead
  the way is drawn -- *Hidden* takes the path away, so the notes come out of
  nowhere; the fog, faded into the next one or not). Click a cue to change
  it, right click to delete. The stage's fog and the way's colours are on the
  right when nothing is selected.
- The **budget** says what the scene asks of the games: models, objects, keys,
  and the most drawn at once in the 9:16 frame over the whole song (the
  shipped stages' envelope; amber past it, red past their ceiling).

## EXPORT

*Install* makes the stage a custom song in UGCC-PC's Songs folder (its own
models with it), listed under CUSTOM when you leave the editor.

The exports to the real games are **off for now**, until they have been
confirmed on a Switch and a cabinet. To try them anyway, start UGCC-PC with
`-realexport`; a stage made for UGCC only is never exported to them. With
the switch:

- **Wai Wai Party (Switch)** and **Arcade**: the stage **in place of** one of
  the game's songs. Pick the game's folder (the open game when it is that
  kind), the song (the search box filters; Wai Wai Party marks songs whose
  camera distance differs from the project's), whether the jacket is replaced,
  and *Export*. Everything is checked first: on an error nothing is written,
  and the reasons are on the right with the files written.
  - Wai Wai Party: the folder has `atmosphere/contents/0100EB500D92E000/romfs/...`
    -- copy `atmosphere` to the root of the SD card (Atmosphere's LayeredFS).
    Delete those files to have the song back.
  - The arcade: the folder has `data/...` -- copy it over the game's data
    folder, keeping the files it replaces. The hit track (`_SHOT.wav`) is the
    hit sounds of your chart, as UGCC plays its own.
  - The song select keeps the replaced song's title, artist, levels and
    preview. The arcade's jacket file also holds the title and artist as
    pictures: replacing the jacket leaves them blank (so it is off by default).
- *Play it in UGCC* / *Autoplay* plays the exported files themselves in UGCC.

The details, and what is not done yet: [stage-project.md](stage-project.md),
"Exporting to the real games".

## Playtest

**F5** plays the chart in the game from the cursor's beat; **Shift+F5** on
autoplay; **Ctrl+F5** from the start. It is the real game with the real
chart, judged as a play; Esc pauses, *Back to the editor* returns, and the
score shows in the editor's status line. Playtests are never recorded.
A playtest needs the game data open (as for playing).

## Saving

**Ctrl+S** or *Save* writes project.json and the charts. Leaving the editor
saves. **Ctrl+Z** / **Ctrl+Y** undo and redo. A chart removed on the SONG
tab is kept as `charts/<name>.json.removed`. Comments in a file the editor
saves are not kept.

To put the stage in the song list without the editor: `build/ugcc_build.exe "<project folder>"`.

## Limits for now

- The music is WAV (or Wai Wai Party's .wav.opus): what UGCC decodes.
- The preview is a sketch of the course and the notes over the 3D scene; the
  playtest is the real picture.
- The exports to the real games are off until confirmed on the hardware;
  they replace a song (adding one to a game's list is not done yet).
- Your own models are flat-coloured, as the games' are: textures are left
  out.
