/*
 * src_chart.h -- the native chart reader: a game's own chart file, read as
 * it ships, into the engine's in-memory chart (a .wch image, PLAN.md 2.1 of
 * wwp3ds) and its camera track -- no import step.
 *
 *   Wai Wai Party (Switch)  stage/data_gz/<stem>.dat.gz (+ <stem>_ext.dat.gz)
 *                           52-byte header, version 10705, gzip
 *   GROOVE COASTER arcade   stage/<stem>.dat (+ <stem>_ext.dat)
 *                           the 44-byte legacy header, same sections;
 *                           the records parse as version 10702
 *
 * The image is what wwp3ds tools/chart2wch.py writes for the same chart,
 * byte for byte (core/tests/source_test.c checks it against imported .wch
 * files); the rules are that converter's (its docstring, and the comments
 * below).  The camera keys are section 4's records (render_cam_key_from_s4),
 * which tools/camfit.py exports as the .wcam sidecar.
 */
#ifndef UGCC_SRC_CHART_H
#define UGCC_SRC_CHART_H

#include "porttypes.h"
#include "render_project.h"
#include "rules.h"

typedef struct {
	u8*           blob;          /* the .wch image (malloc); max_chain_ref is 0, see below */
	u32           size;
	RenderCamKey* keys;          /* section 4 (malloc), NULL when the chart has none */
	u32           key_count;
	u32           src_version;   /* 10705, or 10702 for a legacy-header (arcade) chart */
	u32           type6_count;   /* multi-hit notes (the arcade uses them; chart.c expands them) */
	TimingList    lists[TL_COUNT];   /* UGCC: the chart's own Miss, Unmute, Limit, Mute lists (section 0, after
	                                    the BPM map: the main lane's; n = 0 when absent) -- the judge's windows
	                                    where the game sets no override (GC1EX; rules.h) */
} SrcChart;

/* Read `path` (.dat or .dat.gz) and its _ext sibling.  `stem` names the
 * chart in the image (NULL = the file name without .dat / .dat.gz).
 * Returns NULL on success, else a reason (static text or `err`, which is
 * filled when a formatted reason is needed).
 *
 * The image's max_chain_ref is left 0: it is the theoretical max chain,
 * which the caller fills from the loaded chart (score_theo_max_chain). */
const char* src_chart_read(const char* path, const char* stem, SrcChart* out, char* err, size_t err_n);

void src_chart_free(SrcChart* c);

/* True if the file name ends in .dat or .dat.gz (either case). */
bool src_chart_is_source_name(const char* path);

#endif /* UGCC_SRC_CHART_H */
