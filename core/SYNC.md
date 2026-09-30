# core/ -- where it came from

`core/src` is the platform-free engine of the wwp3ds port (D:/WWP/3ds, "Untitled
Groove Coaster Clone"), copied on 2026-09-29 from its working tree at commit
`75df8fe` plus that tree's then-uncommitted `src/config.c`, `src/config.h` and
`src/input.h` (the round-5 options work).

| file | from wwp3ds | UGCC changes |
|---|---|---|
| chart.c / chart.h | src/ | accepts `src_version` 10702 (arcade) as well as 10705; keeps the last refusal in `chart_last_reason` (ugcc_last_error); guards its own `_CRT_*` defines; `chart_load_blob` (chart_load split: the checks on an image already in memory) |
| formats.h | src/ | `WCH_SRC_VERSION_ARCADE` 10702 |
| score.c / score.h | src/ | `score_theo_max_chain` (the existing all-GREAT simulation, exposed for the native readers) |
| judge.c/h, render_project.c/h, config.c/h | src/ | none |
| input.h, porttypes.h, formats_stage.h, item_ids.h | src/ | none |
| input_sides.c/h | new | `input_derive_sides` copied from wwp3ds src/input.c unchanged; the autoplay (`ap_*`) with its frame counts as milliseconds |
| src_chart.c/h | new | the native chart reader: a game's .dat / .dat.gz (+ _ext) -> the .wch image, the rules of wwp3ds tools/chart2wch.py (byte-identical on all 740 GC1EX charts, tools/test_native_reader.py) |
| gamedir.c/h, media.c/h, gz.c/h, ufile.c/h | new | game folder detection (the arcade; Wai Wai Party's base / update / DLC romfs merged) and song lists, WAV / Nintendo Opus / DDS / BNTX decoding, gzip, UTF-8 file access |
| texdec.c/h | new | BC1-BC3 / BC7 and the Tegra block-linear de-swizzle: C transcriptions of the user's PC port's spec-derived decoders (D:/WWP/port/platform/bc_decode.cpp, tegra_swizzle.h; tables checked equal) |
| stage.c/h | new | the 3D stage: the chart's scene sections and .tumo models read from the originals; the evaluation is wwp3ds src/render_stage.c's portable half (key search, matrices, colour, visibility, hue, background, fog) function for function, without the 3DS machinery (sidecars, clusters, clipping, the _clip bitmap) |
| third_party/opus | submodule | libopus v1.4 (xiph/opus, BSD), the decoder for Nintendo Opus; built into ugcc_core.dll by build.ps1 with the flags of D:/WWP/port/build_opus.sh |
| ugcc_api.c, ../include/ugcc_core.h | new | the C API |

The plan (docs/PLAN.md 1) is one shared copy for both ports (a submodule).
Until then, a fix to a shared module is made in both repos and noted here.
