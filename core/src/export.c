/*
 * export.c -- a stage project put into a real game's own folders (export.h).
 */
#include <ctype.h>
#include <math.h>
#include <stdarg.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#include "export.h"
#include "gz.h"
#include "media.h"
#include "mediaw.h"
#include "src_chart.h"
#include "stagebuild.h"
#include "ufile.h"

#define EX_MAX_FILE (96u << 20)

/* ---- paths ----------------------------------------------------------------------------------------- */

static bool same_ci(char a, char b)
{
	if (a == '\\') a = '/';
	if (b == '\\') b = '/';
	return tolower((unsigned char)a) == tolower((unsigned char)b);
}

/* `path` under one of g's roots: its index, and the path below it ("/" separators); -1 if none */
static int root_rel(const GameDir* g, const char* path, char* rel, size_t n)
{
	u32 i;
	for (i = 0; i < g->root_count; i++) {
		const char* r = g->roots[i];
		size_t k = 0, l = strlen(r);
		while (k < l && path[k] && same_ci(r[k], path[k])) k++;
		if (k == l && (path[k] == '/' || path[k] == '\\')) {
			size_t j;
			snprintf(rel, n, "%s", path + k + 1);
			for (j = 0; rel[j]; j++) if (rel[j] == '\\') rel[j] = '/';
			return (int)i;
		}
	}
	return -1;
}

/* the game's own romfs (Wai Wai Party's base game and update: config/ is there), not a DLC pack's */
static bool program_root(const GameDir* g, int i)
{
	char p[1200];
	if (g->kind != GD_WWP) return true;
	return i >= 0 && u_join(p, sizeof p, g->roots[i], "config") && u_is_dir(p);
}

static bool write_rel(const char* root, const char* rel, const void* d, size_t n)
{
	char path[1600], dir[1600];
	char* slash;
	if (!u_join(path, sizeof path, root, rel)) return false;
	snprintf(dir, sizeof dir, "%s", path);
	slash = strrchr(dir, '/');
	if (slash) { *slash = '\0'; if (!u_mkdirs(dir)) return false; }
	return u_write_all(path, d, n);
}

static bool mkdirs_for(const char* root, const char* rel, char* path, size_t n)
{
	char dir[1600];
	char* slash;
	if (!u_join(path, n, root, rel)) return false;
	snprintf(dir, sizeof dir, "%s", path);
	slash = strrchr(dir, '/');
	if (slash) { *slash = '\0'; if (!u_mkdirs(dir)) return false; }
	return true;
}

/* "<stem>.dat.gz" -> "<stem><suffix>.dat.gz" (or .dat) */
static bool sibling(const char* rel, const char* suffix, char* out, size_t n)
{
	size_t l = strlen(rel), cut;
	bool gz = l > 7 && !strcmp(rel + l - 7, ".dat.gz");
	if (gz) cut = l - 7;
	else if (l > 4 && !strcmp(rel + l - 4, ".dat")) cut = l - 4;
	else return false;
	return (size_t)snprintf(out, n, "%.*s%s%s", (int)cut, rel, suffix, gz ? ".dat.gz" : ".dat") < n;
}

static void add_file(ExResult* r, const char* rel, u8 kind, int diff, int slot, bool written)
{
	ExFile* f;
	if (r->n == r->cap) {
		u32 cap = r->cap ? r->cap * 2 : 32;
		ExFile* nv = (ExFile*)realloc(r->v, cap * sizeof *nv);
		if (!nv) return;
		r->v = nv;
		r->cap = cap;
	}
	f = &r->v[r->n++];
	memset(f, 0, sizeof *f);
	snprintf(f->rel, sizeof f->rel, "%s", rel);
	f->kind = kind;
	f->diff = (s8)diff;
	f->slot = (s8)slot;
	f->written = written;
}

void ex_result_free(ExResult* r)
{
	free(r->v);
	memset(r, 0, sizeof *r);
}

/* ---- what the game is ------------------------------------------------------------------------------- */

typedef struct { const char* dir; u32 best; } VerScan;

static void ver_each(const char* name, bool is_dir, void* ctx)
{
	VerScan* v = (VerScan*)ctx;
	char path[1400];
	u8 h[52];
	size_t l = strlen(name);
	FILE* f;
	if (is_dir || l < 5 || strcmp(name + l - 4, ".dat") || strstr(name, "_ext.dat") || strstr(name, "_clip.dat")) return;
	if (!u_join(path, sizeof path, v->dir, name) || !(f = u_fopen(path, "rb"))) return;
	if (fread(h, 1, sizeof h, f) == sizeof h) {
		u32 s0 = (u32)h[0] << 24 | (u32)h[1] << 16 | (u32)h[2] << 8 | h[3];
		u32 vp = (u32)h[40] << 24 | (u32)h[41] << 16 | (u32)h[42] << 8 | h[43];
		u32 ver = (u32)h[48] << 24 | (u32)h[49] << 16 | (u32)h[50] << 8 | h[51];
		if (s0 == 52 && vp == 48 && ver > v->best && ver < 20000) v->best = ver;
	}
	fclose(f);
}

u32 ex_game_chart_version(const GameDir* g)
{
	VerScan v;
	char dir[1200];
	u32 i;
	v.best = 0;
	if (g->kind == GD_WWP) return 10705;
	for (i = 0; i < g->root_count; i++) {
		if (!u_join(dir, sizeof dir, g->roots[i], "stage")) continue;
		v.dir = dir;
		u_dir_each(dir, ver_each, &v);
	}
	return v.best;
}

bool ex_song_replaceable(const GameDir* g, const GdSong* s, char* why, size_t why_n)
{
	char rel[600];
	u32 k;
	int ri;
	bool any = false;
	if (why && why_n) why[0] = '\0';
	if (!s->text[GD_TEXT_MUSIC_PATH][0]) { if (why) snprintf(why, why_n, "it has no music file"); return false; }
	for (k = 0; k < GD_SLOTS; k++) if (s->has_chart[k]) any = true;
	if (!any) { if (why) snprintf(why, why_n, "it has no chart"); return false; }
	if (s->text[GD_TEXT_CUSTOM_DIR][0]) { if (why) snprintf(why, why_n, "it is a UGCC custom song"); return false; }
	ri = root_rel(g, s->text[GD_TEXT_MUSIC_PATH], rel, sizeof rel);
	if (ri < 0) { if (why) snprintf(why, why_n, "its music is not under the game's folders"); return false; }
	if (!program_root(g, ri)) {
		if (why) snprintf(why, why_n, "it comes from a DLC pack, a separate archive the game's LayeredFS folder does not reach: pick a song of the base game or its update");
		return false;
	}
	for (k = 0; k < GD_SLOTS; k++) {
		if (!s->has_chart[k]) continue;
		ri = root_rel(g, s->text[GD_TEXT_CHART_PATH + k], rel, sizeof rel);
		if (!program_root(g, ri)) { if (why) snprintf(why, why_n, "its charts come from a DLC pack: pick a song of the base game or its update"); return false; }
	}
	return true;
}

/* ---- the export ------------------------------------------------------------------------------------- */

/* the project's difficulty for the game's `d` (EASY NORMAL HARD EXTRA/MASTER): its own, else the nearest */
static int pick_diff(const Project* p, int d)
{
	int k;
	if (p->charts[d].present) return d;
	for (k = 1; k < PJ_DIFFS; k++) {
		if (d - k >= 0 && p->charts[d - k].present) return d - k;
		if (d + k < PJ_DIFFS && p->charts[d + k].present) return d + k;
	}
	return -1;
}

static const char* const k_game_diff[2][4] = { { "EASY", "NORMAL", "HARD", "EXTRA" }, { "EASY", "NORMAL", "HARD", "MASTER" } };

/* the arcade's menu atlas (512 x 256): the jacket at 160, 48 and 28 pixels where the game's
 * own put it; the title and artist pictures beside them are left out */
static u8* arcade_atlas(const u8* rgba, u32 w, u32 h, size_t* n)
{
	static const u32 slot[3][3] = { { 0, 0, 160 }, { 160, 64, 48 }, { 162, 2, 28 } };
	u8 *atlas = (u8*)calloc(512 * 256, 4), *tmp = (u8*)malloc(160 * 160 * 4), *out;
	u32 s, y;
	if (!atlas || !tmp) { free(atlas); free(tmp); return NULL; }
	for (s = 0; s < 3; s++) {
		u32 x0 = slot[s][0], y0 = slot[s][1], sz = slot[s][2];
		mw_image_resize(rgba, w, h, tmp, sz, sz, true);
		for (y = 0; y < sz; y++) memcpy(atlas + ((size_t)(y0 + y) * 512 + x0) * 4, tmp + (size_t)y * sz * 4, (size_t)sz * 4);
	}
	out = mw_dds_rgba(atlas, 512, 256, n);
	free(atlas);
	free(tmp);
	return out;
}

static const char* k_readme_wwp =
	"A GROOVE COASTER WAI WAI PARTY!!!! stage, exported by UGCC-PC's stage editor.\r\n\r\n"
	"It replaces the song \"%s\" (id %u). Copy the atmosphere folder to the root of the\r\n"
	"Switch's SD card (Atmosphere's LayeredFS: atmosphere/contents/" EX_WWP_PROGRAM "/romfs).\r\n"
	"Delete the files again to have the song back as it was.\r\n\r\n"
	"The song select still shows the replaced song's title, artist, levels and preview;\r\n"
	"the stage, the music%s are the project's.\r\n";

static const char* k_readme_arcade =
	"A GROOVE COASTER (arcade) stage, exported by UGCC-PC's stage editor.\r\n\r\n"
	"It replaces the song \"%s\" (id %u). Copy the data folder over the game's own data\r\n"
	"folder -- keep a copy of the files it replaces to have the song back as it was.\r\n\r\n"
	"The song select still shows the replaced song's title, artist, levels and preview;\r\n"
	"the stage, the music, the hit track%s are the project's.\r\n";

bool ex_export(const Project* p, const GameDir* g, const ExOptions* o, ExResult* r, PjIssues* is)
{
	const GdSong* s = NULL;
	char why[300], rel[600], path[1600], src[1400];
	u32 i, k, nslots, music_ms = 0, version = 0, errors0 = is ? is->errors : 0;
	bool wwp = g->kind == GD_WWP, built[PJ_DIFFS], ok = true;
	DatChart charts[PJ_DIFFS];
	DatSidecar sides[PJ_DIFFS];
	MediaAudio a;
	const char* e;
	char (*copy)[64] = NULL;                                  /* the models copied in from o->models_from */
	u32 ncopy = 0;

	memset(r, 0, sizeof *r);
	memset(charts, 0, sizeof charts);
	memset(sides, 0, sizeof sides);
	memset(built, 0, sizeof built);
	if (g->kind != GD_WWP && g->kind != GD_ARCADE) { pj_issue(is, PJ_ERROR, "", NAN, "the game folder is not Wai Wai Party's or an arcade version's"); return false; }
	if (p->ugcc_only) { pj_issue(is, PJ_ERROR, "project.json", NAN, "the project is made for UGCC only (\"target\": \"ugcc\"): the real games' limits do not hold for it"); return false; }
	for (i = 0; i < g->count; i++) if (g->songs[i].id == o->song_id) { s = &g->songs[i]; break; }
	if (!s) { pj_issue(is, PJ_ERROR, "", NAN, "the game has no song %u", (unsigned)o->song_id); return false; }
	if (!ex_song_replaceable(g, s, why, sizeof why)) { pj_issue(is, PJ_ERROR, "", NAN, "\"%s\" cannot be replaced: %s", s->text[GD_TEXT_TITLE], why); return false; }
	if (!o->out_dir || !o->out_dir[0]) { pj_issue(is, PJ_ERROR, "", NAN, "no folder to export to"); return false; }
	if (!u_join(r->root, sizeof r->root, o->out_dir, wwp ? "atmosphere/contents/" EX_WWP_PROGRAM "/romfs" : "data")) { pj_issue(is, PJ_ERROR, "", NAN, "the export folder's path is too long"); return false; }

	/* the music */
	if (!p->music || !p->music[0] || !u_resolve(src, sizeof src, p->folder, p->music) || !u_is_file(src)) {
		pj_issue(is, PJ_ERROR, "project.json", NAN, "the music \"%s\" is not in the project folder", p->music ? p->music : "");
		return false;
	}
	e = media_audio_open(src, &a);
	if (e) { pj_issue(is, PJ_ERROR, "project.json", NAN, "the music \"%s\" cannot be read: %s", p->music, e); return false; }
	music_ms = a.rate ? (u32)(a.frames * 1000u / a.rate) : 0;
	media_audio_close(&a);

	/* what the song select keeps */
	pj_issue(is, PJ_NOTE, "", NAN, "replacing \"%s\": the song select keeps its title, artist, levels and preview", s->text[GD_TEXT_TITLE]);
	if (wwp && fabsf(s->cam_dist_scale - p->cam_scale) > 0.001f)
		pj_issue(is, PJ_WARN, "project.json", NAN, "\"%s\" has the camera distance x%.2f in the game's song list, the project x%.2f: the game shows the stage %s than the editor (pick a song at x%.2f, or set the project's \"camera_scale\" to %.2f)",
		         s->text[GD_TEXT_TITLE], s->cam_dist_scale, p->cam_scale, s->cam_dist_scale > p->cam_scale ? "from further away" : "closer", p->cam_scale, s->cam_dist_scale);
	if (!wwp) {
		version = ex_game_chart_version(g);
		if (!version) version = 10501;
	}

	/* the charts, each difficulty built once */
	nslots = wwp ? GD_SLOTS : 4;
	for (k = 0; k < nslots && ok; k++) {
		int gd = (int)(k & 3u), d;
		const char* cpath = s->text[GD_TEXT_CHART_PATH + k];
		u8 *cb = NULL, *sb = NULL, *gzb = NULL;
		size_t cn = 0, sn = 0, gzn = 0;
		static const u8 clip_empty[8] = { 0, 0, 0, 0, 0, 0, 0, 0 };
		if (!s->has_chart[k]) continue;
		d = pick_diff(p, gd);
		if (d < 0) { pj_issue(is, PJ_ERROR, "", NAN, "the project has no chart"); ok = false; break; }
		if (d != gd && (k >> 2) == 0)
			pj_issue(is, PJ_WARN, "", NAN, "\"%s\" has a %s chart and the project none: it gets the project's %s", s->text[GD_TEXT_TITLE], k_game_diff[wwp][gd], pj_diff_names[d]);
		if (!built[d]) {
			if (!sb_build_chart(p, d, music_ms, NAN, &charts[d], &sides[d], is)) { ok = false; break; }
			built[d] = true;
			if (!wwp) {
				/* the arcade version's own header: its newest chart version (GC1EX 10501, GC4MAX 10705) */
				charts[d].version = version;
			}
			/* the model names: in the game, and (Wai Wai Party) not only in a DLC pack */
			for (i = 0; i < charts[d].s9.nA; i++) {
				char name[64], mrel[100], mpath[1400];
				u32 nl = charts[d].s9.A[i].n < 63 ? charts[d].s9.A[i].n : 63;
				u32 m;
				memcpy(name, charts[d].s9.A[i].b, nl);
				name[nl] = '\0';
				for (m = 0; m < p->nmodels; m++) {
					size_t gl = strlen(p->models[m].game_name);
					if (!strcmp(p->models[m].game_name, name)) break;
					/* a picture's colours: <its game name>_<n> */
					if (p->models[m].picture && !strncmp(name, p->models[m].game_name, gl) && name[gl] == '_' && name[gl + 1] >= '1' && name[gl + 1] <= '9') break;
				}
				if (m < p->nmodels) continue;                   /* the stage's own: written below */
				for (m = 0; m < SB_FAKE_MODELS && strcmp(sb_fake_names[m], name); m++) {}
				if (m < SB_FAKE_MODELS) continue;               /* the fake notes': written below */
				snprintf(mrel, sizeof mrel, "model/%s.tumo", name);
				if (!gamedir_find(g, mrel, mpath, sizeof mpath)) {
					/* the author's game's own model (they accepted it is that game's file): copied in below */
					if (o->models_from && gamedir_find(o->models_from, mrel, mpath, sizeof mpath)) {
						for (m = 0; m < ncopy && strcmp(copy[m], name); m++) {}
						if (m == ncopy) {
							char (*grown)[64] = (char (*)[64])realloc(copy, (ncopy + 1) * sizeof *copy);
							if (grown) { copy = grown; snprintf(copy[ncopy++], 64, "%s", name); }
						}
						continue;
					}
					pj_issue(is, PJ_ERROR, "stage.json", NAN, "the model \"%s\" is not in this game's files", name);
					ok = false;
				} else if (wwp) {
					char r2[600];
					if (!program_root(g, root_rel(g, mpath, r2, sizeof r2)))
						pj_issue(is, PJ_WARN, "stage.json", NAN, "the model \"%s\" comes from a DLC pack: the stage needs that pack installed", name);
				}
			}
			if (!ok) break;
		}
		if (root_rel(g, cpath, rel, sizeof rel) < 0) { pj_issue(is, PJ_ERROR, "", NAN, "the chart %s is not under the game's folders", cpath); ok = false; break; }
		cb = dat_chart_write(&charts[d], &cn);
		sb = dat_sidecar_write(&sides[d], &sn);
		if (!cb || !sb) { free(cb); free(sb); pj_issue(is, PJ_ERROR, "", NAN, "out of memory"); ok = false; break; }
		for (i = 0; i < 3 && ok; i++) {
			const u8* d0 = i == 0 ? cb : i == 1 ? sb : clip_empty;
			size_t n0 = i == 0 ? cn : i == 1 ? sn : sizeof clip_empty;
			char fr[600];
			if (i == 0) snprintf(fr, sizeof fr, "%s", rel);
			else if (!sibling(rel, i == 1 ? "_ext" : "_clip", fr, sizeof fr)) { ok = false; break; }
			if (!o->check_only) {
				if (wwp) {
					if (gz_gzip(d0, n0, &gzb, &gzn)) { pj_issue(is, PJ_ERROR, "", NAN, "out of memory"); ok = false; break; }
					d0 = gzb;
					n0 = gzn;
				}
				if (!write_rel(r->root, fr, d0, n0)) { pj_issue(is, PJ_ERROR, "", NAN, "cannot write %s/%s", r->root, fr); ok = false; }
				free(gzb);
				gzb = NULL;
			}
			add_file(r, fr, (u8)(EX_CHART + i), d, (int)k, !o->check_only);
		}
		free(cb);
		free(sb);
		if (ok && !o->check_only) {
			/* read back as UGCC plays it */
			SrcChart sc;
			char err[256];
			u_join(path, sizeof path, r->root, rel);
			e = src_chart_read(path, NULL, &sc, err, sizeof err);
			if (e) { pj_issue(is, PJ_ERROR, "", NAN, "UGCC cannot read the chart it wrote (%s): %s", rel, err[0] ? err : e); ok = false; }
			else src_chart_free(&sc);
		}
	}

	/* the stage's own models: model/<their game name>.tumo, beside the game's (the names are never the game's) */
	if (ok && p->nmodels) {
		SbModel* ms = (SbModel*)calloc(p->nmodels, sizeof *ms);
		if (!ms || !sb_build_models(p, ms, is)) ok = false;
		for (k = 0; ms && k < p->nmodels; k++) {
			u32 L;
			/* a picture: its colours, <name>_1 ... (the picture itself is no model) */
			for (L = 0; ok && ms[k].bytes && L < (ms[k].nlayers ? ms[k].nlayers : 1); L++) {
				const SbModel* mm = ms[k].nlayers ? &ms[k].layer[L] : &ms[k];
				if (ms[k].nlayers) snprintf(rel, sizeof rel, "model/%s_%u.tumo", p->models[k].game_name, (unsigned)L + 1);
				else snprintf(rel, sizeof rel, "model/%s.tumo", p->models[k].game_name);
				if (!o->check_only && !write_rel(r->root, rel, mm->bytes, mm->n)) { pj_issue(is, PJ_ERROR, "", NAN, "cannot write %s/%s", r->root, rel); ok = false; }
				else add_file(r, rel, EX_MODEL, -1, -1, !o->check_only);
			}
			sb_model_free(&ms[k]);
		}
		free(ms);
	}

	if (ok && sb_uses_fakes(p)) {
		SbModel fk[SB_FAKE_MODELS];
		if (!sb_fake_models(fk)) ok = false;
		for (k = 0; k < SB_FAKE_MODELS; k++) {
			snprintf(rel, sizeof rel, "model/%s.tumo", sb_fake_names[k]);
			if (ok && fk[k].bytes) {
				if (!o->check_only && !write_rel(r->root, rel, fk[k].bytes, fk[k].n)) { pj_issue(is, PJ_ERROR, "", NAN, "cannot write %s/%s", r->root, rel); ok = false; }
				else add_file(r, rel, EX_MODEL, -1, -1, !o->check_only);
			}
			sb_model_free(&fk[k]);
		}
	}

	/* the models this game has not got, copied in from the author's game (o->models_from) */
	for (k = 0; ok && k < ncopy; k++) {
		size_t mn = 0;
		u8* mb;
		snprintf(rel, sizeof rel, "model/%s.tumo", copy[k]);
		if (!gamedir_find(o->models_from, rel, src, sizeof src) || (mb = u_read_all(src, &mn, 64u << 20)) == NULL) {
			pj_issue(is, PJ_ERROR, "stage.json", NAN, "cannot read the model \"%s\" from the game's files", copy[k]);
			ok = false;
			break;
		}
		if (!o->check_only && !write_rel(r->root, rel, mb, mn)) { pj_issue(is, PJ_ERROR, "", NAN, "cannot write %s/%s", r->root, rel); ok = false; }
		else add_file(r, rel, EX_MODEL, -1, -1, !o->check_only);
		free(mb);
	}
	if (ok && ncopy) pj_issue(is, PJ_NOTE, "stage.json", NAN, "%u models this game has not got copied in from the game data: they are that game's files", (unsigned)ncopy);
	free(copy);
	copy = NULL;

	/* the music: Nintendo Opus (Wai Wai Party), a 44.1 kHz WAV (the arcade) */
	if (ok) {
		if (root_rel(g, s->text[GD_TEXT_MUSIC_PATH], rel, sizeof rel) < 0) { pj_issue(is, PJ_ERROR, "", NAN, "the song's music is not under the game's folders"); ok = false; }
		else {
			if (!o->check_only) {
				u32 ms = 0;
				if (!mkdirs_for(r->root, rel, path, sizeof path)) e = "cannot make its folder";
				else e = wwp ? mw_opus_from(src, path, &ms) : mw_wav_from(src, path, 44100, &ms);
				if (e) { pj_issue(is, PJ_ERROR, "project.json", NAN, "the music: %s", e); ok = false; }
			}
			add_file(r, rel, EX_MUSIC, -1, -1, !o->check_only);
		}
	}

	/* the arcade's hit tracks: one per file the song names, made by the caller from the chart of
	 * its slot (the hardest slot sharing it) */
	if (ok && !wwp)
		for (k = 4; k-- > 0;) {
			const char* hp = s->text[GD_TEXT_HIT_TRACK + k];
			bool dup = false;
			int d;
			if (!s->has_chart[k] || !hp[0] || root_rel(g, hp, rel, sizeof rel) < 0) continue;
			for (i = 0; i < r->n; i++) if (r->v[i].kind == EX_HIT_TRACK && !strcmp(r->v[i].rel, rel)) dup = true;
			if (dup) continue;
			d = pick_diff(p, (int)k);
			for (i = 0; i < k; i++)
				if (s->has_chart[i] && !strcmp(s->text[GD_TEXT_HIT_TRACK + i], hp)) {
					pj_issue(is, PJ_NOTE, "", NAN, "the song's difficulties share one hit track: it is made from the %s chart", pj_diff_names[d]);
					break;
				}
			add_file(r, rel, EX_HIT_TRACK, d, (int)k, false);
		}

	/* the jacket */
	if (ok && o->jacket_rgba && o->jacket_w && o->jacket_h) {
		const char* jp = s->text[GD_TEXT_JACKET_PATH];
		if (!jp[0] || root_rel(g, jp, rel, sizeof rel) < 0) pj_issue(is, PJ_WARN, "", NAN, "\"%s\" has no jacket file to replace", s->text[GD_TEXT_TITLE]);
		else if (wwp) {
			/* the English jacket and the other, whichever the game has */
			char* eng = strstr(rel, "/eng/");
			u32 nv = 0;
			char variants[2][600];
			snprintf(variants[nv++], sizeof variants[0], "%s", rel);
			if (eng) snprintf(variants[nv], sizeof variants[0], "%.*s%s", (int)(eng - rel), rel, eng + 4);
			else {
				const char* base = strrchr(rel, '/');
				if (base) snprintf(variants[nv], sizeof variants[0], "%.*s/eng%s", (int)(base - rel), rel, base);
				else variants[nv][0] = '\0';
			}
			if (variants[nv][0] && gamedir_find(g, variants[nv], path, sizeof path)) nv++;
			for (i = 0; i < nv && ok; i++) {
				u8* img = (u8*)malloc(512 * 512 * 4);
				char name[200];
				const char* b = strrchr(variants[i], '/');
				size_t bn;
				u8* f = NULL;
				size_t fn = 0;
				snprintf(name, sizeof name, "%s", b ? b + 1 : variants[i]);
				bn = strlen(name);
				if (bn > 5 && !strcmp(name + bn - 5, ".bntx")) name[bn - 5] = '\0';
				if (img) {
					mw_image_resize(o->jacket_rgba, o->jacket_w, o->jacket_h, img, 512, 512, true);
					f = mw_bntx_bc7(name, img, 512, 512, &fn);
				}
				if (!f) pj_issue(is, PJ_ERROR, "", NAN, "the jacket could not be made");
				else if (!o->check_only && !write_rel(r->root, variants[i], f, fn)) { pj_issue(is, PJ_ERROR, "", NAN, "cannot write %s/%s", r->root, variants[i]); ok = false; }
				else add_file(r, variants[i], EX_JACKET, -1, -1, !o->check_only);
				free(f);
				free(img);
			}
		} else {
			size_t fn = 0;
			u8* f = arcade_atlas(o->jacket_rgba, o->jacket_w, o->jacket_h, &fn);
			pj_issue(is, PJ_NOTE, "", NAN, "the arcade's jacket file also holds the song's title and artist as pictures: they are left blank");
			if (!f) pj_issue(is, PJ_ERROR, "", NAN, "the jacket could not be made");
			else if (!o->check_only && !write_rel(r->root, rel, f, fn)) { pj_issue(is, PJ_ERROR, "", NAN, "cannot write %s/%s", r->root, rel); ok = false; }
			else add_file(r, rel, EX_JACKET, -1, -1, !o->check_only);
			free(f);
		}
	}

	if (ok && !o->check_only) {
		char text[1600];
		bool jacket = false;
		for (i = 0; i < r->n; i++) if (r->v[i].kind == EX_JACKET) jacket = true;
		snprintf(text, sizeof text, wwp ? k_readme_wwp : k_readme_arcade, s->text[GD_TEXT_TITLE], (unsigned)s->id, jacket ? " and the jacket" : "");
		if (u_join(path, sizeof path, o->out_dir, "UGCC export.txt")) u_write_all(path, text, strlen(text));
	}
	for (i = 0; i < PJ_DIFFS; i++) {
		if (!built[i]) continue;
		dat_chart_free(&charts[i]);
		dat_sidecar_free(&sides[i]);
	}
	return ok && (!is || is->errors == errors0);
}
