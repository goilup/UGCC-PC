# UGCC-PC -- plan

UGCC-PC is a PC game built on the engine written for the 3DS clone
(`wwp3ds`, "Untitled Groove Coaster Clone"). It is **not** a recompilation
of any retail game: the game logic is our own C engine; the front end is
Unity. For development and testing it plays the Groove Coaster **arcade**
data (GC1EX) from the user's own copy, imported locally. No game data is
ever committed.

## 1. Architecture

```
            +------------------------------ Unity (C#) ------------------------------+
            |  window / fullscreen / resolution    menus (mouse, keyboard, pad)      |
            |  audio playback + the song clock     input (timestamped events)        |
            |  renderer: stage meshes, 2D play layer, HUD, aspect modes              |
            +-----------------------------+------------------------------------------+
                                          |  P/Invoke, flat C API (core/include/ugcc_core.h)
            +-----------------------------v------------------------------------------+
            |  ugcc_core (C11, a DLL / .so / .a per platform)                        |
            |  chart (.wch)  judge  score  camera track (.wcam)  rail / projection   |
            |  -- the same sources as the 3DS port: identical judgement and scores   |
            +------------------------------------------------------------------------+
            tools/import_gc1ex.py: GC1EX (arcade) -> data/ in the engine's formats
```

* **core/** holds the engine's platform-free modules, taken from
  `wwp3ds/src` (chart, judge, score, render_project, config). They compile
  unchanged for Windows; the only additions are the exported C API
  (`core/src/ugcc_api.c`) and acceptance of the arcade chart version
  (section 4). The plan is for both repos to share one copy later (a
  submodule); until then `core/SYNC.md` records the 3DS commit it came from.
* **unity/** is the Unity project. Scenes are built from code at start-up
  (one bootstrap scene), so the project stays reviewable as plain C#.
* **tools/** holds the importer. It reuses the 3DS repo's converters
  (`wwp3ds/tools`, and through them `D:/WWP/tools`), configured by
  `UGCC_WWP3DS` / `UGCC_WWPTOOLS` (defaults: `D:/WWP/3ds`, `D:/WWP/tools`).

## 2. Timing: any frame rate, no desync

* **The song clock is the audio.** Game time = the audio device's playback
  position (Unity `AudioSettings.dspTime` against the scheduled start),
  smoothed with the frame timer so it is continuous between audio buffer
  updates and never runs backwards. The frame rate only decides how often
  that time is sampled.
* **Input is judged at the time it happened**, not at the frame it is seen:
  the Unity Input System timestamps every event; each is converted to song
  time and fed to the judge in order.
* **The judge runs on its own fixed timeline** (1 ms steps between input
  events and up to "now"), so a chart plays and scores the same at 30, 60,
  144 or 540 fps. Rules the original counts in frames are converted to time.
* **Rendering is uncapped** (VSync optional, frame cap optional): every frame
  draws the state at the exact current song time; nothing advances per frame.
* Replays store input events with song-time stamps and replay bit-exactly
  at any frame rate.

## 3. Screen: 9:16, 1:1, or any ratio

The arcade renders a 9:16 portrait frame (GC1EX `system.cfg`:
`WindowSize = (720, 1280)`); the engine already models that frame (the 3DS
1:1 view is its middle band).

| mode | what you see |
|---|---|
| **1:1** (default) | the square middle band, centred, black bars; any window shape |
| **9:16 (arcade)** | the full arcade frame, pillar-boxed in a landscape window |
| **Free (no border)** | the play field fills the window at its own ratio: 16:9, 21:9, 32:9 ... |

The window is freely resizable, fullscreen or windowed, at any resolution.

## 4. The arcade data

* Charts: `stage/ac_<song>_<difficulty>.dat` (+ `_ext.dat`, `_clip.dat`) are
  the same big-endian sectioned chart as Wai Wai Party with a 44-byte legacy
  header (`wwp3ds/tools/arcade_chart.py`). Measured over all 877 arcade
  charts: they parse with header version **10702** (the extension area has
  blocks 0-1 only; blocks 2-3 are gated at >= 10703), 673 of them fail as
  10705. The importer writes 10702 and the core accepts 10702 and 10705.
* Song list: `boot/stage_param.dat`; music `stage/sound/bgm_*_BGM.wav`;
  jackets `stage/2d/<song>_menu.dds`; models `model/*.tumo`.
* Known gap: arcade charts use **note type 6** ("multi-hit", never used by
  Wai Wai Party, so its rule was never recovered). Its rule must come from
  the arcade executable before those charts score correctly.
* The arcade's own judgement settings are in `system.cfg` / `score.cfg`
  (`JudgTimeOffset = -32`, `GameTimeOffset = 12`, `MarkMissTime`, ...); the
  core reads them instead of the Wai Wai Party defaults.

## 5. Status (2026-09-29)

* **M0 done.** `core/build.ps1` builds `ugcc_core.dll` warning-free with LLVM
  clang; `build/core_test.exe` autoplays a chart through the public API at
  30 / 60 / 144 / 540 fps and with random frame times.
* **Importer (charts, camera, jackets) done.** `tools/import_gc1ex.py` reads the
  arcade song list (`boot/stage_param.dat`, layout in its docstring) and
  converts **237 songs / 740 charts, 0 errors**.
* **Every chart agrees at every frame rate** (`tools/test_all_charts.py`:
  740 / 740). 729 play PERFECT on autoplay; 11 dense HARD charts lose a few
  points to the autoplay's provisional SCRATCH / BEAT cadence or side choice
  (saso, uraomote, losstime, babiron, bbragna x2, gsshibuya x2, bstfz,
  gs2akiba, aou-garakuta hard) -- an autoplay limit, not a judge one.
* **The C# bindings** (`unity/Assets/Scripts/Core/UgccCore.cs`) are checked
  against the real DLL outside Unity (`tools/bindings_test/run.ps1`: every
  struct's size matches, a chart autoplays PERFECT through C# at 540 fps).
* Waiting on: a Unity 6 LTS install (M2).

## 6. Milestones

| | milestone | done when |
|---|---|---|
| M0 | repo, core DLL, C API v0, importer for charts | an arcade chart plays to a perfect autoplay score through the DLL |
| M1 | importer: all songs, music, jackets, camera + stage sidecars, models | `data/` holds every playable arcade song |
| M2 | Unity bootstrap: native plugin, audio clock, timestamped input, rail + notes at uncapped fps, the three aspect modes | a song plays start to end at 540 fps with no drift |
| M3 | the full play field look (rail, marks, rings, effects), arcade sprites | side by side with the arcade reference |
| M4 | the 3D stage (models, camera, colours) | the stage matches the 3DS port's frame for frame |
| M5 | PC menus: title, song select (mouse / wheel / keys / pad), options, results, key rebinding, save data | playable without a controller or a manual |
| M6 | packaging, settings persistence, Linux build, CI | a zip that runs on a clean PC |
