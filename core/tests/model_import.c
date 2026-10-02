/*
 * model_import.c -- the stage editor's model import, proved (mesh.h, tumo.h,
 * stagebuild.h sb_model_from_file):
 *
 *   model_import [<folder of .tumo>...]
 *
 * 1. Small models written here as .obj, .gltf (a data: buffer, a node's
 *    transform) and .glb are made into .tumo and read back by the stage
 *    loader (stage.c): the counts and bounds must be the ones written.
 * 2. Every shipped .tumo under the folders given goes the import's way (read
 *    as a mesh, welded, written as a new .tumo) and is read back: the same
 *    triangles and segments, as positions, as the original's.
 * Exit 1 on any difference.
 */
#include <math.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <ctype.h>

#include "../src/stage.h"
#include "../src/stagebuild.h"
#include "../src/ufile.h"

static int bad;

static void check(bool ok, const char* what)
{
	printf("  %s %s\n", ok ? "ok  " : "FAIL", what);
	if (!ok) bad++;
}

static bool write_text(const char* path, const char* s) { return u_write_all(path, s, strlen(s)); }

static bool near3(const float a[3], float x, float y, float z) { return fabsf(a[0] - x) < 1e-4f && fabsf(a[1] - y) < 1e-4f && fabsf(a[2] - z) < 1e-4f; }

/* one sample: made, written, read back by the stage loader */
static void sample(const char* tmp, const char* name, float scale, bool z_up, bool mirror, u32 tris, u32 segs, const float mn[3], const float mx[3])
{
	char src[1100], dst[1100], why[200], line[300];
	SbModel m;
	StModel s;
	snprintf(src, sizeof src, "%s/%s", tmp, name);
	snprintf(dst, sizeof dst, "%s/%s.tumo", tmp, name);
	if (!sb_model_from_file(src, scale, z_up, mirror, &m, why, sizeof why)) { snprintf(line, sizeof line, "%s: %s", name, why); check(false, line); return; }
	u_write_all(dst, m.bytes, m.n);
	if (!stage_model_read(dst, &s)) { snprintf(line, sizeof line, "%s: the stage loader does not read it", name); check(false, line); sb_model_free(&m); return; }
	snprintf(line, sizeof line, "%s: %u vertices, %u triangles (want %u), %u segments (want %u), %u edges, %zu bytes; bounds (%g %g %g)..(%g %g %g)",
	         name, s.vcount, s.ntri_idx / 3, tris, s.nline_idx / 2, segs, s.nedge_idx / 2, m.n, s.bmin[0], s.bmin[1], s.bmin[2], s.bmax[0], s.bmax[1], s.bmax[2]);
	check(s.ntri_idx / 3 == tris && s.nline_idx / 2 == segs && near3(s.bmin, mn[0], mn[1], mn[2]) && near3(s.bmax, mx[0], mx[1], mx[2]), line);
	stage_model_free(&s);
	sb_model_free(&m);
}

/* ---- the shipped models through the import ----------------------------------------------------------- */

typedef struct { float p[9]; } Tri;

static int cmp_tri(const void* a, const void* b) { return memcmp(a, b, sizeof(Tri)); }

/* a model's triangles (or segments) as sorted position lists, each one's corners rotated to start at its smallest */
static Tri* shapes(const StModel* s, bool lines, u32* n)
{
	u32 per = lines ? 2 : 3, cnt = (lines ? s->nline_idx : s->ntri_idx) / per, i, k, r;
	const u32* idx = lines ? s->line : s->tri;
	Tri* t = (Tri*)calloc(cnt ? cnt : 1, sizeof *t);
	for (i = 0; i < cnt; i++) {
		float c[3][3];
		u32 best = 0;
		for (k = 0; k < per; k++) {
			int j;
			memcpy(c[k], s->v + (size_t)idx[i * per + k] * 3, 12);
			for (j = 0; j < 3; j++) if (c[k][j] == 0.0f || c[k][j] != c[k][j]) c[k][j] = 0.0f;   /* -0 and NaN as the import welds them */
		}
		for (k = 1; k < per; k++) if (memcmp(c[k], c[best], 12) < 0) best = k;
		for (r = 0; r < per; r++) memcpy(t[i].p + r * 3, c[(best + r) % per], 12);
		if (lines && memcmp(t[i].p, t[i].p + 3, 12) > 0) { float q[3]; memcpy(q, t[i].p, 12); memcpy(t[i].p, t[i].p + 3, 12); memcpy(t[i].p + 3, q, 12); }
	}
	qsort(t, cnt, sizeof *t, cmp_tri);
	*n = cnt;
	return t;
}

/* the same shapes, those that do not collapse (the import drops faces with two corners on one position) */
static bool same_shapes(const StModel* a, const StModel* b, bool lines)
{
	u32 na, nb, i, m = 0;
	Tri *ta = shapes(a, lines, &na), *tb = shapes(b, lines, &nb);
	bool ok;
	for (i = 0; i < na; i++) {
		const float* p = ta[i].p;
		bool flat = !memcmp(p, p + 3, 12) || (!lines && (!memcmp(p + 3, p + 6, 12) || !memcmp(p, p + 6, 12)));
		if (!flat) ta[m++] = ta[i];
	}
	ok = m == nb && !memcmp(ta, tb, (size_t)m * sizeof *ta);
	free(ta);
	free(tb);
	return ok;
}

typedef struct { const char* dir; int files, same, diff, unread; char tmp[1100]; } Walk;
static void walk(const char* dir, Walk* w);

static void each(const char* name, bool is_dir, void* ctx)
{
	Walk* w = (Walk*)ctx;
	char path[2048], why[200], dst[1200];
	size_t l = strlen(name);
	StModel a, b;
	SbModel m;
	if (!u_join(path, sizeof path, w->dir, name)) return;
	if (is_dir) { const char* keep = w->dir; walk(path, w); w->dir = keep; return; }
	if (l < 5 || _stricmp(name + l - 5, ".tumo")) return;
	if (!stage_model_read(path, &a)) return;               /* empty models: nothing to compare */
	if (!a.ntri_idx && !a.nline_idx) { stage_model_free(&a); return; }   /* an edge list alone: nothing an import draws */
	w->files++;
	snprintf(dst, sizeof dst, "%s/ugcc_model_import.tumo", w->tmp);
	if (!sb_model_from_file(path, 1.0f, false, false, &m, why, sizeof why) || !u_write_all(dst, m.bytes, m.n) || !stage_model_read(dst, &b)) {
		if (w->unread++ < 5) printf("  not imported: %s (%s)\n", path, why);
		stage_model_free(&a);
		if (m.bytes) sb_model_free(&m);
		return;
	}
	if (same_shapes(&a, &b, false) && same_shapes(&a, &b, true)) w->same++;
	else if (w->diff++ < 5) printf("  differs: %s\n", path);
	stage_model_free(&a);
	stage_model_free(&b);
	sb_model_free(&m);
}

static void walk(const char* dir, Walk* w) { w->dir = dir; u_dir_each(dir, each, w); }

int main(int argc, char** argv)
{
	char tmp[1000], p[1100];
	int i;
	snprintf(tmp, sizeof tmp, "%s", getenv("TEMP") ? getenv("TEMP") : ".");
	printf("samples:\n");
	/* an .obj: a cube of six quads (fanned into twelve triangles), a polyline of three segments, a texture coordinate */
	snprintf(p, sizeof p, "%s/cube.obj", tmp);
	write_text(p,
		"# a cube and a polyline\nmtllib cube.mtl\n"
		"v -1 -1 -1\nv 1 -1 -1\nv 1 1 -1\nv -1 1 -1\nv -1 -1 1\nv 1 -1 1\nv 1 1 1\nv -1 1 1\nvt 0 0\n"
		"f 1 2 3 4\nf 5 8 7 6\nf 1 5 6 2\nf 2 6 7 3\nf 3 7 8 4\nf 5 1 4 8\n"
		"v 0 2 0\nv 0 3 0\nv 1 3 0\nv 1 3 1\nl -4 -3 -2 -1\n");
	{
		float mn[3] = { -1, -1, -1 }, mx[3] = { 1, 3, 1 };
		sample(tmp, "cube.obj", 1.0f, false, false, 12, 3, mn, mx);
	}
	{
		/* scaled by 10, Z up turned Y up: (x, y, z) -> (x, z, -y) x 10 */
		float mn[3] = { -10, -10, -30 }, mx[3] = { 10, 10, 10 };
		sample(tmp, "cube.obj", 10.0f, true, false, 12, 3, mn, mx);
	}
	/* a .gltf: a quad of two triangles, 16-bit indices, in a data: buffer; its node moves it by (5, 0, 0) and doubles it */
	{
		/* positions (0,0,0) (1,0,0) (1,1,0) (0,1,0) as floats, then indices 0 1 2 0 2 3 as u16 (48 + 12 bytes) */
		float pos[12] = { 0, 0, 0, 1, 0, 0, 1, 1, 0, 0, 1, 0 };
		u16 idx[6] = { 0, 1, 2, 0, 2, 3 };
		u8 buf[60];
		static const char* b64 = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/";
		char enc[100], json[1400];
		int k, e = 0;
		memcpy(buf, pos, 48);
		memcpy(buf + 48, idx, 12);
		for (k = 0; k < 60; k += 3) {
			u32 v = (u32)buf[k] << 16 | (u32)buf[k + 1] << 8 | buf[k + 2];
			enc[e++] = b64[(v >> 18) & 63]; enc[e++] = b64[(v >> 12) & 63]; enc[e++] = b64[(v >> 6) & 63]; enc[e++] = b64[v & 63];
		}
		enc[e] = '\0';
		snprintf(json, sizeof json,
			"{\"asset\":{\"version\":\"2.0\"},\"scene\":0,\"scenes\":[{\"nodes\":[0]}],"
			"\"nodes\":[{\"mesh\":0,\"translation\":[5,0,0],\"scale\":[2,2,2]}],"
			"\"meshes\":[{\"primitives\":[{\"attributes\":{\"POSITION\":0},\"indices\":1}]}],"
			"\"buffers\":[{\"byteLength\":60,\"uri\":\"data:application/octet-stream;base64,%s\"}],"
			"\"bufferViews\":[{\"buffer\":0,\"byteOffset\":0,\"byteLength\":48},{\"buffer\":0,\"byteOffset\":48,\"byteLength\":12}],"
			"\"accessors\":[{\"bufferView\":0,\"componentType\":5126,\"count\":4,\"type\":\"VEC3\"},{\"bufferView\":1,\"componentType\":5123,\"count\":6,\"type\":\"SCALAR\"}]}", enc);
		snprintf(p, sizeof p, "%s/quad.gltf", tmp);
		write_text(p, json);
		{
			float mn[3] = { 5, 0, 0 }, mx[3] = { 7, 2, 0 };
			sample(tmp, "quad.gltf", 1.0f, false, false, 2, 0, mn, mx);
		}
		/* the same as a .glb: the JSON chunk naming its buffer by no uri, the BIN chunk */
		{
			char j2[1400];
			u8 glb[4096];
			u32 jn, total, at = 0;
			snprintf(j2, sizeof j2,
				"{\"asset\":{\"version\":\"2.0\"},\"nodes\":[{\"mesh\":0}],"
				"\"meshes\":[{\"primitives\":[{\"attributes\":{\"POSITION\":0},\"indices\":1},{\"attributes\":{\"POSITION\":0},\"mode\":3}]}],"
				"\"buffers\":[{\"byteLength\":60}],"
				"\"bufferViews\":[{\"buffer\":0,\"byteOffset\":0,\"byteLength\":48},{\"buffer\":0,\"byteOffset\":48,\"byteLength\":12}],"
				"\"accessors\":[{\"bufferView\":0,\"componentType\":5126,\"count\":4,\"type\":\"VEC3\"},{\"bufferView\":1,\"componentType\":5123,\"count\":6,\"type\":\"SCALAR\"}]}");
			jn = (u32)strlen(j2);
			while (jn % 4) j2[jn++] = ' ';
			total = 12 + 8 + jn + 8 + 60;
			memcpy(glb, "glTF", 4); at = 4;
			glb[at++] = 2; glb[at++] = 0; glb[at++] = 0; glb[at++] = 0;
			memcpy(glb + at, &total, 4); at += 4;
			memcpy(glb + at, &jn, 4); at += 4;
			memcpy(glb + at, "JSON", 4); at += 4;
			memcpy(glb + at, j2, jn); at += jn;
			{ u32 bl = 60; memcpy(glb + at, &bl, 4); at += 4; }
			memcpy(glb + at, "BIN\0", 4); at += 4;
			memcpy(glb + at, buf, 60); at += 60;
			snprintf(p, sizeof p, "%s/quad.glb", tmp);
			u_write_all(p, glb, at);
			{
				/* the triangles and, from the line strip over the four corners, three segments; mirrored */
				float mn[3] = { -1, 0, 0 }, mx[3] = { 0, 1, 0 };
				sample(tmp, "quad.glb", 1.0f, false, true, 2, 3, mn, mx);
			}
		}
	}
	if (argc > 1) {
		Walk w;
		memset(&w, 0, sizeof w);
		snprintf(w.tmp, sizeof w.tmp, "%s", tmp);
		for (i = 1; i < argc; i++) walk(argv[i], &w);
		printf("shipped models through the import: %d read, %d with the same triangles and segments, %d differ, %d not imported\n", w.files, w.same, w.diff, w.unread);
		if (w.diff || w.unread) bad++;
	}
	return bad ? 1 : 0;
}
