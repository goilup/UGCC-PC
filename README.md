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

* the **arcade** release (GC1EX): its install folder or its `data` folder;
* **Wai Wai Party** (Switch): a romfs dump -- or the folder holding the base
  game, its update and the DLC packs (each a romfs), which are read as one
  game. Songs with both chart sets offer Standard and Active (F2).

Nothing is copied or converted. Choose the folder on the first start, or pass
`-game "C:/path/to/GC1EX"` on the command line.

## Building

The core (Windows, LLVM clang). libopus is a submodule: clone with
`--recursive`, or run `git submodule update --init` once.

```
powershell -File core/build.ps1          # -> build/ugcc_core.dll (+ copied into the Unity project), build/core_test.exe
```

The game: open `unity/` in Unity 6.3 LTS (6000.3.25f1) and use
**UGCC > Build Windows (x64)**, or from the command line:

```
Unity.exe -batchmode -quit -projectPath unity -executeMethod Ugcc.EditorTools.BuildTools.BuildWindows
```

The build lands in `unity/Builds/Windows/UGCC-PC.exe`. The Unity editor keeps
`ugcc_core.dll` loaded, so close it before rebuilding the core.

## Checks

```
py -3 tools/test_native_reader.py                     # the arcade reader against wwp3ds's converters (needs data/ from tools/import_gc1ex.py)
py -3 tools/test_wwp_reader.py --game D:/WWP          # the Wai Wai Party reader against wwp3ds's converters, every chart
py -3 tools/test_all_charts_game.py <folder>          # every chart of a game folder at every frame rate
py -3 tools/test_all_charts.py                        # every chart gives the same result at every frame rate
powershell -File tools/bindings_test/run.ps1 <folder> # the C# bindings against the DLL, outside Unity
UGCC-PC.exe -game <folder> -autotest -song merrily -diff 3 -shots <dir>   # a muted autoplay with screenshots and a log
```
