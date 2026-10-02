/*
 * difficulty.c -- how hard a chart plays (difficulty.h).
 */
#include <math.h>
#include <stdlib.h>
#include <string.h>

#include "difficulty.h"
#include "gz.h"
#include "ufile.h"

const char* const df_scale_names[DF_SCALES] = { "Wai Wai Party", "GC1EX", "GC4MAX" };
const int df_scale_max[DF_SCALES] = { 15, 10, 15 };

/* the models: level = w . x (df_vector's order: 1, log(1 + nps), log(1 + peak), slide, two_hand,
 * sustain, fast, log(1 + notes), NORMAL, HARD, EXTRA / MASTER), fitted by tests/level_fit.c on each
 * game's shipped Standard charts and listed levels.  Rating the songs of odd ids with the fit on the
 * even ones (and back), they come within one level of the list for 90 % of Wai Wai Party's 2,408
 * charts, 92 % of GC1EX's 740 and 86 % of GC4MAX's 2,263, off by 0.7, 0.7 and 0.8 on average. */
static const double k_w[DF_SCALES][DF_FEATURES] = {
	{ -6.8291, 1.3318, 2.7580, 1.7008, 1.8493, 2.1380, 2.2486, 0.8511, 1.7302, 3.2705, 4.2636 },   /* Wai Wai Party */
	{ -2.2747, 0.8434, 1.9525, 1.9507, 1.8904, 0.5615, 1.2768, 0.3287, 0.9893, 2.2397, 2.3120 },   /* GC1EX */
	{ -3.7411, 2.1192, 2.0237, 2.6800, 1.0803, 1.6938, 3.1862, 0.2483, 1.2618, 2.7916, 3.4710 },   /* GC4MAX */
};

static double beat_ms_at(const DatChart* c, u32 t)
{
	u32 i, bpm = c->s0.bpm_n ? c->s0.bpm[0].bpm : 120;
	for (i = 0; i < c->s0.bpm_n; i++) if (c->s0.bpm[i].time_ms <= t) bpm = c->s0.bpm[i].bpm;
	return bpm ? 60000.0 / bpm : 500.0;
}

static int cmp_u32(const void* a, const void* b)
{
	u32 x = *(const u32*)a, y = *(const u32*)b;
	return x < y ? -1 : x > y;
}

void df_features(const DatChart* c, const DatSidecar* s, int diff, DfFeatures* f)
{
	u32 i, j, k, n = 0, partners = 0, slides = 0, two = 0, sus = 0, fast = 0, mains = 0, cap, best = 0;
	u32* t;
	double first = -1, last = 0, prev = -1;
	memset(f, 0, sizeof *f);
	f->diff = diff;
	if (s)
		for (k = 0; k < s->n; k++)
			if (s->b[k].tag == 2 && s->b[k].parsed) partners += s->b[k].lane.nnotes;
	cap = c->nnotes + partners + 1;
	t = (u32*)malloc(cap * sizeof *t);
	if (!t) return;
	for (i = 0; i < c->nnotes; i++) {
		const DatNote* d = &c->notes[i];
		double end = d->time_ms;
		u32 hits = 1;
		if (d->flags) { f->adlibs++; continue; }
		switch (d->type) {
		case 2: slides++; break;
		case 3: case 4: case 5: sus++; break;
		case 6: hits = d->g47 > 1 ? d->g47 : 1; break;
		case 9: two++; break;
		case 10: slides++; sus++; break;
		case 15: two++; sus++; break;
		default: break;
		}
		if (d->length > 0) end += d->length * beat_ms_at(c, d->time_ms);
		if (d->type == 6 && hits > 1) end += (hits - 1) * d->g4b * beat_ms_at(c, d->time_ms);
		n += hits;
		t[mains++] = d->time_ms;
		if (prev >= 0 && d->time_ms - prev < 150.0) fast++;
		prev = d->time_ms;
		if (first < 0) first = d->time_ms;
		if (end > last) last = end;
	}
	if (s)
		for (k = 0; k < s->n; k++)
			if (s->b[k].tag == 2 && s->b[k].parsed)
				for (j = 0; j < s->b[k].lane.nnotes && mains < cap; j++) {
					t[mains++] = s->b[k].lane.notes[j].time_ms;
					n++;
					slides++;
					two++;
				}
	f->notes = n;
	f->seconds = (float)fmax(30.0, (last - (first < 0 ? 0 : first)) / 1000.0);
	f->nps = n / f->seconds;
	qsort(t, mains, sizeof *t, cmp_u32);
	for (i = 0, j = 0; i < mains; i++) {
		while (t[i] - t[j] > 5000u) j++;
		if (i - j + 1 > best) best = i - j + 1;
	}
	f->peak = best / 5.0f;
	if (n) {
		f->slide = (float)slides / n;
		f->two_hand = (float)two / n;
		f->sustain = (float)sus / n;
	}
	if (mains > 1) f->fast = (float)fast / (mains - 1);
	free(t);
}

void df_vector(const DfFeatures* f, double x[DF_FEATURES])
{
	x[0] = 1.0;
	x[1] = log1p(f->nps);
	x[2] = log1p(f->peak);
	x[3] = f->slide;
	x[4] = f->two_hand;
	x[5] = f->sustain;
	x[6] = f->fast;
	x[7] = log1p((double)f->notes);
	x[8] = f->diff == 1;
	x[9] = f->diff == 2;
	x[10] = f->diff == 3;
}

float df_level(const DfFeatures* f, int scale)
{
	double x[DF_FEATURES], v = 0;
	int k;
	if (scale < 0 || scale >= DF_SCALES) return 0;
	df_vector(f, x);
	for (k = 0; k < DF_FEATURES; k++) v += k_w[scale][k] * x[k];
	if (v < 1.0) v = 1.0;
	if (v > df_scale_max[scale]) v = df_scale_max[scale];
	return (float)v;
}

static u8* load(const char* path, size_t* n)
{
	size_t raw_n = 0;
	u8 *raw = u_read_all(path, &raw_n, 96u << 20), *d = NULL;
	if (!raw) return NULL;
	if (!gz_is_gzip(raw, raw_n)) { *n = raw_n; return raw; }
	if (gz_gunzip(raw, raw_n, &d, n, 96u << 20)) d = NULL;
	free(raw);
	return d;
}

bool df_rate_file(const char* path, int diff, DfFeatures* f, float level[DF_SCALES])
{
	size_t n = 0, sn = 0, l = strlen(path);
	u8 *d = load(path, &n), *sd = NULL;
	char side[1400];
	DatChart c;
	DatSidecar s;
	bool has_s = false;
	int k;
	if (!d) return false;
	if (dat_chart_read(d, n, &c, NULL, 0)) { free(d); return false; }
	free(d);
	if (l > 7 && !strcmp(path + l - 7, ".dat.gz") && l + 8 < sizeof side) { memcpy(side, path, l - 7); strcpy(side + l - 7, "_ext.dat.gz"); }
	else if (l > 4 && l + 8 < sizeof side) { memcpy(side, path, l - 4); strcpy(side + l - 4, "_ext.dat"); }
	else side[0] = '\0';
	if (side[0] && (sd = load(side, &sn)) != NULL) has_s = dat_sidecar_read(sd, sn, &s) == NULL;
	free(sd);
	df_features(&c, has_s ? &s : NULL, diff, f);
	if (has_s) dat_sidecar_free(&s);
	dat_chart_free(&c);
	for (k = 0; k < DF_SCALES; k++) level[k] = df_level(f, k);
	return true;
}
