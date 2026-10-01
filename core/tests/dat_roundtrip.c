/*
 * dat_roundtrip.c -- the chart writer's proof (docs/chart-editor.md, step E0):
 * every chart, _ext and _clip file under the folders given is read with
 * datfile.c and written back, and the bytes must be identical.  Gzipped files
 * are also compressed again with gz_gzip and read back.
 *
 *   dat_roundtrip <folder>...      (files in folders named data_gz or stage, recursively)
 *
 * Prints the failures (the first few of each kind, with where the bytes part)
 * and what the files hold that the model keeps only as bytes.  Exit 1 if any
 * file does not read or does not come back the same.
 */
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <ctype.h>

#include "../src/datfile.h"
#include "../src/gz.h"
#include "../src/ufile.h"

#define MAX_FILE (96u << 20)
#define SHOW     12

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

/* Whether the chart a sidecar or bitmap belongs to is beside it: <stem minus
 * its suffix>.dat or .dat.gz in the same folder. */
static bool has_chart(const char* path, const char* stem, size_t suffix)
{
	char dir[2048], name[1024], p[2048];
	size_t dl = strlen(path) - strlen(u_basename(path));
	if (dl >= sizeof dir || strlen(stem) - suffix + 8 > sizeof name) return true;
	memcpy(dir, path, dl);
	dir[dl] = '\0';
	memcpy(name, stem, strlen(stem) - suffix);
	strcpy(name + strlen(stem) - suffix, ".dat");
	if (u_join(p, sizeof p, dir, name) && u_is_file(p)) return true;
	strcat(name, ".gz");
	return u_join(p, sizeof p, dir, name) && u_is_file(p);
}

typedef struct { const char* dir; List* out; } Walk;

static void walk(const char* dir, List* out);

static void each(const char* name, bool is_dir, void* ctx)
{
	Walk* w = (Walk*)ctx;
	char path[2048];
	if (!u_join(path, sizeof path, w->dir, name)) return;
	if (is_dir) { walk(path, w->out); return; }
	if (!ends_ci(name, ".dat") && !ends_ci(name, ".dat.gz")) return;
	{
		/* only files in a folder named data_gz or stage */
		const char* base = u_basename(w->dir);
		if (!(ends_ci(w->dir, "data_gz") || !strcmp(base, "stage") || !strcmp(base, "Stage") || !strcmp(base, "STAGE"))) return;
	}
	add(w->out, path);
}

static void walk(const char* dir, List* out)
{
	Walk w;
	w.dir = dir;
	w.out = out;
	u_dir_each(dir, each, &w);
}

/* FNV-1a over the bytes: the distinct contents (GAMEUPDATE repeats MAINGAME) */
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

typedef struct {
	int files, distinct, bad_read, bad_write, ok;
	int shown_read, shown_write;
} Tally;

static void show_diff(const char* path, const u8* a, size_t an, const u8* b, size_t bn, const DatChart* c, const u8* orig)
{
	size_t i = 0, lim = an < bn ? an : bn;
	while (i < lim && a[i] == b[i]) i++;
	printf("  DIFF %s: sizes %lu -> %lu, first difference at byte %lu", path, (unsigned long)an, (unsigned long)bn, (unsigned long)i);
	if (c && orig && an >= 44) {
		u32 offs[12], k, sec = 99;
		dat_chart_layout(c, offs);
		for (k = 0; k < 10; k++) {
			u32 o = ((u32)orig[4 * k] << 24) | ((u32)orig[4 * k + 1] << 16) | ((u32)orig[4 * k + 2] << 8) | orig[4 * k + 3];
			if (o <= i) sec = k;
		}
		if (i < 52) printf(" (the header)");
		else if (sec < 10) printf(" (section %u)", (unsigned)sec);
	}
	printf("\n");
}

int main(int argc, char** argv)
{
	List files = { 0 };
	Set seen = { 0 };
	Tally chart = { 0 }, side = { 0 }, clip = { 0 };
	int i, k;
	/* what the model keeps as bytes, and the shapes seen */
	int hdr44 = 0, hdr52 = 0, versions[16] = { 0 }, vers_n = 0;
	u32 vers[16];
	int rest_sec[10] = { 0 }, s7_nonempty = 0, ext_none = 0, ext_blocks = 0, ext_raw = 0, nrel_hist[9] = { 0 };
	int s0_short = 0, side_raw = 0, side_tail = 0, side_end0 = 0, side_rest = 0, side_kept = 0, clip_raw = 0, clip_rest = 0;
	int gz_files = 0, gz_bad = 0;
	u64 gz_orig = 0, gz_ours = 0;
	if (argc < 2) { fprintf(stderr, "usage: dat_roundtrip <folder>...\n"); return 2; }
	for (i = 1; i < argc; i++) walk(argv[i], &files);
	printf("%lu files\n", (unsigned long)files.n);

	for (i = 0; i < (int)files.n; i++) {
		const char* path = files.p[i];
		size_t raw_n = 0, n = 0, wn = 0;
		u8 *raw = u_read_all(path, &raw_n, MAX_FILE), *d = raw, *w = NULL;
		bool gz = false;
		const char* why = NULL;
		char err[256];
		char stem[1024];
		size_t sl;
		Tally* t;
		int kind;                                   /* 0 chart, 1 sidecar, 2 clip */
		DatChart c;
		DatSidecar s;
		DatClip cl;
		memset(&c, 0, sizeof c);
		memset(&s, 0, sizeof s);
		memset(&cl, 0, sizeof cl);
		err[0] = '\0';
		strncpy(stem, u_basename(path), sizeof stem - 1);
		stem[sizeof stem - 1] = '\0';
		sl = strlen(stem);
		if (ends_ci(stem, ".dat.gz")) stem[sl - 7] = '\0';
		else stem[sl - 4] = '\0';
		kind = ends_ci(stem, "_ext") ? 1 : ends_ci(stem, "_clip") ? 2 : 0;
		t = kind == 0 ? &chart : kind == 1 ? &side : &clip;
		t->files++;
		if (!raw) { t->bad_read++; if (t->shown_read++ < SHOW) printf("  READ %s: cannot read the file\n", path); continue; }
		n = raw_n;
		if (gz_is_gzip(raw, raw_n)) {
			const char* e = gz_gunzip(raw, raw_n, &d, &n, MAX_FILE);
			gz = true;
			if (e) { t->bad_read++; if (t->shown_read++ < SHOW) printf("  READ %s: %s\n", path, e); free(raw); continue; }
		}
		if (kind && !has_chart(path, stem, kind == 1 ? 4 : 5) && !dat_chart_read(d, n, &c, NULL, 0)) {
			/* no chart beside it and it reads as one: a chart whose name ends so (GC4's SW_marianne_hard_ext) */
			t->files--;
			kind = 0;
			t = &chart;
			t->files++;
		}
		dat_chart_free(&c);
		if (!set_add(&seen, fnv(d, n) * 3 + (u64)kind)) {
			/* a content already checked */
			if (d != raw) free(d);
			free(raw);
			continue;
		}
		t->distinct++;

		if (kind == 0) {
			why = dat_chart_read(d, n, &c, err, sizeof err);
			if (!why) {
				w = dat_chart_write(&c, &wn);
				if (c.header == 44) hdr44++;
				else {
					hdr52++;
					for (k = 0; k < vers_n && vers[k] != c.version; k++) {}
					if (k == vers_n && vers_n < 16) { vers[vers_n] = c.version; versions[vers_n++] = 0; }
					if (k < 16) versions[k]++;
				}
				for (k = 0; k < 10; k++) if (c.rest[k].n) rest_sec[k]++;
				if (c.s7.n != 8) s7_nonempty++;
				if (!c.ext.present) ext_none++;
				else if (c.ext.blocks) { ext_blocks++; if (c.ext.nrel < 9) nrel_hist[c.ext.nrel]++; }
				else ext_raw++;
				if (c.s0.nlists < 4 || c.s0.nnames < 4 || !c.s0.has_t) s0_short++;
			}
		} else if (kind == 1) {
			why = dat_sidecar_read(d, n, &s);
			if (!why) {
				w = dat_sidecar_write(&s, &wn);
				for (k = 0; k < (int)s.n; k++) {
					if (!s.b[k].parsed) side_raw++;
					if (s.b[k].rest.n) side_rest++;
					if (s.b[k].size_kept) side_kept++;
				}
				if (s.tail.n == 1 && s.tail.b[0] == 0) side_end0++;
				else if (s.tail.n) side_tail++;
			}
		} else {
			why = dat_clip_read(d, n, &cl);
			if (!why) {
				w = dat_clip_write(&cl, &wn);
				if (!cl.parsed) clip_raw++;
				if (cl.rest.n) clip_rest++;
			}
		}
		if (why) {
			t->bad_read++;
			if (t->shown_read++ < SHOW) printf("  READ %s: %s%s%s\n", path, why, err[0] && kind == 0 ? ": " : "", kind == 0 ? err : "");
		} else if (!w || wn != n || memcmp(w, d, n)) {
			t->bad_write++;
			if (t->shown_write++ < SHOW) {
				if (!w) printf("  WRITE %s: out of memory\n", path);
				else show_diff(path, d, n, w, wn, kind == 0 ? &c : NULL, d);
			}
		} else {
			t->ok++;
			if (gz) {
				/* the writer's bytes gzipped and read back */
				u8 *z = NULL, *back = NULL;
				size_t zn = 0, bn = 0;
				const char* e = gz_gzip(w, wn, &z, &zn);
				gz_files++;
				if (!e) e = gz_gunzip(z, zn, &back, &bn, MAX_FILE);
				if (e || bn != wn || memcmp(back, w, wn)) {
					gz_bad++;
					if (gz_bad <= SHOW) printf("  GZIP %s: %s\n", path, e ? e : "does not read back the same");
				} else {
					gz_orig += raw_n;
					gz_ours += zn;
				}
				free(z);
				free(back);
			}
		}
		free(w);
		dat_chart_free(&c);
		dat_sidecar_free(&s);
		dat_clip_free(&cl);
		if (d != raw) free(d);
		free(raw);
	}

	printf("\n%-9s %7s %9s %6s %10s %11s\n", "", "files", "distinct", "same", "not read", "not same");
	printf("%-9s %7d %9d %6d %10d %11d\n", "charts", chart.files, chart.distinct, chart.ok, chart.bad_read, chart.bad_write);
	printf("%-9s %7d %9d %6d %10d %11d\n", "_ext", side.files, side.distinct, side.ok, side.bad_read, side.bad_write);
	printf("%-9s %7d %9d %6d %10d %11d\n", "_clip", clip.files, clip.distinct, clip.ok, clip.bad_read, clip.bad_write);

	printf("\ncharts: header 44 x%d, header 52 x%d (versions:", hdr44, hdr52);
	for (k = 0; k < vers_n; k++) printf(" %u x%d", (unsigned)vers[k], versions[k]);
	printf(")\n");
	printf("  section 0 without all of its lists, names and t0..t6: %d\n", s0_short);
	printf("  bytes past the known records, by section:");
	for (k = 0; k < 10; k++) printf(" s%d %d", k, rest_sec[k]);
	printf("\n  section 7 not the empty 8 bytes: %d\n", s7_nonempty);
	printf("  extension area: none %d, blocks %d (tables of", ext_none, ext_blocks);
	for (k = 0; k < 9; k++) if (nrel_hist[k]) printf(" %d entries x%d", k, nrel_hist[k]);
	printf("), kept as bytes %d\n", ext_raw);
	printf("_ext: blocks kept as bytes %d, blocks with bytes past their records %d, tag 3 sizes stated as 4 n + 1 %d\n", side_raw, side_rest, side_kept);
	printf("  ending in one 0 byte %d, other bytes after the last block %d\n", side_end0, side_tail);
	printf("_clip: kept as bytes %d, with bytes past the bitmap %d\n", clip_raw, clip_rest);
	printf("gzip: %d files written and read back, %d failed; %.1f MB as shipped, %.1f MB ours (%.0f %%)\n", gz_files, gz_bad,
	       gz_orig / 1048576.0, gz_ours / 1048576.0, gz_orig ? 100.0 * (double)gz_ours / (double)gz_orig : 0.0);
	return chart.bad_read || chart.bad_write || side.bad_read || side.bad_write || clip.bad_read || clip.bad_write || gz_bad ? 1 : 0;
}
