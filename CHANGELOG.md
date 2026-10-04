# Changelog

The versions given out, newest first ([docs/releasing.md](docs/releasing.md)).

## 0.1.2 -- 2026-10-03

From the 0.1.1 testers' feedback, and new things for the stage editor.

* Fixed: **autoplay** was not PERFECT on some songs. On 16 GC4MAX charts it
  took the note right after a SCRATCH or BEAT too early (its last wiggle or
  press ran past the mark's end), and it could not take a CRITICAL or DUAL
  HOLD that comes during a long SCRATCH or HOLD. Now autoplay gets every note
  GREAT on every official chart of GC4MAX, GC1EX and Wai Wai Party (7,226),
  but for one COOL on GC4MAX's tellyour NORMAL, whose SCRATCH can't be held
  long enough and let go in time for the DUAL HOLD inside it.
* Fixed: the whole 3D stage showed for a moment before the song started
  (right after HOW TO PLAY): before the song's first moment the scene is now
  the one it starts with.
* Stage editor: it opens on its start page; the project you had open last is
  first on the list (*Continue*), and the list scrolls.
* Fixed: in the stage editor, playing from a point earlier than the last one
  played stalled, then went on from where it had been (the play's clock never
  went back). It now plays from where you start it, at once.
* Stage editor: playing is like a video editor, with a row of buttons over the
  timeline (each with its key). The yellow line is the **marker**: it moves
  only when you move it (click the waveform or the ruler, Home, the arrow
  keys). **Play from marker** (Shift + Space) always starts there; **Play /
  Pause** (Space) pauses where the song got to (a white PAUSED line) and goes
  on from there; **Stop** (Esc) goes back to the marker; **To the start**
  (Home). **I** and **O** mark a part to loop (or Shift + drag on the ruler)
  and **L** turns the loop on and off. Clicking the waveform no longer paints a
  note (only the notes' lane does), and holding Space no longer toggles play
  and stop over and over.
* Stage editor: a chart's hit track (the SHOT sound, your own file or one made
  from the chart) now plays while you edit, not only in a playtest.
* Stage editor: the Checks list scrolls and shows each check in full (the
  EXPORT tab's too).
* Stage editor: the course map and the height view zoom (mouse wheel) and
  move (right-drag); *Fit* shows the whole course again, and *Timeline* shows
  the part of the song the timeline does.
* Stage editor: paused, the previews show the song where it was paused (not at
  the marker); *Show: PAUSE / MARKER* on the preview switches them.
* Stage editor: notes can have a **colour** of their own (the CHART inspector,
  on one note or a selection: a swatch or any `#rrggbb`); the timeline, the
  preview and the game show it.
* Stage editor: **Make the stage from the music** (the STAGE tab, GENTLE /
  LIVELY / WILD, *Again* for another one) lays a whole stage on the song's
  sections, as the course and the camera are made: background colours, fog,
  screen effects, particles, rings and arches to ride through, and scenery of
  the game's small models. It keeps your own objects, and Ctrl+Z takes it
  back.
* Stage editor: the kits (PILLARS, RINGS, ...) size the model you pick to fit
  them: a big model of the game no longer fills the view.
* Stage editor: an **AUTO** toggle beside *Playtest* (top right): playtests
  play themselves, to record footage. It stays on until you turn it off.

## 0.1.1 -- 2026-10-03

From the 0.1.0 testers' feedback.

* **Free taps**: a press that hits no mark sounds a tap, so you can keep time
  between the marks -- now with UGCC's own sounds and with no game data too
  (it was silent there). UGCC's taps are new, modelled on the arcade's: a
  short knock on the right, a bright tick on the left; a skin or a sound pack
  can replace them (`tap_left.wav`, `tap_right.wav`).
* **Fly-in targets** fly in: the head (with its ring) glides onto the course
  from where the chart says, landing just before its time -- the official
  charts' fly-ins as well as the stage editor's. The editor's note inspector
  sets where from (distance, direction or RIGHT / LEFT / ABOVE ...) and when
  it lands.
* **VISIBLE** (the item showing where the AD-LIBs are) is offered with
  GC4MAX's data (with its ONE HAND, PERFECT PLAYER, NO INFO and BREAK) and
  with no game data; it was only offered with Wai Wai Party's.
* **Hit tracks** (the arcade's SHOT.wav) for custom songs: in the stage
  editor's CHART tab each chart gets none, one made from its notes (with the
  skin's sounds or a sound pack's), or a WAV of your own; the game plays it
  as the arcade does, muted by a miss until the next hit.
* A custom song without a hit track on the arcade's data now sounds its notes
  (they were silent with the arcade's tap sets).
* **Edit the official stages**: the stage editor's start page has *From a
  game's song...*: any song of the game folder in use (the arcade's or Wai Wai
  Party's, Standard or Active) becomes a stage project -- every chart, the
  course, the camera, the background, fog and way tracks, effects, particles
  and the whole scene, as the game has them (a difficulty with its own course,
  camera or stage keeps it), the jacket as a PNG. The music and hit tracks are
  played from the game folder, not copied. Also `ugcc_build --import`.
  Proved on every song of GC4MAX, GC1EX and Wai Wai Party (7,226 charts):
  imported, and saved again by the editor, each builds back to what the game
  plays and shows.
* The editor keeps a project's per-difficulty course, camera and stage files:
  the COURSE & CAMERA and STAGE tabs edit the difficulty shown (tabs on the
  preview pick it), and undo goes back to the difficulty a change was made on.
* Fixed: undoing a course, camera or stage change after saving it left the
  file as saved.
* Notes with `"appear": 0` (shown only at their time, GC4MAX's "ghost") play
  as the game's do; the stage checks now allow the arcade's biggest stages.
* **Modded game folders load**: a song list a modding tool has added songs to
  is read whole -- names with spaces or other letters, genres and levels of
  its own, a record put in front without being counted, charts in
  `stage/data_gz` (gzipped or not). An arcade folder with a `stage/data_gz`
  folder was taken for Wai Wai Party's and did not open at all; the list itself
  now says which game it is. Player.log names every list entry left out and
  the file it was missing.
* Fixed: the arcade's jackets were zoomed in -- GC4MAX's jacket is 196 pixels
  in its atlas, not GC1EX's 160 (each atlas is measured now; a modder's plain
  picture is shown whole).
* Fixed: with Wai Wai Party's button controls (a face button or the d-pad
  presses and points at once), a SLIDE right after a HIT took the HIT's
  direction and was judged early. One button is now one input, as in the game.
* **Camera and course editing** in the stage editor (COURSE & CAMERA), so the
  official stages can be studied and changed, and your own made the same way:
  * the camera as the games make it, **key by key**: each key described in
    plain words, with simple controls (distance, round the rider, height, where
    it looks, tilt), the presets, and every number; fly a key in the preview
    with the mouse; change its kind and keep its view; a key at the cursor,
    mirror, copy and paste, camera stops;
  * **study tools**: step key by key (, and .), loop a key's shot (L), and
    show the game's own camera beside yours, putting back any key you changed;
  * the course as **points**: drag them on the map and the height view, add
    and delete them, bend or raise the rest of the course with the camera
    turning along; jumps and sudden speed-ups marked red;
  * a **director's view**: the scene from a free camera, with the game
    camera's path and each key's view drawn in it, and *Camera from here* to
    make keys of what you see;
  * your own shots and segments can be made into keys and points, the camera
    and course unchanged;
  * the preview shows the game's 9:16 frame on request, and the song's camera
    distance setting, as the game does.
  Proved on every chart of GC4MAX, GC1EX and Wai Wai Party: every key and
  point, written out again, builds back to what the game shows.

## 0.1.0 -- 2026-10-02

The first numbered build, for testers.

* Plays with **no game data**: UGCC's own songs (the example, First Stage) and
  the ones made in the stage editor, with UGCC's own hit sounds, hit effects
  and stage particles. A GROOVE COASTER game's folder (the arcade's, GC1EX to
  GC4MAX, or Wai Wai Party's) can still be chosen in Options -> Gameplay.
* The **stage editor** (steps E0 to E7 of docs/chart-editor.md): SONG
  (tempo, sections, made for the games or for UGCC only), CHART (paint or
  record notes, a chart from the music, easier ones from harder ones, a
  suggested level, fake notes), COURSE (the track's shape and the camera,
  camera stops), STAGE (scenery from the game's models, your own .obj / glTF
  models, or UGCC's shapes; background, fog, the way, effects, particles), a
  3D preview, playtests from any beat, install into the song list. The
  exports to the real games are switched off until they are tested on the
  hardware.
* The version shows on the title screen, every menu and in Player.log.
