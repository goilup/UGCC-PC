/*
 * modded_lists.c -- song lists as the arcade's and Wai Wai Party's modding tools leave them, read
 * by UGCC-PC (gamedir.c): each case builds a small game folder out of two songs of a real game and
 * one of a modder's, and checks that every song of it is listed.
 *
 *   modded_lists <arcade game folder | -> <Wai Wai Party folder | -> [--keep <dir>]
 *
 * The cases are what the tools do (Groove-Coaster-Converter: a new record written in front of the
 * list, counted or not, its names as they were typed; its arcade mode copies the charts into
 * stage/data_gz, where Wai Wai Party keeps them):
 *   arcade "typed"      a modder's song after the two: spaces and other letters in its names, a
 *                       genre and a level past the shipped ones, its charts in stage/data_gz (one
 *                       gzipped) and stage/, a chart named that is not there
 *   arcade "uncounted"  the modder's record in front, the count not raised: the last song is past it
 *   arcade "overcount"  a count one past the records
 *   wwp "uncounted"     the modder's record in front without the lvdet strings the others have, the
 *                       count not raised; one chart not gzipped
 * The folders go to build/modded_lists (or --keep).  Exit 1 if a case fails.
 */
#include "../src/gamedir.c"
#include "../src/gz.h"

typedef struct { u8* b; size_t n, cap; } W;

static void put(W* w, const void* p, size_t n)
{
	if (w->n + n > w->cap) {
		size_t c = w->cap ? w->cap * 2 : 4096;
		while (c < w->n + n) c *= 2;
		w->b = (u8*)realloc(w->b, c);
		w->cap = c;
	}
	memcpy(w->b + w->n, p, n);
	w->n += n;
}
static void put8(W* w, u32 v) { u8 c = (u8)v; put(w, &c, 1); }
static void put16(W* w, u32 v) { put8(w, v >> 8); put8(w, v); }
static void put32(W* w, u32 v) { put16(w, v >> 16); put16(w, v); }
static void puts8(W* w, const char* s) { size_t n = strlen(s); put8(w, (u32)n); put(w, s, n); }

static bool copy_file(const char* from, const char* to)
{
	size_t n = 0;
	char dir[1400];
	u8* b = u_read_all(from, &n, 512u << 20);
	bool ok;
	if (!b) { printf("    cannot read %s\n", from); return false; }
	snprintf(dir, sizeof dir, "%s", to);
	*(char*)u_basename(dir) = '\0';
	u_mkdirs(dir);
	ok = u_write_all(to, b, n);
	free(b);
	return ok;
}

/* a file of the game (gzipped or not) written as `to`: plain when `plain`, gzipped when `gzip` */
static bool copy_as(const char* from, const char* to, bool plain, bool gzip)
{
	size_t n = 0, on = 0;
	u8 *b = u_read_all(from, &n, 512u << 20), *o = NULL;
	char dir[1400];
	bool ok;
	if (!b) return false;
	if (plain && gz_is_gzip(b, n)) { if (gz_gunzip(b, n, &o, &on, 512u << 20)) { free(b); return false; } }
	else if (gzip && !gz_is_gzip(b, n)) { if (gz_gzip(b, n, &o, &on)) { free(b); return false; } }
	snprintf(dir, sizeof dir, "%s", to);
	*(char*)u_basename(dir) = '\0';
	u_mkdirs(dir);
	ok = u_write_all(to, o ? o : b, o ? on : n);
	free(b);
	free(o);
	return ok;
}

static const GdSong* song_by_id(const GameDir* g, u32 id)
{
	u32 i;
	for (i = 0; i < g->count; i++) if (g->songs[i].id == id) return &g->songs[i];
	return NULL;
}

static const GdSong* song_by_title(const GameDir* g, const char* title)
{
	u32 i;
	for (i = 0; i < g->count; i++) if (!strcmp(g->songs[i].text[GD_TEXT_TITLE], title)) return &g->songs[i];
	return NULL;
}

static u32 charts_of(const GdSong* s)
{
	u32 k, n = 0;
	for (k = 0; k < GD_SLOTS; k++) n += s->has_chart[k];
	return n;
}

static int check(const char* name, const char* folder, int kind, u32 songs, const char* mod, u32 mod_charts, const char* note, const GdSong* const* real)
{
	GameDir g;
	const char* e = gamedir_open(folder, &g);
	const GdSong* m;
	u32 i;
	bool noted = !note;
	int bad = 0;
	if (e) { printf("  %-22s FAILED: %s\n", name, e); return 1; }
	m = song_by_title(&g, mod);
	for (i = 0; i < g.note_count; i++) if (note && strstr(g.notes[i], note)) noted = true;
	if (g.kind != kind) { printf("  %-22s FAILED: read as %s\n", name, g.kind == GD_WWP ? "Wai Wai Party" : "the arcade"); bad = 1; }
	if (g.count != songs) { printf("  %-22s FAILED: %u songs, not %u\n", name, g.count, songs); bad = 1; }
	if (!m) { printf("  %-22s FAILED: the modder's song is not listed\n", name); bad = 1; }
	else if (charts_of(m) != mod_charts) { printf("  %-22s FAILED: the modder's song has %u charts, not %u\n", name, charts_of(m), mod_charts); bad = 1; }
	else if (!m->has_jacket) { printf("  %-22s FAILED: the modder's jacket is not found\n", name); bad = 1; }
	if (!noted) { printf("  %-22s FAILED: no note \"%s\"\n", name, note); bad = 1; }
	for (i = 0; i < 2; i++) {
		/* the two real songs as the game has them: the same id, title and charts */
		const GdSong* s = song_by_id(&g, real[i]->id);
		if (!s || strcmp(s->text[GD_TEXT_TITLE], real[i]->text[GD_TEXT_TITLE]) || charts_of(s) != charts_of(real[i])) {
			printf("  %-22s FAILED: \"%s\" (id %u) is not as the game has it\n", name, real[i]->text[GD_TEXT_TITLE], real[i]->id);
			bad = 1;
		}
	}
	if (!bad) printf("  %-22s ok: %u songs, the modder's with %u charts\n", name, g.count, charts_of(m));
	for (i = 0; i < g.note_count; i++) printf("      note: %s\n", g.notes[i]);
	gamedir_close(&g);
	return bad;
}

/* ---- the arcade -------------------------------------------------------------------------------- */

typedef struct { size_t at, end; u32 id; } RecSpan;

/* a real song's files into the folder `data`, under the names its record gives */
static bool arc_copy_song(const GdSong* s, const char* data)
{
	char to[1400], rel[600];
	u32 k;
	snprintf(rel, sizeof rel, "stage/sound/%s", u_basename(s->text[GD_TEXT_MUSIC_PATH]));
	if (!u_join(to, sizeof to, data, rel) || !copy_file(s->text[GD_TEXT_MUSIC_PATH], to)) return false;
	if (s->has_jacket) {
		snprintf(rel, sizeof rel, "stage/2d/%s", u_basename(s->text[GD_TEXT_JACKET_PATH]));
		if (u_join(to, sizeof to, data, rel)) copy_file(s->text[GD_TEXT_JACKET_PATH], to);
	}
	for (k = 0; k < 4; k++) {
		if (!s->has_chart[k]) continue;
		snprintf(rel, sizeof rel, "stage/%s", u_basename(s->text[GD_TEXT_CHART_PATH + k]));
		if (!u_join(to, sizeof to, data, rel) || !copy_file(s->text[GD_TEXT_CHART_PATH + k], to)) return false;
	}
	return true;
}

/* the modder's record (Groove-Coaster-Converter's fields, as typed) */
static void arc_mod_record(W* w, ArcLayout L)
{
	static const char* const chart[4] = { "ac_mycustom_easy", "ac_mycustom_normal", "ac_my custom_hard", "data master" };
	u32 k;
	put32(w, 9001);
	puts8(w, "My Custom Song (mod) \xe3\x83\xa2\xe3\x83\x83\xe3\x83\x89");   /* + "mod" in katakana */
	puts8(w, "my custom");
	puts8(w, "Modder");
	if (L.source) puts8(w, "");
	puts8(w, "my custom song");
	put8(w, 99);                                      /* a genre of its own */
	puts8(w, "2'05");                                 /* a duration as typed */
	put8(w, 3); put8(w, 6); put8(w, 9); put8(w, 99);  /* a level past the shipped */
	puts8(w, "150");
	for (k = 0; k < L.nvol; k++) put8(w, 100);
	put32(w, 0); put32(w, 60000); put32(w, 90000);
	put8(w, 1); put8(w, 0);
	puts8(w, "my custom song");                       /* the music: "my custom song_BGM.wav" */
	for (k = 0; k < L.nmid; k++) puts8(w, "");
	for (k = 0; k < 4; k++) puts8(w, chart[k]);
	puts8(w, "");
	for (k = 0; k < L.ntail; k++) put8(w, k == 5);
}

static int arcade_cases(const char* game, const char* keep)
{
	static const char* const cases[3] = { "arcade typed", "arcade uncounted", "arcade overcount" };
	GameDir g;
	const char* e;
	char path[1400], data[1400], to[1400];
	size_t n = 0;
	u8* b;
	Rd r;
	ArcLayout L;
	RecSpan* sp;
	u32 count, i, a = (u32)-1, c, fails = 0;
	const GdSong *sa = NULL, *sb = NULL, *real[2];
	size_t trailer;
	if ((e = gamedir_open(game, &g)) != NULL || g.kind != GD_ARCADE) { printf("  arcade: %s does not open as the arcade's (%s)\n", game, e ? e : "?"); return 1; }
	if (!u_join(path, sizeof path, g.roots[0], "boot/stage_param.dat") || !(b = u_read_all(path, &n, GD_MAX_LIST)) || !arc_layout(b, n, &L)) {
		printf("  arcade: its list does not read\n");
		gamedir_close(&g);
		return 1;
	}
	r.b = b; r.n = n; r.p = 0; r.bad = false;
	count = rd_u16(&r);
	sp = (RecSpan*)calloc(count, sizeof *sp);
	for (i = 0; i < count; i++) {
		sp[i].at = r.p;
		sp[i].id = (u32)b[r.p] << 24 | (u32)b[r.p + 1] << 16 | (u32)b[r.p + 2] << 8 | b[r.p + 3];
		arc_record(&r, L);
		sp[i].end = r.p;
	}
	trailer = r.p;
	/* two songs with music, a jacket and two charts or more */
	for (i = 0; i < count && !sb; i++) {
		const GdSong* s = song_by_id(&g, sp[i].id);
		if (!s || !s->has_jacket || charts_of(s) < 2) continue;
		if (!sa) { sa = s; a = i; }
		else sb = s;
	}
	real[0] = sa;
	real[1] = sb;
	if (!sb) { printf("  arcade: no two songs to build from\n"); free(sp); free(b); gamedir_close(&g); return 1; }
	for (c = 0; c < 3; c++) {
		W w = { 0 };
		u32 ib;
		for (ib = 0; ib < count && sp[ib].id != sb->id; ib++) {}
		snprintf(to, sizeof to, "%s/%s", keep, cases[c]);
		if (!u_join(data, sizeof data, to, "data")) continue;
		/* the list */
		put16(&w, c == 1 ? 2 : c == 2 ? 4 : 3);
		if (c == 1) arc_mod_record(&w, L);
		put(&w, b + sp[a].at, sp[a].end - sp[a].at);
		put(&w, b + sp[ib].at, sp[ib].end - sp[ib].at);
		if (c != 1) arc_mod_record(&w, L);
		put(&w, b + trailer, n - trailer);
		if (!u_join(path, sizeof path, data, "boot")) continue;
		u_mkdirs(path);
		u_join(path, sizeof path, data, "boot/stage_param.dat");
		u_write_all(path, w.b, w.n);
		free(w.b);
		/* the files: the two songs' as they are, the modder's where the tool puts them */
		if (!arc_copy_song(sa, data) || !arc_copy_song(sb, data)) { printf("  %s: cannot copy the songs\n", cases[c]); fails++; continue; }
		{
			char rel[600];
			u32 ka = 0, kb;
			while (!sa->has_chart[ka]) ka++;
			for (kb = ka + 1; !sa->has_chart[kb]; kb++) {}
			u_join(path, sizeof path, data, "stage/sound/my custom song_BGM.wav");
			copy_file(sa->text[GD_TEXT_MUSIC_PATH], path);
			u_join(path, sizeof path, data, "stage/2d/my custom_menu.dds");
			copy_file(sa->text[GD_TEXT_JACKET_PATH], path);
			u_join(path, sizeof path, data, "stage/data_gz/ac_mycustom_easy.dat");
			copy_as(sa->text[GD_TEXT_CHART_PATH + ka], path, true, false);
			u_join(path, sizeof path, data, "stage/data_gz/ac_mycustom_normal.dat.gz");
			copy_as(sa->text[GD_TEXT_CHART_PATH + kb], path, false, true);
			snprintf(rel, sizeof rel, "stage/%s.dat", "ac_my custom_hard");
			u_join(path, sizeof path, data, rel);
			copy_as(sa->text[GD_TEXT_CHART_PATH + kb], path, true, false);
		}
		fails += check(cases[c], to, GD_ARCADE, 3, "My Custom Song (mod) \xe3\x83\xa2\xe3\x83\x83\xe3\x83\x89", 3,
		               c == 0 ? "no EXTRA chart \"data master\"" : c == 1 ? "its count says 2 records, but more follow" : "record 4 of 4 does not read", real);
	}
	free(sp);
	free(b);
	gamedir_close(&g);
	return (int)fails;
}

/* ---- Wai Wai Party -------------------------------------------------------------------------------- */

static void wwp_mod_record(W* w)
{
	static const char* const chart[4] = { "modsong_easy", "modsong_normal", "modsong_hard", "modsong_master" };
	u32 k;
	put32(w, 9001);
	puts8(w, "\xe3\x83\xa2\xe3\x83\x83\xe3\x83\x89\xe3\x81\xae\xe6\x9b\xb2");   /* "a modded song" in Japanese */
	puts8(w, "Modded Song");
	puts8(w, "modsong");
	puts8(w, "Modder");
	puts8(w, "");
	puts8(w, "Modder");
	for (k = 0; k < 3; k++) puts8(w, "");
	puts8(w, "");
	puts8(w, "modded song");
	put8(w, 1);
	puts8(w, "1:59");
	for (k = 0; k < 8; k++) put8(w, k < 4 ? 2 + 2 * k : 0);
	puts8(w, "128");
	for (k = 0; k < 8; k++) put8(w, 100);
	put32(w, 0); put32(w, 30000); put32(w, 45000);
	put8(w, 0); put8(w, 1); put8(w, 0);               /* skin, sound set, kind (a song) */
	puts8(w, "modsong");
	puts8(w, "");
	for (k = 0; k < 4; k++) puts8(w, chart[k]);
	puts8(w, "");
	puts8(w, "1.0");
	put8(w, 1); put8(w, 0);
	/* no lvdet strings (the tool leaves them out of a record it calls DLC) */
}

static int wwp_cases(const char* game, const char* keep)
{
	GameDir g;
	const char* e;
	char path[1400], root[1400], to[1400];
	size_t n = 0, best_n = 0;
	u8 *b = NULL, *best = NULL;
	u32 i, k, fails = 0, ia = (u32)-1, ib = (u32)-1, counted, sa_id = 0, sb_id = 0;
	WwpList lst;
	bool whole;
	size_t at[4096], end[4096];
	Rd r;
	if ((e = gamedir_open(game, &g)) != NULL || g.kind != GD_WWP) { printf("  wwp: %s does not open as Wai Wai Party's (%s)\n", game, e ? e : "?"); return 1; }
	/* the longest list with the lvdet strings (the update's) */
	for (i = 0; i < g.root_count; i++) {
		if (!u_join(path, sizeof path, g.roots[i], "boot/stage_param.dat") || !(b = u_read_all(path, &n, GD_MAX_LIST))) continue;
		wwp_parse(b, n, 1, false, &lst, &whole, &counted);
		if (whole && n > best_n && counted < 4096) { free(best); best = b; best_n = n; } else free(b);
		wwp_list_free(&lst);
	}
	if (!best) { printf("  wwp: no list with the lvdet strings\n"); gamedir_close(&g); return 1; }
	r.b = best; r.n = best_n; r.p = 0; r.bad = false;
	counted = rd_u16(&r);
	for (i = 0; i < counted; i++) {
		WwpRec w;
		const GdSong* s;
		memset(&w, 0, sizeof w);
		at[i] = r.p;
		wwp_record(&r, 1, &w);
		end[i] = r.p;
		s = song_by_id(&g, w.id);
		if (w.kind == 0 && s && s->has_chart[0] && s->has_chart[1] && ib == (u32)-1) { if (ia == (u32)-1) { ia = i; sa_id = w.id; } else { ib = i; sb_id = w.id; } }
		wwp_rec_free(&w);
	}
	if (ib == (u32)-1) { printf("  wwp: no two songs to build from\n"); free(best); gamedir_close(&g); return 1; }
	snprintf(to, sizeof to, "%s/%s", keep, "wwp uncounted");
	u_join(root, sizeof root, to, "romfs");
	{
		W w = { 0 };
		u32 two[2];
		two[0] = ia; two[1] = ib;
		put16(&w, 2);                                  /* the count not raised */
		wwp_mod_record(&w);
		put(&w, best + at[ia], end[ia] - at[ia]);
		put(&w, best + at[ib], end[ib] - at[ib]);
		u_join(path, sizeof path, root, "boot");
		u_mkdirs(path);
		u_join(path, sizeof path, root, "boot/stage_param.dat");
		u_write_all(path, w.b, w.n);
		free(w.b);
		/* the two songs' files, under their record's names */
		for (k = 0; k < 2; k++) {
			WwpRec rec;
			Rd q;
			const GdSong* s;
			u32 d;
			char rel[600];
			memset(&rec, 0, sizeof rec);
			q.b = best; q.n = best_n; q.p = at[two[k]]; q.bad = false;
			wwp_record(&q, 1, &rec);
			s = song_by_id(&g, rec.id);
			snprintf(rel, sizeof rel, "stage/sound/%s_bgm.wav.opus", rec.bgm);
			u_join(path, sizeof path, root, rel);
			copy_file(s->text[GD_TEXT_MUSIC_PATH], path);
			for (d = 0; d < GD_SLOTS; d++) {
				if (!s->has_chart[d]) continue;
				snprintf(rel, sizeof rel, "stage/data_gz/%s_%u.dat.gz", rec.chart[d & 3u], (d >> 2) + 1);   /* Standard _1, Active _2 */
				u_join(path, sizeof path, root, rel);
				copy_file(s->text[GD_TEXT_CHART_PATH + d], path);
			}
			if (k == 0) {
				/* the modder's song: the first one's music and charts under its names, one not gzipped */
				u_join(path, sizeof path, root, "stage/sound/modsong_bgm.wav.opus");
				copy_file(s->text[GD_TEXT_MUSIC_PATH], path);
				u_join(path, sizeof path, root, "stage/data_gz/modsong_easy_1.dat.gz");
				copy_file(s->text[GD_TEXT_CHART_PATH + 0], path);
				u_join(path, sizeof path, root, "stage/data_gz/modsong_normal_1.dat");
				copy_as(s->text[GD_TEXT_CHART_PATH + 1], path, true, false);
				if (s->has_jacket) {
					u_join(path, sizeof path, root, "stage/2d/modsong_menu.bntx");
					copy_file(s->text[GD_TEXT_JACKET_PATH], path);
				}
			}
			wwp_rec_free(&rec);
		}
	}
	{
		const GdSong* real[2];
		real[0] = song_by_id(&g, sa_id); real[1] = song_by_id(&g, sb_id);
		fails += check("wwp uncounted", to, GD_WWP, 3, "Modded Song", 2, "its count says 2 records, but 1 more follow", real);
	}
	free(best);
	gamedir_close(&g);
	return (int)fails;
}

int main(int argc, char** argv)
{
	const char* keep = "build/modded_lists";
	int fails = 0;
	if (argc < 3) { fprintf(stderr, "usage: modded_lists <arcade game folder | -> <Wai Wai Party folder | -> [--keep <dir>]\n"); return 2; }
	if (argc > 4 && !strcmp(argv[3], "--keep")) keep = argv[4];
	if (strcmp(argv[1], "-")) fails += arcade_cases(argv[1], keep);
	if (strcmp(argv[2], "-")) fails += wwp_cases(argv[2], keep);
	printf(fails ? "%d cases FAILED\n" : "every case reads\n", fails);
	return fails ? 1 : 0;
}
