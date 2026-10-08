# UGCC-PC

A PC rhythm game on the engine of the "Untitled Groove Coaster Clone" 3DS
port: the same C game core (charts, judgement, scoring, camera), with a Unity
front end built for PC -- free window sizes and aspect ratios (9:16, 1:1,
or any shape), uncapped frame rates without desync, and mouse / keyboard /
controller menus.

**Status:** early (M2, the first playable build). See
[docs/PLAN.md](docs/PLAN.md) for the architecture and the milestones.

## Game data

This repository contains **no game data**. The game plays GROOVE COASTER
content from a folder you point it at, reading the files as they are:

* the **arcade** release, any version from GC1EX to GC4MAX (their song lists'
  layouts differ and are told apart): its install folder or its `data` folder;
* **Wai Wai Party** (Switch): a romfs dump -- or the folder holding the base
  game, its update and the DLC packs (each a romfs), which are read as one
  game. Songs with both chart sets offer Standard and Active (F2).

Nothing is copied or converted. Choose the folder in Options -> Gameplay ->
Game folder, or pass `-game "C:/path/to/GC1EX"` on the command line.

**Modded folders** load too: every song a song list names is listed when its
files are there, official or not -- a list a modding tool has added to (names
with spaces or other letters, its own genres and levels, a record in front
that was not counted, charts in `stage/data_gz`, gzipped or not) reads like
any other. Player.log says which list entries were left out and which file
each was missing (`build/gamedir_list.exe <folder>` prints the same, and the
whole list as read).

**No game data** is needed to start: with no folder chosen (or `-nodata`) the
game plays UGCC's own songs and the ones made in the stage editor (the
`Songs` folders: beside the game and in its data), with UGCC's own hit
sounds, hit effects and stage particles; the stage editor builds and
playtests them, and offers UGCC's own shapes (cube, pillar, ring ...) as models.
A release ships the example song, First Stage.

## Playing

The menus follow the arcade's flow: the title, SELECT MUSIC (with each song's
preview playing), SELECT MODE, "Let's GROOVE!", HOW TO PLAY (can be turned off
in the options), the play (opening on the song's own title card), RESULT.
They come in two looks (Options -> Display -> Skin): **GC4**, the default,
after GROOVE COASTER 4's menus -- purple pages with a turning wireframe globe,
the chosen song opening up in the middle of a list that wraps round, the
controls as big icons along the bottom -- and **GC3**, after GROOVE COASTER 3's
cream pages. Both animate as the arcade's do: pages come up out of white,
rows slide in one by one, a choice lights up and the page fades out, RANDOM
spins the list, RESULT reveals itself line by line. SELECT MODE's item,
effect and sound descriptions are the game's own English lines where its
data has them. The game folder is chosen with Windows' folder dialog
(Browse...) or typed.

| Where | Keys | Pad |
| --- | --- | --- |
| SELECT MUSIC | ↑↓ or W S song, Shift+↑↓ (or Q E) folder to folder, ←→ or A D sort (new, genre, level -- GC4's "Difficulty", folders like HARD 12 --, title, artist, score, plays, favourites), R random (the list spins and stops on a song drawn at random, then on to SELECT MODE, as the arcade's RANDOM), Enter / Space / F / J decide or open / close a folder (folders start closed, one open at a time), Esc close the folder you are in (else back to the title), / or Ctrl+F (or a click on the box) search -- type, Enter done, Esc clears; Ctrl+D favourite, Tab autoplay, O options, F2 chart set | d-pad, LT/RT folder to folder, LB/RB sort, A decide, Y favourite, X autoplay, R3 random, B close the folder / back, View options |
| SELECT MODE | ←→ or A D tabs (DIFFICULTY, ITEM, SKIN: the hit effects' pictures, SOUND: the hit sounds), ↑↓ or W S choose in the tab, Enter / F / J start (from any tab), F2 chart set (Wai Wai Party), Tab autoplay, O options, Esc back | d-pad, LB/RB chart set, A, X, B |
| Play | left hand F / Space + W A S D, right hand J / Enter + arrows, F2 / F3 camera zoom out / in (-10 .. +10, kept between songs; other keys in Options -> Display), Esc pause | Wai Wai Party's: the d-pad presses and points the left hand, the face buttons press and point the right (by where they sit), LB LT / RB RT press, the sticks point; Menu pause |
| Anywhere | F1 screen mode (1:1, 9:16, free), F4 timing info | |

**Controls** are Wai Wai Party's: each hand is a press and a direction, and
on a gamepad one button can be both -- the d-pad presses the left hand and
points it, the face buttons press the right hand and point it by where they
sit (top up, bottom down ...), the shoulders and triggers only press, the
sticks only point (with the game's 100 ms guard against a stick springing
back past the centre). Options -> Controls shows a gamepad and a keyboard
with what every control does, coloured by its hand; click a control (or
Enter, then press it) to give it the chosen role or take it off.

**Hit sounds.** On the arcade's data the song's hit track (its `_SHOT.wav`)
always plays with the music and is muted by a miss until the next hit, as
the arcade does it. Over it (SELECT MODE's SOUND tab, or Options -> Audio ->
"Hit sounds"): one of the arcade's tap sets (GC4MAX's 25 from its
`boot/se.dat` -- Ver.3 Set, Latin Percussion, DARIUS ...; GC1EX's one):
the ad-lib's sound, and a tap's when a press hits no mark; or the skin's
(UGCC's are synthesized, free to ship: a kick, a tom, a tick and a bell
modelled on the arcade's tracks, rendered per chart and muted with the hit
track); or a **sound pack** -- a folder of sounds with a name and an icon
that anyone can make ([docs/sound-packs.md](docs/sound-packs.md)); or none.
Wai Wai Party's data plays its sound sets (each song's own, or one of the
eight), its free taps included, or the skin's, a pack, or none. A press that
hits no mark always sounds a **free tap** (the chosen set's, a pack's, the
skin's or UGCC's own, modelled on the arcade's), so a player can keep time
between the marks. A custom song can carry hit tracks of its own (made in
the stage editor), played as the arcade's are. Every
choice on SELECT MODE's ITEM, SKIN and SOUND tabs shows its icon -- the
game's own where it has one, a pack's `icon.png`, else one UGCC draws.

The hit effects are the chart's own: each mark names the effect it plays
(most a single burst, some a ring or a line of copies, some none), a miss
shows a grey puff and held marks throw sparks ([docs/hit-effects.md](docs/hit-effects.md)).
Options -> Display -> "Hit effects" draws them with the game's pictures (each
song's effect skin, BASIC, FLOWER ..., or one picked for all) or the skin's.

**Items** are picked on SELECT MODE's ITEM tab as in the games: the arcade's
one item a play (SAFE, EASY TARGET, MIRROR, HIDDEN, SUDDEN, JUST, STEALTH ...;
the later versions' ONE HAND, PERFECT PLAYER, BREAK and VISIBLE too),
or Wai Wai Party's one item plus any of its free on / off ones; what each does
is read from the game's code ([docs/items.md](docs/items.md)).

**Skins** change the menus' colours, fonts, background, logo and navigator,
the marks' colours, size and pictures, the hit effects' pictures and the hit
sounds: a folder with a `skin.ini` (plain text, every setting commented,
based on GC4 or GC3) and any pictures and sounds to replace. Options ->
Display -> "Make a new skin from this one" gives one to start from; see
[docs/skins.md](docs/skins.md).

**Custom songs**: a stage project -- a folder of JSON files with the notes in
beats, the course as turns and climbs, the camera, the colours -- is built by
`build/ugcc_build.exe` into the games' own chart format and listed under
CUSTOM beside the game folder's songs, playing under that game's rules; see
[docs/stage-project.md](docs/stage-project.md) and the example in
`examples/`. The **stage editor** (the title screen's STAGE EDITOR, or E)
makes them: the music's tempo found, notes painted or played in with the
controls (or a starting chart made from the music, easier ones from harder
ones, a suggested level), the course and camera shaped from the music, scenery
from the game's own models or models of your own (OBJ, glTF), gimmicks (fake
notes, camera stops, the path hidden, fog changes), a 3D preview, the checks as
you go, and a playtest in the game from any beat. A stage is made for the real
games too (their limits are kept) or for UGCC only (bigger things allowed). Any
song of the game folder can be opened in it as a project (*From a game's
song...*: the official charts, course, camera and stage as the game has them),
to change it or see how it is made: its camera key by key (in words, with the
mouse, beside the game's own) and its course point by point. It
installs as a custom song of UGCC-PC; the exports in place of a song of Wai Wai
Party or the arcade wait for a test on the hardware (`-realexport`)
([docs/stage-editor.md](docs/stage-editor.md); the plan:
[docs/chart-editor.md](docs/chart-editor.md)).

Options -> Audio -> "Calibrate the judge offset" plays a click at 120 BPM through
the same clock and input path as a song; tap a hit button on each click and
the mean of the taps becomes the judge offset.

Records (best score, max chain, clear, plays) and favourites are kept per
chart in `records.json` beside `settings.json`; autoplay is never recorded.

## Building

The core. libopus is a submodule: clone with `--recursive`, or run
`git submodule update --init` once.

```
powershell -File core/build.ps1          # Windows (LLVM clang): build/ugcc_core.dll (+ copied into the Unity project), build/core_test.exe
sh core/build.sh                         # Linux / macOS (cc, gcc or clang): build/libugcc_core.so (.dylib), build/core_test
```

On a case-sensitive file system the core finds the game's files whatever
case their names are written in (the arcade data has some mismatches).

The game: open `unity/` in Unity 6.3 LTS (6000.3.25f1) and use
**UGCC > Build Windows (x64)**, or from the command line:

```
Unity.exe -batchmode -quit -projectPath unity -executeMethod Ugcc.EditorTools.BuildTools.BuildWindows
```

The build lands in `unity/Builds/Windows/UGCC-PC.exe`. The Unity editor keeps
`ugcc_core.dll` loaded, so close it before rebuilding the core.

The Linux player: build the core on Linux (or WSL) first, then
`-executeMethod Ugcc.EditorTools.BuildTools.BuildLinux` (**UGCC > Build Linux
(x64)**) -> `unity/Builds/Linux/UGCC-PC.x86_64`.

A release zip (the player and UGCC's example song, never any game data),
numbered from `VERSION` -- see [docs/releasing.md](docs/releasing.md):

```
powershell -File tools/package.ps1 [-AllowDirty]   # -> dist/UGCC-PC-<version>-win64.zip
```

Every build carries its version, commit and day (the title screen's bottom
left, every menu's top, the first line of `Player.log`).

## Checks

```
py -3 tools/test_native_reader.py                     # the arcade reader against wwp3ds's converters (needs data/ from tools/import_gc1ex.py)
py -3 tools/test_wwp_reader.py --game D:/WWP          # the Wai Wai Party reader against wwp3ds's converters, every chart
py -3 tools/test_all_charts_game.py <folder>          # every chart of a game folder at every frame rate
py -3 tools/test_all_charts.py                        # every chart gives the same result at every frame rate
powershell -File tools/bindings_test/run.ps1 <folder> # the C# bindings against the DLL, outside Unity
build/import_roundtrip.exe <folder> [--style 1]       # every song imported as a project, built back, compared with the game's charts
build/gamedir_list.exe <folder>                       # the songs read from a game folder, and the list entries left out (why)
build/modded_lists.exe <arcade folder> <WWP folder>   # song lists as modding tools leave them, built from two real songs each, read
build/press_and_direction.exe <a WAV>                 # one button that presses and points, on a HIT before a SLIDE
powershell -File tools/editor_resave/run.ps1 <folder> [-Whole] # the same after the stage editor's own read and save (-Whole: every camera key and course point written out)
powershell -File tools/camera_math_test/run.ps1 <folder> # the stage editor's camera math against the core's camera, every key of every chart
UGCC-PC.exe -game <folder> -autotest -song merrily -diff 3 -shots <dir>   # walks the menus, then a muted autoplay, with screenshots and a log
```
