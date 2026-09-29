# core/ -- where it came from

`core/src` is the platform-free engine of the wwp3ds port (D:/WWP/3ds, "Untitled
Groove Coaster Clone"), copied on 2026-09-29 from its working tree at commit
`75df8fe` plus that tree's then-uncommitted `src/config.c`, `src/config.h` and
`src/input.h` (the round-5 options work).

| file | from wwp3ds | UGCC changes |
|---|---|---|
| chart.c / chart.h | src/ | accepts `src_version` 10702 (arcade) as well as 10705; keeps the last refusal in `chart_last_reason` (ugcc_last_error); guards its own `_CRT_*` defines |
| formats.h | src/ | `WCH_SRC_VERSION_ARCADE` 10702 |
| judge.c/h, score.c/h, render_project.c/h, config.c/h | src/ | none |
| input.h, porttypes.h, formats_stage.h, item_ids.h | src/ | none |
| input_sides.c/h | new | `input_derive_sides` copied from wwp3ds src/input.c unchanged; the autoplay (`ap_*`) with its frame counts as milliseconds |
| ugcc_api.c, ../include/ugcc_core.h | new | the C API |

The plan (docs/PLAN.md 1) is one shared copy for both ports (a submodule).
Until then, a fix to a shared module is made in both repos and noted here.
