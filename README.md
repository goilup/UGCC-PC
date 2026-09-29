# UGCC-PC

A PC rhythm game on the engine of the "Untitled Groove Coaster Clone" 3DS
port: the same C game core (charts, judgement, scoring, camera), with a Unity
front end built for PC -- free window sizes and aspect ratios, uncapped frame
rates without desync, and mouse / keyboard / controller menus.

**Status:** early. See [docs/PLAN.md](docs/PLAN.md) for the architecture and
the milestones.

## Game data

This repository contains **no game data**. For development it plays the
Groove Coaster arcade data from your own copy, imported locally:

```
python tools/import_gc1ex.py --gc1ex "C:/path/to/GC1EX/data" --out data
```

`data/` is git-ignored and must never be committed or distributed.

## Building the core

Requires LLVM clang (Windows) or any C11 compiler with CMake.

```
powershell -File core/build.ps1          # -> build/ugcc_core.dll + build/core_test.exe
```

or with CMake: `cmake -S core -B build && cmake --build build`.

## Unity

The Unity project (`unity/`) needs a Unity 6 LTS editor with Windows Build
Support (IL2CPP).
