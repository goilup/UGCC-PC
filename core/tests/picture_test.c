/*
 * picture_test.c -- pictures made into flat colour models (picture.c) over a folder of PNGs (or one):
 *
 *   picture_test <png or folder> [--colors 16] [--triangles 5000] [--pixels 128] [--one-side]
 *
 * For each picture: it decodes (png.c), is made into layers within the options, and every rectangle of every layer
 * is put back on the pixel grid -- each pixel the layers show must be covered exactly once, by its own colour's
 * layer, and nothing where the picture is see-through; the triangles within the budget (when it says it fits), no
 * layer at 65,536 vertices or more.  Prints the size, colours, triangles of each, and the totals.
 * Exit 0 when every picture passes.
 */
#include <math.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#include "../src/picture.h"
#include "../src/png.h"
#include "../src/ufile.h"

static PicOptions g_opt = { 16, 5000, 128, true, 10.0f };
static int g_files, g_bad, g_fit;
static double g_tris;
static const char* g_dir;

static bool check(const char* name, const PicResult* r)
{
	u8* cov = (u8*)calloc((size_t)r->w * r->h, 1);
	s16* who = (s16*)malloc((size_t)r->w * r->h * sizeof *who);
	float px = g_opt.width / (float)(r->w > r->h ? r->w : r->h), e = 0.02f;
	u32 i, k, bad = 0;
	if (!cov || !who) { free(cov); free(who); return false; }
	for (i = 0; i < r->nlayers; i++) {
		const PicLayer* L = &r->layers[i];
		if (L->nv >= 65536) { printf("  %s: layer %u has %u vertices\n", name, i, L->nv); bad++; }
		for (k = 0; k + 3 < L->nv; k += 4) {
			const float* v = L->v + 3 * (size_t)k;
			int x0 = (int)lroundf(0.5f * r->w - v[0] / px + e), x1 = (int)lroundf(0.5f * r->w - v[3] / px - e);   /* (x runs to -x) */
			int y0 = (int)lroundf(0.5f * r->h - v[1] / px + e), y1 = (int)lroundf(0.5f * r->h - v[7] / px - e);
			int x, y;
			for (y = y0; y < y1; y++)
				for (x = x0; x < x1; x++) {
					size_t p = (size_t)y * r->w + x;
					if (x < 0 || y < 0 || x >= (int)r->w || y >= (int)r->h) { bad++; continue; }
					cov[p]++;
					who[p] = (s16)i;
				}
		}
	}
	for (k = 0; k < r->w * r->h; k++) {
		const u8* q = r->rgba + 4 * (size_t)k;
		if (!q[3]) { if (cov[k]) bad++; continue; }
		if (cov[k] != 1) { bad++; continue; }
		if (r->layers[who[k]].rgba != (((u32)q[0] << 24) | ((u32)q[1] << 16) | ((u32)q[2] << 8) | 0xffu)) bad++;
	}
	free(cov);
	free(who);
	if (bad) printf("  %s: %u pixels wrong\n", name, bad);
	return !bad;
}

static void one(const char* path)
{
	size_t n = 0;
	u8* d = u_read_all(path, &n, 64u << 20);
	u8* img = NULL;
	u32 w, h;
	const char* why;
	PicResult r;
	if (!d) { printf("  %s: cannot be read\n", u_basename(path)); g_bad++; return; }
	g_files++;
	why = png_decode(d, n, &img, &w, &h);
	free(d);
	if (why) { printf("  %s: %s\n", u_basename(path), why); g_bad++; return; }
	why = pic_make(img, w, h, &g_opt, &r);
	free(img);
	if (why) { printf("  %s (%ux%u): %s\n", u_basename(path), w, h, why); if (strstr(why, "opaque")) g_files--; else g_bad++; return; }
	if (!check(u_basename(path), &r) || (r.fits && r.triangles > g_opt.triangles)) g_bad++;
	if (r.fits) g_fit++;
	g_tris += r.triangles;
	printf("  %-40s %4ux%-4u -> %3ux%-3u %2u colours %6u triangles%s (largest layer %u vertices)\n", u_basename(path), w, h, r.w, r.h, r.nlayers, r.triangles,
	       r.fits ? "" : " OVER", r.max_vertices);
	pic_free(&r);
}

static void each(const char* name, bool is_dir, void* ctx)
{
	char p[1024];
	size_t l = strlen(name);
	(void)ctx;
	if (is_dir || l < 4 || (strcmp(name + l - 4, ".png") && strcmp(name + l - 4, ".PNG"))) return;
	u_join(p, sizeof p, g_dir, name);
	one(p);
}

int main(int argc, char** argv)
{
	int i;
	if (argc < 2) { fprintf(stderr, "usage: picture_test <png or folder> [--colors 16] [--triangles 5000] [--pixels 128] [--one-side]\n"); return 2; }
	for (i = 2; i < argc; i++) {
		if (!strcmp(argv[i], "--colors") && i + 1 < argc) g_opt.colors = (u32)atoi(argv[++i]);
		else if (!strcmp(argv[i], "--triangles") && i + 1 < argc) g_opt.triangles = (u32)atoi(argv[++i]);
		else if (!strcmp(argv[i], "--pixels") && i + 1 < argc) g_opt.pixels = (u32)atoi(argv[++i]);
		else if (!strcmp(argv[i], "--one-side")) g_opt.both_sides = false;
	}
	printf("at most %u colours, %u triangles, %u pixels across, %s\n", g_opt.colors, g_opt.triangles, g_opt.pixels, g_opt.both_sides ? "both sides" : "one side");
	if (u_is_dir(argv[1])) { g_dir = argv[1]; u_dir_each(argv[1], each, NULL); }
	else one(argv[1]);
	printf("%d pictures: %d failed; %d within the budget; %.0f triangles each on average\n", g_files, g_bad, g_fit, g_files ? g_tris / g_files : 0.0);
	return g_bad ? 1 : 0;
}
