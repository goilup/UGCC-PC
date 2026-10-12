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
- **From a game's song...**: any song of the game folder in use (the
  arcade's or Wai Wai Party's; STANDARD or ACTIVE) as a project, to change it
  or to see how it is made. The list searches by title, artist or short name
  and says which songs you have imported; a click imports the song (or opens
  your earlier import of it), Shift+click imports it again as a new project.
  Every chart comes over with the course, the camera and the stage as the
  game has them, including the game's whole scene, and the jacket as a PNG;
  the music and hit tracks stay in the game folder (the project plays where
  that folder is). Needs the game's data open.

The editor opens on this start page; the project you had open last is first on the
list (*Continue*), the others by when they were last changed.

**An imported song** is edited like any project. Its course is the game's own
points and its camera the game's own keys, both edited point by point and key
by key on COURSE & CAMERA (*Shape from the music* and *Auto camera* replace
them). What you don't change is saved exactly as the game has it. The STAGE tab edits its
background, fog, way, effects and particles, the game's own scene objects (see
STAGE), and adds your objects beside them. Where a difficulty has its own course,
camera or stage (the game's charts differ), tabs on the preview of the COURSE &
CAMERA and STAGE tabs pick the difficulty, and the line under them says whose
files you are editing; undo returns to the difficulty a change was made on.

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
| Left / Right, Ctrl, Page Up / Down, End | move the marker (the yellow line: where notes are placed, and where Play from marker starts) |
| Home | the marker to the song's very start (while playing: play from there) |
| click the waveform or the ruler | move the marker (while playing: play from there) |
| [ and ] | a coarser / finer grid |
| mouse wheel, Ctrl + wheel, + and − | scroll, zoom |
| Space | play / pause (paused, a white PAUSED line marks where it goes on from) |
| Shift + Space | play from the marker (the yellow line), always |
| Esc (playing or paused) | stop, back to the marker |
| I / O, L | mark the start / end of a part to loop at the cursor (or Shift + drag on the ruler); L turns the loop on and off |

Paused, the previews show the song where it was paused; *Show: PAUSE / MARKER*
on the preview switches them to the marker.

A slide's arrow is the direction **on screen**: whatever the course and the
camera do, the build solves it so the game shows it pointing that way.

**AD-LIB** on a note of any type makes it an AD-LIB, which the games play as a
tap, whatever its type: the timeline shows it as one (an A, no length or
arrow). Its length or arrow is kept, for when it is not an AD-LIB again.

**Colour**: the selected notes (one or many) in a colour of their own -- a swatch, or
any `#rrggbb` typed in -- or *Its type's* again. The timeline, the preview and
the game show them in it.

**Fake notes**: *FAKE* on a selected note (or on a selection) makes it a
fake: shown faded with an F on the timeline, not judged, and drawn in the
game as scenery that looks like the note -- the note's shape and colour where
it would be, facing the camera, with its approach ring -- until its beat.
The 3D preview shows them.

**Fly-in notes**: *Fly in* on a selected note makes it fly
onto the course, as the games' HIT-2 targets do: it appears **From** that many
units off the rail, glides in as it approaches, and **Lands** that many beats
before its time; **Yaw** and **Height** (degrees, in the world: the course's
turns turn them on screen) say where from, or RIGHT, LEFT, ABOVE, BELOW,
AHEAD, BEHIND. The playtest shows it (the official charts' fly-ins too).
**Bounces** makes it bounce in (GC4 MAX's BOUND notes): it waits **Bounce at**
that far out (0 on the note, 1 where it flies in from), then hops that many
times along the way in and lands on the note at its time. A SLIDE or SLIDE
HOLD flies in along its own arrow, so it has no Yaw or Height; its arrow
wheels sit beside its fly-in settings.

**Appears** (any note): how many beats it is on screen before its time --
the way's length unless changed (setting it back to that is the default
again); 0 shows it only at its time, as GC4 MAX's "ghost" notes. A fly-in
sets off as it appears. **Hits** and **Spacing** (a MULTI): how many times it
is hit and how many beats apart.

**Hit track** (no note selected, below the chart's numbers): the arcade's
`SHOT.wav` for this chart -- every note's sound in one track that plays with
the music and is muted by a miss until the next hit. *None* (the player's own
hit sounds play), *Generate* (made from the chart at each build, with
the skin's sounds or a sound pack's: *Sounds*), or *Use a file...* (a WAV of
your own, copied into the project's `audio` folder). In UGCC it plays as the
arcade's do, with the chosen tap set's (or UGCC's) ad-lib and free-tap sounds
over it.
The editor plays it with the music too, in place of the note ticks.

**Recording**: RECORD (or Tab) records from the **marker** (a red REC tag):
the song plays from a bar before it, to come in on, and what you play from
the marker on is kept. With a loop marked and on (I, O, L), it records just
that part and stops at its end (REC END). Play the notes with the game's
controls and they land on the grid. A press is a HIT, both presses
together a CRITICAL, a press held half a beat or more a HOLD (both: a DUAL
HOLD). The sticks and the direction keys are SLIDEs in their direction, both
together a DUAL SLIDE, a direction held a SLIDE HOLD. A face button or d-pad
button is a press and a direction at once: it records as a HIT. Esc stops;
Ctrl+Z takes the whole take back.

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

A new stage's course is a list of **segments** (so many beats, turning so many
degrees right or left, climbing or diving), and its camera is a list of
**shots** (follow, near, far, high, low, top, behind, side right / left, front,
spin, tripod, fixed). Each shot lasts until the next one and blends into it over
so many beats. Shots turn with the course: a follow shot stays behind the rider
through every turn.

The games make theirs another way: the course is **points** the rider runs
between, and the camera is **keys** (see below). An imported song comes in that
way, and *Make it into points* and *Make the shots into keys* turn your own
course and camera into them. Nothing changes when you do that; you just get
finer control (and Ctrl+Z turns them back).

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
  through the camera at the cursor. The mouse wheel zooms the map and the
  profile and right-drag moves them; *Fit* shows the whole course again, and
  the profile's *Timeline* shows the part of the song the timeline does.
- On the timeline, the COURSE lane and the CAMERA lane: click a block to
  change it on the right (a segment: beats, turn, climb, speed, quick turns,
  insert, split at the cursor, delete; a shot: its kind, the blend, its own
  distance, elevation, yaw, roll, spin); drag a segment's end to lengthen it;
  drag a shot's start to move it; right click a shot to delete it.
- SPEED: units a beat (the games use 5 to 9, mostly 6 or 7).
- **Camera stop** (with nothing selected): the camera holds where it is at
  the cursor for so many beats while the course runs on away from it, then
  follows again -- a FIXED shot, then the shot before it blended back in.
- Over the preview: **GAME CAMERA** or **DIRECTOR** (below), and **1:1** or
  **9:16**, to see the game's whole tall frame.

### Camera keys

Each key starts on its beat and lasts until the next one. On the CAMERA lane a
key is coloured by its kind and named after the preset it looks most like
("High, closer"). A key that fades into the next one moves into it; a hard edge
is a cut. Click a key to pick it (the cursor goes to where it starts). Drag its
start to move it (Shift: finer), or right-click it to delete it.

The panel on the right says in words what the key does, then:

- **Its kind**: *Follow* rides along behind, beside or over the rider. *Stop*
  halts where the rider is on its beat while the rider runs on out of view.
  *Hold* keeps the view the camera has as the key starts. *Tripod* stands
  still and turns to watch the rider go by. *Free* looks from one point in the
  world at another. *Free eye* watches the rider from a point in the world.
  *Free target* rides along but looks at a point in the world. Changing the
  kind keeps the view, so you can make a Follow into a Stop and nothing jumps.
- **Into the next key**: *Cut*, *Glide* (straight to the next view) or *Swing*
  (round the rider, by its numbers).
- **SIMPLE**: the distance, how far round the rider (0 behind, 90 on its
  right, -90 on its left, 180 in front), the height in degrees, where it looks
  (ahead of and above the rider), and the tilt. **PRESETS** makes the key one
  of the presets. **EVERY NUMBER** shows the key exactly as the file has it.
- **Fly it in the preview**: drag to go round the rider, the wheel to come
  nearer or go further, right-drag to move where it looks. Each drag is one
  undo; Esc while dragging puts it back.
- *Key at the cursor* (K) adds a key showing what the camera shows there, so
  you can change the camera from that beat on. *Mirror* swaps the rider's
  left and right. *Copy* / *Paste* (Ctrl+C / Ctrl+V) put one key's view on
  another, turned with the course. *Delete* removes it.
- With nothing picked: *Key at the cursor*, *Camera stop at the cursor* (a
  Stop, held, then gliding back into the camera that ran there), and a preset
  key at the cursor.

### Learning from a game's stage

Import a song (see Starting) and open COURSE & CAMERA:

- **,** and **.** step to the key before or after, and the panel says what
  each one does. While the song plays, the panel follows the key in view.
- **L** (or *Loop it*) plays the picked key's shot over and over, from a beat
  before it starts.
- **The game's** (over the preview) shows the game's own camera for the song
  next to yours. Keys you've changed get a dot on the lane, and *The game's*
  on a key puts that key back. *Put back the game's whole camera* puts back
  all of them.

### Course points

The rider runs in a straight line from point to point, reaching each one on
its beat. Each point is a handle on the map (drag it across the ground) and on
the height view (drag it up or down), and a tick on the COURSE lane. A picked
point shows its beat and place; *Add a point after* and *Delete* add and
remove points. *Bend the rest of the course here* turns everything after the
point left or right, and *Up* / *Down* raise or lower it. The camera keys after
it move with the course, so they show the bent course the way they showed it
before. Places where the course jumps or runs much faster than usual are red
on the map.

### The director's view

**DIRECTOR** shows the scene from a camera of the editor's own, round the rider
at the cursor: drag to look round, right-drag to move across, the wheel to
come nearer or go further. The game camera's path over the next bars is a line
coloured by its keys. Each key's view is a small frame where it starts (the
picked key's lit), and the camera at the cursor is white. Course points can be
dragged here too (Shift: up and down).

The buttons over it make a key from the director's view at the cursor: *Stop
here* and *Tripod here* stand the camera where the director's is, *Follow from
here* keeps this angle on the rider as it runs on, and *Set the key* gives the
picked key this view. Switch back to GAME CAMERA to see it as the game will.

## STAGE

The scenery, made of the game's own models (the stage names them; nothing is
copied). The square on the left is the stage at the cursor, in 3D, through the
chart's camera.

- **Make the stage from the music** (with nothing selected; GENTLE, LIVELY or
  WILD, *Again* for another one): a stage laid on the song's sections, as the
  course and the camera are -- background colours dark and calm where the music
  is quiet and brighter, pulsing on the beat, where it is loud, the fog, a
  screen effect on the loud parts, particles, and scenery kits: rings and
  arches the rider goes through (UGCC's hollow ring and frame), and pillars,
  floaters and stars of a few small models of the game, sized to fit (UGCC's
  own shapes without game data). It replaces only what it made before (its objects
  are named *auto ...*); your own objects and an import's scene stay, and
  Ctrl+Z takes it back.

- **+ Object** opens the **library**: every model of the game data, filtered by
  name, turning in a preview with its size and counts. Pick one and it stands
  on the course at the cursor's beat.
- **The game's** (over the object list, on an imported song): the game's own
  scene objects, each with its model, when it first shows and what it moves
  with. Click one (Shift or Ctrl for more; *All with this model* picks every
  one of its model) to change its model, position, scale, rotation, colour,
  wireframe, beat pulse and end fade; a change goes to every one picked (a
  move or turn by the same step, a scale by the same factor). Their keys --
  when they show, how they move, turn, grow and change colour -- stay as the
  game has them. *Hidden* keeps an object (what moves with it still moves) but
  never draws it; *Delete* removes those that nothing moves with.
- **Your own models**: in the library, *Import a model...* takes an `.obj`,
  a glTF (`.gltf`, `.glb`) or a `.tumo` into the project's `models` folder
  (the stage carries it). The YOUR OWN side lists them, turning, with their
  vertices, triangles and lines, their size as the games' `.tumo`, and the
  verdict: within the real games' limits, or past them (a stage with it is
  then UGCC only). Its scale, *Z up* and *Mirror* are set there; *Use it*
  places it like any model.
- **Pictures**: *Import a model or picture...* takes a `.png` too. The real
  games draw a stage object in one colour and never load a stage model's
  textures (only the player's avatar has textured models), so the build makes
  a picture into **one flat model per colour** -- that colour's pixels as
  rectangles -- each placed as an object of its own wherever the picture's
  object is. The library shows it as the games will draw it, with its size,
  colours, triangles and bytes. **Colours** (2 to 32), **Triangles** (the most
  it may take; 5,000 by default, a quarter of what a stage keeps to) and
  **Pixels** (the most across) set how detailed it is: it comes out at the
  largest size, then with the most colours, that fit. Pixel art with no more
  colours than asked comes out exactly. **Both sides** (on by default) makes
  it show from behind too, which the arcade needs. Its longer side is 10 units
  at scale 1. Pixels under half see-through are left out.
- **UGCC's shapes** (under the YOUR OWN list): CUBE, PILLAR, RING, SPHERE,
  STAR, PYRAMID, FRAME -- simple models of UGCC's own, sized for the kits,
  added to the project as an `.obj` like an imported model. With **no game
  data** open (the game playing UGCC's own songs only) the library has no game
  side: a stage is made of these and the author's own models, and the playtest
  uses UGCC's hit sounds, hit effects and particle sprites.
- **Kits** place a pattern of the model you pick over the cursor's section:
  PILLARS either side on every other beat, RINGS round the course, a FLOOR
  under it, ARCHES over it, FLOATERS bobbing by, STARS scattered in the sky.
  The model is sized to fit the kit, whatever its own size (a game's model or
  your own; UGCC's shapes are made to fit already); its scale in the inspector
  changes it from there.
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

**Include the game's models** (beside *Install*; off until you turn it on):
installs and exports then carry copies of the game's models the stage uses, from
your game data, so the stage shows them without that game -- an imported
song's scene, or the game's models you placed. Turning it on is accepting that
those files are the game's and that sharing them is up to you. Without it an
install names the game's models and finds them in the game data where it plays,
and an export to a real game needs that game to have them.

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

**F5** plays the chart in the game from the cursor's beat; **Ctrl+F5** from
the start. **AUTO** (top right, beside *Playtest*) makes the playtests play
themselves, on autoplay with AUTO on the screen, to record footage; it stays
on (kept with your settings) until you click it again. **Shift+F5** plays the
other way for once (on autoplay with AUTO off, by hand with it on).
It is the real game with the real chart, judged as a play; Esc pauses, *Back
to the editor* returns, and the score shows in the editor's status line.
Playtests are never recorded. A playtest needs the game data open (as for
playing).

## Saving

**Ctrl+S** or *Save* writes project.json and the charts, and the course,
camera and stage files that were changed. Leaving the editor saves. **Ctrl+Z**
/ **Ctrl+Y** undo and redo. A chart removed on the SONG tab is kept as
`charts/<name>.json.removed`. Comments in a file the editor saves are not
kept; every key it does not edit is (an import's included).

To put the stage in the song list without the editor: `build/ugcc_build.exe "<project folder>"`.

## Limits for now

- The music is WAV (or Wai Wai Party's .wav.opus): what UGCC decodes.
- The preview is a sketch of the course and the notes over the 3D scene; the
  playtest is the real picture.
- The exports to the real games are off until confirmed on the hardware;
  they replace a song (adding one to a game's list is not done yet).
- Your own models are flat-coloured, as the games' are: textures are left
  out. The games cannot texture a stage model at all (only the player's
  avatar loads a model's pictures), so a picture becomes flat colour models
  (above).
