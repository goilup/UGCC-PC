/*
 * tumo.c -- the games' stage model, lossless (tumo.h).
 */
#include <math.h>
#include <stdlib.h>
#include <string.h>

#include "tumo.h"

#define TM_MAX_COUNT (1u << 24)

typedef struct { const u8* d; size_t n, p; bool bad; } Rd;

static bool need(Rd* r, size_t k) { if (r->bad || r->p + k > r->n) { r->bad = true; return false; } return true; }
static u32 rd32(Rd* r)
{
	u32 v;
	if (!need(r, 4)) return 0;
	v = ((u32)r->d[r->p] << 24) | ((u32)r->d[r->p + 1] << 16) | ((u32)r->d[r->p + 2] << 8) | r->d[r->p + 3];
	r->p += 4;
	return v;
}

static void* zalloc(size_t n) { return calloc(n ? n : 1, 1); }

static void object_free(TmObject* o)
{
	u32 k;
	for (k = 0; k < o->ntex; k++) free(o->tex[k]);
	free(o->tex);
	free(o->v);
	for (k = 0; k < o->nlayers; k++) { free(o->layers[k].corners); free(o->layers[k].c); }
	free(o->layers);
	free(o->edges);
	free(o->nodes);
	memset(o, 0, sizeof *o);
}

void tumo_free(TumoFile* t)
{
	u32 i;
	for (i = 0; i < t->nobj; i++) object_free(&t->obj[i]);
	free(t->obj);
	memset(t, 0, sizeof *t);
}

/* a node's extent: name, parent, children, weights, 12 floats */
static bool skip_node(Rd* r)
{
	u32 n;
	if (!need(r, 1)) return false;
	n = r->d[r->p];
	r->p += 1;
	if (!need(r, n)) return false;
	r->p += n;
	rd32(r);
	n = rd32(r);
	if (n > TM_MAX_COUNT || !need(r, (size_t)n * 4)) return false;
	r->p += (size_t)n * 4;
	n = rd32(r);
	if (n > TM_MAX_COUNT || !need(r, (size_t)n * 8)) return false;
	r->p += (size_t)n * 8;
	if (!need(r, 48)) return false;
	r->p += 48;
	return !r->bad;
}

const char* tumo_read(const u8* d, size_t n, TumoFile* out)
{
	Rd r;
	u32 i, k, f;
	memset(out, 0, sizeof *out);
	r.d = d; r.n = n; r.p = 0; r.bad = false;
	out->nobj = rd32(&r);
	if (r.bad || out->nobj > 4096) { out->nobj = 0; return "not a model"; }
	out->obj = (TmObject*)zalloc(out->nobj * sizeof *out->obj);
	if (!out->obj) { out->nobj = 0; return "out of memory"; }
	for (i = 0; i < out->nobj; i++) {
		TmObject* o = &out->obj[i];
		o->ntex = rd32(&r);
		if (o->ntex > 256) goto bad;
		o->tex = (u8**)zalloc(o->ntex * sizeof *o->tex);
		if (!o->tex) goto oom;
		for (k = 0; k < o->ntex; k++) {
			u32 l;
			if (!need(&r, 1)) goto bad;
			l = d[r.p];
			if (!need(&r, 1 + (size_t)l)) goto bad;
			o->tex[k] = (u8*)malloc(1 + (size_t)l);
			if (!o->tex[k]) goto oom;
			memcpy(o->tex[k], d + r.p, 1 + (size_t)l);
			r.p += 1 + (size_t)l;
		}
		o->nv = rd32(&r);
		if (o->nv > TM_MAX_COUNT || !need(&r, (size_t)o->nv * 12)) goto bad;
		o->v = (u32*)zalloc((size_t)o->nv * 12);
		if (!o->v) goto oom;
		for (k = 0; k < o->nv * 3; k++) o->v[k] = rd32(&r);
		for (k = 0; k < 8; k++) o->box[k] = rd32(&r);
		o->nlayers = rd32(&r);
		if (o->nlayers > 4096) goto bad;
		o->layers = (TmLayer*)zalloc(o->nlayers * sizeof *o->layers);
		if (!o->layers) goto oom;
		for (k = 0; k < o->nlayers; k++) {
			TmLayer* L = &o->layers[k];
			size_t save, total = 0;
			L->mode = (s32)rd32(&r);
			L->texture_no = (s32)rd32(&r);
			L->index_count = (s32)rd32(&r);
			L->nfaces = rd32(&r);
			if (L->nfaces > TM_MAX_COUNT) goto bad;
			/* the corners first counted, then read */
			save = r.p;
			for (f = 0; f < L->nfaces; f++) {
				u32 c = rd32(&r);
				if (c > 4096 || !need(&r, (size_t)c * 12)) goto bad;
				r.p += (size_t)c * 12;
				total += c;
			}
			if (total > TM_MAX_COUNT) goto bad;
			r.p = save;
			L->corners = (u32*)zalloc(L->nfaces * sizeof *L->corners);
			L->c = (TmCorner*)zalloc(total * sizeof *L->c);
			if (!L->corners || !L->c) goto oom;
			L->ncorners = (u32)total;
			total = 0;
			for (f = 0; f < L->nfaces; f++) {
				u32 c = rd32(&r), j;
				L->corners[f] = c;
				for (j = 0; j < c; j++, total++) {
					L->c[total].v = (s32)rd32(&r);
					L->c[total].u = rd32(&r);
					L->c[total].w = rd32(&r);
				}
			}
		}
		o->nedges = rd32(&r);
		if (o->nedges > TM_MAX_COUNT || !need(&r, (size_t)o->nedges * 8)) goto bad;
		o->edges = (s32*)zalloc((size_t)o->nedges * 8);
		if (!o->edges) goto oom;
		for (k = 0; k < o->nedges * 2; k++) o->edges[k] = (s32)rd32(&r);
		o->nnodes = rd32(&r);
		if (o->nnodes > 4096) goto bad;
		{
			size_t from = r.p;
			for (k = 0; k < o->nnodes; k++) if (!skip_node(&r)) goto bad;
			o->nodes_n = (u32)(r.p - from);
			o->nodes = (u8*)zalloc(o->nodes_n);
			if (!o->nodes) goto oom;
			memcpy(o->nodes, d + from, o->nodes_n);
		}
		if (r.bad) goto bad;
	}
	if (r.p != n) { tumo_free(out); return "bytes past the last object"; }
	return NULL;
bad:
	tumo_free(out);
	return "truncated or not a model";
oom:
	tumo_free(out);
	return "out of memory";
}

typedef struct { u8* b; size_t n, cap; bool bad; } Wr;

static void put(Wr* w, const void* p, size_t n)
{
	if (w->bad) return;
	if (w->n + n > w->cap) {
		size_t cap = (w->n + n) * 2 + 1024;
		u8* nb = (u8*)realloc(w->b, cap);
		if (!nb) { w->bad = true; return; }
		w->b = nb;
		w->cap = cap;
	}
	memcpy(w->b + w->n, p, n);
	w->n += n;
}

static void put32(Wr* w, u32 v)
{
	u8 b[4];
	b[0] = (u8)(v >> 24); b[1] = (u8)(v >> 16); b[2] = (u8)(v >> 8); b[3] = (u8)v;
	put(w, b, 4);
}

u8* tumo_write(const TumoFile* t, size_t* n)
{
	Wr w = { NULL, 0, 0, false };
	u32 i, k, f;
	put32(&w, t->nobj);
	for (i = 0; i < t->nobj; i++) {
		const TmObject* o = &t->obj[i];
		size_t at = 0;
		put32(&w, o->ntex);
		for (k = 0; k < o->ntex; k++) put(&w, o->tex[k], 1 + (size_t)o->tex[k][0]);
		put32(&w, o->nv);
		for (k = 0; k < o->nv * 3; k++) put32(&w, o->v[k]);
		for (k = 0; k < 8; k++) put32(&w, o->box[k]);
		put32(&w, o->nlayers);
		for (k = 0; k < o->nlayers; k++) {
			const TmLayer* L = &o->layers[k];
			put32(&w, (u32)L->mode);
			put32(&w, (u32)L->texture_no);
			put32(&w, (u32)L->index_count);
			put32(&w, L->nfaces);
			at = 0;
			for (f = 0; f < L->nfaces; f++) {
				u32 j;
				put32(&w, L->corners[f]);
				for (j = 0; j < L->corners[f] && at < L->ncorners; j++, at++) {
					put32(&w, (u32)L->c[at].v);
					put32(&w, L->c[at].u);
					put32(&w, L->c[at].w);
				}
			}
		}
		put32(&w, o->nedges);
		for (k = 0; k < o->nedges * 2; k++) put32(&w, (u32)o->edges[k]);
		put32(&w, o->nnodes);
		if (o->nodes_n) put(&w, o->nodes, o->nodes_n);
	}
	if (w.bad) { free(w.b); return NULL; }
	*n = w.n;
	return w.b;
}

static u32 fbits(float f) { u32 u; memcpy(&u, &f, 4); return u; }

/* the unique undirected edges, in the order the faces give them */
typedef struct { u64* k; u32 cap, n; } EdgeSet;

static bool edge_add(EdgeSet* s, u32 a, u32 b)
{
	u64 key = a < b ? ((u64)a << 32) | b : ((u64)b << 32) | a, h;
	u32 i;
	if (a == b) return false;
	if (s->n * 2 + 2 > s->cap) {
		EdgeSet t;
		u32 j;
		t.cap = s->cap ? s->cap * 2 : 1024;
		t.n = 0;
		t.k = (u64*)malloc((size_t)t.cap * sizeof *t.k);
		if (!t.k) return false;
		memset(t.k, 0xff, (size_t)t.cap * sizeof *t.k);
		for (j = 0; j < s->cap; j++) if (s->k[j] != ~(u64)0) edge_add(&t, (u32)(s->k[j] >> 32), (u32)s->k[j]);
		free(s->k);
		*s = t;
	}
	h = key * 0x9E3779B97F4A7C15ull;
	for (i = (u32)(h >> 40) % s->cap; s->k[i] != ~(u64)0; i = (i + 1) % s->cap) if (s->k[i] == key) return false;
	s->k[i] = key;
	s->n++;
	return true;
}

bool tumo_from_mesh(const float* xyz, u32 nv, const u32* tris, u32 ntris, const u32* lines, u32 nlines, TumoFile* out)
{
	TmObject* o;
	EdgeSet es = { NULL, 0, 0 };
	s32* edges = NULL;
	u32 ne = 0, cap = 0, i, k, L = 0;
	float mn[3] = { 0, 0, 0 }, mx[3] = { 0, 0, 0 };
	memset(out, 0, sizeof *out);
	out->obj = (TmObject*)zalloc(sizeof *out->obj);
	if (!out->obj) return false;
	out->nobj = 1;
	o = &out->obj[0];
	o->nv = nv;
	o->v = (u32*)zalloc((size_t)nv * 12);
	o->nlayers = (ntris ? 1u : 0u) + (nlines ? 1u : 0u);
	o->layers = (TmLayer*)zalloc(o->nlayers * sizeof *o->layers);
	if (!o->v || !o->layers) { tumo_free(out); return false; }
	for (i = 0; i < nv; i++)
		for (k = 0; k < 3; k++) {
			float f = xyz[i * 3 + k];
			o->v[i * 3 + k] = fbits(f);
			if (i == 0 || f < mn[k]) mn[k] = f;
			if (i == 0 || f > mx[k]) mx[k] = f;
		}
	for (k = 0; k < 3; k++) { o->box[k] = fbits(mx[k]); o->box[4 + k] = fbits(mn[k]); }
	o->box[3] = fbits(sqrtf(mx[0] * mx[0] + mx[1] * mx[1] + mx[2] * mx[2]));
	o->box[7] = fbits(sqrtf(mn[0] * mn[0] + mn[1] * mn[1] + mn[2] * mn[2]));
	for (int pass = 0; pass < 2; pass++) {
		const u32* idx = pass == 0 ? tris : lines;
		u32 nf = pass == 0 ? ntris : nlines, per = pass == 0 ? 3 : 2;
		TmLayer* ly;
		if (!nf) continue;
		ly = &o->layers[L++];
		ly->mode = pass;
		ly->texture_no = -1;
		ly->index_count = (s32)(nf * per);
		ly->nfaces = nf;
		ly->ncorners = nf * per;
		ly->corners = (u32*)zalloc(nf * sizeof *ly->corners);
		ly->c = (TmCorner*)zalloc((size_t)ly->ncorners * sizeof *ly->c);
		if (!ly->corners || !ly->c) { free(es.k); free(edges); tumo_free(out); return false; }
		for (i = 0; i < nf; i++) {
			ly->corners[i] = per;
			for (k = 0; k < per; k++) ly->c[i * per + k].v = (s32)idx[i * per + k];
			for (k = 0; k < per; k++) {
				u32 a = idx[i * per + k], b = idx[i * per + (k + 1) % per];
				if (per == 2 && k == 1) break;
				if (edge_add(&es, a, b)) {
					if (ne == cap) {
						s32* q;
						cap = cap ? cap * 2 : 1024;
						q = (s32*)realloc(edges, (size_t)cap * 8);
						if (!q) { free(es.k); free(edges); tumo_free(out); return false; }
						edges = q;
					}
					edges[ne * 2] = (s32)a;
					edges[ne * 2 + 1] = (s32)b;
					ne++;
				}
			}
		}
	}
	free(es.k);
	o->edges = edges ? edges : (s32*)zalloc(8);
	o->nedges = ne;
	return o->edges != NULL;
}

void tumo_stats(const TumoFile* t, TumoStats* s)
{
	u32 i, k, f;
	memset(s, 0, sizeof *s);
	s->objects = t->nobj;
	for (i = 0; i < t->nobj; i++) {
		const TmObject* o = &t->obj[i];
		s->vertices += o->nv;
		if (o->nv > s->max_object_vertices) s->max_object_vertices = o->nv;
		s->edges += o->nedges;
		s->textures += o->ntex;
		s->nodes += o->nnodes;
		for (k = 0; k < o->nlayers; k++) {
			const TmLayer* L = &o->layers[k];
			for (f = 0; f < L->nfaces; f++) {
				if (L->mode == 0 && L->corners[f] == 3) s->triangles += 1;
				else if (L->mode == 0 && L->corners[f] == 4) s->triangles += 2;
				else if (L->mode == 1 && L->corners[f] == 2) s->segments += 1;
			}
		}
	}
}
