/*
 * stage.c -- implements stage.h.  The evaluation (key search, matrices,
 * colour, visibility, hue, background, fog) is wwp3ds src/render_stage.c's
 * portable half, function for function; the readers replace its .wstg2 /
 * .wmdl sidecars (tools/stage_export.py, tumo2wmdl.py) with the originals.
 */
#include <math.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#include "gz.h"
#include "stage.h"
#include "ufile.h"

#define STAGE_FADE_MS      250.0f       /* ch0's cross-fade window */
#define STAGE_END_FADE_MS  100.0f       /* the fade after p2 */
#define STAGE_HUE_S_C1     0.5f
#define STAGE_HUE_S_C2     0.5f
#define STAGE_HUE_V_C1     0.6f
#define STAGE_HUE_V_C2     0.4f
#define STAGE_BG_MIX_G     0.25f
#define STAGE_DEG2RAD      0.017453292519943295f
#define STAGE_MAX_FILE     (64u << 20)
#define CACHE_NO_T         ((s32)0x80000000)

/* ---- reading ------------------------------------------------------------------------ */

static u32 be32(const u8* p) { return ((u32)p[0] << 24) | ((u32)p[1] << 16) | ((u32)p[2] << 8) | p[3]; }
static u32 be16(const u8* p) { return ((u32)p[0] << 8) | p[1]; }
static float bef(const u8* p) { u32 u = be32(p); float f; memcpy(&f, &u, 4); return f; }

typedef struct {
	const u8* d;
	size_t    n, p;
	bool      bad;
} Rd;

static bool need(Rd* r, size_t k) { if (r->bad || r->p + k > r->n) { r->bad = true; return false; } return true; }
static u32 rd32(Rd* r) { u32 v; if (!need(r, 4)) return 0; v = be32(r->d + r->p); r->p += 4; return v; }
static u32 rd16(Rd* r) { u32 v; if (!need(r, 2)) return 0; v = be16(r->d + r->p); r->p += 2; return v; }
static u32 rd8(Rd* r) { if (!need(r, 1)) return 0; return r->d[r->p++]; }
static float rdf(Rd* r) { float v; if (!need(r, 4)) return 0.0f; v = bef(r->d + r->p); r->p += 4; return v; }

static u8* load_bytes(const char* path, size_t* n)
{
	u8 *raw = u_read_all(path, n, STAGE_MAX_FILE), *out = NULL;
	size_t out_n = 0;
	if (!raw) return NULL;
	if (!gz_is_gzip(raw, *n)) return raw;
	if (gz_gunzip(raw, *n, &out, &out_n, STAGE_MAX_FILE)) out = NULL;
	free(raw);
	*n = out_n;
	return out;
}

static char* rd_pstr(Rd* r)
{
	u32 k = rd8(r);
	char* s;
	if (!need(r, k)) return NULL;
	s = (char*)malloc(k + 1);
	if (!s) { r->bad = true; return NULL; }
	memcpy(s, r->d + r->p, k);
	s[k] = '\0';
	r->p += k;
	return s;
}

/* ---- .tumo (wwp3ds docs/tumo.md 2; D:/WWP/tools/fmt_tumo.py) -------------------------
 *
 * Big-endian, sequential: s32 object_count; per object: s32 n + n texture
 * names; s32 nv + nv x f32[3]; f32[4] bbox max (+ length); f32[4] bbox min;
 * s32 layer_count x { s32 mode (0 polygons, 1 lines); s32 texture_no;
 * s32 index_count; s32 face_count x { s32 corners; corners x {s32 vertex;
 * f32 u, v} } }; s32 edge_count x {s32 a, b}; s32 node_count x NODE.
 * The objects' vertices are pooled; a quad is split along its 1-3 diagonal
 * ((3,0,1), (1,2,3)) as the game's expander does. */

typedef struct { u32* p; u32 n, cap; } IdxBuf;

static bool idx_push(IdxBuf* b, u32 v)
{
	if (b->n == b->cap) {
		u32 cap = b->cap ? b->cap * 2 : 256;
		u32* q = (u32*)realloc(b->p, cap * sizeof *q);
		if (!q) return false;
		b->p = q;
		b->cap = cap;
	}
	b->p[b->n++] = v;
	return true;
}

static bool skip_node(Rd* r)
{
	u32 k, n;
	r->p += 1 + (need(r, 1) ? r->d[r->p] : 0);   /* name */
	rd32(r);                                      /* parent */
	n = rd32(r); if (n > 1u << 20 || !need(r, (size_t)n * 4)) return false; r->p += (size_t)n * 4;
	n = rd32(r); if (n > 1u << 20 || !need(r, (size_t)n * 8)) return false; r->p += (size_t)n * 8;
	for (k = 0; k < 12; k++) rdf(r);
	return !r->bad;
}

static bool tumo_read(const char* path, StModel* m)
{
	size_t n = 0;
	u8* d = u_read_all(path, &n, STAGE_MAX_FILE);
	Rd r;
	u32 nobj, o;
	float* verts = NULL;
	u32 vcount = 0, vcap = 0;
	IdxBuf tri = { 0 }, line = { 0 }, edge = { 0 };
	bool first_box = true;
	memset(m, 0, sizeof *m);
	if (!d) return false;
	r.d = d; r.n = n; r.p = 0; r.bad = false;
	nobj = rd32(&r);
	if (nobj > 4096) r.bad = true;
	for (o = 0; o < nobj && !r.bad; o++) {
		u32 ntex = rd32(&r), nv, nl, ne, nn, k, base = vcount;
		for (k = 0; k < ntex && !r.bad; k++) { u32 l = rd8(&r); if (need(&r, l)) r.p += l; }
		nv = rd32(&r);
		if (nv > (1u << 24) || !need(&r, (size_t)nv * 12)) break;
		if (vcount + nv > vcap) {
			u32 cap = (vcount + nv) * 2;
			float* q = (float*)realloc(verts, (size_t)cap * 3 * sizeof *q);
			if (!q) { r.bad = true; break; }
			verts = q;
			vcap = cap;
		}
		for (k = 0; k < nv * 3; k++) {
			float f = rdf(&r);
			verts[(size_t)vcount * 3 + k] = (f == f) ? f : 0.0f;
		}
		vcount += nv;
		{
			float bmax[4], bmin[4];
			for (k = 0; k < 4; k++) bmax[k] = rdf(&r);
			for (k = 0; k < 4; k++) bmin[k] = rdf(&r);
			(void)bmax; (void)bmin;                  /* the box is recomputed from the vertices below */
		}
		nl = rd32(&r);
		for (k = 0; k < nl && !r.bad; k++) {
			s32 mode = (s32)rd32(&r);
			u32 f, nf;
			rd32(&r);                                 /* texture_no (stage models: -1) */
			rd32(&r);                                 /* index_count */
			nf = rd32(&r);
			if (nf > (1u << 24)) { r.bad = true; break; }
			for (f = 0; f < nf && !r.bad; f++) {
				u32 corners = rd32(&r), c, idx[4] = { 0, 0, 0, 0 };
				if (corners > 64 || !need(&r, (size_t)corners * 12)) { r.bad = true; break; }
				for (c = 0; c < corners; c++) {
					u32 vi = rd32(&r);
					rdf(&r); rdf(&r);                     /* uv */
					if (c < 4) idx[c] = vi < nv ? base + vi : base;
				}
				if (mode == 0 && corners == 3) {
					idx_push(&tri, idx[0]); idx_push(&tri, idx[1]); idx_push(&tri, idx[2]);
				} else if (mode == 0 && corners == 4) {
					idx_push(&tri, idx[3]); idx_push(&tri, idx[0]); idx_push(&tri, idx[1]);
					idx_push(&tri, idx[1]); idx_push(&tri, idx[2]); idx_push(&tri, idx[3]);
				} else if (mode == 1 && corners == 2) {
					idx_push(&line, idx[0]); idx_push(&line, idx[1]);
				}
			}
		}
		ne = rd32(&r);
		if (ne > (1u << 24) || !need(&r, (size_t)ne * 8)) break;
		for (k = 0; k < ne; k++) {
			u32 a = rd32(&r), b = rd32(&r);
			idx_push(&edge, a < nv ? base + a : base);
			idx_push(&edge, b < nv ? base + b : base);
		}
		nn = rd32(&r);
		if (nn > 4096) { r.bad = true; break; }
		for (k = 0; k < nn && !r.bad; k++) if (!skip_node(&r)) r.bad = true;
	}
	free(d);
	if (r.bad || vcount == 0) {
		free(verts); free(tri.p); free(line.p); free(edge.p);
		return false;
	}
	m->v = verts;
	m->vcount = vcount;
	m->tri = tri.p; m->ntri_idx = tri.n;
	m->line = line.p; m->nline_idx = line.n;
	m->edge = edge.p; m->nedge_idx = edge.n;
	for (o = 0; o < vcount; o++) {
		u32 k;
		for (k = 0; k < 3; k++) {
			float v = verts[(size_t)o * 3 + k];
			if (first_box || v < m->bmin[k]) m->bmin[k] = v;
			if (first_box || v > m->bmax[k]) m->bmax[k] = v;
		}
		first_box = false;
	}
	m->ok = true;
	return true;
}

/* ---- the chart's stage sections ------------------------------------------------------------ */

static const char* read_scene(const u8* d, size_t n, StageScene* sc)
{
	u32 offs[10], i, k;
	Rd r;
	size_t scene_end;
	if (n < 44) return "shorter than a chart header";
	for (i = 0; i < 10; i++) offs[i] = be32(d + 4 * i);
	if (offs[0] == 44) sc->version = 10702u;
	else if (offs[0] == 52 && n >= 52) sc->version = be32(d + 48);
	else return "not a chart";
	for (i = 0; i < 10; i++) if (offs[i] > n) return "a section offset lies past the end";
	r.d = d; r.n = n; r.bad = false;

	/* section 0 */
	r.p = offs[0];
	for (i = 0; i < 3; i++) sc->p[i] = rdf(&r);
	{
		u32 nb = rd16(&r);
		if ((nb & 0x8000u) || !need(&r, (size_t)nb * 8)) return "section 0 truncated";
		r.p += (size_t)nb * 8;
	}
	for (i = 0; i < 4; i++) {
		u32 m = rd16(&r);
		if ((m & 0x8000u) || !need(&r, (size_t)m * 12)) return "section 0 truncated";
		r.p += (size_t)m * 12;
	}
	for (i = 0; i < 4; i++) { u32 l = rd16(&r); if (!need(&r, l)) return "section 0 truncated"; r.p += l; }
	sc->t0 = rdf(&r); sc->t1 = rdf(&r); sc->t2 = rd32(&r); sc->t3 = rd32(&r);
	sc->t4 = (u8)rd8(&r); sc->t5 = rdf(&r); sc->t6 = rd32(&r);
	if (r.bad) return "section 0 truncated";

	/* section 1 */
	r.p = offs[1];
	sc->n1 = rd32(&r);
	if (sc->n1 > 65536 || !need(&r, (size_t)sc->n1 * 8)) return "section 1 truncated";
	if (sc->n1) {
		sc->s1 = (StS1*)calloc(sc->n1, sizeof *sc->s1);
		if (!sc->s1) return "out of memory";
		for (i = 0; i < sc->n1; i++) { sc->s1[i].time_ms = (s32)rd32(&r); sc->s1[i].beats = rdf(&r); }
	}

	/* section 5: the spawner track (44-byte records, chart-sections.md 6) */
	r.p = offs[5];
	sc->n5 = rd32(&r);
	if (sc->n5 > 65536 || !need(&r, (size_t)sc->n5 * 44)) return "section 5 truncated";
	if (sc->n5) {
		sc->s5 = (StS5*)calloc(sc->n5, sizeof *sc->s5);
		if (!sc->s5) return "out of memory";
		for (i = 0; i < sc->n5; i++) {
			StS5* s = &sc->s5[i];
			s->time_ms = (s32)rd32(&r);
			s->a = rd32(&r); s->mode = rd32(&r); s->res = rd32(&r); s->rgba = rd32(&r);
			for (k = 0; k < 3; k++) s->drift[k] = rdf(&r);
			s->every = rdf(&r); s->life = rdf(&r);
			s->arc = (s32)((float)(s32)rd32(&r) * 1.8f);           /* the loader's (int)(d x 1.8), 0x4d64c */
		}
	}

	/* section 6: the screen effects (12-byte records, chart-sections.md 7) */
	r.p = offs[6];
	sc->n6 = rd32(&r);
	if (sc->n6 > 65536 || !need(&r, (size_t)sc->n6 * 12)) return "section 6 truncated";
	if (sc->n6) {
		sc->s6 = (StS6*)calloc(sc->n6, sizeof *sc->s6);
		if (!sc->s6) return "out of memory";
		for (i = 0; i < sc->n6; i++) { sc->s6[i].time_ms = (s32)rd32(&r); sc->s6[i].kind = rd32(&r); sc->s6[i].rgba = rd32(&r); }
	}

	/* section 8 */
	r.p = offs[8];
	sc->n8 = rd32(&r);
	if (sc->n8 > 65536 || !need(&r, (size_t)sc->n8 * 22)) return "section 8 truncated";
	if (sc->n8) {
		sc->s8 = (StS8*)calloc(sc->n8, sizeof *sc->s8);
		if (!sc->s8) return "out of memory";
		for (i = 0; i < sc->n8; i++) {
			StS8* s = &sc->s8[i];
			s->time_ms = (s32)rd32(&r);
			for (k = 0; k < 4; k++) s->c[k] = rd32(&r) | 0xffu;   /* forced opaque (stage_export) */
			s->lerp = (u8)rd8(&r);
			s->pulse = (u8)rd8(&r);
		}
	}

	/* section 9: name tables, then the objects with their five channels */
	r.p = offs[9];
	sc->nnames = rd32(&r);
	if (sc->nnames > 65536) return "section 9: too many names";
	sc->names = (char**)calloc(sc->nnames ? sc->nnames : 1, sizeof *sc->names);
	if (!sc->names) return "out of memory";
	for (i = 0; i < sc->nnames && !r.bad; i++) sc->names[i] = rd_pstr(&r);
	{
		u32 nb = rd32(&r);
		for (i = 0; i < nb && !r.bad && nb < 65536; i++) { u32 l = rd8(&r); if (need(&r, l)) r.p += l; }
	}
	sc->nobj = rd32(&r);
	if (r.bad || sc->nobj > 262144) return "section 9 truncated";
	if (sc->nobj) {
		/* two passes: count the keys, then fill the pools */
		size_t start = r.p;
		u32 nkb = 0, nkv = 0, nkc = 0, pass;
		for (pass = 0; pass < 2; pass++) {
			r.p = start;
			if (pass == 1) {
				sc->obj = (StObject*)calloc(sc->nobj, sizeof *sc->obj);
				sc->kb = (StKey*)calloc(nkb ? nkb : 1, sizeof *sc->kb);
				sc->kv = (StKeyVec3*)calloc(nkv ? nkv : 1, sizeof *sc->kv);
				sc->kc = (StKeyRgba*)calloc(nkc ? nkc : 1, sizeof *sc->kc);
				if (!sc->obj || !sc->kb || !sc->kv || !sc->kc) return "out of memory";
				nkb = nkv = nkc = 0;
			}
			for (i = 0; i < sc->nobj && !r.bad; i++) {
				StObject* o = pass ? &sc->obj[i] : NULL;
				u32 idA = rd32(&r), ch;
				rd32(&r);                                             /* idB (name table B, always '') */
				if (o) {
					o->model = (idA < sc->nnames && sc->names[idA] && sc->names[idA][0]) ? idA : STAGE_NO_MODEL;
					o->parent = -1;
					o->b0 = (u8)rd8(&r); o->b1 = (u8)rd8(&r); o->b2 = (u8)rd8(&r);
					for (k = 0; k < 16; k++) o->f[k] = rdf(&r);
				} else {
					if (!need(&r, 3 + 64)) break;
					r.p += 3 + 64;
				}
				for (ch = 0; ch < 5 && !r.bad; ch++) {
					u32 cnt = rd32(&r), rec = ch == 0 ? 7u : ch == 4 ? 10u : 18u, j;
					if (cnt > (1u << 22) || !need(&r, (size_t)cnt * rec)) { r.bad = true; break; }
					if (!o) {
						r.p += (size_t)cnt * rec;
						if (ch == 0) nkb += cnt; else if (ch == 4) nkc += cnt; else nkv += cnt;
						continue;
					}
					o->key_count[ch] = cnt;
					o->key_off[ch] = ch == 0 ? nkb : ch == 4 ? nkc : nkv;
					for (j = 0; j < cnt; j++) {
						StKey h;
						h.time_ms = (s32)rd32(&r);
						h.loop = (u8)rd8(&r);
						h.interp = (u8)rd8(&r);
						h.vis = 0;
						h.pad = 0;
						if (ch == 0) {
							h.vis = (u8)rd8(&r);
							sc->kb[nkb++] = h;
						} else if (ch == 4) {
							u32 u = rd32(&r);
							StKeyRgba* c = &sc->kc[nkc++];
							c->h = h;
							c->v[0] = (float)((u >> 24) & 0xffu) / 255.0f;
							c->v[1] = (float)((u >> 16) & 0xffu) / 255.0f;
							c->v[2] = (float)((u >> 8) & 0xffu) / 255.0f;
							c->v[3] = (float)(u & 0xffu) / 255.0f;
						} else {
							StKeyVec3* v = &sc->kv[nkv++];
							v->h = h;
							v->v[0] = rdf(&r); v->v[1] = rdf(&r); v->v[2] = rdf(&r);
						}
					}
				}
			}
			if (r.bad) return "section 9 truncated";
			if (pass == 1) { sc->nkb = nkb; sc->nkv = nkv; sc->nkc = nkc; }
		}
	}
	scene_end = r.p;

	/* the extension area right after section 9: u32 rel[5]; block k at
	 * base + rel[k] = u32 count + records; a block whose count differs from
	 * its section is dropped, as the loader does */
	if (scene_end + 20 <= n) {
		u32 rel[5];
		for (i = 0; i < 5; i++) rel[i] = be32(d + scene_end + 4 * i);
		for (k = 0; k < 4; k++) {
			size_t at = scene_end + rel[k];
			u32 cnt;
			Rd b;
			if (k >= 2 && sc->version < 10703u) break;
			if (at + 4 > n) continue;
			b.d = d; b.n = n; b.p = at; b.bad = false;
			cnt = rd32(&b);
			if (k == 0 && cnt == sc->n1 && need(&b, (size_t)cnt * 5)) {
				for (i = 0; i < cnt; i++) { sc->s1[i].tint_rgba = rd32(&b); sc->s1[i].tint_lerp = (u8)rd8(&b); }
			} else if (k == 1 && cnt == sc->n8 && need(&b, (size_t)cnt * 21)) {
				for (i = 0; i < cnt; i++) { u32 j; sc->s8[i].grid = (u8)(rd8(&b) != 0); for (j = 0; j < 5; j++) sc->s8[i].c[4 + j] = rd32(&b) | 0xffu; }
			} else if (k == 2 && cnt == sc->nobj && need(&b, (size_t)cnt * 2)) {
				for (i = 0; i < cnt; i++) {
					s32 p = (s16)rd16(&b);
					sc->obj[i].parent = (p >= 0 && (u32)p < sc->nobj && (u32)p != i) ? p : -1;
				}
			} else if (k == 3 && cnt == sc->n1 && need(&b, (size_t)cnt * 11)) {
				for (i = 0; i < cnt; i++) {
					StS1* s = &sc->s1[i];
					s->fog_on = (u8)rd8(&b);
					s->fog_rgba = rd32(&b);
					s->fog_density = rdf(&b);
					s->fog_lerp_c = (u8)rd8(&b);
					s->fog_lerp_d = (u8)rd8(&b);
				}
			}
		}
	}
	return NULL;
}

/* ---- the key search 0x51940 (render_stage.c stage_key_search_h) ------------------------------ */

static const StKey* key_head(const void* keys, size_t stride, u32 i) { return (const StKey*)((const u8*)keys + (size_t)i * stride); }

static s32 key_last_le(const void* keys, size_t stride, u32 count, s32 t)
{
	s32 lo = 0, hi = (s32)count - 1, ans = -1;
	while (lo <= hi) {
		s32 mid = (lo + hi) >> 1;
		if (key_head(keys, stride, (u32)mid)->time_ms <= t) { ans = mid; lo = mid + 1; }
		else hi = mid - 1;
	}
	return ans;
}

static s32 key_search(const void* keys, size_t stride, u32 count, s32 t_ms, float* frac, s32* hint)
{
	s32 t = t_ms, i, j;
	*frac = 0.0f;
	if (count == 0) return -1;
	i = -1;
	if (count > 1) {
		if (hint) {
			s32 h = *hint;
			if (h >= 0 && h < (s32)count && key_head(keys, stride, (u32)h)->time_ms <= t &&
			    (h + 1 >= (s32)count || key_head(keys, stride, (u32)h + 1)->time_ms > t)) i = h;
		}
		if (i < 0) {
			i = key_last_le(keys, stride, count, t);
			if (hint) *hint = i;
		}
		j = i;
		/* the key in force and its predecessor both loop-flagged: wrap t into their run */
		if (i > 0 && key_head(keys, stride, (u32)i)->loop && key_head(keys, stride, (u32)i - 1)->loop) {
			s32 a = i, b = i, lo, hi;
			while (a < (s32)count - 1 && key_head(keys, stride, (u32)a + 1)->loop) a++;
			while (b >= 1 && key_head(keys, stride, (u32)b - 1)->loop) b--;
			hi = key_head(keys, stride, (u32)a)->time_ms;
			lo = key_head(keys, stride, (u32)b)->time_ms;
			if (hi - lo > 0) {
				t = lo + (t - lo) % (hi - lo);
				j = key_last_le(keys, stride, count, t);
			}
		}
	} else {
		j = key_last_le(keys, stride, count, t);
	}
	if (j < 0) return -1;
	if (j + 1 < (s32)count && key_head(keys, stride, (u32)j)->interp) {
		s32 t0 = key_head(keys, stride, (u32)j)->time_ms, t1 = key_head(keys, stride, (u32)j + 1)->time_ms;
		if (t1 != t0) *frac = (float)(t - t0) / (float)(t1 - t0);
	}
	return j;
}

/* ---- matrices (row-major, column vectors) ------------------------------------------------------ */

static void m4_identity(float m[16]) { memset(m, 0, 16 * sizeof(float)); m[0] = m[5] = m[10] = m[15] = 1.0f; }

static void m4_mul(float o[16], const float a[16], const float b[16])
{
	float r[16];
	int i, j, k;
	for (i = 0; i < 4; i++)
		for (j = 0; j < 4; j++) {
			float s = 0.0f;
			for (k = 0; k < 4; k++) s += a[i * 4 + k] * b[k * 4 + j];
			r[i * 4 + j] = s;
		}
	memcpy(o, r, sizeof r);
}

static void m4_translate(float m[16], const float v[3])
{
	int i;
	for (i = 0; i < 4; i++) { float* r = m + i * 4; r[3] = r[0] * v[0] + r[1] * v[1] + r[2] * v[2] + r[3]; }
}

static void m4_scale(float m[16], const float v[3])
{
	int i;
	for (i = 0; i < 4; i++) { float* r = m + i * 4; r[0] *= v[0]; r[1] *= v[1]; r[2] *= v[2]; }
}

/* 0xa30e0: the quaternion of the half-angles, the second angle negated */
static void rotation_matrix(const float deg[3], float m[16])
{
	float A = deg[0] * STAGE_DEG2RAD * 0.5f, B = -deg[1] * STAGE_DEG2RAD * 0.5f, C = deg[2] * STAGE_DEG2RAD * 0.5f;
	float cA = cosf(A), sA = sinf(A), cB = cosf(B), sB = sinf(B), cC = cosf(C), sC = sinf(C);
	float W = cA * cB * cC + sA * sB * sC;
	float X = cA * sB * cC + sA * cB * sC;
	float Y = sA * cB * cC - cA * sB * sC;
	float Z = cA * cB * sC - sA * sB * cC;
	m[0] = 1.0f - 2.0f * (Y * Y + Z * Z); m[1] = 2.0f * (X * Y - Z * W);        m[2] = 2.0f * (X * Z + Y * W);        m[3] = 0.0f;
	m[4] = 2.0f * (X * Y + Z * W);        m[5] = 1.0f - 2.0f * (X * X + Z * Z); m[6] = 2.0f * (Y * Z - X * W);        m[7] = 0.0f;
	m[8] = 2.0f * (X * Z - Y * W);        m[9] = 2.0f * (Y * Z + X * W);        m[10] = 1.0f - 2.0f * (X * X + Y * Y); m[11] = 0.0f;
	m[12] = 0.0f; m[13] = 0.0f; m[14] = 0.0f; m[15] = 1.0f;
}

static void m4_rotate(float m[16], const float deg[3]) { float r[16]; rotation_matrix(deg, r); m4_mul(m, m, r); }

/* ---- the channels -------------------------------------------------------------------------------- */

/* a vec3 channel at t: linear towards the next key -- not angle-aware (0 -> 360 is a full turn) */
static bool vec3_at(const StageScene* sc, const StObject* o, u32 ch, s32 t, float out[3], s32* hint)
{
	const StKeyVec3* keys = sc->kv + o->key_off[ch];
	u32 n = o->key_count[ch];
	float frac;
	s32 i;
	int k;
	if (n == 0) return false;
	i = key_search(keys, sizeof *keys, n, t, &frac, hint);
	if (i < 0) return false;
	for (k = 0; k < 3; k++) out[k] = keys[i].v[k];
	if (frac > 0.0f && (u32)i + 1 < n)
		for (k = 0; k < 3; k++) out[k] += (keys[i + 1].v[k] - keys[i].v[k]) * frac;
	return true;
}

/* M = T(f0..2) [T(ch1)] [R(f6..8)] [R(ch3)] [S(f3..5)] [S(ch2)] */
static void object_matrix(const StageScene* sc, const StObject* o, s32 t, float m[16], s32* hint)
{
	float v[3];
	const float* f = o->f;
	m4_identity(m);
	m4_translate(m, &f[0]);
	if (vec3_at(sc, o, 1, t, v, hint ? hint + 1 : NULL)) m4_translate(m, v);
	if (f[6] != 0.0f || f[7] != 0.0f || f[8] != 0.0f) m4_rotate(m, &f[6]);
	if (vec3_at(sc, o, 3, t, v, hint ? hint + 3 : NULL)) m4_rotate(m, v);
	if (f[3] != 0.0f || f[4] != 0.0f || f[5] != 0.0f) m4_scale(m, &f[3]);
	if (vec3_at(sc, o, 2, t, v, hint ? hint + 2 : NULL)) m4_scale(m, v);
}

static void object_color(const StageScene* sc, const StObject* o, s32 t, float rgba[4], s32* hint)
{
	const StKeyRgba* keys = sc->kc + o->key_off[4];
	u32 n = o->key_count[4];
	float frac;
	s32 i;
	int k;
	for (k = 0; k < 4; k++) rgba[k] = o->f[9 + k];
	if (n == 0) return;
	i = key_search(keys, sizeof *keys, n, t, &frac, hint);
	if (i < 0) return;
	for (k = 0; k < 4; k++) rgba[k] = keys[i].v[k];
	if (frac > 0.0f && (u32)i + 1 < n)
		for (k = 0; k < 4; k++) rgba[k] += (keys[i + 1].v[k] - keys[i].v[k]) * frac;
}

/* ch0: visible, and the 250 ms cross-fade towards a changing next key */
static bool visible_at(const StageScene* sc, const StObject* o, s32 t, float* fade, s32* hint)
{
	const StKey* keys = sc->kb + o->key_off[0];
	u32 n = o->key_count[0];
	float frac;
	s32 i;
	bool vis;
	*fade = 1.0f;
	if (n == 0) return true;
	i = key_search(keys, sizeof *keys, n, t, &frac, hint);
	if (i < 0) return true;
	vis = keys[i].vis != 0;
	if ((u32)i + 1 < n) {
		const StKey* nx = &keys[i + 1];
		bool nvis = nx->vis != 0;
		if (nx->interp && nvis != vis && (float)t + STAGE_FADE_MS >= (float)nx->time_ms) {
			float f = ((float)nx->time_ms - (float)t) / STAGE_FADE_MS;
			if (f < 0.0f) f = 0.0f;
			if (f > 1.0f) f = 1.0f;
			if (nvis) { vis = true; *fade = 1.0f - f; }
			else *fade = f;
		}
	}
	return vis;
}

static void hue_cycle(float rgba[4], float pulse)
{
	float r = rgba[0], g = rgba[1], b = rgba[2];
	float mx = r > g ? (r > b ? r : b) : (g > b ? g : b);
	float mn = r < g ? (r < b ? r : b) : (g < b ? g : b);
	float d = mx - mn, h = 0.0f, s = mx > 0.0f ? d / mx : 0.0f, v = mx;
	float c, x, m2, r2 = 0.0f, g2 = 0.0f, b2 = 0.0f;
	int sector;
	if (d > 0.0f) {
		if (mx == r) h = fmodf((g - b) / d, 6.0f);
		else if (mx == g) h = (b - r) / d + 2.0f;
		else h = (r - g) / d + 4.0f;
		if (h < 0.0f) h += 6.0f;
	}
	s *= STAGE_HUE_S_C1 + STAGE_HUE_S_C2 * pulse;
	v *= STAGE_HUE_V_C1 + STAGE_HUE_V_C2 * pulse;
	if (s > 1.0f) s = 1.0f;
	if (v > 1.0f) v = 1.0f;
	c = v * s;
	sector = (int)h;
	x = c * (1.0f - fabsf(fmodf(h, 2.0f) - 1.0f));
	m2 = v - c;
	switch (sector) {
	case 0: r2 = c; g2 = x; break;
	case 1: r2 = x; g2 = c; break;
	case 2: g2 = c; b2 = x; break;
	case 3: g2 = x; b2 = c; break;
	case 4: r2 = x; b2 = c; break;
	default: r2 = c; b2 = x; break;
	}
	rgba[0] = r2 + m2; rgba[1] = g2 + m2; rgba[2] = b2 + m2;
}

/* ---- the cache and the pass ----------------------------------------------------------------------- */

static bool cache_init(StageScene* sc)
{
	u32 n = sc->nobj, i;
	if (!n) return true;
	sc->own_m = (float*)malloc((size_t)n * 16 * sizeof(float));
	sc->own_static = (u8*)malloc(n);
	sc->own_t = (s32*)malloc((size_t)n * sizeof(s32));
	sc->own_c = (float*)malloc((size_t)n * 4 * sizeof(float));
	sc->own_ct = (s32*)malloc((size_t)n * sizeof(s32));
	sc->hint = (s32*)malloc((size_t)n * 5 * sizeof(s32));
	if (!sc->own_m || !sc->own_static || !sc->own_t || !sc->own_c || !sc->own_ct || !sc->hint) return false;
	for (i = 0; i < n; i++) {
		const StObject* o = &sc->obj[i];
		int ch;
		sc->own_static[i] = (o->key_count[1] == 0 && o->key_count[2] == 0 && o->key_count[3] == 0) ? 1 : 0;
		if (sc->own_static[i]) object_matrix(sc, o, 0, sc->own_m + (size_t)i * 16, NULL);
		sc->own_t[i] = CACHE_NO_T;
		sc->own_ct[i] = CACHE_NO_T;
		for (ch = 0; ch < 5; ch++) sc->hint[i * 5 + ch] = -1;
	}
	return true;
}

static const float* own_matrix(StageScene* sc, u32 i, s32 t)
{
	float* m = sc->own_m + (size_t)i * 16;
	if (sc->own_static[i]) return m;
	if (sc->own_t[i] != t) { object_matrix(sc, &sc->obj[i], t, m, sc->hint + (size_t)i * 5); sc->own_t[i] = t; }
	return m;
}

static const float* own_color(StageScene* sc, u32 i, s32 t)
{
	float* c = sc->own_c + (size_t)i * 4;
	if (sc->own_ct[i] != t) { object_color(sc, &sc->obj[i], t, c, sc->hint + (size_t)i * 5 + 4); sc->own_ct[i] = t; }
	return c;
}

u32 stage_eval(StageScene* sc, s32 t, float pulse, StageItem* out, u32 max)
{
	u32 n = 0, i;
	float end_fade;
	if (!sc->obj || !out || !max) return 0;
	end_fade = 1.0f - ((float)t - sc->p[2] * 1000.0f) / STAGE_END_FADE_MS;
	if (end_fade > 1.0f) end_fade = 1.0f;
	if (end_fade < 0.0f) end_fade = 0.0f;
	for (i = 0; i < sc->nobj && n < max; i++) {
		const StObject* o = &sc->obj[i];
		float fade, rgba[4];
		const float* c;
		int k;
		if (o->model == STAGE_NO_MODEL || !sc->models[o->model].ok) continue;
		if (!visible_at(sc, o, t, &fade, sc->hint + (size_t)i * 5)) continue;
		c = own_color(sc, i, t);
		memcpy(rgba, c, sizeof rgba);
		if (o->parent >= 0) {
			const float* pc = own_color(sc, (u32)o->parent, t);
			for (k = 0; k < 4; k++) rgba[k] *= pc[k];
		}
		rgba[3] *= fade;
		if (!o->b2) rgba[3] *= end_fade;
		if (rgba[3] <= 0.0f) continue;
		if (o->parent >= 0) m4_mul(out[n].m, own_matrix(sc, (u32)o->parent, t), own_matrix(sc, i, t));
		else memcpy(out[n].m, own_matrix(sc, i, t), sizeof out[n].m);
		if (o->b1) hue_cycle(rgba, pulse);
		out[n].index = i;
		out[n].model = o->model;
		memcpy(out[n].rgba, rgba, sizeof rgba);
		out[n].wire = o->b0 != 0;
		n++;
	}
	return n;
}

/* ---- section 8 and the fog ------------------------------------------------------------------------ */

static s32 s1_at(const StageScene* sc, s32 t)
{
	s32 lo = 0, hi = (s32)sc->n1 - 1, ans = -1;
	while (lo <= hi) { s32 mid = (lo + hi) / 2; if (sc->s1[mid].time_ms <= t) { ans = mid; lo = mid + 1; } else hi = mid - 1; }
	return ans;
}

static s32 s8_at(const StageScene* sc, s32 t)
{
	s32 lo = 0, hi = (s32)sc->n8 - 1, ans = -1;
	while (lo <= hi) { s32 mid = (lo + hi) / 2; if (sc->s8[mid].time_ms <= t) { ans = mid; lo = mid + 1; } else hi = mid - 1; }
	return ans;
}

static void rgba_unpack(u32 u, float out[4])
{
	out[0] = (float)((u >> 24) & 0xffu) / 255.0f;
	out[1] = (float)((u >> 16) & 0xffu) / 255.0f;
	out[2] = (float)((u >> 8) & 0xffu) / 255.0f;
	out[3] = (float)(u & 0xffu) / 255.0f;
}

bool stage_bg(const StageScene* sc, s32 t, float pulse, float c[9][4], bool* grid)
{
	s32 i;
	int k, j, nc9;
	const StS8* r;
	for (k = 0; k < 9; k++) { c[k][0] = c[k][1] = c[k][2] = 0.0f; c[k][3] = 1.0f; }
	*grid = false;
	if (!sc->s8) return false;
	i = s8_at(sc, t);
	if (i < 0) return false;
	r = &sc->s8[i];
	/* block 1's flag picks the 3 x 3 grid of nine colours, else the four corners (0x641db0); the lerp and
	 * the pulse go to all of them */
	*grid = r->grid != 0;
	nc9 = *grid ? 9 : 4;
	for (k = 0; k < nc9; k++) rgba_unpack(r->c[k], c[k]);
	if (r->lerp && (u32)i + 1 < sc->n8) {
		/* not a linear lerp: a x max(0, 1 - f - 0.25) / 0.75 + b x f (0xa9890) */
		const StS8* nx = &sc->s8[i + 1];
		float span = (float)nx->time_ms - (float)r->time_ms;
		float f = span > 1.0f ? ((float)t - (float)r->time_ms) / span : (float)t - (float)r->time_ms, wa;
		if (f < 0.0f) f = 0.0f;
		if (f > 1.0f) f = 1.0f;
		wa = (1.0f - f - STAGE_BG_MIX_G) / (1.0f - STAGE_BG_MIX_G);
		if (wa < 0.0f) wa = 0.0f;
		for (k = 0; k < nc9; k++) {
			float nc[4];
			rgba_unpack(nx->c[k], nc);
			for (j = 0; j < 3; j++) c[k][j] = c[k][j] * wa + nc[j] * f;
			c[k][3] = 1.0f;
		}
	}
	if (r->pulse) {
		float s = 0.5f + 0.25f * pulse;
		for (k = 0; k < nc9; k++) for (j = 0; j < 3; j++) c[k][j] *= s;
	}
	return true;
}

void stage_fog(const StageScene* sc, s32 t, bool* on, float* density, float rgba[4])
{
	s32 i = -1;
	*on = false;
	*density = 0.0f;
	rgba[0] = rgba[1] = rgba[2] = rgba[3] = 0.0f;
	if (sc->s1) i = s1_at(sc, t);
	if (i >= 0 && sc->s1[i].fog_on) {
		const StS1* r = &sc->s1[i];
		rgba_unpack(r->fog_rgba, rgba);
		*density = r->fog_density;
		if ((u32)i + 1 < sc->n1) {
			const StS1* nx = &sc->s1[i + 1];
			float span = (float)nx->time_ms - (float)r->time_ms;
			float f = span > 0.0f ? ((float)t - (float)r->time_ms) / span : 0.0f;
			int k;
			if (f < 0.0f) f = 0.0f;
			if (f > 1.0f) f = 1.0f;
			if (r->fog_lerp_c) {
				float nc[4];
				rgba_unpack(nx->fog_on ? nx->fog_rgba : sc->t6, nc);
				for (k = 0; k < 4; k++) rgba[k] += (nc[k] - rgba[k]) * f;
			}
			if (r->fog_lerp_d) {
				float nd = nx->fog_on ? nx->fog_density : sc->t5;
				*density += (nd - *density) * f;
			}
		}
		*on = true;
		return;
	}
	if (sc->t4) {
		float k = 1.0f - ((float)t - sc->p[2] * 1000.0f) / STAGE_END_FADE_MS;
		if (k > 1.0f) k = 1.0f;
		if (k < 0.0f) k = 0.0f;
		rgba_unpack(sc->t6, rgba);
		*density = sc->t5 * k;
		*on = true;
	}
}

float stage_way_beats(const StageScene* sc, s32 t)
{
	s32 i = sc->s1 ? s1_at(sc, t) : -1;
	return i >= 0 ? sc->s1[i].beats : sc->t1;
}

/* 0x6e020: the section-6 event at t (0x51540: the last with time <= t), its alpha
 * (the colour's low byte) faded in over the beat after it and out over the beat
 * before the next -- the game's bound is count - 2, so the last-but-one event never
 * fades out; under 1 nothing draws, and kind 0 is "none" (the dispatcher 0x7cd80) */
bool stage_fx(const StageScene* sc, s32 t, float beat_ms, u32* kind, float rgba[4])
{
	s32 lo = 0, hi = (s32)sc->n6 - 1, i = -1;
	float a;
	*kind = 0;
	while (lo <= hi) { s32 mid = (lo + hi) / 2; if (sc->s6[mid].time_ms <= t) { i = mid; lo = mid + 1; } else hi = mid - 1; }
	if (i < 0 || sc->s6[i].kind == 0) return false;
	a = (float)(sc->s6[i].rgba & 0xffu);
	if (beat_ms > 0.0f && (float)(t - sc->s6[i].time_ms) < beat_ms)
		a *= (float)(t - sc->s6[i].time_ms) / beat_ms;
	else if (beat_ms > 0.0f && i < (s32)sc->n6 - 2 && (float)(sc->s6[i + 1].time_ms - t) < beat_ms)
		a *= (float)(sc->s6[i + 1].time_ms - t) / beat_ms;
	if (a < 1.0f) return false;
	*kind = sc->s6[i].kind;
	rgba[0] = (float)(sc->s6[i].rgba >> 24) / 255.0f;
	rgba[1] = (float)((sc->s6[i].rgba >> 16) & 0xffu) / 255.0f;
	rgba[2] = (float)((sc->s6[i].rgba >> 8) & 0xffu) / 255.0f;
	rgba[3] = a / 255.0f;
	return true;
}

/* ---- load / free ------------------------------------------------------------------------------------ */

const char* stage_load(const char* chart_path, StageFind find, void* ctx, StageScene* sc)
{
	size_t n = 0;
	u8* d;
	const char* e;
	u32 i;
	memset(sc, 0, sizeof *sc);
	d = load_bytes(chart_path, &n);
	if (!d) return "cannot read the chart";
	e = read_scene(d, n, sc);
	free(d);
	if (e) { stage_free(sc); return e; }
	sc->models = (StModel*)calloc(sc->nnames ? sc->nnames : 1, sizeof *sc->models);
	if (!sc->models) { stage_free(sc); return "out of memory"; }
	for (i = 0; i < sc->nnames; i++) {
		char rel[300], path[1400];
		if (!sc->names[i] || !sc->names[i][0]) continue;
		snprintf(rel, sizeof rel, "model/%s.tumo", sc->names[i]);
		if (find && find(rel, path, sizeof path, ctx)) tumo_read(path, &sc->models[i]);
	}
	if (!cache_init(sc)) { stage_free(sc); return "out of memory"; }
	return NULL;
}

/* One model on its own (the stage editor's library). */
bool stage_model_read(const char* path, StModel* m)
{
	memset(m, 0, sizeof *m);
	return tumo_read(path, m) && m->ok;
}

void stage_model_free(StModel* m)
{
	if (!m) return;
	free(m->v); free(m->tri); free(m->line); free(m->edge);
	memset(m, 0, sizeof *m);
}

void stage_free(StageScene* sc)
{
	u32 i;
	if (!sc) return;
	if (sc->models)
		for (i = 0; i < sc->nnames; i++) {
			StModel* m = &sc->models[i];
			free(m->v); free(m->tri); free(m->line); free(m->edge);
		}
	if (sc->names) for (i = 0; i < sc->nnames; i++) free(sc->names[i]);
	free(sc->names); free(sc->models);
	free(sc->s1); free(sc->s5); free(sc->s6); free(sc->s8); free(sc->obj); free(sc->kb); free(sc->kv); free(sc->kc);
	free(sc->own_m); free(sc->own_static); free(sc->own_t); free(sc->own_c); free(sc->own_ct); free(sc->hint);
	memset(sc, 0, sizeof *sc);
}
