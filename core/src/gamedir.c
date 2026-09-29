/*
 * gamedir.c -- implements gamedir.h.
 */
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#include "gamedir.h"
#include "ufile.h"

#define GD_MAX_LIST (4u << 20)

static char* dup_n(const u8* s, size_t n)
{
	char* p = (char*)malloc(n + 1);
	if (!p) return NULL;
	memcpy(p, s, n);
	p[n] = '\0';
	return p;
}

static char* dup_s(const char* s) { return dup_n((const u8*)s, strlen(s)); }

/* ---- big-endian reader over stage_param.dat -------------------------------- */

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

/* ---- the arcade (GC1EX) ------------------------------------------------------------
 *
 * boot/stage_param.dat, measured on GC1EX (tools/import_gc1ex.py):
 *     u16 count (256)
 *     count x { u32 id; str title, short, artist, sort; u8 genre; str duration;
 *               u8 level[4]; str bpm; u8 vol[5]; u32 u0, preview_start_ms,
 *               preview_end_ms; u8 u1[2]; str bgm; str bgm_alt[3]; str variant;
 *               str chart[4]; str region; u32 u2; u8 u3[3] }
 *     142 bytes of trailer
 * RANDOM entries have no BGM and no charts.
 */
static const char* arcade_read(GameDir* g)
{
	char path[1200], rel[512];
	size_t n = 0;
	u8* b;
	Rd r;
	u32 count, i, k;

	if (!u_join(path, sizeof path, g->root, "boot/stage_param.dat")) return "path too long";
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
		char *title, *shrt, *artist, *sort, *duration, *bpm, *bgm, *chart[4];
		u32 genre, level[4], pv0, pv1;
		bool any = false, listed;

		memset(s, 0, sizeof *s);
		s->id = rd_u32(&r);
		title = rd_str(&r);
		shrt = rd_str(&r);
		artist = rd_str(&r);
		sort = rd_str(&r);
		genre = rd_u8(&r);
		duration = rd_str(&r);
		for (k = 0; k < 4; k++) level[k] = rd_u8(&r);
		bpm = rd_str(&r);
		for (k = 0; k < 5; k++) rd_u8(&r);                /* vol[5] */
		rd_u32(&r);                                       /* u0 */
		pv0 = rd_u32(&r);
		pv1 = rd_u32(&r);
		rd_u8(&r);
		rd_u8(&r);
		bgm = rd_str(&r);
		for (k = 0; k < 3; k++) free(rd_str(&r));         /* bgm_alt[3] */
		free(rd_str(&r));                                 /* variant */
		for (k = 0; k < 4; k++) chart[k] = rd_str(&r);
		free(rd_str(&r));                                 /* region */
		rd_u32(&r);
		rd_u8(&r);
		rd_u8(&r);
		rd_u8(&r);
		listed = bgm[0] != 0;

		s->genre = genre;
		s->preview_start_ms = pv0;
		s->preview_end_ms = pv1;
		s->cam_dist_scale = 1.0f;                         /* the arcade frame is the native 9:16 one */
		s->text[GD_TEXT_TITLE] = title;
		s->text[GD_TEXT_ARTIST] = artist;
		s->text[GD_TEXT_SORT] = sort;
		s->text[GD_TEXT_SHORT] = shrt;
		s->text[GD_TEXT_BPM] = bpm;
		s->text[GD_TEXT_DURATION] = duration;

		/* the music */
		if (bgm[0]) {
			snprintf(rel, sizeof rel, "stage/sound/%s_BGM.wav", bgm);
			if (u_join(path, sizeof path, g->root, rel) && u_is_file(path)) s->text[GD_TEXT_MUSIC_PATH] = dup_s(path);
		}
		free(bgm);
		/* the jacket */
		snprintf(rel, sizeof rel, "stage/2d/%s_menu.dds", shrt);
		if (shrt[0] && u_join(path, sizeof path, g->root, rel) && u_is_file(path)) {
			s->text[GD_TEXT_JACKET_PATH] = dup_s(path);
			s->has_jacket = true;
		}
		/* the charts */
		for (k = 0; k < 4; k++) {
			s->level[k] = level[k];
			if (chart[k][0]) {
				snprintf(rel, sizeof rel, "stage/%s.dat", chart[k]);
				if (u_join(path, sizeof path, g->root, rel) && u_is_file(path)) {
					s->text[GD_TEXT_CHART_PATH + k] = dup_s(path);
					s->text[GD_TEXT_CHART_STEM + k] = chart[k];
					s->has_chart[k] = true;
					any = true;
					continue;
				}
			}
			free(chart[k]);
		}
		for (k = 0; k < GD_TEXT_COUNT; k++) if (!s->text[k]) s->text[k] = dup_s("");

		if (s->text[GD_TEXT_MUSIC_PATH][0] && any) {
			g->count++;
		} else {
			/* RANDOM entries and anything whose files are missing */
			if (listed || any) g->skipped++;
			for (k = 0; k < GD_TEXT_COUNT; k++) free(s->text[k]);
			memset(s, 0, sizeof *s);
		}
	}
	free(b);
	if (r.bad) return "boot/stage_param.dat: a record runs past the end";
	return NULL;
}

/* ---- detection ----------------------------------------------------------------------- */

static int detect(const char* dir)
{
	char p[1200];
	if (!u_join(p, sizeof p, dir, "boot/stage_param.dat") || !u_is_file(p)) return GD_NONE;
	if (u_join(p, sizeof p, dir, "stage/data_gz") && u_is_dir(p)) return GD_WWP;
	if (u_join(p, sizeof p, dir, "stage/sound") && u_is_dir(p)) return GD_ARCADE;
	return GD_NONE;
}

const char* gamedir_open(const char* folder, GameDir* g)
{
	static const char* const subs[] = { "", "data", "romfs" };
	const char* why;
	size_t k;
	memset(g, 0, sizeof *g);
	if (!folder || !folder[0]) return "no folder";
	for (k = 0; k < sizeof subs / sizeof subs[0]; k++) {
		char dir[1024];
		int kind;
		if (subs[k][0]) { if (!u_join(dir, sizeof dir, folder, subs[k])) continue; }
		else if (strlen(folder) + 1 > sizeof dir) continue;
		else strcpy(dir, folder);
		kind = detect(dir);
		if (kind == GD_NONE) continue;
		g->kind = kind;
		strcpy(g->root, dir);
		{
			size_t l = strlen(g->root), i;
			for (i = 0; i < l; i++) if (g->root[i] == '\\') g->root[i] = '/';
			while (l > 1 && g->root[l - 1] == '/') g->root[--l] = '\0';
		}
		if (kind == GD_ARCADE) why = arcade_read(g);
		else why = "Wai Wai Party folders are recognised but not read yet";
		if (why) gamedir_close(g);
		return why;
	}
	return "not a GROOVE COASTER data folder (no boot/stage_param.dat with stage/)";
}

void gamedir_close(GameDir* g)
{
	u32 i, k;
	if (!g) return;
	for (i = 0; i < g->count; i++)
		for (k = 0; k < GD_TEXT_COUNT; k++) free(g->songs[i].text[k]);
	free(g->songs);
	memset(g, 0, sizeof *g);
}
