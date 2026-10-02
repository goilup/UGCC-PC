# Versions and releases

Every build of UGCC-PC that leaves this machine has a version number, so a bug
report says which build it came from.

## The number

`VERSION` at the repository's root holds it: `MAJOR.MINOR.PATCH`
([semantic versioning](https://semver.org)), `0.x` while the game is early.

* **MINOR** goes up for a build with new things in it (0.1.0 -> 0.2.0);
* **PATCH** for a build that only fixes things (0.2.0 -> 0.2.1);
* **MAJOR** stays 0 until a first real release.

A number is given out once: a build sent to anyone gets a number no other
build had. Builds made only for testing here need no new number.

## What a build carries

`Assets/Editor/BuildTools.cs` stamps every player it builds:
`UGCC-PC_Data/StreamingAssets/build.txt` holds

```
version=0.1.0
commit=80a1a7d       the commit it was built from (git rev-parse --short HEAD)
dirty=0              1: the tree had changes not yet committed
built=2026-10-02
```

and the game (`Game/BuildInfo.cs`) shows it:

* the title screen, bottom left: `UGCC-PC v0.1.0 (80a1a7d, 2026-10-02)`
  (`+ changes` after the commit for a build from a tree with changes);
* the top of every screen (SELECT MUSIC, SELECT MODE, RESULT ...): `v0.1.0`;
* the pause menu, the options and the quit box: the whole line;
* the stage editor's top bar: `v0.1.0`;
* the first line of `Player.log`, and of the autotests' logs.

A bug report gives the version, what was being done, and `Player.log` (and
`Player-prev.log`, the run before) from
`%USERPROFILE%\AppData\LocalLow\UGCC\UGCC-PC`.

## Making a release

1. Raise `VERSION`, and add the version's section to `CHANGELOG.md` (what
   changed, in the players' words).
2. Commit (`Release 0.2.0`), and tag the commit: `git tag v0.2.0`.
3. `powershell -File tools/package.ps1` builds the core and the player,
   checks the stamp is this version and that no game data is in the build,
   and writes `dist/UGCC-PC-<version>-win64.zip`: the player, the example song
   (built from `examples/First Stage.ugcproj`) and its project, and a
   README. It refuses a tree with changes not committed (`-AllowDirty` for a
   test build, which then says `+ changes`) and a version already packaged
   (`-Force` to make that zip again).
4. Send the zip. `dist/` is not committed.

A tester build with game data in it (songs of a game, for testing with
people who do not have it) is never made by this script and never committed
or uploaded: it is the release zip's player with the data put beside it by
hand, and carries the same version as the release it was made with.
