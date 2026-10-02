# The stage editor

UGCC-PC's own editor for custom stages: on the title screen, **STAGE EDITOR**
(or the E key). It edits a stage project (the files are described in
[stage-project.md](stage-project.md)) and plays it in the game itself.
This is step E2 of [chart-editor.md](chart-editor.md): the SONG and CHART
tabs. The course, the camera and the scenery are still edited as files
(course.json, camera.json, stage.json) until their tabs arrive; the editor
keeps them and builds with them.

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

To put the stage in the song list: `build/ugcc_build.exe "<project folder>"`
(the editor's own Export comes with step E5).

## Limits for now

- The music is WAV (or Wai Wai Party's .wav.opus): what UGCC decodes.
- The course, the camera and the scenery are edited as files.
- The preview is a sketch of the course and the notes; the playtest is the
  real picture.
