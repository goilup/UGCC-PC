/*
 * import_roundtrip.c -- the importer's proof (docs/stage-project.md, "Importing a game's song"):
 * every song of a game folder is imported as a stage project, the project is read back and
 * built, and each chart built is compared with the game's own, section by section.  What the
 * game plays and shows must come back the same: the notes (time, type, AD-LIB, sustain, the
 * slide's direction on screen, fly-in, bounce, colour, effect ids, appear), the rail, the camera keys,
 * the way and fog track, the background, the screen effects, the particles and the scene
 * (every object, its transform, parent and key channels).
 *
 *   import_roundtrip <game folder> [--style 1] [--limit N] [--song <short>] [--keep <dir>] [--projects <dir>]
 *
 * --keep writes the projects to <dir> named <short>-<id>; --projects reads them from <dir>
 * instead of importing (the projects as something else saved them: the stage editor's resave check).
 *
 * Prints the differences by kind (the first few of each) and a summary; exit 1 if any chart
 * does not import, read back or build, or anything the game plays or shows differs.
 */
#include <math.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#include "../include/ugcc_core.h"
#include "../src/datfile.h"
#include "../src/gamedir.h"
#include "../src/gz.h"
#include "../src/importer.h"
#include "../src/project.h"
#include "../src/render_project.h"
#include "../src/stagebuild.h"
#include "../src/ufile.h"

enum { D_NOTES_N, D_NOTE_TIME, D_NOTE_TYPE, D_NOTE_FLAGS, D_NOTE_LOOK, D_NOTE_COLOR, D_NOTE_FX, D_NOTE_APPEAR, D_NOTE_LEN, D_NOTE_DIR,
       D_NOTE_FLY, D_NOTE_BOUNCE, D_NOTE_GUIDE, D_NOTE_MULTI, D_NOTE_FLAG18, D_PARTNER, D_RAIL, D_CAMERA, D_WAY, D_FOG, D_TINT, D_BACK, D_GRID, D_FX, D_PART,
       D_SCENE_N, D_SCENE_OBJ, D_SCENE_KEYS, D_PARENT, D_TAG3, D_TEMPO, D_S0T, D_ENDS, D_TIMING,
       G_LOAD, G_INFO, G_TIME, G_TYPE, G_DIR, G_POS, G_SHOW, G_FX, G_COLOR, G_FLY, G_BOUNCE, G_GUIDE, G_DUAL, D_N };
static const char* k_names[D_N] = { "note count", "note time", "note type", "AD-LIB flags", "note effect ids", "note colour", "effect tint",
	"appear", "sustain", "slide direction (> 0.5 degrees)", "fly-in", "bounce (BOUND)", "guide line", "multi", "flag 18", "dual slide partner", "rail", "camera keys", "way track",
	"fog track", "rider tint", "background", "3x3 background", "screen effects", "particles", "scene object count", "scene object", "scene keys",
	"parents", "tag-3 bytes", "tempo records", "section 0 way / fog", "song / rail / course ends", "timing lists",
	"game: does not load", "game: chart info", "game: note time / end", "game: note type / flags", "game: slide direction (> 0.05 degrees)",
	"game: note position", "game: on screen from / to", "game: hit effect", "game: note colours", "game: fly-in path", "game: bounce",
	"game: guide line", "game: dual slide partner" };
static long diffs[D_N];
/* the biggest scenes of the game's own charts (what the build's stage limits are measured against) */
static u32 big_models, big_objects, big_keys;
static char big_models_at[64], big_objects_at[64], big_keys_at[64];

static void measure(const DatChart* c, const char* song, const char* diff)
{
	u32 i, k, keys = 0;
	for (i = 0; i < c->s9.nobj; i++) {
		keys += c->s9.obj[i].nvis + c->s9.obj[i].ncol;
		for (k = 0; k < 3; k++) keys += c->s9.obj[i].nvec[k];
	}
	if (c->s9.nA > big_models) { big_models = c->s9.nA; snprintf(big_models_at, sizeof big_models_at, "%s %s", song, diff); }
	if (c->s9.nobj > big_objects) { big_objects = c->s9.nobj; snprintf(big_objects_at, sizeof big_objects_at, "%s %s", song, diff); }
	if (keys > big_keys) { big_keys = keys; snprintf(big_keys_at, sizeof big_keys_at, "%s %s", song, diff); }
}
static int shown[D_N];
static const char* cur = "";

static void bad(int k, const char* fmt, double a, double b)
{
	diffs[k]++;
	if (shown[k]++ < 4) { printf("  %-14s %-34s ", cur, k_names[k]); printf(fmt, a, b); printf("\n"); }
}

static u8* load(const char* path, size_t* n)
{
	u8 *raw = u_read_all(path, n, 96u << 20), *out = NULL;
	size_t on = 0;
	if (!raw) return NULL;
	if (!gz_is_gzip(raw, *n)) return raw;
	if (gz_gunzip(raw, *n, &out, &on, 96u << 20)) { free(raw); return NULL; }
	free(raw);
	*n = on;
	return out;
}

static bool read_chart(const char* path, DatChart* c, DatSidecar* s)
{
	size_t n = 0, l = strlen(path);
	u8* b = load(path, &n);
	char side[1400];
	bool ok;
	memset(s, 0, sizeof *s);
	if (!b) return false;
	ok = dat_chart_read(b, n, c, NULL, 0) == NULL;
	free(b);
	if (!ok) return false;
	snprintf(side, sizeof side, "%s", path);
	if (l > 7 && !strcmp(path + l - 7, ".dat.gz")) strcpy(side + l - 7, "_ext.dat.gz");
	else if (l > 4) strcpy(side + l - 4, "_ext.dat");
	if ((b = load(side, &n)) != NULL) { if (dat_sidecar_read(b, n, s)) memset(s, 0, sizeof *s); free(b); }
	return true;
}

static const DatLane* lane_of(const DatSidecar* s)
{
	u32 i;
	for (i = 0; s && i < s->n; i++) if (s->b[i].tag == 2 && s->b[i].parsed) return &s->b[i].lane;
	return NULL;
}

static const u8* tag3_of(const DatSidecar* s, u32* n)
{
	u32 i;
	for (i = 0; i < s->n; i++) if (s->b[i].tag == 3 && s->b[i].parsed) { *n = s->b[i].n3; return s->b[i].b3; }
	*n = 0;
	return NULL;
}

/* the same value (a NaN as any NaN, -0 apart from 0) */
static bool fsame(float a, float b) { return isnan(a) ? isnan(b) : (a == b && signbit(a) == signbit(b)); }
static bool fsame_n(const float* a, const float* b, u32 n) { u32 i; for (i = 0; i < n; i++) if (!fsame(a[i], b[i])) return false; return true; }

static float wrap180(float a) { while (a > 180.0f) a -= 360.0f; while (a <= -180.0f) a += 360.0f; return a; }

static void name_of(const DatS9* s9, u32 id, char* out, size_t n)
{
	if (id < s9->nA) snprintf(out, n, "%.*s", (int)s9->A[id].n, (const char*)s9->A[id].b);
	else out[0] = '\0';
}

static void compare(const DatChart* a, const DatSidecar* as, const DatChart* b, const DatSidecar* bs)
{
	u32 i, k, n;
	RenderCamKey *ra = calloc(a->n4 + 1, sizeof *ra), *rb = calloc(b->n4 + 1, sizeof *rb);
	WchRail *wa = calloc(a->n2 + 1, sizeof *wa), *wb = calloc(b->n2 + 1, sizeof *wb);
	const DatLane *la = lane_of(as), *lb = lane_of(bs);
	sb_render_keys(a->s4, a->n4, ra); sb_render_keys(b->s4, b->n4, rb);
	sb_wch_rail(a->s2, a->n2, wa); sb_wch_rail(b->s2, b->n2, wb);

	/* the notes */
	if (a->nnotes != b->nnotes) bad(D_NOTES_N, "%g -> %g", a->nnotes, b->nnotes);
	n = a->nnotes < b->nnotes ? a->nnotes : b->nnotes;
	for (i = 0; i < n; i++) {
		const DatNote *x = &a->notes[i], *y = &b->notes[i];
		bool slide = x->type == 2 || x->type == 10;
		if (x->time_ms != y->time_ms) { bad(D_NOTE_TIME, "%g ms -> %g ms", x->time_ms, y->time_ms); continue; }
		/* (an AD-LIB of type 0 comes back a HIT: the games play every AD-LIB as one, src_chart.c's rewrite 1) */
		if (x->type != y->type && !(x->flags && x->type == 0 && y->type == 1)) bad(D_NOTE_TYPE, "%g -> %g", x->type, y->type);
		if (x->flag_18 != y->flag_18) bad(D_NOTE_FLAG18, "%g -> %g", x->flag_18, y->flag_18);
		if (x->flags != y->flags) bad(D_NOTE_FLAGS, "%g -> %g", x->flags, y->flags);
		if (memcmp(x->s, y->s, sizeof x->s)) bad(D_NOTE_LOOK, "s[0] %g -> %g", x->s[0], y->s[0]);
		if (x->color != y->color) bad(D_NOTE_COLOR, "%08.0f -> %08.0f", x->color, y->color);
		if (x->color2 != y->color2) bad(D_NOTE_FX, "%08.0f -> %08.0f", x->color2, y->color2);
		if (x->fD != y->fD) bad(D_NOTE_APPEAR, "%g -> %g", x->fD, y->fD);
		if ((x->type == 3 || x->type == 4 || x->type == 5 || x->type == 10 || x->type == 15) && x->length != y->length) bad(D_NOTE_LEN, "%g -> %g", x->length, y->length);
		if (slide) {
			float ta = render_project_arrow_theta(ra, a->n4, wa, a->n2, &(WchNote){ .time_ms = x->time_ms, .type = 2, .fA = x->fA > 0.0f ? x->fA : 1.0f, .fB_deg = x->fB, .fC_deg = x->fC });
			float tb = render_project_arrow_theta(rb, b->n4, wb, b->n2, &(WchNote){ .time_ms = y->time_ms, .type = 2, .fA = y->fA > 0.0f ? y->fA : 1.0f, .fB_deg = y->fB, .fC_deg = y->fC });
			if (fabsf(wrap180(ta - tb)) > 0.5f) bad(D_NOTE_DIR, "%g -> %g degrees", ta, tb);
		}
		if (x->flag_25 != y->flag_25 || (x->flag_25 && (x->fE != y->fE || x->fF != y->fF || x->fA != y->fA || (!slide && (x->fB != y->fB || x->fC != y->fC)))))
			bad(D_NOTE_FLY, "fA %g -> %g", x->fA, y->fA);
		/* the bounce (small, g43: game.decrypted.exe 0x5e8f40), kept to the bit */
		if (x->small != y->small || memcmp(&x->g43, &y->g43, sizeof x->g43)) bad(D_NOTE_BOUNCE, "small %g -> %g", (double)x->small, (double)y->small);
		if (x->flag_26 != y->flag_26) bad(D_NOTE_GUIDE, "%g -> %g", x->flag_26, y->flag_26);
		if (x->type == 6 && (x->g47 != y->g47 || x->g4b != y->g4b || x->g4f != y->g4f)) bad(D_NOTE_MULTI, "hits %g -> %g", x->g47, y->g47);
	}
	/* the DUAL SLIDE partners: each of the game's at a time the build has one too, pointing the same way on screen */
	if (la) {
		for (i = 0; i < la->nnotes; i++) {
			const DatNote* x = &la->notes[i];
			const DatNote* y = NULL;
			for (k = 0; lb && k < lb->nnotes; k++) if (lb->notes[k].time_ms == x->time_ms) { y = &lb->notes[k]; break; }
			if (!y) {
				/* a partner the game has without a slide at its time is not a DUAL SLIDE: the importer leaves it out */
				bool slide_there = false;
				for (k = 0; k < a->nnotes; k++) if (a->notes[k].time_ms == x->time_ms && a->notes[k].type == 2) slide_there = true;
				if (slide_there) bad(D_PARTNER, "missing at %g ms (%g)", x->time_ms, 0);
				continue;
			}
			{
				float ta = render_project_arrow_theta(ra, a->n4, wa, a->n2, &(WchNote){ .time_ms = x->time_ms, .type = 2, .fA = x->fA > 0.0f ? x->fA : 1.0f, .fB_deg = x->fB, .fC_deg = x->fC });
				float tb = render_project_arrow_theta(rb, b->n4, wb, b->n2, &(WchNote){ .time_ms = y->time_ms, .type = 2, .fA = y->fA > 0.0f ? y->fA : 1.0f, .fB_deg = y->fB, .fC_deg = y->fC });
				if (fabsf(wrap180(ta - tb)) > 0.5f) bad(D_PARTNER, "%g -> %g degrees", ta, tb);
				/* and its own values, every one the game reads */
				/* (the fly-in's times only on a fly-in, as for the notes: nothing else reads them) */
				if (memcmp(x->s, y->s, sizeof x->s) || x->flag_18 != y->flag_18 || x->flag_25 != y->flag_25 || x->flag_26 != y->flag_26 || x->fD != y->fD ||
				    (x->flag_25 && (x->fE != y->fE || x->fF != y->fF)) || ((x->type == 3 || x->type == 4 || x->type == 5 || x->type == 10 || x->type == 15) && x->length != y->length) ||
				    x->color != y->color || x->color2 != y->color2 || x->small != y->small ||
				    x->g43 != y->g43 || x->fA != y->fA || x->type != y->type || x->flags != y->flags)
				{
					bad(D_PARTNER, "values at %g ms (colour %08.0f)", x->time_ms, y->color);
					if (shown[D_PARTNER] <= 4)
						printf("      s %d flag_18 %d/%d fly %d/%d guide %d/%d fD %g/%g fE %g/%g fF %g/%g len %g/%g col %08x/%08x col2 %08x/%08x small %u/%u g43 %g/%g fA %g/%g type %d/%d flags %d/%d\n",
						       memcmp(x->s, y->s, sizeof x->s) != 0, x->flag_18, y->flag_18, x->flag_25, y->flag_25, x->flag_26, y->flag_26, x->fD, y->fD,
						       x->fE, y->fE, x->fF, y->fF, x->length, y->length, x->color, y->color, x->color2, y->color2, x->small, y->small, x->g43, y->g43,
						       x->fA, y->fA, x->type, y->type, x->flags, y->flags);
				}
			}
		}
	}

	/* the rail and the camera */
	if (a->n2 != b->n2) bad(D_RAIL, "%g -> %g points", a->n2, b->n2);
	else for (i = 0; i < a->n2; i++) if (memcmp(&a->s2[i], &b->s2[i], sizeof a->s2[i])) { bad(D_RAIL, "point %g (%g ms)", i, a->s2[i].time); break; }
	if (a->n4 != b->n4) bad(D_CAMERA, "%g -> %g keys", a->n4, b->n4);
	else for (i = 0; i < a->n4; i++) {
		const DatCamKey *x = &a->s4[i], *y = &b->s4[i];
		if (x->time_ms != y->time_ms || x->place != y->place || x->interp != y->interp || !fsame(x->dist, y->dist) || !fsame(x->yaw, y->yaw) || !fsame(x->elev, y->elev) ||
		    !fsame_n(x->off, y->off, 3) || x->persp != y->persp || !fsame_n(x->e, y->e, 7)) { bad(D_CAMERA, "key %g at %g ms", i, x->time_ms); break; }
	}

	/* section 0's way and fog, the tempo, the timing lists */
	if (a->s0.has_t && (a->s0.t0 != b->s0.t0 || a->s0.t1 != b->s0.t1 || a->s0.t2 != b->s0.t2 || a->s0.t3 != b->s0.t3 || a->s0.t4 != b->s0.t4 ||
	                    a->s0.t5 != b->s0.t5 || a->s0.t6 != b->s0.t6)) bad(D_S0T, "t1 %g -> %g", a->s0.t1, b->s0.t1);
	/* the song's, the rail's and the course's ends (to the millisecond; the song's, which goes through the project's tempo
	 * map in beats, within one: the play ends 1.5 s after it) */
	if (labs(lroundf(a->s0.p0 * 1000.0f) - lroundf(b->s0.p0 * 1000.0f)) > 1 || labs(lroundf(a->s0.p1 * 1000.0f) - lroundf(b->s0.p1 * 1000.0f)) > 1 ||
	    lroundf(a->s0.p2 * 1000.0f) != lroundf(b->s0.p2 * 1000.0f))
		bad(D_ENDS, "course %g s -> %g s", a->s0.p2, b->s0.p2);
	/* the tempo: the same BPM in force at every record's time of either (a record repeating the tempo is no change) */
	{
		const DatS0 *x = &a->s0, *y = &b->s0;
		u32 j;
		for (j = 0; j < x->bpm_n + y->bpm_n; j++) {
			u32 t = j < x->bpm_n ? x->bpm[j].time_ms : y->bpm[j - x->bpm_n].time_ms, ba = 0, bb = 0;
			for (i = 0; i < x->bpm_n; i++) if (x->bpm[i].time_ms <= t || !i) ba = x->bpm[i].bpm;
			for (i = 0; i < y->bpm_n; i++) if (y->bpm[i].time_ms <= t || !i) bb = y->bpm[i].bpm;
			if (ba != bb) {
				bad(D_TEMPO, "at %g ms: %g BPM", t, ba);
				if (shown[D_TEMPO] <= 4) {
					printf("      the game's:");
					for (i = 0; i < x->bpm_n && i < 8; i++) printf(" %u:%u", x->bpm[i].time_ms, x->bpm[i].bpm);
					printf("\n      built:     ");
					for (i = 0; i < y->bpm_n && i < 8; i++) printf(" %u:%u", y->bpm[i].time_ms, y->bpm[i].bpm);
					printf("\n");
				}
				break;
			}
		}
	}
	for (k = 0; k < 4 && k < a->s0.nlists; k++) {
		const DatTimingList *x = &a->s0.lists[k], *y = &b->s0.lists[k];
		if (x->n != y->n) { bad(D_TIMING, "list %g: %g entries", k, x->n); break; }
		for (i = 0; i < x->n; i++) if (x->e[i].time != y->e[i].time || x->e[i].kind != y->e[i].kind || x->e[i].value != y->e[i].value) { bad(D_TIMING, "list %g entry %g", k, i); break; }
	}

	/* section 1 and its blocks: the way's lookahead, the rider's tint, the fog */
	if (a->n1 != b->n1) bad(D_WAY, "%g -> %g records", a->n1, b->n1);
	else {
		bool ab = a->ext.present && a->ext.blocks;
		for (i = 0; i < a->n1; i++) {
			if (a->s1[i].time != b->s1[i].time || a->s1[i].value != b->s1[i].value) { bad(D_WAY, "record %g at %g ms", i, a->s1[i].time); break; }
			if (ab && i < a->ext.n0 && i < b->ext.n0 && (a->ext.x0[i].x != b->ext.x0[i].x || a->ext.x0[i].b != b->ext.x0[i].b)) bad(D_TINT, "record %g at %g ms", i, a->s1[i].time);
			if (ab && i < a->ext.n3 && i < b->ext.n3) {
				const DatX3 *x = &a->ext.x3[i], *y = &b->ext.x3[i];
				if (x->b != y->b || x->x != y->x || x->y != y->y || x->c != y->c) bad(D_FOG, "record %g at %g ms", i, a->s1[i].time);
			}
		}
	}

	/* the background, screen effects, particles */
	if (a->n8 != b->n8 && a->n8) bad(D_BACK, "%g -> %g keys", a->n8, b->n8);
	else for (i = 0; i < a->n8; i++) {
		const DatS8 *x = &a->s8[i], *y = &b->s8[i];
		if (x->time != y->time || memcmp(x->c, y->c, sizeof x->c) || (x->lerp != 0) != (y->lerp != 0) || (x->pulse != 0) != (y->pulse != 0)) { bad(D_BACK, "key %g at %g ms", i, x->time); break; }
		if (a->ext.blocks && i < a->ext.n1 && i < b->ext.n1 && memcmp(&a->ext.x1[i], &b->ext.x1[i], sizeof a->ext.x1[i]) &&
		    (a->ext.x1[i].b != b->ext.x1[i].b || memcmp(a->ext.x1[i].c, b->ext.x1[i].c, sizeof a->ext.x1[i].c))) bad(D_GRID, "key %g at %g ms", i, x->time);
	}
	if (a->n6 != b->n6) bad(D_FX, "%g -> %g", a->n6, b->n6);
	else for (i = 0; i < a->n6; i++) if (memcmp(&a->s6[i], &b->s6[i], sizeof a->s6[i])) { bad(D_FX, "record %g at %g ms", i, a->s6[i].time); break; }
	if (a->n5 != b->n5) bad(D_PART, "%g -> %g", a->n5, b->n5);
	else for (i = 0; i < a->n5; i++) {
		const DatS5 *x = &a->s5[i], *y = &b->s5[i];
		if (x->time != y->time || x->a != y->a || x->mode != y->mode || x->res != y->res || x->rgba != y->rgba || memcmp(x->f, y->f, sizeof x->f) || x->d != y->d) { bad(D_PART, "record %g at %g ms", i, x->time); break; }
	}

	/* the scene */
	if (a->s9.nobj != b->s9.nobj) bad(D_SCENE_N, "%g -> %g", a->s9.nobj, b->s9.nobj);
	else {
		u32 na = 0, nb = 0;
		const u8 *ta = tag3_of(as, &na), *tb = tag3_of(bs, &nb);
		for (i = 0; i < a->s9.nobj; i++) {
			const DatObject *x = &a->s9.obj[i], *y = &b->s9.obj[i];
			char mx[300], my[300];
			int c;
			name_of(&a->s9, x->idA, mx, sizeof mx);
			name_of(&b->s9, y->idA, my, sizeof my);
			if (strcmp(mx, my) || x->idB != y->idB || x->wire != y->wire || x->pulse != y->pulse || x->nofade != y->nofade || !fsame_n(x->f, y->f, 16)) {
				bad(D_SCENE_OBJ, "object %g (of %g)", i, a->s9.nobj);
				continue;
			}
			if (x->nvis != y->nvis || x->ncol != y->ncol || (x->nvis && memcmp(x->vis, y->vis, x->nvis * sizeof *x->vis)) || (x->ncol && memcmp(x->col, y->col, x->ncol * sizeof *x->col)))
				bad(D_SCENE_KEYS, "object %g: vis / colour keys %g", i, x->nvis);
			for (c = 0; c < 3; c++)
				if (x->nvec[c] != y->nvec[c] || (x->nvec[c] && memcmp(x->vec[c], y->vec[c], x->nvec[c] * sizeof *x->vec[c]))) { bad(D_SCENE_KEYS, "object %g: channel %g", i, c + 1); break; }
			if (a->ext.blocks && i < a->ext.n2 && (i >= b->ext.n2 || a->ext.x2[i] != b->ext.x2[i])) bad(D_PARENT, "object %g: %g", i, a->ext.x2[i]);
			if (ta && i < na && (!tb || i >= nb || ta[i] != tb[i])) bad(D_TAG3, "object %g: %g", i, ta[i]);
		}
	}
	free(ra); free(rb); free(wa); free(wb);
}

/* ---- what the game reads: both charts through the game's own loader (ugcc_chart_load, src_chart.c's rewrites
 * and all), every note's and partner's fields as the play and the draw use them, the slide directions with a
 * play bound (the judge's own angle) ---- */

static const char* g_tmp;
static const char* g_path = "";

static bool vsame(const float* a, const float* b, float tol) { int k; for (k = 0; k < 3; k++) if (!(fabsf(a[k] - b[k]) <= tol)) return false; return true; }

static UgccNote* game_notes(UgccChart* c, int diff, bool duals, int32_t* n)
{
	UgccChartInfo ci;
	UgccNote* v;
	ugcc_chart_info(c, &ci);
	*n = duals ? ci.dual_count : ci.note_count;
	v = (UgccNote*)calloc((size_t)*n + 1, sizeof *v);
	if (!v) { *n = 0; return NULL; }
	ugcc_play_begin(c, diff, 1);                                   /* (theta_deg is filled while a play is bound) */
	*n = duals ? ugcc_chart_duals(c, 0, *n, v) : ugcc_chart_notes(c, 0, *n, v);
	ugcc_play_end();
	return v;
}

static void game_note(const UgccNote* x, const UgccNote* y, bool partner)
{
	bool slide = x->type == UGCC_NOTE_SLIDE || x->type == UGCC_NOTE_SLIDE_HOLD;
	if (x->time_ms != y->time_ms || x->end_ms != y->end_ms) { bad(partner ? G_DUAL : G_TIME, "%g ms -> end %g ms", x->time_ms, y->end_ms); return; }
	if (x->type != y->type || x->flags != y->flags) bad(partner ? G_DUAL : G_TYPE, "%g -> %g", x->type, y->type);
	if (slide && !(fabsf(wrap180(x->theta_deg - y->theta_deg)) <= 0.05f)) {
		bad(partner ? G_DUAL : G_DIR, "%g -> %g degrees", x->theta_deg, y->theta_deg);
		if (shown[partner ? G_DUAL : G_DIR] <= 4) printf("      at %d ms, type %d, flags %d\n", x->time_ms, x->type, x->flags);
	}
	if (!fsame_n(x->pos, y->pos, 3)) bad(G_POS, "at %g ms (x %g)", x->time_ms, y->pos[0]);
	if (x->appear_ms != y->appear_ms || x->vanish_ms != y->vanish_ms) {
		bad(G_SHOW, "from %g -> %g ms", x->appear_ms, y->appear_ms);
		if (shown[G_SHOW] <= 4) printf("      at %d ms, type %d: to %d -> %d ms (%s)\n", x->time_ms, x->type, x->vanish_ms, y->vanish_ms, g_path);
	}
	if (x->fx_list != y->fx_list || x->fx_clip != y->fx_clip || x->fx_dir != y->fx_dir || x->spark_list != y->spark_list || x->spark_clip != y->spark_clip)
		bad(G_FX, "list %g -> %g", x->fx_list, y->fx_list);
	if (x->rgba != y->rgba || x->fx_rgba != y->fx_rgba) bad(partner ? G_DUAL : G_COLOR, "%08.0f -> %08.0f", x->rgba, y->rgba);
	if (!vsame(x->fly, y->fly, 1e-3f) || x->fly_from_ms != y->fly_from_ms || x->fly_to_ms != y->fly_to_ms) {
		bad(G_FLY, "at %g ms: fly x %g", x->time_ms, y->fly[0]);
		if (shown[G_FLY] <= 4) printf("      type %d: fly (%g %g %g) -> (%g %g %g), %d..%d -> %d..%d ms\n", x->type, x->fly[0], x->fly[1], x->fly[2],
		                              y->fly[0], y->fly[1], y->fly[2], x->fly_from_ms, x->fly_to_ms, y->fly_from_ms, y->fly_to_ms);
	}
	if (!fsame(x->bounce_a, y->bounce_a) || !fsame(x->bounce_ph, y->bounce_ph)) bad(G_BOUNCE, "at %g ms: %g", x->time_ms, y->bounce_a);
	if (x->guide != y->guide || (x->guide && (!vsame(x->arrow, y->arrow, 1e-3f) || !fsame(x->guide_reach, y->guide_reach))))
		bad(G_GUIDE, "at %g ms: arrow x %g", x->time_ms, y->arrow[0]);
}

static void compare_game(const char* orig_path, int diff, const DatChart* built, const DatSidecar* bs)
{
	char path[1400], ext[1400];
	size_t n = 0, m = 0;
	u8 *d = dat_chart_write(built, &n), *e = bs->n ? dat_sidecar_write(bs, &m) : NULL;
	UgccChart *a = NULL, *b = NULL;
	UgccChartInfo ia, ib;
	int32_t na = 0, nb = 0, k;
	UgccNote *va = NULL, *vb = NULL;
	int dual;
	g_path = orig_path;
	u_join(path, sizeof path, g_tmp, "rt_game.dat");
	u_join(ext, sizeof ext, g_tmp, "rt_game_ext.dat");
	u_remove(ext);
	if (!d || !u_write_all(path, d, n) || (e && !u_write_all(ext, e, m))) { bad(G_LOAD, "the build could not be written (%g, %g)", 0, 0); goto done; }
	a = ugcc_chart_load(orig_path);
	b = ugcc_chart_load(path);
	if (!a || !b) { bad(G_LOAD, "original %g, built %g", (double)(a != NULL), (double)(b != NULL)); goto done; }
	ugcc_chart_info(a, &ia);
	ugcc_chart_info(b, &ib);
	if (ia.note_count != ib.note_count || ia.dual_count != ib.dual_count || ia.rail_count != ib.rail_count || ia.last_note_ms != ib.last_note_ms ||
	    ia.rail_end_ms != ib.rail_end_ms || abs(ia.end_ms - ib.end_ms) > 1 || ia.max_chain_ref != ib.max_chain_ref)
	{
		bad(G_INFO, "notes %g -> %g", ia.note_count, ib.note_count);
		if (shown[G_INFO] <= 4) printf("      duals %d -> %d, rail %d -> %d, last note %d -> %d, rail end %d -> %d, end %d -> %d, max chain %d -> %d\n",
		                              ia.dual_count, ib.dual_count, ia.rail_count, ib.rail_count, ia.last_note_ms, ib.last_note_ms, ia.rail_end_ms, ib.rail_end_ms,
		                              ia.end_ms, ib.end_ms, ia.max_chain_ref, ib.max_chain_ref);
	}
	for (dual = 0; dual < 2; dual++) {
		va = game_notes(a, diff, dual != 0, &na);
		vb = game_notes(b, diff, dual != 0, &nb);
		if (na != nb) bad(dual ? G_DUAL : G_INFO, "%g -> %g", na, nb);
		for (k = 0; k < na && k < nb; k++) {
			game_note(&va[k], &vb[k], dual != 0);
			if (!dual && (va[k].dual < 0) != (vb[k].dual < 0)) bad(G_DUAL, "at %g ms: %g", va[k].time_ms, vb[k].dual);
		}
		free(va); free(vb);
		va = vb = NULL;
	}
done:
	if (a) ugcc_chart_free(a);
	if (b) ugcc_chart_free(b);
	free(d);
	free(e);
}

int main(int argc, char** argv)
{
	GameDir g;
	const char *e, *only = NULL, *keep = NULL, *projects = NULL;
	int style = 0, limit = 0, a;
	u32 i, songs = 0, charts = 0, failed = 0, warned = 0;
	char tmp[1400];
	if (argc < 2) { fprintf(stderr, "usage: import_roundtrip <game folder> [--style 1] [--limit N] [--song <short>] [--keep <dir>] [--projects <dir>]\n"); return 2; }
	for (a = 2; a + 1 < argc; a += 2) {
		if (!strcmp(argv[a], "--style")) style = atoi(argv[a + 1]);
		else if (!strcmp(argv[a], "--limit")) limit = atoi(argv[a + 1]);
		else if (!strcmp(argv[a], "--song")) only = argv[a + 1];
		else if (!strcmp(argv[a], "--keep")) keep = argv[a + 1];
		else if (!strcmp(argv[a], "--projects")) projects = argv[a + 1];
	}
	if ((e = gamedir_open(argv[1], &g)) != NULL) { printf("%s: %s\n", argv[1], e); return 1; }
	snprintf(tmp, sizeof tmp, "%s", keep ? keep : "build/import_rt");
	u_mkdirs(tmp);
	g_tmp = tmp;
	printf("%s: %u songs, style %d\n", argv[1], g.count, style);
	for (i = 0; i < g.count; i++) {
		const GdSong* s = &g.songs[i];
		ImOptions o = { style, "rt", true };
		PjIssues is = { 0 };
		Project p;
		char made[1400], kept[300];
		int d;
		if (s->text[GD_TEXT_CUSTOM_DIR][0]) continue;
		if (only && strcmp(only, s->text[GD_TEXT_SHORT])) continue;
		for (d = 0; d < 4 && !s->has_chart[style * 4 + d]; d++) {}
		if (d == 4) continue;
		if (limit && (int)songs >= limit) break;
		songs++;
		cur = s->text[GD_TEXT_SHORT];
		snprintf(kept, sizeof kept, "%s-%u", s->text[GD_TEXT_SHORT], (unsigned)s->id);     /* (two songs can share a short name) */
		if (keep) o.name = kept;
		if (projects) {
			if (!u_join(made, sizeof made, projects, kept) || strlen(made) + 20 > sizeof made) { failed++; continue; }
			strcat(made, style ? " (Active).ugcproj" : ".ugcproj");
		} else if (!im_import(&g, i, &o, tmp, made, sizeof made, &is)) {
			u32 j;
			printf("  %-14s IMPORT FAILED\n", cur);
			for (j = 0; j < is.n && j < 6; j++) printf("      %s: %s\n", is.v[j].file, is.v[j].text);
			failed++;
			pj_issues_free(&is);
			continue;
		}
		pj_issues_free(&is);
		memset(&is, 0, sizeof is);
		if (!pj_load(made, &p, &is) || is.errors) {
			u32 j;
			printf("  %-14s DOES NOT READ BACK (%u errors)\n", cur, is.errors);
			for (j = 0, a = 0; j < is.n && a < 6; j++) if (is.v[j].severity == PJ_ERROR) { printf("      %s %g: %s\n", is.v[j].file, is.v[j].beat, is.v[j].text); a++; }
			failed++;
			pj_free(&p);
			pj_issues_free(&is);
			continue;
		}
		if (is.warnings) {
			u32 j;
			warned++;
			for (j = 0, a = 0; j < is.n && a < 2; j++) if (is.v[j].severity == PJ_WARN) { printf("  %-14s warning: %s %g: %s\n", cur, is.v[j].file, is.v[j].beat, is.v[j].text); a++; }
		}
		for (d = 0; d < 4; d++) {
			DatChart orig, built;
			DatSidecar os, bs;
			Project own;
			const Project* q = &p;
			bool own_loaded = false;
			PjIssues bi = { 0 };
			if (!s->has_chart[style * 4 + d]) continue;
			if (!read_chart(s->text[GD_TEXT_CHART_PATH + style * 4 + d], &orig, &os)) continue;
			measure(&orig, cur, pj_diff_names[d]);
			if (p.own_stage[d]) { own_loaded = pj_load_diff(made, d, &own, &bi); if (own_loaded) q = &own; }
			charts++;
			if (!sb_build_chart(q, d, 0, NAN, &built, &bs, &bi)) {
				u32 j;
				printf("  %-14s %s DOES NOT BUILD\n", cur, pj_diff_names[d]);
				for (j = 0, a = 0; j < bi.n && a < 4; j++) if (bi.v[j].severity == PJ_ERROR) { printf("      %s %g: %s\n", bi.v[j].file, bi.v[j].beat, bi.v[j].text); a++; }
				failed++;
			} else {
				compare(&orig, &os, &built, &bs);
				compare_game(s->text[GD_TEXT_CHART_PATH + style * 4 + d], d, &built, &bs);
			}
			dat_chart_free(&built);
			dat_sidecar_free(&bs);
			dat_chart_free(&orig);
			dat_sidecar_free(&os);
			if (own_loaded) pj_free(&own);
			pj_issues_free(&bi);
		}
		pj_free(&p);
		pj_issues_free(&is);
	}
	printf("%u songs, %u charts: %u did not import, read back or build; %u read back with warnings\n", songs, charts, failed, warned);
	printf("  the biggest scenes: %u models (%s), %u objects (%s), %u keys (%s)\n", big_models, big_models_at, big_objects, big_objects_at, big_keys, big_keys_at);
	{
		long total = 0;
		for (a = 0; a < D_N; a++) if (diffs[a]) { printf("  %-34s %ld\n", k_names[a], diffs[a]); total += diffs[a]; }
		if (!total) printf("  everything the game plays and shows came back the same\n");
		gamedir_close(&g);
		return failed || total ? 1 : 0;
	}
}
