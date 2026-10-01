/*
 * datfile.c -- implements datfile.h: the chart files read whole and written
 * back.  The record layouts are D:/WWP/tools/fmt_chart_sections.py's (each
 * read from the game's loader, sub_4c950 and its helpers) and
 * chart-format.md 4.2's for the notes.
 *
 * Reading never fails on bytes it does not understand inside a section: what
 * is left of a section past its known records is kept (`rest`), so the writer,
 * which lays the same records out in the same order, reproduces the file.
 */
#include <stdlib.h>
#include <string.h>
#include <stdio.h>

#include "datfile.h"

#define NOTE_BYTES 99u
#define KEY_BYTES  59u

/* ---- a bounded big-endian reader ------------------------------------------------ */

typedef struct {
	const u8* d;
	size_t    p, end;
	bool      bad;
} Rd;

static bool has(Rd* r, size_t k) { if (r->bad || r->end - r->p < k || r->p > r->end) { r->bad = true; return false; } return true; }
static u8  rd8(Rd* r) { if (!has(r, 1)) return 0; return r->d[r->p++]; }
static u16 rd16(Rd* r) { u16 v; if (!has(r, 2)) return 0; v = (u16)((r->d[r->p] << 8) | r->d[r->p + 1]); r->p += 2; return v; }
static u32 rd32(Rd* r)
{
	u32 v;
	if (!has(r, 4)) return 0;
	v = ((u32)r->d[r->p] << 24) | ((u32)r->d[r->p + 1] << 16) | ((u32)r->d[r->p + 2] << 8) | r->d[r->p + 3];
	r->p += 4;
	return v;
}
static float rdf(Rd* r) { u32 u = rd32(r); float f; memcpy(&f, &u, 4); return f; }
static size_t left(const Rd* r) { return r->bad || r->p > r->end ? 0 : r->end - r->p; }

/* `k` bytes into a new block (DatBytes); false when they are not there or out of memory */
static bool rdbytes(Rd* r, u32 k, DatBytes* out)
{
	out->b = NULL;
	out->n = 0;
	if (!has(r, k)) return false;
	out->b = (u8*)malloc(k ? k : 1);
	if (!out->b) { r->bad = true; return false; }
	memcpy(out->b, r->d + r->p, k);
	out->n = k;
	r->p += k;
	return true;
}

/* the rest of the span, kept */
static bool keep_rest(Rd* r, DatBytes* out)
{
	size_t k = left(r);
	out->b = NULL;
	out->n = 0;
	if (r->bad) return false;
	return k == 0 ? true : rdbytes(r, (u32)k, out);
}

/* an array of `count` records needing `size` bytes each, allocated (calloc) */
static void* rdarray(Rd* r, u32 count, size_t size, size_t elem)
{
	void* a;
	if (r->bad) return NULL;
	if ((u64)count * size > left(r)) { r->bad = true; return NULL; }
	a = calloc(count ? count : 1, elem);
	if (!a) r->bad = true;
	return a;
}

/* ---- a growing big-endian writer ---------------------------------------------- */

typedef struct {
	u8*    b;
	size_t n, cap;
	bool   oom;
} Wb;

static bool grow(Wb* w, size_t k)
{
	size_t cap;
	u8* nb;
	if (w->oom) return false;
	if (w->n + k <= w->cap) return true;
	cap = w->cap ? w->cap : 4096;
	while (cap < w->n + k) cap *= 2;
	nb = (u8*)realloc(w->b, cap);
	if (!nb) { w->oom = true; return false; }
	w->b = nb;
	w->cap = cap;
	return true;
}
static void w8(Wb* w, u8 v) { if (grow(w, 1)) w->b[w->n++] = v; }
static void w16(Wb* w, u16 v) { if (grow(w, 2)) { w->b[w->n++] = (u8)(v >> 8); w->b[w->n++] = (u8)v; } }
static void w32(Wb* w, u32 v)
{
	if (!grow(w, 4)) return;
	w->b[w->n++] = (u8)(v >> 24); w->b[w->n++] = (u8)(v >> 16); w->b[w->n++] = (u8)(v >> 8); w->b[w->n++] = (u8)v;
}
static void wf(Wb* w, float f) { u32 u; memcpy(&u, &f, 4); w32(w, u); }
static void wbytes(Wb* w, const u8* b, size_t k) { if (k && grow(w, k)) { memcpy(w->b + w->n, b, k); w->n += k; } }
static void wdb(Wb* w, const DatBytes* d) { wbytes(w, d->b, d->n); }
static void put32_at(Wb* w, size_t at, u32 v)
{
	if (w->oom || at + 4 > w->n) return;
	w->b[at] = (u8)(v >> 24); w->b[at + 1] = (u8)(v >> 16); w->b[at + 2] = (u8)(v >> 8); w->b[at + 3] = (u8)v;
}

/* ---- shared records ------------------------------------------------------------------ */

static void rd_note(Rd* r, DatNote* n)
{
	u32 k;
	n->time_ms = rd32(r);
	n->type = rd8(r);
	n->flags = rd8(r);
	for (k = 0; k < 9; k++) n->s[k] = (s16)rd16(r);
	n->flag_18 = rd8(r);
	n->fA = rdf(r); n->fB = rdf(r); n->fC = rdf(r);
	n->flag_25 = rd8(r);
	n->flag_26 = rd8(r);
	n->fD = rdf(r); n->fE = rdf(r); n->fF = rdf(r); n->length = rdf(r);
	n->color = rd32(r); n->color2 = rd32(r); n->small = rd32(r);
	n->g43 = rdf(r);
	n->g47 = rd32(r);
	n->g4b = rdf(r); n->g4f = rdf(r); n->g53 = rdf(r); n->g57 = rdf(r); n->g5b = rdf(r);
	n->chain = rd32(r);
}

static void w_note(Wb* w, const DatNote* n)
{
	u32 k;
	w32(w, n->time_ms);
	w8(w, n->type);
	w8(w, n->flags);
	for (k = 0; k < 9; k++) w16(w, (u16)n->s[k]);
	w8(w, n->flag_18);
	wf(w, n->fA); wf(w, n->fB); wf(w, n->fC);
	w8(w, n->flag_25);
	w8(w, n->flag_26);
	wf(w, n->fD); wf(w, n->fE); wf(w, n->fF); wf(w, n->length);
	w32(w, n->color); w32(w, n->color2); w32(w, n->small);
	wf(w, n->g43);
	w32(w, n->g47);
	wf(w, n->g4b); wf(w, n->g4f); wf(w, n->g53); wf(w, n->g57); wf(w, n->g5b);
	w32(w, n->chain);
}

/* s16 m; m x {u32 time, u32 kind, f32 value}; false if it does not fit (the reader is then unchanged) */
static bool rd_list(Rd* r, DatTimingList* l)
{
	size_t at = r->p;
	s16 m;
	u32 i;
	l->n = 0;
	l->e = NULL;
	if (left(r) < 2) return false;
	m = (s16)rd16(r);
	if (m < 0 || (size_t)m * 12 > left(r)) { r->p = at; r->bad = false; return false; }
	l->e = (DatTiming*)calloc(m ? (size_t)m : 1, sizeof *l->e);
	if (!l->e) { r->bad = true; return false; }
	for (i = 0; i < (u32)m; i++) { l->e[i].time = rd32(r); l->e[i].kind = rd32(r); l->e[i].value = rdf(r); }
	l->n = (u32)m;
	return true;
}

static void w_list(Wb* w, const DatTimingList* l)
{
	u32 i;
	w16(w, (u16)l->n);
	for (i = 0; i < l->n; i++) { w32(w, l->e[i].time); w32(w, l->e[i].kind); wf(w, l->e[i].value); }
}

/* u32 n; n x {u8 len + text; u32} */
static DatStr32* rd_strs(Rd* r, u32* count)
{
	u32 n = rd32(r), i;
	DatStr32* s;
	*count = 0;
	if (r->bad || n > left(r) / 5) { r->bad = true; return NULL; }
	s = (DatStr32*)calloc(n ? n : 1, sizeof *s);
	if (!s) { r->bad = true; return NULL; }
	for (i = 0; i < n && !r->bad; i++) {
		u8 l = rd8(r);
		rdbytes(r, l, &s[i].s);
		s[i].v = rd32(r);
	}
	*count = n;
	return s;
}

static void w_strs(Wb* w, const DatStr32* s, u32 n)
{
	u32 i;
	w32(w, n);
	for (i = 0; i < n; i++) { w8(w, (u8)s[i].s.n); wdb(w, &s[i].s); w32(w, s[i].v); }
}

static void free_list(DatTimingList* l) { free(l->e); l->e = NULL; l->n = 0; }
static void free_bytes(DatBytes* b) { free(b->b); b->b = NULL; b->n = 0; }
static void free_strs(DatStr32* s, u32 n) { u32 i; if (!s) return; for (i = 0; i < n; i++) free(s[i].s.b); free(s); }

/* ---- the chart -------------------------------------------------------------------------- */

static u32 be32_at(const u8* d) { return ((u32)d[0] << 24) | ((u32)d[1] << 16) | ((u32)d[2] << 8) | d[3]; }

static void rd_s0(Rd* r, DatS0* s)
{
	u32 i;
	s16 nb;
	s->p0 = rdf(r); s->p1 = rdf(r); s->p2 = rdf(r);
	nb = (s16)rd16(r);
	if (nb < 0) { r->bad = true; return; }
	s->bpm = (DatBpm*)rdarray(r, (u32)nb, 8, sizeof *s->bpm);
	if (!s->bpm) return;
	for (i = 0; i < (u32)nb; i++) { s->bpm[i].time_ms = rd32(r); s->bpm[i].bpm = rd32(r); }
	s->bpm_n = (u32)nb;
	/* the timing lists, the names and t0..t6, as far as the section holds them */
	for (s->nlists = 0; s->nlists < 4; s->nlists++) if (!rd_list(r, &s->lists[s->nlists])) break;
	if (s->nlists == 4) {
		for (s->nnames = 0; s->nnames < 4; s->nnames++) {
			size_t at = r->p;
			u16 l;
			if (left(r) < 2) break;
			l = rd16(r);
			if (l > left(r)) { r->p = at; break; }
			rdbytes(r, l, &s->names[s->nnames]);
		}
	}
	if (s->nnames == 4 && left(r) >= 25) {
		s->has_t = true;
		s->t0 = rdf(r); s->t1 = rdf(r);
		s->t2 = rd32(r); s->t3 = rd32(r);
		s->t4 = rd8(r);
		s->t5 = rdf(r);
		s->t6 = rd32(r);
	}
}

static void w_s0(Wb* w, const DatS0* s)
{
	u32 i;
	wf(w, s->p0); wf(w, s->p1); wf(w, s->p2);
	w16(w, (u16)s->bpm_n);
	for (i = 0; i < s->bpm_n; i++) { w32(w, s->bpm[i].time_ms); w32(w, s->bpm[i].bpm); }
	for (i = 0; i < s->nlists; i++) w_list(w, &s->lists[i]);
	for (i = 0; i < s->nnames; i++) { w16(w, (u16)s->names[i].n); wdb(w, &s->names[i]); }
	if (s->has_t) {
		wf(w, s->t0); wf(w, s->t1);
		w32(w, s->t2); w32(w, s->t3);
		w8(w, s->t4);
		wf(w, s->t5);
		w32(w, s->t6);
	}
}

static void rd_s9(Rd* r, DatS9* s)
{
	u32 i, k, c;
	s->nA = rd32(r);
	if (r->bad || s->nA > left(r)) { r->bad = true; return; }
	s->A = (DatBytes*)calloc(s->nA ? s->nA : 1, sizeof *s->A);
	if (!s->A) { r->bad = true; return; }
	for (i = 0; i < s->nA && !r->bad; i++) rdbytes(r, rd8(r), &s->A[i]);
	s->nB = rd32(r);
	if (r->bad || s->nB > left(r)) { r->bad = true; return; }
	s->B = (DatBytes*)calloc(s->nB ? s->nB : 1, sizeof *s->B);
	if (!s->B) { r->bad = true; return; }
	for (i = 0; i < s->nB && !r->bad; i++) rdbytes(r, rd8(r), &s->B[i]);
	s->nobj = rd32(r);
	if (r->bad || (u64)s->nobj * 95 > left(r)) { r->bad = true; return; }
	s->obj = (DatObject*)calloc(s->nobj ? s->nobj : 1, sizeof *s->obj);
	if (!s->obj) { r->bad = true; return; }
	for (i = 0; i < s->nobj && !r->bad; i++) {
		DatObject* o = &s->obj[i];
		o->idA = rd32(r);
		o->idB = rd32(r);
		o->wire = rd8(r); o->pulse = rd8(r); o->nofade = rd8(r);
		for (k = 0; k < 16; k++) o->f[k] = rdf(r);
		o->nvis = rd32(r);
		o->vis = (DatKeyVis*)rdarray(r, o->nvis, 7, sizeof *o->vis);
		if (!o->vis) { o->nvis = 0; break; }
		for (c = 0; c < o->nvis; c++) { o->vis[c].time = rd32(r); o->vis[c].loop = rd8(r); o->vis[c].interp = rd8(r); o->vis[c].vis = rd8(r); }
		for (k = 0; k < 3; k++) {
			o->nvec[k] = rd32(r);
			o->vec[k] = (DatKeyVec*)rdarray(r, o->nvec[k], 18, sizeof *o->vec[k]);
			if (!o->vec[k]) { o->nvec[k] = 0; break; }
			for (c = 0; c < o->nvec[k]; c++) {
				DatKeyVec* v = &o->vec[k][c];
				v->time = rd32(r); v->loop = rd8(r); v->interp = rd8(r);
				v->v[0] = rdf(r); v->v[1] = rdf(r); v->v[2] = rdf(r);
			}
		}
		if (r->bad) break;
		o->ncol = rd32(r);
		o->col = (DatKeyCol*)rdarray(r, o->ncol, 10, sizeof *o->col);
		if (!o->col) { o->ncol = 0; break; }
		for (c = 0; c < o->ncol; c++) { o->col[c].time = rd32(r); o->col[c].loop = rd8(r); o->col[c].interp = rd8(r); o->col[c].rgba = rd32(r); }
	}
}

static void w_s9(Wb* w, const DatS9* s)
{
	u32 i, k, c;
	w32(w, s->nA);
	for (i = 0; i < s->nA; i++) { w8(w, (u8)s->A[i].n); wdb(w, &s->A[i]); }
	w32(w, s->nB);
	for (i = 0; i < s->nB; i++) { w8(w, (u8)s->B[i].n); wdb(w, &s->B[i]); }
	w32(w, s->nobj);
	for (i = 0; i < s->nobj; i++) {
		const DatObject* o = &s->obj[i];
		w32(w, o->idA);
		w32(w, o->idB);
		w8(w, o->wire); w8(w, o->pulse); w8(w, o->nofade);
		for (k = 0; k < 16; k++) wf(w, o->f[k]);
		w32(w, o->nvis);
		for (c = 0; c < o->nvis; c++) { w32(w, o->vis[c].time); w8(w, o->vis[c].loop); w8(w, o->vis[c].interp); w8(w, o->vis[c].vis); }
		for (k = 0; k < 3; k++) {
			w32(w, o->nvec[k]);
			for (c = 0; c < o->nvec[k]; c++) {
				const DatKeyVec* v = &o->vec[k][c];
				w32(w, v->time); w8(w, v->loop); w8(w, v->interp);
				wf(w, v->v[0]); wf(w, v->v[1]); wf(w, v->v[2]);
			}
		}
		w32(w, o->ncol);
		for (c = 0; c < o->ncol; c++) { w32(w, o->col[c].time); w8(w, o->col[c].loop); w8(w, o->col[c].interp); w32(w, o->col[c].rgba); }
	}
}

/* The extension area: u32 rel[k] (rel[0] = the table's size), then a block per
 * entry but the last (which is the area's size), each u32 count + records of
 * 5, 21, 2, 11 bytes.  Read as blocks only when they tile the area exactly. */
static void rd_ext(const u8* d, size_t from, size_t to, DatExtArea* e)
{
	static const u32 sz[4] = { 5, 21, 2, 11 };
	Rd r;
	u32 i, k, nb;
	memset(e, 0, sizeof *e);
	if (to <= from) return;
	e->present = true;
	r.d = d; r.p = from; r.end = to; r.bad = false;
	for (;;) {
		u32 head = rd32(&r);
		if (r.bad || head % 4 || head < 8 || head / 4 > 8 || head > to - from) break;
		e->nrel = head / 4;
		e->rel[0] = head;
		for (i = 1; i < e->nrel; i++) e->rel[i] = rd32(&r);
		nb = e->nrel - 1;
		if (r.bad || nb > 4 || e->rel[nb] != to - from) break;
		for (k = 0; k < nb; k++) {
			u32 n;
			Rd b;
			if (e->rel[k] > e->rel[k + 1]) break;
			b.d = d; b.p = from + e->rel[k]; b.end = from + e->rel[k + 1]; b.bad = false;
			n = rd32(&b);
			if (b.bad || (u64)n * sz[k] != left(&b)) break;
			if (k == 0) {
				e->x0 = (DatX0*)calloc(n ? n : 1, sizeof *e->x0);
				if (!e->x0) break;
				for (i = 0; i < n; i++) { e->x0[i].x = rd32(&b); e->x0[i].b = rd8(&b); }
				e->n0 = n;
			} else if (k == 1) {
				e->x1 = (DatX1*)calloc(n ? n : 1, sizeof *e->x1);
				if (!e->x1) break;
				for (i = 0; i < n; i++) { u32 c; e->x1[i].b = rd8(&b); for (c = 0; c < 5; c++) e->x1[i].c[c] = rd32(&b); }
				e->n1 = n;
			} else if (k == 2) {
				e->x2 = (s16*)calloc(n ? n : 1, sizeof *e->x2);
				if (!e->x2) break;
				for (i = 0; i < n; i++) e->x2[i] = (s16)rd16(&b);
				e->n2 = n;
			} else {
				e->x3 = (DatX3*)calloc(n ? n : 1, sizeof *e->x3);
				if (!e->x3) break;
				for (i = 0; i < n; i++) { e->x3[i].b = rd8(&b); e->x3[i].x = rd32(&b); e->x3[i].y = rdf(&b); e->x3[i].c = rd8(&b); e->x3[i].d = rd8(&b); }
				e->n3 = n;
			}
		}
		if (k < nb) break;
		/* the table must name the blocks in order, each right after the one before */
		if (e->rel[0] != 4 * e->nrel) break;
		e->blocks = true;
		return;
	}
	/* not blocks: kept as bytes */
	free(e->x0); free(e->x1); free(e->x2); free(e->x3);
	e->x0 = NULL; e->x1 = NULL; e->x2 = NULL; e->x3 = NULL;
	e->n0 = e->n1 = e->n2 = e->n3 = 0;
	e->nrel = 0;
	e->blocks = false;
	e->raw.n = (u32)(to - from);
	e->raw.b = (u8*)malloc(e->raw.n);
	if (e->raw.b) memcpy(e->raw.b, d + from, e->raw.n);
	else e->raw.n = 0;
}

static void w_ext(Wb* w, const DatExtArea* e)
{
	size_t base = w->n;
	u32 i, k, nb;
	if (!e->present) return;
	if (!e->blocks) { wdb(w, &e->raw); return; }
	nb = e->nrel - 1;
	for (i = 0; i < e->nrel; i++) w32(w, 0);
	for (k = 0; k < nb; k++) {
		put32_at(w, base + 4 * k, (u32)(w->n - base));
		if (k == 0) { w32(w, e->n0); for (i = 0; i < e->n0; i++) { w32(w, e->x0[i].x); w8(w, e->x0[i].b); } }
		else if (k == 1) { w32(w, e->n1); for (i = 0; i < e->n1; i++) { u32 c; w8(w, e->x1[i].b); for (c = 0; c < 5; c++) w32(w, e->x1[i].c[c]); } }
		else if (k == 2) { w32(w, e->n2); for (i = 0; i < e->n2; i++) w16(w, (u16)e->x2[i]); }
		else { w32(w, e->n3); for (i = 0; i < e->n3; i++) { w8(w, e->x3[i].b); w32(w, e->x3[i].x); wf(w, e->x3[i].y); w8(w, e->x3[i].c); w8(w, e->x3[i].d); } }
	}
	put32_at(w, base + 4 * nb, (u32)(w->n - base));
}

const char* dat_chart_read(const u8* d, size_t n, DatChart* c, char* err, size_t err_n)
{
	u32 offs[10], i, sec;
	size_t end9;
	const char* why = NULL;
	memset(c, 0, sizeof *c);
	if (err && err_n) err[0] = '\0';
#define FAIL(m) do { why = (m); goto fail; } while (0)
	if (n < 44) FAIL("shorter than a chart header");
	for (i = 0; i < 10; i++) offs[i] = be32_at(d + 4 * i);
	c->header = offs[0];
	if (c->header == 44) {
		c->end9 = be32_at(d + 40);
	} else if (c->header == 52 && n >= 52) {
		c->ver_ptr = be32_at(d + 40);
		c->end9 = be32_at(d + 44);
		c->version = be32_at(d + 48);
		if (c->ver_ptr != 48) FAIL("the version pointer is not 48");
	} else {
		FAIL("not a chart (unknown header size)");
	}
	for (i = 0; i < 10; i++) {
		if (offs[i] > n || offs[i] < c->header) FAIL("a section offset lies outside the file");
		if (i && offs[i] < offs[i - 1]) FAIL("the section offsets are not in order");
	}
	end9 = c->end9;
	if (end9 < offs[9] || end9 > n) FAIL("the end of section 9 lies outside the file");
	if (offs[0] != c->header) FAIL("section 0 does not follow the header");

	for (sec = 0; sec < 10; sec++) {
		Rd r;
		u32 k;
		r.d = d;
		r.p = offs[sec];
		r.end = sec < 9 ? offs[sec + 1] : end9;
		r.bad = false;
		switch (sec) {
		case 0:
			rd_s0(&r, &c->s0);
			break;
		case 1:
			c->n1 = rd32(&r);
			c->s1 = (DatS1*)rdarray(&r, c->n1, 8, sizeof *c->s1);
			if (!c->s1) { c->n1 = 0; break; }
			for (k = 0; k < c->n1; k++) { c->s1[k].time = rd32(&r); c->s1[k].value = rdf(&r); }
			break;
		case 2:
			c->n2 = rd32(&r);
			c->s2 = (DatRailPt*)rdarray(&r, c->n2, 16, sizeof *c->s2);
			if (!c->s2) { c->n2 = 0; break; }
			for (k = 0; k < c->n2; k++) { c->s2[k].time = rd32(&r); c->s2[k].x = rdf(&r); c->s2[k].y = rdf(&r); c->s2[k].z = rdf(&r); }
			break;
		case 3:
			c->strs = rd_strs(&r, &c->nstr);
			if (r.bad) break;
			c->nnotes = rd32(&r);
			c->notes = (DatNote*)rdarray(&r, c->nnotes, NOTE_BYTES, sizeof *c->notes);
			if (!c->notes) { c->nnotes = 0; break; }
			for (k = 0; k < c->nnotes; k++) rd_note(&r, &c->notes[k]);
			break;
		case 4:
			c->n4 = rd32(&r);
			c->s4 = (DatCamKey*)rdarray(&r, c->n4, KEY_BYTES, sizeof *c->s4);
			if (!c->s4) { c->n4 = 0; break; }
			for (k = 0; k < c->n4; k++) {
				DatCamKey* q = &c->s4[k];
				u32 j;
				q->time_ms = rd32(&r);
				q->place = rd8(&r); q->interp = rd8(&r);
				q->dist = rdf(&r); q->yaw = rdf(&r); q->elev = rdf(&r);
				for (j = 0; j < 3; j++) q->off[j] = rdf(&r);
				q->persp = rd8(&r);
				for (j = 0; j < 7; j++) q->e[j] = rdf(&r);
			}
			break;
		case 5:
			c->n5 = rd32(&r);
			c->s5 = (DatS5*)rdarray(&r, c->n5, 44, sizeof *c->s5);
			if (!c->s5) { c->n5 = 0; break; }
			for (k = 0; k < c->n5; k++) {
				DatS5* q = &c->s5[k];
				u32 j;
				q->time = rd32(&r); q->a = rd32(&r); q->mode = rd32(&r); q->res = rd32(&r); q->rgba = rd32(&r);
				for (j = 0; j < 5; j++) q->f[j] = rdf(&r);
				q->d = rd32(&r);
			}
			break;
		case 6:
			c->n6 = rd32(&r);
			c->s6 = (DatS6*)rdarray(&r, c->n6, 12, sizeof *c->s6);
			if (!c->s6) { c->n6 = 0; break; }
			for (k = 0; k < c->n6; k++) { c->s6[k].time = rd32(&r); c->s6[k].kind = rd32(&r); c->s6[k].rgba = rd32(&r); }
			break;
		case 7:
			keep_rest(&r, &c->s7);                  /* the whole section, as it is */
			break;
		case 8:
			c->n8 = rd32(&r);
			c->s8 = (DatS8*)rdarray(&r, c->n8, 22, sizeof *c->s8);
			if (!c->s8) { c->n8 = 0; break; }
			for (k = 0; k < c->n8; k++) {
				DatS8* q = &c->s8[k];
				u32 j;
				q->time = rd32(&r);
				for (j = 0; j < 4; j++) q->c[j] = rd32(&r);
				q->lerp = rd8(&r); q->pulse = rd8(&r);
			}
			break;
		case 9:
			rd_s9(&r, &c->s9);
			break;
		}
		if (r.bad) {
			if (err && err_n) snprintf(err, err_n, "section %u does not read (at byte %lu of %lu..%lu)", (unsigned)sec,
			                           (unsigned long)r.p, (unsigned long)offs[sec], (unsigned long)r.end);
			FAIL("a section does not read");
		}
		keep_rest(&r, &c->rest[sec]);
	}
	rd_ext(d, end9, n, &c->ext);
	if (c->ext.present && !c->ext.blocks && !c->ext.raw.b) FAIL("out of memory");
	return NULL;
#undef FAIL
fail:
	dat_chart_free(c);
	return why;
}

/* the sections into w, the offsets recorded */
static void w_chart(Wb* w, const DatChart* c, u32 offs[12])
{
	u32 sec, k;
	size_t h = c->header == 44 ? 44 : 52;
	for (k = 0; k < h; k++) w8(w, 0);
	for (sec = 0; sec < 10; sec++) {
		offs[sec] = (u32)w->n;
		switch (sec) {
		case 0: w_s0(w, &c->s0); break;
		case 1: w32(w, c->n1); for (k = 0; k < c->n1; k++) { w32(w, c->s1[k].time); wf(w, c->s1[k].value); } break;
		case 2: w32(w, c->n2); for (k = 0; k < c->n2; k++) { w32(w, c->s2[k].time); wf(w, c->s2[k].x); wf(w, c->s2[k].y); wf(w, c->s2[k].z); } break;
		case 3:
			w_strs(w, c->strs, c->nstr);
			w32(w, c->nnotes);
			for (k = 0; k < c->nnotes; k++) w_note(w, &c->notes[k]);
			break;
		case 4:
			w32(w, c->n4);
			for (k = 0; k < c->n4; k++) {
				const DatCamKey* q = &c->s4[k];
				u32 j;
				w32(w, q->time_ms); w8(w, q->place); w8(w, q->interp);
				wf(w, q->dist); wf(w, q->yaw); wf(w, q->elev);
				for (j = 0; j < 3; j++) wf(w, q->off[j]);
				w8(w, q->persp);
				for (j = 0; j < 7; j++) wf(w, q->e[j]);
			}
			break;
		case 5:
			w32(w, c->n5);
			for (k = 0; k < c->n5; k++) {
				const DatS5* q = &c->s5[k];
				u32 j;
				w32(w, q->time); w32(w, q->a); w32(w, q->mode); w32(w, q->res); w32(w, q->rgba);
				for (j = 0; j < 5; j++) wf(w, q->f[j]);
				w32(w, q->d);
			}
			break;
		case 6: w32(w, c->n6); for (k = 0; k < c->n6; k++) { w32(w, c->s6[k].time); w32(w, c->s6[k].kind); w32(w, c->s6[k].rgba); } break;
		case 7: wdb(w, &c->s7); break;
		case 8:
			w32(w, c->n8);
			for (k = 0; k < c->n8; k++) {
				const DatS8* q = &c->s8[k];
				u32 j;
				w32(w, q->time);
				for (j = 0; j < 4; j++) w32(w, q->c[j]);
				w8(w, q->lerp); w8(w, q->pulse);
			}
			break;
		case 9: w_s9(w, &c->s9); break;
		}
		wdb(w, &c->rest[sec]);
	}
	offs[10] = (u32)w->n;
	w_ext(w, &c->ext);
	offs[11] = (u32)w->n;
	/* the header: the offsets, then (52) the version pointer, the end of section 9, the version;
	 * (44) the end of section 9 */
	for (k = 0; k < 10; k++) put32_at(w, 4 * k, offs[k]);
	if (h == 44) {
		put32_at(w, 40, offs[10]);
	} else {
		put32_at(w, 40, 48);
		put32_at(w, 44, offs[10]);
		put32_at(w, 48, c->version);
	}
}

u8* dat_chart_write(const DatChart* c, size_t* n)
{
	Wb w;
	u32 offs[12];
	memset(&w, 0, sizeof w);
	w_chart(&w, c, offs);
	if (w.oom) { free(w.b); *n = 0; return NULL; }
	*n = w.n;
	return w.b;
}

void dat_chart_layout(const DatChart* c, u32 offs[12])
{
	Wb w;
	memset(&w, 0, sizeof w);
	w_chart(&w, c, offs);
	free(w.b);
}

static void free_s9(DatS9* s)
{
	u32 i, k;
	if (s->A) { for (i = 0; i < s->nA; i++) free(s->A[i].b); free(s->A); }
	if (s->B) { for (i = 0; i < s->nB; i++) free(s->B[i].b); free(s->B); }
	if (s->obj) {
		for (i = 0; i < s->nobj; i++) {
			free(s->obj[i].vis);
			for (k = 0; k < 3; k++) free(s->obj[i].vec[k]);
			free(s->obj[i].col);
		}
		free(s->obj);
	}
	memset(s, 0, sizeof *s);
}

void dat_chart_free(DatChart* c)
{
	u32 i;
	if (!c) return;
	free(c->s0.bpm);
	for (i = 0; i < 4; i++) { free_list(&c->s0.lists[i]); free_bytes(&c->s0.names[i]); }
	free(c->s1); free(c->s2); free(c->notes); free(c->s4); free(c->s5); free(c->s6); free(c->s8);
	free_strs(c->strs, c->nstr);
	free_bytes(&c->s7);
	free_s9(&c->s9);
	free(c->ext.x0); free(c->ext.x1); free(c->ext.x2); free(c->ext.x3);
	free_bytes(&c->ext.raw);
	for (i = 0; i < 10; i++) free_bytes(&c->rest[i]);
	memset(c, 0, sizeof *c);
}

/* ---- the sidecar ---------------------------------------------------------------------- */

static void free_lane(DatLane* l)
{
	u32 k;
	for (k = 0; k < 4; k++) free_list(&l->lists[k]);
	free_strs(l->strs, l->nstr);
	free(l->notes);
	memset(l, 0, sizeof *l);
}

static void free_block(DatSideBlock* b)
{
	free_lane(&b->lane);
	free(b->b3);
	free_bytes(&b->raw);
	free_bytes(&b->rest);
}

/* one block's body [from, to) */
static bool rd_block(const u8* d, size_t from, size_t to, DatSideBlock* b)
{
	Rd r;
	u32 k;
	r.d = d; r.p = from; r.end = to; r.bad = false;
	if (b->tag == 2) {
		DatLane* l = &b->lane;
		l->slot = rd8(&r);
		for (k = 0; k < 4 && !r.bad; k++) if (!rd_list(&r, &l->lists[k])) r.bad = true;
		if (!r.bad) l->strs = rd_strs(&r, &l->nstr);
		if (!r.bad) {
			l->nnotes = rd32(&r);
			l->notes = (DatNote*)rdarray(&r, l->nnotes, NOTE_BYTES, sizeof *l->notes);
			if (!l->notes) l->nnotes = 0;
			else for (k = 0; k < l->nnotes; k++) rd_note(&r, &l->notes[k]);
		}
	} else if (b->tag == 3) {
		b->n3 = rd32(&r);
		if (!r.bad && b->n3 <= left(&r)) {
			b->b3 = (u8*)malloc(b->n3 ? b->n3 : 1);
			if (!b->b3) r.bad = true;
			else { memcpy(b->b3, d + r.p, b->n3); r.p += b->n3; }
		} else {
			r.bad = true;
		}
	} else {
		r.bad = true;
	}
	if (r.bad) return false;
	keep_rest(&r, &b->rest);
	return !r.bad;
}

const char* dat_sidecar_read(const u8* d, size_t n, DatSidecar* s)
{
	size_t o = 0;
	u32 cap = 0;
	memset(s, 0, sizeof *s);
	while (o + 5 <= n) {
		u8 tag = d[o];
		size_t sz = be32_at(d + o + 1), body = sz;
		bool overstated = false;
		DatSideBlock* b;
		if (sz > n - o - 5) {
			/* a size past the end: the shipped tag 3 (4 n + 1 for 4 + n bytes) reads to the end of the file;
			 * anything else is kept in the tail */
			if (tag != 3) break;
			overstated = true;
			body = n - o - 5;
		}
		if (s->n == cap) {
			DatSideBlock* nb = (DatSideBlock*)realloc(s->b, (cap ? cap * 2 : 4) * sizeof *nb);
			if (!nb) { dat_sidecar_free(s); return "out of memory"; }
			s->b = nb;
			cap = cap ? cap * 2 : 4;
		}
		b = &s->b[s->n++];
		memset(b, 0, sizeof *b);
		b->tag = tag;
		b->parsed = rd_block(d, o + 5, o + 5 + body, b);
		if (overstated) {
			if (!b->parsed) {                               /* not the shipped shape: back to the tail */
				free_block(b);
				s->n--;
				break;
			}
			/* the block is its 4 + n bytes; what follows (the 0 that ends the list) is the tail */
			b->size_kept = true;
			b->size = (u32)sz;
			o = n - b->rest.n;
			free_bytes(&b->rest);
			break;
		}
		if (!b->parsed) {
			free_lane(&b->lane);
			free(b->b3); b->b3 = NULL; b->n3 = 0;
			free_bytes(&b->rest);
			b->raw.n = (u32)sz;
			b->raw.b = (u8*)malloc(sz ? sz : 1);
			if (!b->raw.b) { dat_sidecar_free(s); return "out of memory"; }
			memcpy(b->raw.b, d + o + 5, sz);
		}
		o += 5 + sz;
	}
	if (o < n) {
		s->tail.n = (u32)(n - o);
		s->tail.b = (u8*)malloc(s->tail.n);
		if (!s->tail.b) { dat_sidecar_free(s); return "out of memory"; }
		memcpy(s->tail.b, d + o, s->tail.n);
	}
	return NULL;
}

u8* dat_sidecar_write(const DatSidecar* s, size_t* n)
{
	Wb w;
	u32 i, k;
	memset(&w, 0, sizeof w);
	for (i = 0; i < s->n; i++) {
		const DatSideBlock* b = &s->b[i];
		size_t at;
		w8(&w, b->tag);
		at = w.n;
		w32(&w, 0);
		if (!b->parsed) {
			wdb(&w, &b->raw);
		} else if (b->tag == 2) {
			const DatLane* l = &b->lane;
			w8(&w, l->slot);
			for (k = 0; k < 4; k++) w_list(&w, &l->lists[k]);
			w_strs(&w, l->strs, l->nstr);
			w32(&w, l->nnotes);
			for (k = 0; k < l->nnotes; k++) w_note(&w, &l->notes[k]);
			wdb(&w, &b->rest);
		} else {
			w32(&w, b->n3);
			wbytes(&w, b->b3, b->n3);
			wdb(&w, &b->rest);
		}
		put32_at(&w, at, b->size_kept ? b->size : (u32)(w.n - at - 4));
	}
	wdb(&w, &s->tail);
	if (w.oom) { free(w.b); *n = 0; return NULL; }
	*n = w.n;
	return w.b;
}

void dat_sidecar_free(DatSidecar* s)
{
	u32 i;
	if (!s) return;
	for (i = 0; i < s->n; i++) free_block(&s->b[i]);
	free(s->b);
	free_bytes(&s->tail);
	memset(s, 0, sizeof *s);
}

/* ---- the visibility bitmap --------------------------------------------------------------- */

const char* dat_clip_read(const u8* d, size_t n, DatClip* c)
{
	memset(c, 0, sizeof *c);
	if (n >= 8) {
		u32 a = be32_at(d), f = be32_at(d + 4);
		u64 need = 8 + (u64)a * f;
		if (need <= n) {
			size_t k = (size_t)((u64)a * f);
			c->parsed = true;
			c->objects = a;
			c->frames = f;
			c->bits = (u8*)malloc(k ? k : 1);
			if (!c->bits) return "out of memory";
			memcpy(c->bits, d + 8, k);
			if (n > need) {
				c->rest.n = (u32)(n - need);
				c->rest.b = (u8*)malloc(c->rest.n);
				if (!c->rest.b) { dat_clip_free(c); return "out of memory"; }
				memcpy(c->rest.b, d + need, c->rest.n);
			}
			return NULL;
		}
	}
	c->raw.n = (u32)n;
	c->raw.b = (u8*)malloc(n ? n : 1);
	if (!c->raw.b) return "out of memory";
	memcpy(c->raw.b, d, n);
	return NULL;
}

u8* dat_clip_write(const DatClip* c, size_t* n)
{
	Wb w;
	memset(&w, 0, sizeof w);
	if (c->parsed) {
		w32(&w, c->objects);
		w32(&w, c->frames);
		wbytes(&w, c->bits, (size_t)c->objects * c->frames);
		wdb(&w, &c->rest);
	} else {
		wdb(&w, &c->raw);
	}
	if (w.oom) { free(w.b); *n = 0; return NULL; }
	*n = w.n;
	if (!w.b) w.b = (u8*)malloc(1);
	return w.b;
}

void dat_clip_free(DatClip* c)
{
	if (!c) return;
	free(c->bits);
	free_bytes(&c->rest);
	free_bytes(&c->raw);
	memset(c, 0, sizeof *c);
}
