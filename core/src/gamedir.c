/*
 * gamedir.c -- implements gamedir.h.
 */
#include <stdarg.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#include "gamedir.h"
#include "ufile.h"

#define GD_MAX_LIST  (4u << 20)
#define GD_SCAN_DEPTH 4
#define GD_SCAN_DIRS  20000
#define GD_MAX_NOTES 2000

static const char* const gd_diff_names[4] = { "EASY", "NORMAL", "HARD", "EXTRA" };

/* a line for the notes (the log says why a song is not in the list) */
static void gd_note(GameDir* g, const char* fmt, ...)
{
	char line[700];
	char** nn;
	va_list ap;
	if (g->note_count >= GD_MAX_NOTES) return;
	va_start(ap, fmt);
	vsnprintf(line, sizeof line, fmt, ap);
	va_end(ap);
	nn = (char**)realloc(g->notes, (g->note_count + 1) * sizeof *nn);
	if (!nn) return;
	g->notes = nn;
	if ((g->notes[g->note_count] = (char*)malloc(strlen(line) + 1)) != NULL) strcpy(g->notes[g->note_count++], line);
}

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

/* a string in place (not copied): its bytes and length */
static const u8* rd_view(Rd* r, u32* len)
{
	const u8* s;
	*len = rd_u8(r);
	if (r->bad || r->p + *len > r->n) { r->bad = true; *len = 0; return NULL; }
	s = r->b + r->p;
	r->p += *len;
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

/* ---- the arcade (GC1EX .. GC4MAX) -------------------------------------------------------------
 *
 * boot/stage_param.dat, measured on GC1EX (tools/import_gc1ex.py) and GC4MAX:
 *     u16 count (GC1EX 256, GC4MAX 809)
 *     count x { u32 id; str title, short, artist; [str source]; str sort; u8 genre;
 *               str duration; u8 level[4]; str bpm; u8 vol[V]; u32 u0,
 *               preview_start_ms, preview_end_ms; u8 u1[2]; str bgm; str mid[M];
 *               str chart[4]; str region; u8 tail[T] }
 *     a trailer (GC1EX 142 bytes, GC4MAX 2554)
 *   GC1EX:  no source, V 5, M 4, T 7.  GC4MAX: source ("from <game>"), V 8, M 8, T 8.
 *   The last four of mid[] are the hit track's suffix for EASY NORMAL HARD EXTRA (_e, _hn,
 *   _x ...; GC4MAX's first four are always empty).  u1[0] is the song's effect skin, as Wai
 *   Wai Party's StageParam+0xe4.  Levels run 1..10 on GC1EX, 1..15 on GC4MAX.
 * The versions in between are not measured: their layout is found by trying the field counts
 * (arc_layout).  RANDOM entries have no BGM and no charts; GC4MAX's unused slots are titled "-".
 *
 * The arcade has had a modding community for years, and a list a tool (or a hand) has added songs
 * to need not read like the shipped ones: spaces or other letters in its file names, any duration,
 * a level or genre past the shipped range, its count not its records' (a tool that puts a record in
 * front without counting it).  Every song such a list names is wanted: the layout is the one under
 * which the most records read as shipped ones do, every record that holds together is read, and
 * records found after the count are read while they read as shipped ones (the trailer does not).
 * The files are looked for where the shipped songs keep them, then where tools put them (charts in
 * stage/data_gz/, gzipped or not; the music named whole).  An entry whose files are not there is
 * left out, with a note saying which (gamedir.h, notes).
 */
typedef struct { u32 source, nvol, nmid, ntail; } ArcLayout;

enum { ARC_BROKEN, ARC_TEXT, ARC_SHIPPED };   /* how a record reads (arc_record) */

/* a file name field: ARC_SHIPPED a plain name (printable ASCII, no spaces) of at most `max` bytes,
 * ARC_TEXT any other text, ARC_BROKEN control bytes or past the end */
static int arc_name(Rd* r, u32 max)
{
	u32 n, i;
	int g = ARC_SHIPPED;
	const u8* s = rd_view(r, &n);
	if (r->bad) return ARC_BROKEN;
	if (n > max) g = ARC_TEXT;
	for (i = 0; i < n; i++) {
		if (s[i] < ' ' || s[i] == 0x7f) return ARC_BROKEN;
		if (s[i] == ' ' || s[i] > '~') g = ARC_TEXT;
	}
	return g;
}

/* one record read with layout L: ARC_SHIPPED if it reads as the shipped lists' records do (the
 * durations "m:ss", the levels and the genre small, the file names plain), ARC_TEXT if it only holds
 * together (a record a tool or a hand wrote), ARC_BROKEN if it runs past the end or a field that
 * is a name or a number holds control bytes (the layout is not this list's) */
static int arc_record(Rd* r, ArcLayout L)
{
	u32 k, len;
	const u8* s;
	int g = ARC_SHIPPED, f;
	rd_u32(r);
	for (k = 0; k < 4 + L.source; k++) rd_view(r, &len);                          /* title, short, artist, [source], sort */
	if (rd_u8(r) > 64) g = ARC_TEXT;                                               /* genre */
	s = rd_view(r, &len);                                                          /* duration */
	if (r->bad) return ARC_BROKEN;
	for (k = 0; k < len; k++) {
		if (s[k] < ' ') return ARC_BROKEN;
		if (!(s[k] == ':' || (s[k] >= '0' && s[k] <= '9'))) g = ARC_TEXT;
	}
	if (len > 8 || (len && !memchr(s, ':', len))) g = ARC_TEXT;
	for (k = 0; k < 4; k++) if (rd_u8(r) > 40) g = ARC_TEXT;                      /* levels */
	rd_view(r, &len);                                                              /* bpm ("90-180" ...): any */
	for (k = 0; k < L.nvol; k++) rd_u8(r);
	rd_u32(r);
	if (rd_u32(r) > 3600000u) g = ARC_TEXT;                                        /* the preview's times */
	if (rd_u32(r) > 3600000u) g = ARC_TEXT;
	rd_u8(r);
	rd_u8(r);
	if ((f = arc_name(r, 96)) < g) g = f;                                          /* bgm */
	for (k = 0; k < L.nmid; k++) if ((f = arc_name(r, 12)) < g) g = f;          /* the tracks' suffixes */
	for (k = 0; k < 4; k++) if ((f = arc_name(r, 96)) < g) g = f;                /* charts */
	if ((f = arc_name(r, 12)) < g) g = f;                                          /* region */
	for (k = 0; k < L.ntail; k++) rd_u8(r);
	return r->bad ? ARC_BROKEN : g;
}

/* the list read with layout L: how many records read as shipped ones do, up to the first that does
 * not hold together (or `count`) */
static u32 arc_score(const u8* b, size_t n, ArcLayout L, u32* held)
{
	Rd r;
	u32 count, i, shipped = 0;
	r.b = b;
	r.n = n;
	r.p = 0;
	r.bad = false;
	count = rd_u16(&r);
	*held = 0;
	if (count == 0 || count > 20000) return 0;
	for (i = 0; i < count; i++) {
		int g = arc_record(&r, L);
		if (g == ARC_BROKEN) break;
		(*held)++;
		if (g == ARC_SHIPPED) shipped++;
	}
	return shipped;
}

/* the layout of this list: GC1EX's or GC4MAX's when every record reads as a shipped one, else the
 * field counts under which the most records do (at least half of them) */
static u32 arc_layout(const u8* b, size_t n, ArcLayout* out)
{
	static const ArcLayout known[] = { { 0, 5, 4, 7 }, { 1, 8, 8, 8 } };
	ArcLayout L;
	u32 i, count = n >= 2 ? ((u32)b[0] << 8 | b[1]) : 0, best = 0, held, s;
	for (i = 0; i < sizeof known / sizeof known[0]; i++) {
		s = arc_score(b, n, known[i], &held);
		if (s == count && count) { *out = known[i]; return s; }
		if (s > best) { best = s; *out = known[i]; }
	}
	for (L.source = 0; L.source <= 1; L.source++)
		for (L.nmid = 4; L.nmid <= 10; L.nmid++)
			for (L.nvol = 4; L.nvol <= 10; L.nvol++)
				for (L.ntail = 4; L.ntail <= 12; L.ntail++) {
					s = arc_score(b, n, L, &held);
					if (s == count && count) { *out = L; return s; }
					if (s > best) { best = s; *out = L; }
				}
	return best > 0 && best * 2 >= count ? best : 0;
}

/* the first of the patterns (each with one %s, or two for `b`) found under the data root */
static char* arc_find(const GameDir* g, const char* const* pats, u32 npat, const char* a, const char* b)
{
	char rel[600];
	char* p;
	u32 i, order = 0;
	for (i = 0; i < npat; i++) {
		snprintf(rel, sizeof rel, pats[i], a, b);
		if ((p = find_file(g, &order, 1, rel)) != NULL) return p;
	}
	return NULL;
}

/* where the shipped songs keep their files, then where modding tools put them */
static const char* const arc_music_at[] = { "stage/sound/%s_BGM.wav", "stage/sound/%s.wav", "stage/sound/%s_BGM.wav.opus", "stage/sound/%s.wav.opus", "stage/sound/%s" };
static const char* const arc_chart_at[] = { "stage/%s.dat", "stage/%s.dat.gz", "stage/data_gz/%s.dat", "stage/data_gz/%s.dat.gz", "stage/%s", "stage/data_gz/%s" };
static const char* const arc_jacket_at[] = { "stage/2d/%s_menu.dds", "stage/2d/%s_menu.png", "stage/2d/%s_menu.jpg" };

/* one record into the next free song: false if it is not a song (RANDOM, an unused slot) or its
 * files are not there (noted) */
static bool arc_song(GameDir* g, Rd* r, ArcLayout L, u32 at)
{
	GdSong* s = &g->songs[g->count];
	char *shrt, *bgm, *chart[4], *alt[4], *tmp;
	bool any = false, listed;
	u32 k;

	memset(s, 0, sizeof *s);
	s->id = rd_u32(r);
	s->text[GD_TEXT_TITLE] = rd_str(r);
	s->text[GD_TEXT_SHORT] = shrt = rd_str(r);
	s->text[GD_TEXT_ARTIST] = rd_str(r);
	if (L.source) free(rd_str(r));                    /* the source: "from <game>" */
	s->text[GD_TEXT_SORT] = rd_str(r);
	s->genre = rd_u8(r);
	s->text[GD_TEXT_DURATION] = rd_str(r);
	for (k = 0; k < 4; k++) s->level[k] = rd_u8(r);
	s->text[GD_TEXT_BPM] = rd_str(r);
	for (k = 0; k < L.nvol; k++) rd_u8(r);            /* vol[] */
	rd_u32(r);                                        /* u0 */
	s->preview_start_ms = rd_u32(r);
	s->preview_end_ms = rd_u32(r);
	s->fx_skin = rd_u8(r);                            /* the effect skin, 1..12 (Play merrily 1 = BASIC) */
	rd_u8(r);
	bgm = rd_str(r);
	for (k = 0; k + 4 < L.nmid; k++) free(rd_str(r));
	for (k = 0; k < 4; k++) alt[k] = rd_str(r);        /* the hit track's suffix of EASY NORMAL HARD EXTRA */
	for (k = 0; k < 4; k++) chart[k] = rd_str(r);
	free(rd_str(r));                                  /* region */
	for (k = 0; k < L.ntail; k++) rd_u8(r);
	listed = bgm[0] != 0 && strcmp(s->text[GD_TEXT_TITLE], "-") != 0;   /* GC4MAX's unused slots: "-" */
	s->cam_dist_scale = 1.0f;                         /* the arcade frame is the native 9:16 one */

	if (bgm[0]) s->text[GD_TEXT_MUSIC_PATH] = arc_find(g, arc_music_at, sizeof arc_music_at / sizeof *arc_music_at, bgm, NULL);
	for (k = 0; k < 4; k++) {
		/* the hit-sound track: <bgm><suffix>_SHOT.wav (e.g. _x for EXTRA, _e / _hn for
		 * one track per difficulty), else the song's <bgm>_SHOT.wav */
		static const char* const own[] = { "stage/sound/%s%s_SHOT.wav" }, *const song[] = { "stage/sound/%s_SHOT.wav" };
		if (bgm[0]) {
			s->text[GD_TEXT_HIT_TRACK + k] = arc_find(g, own, 1, bgm, alt[k]);
			if (!s->text[GD_TEXT_HIT_TRACK + k] && alt[k][0]) s->text[GD_TEXT_HIT_TRACK + k] = arc_find(g, song, 1, bgm, NULL);
		}
		free(alt[k]);
	}
	if (shrt[0] && (tmp = arc_find(g, arc_jacket_at, sizeof arc_jacket_at / sizeof *arc_jacket_at, shrt, NULL)) != NULL) {
		s->text[GD_TEXT_JACKET_PATH] = tmp;
		s->has_jacket = true;
	}
	if (shrt[0]) {
		static const char* const start[] = { "stage/2d/%s_start.dds" };
		s->text[GD_TEXT_START_PATH] = arc_find(g, start, 1, shrt, NULL);
	}
	for (k = 0; k < 4; k++) {
		if (chart[k][0] && (tmp = arc_find(g, arc_chart_at, sizeof arc_chart_at / sizeof *arc_chart_at, chart[k], NULL)) != NULL) {
			s->text[GD_TEXT_CHART_PATH + k] = tmp;
			s->text[GD_TEXT_CHART_STEM + k] = chart[k];
			s->has_chart[k] = true;
			any = true;
			continue;
		}
		if (listed && chart[k][0] && s->level[k] && s->text[GD_TEXT_MUSIC_PATH])
			gd_note(g, "list entry %u \"%s\" (id %u): no %s chart \"%s\" (looked for stage/%s.dat, also gzipped and in stage/data_gz)",
			        at + 1, s->text[GD_TEXT_TITLE], s->id, gd_diff_names[k], chart[k], chart[k]);
		free(chart[k]);
	}
	if (listed && !s->text[GD_TEXT_MUSIC_PATH])
		gd_note(g, "list entry %u \"%s\" (id %u): no music (looked for stage/sound/%s_BGM.wav and %s.wav)", at + 1, s->text[GD_TEXT_TITLE], s->id, bgm, bgm);
	free(bgm);
	song_fill_empty(s);
	if (listed && s->text[GD_TEXT_MUSIC_PATH][0] && any) {
		g->count++;
		return true;
	}
	if (listed) g->skipped++;                         /* anything whose files are missing (RANDOM entries and unused slots are not songs) */
	song_free(s);
	return false;
}

static const char* arcade_read(GameDir* g)
{
	char path[1200];
	size_t n = 0;
	u8* b;
	Rd r;
	ArcLayout L;
	u32 count, i, cap;

	if (!u_join(path, sizeof path, g->roots[0], "boot/stage_param.dat")) return "path too long";
	b = u_read_all(path, &n, GD_MAX_LIST);
	if (!b) return "cannot read boot/stage_param.dat";
	if (!arc_layout(b, n, &L)) { free(b); return "boot/stage_param.dat: not a song list this reader knows (a GROOVE COASTER version not seen yet)"; }
	r.b = b;
	r.n = n;
	r.p = 0;
	r.bad = false;
	count = rd_u16(&r);
	cap = count + 64;
	g->songs = (GdSong*)calloc(cap, sizeof *g->songs);
	if (!g->songs) { free(b); return "out of memory"; }

	for (i = 0; ; i++) {
		/* the counted records while they hold together, then any after them that read as shipped ones */
		Rd t = r;
		int grade = arc_record(&t, L);
		if (i < count ? grade == ARC_BROKEN : grade != ARC_SHIPPED) {
			if (i < count) gd_note(g, "boot/stage_param.dat: record %u of %u does not read; the %u after it are left out", i + 1, count, count - i - 1);
			break;
		}
		if (i == count) gd_note(g, "boot/stage_param.dat: its count says %u records, but more follow: read too", count);
		if (g->count == cap) {
			GdSong* ns = (GdSong*)realloc(g->songs, (cap * 2) * sizeof *ns);
			if (!ns) break;
			g->songs = ns;
			cap *= 2;
		}
		arc_song(g, &r, L, i);
		if (r.bad) break;
	}
	free(b);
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

/* a plain file name: printable ASCII without spaces, at most 96 bytes */
static bool wwp_plain(const char* s)
{
	size_t i, n = strlen(s);
	if (n > 96) return false;
	for (i = 0; i < n; i++) if ((u8)s[i] <= ' ' || (u8)s[i] > '~') return false;
	return true;
}

/* whether a record reads as the shipped lists' songs do (what a record found after the count must,
 * since the base game's file carries stale bytes there): a duration "m:ss", small levels, the kind
 * one the game has, plain file names */
static bool wwp_plausible(const WwpRec* w)
{
	size_t i, n = strlen(w->duration);
	u32 k;
	if (n > 8 || (n && !strchr(w->duration, ':'))) return false;
	for (i = 0; i < n; i++) if (!(w->duration[i] == ':' || (w->duration[i] >= '0' && w->duration[i] <= '9'))) return false;
	for (k = 0; k < 8; k++) if (w->lv[k] > 40) return false;
	if (!(w->kind == 0 || w->kind == 3 || w->kind == 13)) return false;
	if (!wwp_plain(w->bgm) || !wwp_plain(w->asset)) return false;
	for (k = 0; k < 4; k++) if (!wwp_plain(w->chart[k])) return false;
	return true;
}

/* the eight lvdet strings after a record, when they are there: each empty or a short decimal, the
 * first not empty (a modding tool writes them for some records and not others) */
static bool wwp_lvdet(Rd* r)
{
	Rd t = *r;
	u32 k;
	if (t.p >= t.n || t.b[t.p] == 0 || t.b[t.p] > 6) return false;
	for (k = 0; k < 8; k++) if (!rd_skip_num(&t)) return false;
	*r = t;
	return true;
}

/* one record; false if it runs past the end (or, `detail` 1, its lvdet strings are not numbers) */
static bool wwp_record(Rd* r, int detail, WwpRec* w)
{
	u32 k;
	char* skip;
	w->id = rd_u32(r);
	w->title_jp = rd_str(r);
	w->title_en = rd_str(r);
	w->asset = rd_str(r);
	w->artist_jp = rd_str(r);
	free(rd_str(r));                                 /* source */
	w->artist_en = rd_str(r);
	for (k = 0; k < 3; k++) free(rd_str(r));         /* vocal_bits, vocalist, bits2 */
	free(rd_str(r));                                 /* sort_kana */
	w->sort = rd_str(r);
	w->genre = rd_u8(r);
	w->duration = rd_str(r);
	for (k = 0; k < 8; k++) w->lv[k] = (u8)rd_u8(r);
	w->bpm = rd_str(r);
	for (k = 0; k < 8; k++) rd_u8(r);
	rd_u32(r);
	w->preview[0] = rd_u32(r);
	w->preview[1] = rd_u32(r);
	w->fx_skin = rd_u8(r);                           /* StageParam+0xe4: the effect skin (boot/skin.dat id) */
	w->se_set = rd_u8(r);                            /* StageParam+0xe8, 1..8 (wwp3ds audio.md 5.3) */
	w->kind = rd_u8(r);
	w->bgm = rd_str(r);
	skip = rd_str(r);                                /* alt */
	free(skip);
	for (k = 0; k < 4; k++) w->chart[k] = rd_str(r);
	free(rd_str(r));                                 /* s6_4 */
	w->ver = rd_str(r);
	rd_u8(r);
	rd_u8(r);
	if (detail == 1) { for (k = 0; k < 8 && !r->bad; k++) if (!rd_skip_num(r)) r->bad = true; }
	else if (detail == 2) wwp_lvdet(r);
	return !r->bad;
}

/* One parse: `detail` 0 without the lvdet strings, 1 with them on every record, 2 with them where
 * they are.  Reads the counted records while they read (out->count of them; *whole when all did),
 * then, `extra`, the records after them while they read as shipped songs do. */
static void wwp_parse(const u8* b, size_t n, int detail, bool extra, WwpList* out, bool* whole, u32* counted)
{
	Rd r;
	u32 count, i, cap;
	memset(out, 0, sizeof *out);
	*whole = false;
	r.b = b;
	r.n = n;
	r.p = 0;
	r.bad = false;
	*counted = count = rd_u16(&r);
	cap = count + 64;
	out->recs = (WwpRec*)calloc(cap, sizeof *out->recs);
	if (!out->recs) return;
	out->detail = detail != 0;
	for (i = 0; ; i++) {
		Rd at = r;
		WwpRec w;
		memset(&w, 0, sizeof w);
		if (i >= count && (!extra || r.p >= r.n)) break;
		if (!wwp_record(&r, detail, &w) || (i >= count && !wwp_plausible(&w))) {
			wwp_rec_free(&w);
			r = at;
			break;
		}
		if (out->count == cap) {
			WwpRec* nr = (WwpRec*)realloc(out->recs, cap * 2 * sizeof *nr);
			if (!nr) { wwp_rec_free(&w); break; }
			out->recs = nr;
			cap *= 2;
		}
		out->recs[out->count++] = w;
	}
	*whole = out->count >= count;
}

/* the list of one data root: the layout every counted record reads with (with the lvdet strings,
 * without, or with them where they are), else the one that reads the most of them -- a list a modding
 * tool has added to need not read as the shipped ones do (gamedir.c, the arcade's) */
static const char* wwp_load_list(GameDir* g, const char* root, WwpList* out)
{
	/* with the lvdet strings where they are first: on the shipped lists it reads as the all-or-none
	 * layouts do, and only it reads a list that mixes them (a modding tool's) */
	static const int modes[3] = { 2, 1, 0 };
	char path[1200];
	size_t n = 0;
	u8* b;
	bool whole;
	u32 m, i, ok, best = 0, best_read = 0, counted = 0;
	int pick = -1;
	if (!u_join(path, sizeof path, root, "boot/stage_param.dat")) return "path too long";
	b = u_read_all(path, &n, GD_MAX_LIST);
	if (!b) return "cannot read boot/stage_param.dat";
	for (m = 0; m < 3; m++) {
		/* the layout under which the most records read as songs, those after the count with them (a
		 * misread record can still let the rest run to the count without passing the end) */
		wwp_parse(b, n, modes[m], true, out, &whole, &counted);
		for (i = ok = 0; i < out->count; i++) if (wwp_plausible(&out->recs[i])) ok++;
		if (pick < 0 || ok > best || (ok == best && out->count > best_read)) { pick = modes[m]; best = ok; best_read = out->count; }
		wwp_list_free(out);
	}
	if (best_read == 0 || best_read * 2 < counted) pick = -1;
	if (pick < 0) { free(b); return "boot/stage_param.dat: not a song list this reader knows"; }
	wwp_parse(b, n, pick, true, out, &whole, &counted);
	free(b);
	if (out->count < counted) gd_note(g, "%s/boot/stage_param.dat: record %u of %u does not read; the %u after it are left out", root, out->count + 1, counted, counted - out->count - 1);
	else if (out->count > counted) gd_note(g, "%s/boot/stage_param.dat: its count says %u records, but %u more follow: read too", root, counted, out->count - counted);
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
	const WwpRec** seen;
	u32 nseen = 0;
	const char* first_err = NULL;
	JacketDirs jd;

	memset(&jd, 0, sizeof jd);
	lists = (WwpList*)calloc(g->root_count, sizeof *lists);
	rank = (u32*)calloc(g->root_count, sizeof *rank);
	if (!lists || !rank) { free(lists); free(rank); return "out of memory"; }
	for (i = 0; i < g->root_count; i++) {
		const char* e = wwp_load_list(g, g->roots[i], &lists[i]);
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
	seen = (const WwpRec**)calloc(total ? total : 1, sizeof *seen);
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
			if (w->kind == 3 || w->kind == 13) continue;   /* RANDOM, ADJUST / tutorials (a kind the shipped lists do not have is tried as a song) */
			{
				const WwpRec* other = NULL;                /* the same id on another song (a modding tool's numbering) */
				for (q = 0; q < nseen && !dup; q++) {
					if (seen[q]->id != w->id) continue;
					if (!strcmp(seen[q]->asset, w->asset)) dup = true;
					else other = seen[q];
				}
				if (dup) continue;                         /* a newer list already had it (the same id and asset) */
				if (other) gd_note(g, "two songs share id %u, \"%s\" and \"%s\": both kept", w->id, other->asset, w->asset);
			}
			seen[nseen++] = w;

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
				/* where the shipped songs keep it, then where a modding tool may */
				static const char* const at[] = { "stage/sound/%s_bgm.wav.opus", "stage/sound/%s.wav.opus", "stage/sound/%s_bgm.wav", "stage/sound/%s.wav", "stage/sound/%s" };
				for (q = 0; q < sizeof at / sizeof *at && !s->text[GD_TEXT_MUSIC_PATH]; q++) {
					snprintf(rel, sizeof rel, at[q], w->bgm);
					s->text[GD_TEXT_MUSIC_PATH] = find_file(g, order, no, rel);
				}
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
				/* <chart>_1 (Standard) / _2 (Active) gzipped in stage/data_gz, then not gzipped, then in stage/ */
				static const char* const at[] = { "stage/data_gz/%s_%u.dat.gz", "stage/data_gz/%s_%u.dat", "stage/%s_%u.dat.gz", "stage/%s_%u.dat" };
				u32 d = k & 3u, style = k >> 2;
				tmp = NULL;
				s->level[k] = w->lv[k];
				if (!w->chart[d][0] || !w->lv[k]) continue;
				for (q = 0; q < sizeof at / sizeof *at && !tmp; q++) {
					snprintf(rel, sizeof rel, at[q], w->chart[d], style + 1);
					tmp = find_file(g, order, no, rel);
				}
				if (tmp) {
					char stem[128];
					snprintf(stem, sizeof stem, "%s_%u", w->chart[d], style + 1);
					s->text[GD_TEXT_CHART_PATH + k] = tmp;
					s->text[GD_TEXT_CHART_STEM + k] = dup_s(stem);
					s->has_chart[k] = true;
					any = true;
				} else if (s->text[GD_TEXT_MUSIC_PATH])
					gd_note(g, "\"%s\" (id %u): no %s%s chart (looked for stage/data_gz/%s_%u.dat.gz)", s->text[GD_TEXT_TITLE], w->id,
					        style ? "Active " : "", gd_diff_names[d], w->chart[d], style + 1);
			}
			if (!s->text[GD_TEXT_MUSIC_PATH])
				gd_note(g, "\"%s\" (id %u): no music (looked for stage/sound/%s_bgm.wav.opus)", s->text[GD_TEXT_TITLE], w->id, w->bgm);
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

/* which game's song list this is, by how many of its records read as that game's songs do (GD_NONE
 * when neither reads) */
static int list_kind(const char* path)
{
	static const int modes[3] = { 1, 0, 2 };
	size_t n = 0;
	u8* b = u_read_all(path, &n, GD_MAX_LIST);
	ArcLayout L;
	WwpList w;
	u32 arc, wwp = 0, m, i, counted, ok;
	bool whole;
	if (!b) return GD_NONE;
	arc = arc_layout(b, n, &L);
	for (m = 0; m < 3; m++) {
		wwp_parse(b, n, modes[m], false, &w, &whole, &counted);
		for (i = ok = 0; i < w.count; i++) if (wwp_plausible(&w.recs[i])) ok++;
		wwp_list_free(&w);
		if (ok > wwp) wwp = ok;
	}
	free(b);
	return arc > wwp ? GD_ARCADE : wwp > arc ? GD_WWP : GD_NONE;
}

/* a data root: boot/stage_param.dat with stage/sound (the arcade) or stage/data_gz (Wai Wai Party).
 * The list itself says which game it is: a modding tool may have put an arcade song's charts in
 * stage/data_gz, as Wai Wai Party keeps them; the folders decide only when the list does not. */
static int detect(const char* dir)
{
	char p[1200], q[1200];
	bool gz, sound;
	int k;
	if (!u_join(p, sizeof p, dir, "boot/stage_param.dat") || !u_is_file(p)) return GD_NONE;
	gz = u_join(q, sizeof q, dir, "stage/data_gz") && u_is_dir(q);
	sound = u_join(q, sizeof q, dir, "stage/sound") && u_is_dir(q);
	if (!gz && !sound) return GD_NONE;
	if ((k = list_kind(p)) != GD_NONE) return k;
	return gz ? GD_WWP : GD_ARCADE;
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
		free(g->skin_key[i]);
		g->skin_name[i] = g->skin_sheet[i] = g->skin_key[i] = NULL;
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
		char *name, *dir, *key, rel[300], path[1400];
		key = rd_str(&r);                                 /* key: the icon's name (2d_boost/skin/<key>) */
		name = rd_str(&r);
		if (wwp) free(rd_str(&r));                        /* the name again */
		dir = rd_str(&r);
		rd_u8(&r);
		if (wwp) rd_u16(&r);
		free(rd_str(&r));
		free(rd_str(&r));
		if (r.bad || id >= GD_MAX_SKINS || g->skin_name[id]) { free(key); free(name); free(dir); skins_free(g); return false; }
		g->skin_name[id] = name;
		g->skin_key[id] = key;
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

/* The game's own judge rules: the arcade's data/system.cfg, Wai Wai Party's
 * config/system.cfg (rules.h); Wai Wai Party's baked values when neither is there. */
static void rules_read(GameDir* g)
{
	char path[1400];
	size_t n = 0;
	u8* b;
	rules_defaults(&g->rules);
	if (!gamedir_find(g, g->kind == GD_WWP ? "config/system.cfg" : "system.cfg", path, sizeof path)) return;
	b = u_read_all(path, &n, 1u << 20);
	if (!b) return;
	rules_parse(&g->rules, b, n, g->kind == GD_WWP);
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
	else { skins_read(g); rules_read(g); }
	return why;
}

void gamedir_open_none(GameDir* g)
{
	memset(g, 0, sizeof *g);
	g->kind = GD_UGCC;
	rules_defaults(&g->rules);
}

void gamedir_close(GameDir* g)
{
	u32 i;
	if (!g) return;
	for (i = 0; i < g->count; i++) song_free(&g->songs[i]);
	free(g->songs);
	for (i = 0; i < g->root_count; i++) free(g->roots[i]);
	for (i = 0; i < g->note_count; i++) free(g->notes[i]);
	free(g->notes);
	skins_free(g);
	memset(g, 0, sizeof *g);
}

/* ---- custom songs (song.ini) ------------------------------------------------------------------ */

typedef struct { char* key[32]; char* val[32]; u32 n; } Ini;

static void ini_free(Ini* in)
{
	u32 i;
	for (i = 0; i < in->n; i++) { free(in->key[i]); free(in->val[i]); }
	memset(in, 0, sizeof *in);
}

/* "Key = value" lines; [sections], ; and # comments skipped; blanks trimmed */
static void ini_parse(const char* t, size_t n, Ini* in)
{
	size_t p = 0;
	memset(in, 0, sizeof *in);
	if (n >= 3 && (u8)t[0] == 0xef && (u8)t[1] == 0xbb && (u8)t[2] == 0xbf) p = 3;
	while (p < n) {
		size_t e = p, a, b, eq;
		while (e < n && t[e] != '\n') e++;
		a = p; b = e;
		while (a < b && (t[a] == ' ' || t[a] == '\t')) a++;
		while (b > a && (t[b - 1] == ' ' || t[b - 1] == '\t' || t[b - 1] == '\r')) b--;
		p = e + 1;
		if (a == b || t[a] == ';' || t[a] == '#' || t[a] == '[') continue;
		for (eq = a; eq < b && t[eq] != '='; eq++) {}
		if (eq == b || in->n == 32) continue;
		{
			size_t ke = eq, vs = eq + 1;
			while (ke > a && (t[ke - 1] == ' ' || t[ke - 1] == '\t')) ke--;
			while (vs < b && (t[vs] == ' ' || t[vs] == '\t')) vs++;
			in->key[in->n] = dup_n((const u8*)t + a, ke - a);
			in->val[in->n] = dup_n((const u8*)t + vs, b - vs);
			if (in->key[in->n] && in->val[in->n]) in->n++;
			else { free(in->key[in->n]); free(in->val[in->n]); }
		}
	}
}

static const char* ini_get(const Ini* in, const char* key)
{
	u32 i;
	for (i = 0; i < in->n; i++) {
		const char *a = in->key[i], *b = key;
		while (*a && *b && (*a | 0x20) == (*b | 0x20)) { a++; b++; }
		if (!*a && !*b) return in->val[i];
	}
	return NULL;
}

/* a decimal like 1.250 (no locale) */
static float ini_num(const Ini* in, const char* key, float def)
{
	const char* s = ini_get(in, key);
	float v = 0.0f, scale = 1.0f;
	bool any = false, neg = false;
	if (!s) return def;
	if (*s == '-') { neg = true; s++; }
	for (; *s >= '0' && *s <= '9'; s++) { v = v * 10.0f + (float)(*s - '0'); any = true; }
	if (*s == '.') for (s++; *s >= '0' && *s <= '9'; s++) { scale /= 10.0f; v += (float)(*s - '0') * scale; any = true; }
	return any ? (neg ? -v : v) : def;
}

typedef struct { GameDir* g; const char* folder; u32 added; } CustomScan;

static void custom_one(const char* name, bool is_dir, void* ctx)
{
	static const char* const diffs[4] = { "Easy", "Normal", "Hard", "Extra" };
	static const char* const files[4] = { "easy.dat", "normal.dat", "hard.dat", "extra.dat" };
	CustomScan* cs = (CustomScan*)ctx;
	GameDir* g = cs->g;
	char dir[1100], path[1400];
	const char* v;
	size_t n = 0;
	u8* b;
	Ini in;
	GdSong s;
	u32 k, id, i;
	bool any = false;
	if (!is_dir || !u_join(dir, sizeof dir, cs->folder, name) || !u_join(path, sizeof path, dir, "song.ini")) return;
	b = u_read_all(path, &n, 1u << 16);
	if (!b) return;
	ini_parse((const char*)b, n, &in);
	free(b);
	memset(&s, 0, sizeof s);
	/* an id of its own, from its folder's name, clear of the game's */
	for (id = 2166136261u, i = 0; name[i]; i++) id = (id ^ (u8)name[i]) * 16777619u;
	id = 0x40000000u | (id & 0x0fffffffu);
	for (i = 0; i < g->count; i++) if (g->songs[i].id == id) { id++; i = (u32)-1; }
	s.id = id;
	s.genre = (u32)ini_num(&in, "Genre", GD_GENRE_CUSTOM);
	s.text[GD_TEXT_TITLE] = dup_s((v = ini_get(&in, "Title")) && v[0] ? v : name);
	s.text[GD_TEXT_ARTIST] = dup_s((v = ini_get(&in, "Artist")) ? v : "");
	s.text[GD_TEXT_SORT] = dup_s((v = ini_get(&in, "Sort")) && v[0] ? v : s.text[GD_TEXT_TITLE]);
	s.text[GD_TEXT_SHORT] = dup_s(name);
	s.text[GD_TEXT_BPM] = dup_s((v = ini_get(&in, "Bpm")) ? v : "");
	s.text[GD_TEXT_DURATION] = dup_s((v = ini_get(&in, "Duration")) ? v : "");
	s.text[GD_TEXT_CUSTOM_DIR] = dup_s(dir);
	/* the music and jacket beside it, or where the stage editor's builds name them */
	if ((v = ini_get(&in, "Music")) && v[0] && u_resolve(path, sizeof path, dir, v) && u_is_file(path)) s.text[GD_TEXT_MUSIC_PATH] = dup_s(path);
	if ((v = ini_get(&in, "Jacket")) && v[0] && u_resolve(path, sizeof path, dir, v) && u_is_file(path)) {
		s.text[GD_TEXT_JACKET_PATH] = dup_s(path);
		s.has_jacket = true;
	}
	for (k = 0; k < 4; k++) {
		s.level[k] = (u32)ini_num(&in, diffs[k], 0.0f);
		if (s.level[k] && u_join(path, sizeof path, dir, files[k]) && u_is_file(path)) {
			s.text[GD_TEXT_CHART_PATH + k] = dup_s(path);
			s.text[GD_TEXT_CHART_STEM + k] = dup_n((const u8*)files[k], strlen(files[k]) - 4);
			s.has_chart[k] = true;
			any = true;
		}
	}
	/* the hit tracks (the arcade's SHOT.wav): ShotEasy .. ShotExtra, else Shot for every chart */
	for (k = 0; k < 4; k++) {
		static const char* const shot_keys[4] = { "ShotEasy", "ShotNormal", "ShotHard", "ShotExtra" };
		if (!s.has_chart[k]) continue;
		v = ini_get(&in, shot_keys[k]);
		if (!v || !v[0]) v = ini_get(&in, "Shot");
		if (v && v[0] && u_resolve(path, sizeof path, dir, v) && u_is_file(path)) s.text[GD_TEXT_HIT_TRACK + k] = dup_s(path);
	}
	s.preview_start_ms = (u32)ini_num(&in, "PreviewStart", 0.0f);
	s.preview_end_ms = (u32)ini_num(&in, "PreviewEnd", 0.0f);
	s.cam_dist_scale = ini_num(&in, "CameraScale", 1.0f);
	if (!(s.cam_dist_scale > 0.0f)) s.cam_dist_scale = 1.0f;
	s.se_set = (u32)ini_num(&in, "SeSet", 0.0f);
	s.fx_skin = (u32)ini_num(&in, "FxSkin", 0.0f);
	ini_free(&in);
	song_fill_empty(&s);
	if (!any || !s.text[GD_TEXT_MUSIC_PATH][0]) {
		gd_note(g, "custom song %s: %s", dir, !s.text[GD_TEXT_MUSIC_PATH][0] ? "its music is not there (song.ini Music)" : "no chart (easy.dat .. extra.dat with a level in song.ini)");
		g->skipped++;
		song_free(&s);
		return;
	}
	{
		GdSong* ns = (GdSong*)realloc(g->songs, (g->count + 1) * sizeof *ns);
		if (!ns) { song_free(&s); return; }
		g->songs = ns;
		g->songs[g->count++] = s;
		cs->added++;
	}
}

u32 gamedir_add_custom(GameDir* g, const char* folder)
{
	CustomScan cs;
	if (!g || !g->kind || !folder || !folder[0] || !u_is_dir(folder)) return 0;
	cs.g = g;
	cs.folder = folder;
	cs.added = 0;
	u_dir_each(folder, custom_one, &cs);
	return cs.added;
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
