/*
 * gamedir.c -- implements gamedir.h.
 */
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#include "gamedir.h"
#include "ufile.h"

#define GD_MAX_LIST  (4u << 20)
#define GD_SCAN_DEPTH 4
#define GD_SCAN_DIRS  20000

static char* dup_n(const u8* s, size_t n)
{
	char* p = (char*)malloc(n + 1);
	if (!p) return NULL;
	memcpy(p, s, n);
	p[n] = '\0';
	return p;
}

static char* dup_s(const char* s) { return dup_n((const u8*)s, strlen(s)); }

/* ---- big-endian reader over stage_param.dat ------------------------------------------ */

typedef struct {
	const u8* b;
	size_t    n, p;
	bool      bad;
} Rd;

static u32 rd_u8(Rd* r)
{
	if (r->p + 1 > r->n) { r->bad = true; return 0; }
	return r->b[r->p++];
}

static u32 rd_u16(Rd* r)
{
	u32 v;
	if (r->p + 2 > r->n) { r->bad = true; return 0; }
	v = ((u32)r->b[r->p] << 8) | r->b[r->p + 1];
	r->p += 2;
	return v;
}

static u32 rd_u32(Rd* r)
{
	u32 v;
	if (r->p + 4 > r->n) { r->bad = true; return 0; }
	v = ((u32)r->b[r->p] << 24) | ((u32)r->b[r->p + 1] << 16) | ((u32)r->b[r->p + 2] << 8) | r->b[r->p + 3];
	r->p += 4;
	return v;
}

/* u8 length + UTF-8 bytes (no NUL) -> a new string */
static char* rd_str(Rd* r)
{
	u32 n = rd_u8(r);
	char* s;
	if (r->bad || r->p + n > r->n) { r->bad = true; return dup_s(""); }
	s = dup_n(r->b + r->p, n);
	r->p += n;
	return s;
}

/* skip a string; true if it is empty or a short decimal ("13.2") */
static bool rd_skip_num(Rd* r)
{
	u32 n = rd_u8(r), i;
	bool num = n <= 6;
	if (r->bad || r->p + n > r->n) { r->bad = true; return false; }
	for (i = 0; i < n && num; i++) {
		u8 c = r->b[r->p + i];
		num = (c >= '0' && c <= '9') || c == '.';
	}
	r->p += n;
	return num;
}

/* ---- the song table ----------------------------------------------------------------------- */

static void song_free(GdSong* s)
{
	u32 k;
	for (k = 0; k < GD_TEXT_COUNT; k++) free(s->text[k]);
	memset(s, 0, sizeof *s);
}

static void song_fill_empty(GdSong* s)
{
	u32 k;
	for (k = 0; k < GD_TEXT_COUNT; k++) if (!s->text[k]) s->text[k] = dup_s("");
}

/* the first existing root/rel of `order` (root indices); a new string or NULL */
static char* find_file(const GameDir* g, const u32* order, u32 n, const char* rel)
{
	char path[1400];
	u32 i;
	for (i = 0; i < n; i++)
		if (u_join(path, sizeof path, g->roots[order[i]], rel) && u_is_file(path)) return dup_s(path);
	return NULL;
}

/* ---- the arcade (GC1EX) ---------------------------------------------------------------------
 *
 * boot/stage_param.dat, measured on GC1EX (tools/import_gc1ex.py):
 *     u16 count (256)
 *     count x { u32 id; str title, short, artist, sort; u8 genre; str duration;
 *               u8 level[4]; str bpm; u8 vol[5]; u32 u0, preview_start_ms,
 *               preview_end_ms; u8 u1[2]; str bgm; str bgm_alt[3]; str variant;
 *               str chart[4]; str region; u32 u2; u8 u3[3] }
 *     (u1[0] is the song's effect skin, as Wai Wai Party's StageParam+0xe4)
 *     142 bytes of trailer
 * RANDOM entries have no BGM and no charts.
 */
static const char* arcade_read(GameDir* g)
{
	char path[1200], rel[512];
	size_t n = 0;
	u8* b;
	Rd r;
	u32 count, i, k, order = 0;

	if (!u_join(path, sizeof path, g->roots[0], "boot/stage_param.dat")) return "path too long";
	b = u_read_all(path, &n, GD_MAX_LIST);
	if (!b) return "cannot read boot/stage_param.dat";
	r.b = b;
	r.n = n;
	r.p = 0;
	r.bad = false;
	count = rd_u16(&r);
	g->songs = (GdSong*)calloc(count ? count : 1, sizeof *g->songs);
	if (!g->songs) { free(b); return "out of memory"; }

	for (i = 0; i < count && !r.bad; i++) {
		GdSong* s = &g->songs[g->count];
		char *shrt, *bgm, *chart[4], *alt[4], *tmp;
		bool any = false, listed;

		memset(s, 0, sizeof *s);
		s->id = rd_u32(&r);
		s->text[GD_TEXT_TITLE] = rd_str(&r);
		s->text[GD_TEXT_SHORT] = shrt = rd_str(&r);
		s->text[GD_TEXT_ARTIST] = rd_str(&r);
		s->text[GD_TEXT_SORT] = rd_str(&r);
		s->genre = rd_u8(&r);
		s->text[GD_TEXT_DURATION] = rd_str(&r);
		for (k = 0; k < 4; k++) s->level[k] = rd_u8(&r);
		s->text[GD_TEXT_BPM] = rd_str(&r);
		for (k = 0; k < 5; k++) rd_u8(&r);                /* vol[5] */
		rd_u32(&r);                                       /* u0 */
		s->preview_start_ms = rd_u32(&r);
		s->preview_end_ms = rd_u32(&r);
		s->fx_skin = rd_u8(&r);                           /* the effect skin, 1..12 (Play merrily 1 = BASIC) */
		rd_u8(&r);
		bgm = rd_str(&r);
		for (k = 0; k < 3; k++) alt[k] = rd_str(&r);       /* bgm_alt[3]: the hit track suffix of EASY NORMAL HARD */
		alt[3] = rd_str(&r);                              /* variant: EXTRA's */
		for (k = 0; k < 4; k++) chart[k] = rd_str(&r);
		free(rd_str(&r));                                 /* region */
		rd_u32(&r);
		rd_u8(&r);
		rd_u8(&r);
		rd_u8(&r);
		listed = bgm[0] != 0;
		s->cam_dist_scale = 1.0f;                         /* the arcade frame is the native 9:16 one */

		if (bgm[0]) {
			snprintf(rel, sizeof rel, "stage/sound/%s_BGM.wav", bgm);
			s->text[GD_TEXT_MUSIC_PATH] = find_file(g, &order, 1, rel);
		}
		for (k = 0; k < 4; k++) {
			/* the hit-sound track: <bgm><suffix>_SHOT.wav (e.g. _x for EXTRA, _e / _hn for
			 * one track per difficulty), else the song's <bgm>_SHOT.wav */
			if (bgm[0]) {
				snprintf(rel, sizeof rel, "stage/sound/%s%s_SHOT.wav", bgm, alt[k]);
				s->text[GD_TEXT_HIT_TRACK + k] = find_file(g, &order, 1, rel);
				if (!s->text[GD_TEXT_HIT_TRACK + k] && alt[k][0]) {
					snprintf(rel, sizeof rel, "stage/sound/%s_SHOT.wav", bgm);
					s->text[GD_TEXT_HIT_TRACK + k] = find_file(g, &order, 1, rel);
				}
			}
			free(alt[k]);
		}
		free(bgm);
		snprintf(rel, sizeof rel, "stage/2d/%s_menu.dds", shrt);
		if (shrt[0] && (tmp = find_file(g, &order, 1, rel)) != NULL) {
			s->text[GD_TEXT_JACKET_PATH] = tmp;
			s->has_jacket = true;
		}
		snprintf(rel, sizeof rel, "stage/2d/%s_start.dds", shrt);
		if (shrt[0]) s->text[GD_TEXT_START_PATH] = find_file(g, &order, 1, rel);
		for (k = 0; k < 4; k++) {
			if (chart[k][0]) {
				snprintf(rel, sizeof rel, "stage/%s.dat", chart[k]);
				if ((tmp = find_file(g, &order, 1, rel)) != NULL) {
					s->text[GD_TEXT_CHART_PATH + k] = tmp;
					s->text[GD_TEXT_CHART_STEM + k] = chart[k];
					s->has_chart[k] = true;
					any = true;
					continue;
				}
			}
			free(chart[k]);
		}
		song_fill_empty(s);
		if (s->text[GD_TEXT_MUSIC_PATH][0] && any) {
			g->count++;
		} else {
			if (listed || any) g->skipped++;               /* RANDOM entries and anything whose files are missing */
			song_free(s);
		}
	}
	free(b);
	if (r.bad) return "boot/stage_param.dat: a record runs past the end";
	return NULL;
}

/* ---- Wai Wai Party ---------------------------------------------------------------------------
 *
 * boot/stage_param.dat (wwp3ds tools/song_index.py, from the game's own parser):
 *     u16 count
 *     count x { u32 id;
 *               str title_jp, title_en, asset, artist_jp, source, artist_en,
 *                   vocal_bits, vocalist, bits2, sort_kana, sort_roman;
 *               u8 genre; str duration; u8 lv[8] (Standard E N H M, Active E N H M);
 *               str bpm; u8 u8x8[8]; u32 u32x3[3] (0, preview start, end);
 *               u8 u8x3[3] (third: 0 song, 3 RANDOM, 13 ADJUST / tutorial);
 *               str bgm, alt; str chart[4]; str s6_4; str ver; u8 f134, f138;
 *               str lvdet[8] }            <- the update's and DLC's lists only
 * The base game's own list (1.0) has no lvdet strings; its file also carries
 * stale bytes after the last record (the game reads `count` records).
 * `ver` is the song's camera distance multiplier (wwp3ds tools/camfit.py,
 * camera.md 2.5).
 */
typedef struct {
	u32   id, genre, kind, se_set, fx_skin;
	u8    lv[8];
	u32   preview[2];
	char* title_jp, *title_en, *asset, *artist_jp, *artist_en, *sort, *duration, *bpm, *bgm, *ver;
	char* chart[4];
} WwpRec;

typedef struct {
	WwpRec* recs;
	u32     count;
	bool    detail;          /* the newer layout (with lvdet) */
} WwpList;

static void wwp_rec_free(WwpRec* w)
{
	u32 k;
	free(w->title_jp); free(w->title_en); free(w->asset); free(w->artist_jp); free(w->artist_en);
	free(w->sort); free(w->duration); free(w->bpm); free(w->bgm); free(w->ver);
	for (k = 0; k < 4; k++) free(w->chart[k]);
	memset(w, 0, sizeof *w);
}

static void wwp_list_free(WwpList* l)
{
	u32 i;
	for (i = 0; i < l->count; i++) wwp_rec_free(&l->recs[i]);
	free(l->recs);
	memset(l, 0, sizeof *l);
}

/* One parse with or without the lvdet strings.  False if a record runs past
 * the end or (detail) a detail string is not a number. */
static bool wwp_parse(const u8* b, size_t n, bool detail, WwpList* out)
{
	Rd r;
	u32 count, i, k;
	memset(out, 0, sizeof *out);
	r.b = b;
	r.n = n;
	r.p = 0;
	r.bad = false;
	count = rd_u16(&r);
	out->recs = (WwpRec*)calloc(count ? count : 1, sizeof *out->recs);
	if (!out->recs) return false;
	out->detail = detail;
	for (i = 0; i < count; i++) {
		WwpRec* w = &out->recs[i];
		char* skip;
		out->count = i + 1;
		w->id = rd_u32(&r);
		w->title_jp = rd_str(&r);
		w->title_en = rd_str(&r);
		w->asset = rd_str(&r);
		w->artist_jp = rd_str(&r);
		free(rd_str(&r));                                 /* source */
		w->artist_en = rd_str(&r);
		for (k = 0; k < 3; k++) free(rd_str(&r));         /* vocal_bits, vocalist, bits2 */
		free(rd_str(&r));                                 /* sort_kana */
		w->sort = rd_str(&r);
		w->genre = rd_u8(&r);
		w->duration = rd_str(&r);
		for (k = 0; k < 8; k++) w->lv[k] = (u8)rd_u8(&r);
		w->bpm = rd_str(&r);
		for (k = 0; k < 8; k++) rd_u8(&r);
		rd_u32(&r);
		w->preview[0] = rd_u32(&r);
		w->preview[1] = rd_u32(&r);
		w->fx_skin = rd_u8(&r);                           /* StageParam+0xe4: the effect skin (boot/skin.dat id) */
		w->se_set = rd_u8(&r);                            /* StageParam+0xe8, 1..8 (wwp3ds audio.md 5.3) */
		w->kind = rd_u8(&r);
		w->bgm = rd_str(&r);
		skip = rd_str(&r);                                /* alt */
		free(skip);
		for (k = 0; k < 4; k++) w->chart[k] = rd_str(&r);
		free(rd_str(&r));                                 /* s6_4 */
		w->ver = rd_str(&r);
		rd_u8(&r);
		rd_u8(&r);
		if (detail)
			for (k = 0; k < 8; k++)
				if (!rd_skip_num(&r)) { r.bad = true; break; }
		if (r.bad) return false;
	}
	return !r.bad;
}

static const char* wwp_load_list(const char* root, WwpList* out)
{
	char path[1200];
	size_t n = 0;
	u8* b;
	bool ok;
	if (!u_join(path, sizeof path, root, "boot/stage_param.dat")) return "path too long";
	b = u_read_all(path, &n, GD_MAX_LIST);
	if (!b) return "cannot read boot/stage_param.dat";
	ok = wwp_parse(b, n, true, out);
	if (!ok) {
		wwp_list_free(out);
		ok = wwp_parse(b, n, false, out);
	}
	free(b);
	if (!ok) { wwp_list_free(out); return "boot/stage_param.dat: not a song list this reader knows"; }
	return NULL;
}

/* Where jackets are: each romfs's stage/2d, and the update's
 * 2d_boost/jacket/index<NNNN>/stage/2d (one per DLC pack: the DLC packs
 * themselves ship no menu jacket) -- each with an eng/ variant first. */
typedef struct {
	u32   root[1024];
	char* rel[1024];
	u32   n;
} JacketDirs;

typedef struct {
	JacketDirs* jd;
	u32         root;
} JacketScan;

static void jacket_index_dir(const char* name, bool is_dir, void* ctx)
{
	JacketScan* js = (JacketScan*)ctx;
	char rel[256];
	if (!is_dir || js->jd->n >= 1024) return;
	snprintf(rel, sizeof rel, "2d_boost/jacket/%s/stage/2d", name);
	js->jd->root[js->jd->n] = js->root;
	js->jd->rel[js->jd->n++] = dup_s(rel);
}

static void jacket_dirs(const GameDir* g, JacketDirs* jd)
{
	u32 i;
	for (i = 0; i < g->root_count && jd->n < 1024; i++) {
		char p[1200];
		JacketScan js;
		jd->root[jd->n] = i;
		jd->rel[jd->n++] = dup_s("stage/2d");
		js.jd = jd;
		js.root = i;
		if (u_join(p, sizeof p, g->roots[i], "2d_boost/jacket")) u_dir_each(p, jacket_index_dir, &js);
	}
}

static void jacket_dirs_free(JacketDirs* jd)
{
	u32 i;
	for (i = 0; i < jd->n; i++) free(jd->rel[i]);
	jd->n = 0;
}

/* the song's own romfs first, then the rest by priority */
static char* find_jacket(const GameDir* g, const JacketDirs* jd, const u32* order, u32 no, const char* asset)
{
	char rel[600], path[1800];
	u32 i, k, e;
	for (i = 0; i < no; i++)
		for (k = 0; k < jd->n; k++) {
			if (jd->root[k] != order[i]) continue;
			for (e = 0; e < 2; e++) {
				snprintf(rel, sizeof rel, e == 0 ? "%s/eng/%s_menu.bntx" : "%s/%s_menu.bntx", jd->rel[k], asset);
				if (u_join(path, sizeof path, g->roots[order[i]], rel) && u_is_file(path)) return dup_s(path);
			}
		}
	return NULL;
}

static int cmp_song(const void* a, const void* b)
{
	u32 x = ((const GdSong*)a)->id, y = ((const GdSong*)b)->id;
	return x < y ? -1 : x > y;
}

static const char* wwp_read(GameDir* g)
{
	WwpList* lists;
	u32* rank;
	u32 i, j, k, total = 0, loaded = 0;
	u32* seen;
	u32 nseen = 0;
	const char* first_err = NULL;
	JacketDirs jd;

	memset(&jd, 0, sizeof jd);
	lists = (WwpList*)calloc(g->root_count, sizeof *lists);
	rank = (u32*)calloc(g->root_count, sizeof *rank);
	if (!lists || !rank) { free(lists); free(rank); return "out of memory"; }
	for (i = 0; i < g->root_count; i++) {
		const char* e = wwp_load_list(g->roots[i], &lists[i]);
		if (e) { if (!first_err) first_err = e; continue; }
		total += lists[i].count;
		loaded++;
	}
	if (!loaded) { free(lists); free(rank); return first_err ? first_err : "no song list"; }

	/* lookup priority: the newer layout first, then the longer list (an update's
	 * list is the base's and more), then the path */
	for (i = 0; i < g->root_count; i++) rank[i] = i;
	for (i = 1; i < g->root_count; i++)
		for (j = i; j > 0; j--) {
			WwpList *a = &lists[rank[j - 1]], *b = &lists[rank[j]];
			bool swap = (b->detail && !a->detail) || (b->detail == a->detail && b->count > a->count);
			if (!swap) break;
			k = rank[j]; rank[j] = rank[j - 1]; rank[j - 1] = k;
		}
	{
		/* the roots themselves in that order */
		char* tmp[GD_MAX_ROOTS];
		WwpList* tl = (WwpList*)calloc(g->root_count, sizeof *tl);
		if (!tl) { for (i = 0; i < g->root_count; i++) wwp_list_free(&lists[i]); free(lists); free(rank); return "out of memory"; }
		for (i = 0; i < g->root_count; i++) { tmp[i] = g->roots[rank[i]]; tl[i] = lists[rank[i]]; }
		for (i = 0; i < g->root_count; i++) { g->roots[i] = tmp[i]; lists[i] = tl[i]; rank[i] = i; }
		free(tl);
	}

	g->songs = (GdSong*)calloc(total ? total : 1, sizeof *g->songs);
	seen = (u32*)calloc(total ? total : 1, sizeof *seen);
	if (!g->songs || !seen) {
		for (i = 0; i < g->root_count; i++) wwp_list_free(&lists[i]);
		free(lists); free(rank); free(seen);
		return "out of memory";
	}
	jacket_dirs(g, &jd);

	for (i = 0; i < g->root_count; i++) {
		for (j = 0; j < lists[i].count; j++) {
			WwpRec* w = &lists[i].recs[j];
			GdSong* s;
			u32 order[GD_MAX_ROOTS], no = 0, q;
			char rel[512];
			bool any = false, dup = false;
			char* tmp;
			if (w->kind != 0) continue;                    /* RANDOM, ADJUST / tutorials */
			for (q = 0; q < nseen && !dup; q++) dup = seen[q] == w->id;
			if (dup) continue;                             /* a newer list already had it */
			seen[nseen++] = w->id;

			order[no++] = i;                               /* its own romfs, then the rest by priority */
			for (q = 0; q < g->root_count; q++) if (q != i) order[no++] = q;

			s = &g->songs[g->count];
			memset(s, 0, sizeof *s);
			s->id = w->id;
			s->genre = w->genre;
			s->se_set = w->se_set;
			s->fx_skin = w->fx_skin;
			s->preview_start_ms = w->preview[0];
			s->preview_end_ms = w->preview[1];
			s->cam_dist_scale = (float)atof(w->ver);
			if (!(s->cam_dist_scale > 0.0f)) s->cam_dist_scale = 1.0f;
			s->text[GD_TEXT_TITLE] = dup_s(w->title_en[0] ? w->title_en : w->title_jp);
			s->text[GD_TEXT_ARTIST] = dup_s(w->artist_en[0] ? w->artist_en : w->artist_jp);
			s->text[GD_TEXT_SORT] = dup_s(w->sort);
			s->text[GD_TEXT_SHORT] = dup_s(w->asset);
			s->text[GD_TEXT_BPM] = dup_s(w->bpm);
			s->text[GD_TEXT_DURATION] = dup_s(w->duration);

			if (w->bgm[0]) {
				snprintf(rel, sizeof rel, "stage/sound/%s_bgm.wav.opus", w->bgm);
				s->text[GD_TEXT_MUSIC_PATH] = find_file(g, order, no, rel);
			}
			if (w->asset[0]) {
				s->text[GD_TEXT_JACKET_PATH] = find_jacket(g, &jd, order, no, w->asset);
				s->has_jacket = s->text[GD_TEXT_JACKET_PATH] != NULL;
				/* the title card: an English one first, in the song's own romfs first */
				snprintf(rel, sizeof rel, "stage/2d/eng/%s_start.bntx", w->asset);
				s->text[GD_TEXT_START_PATH] = find_file(g, order, no, rel);
				if (!s->text[GD_TEXT_START_PATH]) {
					snprintf(rel, sizeof rel, "stage/2d/%s_start.bntx", w->asset);
					s->text[GD_TEXT_START_PATH] = find_file(g, order, no, rel);
				}
			}
			for (k = 0; k < GD_SLOTS; k++) {
				u32 d = k & 3u, style = k >> 2;
				s->level[k] = w->lv[k];
				if (!w->chart[d][0] || !w->lv[k]) continue;
				snprintf(rel, sizeof rel, "stage/data_gz/%s_%u.dat.gz", w->chart[d], style + 1);
				if ((tmp = find_file(g, order, no, rel)) != NULL) {
					char stem[128];
					snprintf(stem, sizeof stem, "%s_%u", w->chart[d], style + 1);
					s->text[GD_TEXT_CHART_PATH + k] = tmp;
					s->text[GD_TEXT_CHART_STEM + k] = dup_s(stem);
					s->has_chart[k] = true;
					any = true;
				}
			}
			song_fill_empty(s);
			if (s->text[GD_TEXT_MUSIC_PATH][0] && any) g->count++;
			else { g->skipped++; song_free(s); }
		}
	}
	for (i = 0; i < g->root_count; i++) wwp_list_free(&lists[i]);
	free(lists);
	free(rank);
	free(seen);
	jacket_dirs_free(&jd);
	qsort(g->songs, g->count, sizeof *g->songs, cmp_song);
	return NULL;
}

/* ---- detection ------------------------------------------------------------------------------ */

static int detect(const char* dir)
{
	char p[1200];
	if (!u_join(p, sizeof p, dir, "boot/stage_param.dat") || !u_is_file(p)) return GD_NONE;
	if (u_join(p, sizeof p, dir, "stage/data_gz") && u_is_dir(p)) return GD_WWP;
	if (u_join(p, sizeof p, dir, "stage/sound") && u_is_dir(p)) return GD_ARCADE;
	return GD_NONE;
}

typedef struct {
	GameDir* g;
	int      kinds[GD_MAX_ROOTS];
	char*    found[GD_MAX_ROOTS];
	u32      nfound;
	u32      visited;
	char**   subs;                 /* one directory's subdirectories */
	u32      nsubs, capsubs;
} Scan;

static void collect_sub(const char* name, bool is_dir, void* ctx)
{
	Scan* sc = (Scan*)ctx;
	if (!is_dir || name[0] == '.') return;
	if (sc->nsubs == sc->capsubs) {
		u32 cap = sc->capsubs ? sc->capsubs * 2 : 32;
		char** p = (char**)realloc(sc->subs, cap * sizeof *p);
		if (!p) return;
		sc->subs = p;
		sc->capsubs = cap;
	}
	sc->subs[sc->nsubs++] = dup_s(name);
}

static int cmp_str(const void* a, const void* b) { return strcmp(*(char* const*)a, *(char* const*)b); }

static void scan(Scan* sc, const char* dir, int depth)
{
	int kind;
	u32 first, n, i;
	if (sc->nfound >= GD_MAX_ROOTS || sc->visited++ > GD_SCAN_DIRS) return;
	kind = detect(dir);
	if (kind != GD_NONE) {
		sc->kinds[sc->nfound] = kind;
		sc->found[sc->nfound++] = dup_s(dir);
		return;                                       /* a data root: nothing below is another one */
	}
	if (depth >= GD_SCAN_DEPTH) return;
	first = sc->nsubs;
	u_dir_each(dir, collect_sub, sc);
	n = sc->nsubs - first;
	qsort(sc->subs + first, n, sizeof *sc->subs, cmp_str);
	for (i = 0; i < n; i++) {
		char p[1100];
		if (u_join(p, sizeof p, dir, sc->subs[first + i])) scan(sc, p, depth + 1);
	}
	for (i = 0; i < n; i++) free(sc->subs[first + i]);
	sc->nsubs = first;
}

/* ---- the effect skins ----------------------------------------------------------------------
 *
 * boot/skin.dat, the same ids and folders in both games (1 BASIC skin1, 2 FLOWER
 * skin2, 3 FIREWORKS skin4 ...):
 *     s16 count
 *     count x { u32 id; str key, NAME; [WWP: str name]; str dir; u8;
 *               [WWP: u16]; str desc_jp, desc_en }
 * A skin's sprite sheet (the hit effects' lists) is skin/<dir>/img.dat.
 */
static void skins_free(GameDir* g)
{
	u32 i;
	for (i = 0; i < GD_MAX_SKINS; i++) {
		free(g->skin_name[i]);
		free(g->skin_sheet[i]);
		g->skin_name[i] = g->skin_sheet[i] = NULL;
	}
	g->skin_count = 0;
}

static bool skins_parse(GameDir* g, const u8* b, size_t n, bool wwp)
{
	Rd r;
	u32 count, i;
	r.b = b;
	r.n = n;
	r.p = 0;
	r.bad = false;
	count = rd_u16(&r);
	for (i = 0; i < count; i++) {
		u32 id = rd_u32(&r);
		char *name, *dir, rel[300], path[1400];
		free(rd_str(&r));                                 /* key */
		name = rd_str(&r);
		if (wwp) free(rd_str(&r));                        /* the name again */
		dir = rd_str(&r);
		rd_u8(&r);
		if (wwp) rd_u16(&r);
		free(rd_str(&r));
		free(rd_str(&r));
		if (r.bad || id >= GD_MAX_SKINS || g->skin_name[id]) { free(name); free(dir); skins_free(g); return false; }
		g->skin_name[id] = name;
		path[0] = '\0';
		if (dir[0] && strlen(dir) < 200) {
			snprintf(rel, sizeof rel, "skin/%s/img.dat", dir);
			gamedir_find(g, rel, path, sizeof path);
		}
		g->skin_sheet[id] = dup_s(path);
		free(dir);
		if (id + 1 > g->skin_count) g->skin_count = id + 1;
	}
	return true;
}

static void skins_read(GameDir* g)
{
	char path[1400];
	size_t n = 0;
	u8* b;
	if (!gamedir_find(g, "boot/skin.dat", path, sizeof path)) return;
	b = u_read_all(path, &n, 1u << 20);
	if (!b) return;
	if (!skins_parse(g, b, n, g->kind == GD_WWP)) skins_parse(g, b, n, g->kind != GD_WWP);
	free(b);
}

static void norm_path(char* p)
{
	size_t l = strlen(p), i;
	for (i = 0; i < l; i++) if (p[i] == '\\') p[i] = '/';
	while (l > 1 && p[l - 1] == '/' && !(l == 3 && p[1] == ':')) p[--l] = '\0';
}

const char* gamedir_open(const char* folder, GameDir* g)
{
	Scan sc;
	const char* why;
	u32 i;
	int kind = GD_NONE;
	memset(g, 0, sizeof *g);
	memset(&sc, 0, sizeof sc);
	if (!folder || !folder[0]) return "no folder";
	if (strlen(folder) + 1 > sizeof g->root) return "path too long";
	if (!u_is_dir(folder)) return "no such folder";
	strcpy(g->root, folder);
	norm_path(g->root);
	sc.g = g;
	scan(&sc, g->root, 0);
	free(sc.subs);
	for (i = 0; i < sc.nfound; i++) if (sc.kinds[i] == GD_WWP) kind = GD_WWP;
	if (kind == GD_NONE && sc.nfound) kind = GD_ARCADE;
	for (i = 0; i < sc.nfound; i++) {
		if (sc.kinds[i] == kind && (kind == GD_WWP || g->root_count == 0)) {
			norm_path(sc.found[i]);
			g->roots[g->root_count++] = sc.found[i];
		} else {
			free(sc.found[i]);
		}
	}
	if (kind == GD_NONE) return "no GROOVE COASTER data here (no boot/stage_param.dat with stage/, up to four folders down)";
	g->kind = kind;
	why = kind == GD_ARCADE ? arcade_read(g) : wwp_read(g);
	if (!why && g->count == 0) why = "the song list names no song whose files are here";
	if (why) gamedir_close(g);
	else skins_read(g);
	return why;
}

void gamedir_close(GameDir* g)
{
	u32 i;
	if (!g) return;
	for (i = 0; i < g->count; i++) song_free(&g->songs[i]);
	free(g->songs);
	for (i = 0; i < g->root_count; i++) free(g->roots[i]);
	skins_free(g);
	memset(g, 0, sizeof *g);
}

bool gamedir_find(const GameDir* g, const char* rel, char* out, size_t n)
{
	u32 i;
	if (!g || !rel || !out || !n) return false;
	for (i = 0; i < g->root_count; i++)
		if (u_join(out, n, g->roots[i], rel) && u_is_file(out)) return true;
	out[0] = '\0';
	return false;
}
