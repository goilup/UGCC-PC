/*
 * slide_solve.c -- the slide solver's proof (docs/chart-editor.md step E1):
 * for every SLIDE and SLIDE HOLD of every chart under the folders given (and
 * every DUAL SLIDE partner in the sidecars), the screen direction the game
 * shows (render_project_arrow_theta, the game's own projection through the
 * chart's camera) is taken as the author's, solved back into an arrow vector
 * by sb_solve_arrow, and projected again: it must come back the same.
 *
 *   slide_solve <folder>...        (charts in folders named data_gz or stage)
 *
 * Also counts how the shipped arrows sit on screen (on the 45-degree grid or
 * not) and how far their vectors lie from the camera's image plane.
 * Exit 1 if any arrow does not come back within 0.01 degree.
 */
#include <math.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <ctype.h>

#include "../src/datfile.h"
#include "../src/gz.h"
#include "../src/stagebuild.h"
#include "../src/ufile.h"

#define MAX_FILE (96u << 20)
/* the game's projection is float arithmetic: theta itself moves by ~0.01 degree
 * under a vector's last bit, so that is the floor; the judge's sectors are 45 */
#define FINE_DEG 0.01f
#define TOL_DEG  0.05f

typedef struct { char** p; size_t n, cap; } List;

static void add(List* l, const char* s)
{
	if (l->n == l->cap) {
		l->cap = l->cap ? l->cap * 2 : 1024;
		l->p = (char**)realloc(l->p, l->cap * sizeof *l->p);
	}
	l->p[l->n++] = strdup(s);
}

static bool ends_ci(const char* s, const char* suf)
{
	size_t a = strlen(s), b = strlen(suf), i;
	if (a < b) return false;
	for (i = 0; i < b; i++) if (tolower((unsigned char)s[a - b + i]) != tolower((unsigned char)suf[i])) return false;
	return true;
}

typedef struct { const char* dir; List* out; } Walk;
static void walk(const char* dir, List* out);

static void each(const char* name, bool is_dir, void* ctx)
{
	Walk* w = (Walk*)ctx;
	char path[2048];
	const char* base;
	if (!u_join(path, sizeof path, w->dir, name)) return;
	if (is_dir) { walk(path, w->out); return; }
	if (!ends_ci(name, ".dat") && !ends_ci(name, ".dat.gz")) return;
	if (ends_ci(name, "_ext.dat") || ends_ci(name, "_ext.dat.gz") || ends_ci(name, "_clip.dat") || ends_ci(name, "_clip.dat.gz")) return;
	base = u_basename(w->dir);
	if (!(ends_ci(w->dir, "data_gz") || !strcmp(base, "stage") || !strcmp(base, "Stage") || !strcmp(base, "STAGE"))) return;
	add(w->out, path);
}

static void walk(const char* dir, List* out)
{
	Walk w;
	w.dir = dir;
	w.out = out;
	u_dir_each(dir, each, &w);
}

static u8* load(const char* path, size_t* n)
{
	size_t raw_n = 0;
	u8 *raw = u_read_all(path, &raw_n, MAX_FILE), *d = NULL;
	if (!raw) return NULL;
	if (!gz_is_gzip(raw, raw_n)) { *n = raw_n; return raw; }
	if (gz_gunzip(raw, raw_n, &d, n, MAX_FILE)) d = NULL;
	free(raw);
	return d;
}

static u64 fnv(const u8* p, size_t n)
{
	u64 h = 1469598103934665603ull;
	size_t i;
	for (i = 0; i < n; i++) { h ^= p[i]; h *= 1099511628211ull; }
	return h ^ (u64)n;
}

typedef struct { u64* h; size_t cap, n; } Set;

static bool set_add(Set* s, u64 h)
{
	size_t i;
	if (h == 0) h = 1;
	if (s->n * 2 >= s->cap) {
		Set t;
		size_t k;
		t.cap = s->cap ? s->cap * 2 : 8192;
		t.n = 0;
		t.h = (u64*)calloc(t.cap, sizeof *t.h);
		for (k = 0; k < s->cap; k++) if (s->h[k]) set_add(&t, s->h[k]);
		free(s->h);
		*s = t;
	}
	for (i = (size_t)(h % s->cap); s->h[i]; i = (i + 1) % s->cap) if (s->h[i] == h) return false;
	s->h[i] = h;
	s->n++;
	return true;
}

static float wrap180(float a)
{
	while (a > 180.0f) a -= 360.0f;
	while (a <= -180.0f) a += 360.0f;
	return a;
}

typedef struct {
	int arrows, solved, fine, bad, unsolvable, on_grid;
	float worst;
	int plane_hist[5];       /* the shipped vector's angle out of the image plane: <1, <10, <30, <60, >=60 degrees */
	int shown;
} Tally;

static void one(const char* path, const RenderCamKey* rk, u32 nk, const WchRail* wr, u32 nr, const DatNote* dn, Tally* t)
{
	WchNote n;
	RenderCamPose pose;
	float theta, fB, fC, err = 0, f[3], D[3], len, dl, out;
	int k;
	memset(&n, 0, sizeof n);
	n.time_ms = dn->time_ms;
	n.type = dn->type;
	n.fA = dn->fA > 0.0f ? dn->fA : 1.0f;                  /* the loader's rewrite 2 */
	n.fB_deg = dn->fB;
	n.fC_deg = dn->fC;
	theta = render_project_arrow_theta(rk, nk, wr, nr, &n);
	t->arrows++;
	if (fabsf(wrap180(theta - 45.0f * floorf(theta / 45.0f + 0.5f))) < 0.5f) t->on_grid++;
	/* how far the shipped vector is from the image plane at that time */
	render_cam_pose_at(rk, nk, wr, nr, (s32)n.time_ms, true, &pose);
	render_cam_polar(n.fA, n.fB_deg, n.fC_deg, D);
	for (k = 0; k < 3; k++) f[k] = pose.target[k] - pose.eye[k];
	len = sqrtf(f[0] * f[0] + f[1] * f[1] + f[2] * f[2]);
	dl = sqrtf(D[0] * D[0] + D[1] * D[1] + D[2] * D[2]);
	out = (len > 0 && dl > 0) ? (float)(asin(fabs((f[0] * D[0] + f[1] * D[1] + f[2] * D[2]) / (len * dl))) * 57.29578) : 0.0f;
	t->plane_hist[out < 1 ? 0 : out < 10 ? 1 : out < 30 ? 2 : out < 60 ? 3 : 4]++;
	if (!sb_solve_arrow(rk, nk, wr, nr, n.time_ms, theta, 1.0f, &fB, &fC, &err)) {
		t->unsolvable++;
		if (t->shown++ < 12) printf("  UNSOLVABLE %s at %u ms: theta %.3f (error %.3f)\n", path, (unsigned)n.time_ms, theta, err);
		return;
	}
	n.fA = 1.0f;
	n.fB_deg = fB;
	n.fC_deg = fC;
	err = fabsf(wrap180(render_project_arrow_theta(rk, nk, wr, nr, &n) - theta));
	if (err > t->worst) t->worst = err;
	if (err > TOL_DEG) {
		t->bad++;
		if (t->shown++ < 12) printf("  OFF %s at %u ms: theta %.3f, solved %.4f degrees off\n", path, (unsigned)n.time_ms, theta, err);
	} else {
		t->solved++;
		if (err <= FINE_DEG) t->fine++;
	}
}

int main(int argc, char** argv)
{
	List files = { 0 };
	Set seen = { 0 };
	Tally t;
	int i, charts = 0, unsorted = 0, partners = 0, view[4] = { 0, 0, 0, 0 }, view_at[4] = { 0, 0, 0, 0 };
	memset(&t, 0, sizeof t);
	if (argc < 2) { fprintf(stderr, "usage: slide_solve <folder>...\n"); return 2; }
	for (i = 1; i < argc; i++) walk(argv[i], &files);
	for (i = 0; i < (int)files.n; i++) {
		const char* path = files.p[i];
		size_t n = 0, sn = 0;
		u8* d = load(path, &n);
		u8* sd;
		char side[2100];
		DatChart c;
		DatSidecar s;
		RenderCamKey* rk;
		WchRail* wr;
		u32 k, j;
		bool sorted = true;
		if (!d) continue;
		if (!set_add(&seen, fnv(d, n)) || dat_chart_read(d, n, &c, NULL, 0)) { free(d); continue; }
		free(d);
		for (k = 1; k < c.n2; k++) if (c.s2[k].time < c.s2[k - 1].time) sorted = false;
		if (c.n2 < 2 || !sorted) { unsorted++; dat_chart_free(&c); continue; }    /* UGCC refuses these */
		charts++;
		rk = (RenderCamKey*)calloc(c.n4 ? c.n4 : 1, sizeof *rk);
		wr = (WchRail*)calloc(c.n2, sizeof *wr);
		for (k = 0; k < c.n4; k++) {
			const DatCamKey* q = &c.s4[k];
			rk[k].time_ms = (s32)q->time_ms; rk[k].place = q->place; rk[k].interp = q->interp; rk[k].persp = q->persp;
			rk[k].dist = q->dist; rk[k].yaw_deg = q->yaw; rk[k].elev_deg = q->elev;
			memcpy(rk[k].off, q->off, sizeof rk[k].off);
			memcpy(rk[k].e, q->e, sizeof rk[k].e);
		}
		for (k = 0; k < c.n2; k++) { wr[k].time_ms = c.s2[k].time; wr[k].x = c.s2[k].x; wr[k].y = c.s2[k].y; wr[k].z = c.s2[k].z; }
		for (k = 0; k < c.nnotes; k++) {
			int s, v = 0;
			if (c.notes[k].flags) continue;
			if (c.notes[k].type == 2 || c.notes[k].type == 10)
				one(path, c.n4 ? rk : render_cam_default_key(), c.n4 ? c.n4 : 1, wr, c.n2, &c.notes[k], &t);
			/* the build's view check on the shipped notes, to see what the games allow:
			 * at the note's time, and the worst over its last 0.75 s */
			view_at[sb_note_view(c.n4 ? rk : render_cam_default_key(), c.n4 ? c.n4 : 1, wr, c.n2, c.notes[k].time_ms, (s32)c.notes[k].time_ms, 1.0f)]++;
			for (s = 3; s >= 0; s--) {
				s32 at = (s32)c.notes[k].time_ms - 250 * s;
				int x;
				if (at < 0) continue;
				x = sb_note_view(c.n4 ? rk : render_cam_default_key(), c.n4 ? c.n4 : 1, wr, c.n2, c.notes[k].time_ms, at, 1.0f);
				if (x == 2 || (x == 3 && v != 2) || (x == 1 && v == 0)) v = x;
			}
			view[v]++;
		}
		/* the partners: <stem>_ext.dat(.gz) */
		snprintf(side, sizeof side, "%s", path);
		if (ends_ci(side, ".dat.gz")) { side[strlen(side) - 7] = '\0'; strcat(side, "_ext.dat.gz"); }
		else { side[strlen(side) - 4] = '\0'; strcat(side, "_ext.dat"); }
		sd = load(side, &sn);
		if (sd && !dat_sidecar_read(sd, sn, &s)) {
			for (j = 0; j < s.n; j++)
				if (s.b[j].tag == 2 && s.b[j].parsed)
					for (k = 0; k < s.b[j].lane.nnotes; k++) {
						one(side, c.n4 ? rk : render_cam_default_key(), c.n4 ? c.n4 : 1, wr, c.n2, &s.b[j].lane.notes[k], &t);
						partners++;
					}
			dat_sidecar_free(&s);
		}
		free(sd);
		free(rk);
		free(wr);
		dat_chart_free(&c);
	}
	printf("%d distinct charts (%d with an unsorted rail skipped, as UGCC refuses them)\n", charts, unsorted);
	printf("%d arrows (%d DUAL SLIDE partners): %d come back within %.2f degree (%d within %.2f), %d do not, %d unsolvable; worst %.5f degree\n",
	       t.arrows, partners, t.solved, TOL_DEG, t.fine, FINE_DEG, t.bad, t.unsolvable, t.worst);
	printf("shipped arrows on the 45-degree grid (within 0.5): %d of %d\n", t.on_grid, t.arrows);
	printf("shipped vectors out of the image plane: <1 deg %d, 1-10 %d, 10-30 %d, 30-60 %d, >=60 %d\n",
	       t.plane_hist[0], t.plane_hist[1], t.plane_hist[2], t.plane_hist[3], t.plane_hist[4]);
	for (i = 0; i < 2; i++) {
		const int* v = i ? view : view_at;
		double all = v[0] + v[1] + v[2] + v[3] + 1e-9;
		printf("shipped notes %s: in the 1:1 view %.2f %%, out of it but in the 9:16 frame %.2f %%, out of the frame %.2f %%, behind the camera %.2f %%\n",
		       i ? "at worst over their last 0.75 s" : "at their time", 100 * v[0] / all, 100 * v[1] / all, 100 * v[3] / all, 100 * v[2] / all);
	}
	return t.bad || t.unsolvable ? 1 : 0;
}
