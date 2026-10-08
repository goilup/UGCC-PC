/*
 * importer.c -- implements importer.h: a game's song made into a stage project.
 * The inverse of stagebuild.c, section by section.
 */
#include <math.h>
#include <stdarg.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#include "importer.h"
#include "datfile.h"
#include "gz.h"
#include "render_project.h"
#include "stagebuild.h"
#include "ufile.h"

#define IM_MAX_FILE (96u << 20)

/* ---- text ------------------------------------------------------------------------------------------ */

typedef struct { char* b; size_t n, cap; bool oom; } Buf;

static void bput(Buf* t, const char* fmt, ...)
{
	va_list ap;
	int need;
	if (t->oom) return;
	va_start(ap, fmt);
	need = vsnprintf(NULL, 0, fmt, ap);
	va_end(ap);
	if (need < 0) return;
	if (t->n + (size_t)need + 1 > t->cap) {
		size_t cap = t->cap ? t->cap : 4096;
		char* nb;
		while (t->n + (size_t)need + 1 > cap) cap *= 2;
		nb = (char*)realloc(t->b, cap);
		if (!nb) { t->oom = true; return; }
		t->b = nb;
		t->cap = cap;
	}
	va_start(ap, fmt);
	vsnprintf(t->b + t->n, t->cap - t->n, fmt, ap);
	va_end(ap);
	t->n += (size_t)need;
}

/* a float as it is (float32 comes back exactly from 9 digits; -0 stays -0); one JSON has no number for
 * (NaN, an infinity: a few shipped charts have them) as "f32:<its bits>", which the project reader takes */
static void fnum(Buf* t, double v)
{
	char s[40];
	if (!isfinite(v)) {
		float f = (float)v;
		u32 bits;
		memcpy(&bits, &f, 4);
		bput(t, "\"f32:%08x\"", bits);
		return;
	}
	snprintf(s, sizeof s, "%.9g", v);
	bput(t, "%s", s);
}

/* not +0: a value, or a -0 to keep */
static bool nz(float f) { u32 b; memcpy(&b, &f, 4); return b != 0; }

/* a beat: on a 1/96 grid when it is (within float noise), else enough digits to give the same millisecond back */
static double bnum_value(double b)
{
	char s[40];
	double r = floor(b * 96.0 + 0.5) / 96.0;
	if (fabs(b - r) < 1e-7) b = r;
	if (b == 0.0) b = 0.0;
	snprintf(s, sizeof s, "%.12g", b);
	return strtod(s, NULL);                                   /* (the number as the project's reader gets it back) */
}

static void bnum(Buf* t, double b)
{
	bput(t, "%.12g", bnum_value(b));
}

static void hex(Buf* t, u32 c) { bput(t, "\"#%08x\"", c); }

static void vec3(Buf* t, const float* v)
{
	bput(t, "[");
	fnum(t, v[0]); bput(t, ", ");
	fnum(t, v[1]); bput(t, ", ");
	fnum(t, v[2]); bput(t, "]");
}

/* a JSON string's content: quotes, backslashes and control characters escaped */
static void jstr(Buf* t, const char* s)
{
	bput(t, "\"");
	for (; *s; s++) {
		unsigned char c = (unsigned char)*s;
		if (c == '"' || c == '\\') bput(t, "\\%c", c);
		else if (c < 0x20) bput(t, "\\u%04x", c);
		else bput(t, "%c", c);
	}
	bput(t, "\"");
}

/* ---- the game's files --------------------------------------------------------------------------- */

static u8* load(const char* path, size_t* n)
{
	u8 *raw = u_read_all(path, n, IM_MAX_FILE), *out = NULL;
	size_t on = 0;
	if (!raw) return NULL;
	if (!gz_is_gzip(raw, *n)) return raw;
	if (gz_gunzip(raw, *n, &out, &on, IM_MAX_FILE)) { free(raw); return NULL; }
	free(raw);
	*n = on;
	return out;
}

/* the chart and its _ext sidecar (stem_ext.dat / .dat.gz beside it) */
static const char* read_chart(const char* path, DatChart* c, DatSidecar* s)
{
	size_t n = 0, l = strlen(path);
	u8* b = load(path, &n);
	char side[1400];
	const char* e;
	memset(c, 0, sizeof *c);
	memset(s, 0, sizeof *s);
	if (!b) return "cannot be read";
	e = dat_chart_read(b, n, c, NULL, 0);
	free(b);
	if (e) return e;
	snprintf(side, sizeof side, "%s", path);
	if (l > 7 && !strcmp(path + l - 7, ".dat.gz")) snprintf(side + l - 7, sizeof side - (l - 7), "_ext.dat.gz");
	else if (l > 4) snprintf(side + l - 4, sizeof side - (l - 4), "_ext.dat");
	if ((b = load(side, &n)) != NULL) {
		if (dat_sidecar_read(b, n, s)) memset(s, 0, sizeof *s);
		free(b);
	}
	return NULL;
}

/* ---- the tempo: the chart's BPM records, beat 0 at 0 ms (every shipped chart's first is there) ------- */

typedef struct { u32 n; const DatBpm* r; double* beat; DatBpm* own; } Tempo;

static bool tempo_make(Tempo* T, const DatChart* c)
{
	u32 i;
	memset(T, 0, sizeof *T);
	if (!c->s0.bpm_n) return true;
	/* records at one time are one change: the later's tempo (a few shipped charts repeat a record) */
	T->own = (DatBpm*)calloc(c->s0.bpm_n, sizeof *T->own);
	T->beat = (double*)calloc(c->s0.bpm_n, sizeof *T->beat);
	if (!T->own || !T->beat) return false;
	for (i = 0; i < c->s0.bpm_n; i++) {
		if (T->n && c->s0.bpm[i].time_ms == T->own[T->n - 1].time_ms) { T->own[T->n - 1].bpm = c->s0.bpm[i].bpm; continue; }
		T->own[T->n++] = c->s0.bpm[i];
	}
	T->r = T->own;
	T->beat[0] = T->r[0].time_ms * (double)T->r[0].bpm / 60000.0;
	for (i = 1; i < T->n; i++) T->beat[i] = T->beat[i - 1] + (double)(T->r[i].time_ms - T->r[i - 1].time_ms) * T->r[i - 1].bpm / 60000.0;
	return true;
}

static double tempo_beat(const Tempo* T, double ms)
{
	u32 i = 0;
	if (!T->n) return ms * 120.0 / 60000.0;
	while (i + 1 < T->n && T->r[i + 1].time_ms <= ms) i++;
	if (ms < T->r[0].time_ms) return ms * T->r[0].bpm / 60000.0;
	return T->beat[i] + (ms - T->r[i].time_ms) * T->r[i].bpm / 60000.0;
}

/* A sustain's length as the project counts it -- beats along the song's tempo map, so the editor draws it where it
 * ends -- from the game's, counted at the tempo where it starts (src_chart.c end_ms: t + length x 60000 / bpm(t),
 * the chart's own records).  The same number unless the tempo changes inside it (or the chart's tempo there is not
 * the song's): then the beat of the game's end less the note's beat, which the build turns back into the game's
 * length (stagebuild.c game_length).  `beat` is the note's beat as written. */
static void length_text(Buf* t, const DatChart* c, const Tempo* T, const DatNote* n, double beat)
{
	u32 k, bpm = c->s0.bpm_n ? c->s0.bpm[0].bpm : 120, song = T->n ? T->r[0].bpm : 120;
	double end;
	bool cross = false;
	char s[40];
	for (k = 1; k < c->s0.bpm_n && c->s0.bpm[k].time_ms <= n->time_ms; k++) bpm = c->s0.bpm[k].bpm;
	if (!bpm || !isfinite(n->length) || n->length <= 0.0f) { fnum(t, n->length); return; }
	end = (double)n->time_ms + (double)n->length * (60000.0 / (double)bpm);
	for (k = 1; k < T->n && T->r[k].time_ms <= n->time_ms; k++) song = T->r[k].bpm;
	if (song != bpm) cross = true;
	/* a change of either tempo inside it -- the build's test, strictly before the end (where the two could only
	 * disagree by rounding, a change there gives the same length either way) */
	for (k = 1; k < T->n && !cross; k++) if (T->r[k].time_ms > n->time_ms && T->r[k].time_ms < end) cross = true;
	for (k = 1; k < c->s0.bpm_n && !cross; k++) if (c->s0.bpm[k].time_ms > n->time_ms && c->s0.bpm[k].time_ms < end) cross = true;
	if (!cross) { fnum(t, n->length); return; }
	snprintf(s, sizeof s, "%.15g", tempo_beat(T, end) - beat);
	bput(t, "%s", s);
}

/* ---- one chart's course, camera and stage as text ---------------------------------------------------- */

static void course_text(Buf* t, const DatChart* c, const Tempo* T)
{
	u32 i;
	bput(t, "// The course as the game's chart has it: its points [beat, x, y, z] (docs/stage-project.md).\n{\n\t\"extend\": false,\n\t\"points\": [\n");
	for (i = 0; i < c->n2; i++) {
		bput(t, "\t\t[");
		bnum(t, tempo_beat(T, c->s2[i].time));
		bput(t, ", "); fnum(t, c->s2[i].x);
		bput(t, ", "); fnum(t, c->s2[i].y);
		bput(t, ", "); fnum(t, c->s2[i].z);
		bput(t, i + 1 < c->n2 ? "],\n" : "]\n");
	}
	bput(t, "\t]\n}\n");
}

static void camera_text(Buf* t, const DatChart* c, const Tempo* T)
{
	static const char* const places[] = { "follow", "fixed", "hold", "tripod", "free", "free_eye", "free_target" };
	static const char* const blends[] = { "cut", "poses", "params" };
	u32 i;
	bput(t, "// The camera as the game's chart has it: its keys (docs/stage-project.md).\n{\n\t\"keys\": [\n");
	for (i = 0; i < c->n4; i++) {
		const DatCamKey* k = &c->s4[i];
		bput(t, "\t\t{ \"beat\": ");
		bnum(t, tempo_beat(T, k->time_ms));
		if (k->place < 7) bput(t, ", \"place\": \"%s\"", places[k->place]);
		if (k->interp < 3) bput(t, ", \"blend\": \"%s\"", blends[k->interp]);
		bput(t, ", \"dist\": "); fnum(t, k->dist);
		bput(t, ", \"yaw\": "); fnum(t, k->yaw);
		bput(t, ", \"elev\": "); fnum(t, k->elev);
		bput(t, ", \"offset\": "); vec3(t, k->off);
		if (nz(k->e[6])) { bput(t, ", \"roll\": "); fnum(t, k->e[6]); }
		if (!k->persp) bput(t, ", \"ortho\": true");
		if (k->place == 4 || k->place == 6 || nz(k->e[0]) || nz(k->e[1]) || nz(k->e[2])) { bput(t, ", \"target\": "); vec3(t, &k->e[0]); }
		if (k->place == 4 || k->place == 5 || nz(k->e[3]) || nz(k->e[4]) || nz(k->e[5])) { bput(t, ", \"eye\": "); vec3(t, &k->e[3]); }
		bput(t, i + 1 < c->n4 ? " },\n" : " }\n");
	}
	bput(t, "\t]\n}\n");
}

static void key_list(Buf* t, const char* name, const void* keys, u32 n, int kind, const Tempo* T)
{
	u32 i;
	if (!n) return;
	bput(t, ", \"%s\": [", name);
	for (i = 0; i < n; i++) {
		if (i) bput(t, ", ");
		bput(t, "[");
		if (kind == 0) {
			const DatKeyVis* k = &((const DatKeyVis*)keys)[i];
			bnum(t, tempo_beat(T, k->time));
			bput(t, ", %u, %u, %u]", k->loop, k->interp, k->vis);
		} else if (kind == 4) {
			const DatKeyCol* k = &((const DatKeyCol*)keys)[i];
			bnum(t, tempo_beat(T, k->time));
			bput(t, ", %u, %u, ", k->loop, k->interp);
			hex(t, k->rgba);
			bput(t, "]");
		} else {
			const DatKeyVec* k = &((const DatKeyVec*)keys)[i];
			bnum(t, tempo_beat(T, k->time));
			bput(t, ", %u, %u, ", k->loop, k->interp);
			fnum(t, k->v[0]); bput(t, ", ");
			fnum(t, k->v[1]); bput(t, ", ");
			fnum(t, k->v[2]); bput(t, "]");
		}
	}
	bput(t, "]");
}

static const u8* tag3_of(const DatSidecar* s, u32* n)
{
	u32 i;
	for (i = 0; i < s->n; i++) if (s->b[i].tag == 3 && s->b[i].parsed) { *n = s->b[i].n3; return s->b[i].b3; }
	*n = 0;
	return NULL;
}

static void stage_text(Buf* t, const DatChart* c, const DatSidecar* sd, const Tempo* T)
{
	static const char* const fx_names[] = { "off", "spokes", "bands", "spectrum", "rings", "rays", "wheel", "arcs" };
	static const char* const modes[] = { "off", "scatter", "grid", "circle" };
	const DatS0* s0 = &c->s0;
	const DatExtArea* x = &c->ext;
	u32 i, k, n3 = 0;
	const u8* t3 = tag3_of(sd, &n3);
	bool blocks = x->present && x->blocks;
	bput(t, "// The stage as the game's chart has it (docs/stage-project.md): \"scene\" is its own objects, kept whole.\n{\n");
	/* the background (section 8) and Wai Wai Party's 3x3 colours (extension block 1) */
	bput(t, "\t\"background\": [\n");
	for (i = 0; i < c->n8; i++) {
		const DatS8* b = &c->s8[i];
		bput(t, "\t\t{ \"beat\": ");
		bnum(t, tempo_beat(T, b->time));
		bput(t, ", \"colors\": [");
		for (k = 0; k < 4; k++) { if (k) bput(t, ", "); hex(t, b->c[k]); }
		bput(t, "]");
		if (!b->lerp) bput(t, ", \"lerp\": false");
		if (b->pulse) bput(t, ", \"pulse\": true");
		if (blocks && i < x->n1) {
			const DatX1* g = &x->x1[i];
			bool any = g->b != 0;
			for (k = 0; k < 5; k++) any |= g->c[k] != 0;
			if (any) {
				bput(t, ", \"grid\": { \"b\": %u, \"colors\": [", g->b);
				for (k = 0; k < 5; k++) { if (k) bput(t, ", "); hex(t, g->c[k]); }
				bput(t, "] }");
			}
		}
		bput(t, i + 1 < c->n8 ? " },\n" : " }\n");
	}
	bput(t, "\t]");
	/* section 0's way and fog, and section 1 with its extension blocks 0 (the rider's tint) and 3 (the fog) */
	if (s0->has_t) {
		bput(t, ",\n\t\"fog\": { \"on\": %s, \"density\": ", s0->t4 ? "true" : "false");
		fnum(t, s0->t5);
		bput(t, ", \"color\": ");
		hex(t, s0->t6);
		if (c->n1 && blocks && x->n3 == c->n1) {
			bput(t, ", \"keys\": [");
			for (i = 0; i < c->n1; i++) {
				const DatX3* f = &x->x3[i];
				if (i) bput(t, ", ");
				bput(t, "{ \"beat\": ");
				bnum(t, tempo_beat(T, c->s1[i].time));
				bput(t, ", \"on\": %s, \"density\": ", f->b ? "true" : "false");
				fnum(t, f->y);
				bput(t, ", \"color\": ");
				hex(t, f->x);
				if (f->c) bput(t, ", \"blend\": true");
				bput(t, " }");
			}
			bput(t, "]");
		}
		bput(t, " },\n\t\"way\": { \"beats\": ");
		fnum(t, s0->t1);
		bput(t, ", \"ahead\": "); hex(t, s0->t2);
		bput(t, ", \"passed\": "); hex(t, s0->t3);
		if (c->n1) {
			if (c->s1[0].time) bput(t, ", \"start\": false");
			bput(t, ", \"keys\": [");
			for (i = 0; i < c->n1; i++) {
				if (i) bput(t, ", ");
				bput(t, "{ \"beat\": ");
				bnum(t, tempo_beat(T, c->s1[i].time));
				bput(t, ", \"beats\": ");
				fnum(t, c->s1[i].value);
				if (blocks && i < x->n0 && x->x0[i].x != 0xffffffffu) { bput(t, ", \"tint\": "); hex(t, x->x0[i].x); }
				if (blocks && i < x->n0 && x->x0[i].b) bput(t, ", \"tint_b\": %u", x->x0[i].b);
				bput(t, " }");
			}
			bput(t, "]");
		}
		bput(t, " },\n\t\"particle_spread\": ");
		fnum(t, s0->t0);
	}
	/* screen effects (section 6) and particles (section 5) */
	if (c->n6) {
		bput(t, ",\n\t\"effects\": [\n");
		for (i = 0; i < c->n6; i++) {
			bput(t, "\t\t{ \"beat\": ");
			bnum(t, tempo_beat(T, c->s6[i].time));
			if (c->s6[i].kind < 8) bput(t, ", \"effect\": \"%s\"", fx_names[c->s6[i].kind]);
			else bput(t, ", \"effect\": %u", c->s6[i].kind);
			bput(t, ", \"color\": ");
			hex(t, c->s6[i].rgba);
			bput(t, i + 1 < c->n6 ? " },\n" : " }\n");
		}
		bput(t, "\t]");
	}
	if (c->n5) {
		bput(t, ",\n\t\"particles\": [\n");
		for (i = 0; i < c->n5; i++) {
			const DatS5* q = &c->s5[i];
			bput(t, "\t\t{ \"beat\": ");
			bnum(t, tempo_beat(T, q->time));
			bput(t, ", \"mode\": \"%s\"", q->mode < 4 ? modes[q->mode] : "off");
			if (q->res >= 34 && q->res <= 38) bput(t, ", \"sprite\": %u", q->res - 33);
			else bput(t, ", \"res\": %u", q->res);
			bput(t, ", \"every\": "); fnum(t, q->f[3]);
			bput(t, ", \"life\": "); fnum(t, q->f[4]);
			bput(t, ", \"drift\": "); vec3(t, q->f);
			bput(t, ", \"size\": %u, \"color\": ", q->d);
			hex(t, q->rgba);
			if (q->a != 1) bput(t, ", \"a\": %u", q->a);
			bput(t, i + 1 < c->n5 ? " },\n" : " }\n");
		}
		bput(t, "\t]");
	}
	/* the scene (section 9): table B when it is not the one empty name, then every object */
	if (!(c->s9.nB == 1 && c->s9.B[0].n == 0) && c->s9.nB) {
		bput(t, ",\n\t\"table_b\": [");
		for (i = 0; i < c->s9.nB; i++) {
			char nm[300];
			snprintf(nm, sizeof nm, "%.*s", (int)c->s9.B[i].n, (const char*)c->s9.B[i].b);
			if (i) bput(t, ", ");
			jstr(t, nm);
		}
		bput(t, "]");
	}
	if (c->s9.nobj) {
		bput(t, ",\n\t\"scene\": [\n");
		for (i = 0; i < c->s9.nobj; i++) {
			const DatObject* o = &c->s9.obj[i];
			char nm[300] = "";
			if (o->idA < c->s9.nA) snprintf(nm, sizeof nm, "%.*s", (int)c->s9.A[o->idA].n, (const char*)c->s9.A[o->idA].b);
			bput(t, "\t\t{ \"model\": ");
			jstr(t, nm);
			bput(t, ", \"pos\": "); vec3(t, &o->f[0]);
			bput(t, ", \"scale\": "); vec3(t, &o->f[3]);
			bput(t, ", \"rot\": "); vec3(t, &o->f[6]);
			bput(t, ", \"rgba\": [");
			fnum(t, o->f[9]); bput(t, ", "); fnum(t, o->f[10]); bput(t, ", "); fnum(t, o->f[11]); bput(t, ", "); fnum(t, o->f[12]);
			bput(t, "]");
			if (nz(o->f[13]) || nz(o->f[14]) || nz(o->f[15])) { bput(t, ", \"f13\": "); vec3(t, &o->f[13]); }
			if (o->wire) bput(t, ", \"wire\": true");
			if (o->pulse) bput(t, ", \"pulse\": true");
			if (o->nofade) bput(t, ", \"nofade\": true");
			if (blocks && i < x->n2 && x->x2[i] >= 0) bput(t, ", \"parent\": %d", x->x2[i]);
			if (o->idB != 0xffffffffu) bput(t, ", \"b\": %u", o->idB);
			if (t3 && i < n3 && t3[i]) bput(t, ", \"tag3\": %u", t3[i]);
			key_list(t, "vis", o->vis, o->nvis, 0, T);
			key_list(t, "move", o->vec[0], o->nvec[0], 1, T);
			key_list(t, "size", o->vec[1], o->nvec[1], 2, T);
			key_list(t, "turn", o->vec[2], o->nvec[2], 3, T);
			key_list(t, "colors", o->col, o->ncol, 4, T);
			bput(t, i + 1 < c->s9.nobj ? " },\n" : " }\n");
		}
		bput(t, "\t]");
	}
	bput(t, "\n}\n");
}

/* ---- the notes ---------------------------------------------------------------------------------------- */

static const char* type_file(u8 t)
{
	switch (t) {
	case PJ_HIT: return "hit"; case PJ_SLIDE: return "slide"; case PJ_HOLD: return "hold"; case PJ_SCRATCH: return "scratch";
	case PJ_BEAT: return "beat"; case PJ_MULTI: return "multi"; case PJ_CRITICAL: return "critical";
	case PJ_SLIDE_HOLD: return "slide_hold"; case PJ_DUAL_HOLD: return "dual_hold"; default: return NULL;
	}
}

static bool sustained(u8 t) { return t == PJ_HOLD || t == PJ_SCRATCH || t == PJ_BEAT || t == PJ_SLIDE_HOLD || t == PJ_DUAL_HOLD; }

/* the screen direction (0 up, clockwise) to three decimals, 0 for a straight up */
static double dir_round(float th)
{
	double d = fmod((double)th, 360.0);
	if (d < 0.0) d += 360.0;
	d = floor(d * 1000.0 + 0.5) / 1000.0;
	return d >= 360.0 ? 0.0 : d;
}

/* a SLIDE's or SLIDE HOLD's arrow length as the games read it: one of no length (or less) is one unit long
 * (src_chart.c's rewrite 2) -- GC4MAX's SLIDE HOLDs mostly have fA 0, and their direction is fB / fC's */
static float arrow_len(float fA) { return fA > 0.0f ? fA : 1.0f; }

/* , "<key>": [fA, fB, fC] -- the note's arrow as the chart has it */
static void arrow_text(Buf* t, const char* key, const DatNote* n)
{
	bput(t, ", \"%s\": [", key);
	fnum(t, n->fA); bput(t, ", "); fnum(t, n->fB); bput(t, ", "); fnum(t, n->fC);
	bput(t, "]");
}

/* , "partner": { ... } -- a DUAL SLIDE's second arrow's own values where they are not the note's (its arrow always) */
static void partner_text(Buf* t, const DatNote* n, const DatNote* q)
{
	u32 k;
	bput(t, ", \"partner\": { \"arrow\": [");
	fnum(t, q->fA); bput(t, ", "); fnum(t, q->fB); bput(t, ", "); fnum(t, q->fC);
	bput(t, "]");
	if (memcmp(q->s, n->s, sizeof q->s)) {
		bput(t, ", \"look\": [");
		for (k = 0; k < 9; k++) bput(t, k ? ", %d" : "%d", q->s[k]);
		bput(t, "]");
	}
	if (q->flag_18 != n->flag_18) bput(t, ", \"flag_18\": %u", q->flag_18);
	if (q->flag_25 != n->flag_25) bput(t, ", \"flyin\": %s", q->flag_25 ? "true" : "false");
	if (q->flag_26 != n->flag_26) bput(t, ", \"guide\": %s", q->flag_26 ? "true" : "false");
	if (q->fD != n->fD) { bput(t, ", \"appear\": "); fnum(t, q->fD); }
	/* its fly-in's times whenever it flies in (the build keeps the note's only on a note that flies in itself) */
	if (q->flag_25) { bput(t, ", \"from\": "); fnum(t, q->fE); bput(t, ", \"lands\": "); fnum(t, q->fF); }
	if (q->length != n->length && sustained(q->type)) { bput(t, ", \"length\": "); fnum(t, q->length); }
	if (q->color != n->color) { bput(t, ", \"color\": "); hex(t, q->color); }
	if (q->color2 != n->color2) { bput(t, ", \"fx_color\": "); hex(t, q->color2); }
	if (q->small != n->small) bput(t, ", \"bounces\": %u", q->small);
	if (q->g43 != n->g43) { bput(t, ", \"bounce_at\": "); fnum(t, q->g43); }
	bput(t, " }");
}

static const DatLane* lane_of(const DatSidecar* s)
{
	u32 i;
	for (i = 0; i < s->n; i++) if (s->b[i].tag == 2 && s->b[i].parsed) return &s->b[i].lane;
	return NULL;
}

/* the build's timing lists for a difficulty (stagebuild.c timing_lists) */
static bool timing_default(const DatS0* s0, int diff)
{
	static const float unmute[4] = { 0.4f, 0.35f, 0.3f, 0.3f };
	static const u32 kind[4] = { 0, 0, 0, 3 };
	float v[4];
	int k;
	v[0] = 0.5f; v[1] = unmute[diff]; v[2] = unmute[diff]; v[3] = 1.5f;
	if (s0->nlists != 4) return false;
	for (k = 0; k < 4; k++)
		if (s0->lists[k].n != 1 || s0->lists[k].e[0].time != 0 || s0->lists[k].e[0].kind != kind[k] || s0->lists[k].e[0].value != v[k]) return false;
	return true;
}

static bool same_tempo(const DatChart* a, const DatChart* b)
{
	return a->s0.bpm_n == b->s0.bpm_n && !memcmp(a->s0.bpm, b->s0.bpm, a->s0.bpm_n * sizeof *a->s0.bpm);
}

/* `base`: the chart whose tempo is the project's (another's records are kept as its own "tempo_ms") */
static void chart_text(Buf* t, const DatChart* c, const DatSidecar* sd, const Tempo* T, int diff, const DatChart* base, PjIssues* is, const char* F)
{
	const DatLane* lane = lane_of(sd);
	RenderCamKey* rk = (RenderCamKey*)calloc(c->n4 ? c->n4 : 1, sizeof *rk);
	WchRail* wr = (WchRail*)calloc(c->n2 ? c->n2 : 1, sizeof *wr);
	float way = c->s0.has_t ? c->s0.t1 : 8.0f;
	u32 i, k, partner = 0, skipped = 0;
	if (!rk || !wr) { free(rk); free(wr); t->oom = true; return; }
	sb_render_keys(c->s4, c->n4, rk);
	sb_wch_rail(c->s2, c->n2, wr);
	bput(t, "{\n\t\"notes\": [\n");
	for (i = 0; i < c->nnotes; i++) {
		const DatNote* n = &c->notes[i];
		const char* tn = type_file(n->type);
		bool adlib = n->flags != 0, slide = n->type == PJ_SLIDE || n->type == PJ_SLIDE_HOLD, fly = n->flag_25 != 0;
		s16 look[9];
		u32 col;
		double beat;
		/* an AD-LIB of a type the project has no name for (0): the games play every AD-LIB as a HIT (src_chart.c's rewrite 1) */
		bool untyped_adlib = !tn && adlib;
		if (untyped_adlib) tn = "hit";
		if (!tn) { skipped++; continue; }
		bput(t, "\t\t{ \"beat\": ");
		beat = bnum_value(tempo_beat(T, n->time_ms));
		bput(t, "%.12g", beat);
		if (adlib && (n->type == PJ_HIT || untyped_adlib)) bput(t, ", \"type\": \"adlib\"");
		else {
			bput(t, ", \"type\": \"%s\"", tn);
			if (adlib) bput(t, ", \"adlib\": true");
		}
		if (n->flags && n->flags != 2) bput(t, ", \"flags\": %u", n->flags);
		if (slide) {
			bput(t, ", \"dir\": %.9g", dir_round(sb_arrow_theta(rk, c->n4, wr, c->n2, n->time_ms, arrow_len(n->fA), n->fB, n->fC)));
			/* a DUAL SLIDE: its partner in the sidecar's lane, at the same time */
			if (lane && n->type == PJ_SLIDE)
				for (k = 0; k < lane->nnotes; k++)
					if (lane->notes[k].time_ms == n->time_ms) {
						const DatNote* q = &lane->notes[k];
						bput(t, ", \"dir2\": %.9g", dir_round(sb_arrow_theta(rk, c->n4, wr, c->n2, q->time_ms, arrow_len(q->fA), q->fB, q->fC)));
						partner_text(t, n, q);
						partner++;
						break;
					}
		}
		/* the arrow as the chart has it where the games use more of it than the build makes: a slide's whole 3D
		 * arrow (its fly-in path and guide line), a guide line's without a fly-in, a MULTI's not the build's */
		if (slide || (n->flag_26 && !fly) || (n->type == PJ_MULTI && !(n->fA == 2.1f && n->fB == 270.0f && n->fC == 0.0f))) arrow_text(t, "arrow", n);
		if (n->flag_18) bput(t, ", \"flag_18\": %u", n->flag_18);
		if (n->type == PJ_MULTI && n->g4f != 112.5f) { bput(t, ", \"spin\": "); fnum(t, n->g4f); }
		if (sustained(n->type)) { bput(t, ", \"length\": "); length_text(t, c, T, n, beat); }
		if (n->type == PJ_MULTI) { bput(t, ", \"hits\": %u, \"spacing\": ", n->g47); fnum(t, n->g4b); }
		if (fly) {
			bput(t, ", \"flyin\": { \"dist\": ");
			fnum(t, n->fA);
			if (!slide) { bput(t, ", \"yaw\": "); fnum(t, n->fB); bput(t, ", \"elev\": "); fnum(t, n->fC); }
			bput(t, ", \"lands\": "); fnum(t, n->fF);
			if (nz(n->fE)) { bput(t, ", \"from\": "); fnum(t, n->fE); }
			if (n->flag_26 && !slide) bput(t, ", \"line\": true");
			bput(t, " }");
		}
		/* the bounce (GC4MAX's BOUND notes: small hops from g43, game.decrypted.exe 0x5e8f40), as the chart has it */
		if (n->small) bput(t, ", \"bounces\": %u", n->small);
		if (n->g43 != 1.4f) { bput(t, ", \"bounce_at\": "); fnum(t, n->g43); }
		if (n->type == PJ_MULTI) { if (!n->flag_26) bput(t, ", \"guide\": false"); }
		else if (n->flag_26 && (slide || !fly)) bput(t, ", \"guide\": true");
		if (n->fD != way) { bput(t, ", \"appear\": "); fnum(t, n->fD); }
		sb_note_look(untyped_adlib ? (u8)PJ_HIT : n->type, adlib, fly, look, &col);
		if (n->color != col) { bput(t, ", \"color\": "); hex(t, n->color); }
		if (memcmp(look, n->s, sizeof look)) {
			bput(t, ", \"look\": [");
			for (k = 0; k < 9; k++) bput(t, k ? ", %d" : "%d", n->s[k]);
			bput(t, "]");
		}
		if (n->color2 != 0xffffffffu) { bput(t, ", \"fx_color\": "); hex(t, n->color2); }
		bput(t, " },\n");
	}
	if (t->n >= 2 && t->b[t->n - 2] == ',') { t->b[t->n - 2] = '\n'; t->n--; t->b[t->n] = '\0'; }
	bput(t, "\t]");
	/* the chart's own timing lists when they are not the build's */
	if (!timing_default(&c->s0, diff) && c->s0.nlists == 4) {
		bput(t, ",\n\t\"timing\": [");
		for (k = 0; k < 4; k++) {
			bput(t, k ? ", [" : "[");
			for (i = 0; i < c->s0.lists[k].n; i++) {
				const DatTiming* e = &c->s0.lists[k].e[i];
				bput(t, i ? ", [%u, %u, " : "[%u, %u, ", e->time, e->kind);
				fnum(t, e->value);
				bput(t, "]");
			}
			bput(t, "]");
		}
		bput(t, "]");
	}
	/* the chart's own ends where they are not the project's: its song end when not the song's (the base chart's), its
	 * rail's and course's when not its song end (the course's is mostly a few seconds before it: the stage's end fade) */
	{
		bool sd = c->s0.p0 != base->s0.p0, rd = c->s0.p1 != c->s0.p0, cd = c->s0.p2 != c->s0.p0;
		if (sd || rd || cd) {
			const char* sep = "";
			bput(t, ",\n\t\"ends\": {");
			if (sd) { bput(t, " \"song\": "); fnum(t, c->s0.p0); sep = ","; }
			if (rd) { bput(t, "%s \"rail\": ", sep); fnum(t, c->s0.p1); sep = ","; }
			if (cd) { bput(t, "%s \"course\": ", sep); fnum(t, c->s0.p2); }
			bput(t, " }");
		}
	}
	/* the chart's own BPM records when its tempo is not the project's */
	if (c != base && c->s0.bpm_n && !same_tempo(c, base)) {
		bput(t, ",\n\t\"tempo_ms\": [");
		for (i = 0; i < c->s0.bpm_n; i++) bput(t, i ? ", [%u, %u]" : "[%u, %u]", c->s0.bpm[i].time_ms, c->s0.bpm[i].bpm);
		bput(t, "]");
	}
	bput(t, "\n}\n");
	if (skipped) pj_issue(is, PJ_WARN, F, NAN, "%u notes of a type the project has no name for were left out", (unsigned)skipped);
	if (lane && partner < lane->nnotes) pj_issue(is, PJ_WARN, F, NAN, "%u of the sidecar's %u partner arrows have no slide at their time: left out", (unsigned)(lane->nnotes - partner), (unsigned)lane->nnotes);
	free(rk);
	free(wr);
}

/* ---- the whole song ------------------------------------------------------------------------------------- */

static bool write_text(const char* dir, const char* rel, const Buf* t, PjIssues* is)
{
	char path[1400];
	if (t->oom) { pj_issue(is, PJ_ERROR, rel, NAN, "out of memory"); return false; }
	if (!u_join(path, sizeof path, dir, rel) || !u_write_all(path, t->b ? t->b : "", t->n)) { pj_issue(is, PJ_ERROR, rel, NAN, "cannot write %s", path); return false; }
	return true;
}

static void safe_name(const char* in, char* out, size_t n)
{
	size_t k = 0;
	for (; *in && k + 1 < n; in++) {
		char c = *in;
		out[k++] = (c == '<' || c == '>' || c == ':' || c == '"' || c == '/' || c == '\\' || c == '|' || c == '?' || c == '*' || (unsigned char)c < 0x20) ? '_' : c;
	}
	while (k && (out[k - 1] == ' ' || out[k - 1] == '.')) k--;
	out[k] = '\0';
	if (!k) snprintf(out, n, "song");
}

bool im_import(const GameDir* g, u32 index, const ImOptions* o, const char* projects_dir, char* out, size_t out_n, PjIssues* is)
{
	static const char* const comp[3] = { "course", "camera", "stage" };
	ImOptions def = { 0, NULL, false };
	const GdSong* s;
	DatChart ch[4];
	DatSidecar sd[4];
	bool have[4] = { false, false, false, false }, ok = true;
	Buf text[3][4];
	Tempo T;
	char base[300], name[320], dir[1400], rel[64];
	int k, d, b = -1, style;
	u32 i, errors0 = is ? is->errors : 0;
	if (out && out_n) out[0] = '\0';
	if (!o) o = &def;
	style = o->style == 1 ? 1 : 0;
	if (!g || index >= g->count) { pj_issue(is, PJ_ERROR, "", NAN, "no such song"); return false; }
	s = &g->songs[index];
	if (s->text[GD_TEXT_CUSTOM_DIR][0]) { pj_issue(is, PJ_ERROR, "", NAN, "\"%s\" is a custom song: open its project instead", s->text[GD_TEXT_TITLE]); return false; }
	memset(text, 0, sizeof text);

	/* the charts of the style */
	for (k = 0; k < 4; k++) {
		int slot = style * 4 + k;
		const char* e;
		if (!s->has_chart[slot]) continue;
		e = read_chart(s->text[GD_TEXT_CHART_PATH + slot], &ch[k], &sd[k]);
		if (e) { pj_issue(is, PJ_ERROR, "", NAN, "the %s chart (%s) does not read: %s", pj_diff_names[k], s->text[GD_TEXT_CHART_PATH + slot], e); continue; }
		have[k] = true;
		b = k;                                           /* the hardest read: the tempo's */
	}
	if (b < 0) { pj_issue(is, PJ_ERROR, "", NAN, "\"%s\" has no chart to import%s", s->text[GD_TEXT_TITLE], style ? " in the Active style" : ""); return false; }
	if (!tempo_make(&T, &ch[b])) { ok = false; goto done; }
	for (k = 0; k < 4; k++)
		if (have[k] && k != b && !same_tempo(&ch[k], &ch[b]))
			pj_issue(is, PJ_NOTE, "project.json", NAN, "the %s chart's tempo records differ from the %s chart's (the project's): it keeps its own (\"tempo_ms\")", pj_diff_names[k], pj_diff_names[b]);

	/* the folder */
	safe_name(o->name ? o->name : s->text[GD_TEXT_SHORT][0] ? s->text[GD_TEXT_SHORT] : s->text[GD_TEXT_TITLE], base, sizeof base);
	if (style) { size_t l = strlen(base); snprintf(base + l, sizeof base - l, " (Active)"); }
	snprintf(name, sizeof name, "%s.ugcproj", base);
	for (i = 2; !o->replace; i++) {
		if (!u_join(dir, sizeof dir, projects_dir, name) || !u_is_dir(dir)) break;
		snprintf(name, sizeof name, "%s %u.ugcproj", base, (unsigned)i);
	}
	if (!u_join(dir, sizeof dir, projects_dir, name) || !u_mkdirs(dir)) { pj_issue(is, PJ_ERROR, "", NAN, "cannot make the folder %s", dir); ok = false; goto done; }
	{
		char cd[1400], p[1400];
		if (!u_join(cd, sizeof cd, dir, "charts") || !u_mkdirs(cd)) { pj_issue(is, PJ_ERROR, "", NAN, "cannot make %s", cd); ok = false; goto done; }
		/* over an earlier import: its charts and difficulties' own files go first (they may not all come back) */
		for (k = 0; k < 4; k++) {
			snprintf(rel, sizeof rel, "charts/%s.json", pj_diff_names[k]);
			if (u_join(p, sizeof p, dir, rel) && u_is_file(p)) u_remove(p);
			for (i = 0; i < 3; i++) {
				snprintf(rel, sizeof rel, "%s.%s.json", comp[i], pj_diff_names[k]);
				if (u_join(p, sizeof p, dir, rel) && u_is_file(p)) u_remove(p);
			}
		}
	}

	/* each chart's notes */
	for (k = 0; k < 4; k++) {
		Buf t = { 0 };
		if (!have[k]) continue;
		snprintf(rel, sizeof rel, "charts/%s.json", pj_diff_names[k]);
		chart_text(&t, &ch[k], &sd[k], &T, k, &ch[b], is, rel);
		if (!write_text(dir, rel, &t, is)) ok = false;
		free(t.b);
	}

	/* the course, camera and stage: the commonest of the charts' shared, a difficulty's own where it differs */
	for (k = 0; k < 4; k++) {
		if (!have[k]) continue;
		course_text(&text[0][k], &ch[k], &T);
		camera_text(&text[1][k], &ch[k], &T);
		stage_text(&text[2][k], &ch[k], &sd[k], &T);
	}
	for (i = 0; i < 3 && ok; i++) {
		int best = b, votes = 0;
		for (k = 0; k < 4; k++) {
			int v = 0;
			if (!have[k]) continue;
			for (d = 0; d < 4; d++) if (have[d] && text[i][d].n == text[i][k].n && !memcmp(text[i][d].b, text[i][k].b, text[i][k].n)) v++;
			if (v > votes || (v == votes && k == b)) { votes = v; best = k; }
		}
		snprintf(rel, sizeof rel, "%s.json", comp[i]);
		if (!write_text(dir, rel, &text[i][best], is)) ok = false;
		for (k = 0; k < 4; k++) {
			if (!have[k] || (text[i][k].n == text[i][best].n && !memcmp(text[i][k].b, text[i][best].b, text[i][k].n))) continue;
			snprintf(rel, sizeof rel, "%s.%s.json", comp[i], pj_diff_names[k]);
			if (!write_text(dir, rel, &text[i][k], is)) ok = false;
		}
	}

	/* project.json: the song list's words, the tempo, the game's music and hit tracks where they are */
	if (ok) {
		Buf t = { 0 };
		const DatChart* c = &ch[b];
		bool shots = false;
		{
			char one[300];
			size_t q;
			snprintf(one, sizeof one, "%s", s->text[GD_TEXT_TITLE]);
			for (q = 0; one[q]; q++) if ((unsigned char)one[q] < 0x20) one[q] = ' ';
			bput(&t, "// %s, imported from %s (docs/stage-project.md).\n{\n\t\"format\": \"ugcproj 1\",\n\t\"title\": ", one,
			     g->kind == GD_WWP ? "Groove Coaster Wai Wai Party" : "the arcade's data");
		}
		jstr(&t, s->text[GD_TEXT_TITLE]);
		bput(&t, ",\n\t\"artist\": "); jstr(&t, s->text[GD_TEXT_ARTIST]);
		if (s->text[GD_TEXT_SORT][0]) { bput(&t, ",\n\t\"sort\": "); jstr(&t, s->text[GD_TEXT_SORT]); }
		bput(&t, ",\n\t\"music\": "); jstr(&t, s->text[GD_TEXT_MUSIC_PATH]);
		bput(&t, ",\n\t\"offset\": 0");
		if (T.n <= 1) bput(&t, ",\n\t\"bpm\": %u", T.n ? T.r[0].bpm : 120u);
		else {
			bput(&t, ",\n\t\"tempo\": [");
			for (i = 0; i < T.n; i++) { bput(&t, i ? ", { \"beat\": " : "{ \"beat\": "); bnum(&t, T.beat[i]); bput(&t, ", \"bpm\": %u }", T.r[i].bpm); }
			bput(&t, "]");
		}
		if (s->preview_end_ms > s->preview_start_ms) {
			bput(&t, ",\n\t\"preview\": { \"from\": "); bnum(&t, tempo_beat(&T, s->preview_start_ms));
			bput(&t, ", \"to\": "); bnum(&t, tempo_beat(&T, s->preview_end_ms)); bput(&t, " }");
		}
		if (c->s0.p0 > 0.0f) { bput(&t, ",\n\t\"end\": "); bnum(&t, tempo_beat(&T, floor(c->s0.p0 * 1000.0 + 0.5))); }
		bput(&t, ",\n\t\"levels\": {");
		for (k = 0, i = 0; k < 4; k++) if (have[k]) bput(&t, i++ ? ", \"%s\": %u" : " \"%s\": %u", pj_diff_names[k], s->level[style * 4 + k] ? s->level[style * 4 + k] : 1u);
		bput(&t, " }");
		if (s->cam_dist_scale != 1.0f) { bput(&t, ",\n\t\"camera_scale\": "); fnum(&t, s->cam_dist_scale); }
		if (s->se_set) bput(&t, ",\n\t\"se_set\": %u", s->se_set);
		if (s->fx_skin) bput(&t, ",\n\t\"fx_skin\": %u", s->fx_skin);
		for (k = 0; k < 4; k++) if (have[k] && s->text[GD_TEXT_HIT_TRACK + style * 4 + k][0]) shots = true;
		if (shots) {
			bput(&t, ",\n\t\"shot\": {");
			for (k = 0, i = 0; k < 4; k++)
				if (have[k] && s->text[GD_TEXT_HIT_TRACK + style * 4 + k][0]) { bput(&t, i++ ? ", \"%s\": " : " \"%s\": ", pj_diff_names[k]); jstr(&t, s->text[GD_TEXT_HIT_TRACK + style * 4 + k]); }
			bput(&t, " }");
		}
		bput(&t, ",\n\t\"imported\": { \"game\": \"%s\", \"song\": %u, \"short\": ", g->kind == GD_WWP ? "wwp" : "arcade", (unsigned)s->id);
		jstr(&t, s->text[GD_TEXT_SHORT]);
		bput(&t, ", \"style\": \"%s\" }\n}\n", style ? "active" : "standard");
		if (!write_text(dir, "project.json", &t, is)) ok = false;
		free(t.b);
	}
	if (ok && out && out_n) snprintf(out, out_n, "%s", dir);

done:
	for (i = 0; i < 3; i++) for (k = 0; k < 4; k++) free(text[i][k].b);
	for (k = 0; k < 4; k++) if (have[k]) { dat_chart_free(&ch[k]); dat_sidecar_free(&sd[k]); }
	free(T.beat);
	free(T.own);
	return ok && (!is || is->errors == errors0);
}
