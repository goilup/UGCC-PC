/*
 * picture.c -- implements picture.h.
 */
#include <math.h>
#include <stdlib.h>
#include <string.h>

#include "picture.h"

typedef struct { u16 x, y, w, h; } Rect;

/* ---- the crop and the scaling ------------------------------------------------------------------- */

static bool opaque_box(const u8* p, u32 w, u32 h, u32* bx, u32* by, u32* bw, u32* bh)
{
	u32 x, y, x0 = w, y0 = h, x1 = 0, y1 = 0;
	for (y = 0; y < h; y++)
		for (x = 0; x < w; x++)
			if (p[4 * ((size_t)y * w + x) + 3] >= 128) {
				if (x < x0) x0 = x;
				if (x > x1) x1 = x;
				if (y < y0) y0 = y;
				if (y > y1) y1 = y;
			}
	if (x0 > x1) return false;
	*bx = x0; *by = y0; *bw = x1 - x0 + 1; *bh = y1 - y0 + 1;
	return true;
}

/* the crop (cx, cy, cw x ch of a w-wide picture) at tw x th: area averaged, colour weighted by alpha */
static void scale_down(const u8* src, u32 w, u32 cx, u32 cy, u32 cw, u32 ch, u32 tw, u32 th, u8* dst)
{
	u32 x, y;
	for (y = 0; y < th; y++) {
		u32 sy0 = (u32)((u64)y * ch / th), sy1 = (u32)((u64)(y + 1) * ch / th);
		if (sy1 <= sy0) sy1 = sy0 + 1;
		for (x = 0; x < tw; x++) {
			u32 sx0 = (u32)((u64)x * cw / tw), sx1 = (u32)((u64)(x + 1) * cw / tw), sx, sy, n = 0;
			double r = 0, g = 0, b = 0, a = 0;
			u8* o = dst + 4 * ((size_t)y * tw + x);
			if (sx1 <= sx0) sx1 = sx0 + 1;
			for (sy = sy0; sy < sy1; sy++)
				for (sx = sx0; sx < sx1; sx++) {
					const u8* q = src + 4 * ((size_t)(cy + sy) * w + cx + sx);
					double al = q[3];
					r += q[0] * al; g += q[1] * al; b += q[2] * al; a += al;
					n++;
				}
			if (a > 0) { o[0] = (u8)(r / a + 0.5); o[1] = (u8)(g / a + 0.5); o[2] = (u8)(b / a + 0.5); }
			else o[0] = o[1] = o[2] = 0;
			o[3] = (u8)(a / n + 0.5);
		}
	}
}

/* ---- the colours --------------------------------------------------------------------------------- */

typedef struct { u32 rgb, count; } Hist;

static int cmp_ch;
static int cmp_hist(const void* a, const void* b)
{
	u32 x = (((const Hist*)a)->rgb >> cmp_ch) & 255, y = (((const Hist*)b)->rgb >> cmp_ch) & 255;
	return x < y ? -1 : x > y;
}

/* the opaque pixels' colours (24-bit) and how often each comes, in *out (a new block); the number of them */
static u32 histogram(const u8* img, u32 n, Hist** out)
{
	u32 cap = 1, i, nh = 0;
	u32* keys;
	u32* vals;
	Hist* h;
	while (cap < 2 * n + 16) cap <<= 1;
	keys = (u32*)malloc(cap * sizeof *keys);
	vals = (u32*)calloc(cap, sizeof *vals);
	h = (Hist*)malloc((n + 1) * sizeof *h);
	if (!keys || !vals || !h) { free(keys); free(vals); free(h); *out = NULL; return 0; }
	memset(keys, 0xff, cap * sizeof *keys);
	for (i = 0; i < n; i++) {
		const u8* p = img + 4 * (size_t)i;
		u32 c, k;
		if (p[3] < 128) continue;
		c = ((u32)p[0] << 16) | ((u32)p[1] << 8) | p[2];
		for (k = (c * 2654435761u) & (cap - 1); keys[k] != 0xffffffffu && keys[k] != c; k = (k + 1) & (cap - 1)) {}
		if (keys[k] == 0xffffffffu) { keys[k] = c; vals[k] = nh; h[nh].rgb = c; h[nh].count = 0; nh++; }
		h[vals[k]].count++;
	}
	free(keys);
	free(vals);
	*out = h;
	return nh;
}

/* median cut of h[0..nh) into at most k boxes (their count-weighted means in pal[]); the number of colours */
static u32 median_cut(Hist* h, u32 nh, u32 k, u32* pal)
{
	u32 box[PIC_MAX_COLORS][2], nb = 1, i, j;
	box[0][0] = 0; box[0][1] = nh;
	while (nb < k) {
		/* the box with the widest spread in one channel (its colours are all different, so 2 or more spread) */
		u32 best = nb, bch = 0, brange = 0;
		for (i = 0; i < nb; i++) {
			u32 lo[3] = { 255, 255, 255 }, hi[3] = { 0, 0, 0 }, c;
			if (box[i][1] - box[i][0] < 2) continue;
			for (j = box[i][0]; j < box[i][1]; j++)
				for (c = 0; c < 3; c++) {
					u32 v = (h[j].rgb >> (16 - 8 * c)) & 255;
					if (v < lo[c]) lo[c] = v;
					if (v > hi[c]) hi[c] = v;
				}
			for (c = 0; c < 3; c++)
				if (hi[c] - lo[c] > brange) { brange = hi[c] - lo[c]; bch = c; best = i; }
		}
		if (best == nb) break;
		{
			u32 a = box[best][0], b = box[best][1], total = 0, run = 0, cut;
			cmp_ch = 16 - 8 * (int)bch;
			qsort(h + a, b - a, sizeof *h, cmp_hist);
			for (j = a; j < b; j++) total += h[j].count;
			for (cut = a; cut < b - 1; cut++) { run += h[cut].count; if (2 * run >= total) break; }
			cut++;                                               /* [a, cut) and [cut, b), both non-empty */
			if (cut >= b) cut = b - 1;
			box[best][1] = cut;
			box[nb][0] = cut; box[nb][1] = b;
			nb++;
		}
	}
	for (i = 0; i < nb; i++) {
		double r = 0, g = 0, b = 0, n = 0;
		for (j = box[i][0]; j < box[i][1]; j++) {
			r += (double)((h[j].rgb >> 16) & 255) * h[j].count;
			g += (double)((h[j].rgb >> 8) & 255) * h[j].count;
			b += (double)(h[j].rgb & 255) * h[j].count;
			n += h[j].count;
		}
		pal[i] = ((u32)(r / n + 0.5) << 16) | ((u32)(g / n + 0.5) << 8) | (u32)(b / n + 0.5);
	}
	return nb;
}

static u32 dist2(u32 a, u32 b)
{
	int dr = (int)((a >> 16) & 255) - (int)((b >> 16) & 255), dg = (int)((a >> 8) & 255) - (int)((b >> 8) & 255), db = (int)(a & 255) - (int)(b & 255);
	return (u32)(dr * dr + dg * dg + db * db);
}

/* each pixel's colour (-1: left out) at most k colours; their colours in pal[]; the number of them.  *exact: the
 * picture's own colours (no more of them than k). */
static u32 quantize(const u8* img, u32 w, u32 h, u32 k, u32* pal, s16* label, bool* exact)
{
	u32 n = w * h, nh, np, i;
	Hist* hist;
	nh = histogram(img, n, &hist);
	if (!hist) return 0;
	*exact = nh <= k;
	if (*exact) { for (i = 0; i < nh; i++) pal[i] = hist[i].rgb; np = nh; }
	else np = median_cut(hist, nh, k, pal);
	free(hist);
	for (i = 0; i < n; i++) {
		const u8* p = img + 4 * (size_t)i;
		u32 c, j, best = 0, bd = 0xffffffffu;
		if (p[3] < 128) { label[i] = -1; continue; }
		c = ((u32)p[0] << 16) | ((u32)p[1] << 8) | p[2];
		for (j = 0; j < np; j++) { u32 d = dist2(c, pal[j]); if (d < bd) { bd = d; best = j; } if (!d) break; }
		label[i] = (s16)best;
	}
	if (!*exact) {
		/* a lone pixel among one other colour takes it (noise costs the most rectangles) */
		s16* l2 = (s16*)malloc(n * sizeof *l2);
		if (l2) {
			u32 x, y;
			memcpy(l2, label, n * sizeof *l2);
			for (y = 0; y < h; y++)
				for (x = 0; x < w; x++) {
					s16 c = label[y * w + x], nb[4];
					int m = 0, a, b, same = 0;
					if (c < 0) continue;
					if (x > 0) nb[m++] = label[y * w + x - 1];
					if (x + 1 < w) nb[m++] = label[y * w + x + 1];
					if (y > 0) nb[m++] = label[(y - 1) * w + x];
					if (y + 1 < h) nb[m++] = label[(y + 1) * w + x];
					for (a = 0; a < m; a++) if (nb[a] == c) same = 1;
					if (same || m < 3) continue;
					for (a = 0; a < m; a++) {
						int cnt = 0;
						if (nb[a] < 0) continue;
						for (b = 0; b < m; b++) cnt += nb[b] == nb[a];
						if (cnt >= 3) { l2[y * w + x] = nb[a]; break; }
					}
				}
			memcpy(label, l2, n * sizeof *l2);
			free(l2);
		}
	}
	return np;
}

/* ---- the rectangles ------------------------------------------------------------------------------ */

/* the rectangles of every colour, greedy along rows (cols: along columns); per-colour counts in cnt[]; rects (if
 * not NULL, room for w x h) gets them colour by colour in scan order, *colour_of each one's colour */
static u32 rects_greedy(const s16* label, u32 w, u32 h, bool cols, u32* cnt, Rect* rects, s16* colour_of)
{
	u8* cov = (u8*)calloc((size_t)w * h, 1);
	u32 i, j, n = 0, I = cols ? w : h, J = cols ? h : w;
	if (!cov) return 0xffffffffu;
	if (cnt) memset(cnt, 0, PIC_MAX_COLORS * sizeof *cnt);
#define AT(a, b) (cols ? (size_t)(b) * w + (a) : (size_t)(a) * w + (b))
	for (i = 0; i < I; i++)
		for (j = 0; j < J; j++) {
			s16 c = label[AT(i, j)];
			u32 len = 0, dep = 1, k;
			if (c < 0 || cov[AT(i, j)]) continue;
			while (j + len < J && label[AT(i, j + len)] == c && !cov[AT(i, j + len)]) len++;
			for (;;) {
				if (i + dep >= I) break;
				for (k = 0; k < len; k++) if (label[AT(i + dep, j + k)] != c || cov[AT(i + dep, j + k)]) break;
				if (k < len) break;
				dep++;
			}
			{
				u32 a, b;
				for (a = 0; a < dep; a++) for (b = 0; b < len; b++) cov[AT(i + a, j + b)] = 1;
			}
			if (cnt) cnt[c]++;
			if (rects) {
				Rect* r = &rects[n];
				if (cols) { r->x = (u16)i; r->y = (u16)j; r->w = (u16)dep; r->h = (u16)len; }
				else { r->x = (u16)j; r->y = (u16)i; r->w = (u16)len; r->h = (u16)dep; }
				colour_of[n] = c;
			}
			n++;
		}
#undef AT
	free(cov);
	return n;
}

/* rectangles for every colour, each colour by the scan with fewer; per-colour counts in cnt[] (the total returned);
 * rects / colour_of as rects_greedy (room for 2 x w x h when given) */
static u32 rects_best(const s16* label, u32 w, u32 h, u32 ncol, u32* cnt, Rect* rects, s16* colour_of)
{
	u32 cr[PIC_MAX_COLORS], cc[PIC_MAX_COLORS], i, total = 0;
	if (rects_greedy(label, w, h, false, cr, NULL, NULL) == 0xffffffffu || rects_greedy(label, w, h, true, cc, NULL, NULL) == 0xffffffffu) return 0xffffffffu;
	for (i = 0; i < ncol; i++) { cnt[i] = cr[i] <= cc[i] ? cr[i] : cc[i]; total += cnt[i]; }
	if (rects) {
		/* both scans, then keep each colour's from the better */
		Rect* tmp = rects + (size_t)w * h;
		s16* tc = colour_of + (size_t)w * h;
		u32 na = rects_greedy(label, w, h, false, NULL, rects, colour_of), nb = rects_greedy(label, w, h, true, NULL, tmp, tc), k, m = 0;
		for (k = 0; k < na; k++) if (cr[colour_of[k]] <= cc[colour_of[k]]) { rects[m] = rects[k]; colour_of[m] = colour_of[k]; m++; }
		for (k = 0; k < nb; k++) if (cr[tc[k]] > cc[tc[k]]) { rects[m] = tmp[k]; colour_of[m] = tc[k]; m++; }
	}
	return total;
}

/* ---- the result ------------------------------------------------------------------------------------ */

void pic_free(PicResult* r)
{
	u32 i;
	if (!r) return;
	for (i = 0; i < r->nlayers; i++) { free(r->layers[i].v); free(r->layers[i].tri); }
	free(r->layers);
	free(r->rgba);
	memset(r, 0, sizeof *r);
}

static int cmp_layer(const void* a, const void* b)
{
	u32 x = ((const PicLayer*)a)->pixels, y = ((const PicLayer*)b)->pixels;
	return x > y ? -1 : x < y;
}

/* the layers of a picture already sized and coloured */
static const char* make_layers(const s16* label, const u32* pal, u32 np, u32 w, u32 h, const PicOptions* o, PicResult* out)
{
	Rect* rects = (Rect*)malloc(2 * (size_t)w * h * sizeof *rects);
	s16* colour_of = (s16*)malloc(2 * (size_t)w * h * sizeof *colour_of);
	u32 cnt[PIC_MAX_COLORS], nr, i, k, sides = o->both_sides ? 2 : 1;
	float px = o->width / (float)(w > h ? w : h), e = 0.02f;
	if (!rects || !colour_of) { free(rects); free(colour_of); return "out of memory"; }
	nr = rects_best(label, w, h, np, cnt, rects, colour_of);
	out->w = w;
	out->h = h;
	out->layers = (PicLayer*)calloc(np ? np : 1, sizeof *out->layers);
	out->rgba = (u8*)calloc((size_t)w * h, 4);
	if (nr == 0xffffffffu || !out->layers || !out->rgba) { free(rects); free(colour_of); pic_free(out); return "out of memory"; }
	for (i = 0; i < np; i++) {
		PicLayer* L = &out->layers[i];
		L->rgba = (pal[i] << 8) | 0xffu;
		L->rects = cnt[i];
		L->v = (float*)malloc((size_t)(cnt[i] ? cnt[i] : 1) * 4 * 3 * sizeof *L->v);
		L->tri = (u32*)malloc((size_t)(cnt[i] ? cnt[i] : 1) * 2 * sides * 3 * sizeof *L->tri);
		if (!L->v || !L->tri) { free(rects); free(colour_of); out->nlayers = np; pic_free(out); return "out of memory"; }
	}
	out->nlayers = np;
	for (k = 0; k < (u32)w * h; k++) {
		s16 c = label[k];
		if (c < 0) continue;
		out->layers[c].pixels++;
		out->rgba[4 * (size_t)k] = (u8)(pal[c] >> 16);
		out->rgba[4 * (size_t)k + 1] = (u8)(pal[c] >> 8);
		out->rgba[4 * (size_t)k + 2] = (u8)pal[c];
		out->rgba[4 * (size_t)k + 3] = 255;
	}
	for (k = 0; k < nr; k++) {
		const Rect* r = &rects[k];
		PicLayer* L = &out->layers[colour_of[k]];
		float x0 = (0.5f * w - ((float)r->x - e)) * px, x1 = (0.5f * w - ((float)(r->x + r->w) + e)) * px;   /* (the picture's right is the stage's: -x) */
		float y0 = (0.5f * h - ((float)r->y - e)) * px, y1 = (0.5f * h - ((float)(r->y + r->h) + e)) * px;
		u32 b = L->nv;
		float* v = L->v + 3 * (size_t)b;
		u32* t = L->tri + 3 * (size_t)L->ntri;
		/* top left, top right, bottom right, bottom left; the front faces -z, counter-clockwise to a camera behind it looking
		 * along +z (the stage's right is -x: right / up / ahead = (-1, 0, 0), (0, 1, 0), (0, 0, 1) at heading 0), so it reads
		 * as the file does from behind the rider */
		v[0] = x0; v[1] = y0; v[2] = 0; v[3] = x1; v[4] = y0; v[5] = 0; v[6] = x1; v[7] = y1; v[8] = 0; v[9] = x0; v[10] = y1; v[11] = 0;
		t[0] = b; t[1] = b + 3; t[2] = b + 2; t[3] = b; t[4] = b + 2; t[5] = b + 1;
		L->ntri += 2;
		if (sides == 2) { t[6] = b; t[7] = b + 2; t[8] = b + 3; t[9] = b; t[10] = b + 1; t[11] = b + 2; L->ntri += 2; }
		L->nv += 4;
	}
	free(rects);
	free(colour_of);
	out->triangles = 0;
	out->max_vertices = 0;
	for (i = 0; i < np; i++) { out->triangles += out->layers[i].ntri; if (out->layers[i].nv > out->max_vertices) out->max_vertices = out->layers[i].nv; }
	qsort(out->layers, np, sizeof *out->layers, cmp_layer);
	return NULL;
}

const char* pic_make(const u8* rgba, u32 w, u32 h, const PicOptions* opt, PicResult* out)
{
	static const u32 k_sizes[] = { 512, 448, 384, 320, 256, 224, 192, 160, 128, 112, 96, 80, 64, 56, 48, 40, 32, 24, 16, 12, 8 };
	static const u32 k_cols[] = { 32, 24, 16, 12, 10, 8, 6, 5, 4, 3, 2 };
	PicOptions o = *opt;
	u32 bx, by, bw, bh, L, s0, si, sides, sizes[24], nsizes = 0, cols[16], ncols = 0, i;
	u8* img = NULL;
	s16* label = NULL;
	u32 pal[PIC_MAX_COLORS];
	const char* why = NULL;
	memset(out, 0, sizeof *out);
	if (o.colors < 2) o.colors = 2;
	if (o.colors > PIC_MAX_COLORS) o.colors = PIC_MAX_COLORS;
	if (o.pixels < 8) o.pixels = 8;
	if (o.pixels > 512) o.pixels = 512;
	if (!(o.width > 0)) o.width = 10.0f;
	sides = o.both_sides ? 2 : 1;
	if (!rgba || !w || !h) return "an empty picture";
	if (!opaque_box(rgba, w, h, &bx, &by, &bw, &bh)) return "the picture has no pixel more than half opaque";
	L = bw > bh ? bw : bh;
	s0 = L < o.pixels ? L : o.pixels;
	sizes[nsizes++] = s0;
	for (i = 0; i < sizeof k_sizes / sizeof *k_sizes; i++) if (k_sizes[i] < s0) sizes[nsizes++] = k_sizes[i];
	cols[ncols++] = o.colors;
	for (i = 0; i < sizeof k_cols / sizeof *k_cols; i++) if (k_cols[i] < o.colors) cols[ncols++] = k_cols[i];
	for (si = 0; si < nsizes; si++) {
		u32 s = sizes[si], tw = (u32)((u64)bw * s / L), th = (u32)((u64)bh * s / L), ci, last_np = 0;
		if (s == L) { tw = bw; th = bh; }
		if (!tw) tw = 1;
		if (!th) th = 1;
		free(img);
		free(label);
		img = (u8*)malloc((size_t)tw * th * 4);
		label = (s16*)malloc((size_t)tw * th * sizeof *label);
		if (!img || !label) { why = "out of memory"; break; }
		if (s == L) { u32 y; for (y = 0; y < th; y++) memcpy(img + 4 * (size_t)y * tw, rgba + 4 * ((size_t)(by + y) * w + bx), 4 * (size_t)tw); }
		else scale_down(rgba, w, bx, by, bw, bh, tw, th, img);
		for (ci = 0; ci < ncols; ci++) {
			u32 cnt[PIC_MAX_COLORS], np, tris;
			bool exact = false, last = si + 1 == nsizes && ci + 1 == ncols;
			np = quantize(img, tw, th, cols[ci], pal, label, &exact);
			if (!np) { if (ci + 1 < ncols) continue; why = "the picture has no pixel more than half opaque at this size"; break; }
			if (np == last_np && !last) continue;               /* fewer colours asked than it has: the same again */
			last_np = np;
			tris = rects_best(label, tw, th, np, cnt, NULL, NULL);
			if (tris == 0xffffffffu) { why = "out of memory"; break; }
			tris *= 2 * sides;
			if (tris <= o.triangles || last) {
				why = make_layers(label, pal, np, tw, th, &o, out);
				if (!why) out->fits = tris <= o.triangles;
				free(img);
				free(label);
				return why;
			}
			(void)exact;                                        /* (fewer colours before a smaller size: pixel art keeps its lines) */
		}
		if (why) break;
	}
	free(img);
	free(label);
	return why ? why : "the picture could not be made";
}
