# core/ -- where it came from

`core/src` is the platform-free engine of the wwp3ds port (D:/WWP/3ds, "Untitled
Groove Coaster Clone"), copied on 2026-09-29 from its working tree at commit
`75df8fe` plus that tree's then-uncommitted `src/config.c`, `src/config.h` and
`src/input.h` (the round-5 options work).

| file | from wwp3ds | UGCC changes |
|---|---|---|
| chart.c / chart.h | src/ | `orig_type` (items.c; freed by chart_free); accepts `src_version` 10702 (arcade) as well as 10705; keeps the last refusal in `chart_last_reason` (ugcc_last_error); guards its own `_CRT_*` defines; `chart_load_blob` (chart_load split: the checks on an image already in memory) |
| formats.h | src/ | `WCH_SRC_VERSION_ARCADE` 10702 |
| score.c / score.h | src/ | `score_theo_max_chain` (the existing all-GREAT simulation, exposed for the native readers) |
| judge.c/h | src/ | the game's own windows (2026-09-30, UGCC docs/timing.md): an override of 0 takes the chart's own Unmute / Limit lists at the mark (`judge_set_timing_lists`), and on arcade data a beat is the song's own (`song_beats`; the miss lead and the 0.2-beat SLIDE widening too); the items (2026-09-30, UGCC docs/items.md): JUST from the Item or the on / off `ItemToggles`, applied before SAFE (so SAFE can turn JUST's MISS into a GOOD); BREAK's 10-MISS countdown (`judge_item_left`); a mark keeps the window of the chart's own type after a chart item (`Chart.orig_type`). **For wwp3ds too**: its main.c forcing autoplay for MUSIC PLAYER / PERFECT PLAYER is wrong (they only play the note sounds at the chart's times) |
| config.c/h | src/ | `ItemToggles` (a bit per item id); `config_apply_rules` (a game's own rules at the play's difficulty, rules.h) and `song_beats` |
| render_project.c/h | src/ | none |
| items.c/h | new | EASY TARGET / ONE HAND: the mark types converted as a play begins (Wai Wai Party's chart loader 0x4feac..0x50300) |
| input.h, porttypes.h, formats_stage.h, item_ids.h | src/ | none |
| input_sides.c/h | new | `input_derive_sides` copied from wwp3ds src/input.c unchanged; the autoplay (`ap_*`) with its frame counts as milliseconds, and (2026-10-03) no SCRATCH / BEAT input past the mark's end and a SCRATCH or HOLD let go before a both-hands mark inside it (`ap_cut`). **For wwp3ds too**: its autoplay loses the mark after a SCRATCH / BEAT the same way |
| rules.c/h | new | a game's system.cfg read (JudgTimeOffset, GameTimeOffset, GreatMinTime, the windows, Scratch / BeatEnableTime, LeverChatteringTime ...; Wai Wai Party's *Key variants), the charts' timing lists evaluated (docs/timing.md) |
| src_chart.c/h | new | the main lane's four timing lists after the BPM map in section 0 (`SrcChart.lists`); the native chart reader: a game's .dat / .dat.gz (+ _ext) -> the .wch image, the rules of wwp3ds tools/chart2wch.py (byte-identical on all 740 GC1EX charts, tools/test_native_reader.py) but one: a sustain crossing a tempo change ends at its start tempo, t + length x 60000 / bpm(t), as the game does (chart2wch.py integrates; 2026-10-03, 0.1.3: GC4MAX 93 / GC1EX 18 / Wai Wai Party 207 such sustains, no note inside one read this way, 25 integrated) |
| gamedir.c/h, media.c/h, gz.c/h, ufile.c/h | new | game folder detection (the arcade; Wai Wai Party's base / update / DLC romfs merged) and song lists, WAV / Nintendo Opus / DDS / BNTX decoding, gzip, UTF-8 file access |
| texdec.c/h | new | BC1-BC3 / BC7 and the Tegra block-linear de-swizzle: C transcriptions of the user's PC port's spec-derived decoders (D:/WWP/port/platform/bc_decode.cpp, tegra_swizzle.h; tables checked equal) |
| stage.c/h | new | the 3D stage: the chart's scene sections and .tumo models read from the originals; the evaluation is wwp3ds src/render_stage.c's portable half (key search, matrices, colour, visibility, hue, background, fog) function for function, without the 3DS machinery (sidecars, clusters, clipping, the _clip bitmap); but the background also gives the 3 x 3 grid's nine colours when extension block 1's flag is set (game.decrypted.exe 0x641db0; 2026-10-04, 0.1.3) |
| third_party/opus | submodule | libopus v1.4 (xiph/opus, BSD), the decoder for Nintendo Opus; built into ugcc_core.dll by build.ps1 with the flags of D:/WWP/port/build_opus.sh |
| ugcc_api.c, ../include/ugcc_core.h | new | the C API |

The plan (docs/PLAN.md 1) is one shared copy for both ports (a submodule).
Until then, a fix to a shared module is made in both repos and noted here.
