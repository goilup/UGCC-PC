/*
 * tumo_roundtrip.c -- the model writer's proof (tumo.h; docs/chart-editor.md,
 * the stage editor's own models):
 *
 *   tumo_roundtrip <folder>...
 *
 * Every .tumo under the folders is read into the lossless model and written
 * back: it must come back byte for byte.  On the way, what tumo_from_mesh
 * assumes is counted on the shipped models: the edge list is the unique
 * undirected edges of every face, a layer's index count is 3 a triangle, 6 a
 * quad and 2 a segment, and the box's fourth value is the length of the
 * corner.  Exit 1 if any file does not come back.
 */
#include <math.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <ctype.h>

#include "../src/tumo.h"
#include "../src/ufile.h"

typedef struct { char** p; size_t n, cap; } List;

static void add(List* l, const char* s)
{
	if (l->n == l->cap) { l->cap = l->cap ? l->cap * 2 : 4096; l->p = (char**)realloc(l->p, l->cap * sizeof *l->p); }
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
	if (!u_join(path, sizeof path, w->dir, name)) return;
	if (is_dir) walk(path, w->out);
	else if (ends_ci(name, ".tumo")) add(w->out, path);
}
static void walk(const char* dir, List* out) { Walk w; w.dir = dir; w.out = out; u_dir_each(dir, each, &w); }

static u64 fnv(const u8* p, size_t n)
{
	u64 h = 1469598103934665603ull;
	size_t i;
	for (i = 0; i < n; i++) { h ^= p[i]; h *= 1099511628211ull; }
	return h ^ (u64)n;
}

static int cmp_u64(const void* a, const void* b) { u64 x = *(const u64*)a, y = *(const u64*)b; return x < y ? -1 : x > y; }

static float fl(u32 u) { float f; memcpy(&f, &u, 4); return f; }

/* whether the object's edge list is the unique undirected edge set of its faces */
static bool edges_are_faces(const TmObject* o)
{
	u64 *a, *b;
	u32 na = 0, nb = 0, k, f, i;
	size_t cap = 16;
	bool same;
	for (k = 0; k < o->nlayers; k++) cap += o->layers[k].ncorners;
	a = (u64*)malloc(cap * sizeof *a);
	b = (u64*)malloc(((size_t)o->nedges + 1) * sizeof *b);
	if (!a || !b) { free(a); free(b); return false; }
	for (k = 0; k < o->nlayers; k++) {
		const TmLayer* L = &o->layers[k];
		u32 at = 0;
		for (f = 0; f < L->nfaces; f++) {
			u32 c = L->corners[f];
			for (i = 0; i < c; i++) {
				u32 x = (u32)L->c[at + i].v, y = (u32)L->c[at + (i + 1) % c].v;
				if (c == 2 && i == 1) break;
				if (x != y) a[na++] = x < y ? ((u64)x << 32) | y : ((u64)y << 32) | x;
			}
			at += c;
		}
	}
	for (k = 0; k < o->nedges; k++) {
		u32 x = (u32)o->edges[k * 2], y = (u32)o->edges[k * 2 + 1];
		b[nb++] = x < y ? ((u64)x << 32) | y : ((u64)y << 32) | x;
	}
	qsort(a, na, sizeof *a, cmp_u64);
	qsort(b, nb, sizeof *b, cmp_u64);
	{
		u32 m = 0;
		for (i = 0; i < na; i++) if (!m || a[i] != a[m - 1]) a[m++] = a[i];
		na = m;
	}
	same = na == nb && !memcmp(a, b, (size_t)na * sizeof *a);
	free(a);
	free(b);
	return same;
}

int main(int argc, char** argv)
{
	List files = { 0 };
	u64* seen;
	size_t nseen = 0, i;
	int a, read_bad = 0, same = 0, differ = 0, distinct = 0;
	u32 objects = 0, edges_ok = 0, layers = 0, count_ok = 0, boxes = 0, box_len_ok = 0, box_zero = 0;
	if (argc < 2) { fprintf(stderr, "usage: tumo_roundtrip <folder>...\n"); return 2; }
	for (a = 1; a < argc; a++) walk(argv[a], &files);
	seen = (u64*)malloc((files.n + 1) * sizeof *seen);
	for (i = 0; i < files.n; i++) {
		size_t n = 0, wn = 0, k;
		u8* d = u_read_all(files.p[i], &n, 64u << 20);
		u8* w;
		TumoFile t;
		u64 h;
		bool dup = false;
		const char* e;
		if (!d) continue;
		h = fnv(d, n);
		for (k = 0; k < nseen && !dup; k++) dup = seen[k] == h;
		if (dup) { free(d); continue; }
		seen[nseen++] = h;
		distinct++;
		e = tumo_read(d, n, &t);
		if (e) { if (read_bad++ < 8) printf("  not read: %s: %s\n", files.p[i], e); free(d); continue; }
		w = tumo_write(&t, &wn);
		if (w && wn == n && !memcmp(w, d, n)) same++;
		else if (differ++ < 8) printf("  differs: %s\n", files.p[i]);
		for (k = 0; k < t.nobj; k++) {
			const TmObject* o = &t.obj[k];
			u32 L;
			objects++;
			if (edges_are_faces(o)) edges_ok++;
			for (L = 0; L < o->nlayers; L++) {
				const TmLayer* y = &o->layers[L];
				u32 f, want = 0;
				for (f = 0; f < y->nfaces; f++) want += y->mode == 0 ? (y->corners[f] == 4 ? 6 : 3) : y->corners[f];
				layers++;
				if ((u32)y->index_count == want) count_ok++;
			}
			{
				float mx[3], mn[3];
				int c;
				for (c = 0; c < 3; c++) { mx[c] = fl(o->box[c]); mn[c] = fl(o->box[4 + c]); }
				boxes++;
				if (!o->box[0] && !o->box[1] && !o->box[2] && !o->box[3] && !o->box[4] && !o->box[5] && !o->box[6] && !o->box[7]) box_zero++;
				else if (fabsf(fl(o->box[3]) - sqrtf(mx[0] * mx[0] + mx[1] * mx[1] + mx[2] * mx[2])) < 1e-3f * (1 + fl(o->box[3])) &&
				         fabsf(fl(o->box[7]) - sqrtf(mn[0] * mn[0] + mn[1] * mn[1] + mn[2] * mn[2])) < 1e-3f * (1 + fl(o->box[7]))) box_len_ok++;
			}
		}
		free(w);
		tumo_free(&t);
		free(d);
	}
	printf("%zu .tumo files, %d distinct: %d written back byte-identical, %d differ, %d not read\n", files.n, distinct, same, differ, read_bad);
	printf("objects %u: edge list = the faces' unique edges in %u; layers %u: index count = 3 / 6 / 2 a face in %u\n", objects, edges_ok, layers, count_ok);
	printf("boxes %u: all zero %u, the fourth values the corners' lengths %u\n", boxes, box_zero, box_len_ok);
	return differ || read_bad ? 1 : 0;
}
