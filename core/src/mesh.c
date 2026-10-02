/*
 * mesh.c -- a 3D model of the author's own (mesh.h).
 */
#include <ctype.h>
#include <math.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#include "mesh.h"
#include "json.h"
#include "tumo.h"
#include "ufile.h"

#define MESH_MAX_FILE (256u << 20)
#define MESH_MAX_COUNT (1u << 26)

typedef struct { u32* p; u32 n, cap; bool bad; } U32s;
typedef struct { float* p; u32 n, cap; bool bad; } F32s;

static void u_push(U32s* a, u32 v)
{
	if (a->bad) return;
	if (a->n == a->cap) {
		u32 cap = a->cap ? a->cap * 2 : 1024;
		u32* q;
		if (cap > MESH_MAX_COUNT) { a->bad = true; return; }
		q = (u32*)realloc(a->p, (size_t)cap * sizeof *q);
		if (!q) { a->bad = true; return; }
		a->p = q;
		a->cap = cap;
	}
	a->p[a->n++] = v;
}

static void f_push(F32s* a, float v)
{
	if (a->bad) return;
	if (a->n == a->cap) {
		u32 cap = a->cap ? a->cap * 2 : 3072;
		float* q;
		if (cap > MESH_MAX_COUNT) { a->bad = true; return; }
		q = (float*)realloc(a->p, (size_t)cap * sizeof *q);
		if (!q) { a->bad = true; return; }
		a->p = q;
		a->cap = cap;
	}
	a->p[a->n++] = v;
}

typedef struct { F32s v; U32s tri, line; bool tex, col, pts; } Build;

static void build_free(Build* b) { free(b->v.p); free(b->tri.p); free(b->line.p); memset(b, 0, sizeof *b); }

void mesh_free(Mesh* m)
{
	free(m->v);
	free(m->tri);
	free(m->line);
	memset(m, 0, sizeof *m);
}

static bool ends_ci(const char* s, const char* suf)
{
	size_t a = strlen(s), b = strlen(suf), i;
	if (a < b) return false;
	for (i = 0; i < b; i++) if (tolower((unsigned char)s[a - b + i]) != tolower((unsigned char)suf[i])) return false;
	return true;
}

/* ---- OBJ --------------------------------------------------------------------------------------------- */

/* a face or line corner's vertex: "12", "12/3", "12/3/4", "12//4", negative from the end; -1 when bad */
static long obj_index(const char** s, u32 nv)
{
	char* end;
	long i = strtol(*s, &end, 10);
	if (end == *s) return -1;
	*s = end;
	while (**s && !isspace((unsigned char)**s)) (*s)++;          /* the /vt/vn part */
	if (i > 0) return i - 1 < (long)nv ? i - 1 : -1;
	if (i < 0) return (long)nv + i >= 0 ? (long)nv + i : -1;
	return -1;
}

static const char* obj_load(const char* text, size_t n, Build* b)
{
	const char* p = text;
	const char* end = text + n;
	u32 corners[4096];
	while (p < end) {
		const char* line = p;
		const char* eol = memchr(p, '\n', (size_t)(end - p));
		if (!eol) eol = end;
		p = eol + 1;
		while (line < eol && (*line == ' ' || *line == '\t')) line++;
		if (eol - line < 2) continue;
		if (line[0] == 'v' && (line[1] == ' ' || line[1] == '\t')) {
			char* q;
			const char* s = line + 2;
			int k;
			double c[6];
			int got = 0;
			for (k = 0; k < 6; k++) {
				c[k] = strtod(s, &q);
				if (q == s || q > eol) break;
				s = q;
				got++;
			}
			if (got < 3) return "a vertex line without three numbers";
			f_push(&b->v, (float)c[0]); f_push(&b->v, (float)c[1]); f_push(&b->v, (float)c[2]);
			if (got >= 6) b->col = true;
		} else if ((line[0] == 'f' || line[0] == 'l') && (line[1] == ' ' || line[1] == '\t')) {
			const char* s = line + 2;
			u32 nc = 0, nv = b->v.n / 3, k;
			char buf[512];
			size_t len = (size_t)(eol - s) < sizeof buf - 1 ? (size_t)(eol - s) : sizeof buf - 1;
			const char* t;
			memcpy(buf, s, len);
			buf[len] = '\0';
			t = buf;
			for (;;) {
				long i;
				while (*t == ' ' || *t == '\t' || *t == '\r') t++;
				if (!*t) break;
				i = obj_index(&t, nv);
				if (i < 0) return "a face names a vertex that is not there";
				if (nc < 4096) corners[nc++] = (u32)i;
			}
			if (line[0] == 'f') {
				if (nc < 3) continue;
				for (k = 1; k + 1 < nc; k++) { u_push(&b->tri, corners[0]); u_push(&b->tri, corners[k]); u_push(&b->tri, corners[k + 1]); }
			} else {
				for (k = 0; k + 1 < nc; k++) { u_push(&b->line, corners[k]); u_push(&b->line, corners[k + 1]); }
			}
		} else if (line[0] == 'p' && (line[1] == ' ' || line[1] == '\t')) {
			b->pts = true;
		} else if (!strncmp(line, "vt", 2) || !strncmp(line, "usemtl", 6) || !strncmp(line, "mtllib", 6)) {
			b->tex = true;
		}
	}
	return NULL;
}

/* ---- glTF 2.0 ----------------------------------------------------------------------------------------- */

typedef struct { u8* b; size_t n; } Blob;

static int b64v(int c)
{
	if (c >= 'A' && c <= 'Z') return c - 'A';
	if (c >= 'a' && c <= 'z') return c - 'a' + 26;
	if (c >= '0' && c <= '9') return c - '0' + 52;
	if (c == '+' || c == '-') return 62;
	if (c == '/' || c == '_') return 63;
	return -1;
}

static bool b64_decode(const char* s, Blob* out)
{
	size_t n = strlen(s), k = 0;
	u32 acc = 0;
	int bits = 0;
	out->b = (u8*)malloc(n * 3 / 4 + 4);
	out->n = 0;
	if (!out->b) return false;
	for (; k < n; k++) {
		int v = b64v((unsigned char)s[k]);
		if (v < 0) continue;
		acc = (acc << 6) | (u32)v;
		bits += 6;
		if (bits >= 8) { bits -= 8; out->b[out->n++] = (u8)(acc >> bits); }
	}
	return true;
}

typedef struct {
	const Js* root;
	Blob*     buf;
	u32       nbuf;
} Gltf;

/* an accessor's element i, component c, as a float (normalised integers as glTF says) */
typedef struct { const u8* base; size_t stride; u32 count, comps, ctype; bool norm; } Acc;

static const char* acc_open(const Gltf* g, u32 index, Acc* a)
{
	const Js* ac = js_at(js_get(g->root, "accessors"), index);
	const Js *bv;
	const char* type;
	u32 view, buf, csize;
	size_t off, len, need;
	memset(a, 0, sizeof *a);
	if (!ac) return "an accessor the file does not have";
	if (js_get(ac, "sparse")) return "sparse accessors are not read";
	type = js_str(js_get(ac, "type"), "");
	a->comps = !strcmp(type, "SCALAR") ? 1 : !strcmp(type, "VEC2") ? 2 : !strcmp(type, "VEC3") ? 3 : !strcmp(type, "VEC4") ? 4 : 0;
	a->ctype = (u32)js_num(js_get(ac, "componentType"), 0);
	a->count = (u32)js_num(js_get(ac, "count"), 0);
	a->norm = js_bool(js_get(ac, "normalized"), false);
	csize = a->ctype == 5120 || a->ctype == 5121 ? 1 : a->ctype == 5122 || a->ctype == 5123 ? 2 : a->ctype == 5125 || a->ctype == 5126 ? 4 : 0;
	if (!a->comps || !csize) return "an accessor of a kind not read";
	if (!js_get(ac, "bufferView")) return "an accessor without data";
	view = (u32)js_num(js_get(ac, "bufferView"), 0);
	bv = js_at(js_get(g->root, "bufferViews"), view);
	if (!bv) return "a buffer view the file does not have";
	buf = (u32)js_num(js_get(bv, "buffer"), 0);
	if (buf >= g->nbuf || !g->buf[buf].b) return "a buffer that is not there";
	off = (size_t)js_num(js_get(bv, "byteOffset"), 0) + (size_t)js_num(js_get(ac, "byteOffset"), 0);
	len = (size_t)js_num(js_get(bv, "byteLength"), 0);
	a->stride = (size_t)js_num(js_get(bv, "byteStride"), 0);
	if (!a->stride) a->stride = (size_t)csize * a->comps;
	need = a->count ? (size_t)(a->count - 1) * a->stride + (size_t)csize * a->comps : 0;
	if ((size_t)js_num(js_get(ac, "byteOffset"), 0) + need > len || off + need > g->buf[buf].n) return "an accessor past its buffer";
	a->base = g->buf[buf].b + off;
	return NULL;
}

static double acc_get(const Acc* a, u32 i, u32 c)
{
	const u8* p = a->base + (size_t)i * a->stride;
	switch (a->ctype) {
	case 5126: { float f; memcpy(&f, p + c * 4, 4); return f; }
	case 5125: { u32 v; memcpy(&v, p + c * 4, 4); return v; }
	case 5123: { u16 v; memcpy(&v, p + c * 2, 2); return a->norm ? v / 65535.0 : v; }
	case 5122: { s16 v; memcpy(&v, p + c * 2, 2); return a->norm ? fmax(v / 32767.0, -1.0) : v; }
	case 5121: return a->norm ? p[c] / 255.0 : p[c];
	default: { s8 v = (s8)p[c]; return a->norm ? fmax(v / 127.0, -1.0) : v; }
	}
}

static void mat_mul(double out[16], const double a[16], const double b[16])
{
	double r[16];
	int i, j, k;
	for (i = 0; i < 4; i++)
		for (j = 0; j < 4; j++) {
			double s = 0;
			for (k = 0; k < 4; k++) s += a[k * 4 + i] * b[j * 4 + k];      /* column-major */
			r[j * 4 + i] = s;
		}
	memcpy(out, r, sizeof r);
}

/* the node's own transform, column-major */
static void node_local(const Js* node, double m[16])
{
	const Js* mx = js_get(node, "matrix");
	int i;
	if (mx && js_len(mx) == 16) { for (i = 0; i < 16; i++) m[i] = js_num(js_at(mx, (u32)i), i % 5 == 0); return; }
	{
		double t[3] = { 0, 0, 0 }, q[4] = { 0, 0, 0, 1 }, s[3] = { 1, 1, 1 }, x, y, z, w;
		const Js* T = js_get(node, "translation"), *R = js_get(node, "rotation"), *S = js_get(node, "scale");
		for (i = 0; i < 3; i++) { t[i] = js_num(js_at(T, (u32)i), t[i]); s[i] = js_num(js_at(S, (u32)i), s[i]); }
		for (i = 0; i < 4; i++) q[i] = js_num(js_at(R, (u32)i), q[i]);
		x = q[0]; y = q[1]; z = q[2]; w = q[3];
		m[0] = (1 - 2 * (y * y + z * z)) * s[0]; m[1] = (2 * (x * y + z * w)) * s[0]; m[2] = (2 * (x * z - y * w)) * s[0]; m[3] = 0;
		m[4] = (2 * (x * y - z * w)) * s[1]; m[5] = (1 - 2 * (x * x + z * z)) * s[1]; m[6] = (2 * (y * z + x * w)) * s[1]; m[7] = 0;
		m[8] = (2 * (x * z + y * w)) * s[2]; m[9] = (2 * (y * z - x * w)) * s[2]; m[10] = (1 - 2 * (x * x + y * y)) * s[2]; m[11] = 0;
		m[12] = t[0]; m[13] = t[1]; m[14] = t[2]; m[15] = 1;
	}
}

static const char* gltf_primitive(const Gltf* g, const Js* prim, const double m[16], Build* b)
{
	const Js* attrs = js_get(prim, "attributes");
	const Js* pos = js_get(attrs, "POSITION");
	u32 mode = (u32)js_num(js_get(prim, "mode"), 4), base = b->v.n / 3, i, n;
	Acc pa, ia;
	const char* e;
	bool has_idx = js_get(prim, "indices") != NULL;
	if (!pos) return NULL;
	if (js_get(attrs, "COLOR_0")) b->col = true;
	if (js_get(attrs, "TEXCOORD_0")) b->tex = true;
	e = acc_open(g, (u32)js_num(pos, 0), &pa);
	if (e) return e;
	if (pa.comps != 3) return "positions that are not 3D";
	for (i = 0; i < pa.count; i++) {
		double x = acc_get(&pa, i, 0), y = acc_get(&pa, i, 1), z = acc_get(&pa, i, 2);
		f_push(&b->v, (float)(m[0] * x + m[4] * y + m[8] * z + m[12]));
		f_push(&b->v, (float)(m[1] * x + m[5] * y + m[9] * z + m[13]));
		f_push(&b->v, (float)(m[2] * x + m[6] * y + m[10] * z + m[14]));
	}
	if (has_idx) {
		e = acc_open(g, (u32)js_num(js_get(prim, "indices"), 0), &ia);
		if (e) return e;
		n = ia.count;
	} else n = pa.count;
#define IDX(k) (base + (has_idx ? (u32)acc_get(&ia, (k), 0) : (u32)(k)))
	for (i = 0; i < n; i++) if (has_idx && (u32)acc_get(&ia, i, 0) >= pa.count) return "an index past the positions";
	switch (mode) {
	case 0: b->pts = true; break;
	case 1: for (i = 0; i + 1 < n; i += 2) { u_push(&b->line, IDX(i)); u_push(&b->line, IDX(i + 1)); } break;
	case 2: case 3:
		for (i = 0; i + 1 < n; i++) { u_push(&b->line, IDX(i)); u_push(&b->line, IDX(i + 1)); }
		if (mode == 2 && n > 2) { u_push(&b->line, IDX(n - 1)); u_push(&b->line, IDX(0)); }
		break;
	case 4: for (i = 0; i + 2 < n; i += 3) { u_push(&b->tri, IDX(i)); u_push(&b->tri, IDX(i + 1)); u_push(&b->tri, IDX(i + 2)); } break;
	case 5:
		for (i = 0; i + 2 < n; i++) {
			if (i & 1) { u_push(&b->tri, IDX(i + 1)); u_push(&b->tri, IDX(i)); u_push(&b->tri, IDX(i + 2)); }
			else { u_push(&b->tri, IDX(i)); u_push(&b->tri, IDX(i + 1)); u_push(&b->tri, IDX(i + 2)); }
		}
		break;
	case 6: for (i = 1; i + 1 < n; i++) { u_push(&b->tri, IDX(0)); u_push(&b->tri, IDX(i)); u_push(&b->tri, IDX(i + 1)); } break;
	default: return "a primitive of an unknown mode";
	}
#undef IDX
	return NULL;
}

static const char* gltf_node(const Gltf* g, u32 index, const double parent[16], Build* b, int depth)
{
	const Js* node = js_at(js_get(g->root, "nodes"), index);
	const Js* kids;
	double local[16], world[16];
	u32 k;
	if (!node || depth > 64) return "a node the file does not have";
	node_local(node, local);
	mat_mul(world, parent, local);
	if (js_get(node, "mesh")) {
		const Js* mesh = js_at(js_get(g->root, "meshes"), (u32)js_num(js_get(node, "mesh"), 0));
		const Js* prims = js_get(mesh, "primitives");
		for (k = 0; k < js_len(prims); k++) {
			const char* e = gltf_primitive(g, js_at(prims, k), world, b);
			if (e) return e;
		}
	}
	kids = js_get(node, "children");
	for (k = 0; k < js_len(kids); k++) {
		const char* e = gltf_node(g, (u32)js_num(js_at(kids, k), 0), world, b, depth + 1);
		if (e) return e;
	}
	return NULL;
}

static const char* gltf_load(const char* path, const u8* d, size_t n, Build* b)
{
	const char* json = (const char*)d;
	size_t jn = n;
	Blob glb_bin = { NULL, 0 };
	Js root;
	Gltf g;
	char err[160], dir[1100];
	const char* e = NULL;
	u32 k;
	double id[16] = { 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1 };
	const Js *scenes, *roots = NULL;
	if (n >= 12 && !memcmp(d, "glTF", 4)) {
		size_t p = 12;
		json = NULL;
		while (p + 8 <= n) {
			u32 len = d[p] | (u32)d[p + 1] << 8 | (u32)d[p + 2] << 16 | (u32)d[p + 3] << 24;
			u32 type = d[p + 4] | (u32)d[p + 5] << 8 | (u32)d[p + 6] << 16 | (u32)d[p + 7] << 24;
			if (p + 8 + len > n) return "a .glb chunk past the end";
			if (type == 0x4E4F534Au && !json) { json = (const char*)d + p + 8; jn = len; }
			else if (type == 0x004E4942u && !glb_bin.b) { glb_bin.b = (u8*)d + p + 8; glb_bin.n = len; }
			p += 8 + ((len + 3) & ~3u);
		}
		if (!json) return "a .glb without its JSON";
	}
	if (js_parse(json, jn, &root, err, sizeof err)) return "the glTF's JSON does not read";
	snprintf(dir, sizeof dir, "%s", path);
	{
		char* s1 = strrchr(dir, '/'), *s2 = strrchr(dir, '\\');
		char* s = s1 > s2 ? s1 : s2;
		if (s) *s = '\0'; else strcpy(dir, ".");
	}
	memset(&g, 0, sizeof g);
	g.root = &root;
	g.nbuf = js_len(js_get(&root, "buffers"));
	g.buf = (Blob*)calloc(g.nbuf ? g.nbuf : 1, sizeof *g.buf);
	if (!g.buf) { js_free(&root); return "out of memory"; }
	for (k = 0; k < g.nbuf && !e; k++) {
		const Js* bf = js_at(js_get(&root, "buffers"), k);
		const char* uri = js_str(js_get(bf, "uri"), NULL);
		if (!uri) {
			if (k == 0 && glb_bin.b) { g.buf[k].b = (u8*)malloc(glb_bin.n + 1); if (g.buf[k].b) { memcpy(g.buf[k].b, glb_bin.b, glb_bin.n); g.buf[k].n = glb_bin.n; } }
			continue;
		}
		if (!strncmp(uri, "data:", 5)) {
			const char* comma = strchr(uri, ',');
			if (!comma || !strstr(uri, ";base64")) { e = "a data: buffer that is not base64"; break; }
			if (!b64_decode(comma + 1, &g.buf[k])) e = "out of memory";
		} else {
			char p2[1400];
			size_t bn = 0;
			if (!u_join(p2, sizeof p2, dir, uri)) { e = "a buffer's path is too long"; break; }
			g.buf[k].b = u_read_all(p2, &bn, MESH_MAX_FILE);
			g.buf[k].n = bn;
			if (!g.buf[k].b) e = "a buffer file beside the .gltf is missing";
		}
	}
	if (js_len(js_get(&root, "textures")) || js_len(js_get(&root, "images"))) b->tex = true;
	scenes = js_get(&root, "scenes");
	if (!e && js_len(scenes)) roots = js_get(js_at(scenes, (u32)js_num(js_get(&root, "scene"), 0)), "nodes");
	if (!e && roots) {
		for (k = 0; k < js_len(roots) && !e; k++) e = gltf_node(&g, (u32)js_num(js_at(roots, k), 0), id, b, 0);
	} else if (!e) {
		/* no scene: every node that is nobody's child */
		const Js* nodes = js_get(&root, "nodes");
		u32 nn = js_len(nodes), j;
		bool* child = (bool*)calloc(nn ? nn : 1, 1);
		if (!child) e = "out of memory";
		for (k = 0; k < nn && child; k++) {
			const Js* kids = js_get(js_at(nodes, k), "children");
			for (j = 0; j < js_len(kids); j++) { u32 c = (u32)js_num(js_at(kids, j), 0); if (c < nn) child[c] = true; }
		}
		for (k = 0; k < nn && child && !e; k++) if (!child[k]) e = gltf_node(&g, k, id, b, 0);
		if (!nn && !e) {
			/* nor nodes: every mesh as it is */
			const Js* meshes = js_get(&root, "meshes");
			for (k = 0; k < js_len(meshes) && !e; k++) {
				const Js* prims = js_get(js_at(meshes, k), "primitives");
				for (j = 0; j < js_len(prims) && !e; j++) e = gltf_primitive(&g, js_at(prims, j), id, b);
			}
		}
		free(child);
	}
	for (k = 0; k < g.nbuf; k++) free(g.buf[k].b);
	free(g.buf);
	js_free(&root);
	return e;
}

/* ---- .tumo ------------------------------------------------------------------------------------------- */

static float fl(u32 u) { float f; memcpy(&f, &u, 4); return f; }

static const char* tumo_load(const u8* d, size_t n, Build* b)
{
	TumoFile t;
	const char* e = tumo_read(d, n, &t);
	u32 i, k, f;
	if (e) return e;
	for (i = 0; i < t.nobj; i++) {
		const TmObject* o = &t.obj[i];
		u32 base = b->v.n / 3;
		if (o->ntex) b->tex = true;
		for (k = 0; k < o->nv * 3; k++) f_push(&b->v, fl(o->v[k]));
		for (k = 0; k < o->nlayers; k++) {
			const TmLayer* L = &o->layers[k];
			u32 at = 0;
			for (f = 0; f < L->nfaces; f++) {
				u32 c = L->corners[f], q[4], j;
				for (j = 0; j < c && j < 4; j++) {
					s32 v = L->c[at + j].v;
					q[j] = base + (v >= 0 && (u32)v < o->nv ? (u32)v : 0);
				}
				if (L->mode == 0 && c == 3) { u_push(&b->tri, q[0]); u_push(&b->tri, q[1]); u_push(&b->tri, q[2]); }
				else if (L->mode == 0 && c == 4) {        /* the game's split: (3, 0, 1), (1, 2, 3) */
					u_push(&b->tri, q[3]); u_push(&b->tri, q[0]); u_push(&b->tri, q[1]);
					u_push(&b->tri, q[1]); u_push(&b->tri, q[2]); u_push(&b->tri, q[3]);
				} else if (L->mode == 1 && c == 2) { u_push(&b->line, q[0]); u_push(&b->line, q[1]); }
				at += c;
			}
		}
	}
	tumo_free(&t);
	return NULL;
}

/* ---- welding ----------------------------------------------------------------------------------------- */

static u32 weld(Build* b, u32* remap)
{
	u32 nv = b->v.n / 3, cap = 16, i, out = 0;
	u32* table;
	while (cap < nv * 2 + 16) cap <<= 1;
	table = (u32*)malloc((size_t)cap * sizeof *table);
	if (!table) { for (i = 0; i < nv; i++) remap[i] = i; return nv; }
	memset(table, 0xff, (size_t)cap * sizeof *table);
	for (i = 0; i < nv; i++) {
		u32 h = 2166136261u, k, slot;
		const u8* p = (const u8*)(b->v.p + (size_t)i * 3);
		float* v = b->v.p + (size_t)i * 3;
		for (k = 0; k < 3; k++) if (v[k] == 0.0f || v[k] != v[k]) v[k] = 0.0f;   /* -0 is 0; a NaN (some shipped models have them) 0 as the stage loader reads it */
		for (k = 0; k < 12; k++) { h ^= p[k]; h *= 16777619u; }
		for (slot = h & (cap - 1);; slot = (slot + 1) & (cap - 1)) {
			u32 j = table[slot];
			if (j == 0xffffffffu) {
				table[slot] = out;
				memmove(b->v.p + (size_t)out * 3, v, 12);
				remap[i] = out++;
				break;
			}
			if (!memcmp(b->v.p + (size_t)j * 3, v, 12)) { remap[i] = j; break; }
		}
	}
	free(table);
	return out;
}

const char* mesh_load(const char* path, Mesh* m)
{
	size_t n = 0;
	u8* d;
	Build b;
	const char* e;
	u32* remap;
	u32 nv, i, k;
	memset(m, 0, sizeof *m);
	memset(&b, 0, sizeof b);
	d = u_read_all(path, &n, MESH_MAX_FILE);
	if (!d) return "the file does not read";
	if (ends_ci(path, ".obj")) e = obj_load((const char*)d, n, &b);
	else if (ends_ci(path, ".gltf") || ends_ci(path, ".glb")) e = gltf_load(path, d, n, &b);
	else if (ends_ci(path, ".tumo")) e = tumo_load(d, n, &b);
	else e = "not a model this reads (.obj, .gltf, .glb, .tumo)";
	free(d);
	if (!e && (b.v.bad || b.tri.bad || b.line.bad)) e = "too big";
	if (!e && b.v.n == 0) e = "no vertices";
	if (e) { build_free(&b); return e; }
	nv = b.v.n / 3;
	remap = (u32*)malloc((size_t)nv * sizeof *remap);
	if (!remap) { build_free(&b); return "out of memory"; }
	m->nv = weld(&b, remap);
	m->v = b.v.p;
	m->tri = (u32*)malloc(((size_t)b.tri.n + 3) * sizeof *m->tri);
	m->line = (u32*)malloc(((size_t)b.line.n + 2) * sizeof *m->line);
	if (!m->tri || !m->line) { free(remap); free(b.tri.p); free(b.line.p); mesh_free(m); return "out of memory"; }
	for (i = 0; i + 2 < b.tri.n; i += 3) {
		u32 a = remap[b.tri.p[i]], c = remap[b.tri.p[i + 1]], d2 = remap[b.tri.p[i + 2]];
		if (a == c || c == d2 || a == d2) { m->dropped++; continue; }
		m->tri[m->ntri * 3] = a; m->tri[m->ntri * 3 + 1] = c; m->tri[m->ntri * 3 + 2] = d2;
		m->ntri++;
	}
	for (i = 0; i + 1 < b.line.n; i += 2) {
		u32 a = remap[b.line.p[i]], c = remap[b.line.p[i + 1]];
		if (a == c) { m->dropped++; continue; }
		m->line[m->nline * 2] = a; m->line[m->nline * 2 + 1] = c;
		m->nline++;
	}
	free(remap);
	free(b.tri.p);
	free(b.line.p);
	m->had_textures = b.tex;
	m->had_colors = b.col;
	m->had_points = b.pts;
	(void)k;
	if (!m->ntri && !m->nline) { mesh_free(m); return "no faces or lines to draw"; }
	return NULL;
}

void mesh_transform(Mesh* m, float scale, bool z_up, bool mirror)
{
	u32 i;
	for (i = 0; i < m->nv; i++) {
		float* v = m->v + (size_t)i * 3;
		float x = v[0], y = v[1], z = v[2];
		if (z_up) { float t = y; y = z; z = -t; }
		if (mirror) x = -x;
		v[0] = x * scale; v[1] = y * scale; v[2] = z * scale;
	}
	if ((mirror != 0) != (scale < 0)) {
		for (i = 0; i < m->ntri; i++) { u32 t = m->tri[i * 3 + 1]; m->tri[i * 3 + 1] = m->tri[i * 3 + 2]; m->tri[i * 3 + 2] = t; }
	}
}

bool mesh_bounds(const Mesh* m, float mn[3], float mx[3])
{
	u32 i, k;
	if (!m->nv) return false;
	for (k = 0; k < 3; k++) mn[k] = mx[k] = m->v[k];
	for (i = 1; i < m->nv; i++)
		for (k = 0; k < 3; k++) {
			float f = m->v[(size_t)i * 3 + k];
			if (f < mn[k]) mn[k] = f;
			if (f > mx[k]) mx[k] = f;
		}
	return true;
}
