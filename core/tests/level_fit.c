/*
 * level_fit.c -- the level model of difficulty.h fitted on a game's shipped
 * charts and the levels its song list gives them (docs/chart-editor.md step E6).
 *
 *   level_fit <game folder>...
 *
 * For each game (Wai Wai Party; an arcade version: GC4MAX when its list goes
 * past level 10, else GC1EX): every Standard chart with a level, measured
 * (df_features); a least-squares fit of the level on df_vector, checked by
 * fitting on half the songs and rating the other half (and the other way
 * round); then the fit on every song, printed as difficulty.c's table row,
 * and how the model now in difficulty.c does.
 */
#include <math.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#include "../src/datfile.h"
#include "../src/difficulty.h"
#include "../src/gamedir.h"

typedef struct { double x[DF_FEATURES]; double level; u32 song; DfFeatures f; } Row;

/* least squares with a touch of ridge: w = (X'X + l I)^-1 X'y over rows with (song & 1) != skip */
static bool fit(const Row* r, u32 n, int skip, double w[DF_FEATURES])
{
	double a[DF_FEATURES][DF_FEATURES + 1];
	int i, j, k;
	u32 m;
	memset(a, 0, sizeof a);
	for (m = 0; m < n; m++) {
		if (skip >= 0 && (int)(r[m].song & 1u) == skip) continue;
		for (i = 0; i < DF_FEATURES; i++) {
			for (j = 0; j < DF_FEATURES; j++) a[i][j] += r[m].x[i] * r[m].x[j];
			a[i][DF_FEATURES] += r[m].x[i] * r[m].level;
		}
	}
	for (i = 1; i < DF_FEATURES; i++) a[i][i] += 1e-3;
	for (i = 0; i < DF_FEATURES; i++) {
		int p = i;
		for (k = i + 1; k < DF_FEATURES; k++) if (fabs(a[k][i]) > fabs(a[p][i])) p = k;
		if (fabs(a[p][i]) < 1e-12) return false;
		if (p != i) for (j = 0; j <= DF_FEATURES; j++) { double t = a[i][j]; a[i][j] = a[p][j]; a[p][j] = t; }
		for (k = 0; k < DF_FEATURES; k++) {
			double q;
			if (k == i) continue;
			q = a[k][i] / a[i][i];
			for (j = i; j <= DF_FEATURES; j++) a[k][j] -= q * a[i][j];
		}
	}
	for (i = 0; i < DF_FEATURES; i++) w[i] = a[i][DF_FEATURES] / a[i][i];
	return true;
}

static double predict(const double w[DF_FEATURES], const double x[DF_FEATURES], int max)
{
	double v = 0;
	int k;
	for (k = 0; k < DF_FEATURES; k++) v += w[k] * x[k];
	return v < 1 ? 1 : v > max ? max : v;
}

typedef struct { double mae; double exact, within1; u32 n; } Score;

static Score score(const Row* r, u32 n, int only, const double* w, int scale)
{
	Score s;
	u32 m;
	memset(&s, 0, sizeof s);
	for (m = 0; m < n; m++) {
		double p, e;
		if (only >= 0 && (int)(r[m].song & 1u) != only) continue;
		p = w ? predict(w, r[m].x, df_scale_max[scale]) : df_level(&r[m].f, scale);
		e = fabs(p - r[m].level);
		s.mae += e;
		if (fabs(floor(p + 0.5) - r[m].level) < 0.5) s.exact++;
		if (fabs(floor(p + 0.5) - r[m].level) < 1.5) s.within1++;
		s.n++;
	}
	if (s.n) { s.mae /= s.n; s.exact = 100 * s.exact / s.n; s.within1 = 100 * s.within1 / s.n; }
	return s;
}

int main(int argc, char** argv)
{
	int a;
	if (argc < 2) { fprintf(stderr, "usage: level_fit <game folder>...\n"); return 2; }
	for (a = 1; a < argc; a++) {
		GameDir g;
		const char* e = gamedir_open(argv[a], &g);
		Row* rows;
		u32 n = 0, i, k, maxlv = 0;
		int scale, half;
		double w[DF_FEATURES], wh[2][DF_FEATURES];
		if (e) { fprintf(stderr, "%s: %s\n", argv[a], e); continue; }
		rows = (Row*)calloc((size_t)g.count * 4 + 1, sizeof *rows);
		for (i = 0; i < g.count; i++)
			for (k = 0; k < 4; k++) {
				const GdSong* s = &g.songs[i];
				float lv[DF_SCALES];
				if (!s->has_chart[k] || !s->level[k] || s->text[GD_TEXT_CUSTOM_DIR][0]) continue;
				if (!df_rate_file(s->text[GD_TEXT_CHART_PATH + k], (int)k, &rows[n].f, lv)) continue;
				if (rows[n].f.notes < 10) continue;
				df_vector(&rows[n].f, rows[n].x);
				rows[n].level = s->level[k];
				rows[n].song = s->id;
				if (s->level[k] > maxlv) maxlv = s->level[k];
				n++;
			}
		scale = g.kind == GD_WWP ? DF_WWP : maxlv > 10 ? DF_GC4MAX : DF_GC1EX;
		printf("%s: %s, %u charts with a level (1..%u)\n", argv[a], df_scale_names[scale], (unsigned)n, (unsigned)maxlv);
		for (half = 0; half < 2; half++) {
			Score s;
			if (!fit(rows, n, half, wh[half])) { printf("  the fit failed\n"); continue; }
			s = score(rows, n, half, wh[half], scale);
			printf("  fitted on the %s ids, rating the %s ones (%u): off by %.2f on average, %.1f %% exact, %.1f %% within 1\n",
			       half ? "even" : "odd", half ? "odd" : "even", (unsigned)s.n, s.mae, s.exact, s.within1);
		}
		if (fit(rows, n, -1, w)) {
			Score s = score(rows, n, -1, w, scale), cur = score(rows, n, -1, NULL, scale);
			printf("  fitted on all: off by %.2f, %.1f %% exact, %.1f %% within 1   (the model in difficulty.c: off by %.2f, %.1f %% within 1)\n",
			       s.mae, s.exact, s.within1, cur.mae, cur.within1);
			printf("  { ");
			for (k = 0; k < DF_FEATURES; k++) printf("%.4f%s", w[k], k + 1 < DF_FEATURES ? ", " : " },   /* ");
			printf("%s */\n", df_scale_names[scale]);
		}
		free(rows);
		gamedir_close(&g);
	}
	return 0;
}

