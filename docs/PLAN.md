# UGCC-PC -- plan

UGCC-PC is a PC game built on the engine written for the 3DS clone
(`wwp3ds`, "Untitled Groove Coaster Clone"). It is **not** a recompilation
of any retail game: the game logic is our own C engine; the front end is
Unity. It plays GROOVE COASTER content from a folder the player points it
at -- the **arcade** data (GC1EX) or a **Wai Wai Party** (Switch) romfs dump
-- reading those files **as they ship**: no import step, nothing copied,
no game data ever committed. Development and testing use the arcade data.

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
            |  game folder: detect arcade / WWP, song list, file paths               |
            |  native readers: charts (.dat / .dat.gz), camera, music, pictures      |
            |  chart  judge  score  camera track  rail / projection                  |
            |  -- the engine's sources are the 3DS port's: identical judgement      |
            +------------------------------------------------------------------------+
                        the player's game folder (read only, as it ships)
```

* **core/** holds the engine's platform-free modules, taken from
  `wwp3ds/src` (chart, judge, score, render_project, config), and the
  native readers (section 4). They compile unchanged for Windows. The plan
  is for both repos to share one copy later (a submodule); until then
  `core/SYNC.md` records what came from where and what changed.
* **unity/** is the Unity project. Scenes are built from code at start-up
  (one empty boot scene), so the project stays reviewable as plain C#.
* **tools/** holds the development checks. `import_gc1ex.py` converts the
  arcade data with wwp3ds's Python converters; the game does not need it --
  it is the **reference** the native readers are tested against
  (`test_native_reader.py`).
* **Interoperability with the 3DS port:** the core can write any chart it
  reads as the 3DS formats (`ugcc_chart_image` = the `.wch`,
  `ugcc_chart_camera_image` = the `.wcam`), byte-identical to wwp3ds's own
  converters.

## 2. Timing: any frame rate, no desync

* **The song clock is the audio.** Game time = the audio device's mixer
  position (`AudioSettings.dspTime` against the scheduled start) carried by
  the high-resolution timer between the device's buffer updates: the offset
  is the upper envelope of `dspTime - realtime` over the last second (the
  reported value can only lag), slewed a few ms per second once the song
  runs, never backwards (`SongClock.cs`). The frame rate only decides how
  often that time is sampled.
* **Input is judged at the time it happened**, not at the frame it is seen:
  the Input System timestamps every event; each change goes to the judge at
  its own song time (`PlayInput.cs`, `PlaySession.cs`).
* **The judge runs on its own fixed timeline** (1 ms steps between input
  events and up to "now"), so a chart plays and scores the same at 30, 60,
  144 or 540 fps (`core/tests/core_test.c`, `tools/test_all_charts.py`).
* **Rendering is uncapped** (VSync and a frame cap are options): every frame
  draws the state at the exact current song time; nothing advances per frame.
* Offsets: the device's output latency (its buffer queue) plus the player's
  audio offset; a separate judge offset. Calibration screen: M5.

## 3. Screen: 9:16, 1:1, or any ratio

The arcade renders a 9:16 portrait frame (GC1EX `system.cfg`:
`WindowSize = (720, 1280)`; the camera's 75-degree vertical field is over
that frame). The modes keep the frame's **width** as the common measure
(`ViewFraming.cs`):

| mode | what you see |
|---|---|
| **1:1** (default) | the square middle band of the frame, centred, black bars; any window shape |
| **9:16 (arcade)** | the full arcade frame, pillar-boxed in a landscape window |
| **Free (no border)** | the window's own shape: wider windows see more to the sides (16:9, 21:9, 32:9 ...), taller ones more above and below (the whole frame at 9:16) |

The window is freely resizable, fullscreen or windowed, at any resolution.
F1 cycles the modes, also during play.

## 4. Reading the games' own files

`ugcc_game_open(folder)` looks for data roots -- a folder with
`boot/stage_param.dat` and `stage/` -- in the folder itself and up to four
levels below it, and tells the games apart by their layout
(`core/src/gamedir.c`). A Wai Wai Party dump is several romfs: the base game,
its update and the DLC packs (the user's `D:/WWP`: `MAINGAME/1`,
`GAMEUPDATE/1`, 49 `DLC/*/0`); pointing at the folder that holds them reads
them as one game. The newest song list wins per song (the update's over the
base's); each song's files are looked up in its own romfs first, then the
others.

| | GROOVE COASTER arcade (GC1EX) | Wai Wai Party (Switch romfs) |
|---|---|---|
| song list | `boot/stage_param.dat`, the arcade layout (measured, `gamedir.c`) | `boot/stage_param.dat` of each romfs (wwp3ds `tools/song_index.py`); the base game's 1.0 list lacks the eight detail-level strings and carries stale bytes after its records |
| charts | `stage/<chart>.dat` + `_ext.dat`; 44-byte legacy header or the 52-byte one with versions 10201..10501 | `stage/data_gz/<chart>_<n>.dat.gz` + `_ext.dat.gz`, version 10705; n = 1 Standard, 2 Active |
| camera | section 4 of the chart | the same, with the song's distance multiplier (`stage_param` `ver`, wwp3ds camfit.py) |
| music | `stage/sound/<bgm>_BGM.wav`, PCM16 stereo 44.1 kHz | `stage/sound/<bgm>_bgm.wav.opus`, Nintendo Opus (libopus 1.4, a submodule) |
| jackets | `stage/2d/<short>_menu.dds`, 512 x 256 RGBA atlas (the jacket is its 160 x 160 top-left) | `stage/2d/(eng/)<asset>_menu.bntx`, 512 x 512 BC7 block-linear (the jacket is 336 x 336 at (2, 0)); DLC songs' in the update's `2d_boost/jacket/index<NNNN>/stage/2d` |
| read | 237 songs, 740 charts | 602 songs (base + update + 49 DLC), 4,214 charts |

* **Charts** (`core/src/src_chart.c`) are read into the engine's chart --
  the image wwp3ds `tools/chart2wch.py` writes -- with that converter's
  rules. Checked **byte-identical** on all **740 arcade charts** (against the
  imported `.wch` / `.wcam`, `tools/test_native_reader.py`) and all **4,214
  Wai Wai Party charts** (against `chart2wch.py` / `camfit.py` run on the same
  files, `tools/test_wwp_reader.py`), camera tracks included; the gzip path
  (`core/src/gz.c`, no zlib) through both.
* **Music and pictures:** every song's music decodes (WAV; Nintendo Opus via
  libopus, pre-skip dropped as the game does); every jacket decodes (DDS;
  BNTX: Tegra de-swizzle and BC7 in `core/src/texdec.c`, C transcriptions of
  the spec-derived decoders in the user's PC port, tables checked equal).
* The one field computed differently is `max_chain_ref`, a cross-check the
  converter takes from `gcrules.py`: the core fills it from its own
  all-GREAT simulation. They differ on 6 arcade charts (tatsh easy /
  normal, bstfz-den normal (a type-6 chart), aou2-fujin x3) -- open item.
* Arcade charts use **note type 6** ("multi-hit"); the core expands it by
  the rule wwp3ds resolved on 2026-09-21 (`chart_expand_type6`).
* The arcade's own judgement settings are in `system.cfg` / `score.cfg`
  (`JudgTimeOffset = -32`, `GameTimeOffset = 12`, `MarkMissTime`, ...);
  whether PC should adopt them is an M5 calibration question.
* **Arcade hold ticks (checked 2026-09-30, left as is).** Play merrily's max
  chains: the core 1,016 / 1,351 / 1,823 / 2,460 (SIMPLE ... EXTRA); the
  arcade recording's SELECT MODE records 1,015 / 1,348 / 1,823 / 2,460; the
  Groove Coaster wiki's AC table 1,016 / 1,347 / 1,838 / 2,460 (its HARD is
  a different chart, level 5). The charts' own window lists (Unmute / Limit
  0.45 / 0.35 / 0.3 beats at 170 BPM, game-rules.md 2) instead of Wai Wai
  Party's 120 ms override would move the ticks' start from t + 30 ms to
  t + 40 / 31 / 26 ms -- matching none of the three. Only the recording's
  EXTRA was played on camera (2,460, matched); the other records may be from
  older chart versions. Revisit with an arcade recording of a SIMPLE or
  NORMAL play of a chart with holds.

## 5. Status (2026-09-30)

* **M0 done.** `core/build.ps1` builds `ugcc_core.dll` warning-free with LLVM
  clang; `build/core_test.exe` autoplays a chart through the public API at
  30 / 60 / 144 / 540 fps and with random frame times.
* **M1 done: both games read as they ship.** Arcade: 237 songs / 740 charts
  from `C:/.../GC1EX`. Wai Wai Party: 602 songs / 4,214 charts from `D:/WWP`
  (base, update, 49 DLC). Every chart of both games agrees at every frame
  rate (`tools/test_all_charts.py`, `tools/test_all_charts_game.py`); on
  autoplay 729 / 740 and 4,208 / 4,214 play PERFECT, the rest lose a few
  points to the autoplay's provisional SCRATCH / BEAT cadence or side choice
  (an autoplay limit, not a judge one).
* **C# bindings** (API 7, `unity/Assets/Scripts/Core/UgccCore.cs`) are checked
  against the real DLL outside Unity (`tools/bindings_test/run.ps1 <folder>`:
  every struct's size matches; a folder's first song, its music and jacket,
  and a PERFECT autoplay at 540 fps through C#, on both games).
* **M2 done** (the first playable build): `unity/Builds/Windows/UGCC-PC.exe`.
  Folder prompt, song select (mouse / keys / pad), play, results; the play
  field in M2 shapes (rail, marks, approach rings, holds, avatar, judgements).
  The autotest (`-autotest`, a muted autoplay): Play merrily EXTRA start to
  end at **736 fps** mean, uncapped; the clock stayed within **-1.5 .. +1.1 ms**
  of the audio source for all 129 s (no drift); **PERFECT**, 2460 / 2460 -- the
  same result as the core at any frame rate. Screenshots of the three modes
  at 16:9, 21:9, 9:16 and 5:4 are written by the same run.

* **Round 3 (2026-09-29): the game's look and feel.**
  * **HUD in the arcade's layout** (`Hud.cs`): the song and chart across the
    top, SCORE over the GROOVE gauge, the judgement word at a fixed place
    right of centre a third of the way down with the CHAIN under it,
    AD-LIB for an ad-lib hit, FAST / SLOW at the rider for a hit that was
    not GREAT (an option). Sized in frame units: nothing clips in 9:16.
  * **UGCC's own marks** (`NoteArt.cs`): drawn at start-up from shape
    functions in the games' visual language -- the white target ring, the
    blue gear, the magenta nested diamond with its scrolling chevron trail
    (two trails for a dual slide), the yellow / purple / green / cyan
    sustained marks and bands (twin orange bands for a dual hold), the
    scratch's turning chevron ring, the beat's star, approach rings, hit
    bursts. No game image is used.
  * **Hit sounds** (`HitSounds.cs`): the arcade's per-chart hit track
    (`<bgm>[_x|_e|_hn...]_SHOT.wav`, chosen by the song list's per-difficulty
    suffixes) plays with the music, muted by a miss and back on the next hit;
    Wai Wai Party's sound set per song (`sound/se_<set>_<role>.wav.opus`,
    volumes from `SEList.csv`) by mark type and grade, with the sustained
    runs' voices (wwp3ds main.c's rules). The originals are used for now;
    free replacements are planned for release.
  * **Pause** (Esc / Start: resume, retry, options, quit; the music resumes
    from where the mixer stopped, the clock carries on) and **options**
    (audio volumes and offsets; display: screen mode, fullscreen, VSync,
    frame cap, the stage, FAST / SLOW, timing info; controls: every key and
    pad slot rebindable, saved with the settings; gameplay).
  * **The 3D stages** (`core/src/stage.c`, `StageRenderer.cs`): the chart's
    scene read from the originals (sections 0 / 1 / 8 / 9 and the extension
    blocks, the `.tumo` models) and evaluated per frame by the transcription
    of wwp3ds `render_stage.c`'s portable half (key search with loops, the
    T R S matrices, parents, colours, the 250 ms visibility fades, the hue
    cycle, the end fade, the section-8 background, the exp2 fog); drawn in
    the game's order under the marks. All 237 arcade and 602 Wai Wai Party
    stages read, every model found (`tools/test_stages.py`).
  * The way (rail) now uses the chart's own window in beats, colours and
    beat-pulsed alpha; marks appear at their own approach time.

* **Round 4 (2026-09-29): the arcade's flow, measured on a recorded arcade
  PERFECT run of Play merrily EXTRA.**
  * **HUD** in LED lettering (`DotFont.cs`, UGCC's own 5 x 7 dot font):
    GREAT / COOL / GOOD / MISS at the fixed place (30 % down, right), the
    chain under it with a burst every hundred; **AD-LIB** beside the rider
    (its own field, apart from FAST / SLOW above it); **FEVER / CHAIN x2**
    at chain > 9 and a rainbow **TRANCE / CHAIN x4** at chain > 99 -- the
    core's chain tiers (`score.c`), which already scored as the arcade
    (autoplay: 1,000,000, max chain 2460 like the recording); the title
    wiped in and out over the lead-in; PERFECT / FULL CHAIN / CLEAR /
    FAILED once every mark is judged.
  * **Menus** (`Ui.cs`: GL shapes and OS-font text in OnGUI): SELECT MUSIC
    (`SongSelect.cs`: sort tabs new / genre / level / title / artist / score
    / plays / favourites / random, foldable folders, type-to-search over
    titles, artists and readings, favourites, a rank badge per chart, the
    song's card with each chart's level, high score, clear and rate),
    SELECT MODE (`ModeSelect.cs`), "Let's GROOVE!", HOW TO PLAY
    (`HowToPlay.cs`: a tile per kind of mark in the chart, drawn with
    NoteArt, and the player's keys), RESULT (`ResultScreen.cs`: the stamp,
    the counts, AD-LIB %, max chain, the score's parts, total and rate).
  * **Records** (`Records.cs`, `records.json`): per chart the best score,
    max chain, clear and plays; favourites; the player's name.

* **Round 5 (2026-09-30).**
  * **The song's title card** at the start of a play: the game's own image
    (`stage/2d/<short>_start.dds` in the arcade, `stage/2d/(eng/)<asset>_start.bntx`
    in Wai Wai Party, the song's own romfs first; every song of both games
    has one), found by the core (`UGCC_TEXT_START_PATH`, API 6) and drawn 1:1
    in the 720-wide frame at x 40, centred on the frame's middle -- measured
    on the arcade recording -- wiped in and out by the white bar.
  * **Preview audio** in SELECT MUSIC / MODE (`Preview.cs`): the song list's
    preview window, looped with fades, decoded incrementally after the choice
    settles. The core's Opus seek now skips whole packets (80 ms pre-roll)
    instead of decoding the song up to the target (2 ms for a seek to 1:00).
  * **Search on demand**: a click on the box, Ctrl+F or / focuses it; the
    letters are otherwise free (W S / A D navigate, F J decide, O options).
  * **Title screen**, **folder dialog** (Windows' IFileOpenDialog in folder
    mode, `FolderPicker.cs`), **timing calibration** (`Calibration.cs`: a
    120 BPM click through the song clock and the play input; the mean tap
    offset becomes the judge offset).
  * **Stage sections 5 and 6** (`docs/screen-effects.md`): the seven screen
    effects (`ScreenFx.cs`: spokes, bands, the spectrum along the rail, beat
    rings, rays, the additive colour wheel, arcs) and the spawner's particles
    (`Particles.cs`: effect.dat entries 34..38 on the skin sheet, unprojected
    at mid-life, drifting with the rail's speed), transcribed from the game's
    code; the core reads both sections (`StS5` / `StS6`, `stage_fx`,
    `ugcc_stage_spawners`, `UgccStageEnv.fx_*`). Kind 3 checked frame by
    frame on the arcade recording (its rail window centred on t, see there).

* **Round 6 (2026-09-30).**
  * **UGCC's own hit sounds** (`SynthHits.cs`, Options -> Audio -> Hit sounds):
    synthesized, free to ship, modelled on the arcade's hit tracks measured
    on Play merrily's (a kick-like thump for a HIT, a tom and snare for a
    CRITICAL, a tom for a DUAL SLIDE, a quiet high tick for a SLIDE, a bell
    for an AD-LIB, voices for the sustained runs); a chart's sounds are
    rendered into one track that plays and mutes like the arcade's.
  * **Marks at 87.5 %** of the 3DS port's measure (closer to the recording),
    each with a dark rim; sustained bands and slide chevrons outlined.
  * **Stage lines** as screen-widened quads (`UgccStageLine.shader`), 1.5
    frame pixels of the 720-wide frame at any resolution.
  * **M6**: `core/build.sh` (Linux / macOS; gcc and clang, tested in WSL),
    case-insensitive file lookups on POSIX (the arcade data has 67 names in a
    different case than its song list writes them), the Linux player
    (`BuildLinux`, runs under WSL), `tools/package.ps1` (the release zip),
    CI building the core on Linux and Windows (`.github/workflows/core.yml`;
    run by hand or on a `v*` tag only, to spare the Actions quota).
  * **Skins** (`Skin.cs`, `Theme.cs`; [skins.md](skins.md)): every colour,
    size and font of the menus, HUD and play field is a named key of a
    plain-text `skin.ini`; pictures (`notes/*.png`, `effects/*.png`,
    `menu/background.png`, `menu/logo.png`) and hit sounds (`sounds/*.wav`)
    replace the built-in ones by name. Options -> Display picks a skin from
    the Skins folders and writes the built-in look out as a template;
    autotest `-skin <name>` / `-exportskin <name>`.
  * **The chart's own hit effects** ([hit-effects.md](hit-effects.md),
    `HitEffects.cs`, `FxArt.cs`), read from the game's code: a hit plays
    the effect its mark names (a burst, a ring or line of copies, or
    nothing), until 4 beats after the mark; a hit SLIDE's head flies off
    first; a miss shows the grey puff; held marks throw sparks. Drawn with
    the game's pictures of the song's effect skin (the core now reads
    `boot/skin.dat`, each song's skin byte and the skins' `img.dat`: API 7,
    `UgccNote.fx_*`, `UgccSong.fx_skin`, `ugcc_game_fx_skin`) or UGCC's own
    (a skin's `effects/*.png`). The old burst on every hit is gone.
  * **Particle fog** (M4's open item) settled: the games never fog effects
    or particles (the fog is switched off before those layers, 0x6f654).

* **Round 7 (2026-09-30).**
  * **The hit effects measured on the arcade recording** ([hit-effects.md](hit-effects.md)
    5): 0.025 world units a texel (S = 1; they had been tied to UGCC's larger
    marks, 1.75 x too big, which merged the cascades' copies into blobs); a
    press mark's effect stays at its point; all cleared at the end's banner.
    The blend (alpha, straight-alpha sheet) and the 4-beat loop were right.
    Notes flagged bit 0 are AD-LIBs too (hidden, as the games' `flags != 0`).
  * **The play field at the arcade's size**, measured on the recording at
    720 x 1280 side by side (hit-effects.md 5): the marks (~0.62 units, 0.82
    for CRITICAL / DUAL HOLD; they were ~1.75x the arcade's), the approach
    ring on every mark (the games' radius rule, half alpha), the slide's
    chevrons and arrowhead, the bands, the rider; the charts' own mark
    colours. NoteScale 1 is now the arcade's.
  * **The judgement flare at the rider** (hit-effects.md 6; effect.dat clips
    29..32, Wai Wai Party sub_73260): GREAT's orange starburst, COOL's purple,
    GOOD's green star, MISS's white dot, frame by frame as the recording; the
    rider's glow pulsing with the beat.
  * **The runs as the games draw them** (wwp3ds note-looks.md 5..11, checked
    on a second arcade recording, Thrash Beat HARD): a BEAT is a train of its
    marks every 0.55 units from the rider to its end, no band; a SCRATCH two
    thin strands wound round the rail (radius 0.2, a turn per 1.2 units)
    trading brightness on the beat; a SLIDE HOLD a flat panel from the rail
    2.75 units sideways in its arrow's direction, added over the field and
    brightest on the beat; every run keeps its band / panel / strands /
    train and an end marker (a HOLD's and SCRATCH's disc, a DUAL HOLD's gear,
    a SLIDE HOLD's ring and arrow) to its end, held, let go or missed, and
    its head goes when the run starts. Fixed: a run that began over 1.5 s
    ago fell out of the field's window, so a long HOLD vanished as it was
    held. The holds' built-in sound is a pitchless hiss (as Wai Wai Party's
    hold sound, band-limited noise), not a chord that could clash with the
    song.
  * **The later arcade versions** (GC4MAX measured: 710 songs, 2,272 charts,
    levels to 15): the song list's records grew in four places (a source
    line, eight volumes, eight track suffixes, a longer tail; core
    gamedir.c), so the reader tries GC1EX's and GC4MAX's layouts and, for
    the versions between, the field counts until every record reads; the
    unused slots (titled "-") are left out; the genres numbered the later
    way (MUSIC GAME at 3, TOUHOU at 7: the song list's RANDOM entries name
    them). The play's top band: no rule under the name (GC1EX's), the chart
    (HARD, AUTO) on the PLAYER row so a long title has the width, and a
    title too long for it shrinks to fit.
  * **RANDOM** is the arcade's gacha, not a sort: the tab (or R, pad R3)
    draws a song from those listed and goes straight on to SELECT MODE.
  * **The controls as Wai Wai Party's** (Controls.cs, PlayInput.cs; wwp3ds
    PLAN.md 4.1, game-rules.md 8.1): twelve roles (per hand a press, four
    directions, a stick), a control free to sit in several -- the d-pad
    presses and points the left hand, the face buttons the right, the
    shoulders and triggers press, the sticks point; held direction buttons
    win over the stick (two make a diagonal); the stick's chatter guard
    (LeverChatteringTime, 100 ms). OPTIONS -> CONTROLS (ControlsPage.cs):
    a drawn gamepad (named as the connected pad names its buttons) and
    keyboard showing each control's roles in its hand's colour, the chosen
    role's controls ringed; click a control, or Enter and press it, to add
    or remove it. `-inputtest` checks it all on a virtual gamepad.
  * **Timing as the games have it** ([timing.md](timing.md)): each game's
    own system.cfg read (core rules.c) -- the arcade draws 32 ms ahead of
    its judge (JudgTimeOffset -32), which UGCC had not, so presses made by
    eye landed late (SLOW); its windows are its own (GC4MAX 202 / 168 / 134
    / 134 ms, GC1EX each chart's lists in the song's own beats, as the
    arcade's game.exe counts them), GreatMinTime, Scratch / BeatEnableTime.
    Gamepads polled at 1000 Hz (60 Hz stamped presses up to 16 ms late).
  * **Previews with the hit track**: the arcade's songs come in two tracks
    and the _SHOT one carries parts of the song; the preview mixes it in.
  * **Hit sounds as the arcade has them**: the song's hit track (_SHOT)
    always plays, muted by a miss; over it the arcade's tap sets
    (ArcadeSets.cs: GC4MAX's boot/se.dat, 25 sets of {ad-lib, right tap,
    left tap}; GC1EX's one) -- the ad-lib's sound and a free tap (a press
    no mark took, quiet 200 ms after a judgement and after a MISS until the
    next hit: FreeTapDisableTimeAfterMark / AfterMissMark, as Wai Wai Party,
    whose LTAP / RTAP free taps now sound too) -- or UGCC's sounds as a
    second track, or none. `-mash` plays with a virtual pad tapping.
  * **Icons on SELECT MODE's lists** (Icons.cs): the games' own from
    2d_boost (item/, item_small/, skin/ by skin.dat key -- now kept by the
    core, ugcc_game_fx_skin which 2 -- and se/ by se.dat key), the left
    square of their 256 x 128 sheets (the play's item icon too); UGCC's
    badges where a game has none. **Sound packs** (SoundPacks.cs,
    [sound-packs.md](sound-packs.md)): SoundPacks/<pack>/ with pack.ini,
    icon.png and the sounds (UGCC's names, plus tap_left / tap_right for the
    free taps), picked like the games' sets; Options writes UGCC's own out
    as a template.
  * **Button prompts** (Prompts.cs): every hint line shows keycaps or the
    pad's own buttons (Xbox / PlayStation / Nintendo), whichever was used
    last; long lines wrap. A click on a menu no longer reaches the screen
    behind it.
  * **One look for every menu**: the pause, quit and options menus drawn in
    the menus' style and the skin's font (MenuList on Ui's kit), and the
    play's text in the same font.
  * **SELECT MUSIC**: folders start closed, one open at a time; Esc / B
    closes the one you are in; Shift+up / down (Q E, LT RT) jump folder to
    folder; each row's squares show the charts' levels in their colours.
  * **SELECT MODE**: the arcade's tabs -- DIFFICULTY, ITEM, SKIN (the hit
    effects' pictures: each song's own, one of the game's, the skin's, none),
    SOUND (the hit track / Wai Wai Party's eight sound sets / the skin's).
  * **The items** ([items.md](items.md)), read from Wai Wai Party's code: the
    arcade's one item a play; Wai Wai Party's slot item plus its on / off
    ones. Judge (SAFE, SUPER SAFE, JUST, BREAK: core judge.c), chart (EASY
    TARGET, ONE HAND: core items.c, the windows kept), picture (MIRROR and
    REVERSE with the stick and the HUD layout, HIDDEN 0.2 s, SUDDEN 0.5 s,
    STEALTH, NO WAY, NOTHING, VISIBLE, NO INFO), sound (MUSIC / PERFECT
    PLAYER: the marks' sounds at the chart's times -- not autoplay, which
    the 3DS port has wrong), the icon and uses left on the HUD.
* **Round 8 (2026-10-01): GROOVE COASTER 4's menus.** From the player's own
  GC4 footage (SELECT MUSIC / MODE, RESULT, HOW TO PLAY, the transitions
  frame by frame):
  * **Two built-in looks** ([skins.md](skins.md)): GC4, the new default
    (Theme's values), and GC3, the first look, kept as a built-in skin
    (Skin.Gc3Ini: every [Menu] key). `[General] Base` bases a skin on
    either; `[Menu] Look` picks the layout. New keys for both: the page's
    middle, the wash, the globe, the top bar, the chevrons, the light, the
    help's band and text, tab and folder frames, the card's title, the big
    result word, HOW TO PLAY's title and box text. `menu/navigator.png`.
  * **The GC4 layout** (Ui.cs, SongSelect.cs, ModeSelect.cs,
    ResultScreen.cs): the top bar and dark title band (TUNE n: the tunes of
    the session), box tabs, the turning wireframe globe, the controls as big
    icons; SELECT MUSIC's chosen song opened in the middle of a wrapping
    list (the "Difficulty" sort: folders per difficulty and level), a
    showcase beside it on wide screens; SELECT MODE's song band, the chosen
    item row opened with its line; RESULT's big word, panels and the Total
    Score box; the GC4 Let's GROOVE!, HOW TO PLAY and options panel.
  * **Motion** (Motion.cs, Ui.Layer: a fade and a move for everything drawn
    inside, the buttons' hit areas included), in both looks: pages up out of
    the wash, the title band wiping in, rows in one by one, the controls
    sliding up; the list scrolling in ~70 ms, the card unfolding; choosing:
    the light sweeping over the card, the page washing out; RANDOM's spin;
    a tab's content sliding in, a choice's ring; RESULT letter by letter and
    line by line, "Let's play the next tune!"; Let's GROOVE! popping, the
    globe swelling into white. The autotest walks the menus by their clocks
    and shoots mid-animation too.
  * **The games' own words** (GameText.cs): the items' lines from
    boot/item.dat (the arcade's, Wai Wai Party's and its update's layouts),
    the effect skins' from boot/skin.dat, the tap sets' from boot/se.dat;
    UGCC's own lines (options, hints, prompts, calibration, the folder
    screen) rewritten to read like the game's.

## 6. Milestones

| | milestone | done when |
|---|---|---|
| M0 | repo, core DLL, C API, the arcade charts through the engine | an arcade chart plays to a perfect autoplay score through the DLL |
| M1 | native readers: arcade and Wai Wai Party (song lists incl. update and DLC, charts, Opus, BNTX) -- **done** | both games' folders play without any conversion |
| M2 | Unity bootstrap: native plugin, audio clock, timestamped input, rail + notes at uncapped fps, the three aspect modes -- **done** | a song plays start to end at 540 fps with no drift |
| M3 | the full play field look: UGCC's own marks in the games' style, HUD, the charts' own hit effects, hit sounds, skins -- **first version**; open: the hit effects against a recording | side by side with the arcade reference |
| M4 | the 3D stage (models, camera, colours, fog, section 6 screen effects, section 5 particles) -- **first version** | the stage matches the 3DS port's frame for frame |
| M5 | PC menus: title, pause, options, key / pad rebinding, the arcade's select music / mode / how to play / result with sorts, folders, search, favourites and records, song previews, calibration, a folder picker -- **first version** | playable without a controller or a manual |
| M6 | packaging, settings persistence, Linux build, CI -- **first version** (tools/package.ps1, core/build.sh, BuildLinux, core CI); open: a macOS build, the player in CI | a zip that runs on a clean PC |
| later | **bundled songs**: the game ships free songs with their own charts (the user's plan, like osu!), and reads any supported game's folder beside them; several folders at once | -- |
| later | **chart editor** (once the main game works) -- the native readers and the `.wch` writer are its foundation | -- |
