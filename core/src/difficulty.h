/*
 * difficulty.h -- how hard a chart plays, and the level the games would give
 * it (docs/chart-editor.md 11.2, step E6): a few measures of the notes, and a
 * linear model per game fitted on its own shipped charts and their listed
 * levels (tests/level_fit.c fits it and reports how close it comes).
 */
#ifndef UGCC_DIFFICULTY_H
#define UGCC_DIFFICULTY_H

#include "datfile.h"

typedef struct {
	u32   notes;              /* judged notes (AD-LIBs aside), DUAL SLIDE partners included */
	u32   adlibs;
	float seconds;            /* from the first note to the last one's end (30 at least) */
	float nps;                /* notes a second, on average */
	float peak;               /* ... over the densest 5 seconds */
	float slide;              /* fractions of the notes: slides (SLIDE, SLIDE HOLD, partners) */
	float two_hand;           /* CRITICAL, DUAL HOLD, DUAL SLIDE */
	float sustain;            /* HOLD, SLIDE HOLD, DUAL HOLD, SCRATCH, BEAT */
	float fast;               /* less than 150 ms after the note before */
	int   diff;               /* the slot it is for: 0 EASY .. 3 EXTRA / MASTER (-1: not said) */
} DfFeatures;

#define DF_FEATURES 11

/* The measures of a chart (`s` may be NULL: no partners); `diff` the slot it is for. */
void df_features(const DatChart* c, const DatSidecar* s, int diff, DfFeatures* f);
/* The model's inputs, in its order. */
void df_vector(const DfFeatures* f, double x[DF_FEATURES]);

enum { DF_WWP = 0, DF_GC1EX = 1, DF_GC4MAX = 2, DF_SCALES };
extern const char* const df_scale_names[DF_SCALES];     /* "Wai Wai Party" "GC1EX" "GC4MAX" */
extern const int df_scale_max[DF_SCALES];               /* the highest level each lists */

/* The level the game of `scale` would list for the chart (unrounded, within 1..max). */
float df_level(const DfFeatures* f, int scale);

/* A chart file (.dat / .dat.gz, its _ext beside it) measured and rated on every scale.
 * False if it does not read. */
bool df_rate_file(const char* path, int diff, DfFeatures* f, float level[DF_SCALES]);

#endif /* UGCC_DIFFICULTY_H */
