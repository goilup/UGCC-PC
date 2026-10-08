/*
 * png.c -- implements png.h (the PNG specification, ISO/IEC 15948: chunks, IHDR / PLTE / tRNS / IDAT, filter
 * method 0, interlace methods 0 and 1).  Chunk CRCs are not checked: the image data's zlib Adler-32 is.
 */
#include <stdlib.h>
#include <string.h>

#include "gz.h"
#include "png.h"

static u32 be32(const u8* p) { return ((u32)p[0] << 24) | ((u32)p[1] << 16) | ((u32)p[2] << 8) | p[3]; }

static u8 paeth(int a, int b, int c)
{
	int p = a + b - c, pa = abs(p - a), pb = abs(p - b), pc = abs(p - c);
	return (u8)(pa <= pb && pa <= pc ? a : pb <= pc ? b : c);
}

/* one sample of row `row` at sample index i (depth 1..16 bits; 16 gives the full value) */
static u32 sample(const u8* row, u32 i, u32 depth)
{
	if (depth == 8) return row[i];
	if (depth == 16) return ((u32)row[2 * i] << 8) | row[2 * i + 1];
	{
		u32 bit = i * depth;
		return (row[bit >> 3] >> (8 - depth - (bit & 7))) & ((1u << depth) - 1u);
	}
}

/* a sample scaled to 8 bits */
static u8 to8(u32 v, u32 depth)
{
	if (depth == 8) return (u8)v;
	if (depth == 16) return (u8)(v >> 8);
	return (u8)(v * 255u / ((1u << depth) - 1u));
}

const char* png_decode(const u8* d, size_t n, u8** rgba, u32* w, u32* h)
{
	static const u8 sig[8] = { 0x89, 'P', 'N', 'G', 13, 10, 26, 10 };
	static const u32 ax0[7] = { 0, 4, 0, 2, 0, 1, 0 }, ay0[7] = { 0, 0, 4, 0, 2, 0, 1 }, adx[7] = { 8, 8, 4, 4, 2, 2, 1 }, ady[7] = { 8, 8, 8, 4, 4, 2, 2 };
	u32 W = 0, H = 0, depth = 0, ctype = 0, inter = 0, npal = 0, ch, bits, bpp, pass, passes;
	u8 pal[256][4];
	bool have_ihdr = false, have_key = false;
	u32 key[3] = { 0, 0, 0 };
	u8 *idat = NULL, *raw = NULL, *img = NULL, *prev = NULL, *cur = NULL;
	size_t nidat = 0, cap = 0, nraw = 0, at = 8, used = 0;
	const char* why = NULL;
	*rgba = NULL;
	*w = *h = 0;
	if (n < 8 || memcmp(d, sig, 8)) return "not a PNG";
	memset(pal, 255, sizeof pal);
	/* the chunks */
	while (at + 12 <= n) {
		u32 len = be32(d + at);
		const u8* t = d + at + 4;
		const u8* c = d + at + 8;
		if (len > n - at - 12) { why = "PNG: a chunk runs past the end"; goto fail; }
		if (!memcmp(t, "IHDR", 4)) {
			if (len < 13) { why = "PNG: a short IHDR"; goto fail; }
			W = be32(c); H = be32(c + 4); depth = c[8]; ctype = c[9]; inter = c[12];
			if (c[10] || c[11]) { why = "PNG: an unknown compression or filter method"; goto fail; }
			if (inter > 1) { why = "PNG: an unknown interlace method"; goto fail; }
			have_ihdr = true;
		} else if (!memcmp(t, "PLTE", 4)) {
			u32 k;
			npal = len / 3 > 256 ? 256 : len / 3;
			for (k = 0; k < npal; k++) { pal[k][0] = c[3 * k]; pal[k][1] = c[3 * k + 1]; pal[k][2] = c[3 * k + 2]; pal[k][3] = 255; }
		} else if (!memcmp(t, "tRNS", 4)) {
			if (ctype == 3) { u32 k; for (k = 0; k < len && k < 256; k++) pal[k][3] = c[k]; }
			else if (ctype == 0 && len >= 2) { key[0] = ((u32)c[0] << 8) | c[1]; have_key = true; }
			else if (ctype == 2 && len >= 6) { key[0] = ((u32)c[0] << 8) | c[1]; key[1] = ((u32)c[2] << 8) | c[3]; key[2] = ((u32)c[4] << 8) | c[5]; have_key = true; }
		} else if (!memcmp(t, "IDAT", 4)) {
			if (nidat + len > cap) {
				size_t nc = (nidat + len) * 2 + 4096;
				u8* q = (u8*)realloc(idat, nc);
				if (!q) { why = "out of memory"; goto fail; }
				idat = q;
				cap = nc;
			}
			memcpy(idat + nidat, c, len);
			nidat += len;
		} else if (!memcmp(t, "IEND", 4)) {
			break;
		} else if (!(t[0] & 32)) {
			why = "PNG: a critical chunk this reader does not know";
			goto fail;
		}
		at += 12u + len;
	}
	if (!have_ihdr) { why = "PNG: no IHDR"; goto fail; }
	if (!W || !H || W > PNG_MAX_SIDE || H > PNG_MAX_SIDE) { why = "PNG: the picture is empty or bigger than 8192 pixels across"; goto fail; }
	switch (ctype) {
	case 0: ch = 1; if (depth != 1 && depth != 2 && depth != 4 && depth != 8 && depth != 16) why = "PNG: a bad bit depth"; break;
	case 2: ch = 3; if (depth != 8 && depth != 16) why = "PNG: a bad bit depth"; break;
	case 3: ch = 1; if (depth != 1 && depth != 2 && depth != 4 && depth != 8) why = "PNG: a bad bit depth"; if (!npal) why = "PNG: a palette picture without a palette"; break;
	case 4: ch = 2; if (depth != 8 && depth != 16) why = "PNG: a bad bit depth"; break;
	case 6: ch = 4; if (depth != 8 && depth != 16) why = "PNG: a bad bit depth"; break;
	default: ch = 0; why = "PNG: an unknown colour type"; break;
	}
	if (why) goto fail;
	if (!nidat) { why = "PNG: no image data"; goto fail; }
	bits = ch * depth;
	bpp = bits >= 8 ? bits / 8 : 1;
	{
		/* the most the image data can inflate to: a filter byte and a row for every row of every pass */
		size_t most = (size_t)H * (1 + ((size_t)W * bits + 7) / 8) + 7 * (size_t)(H + 8);
		why = gz_unzlib(idat, nidat, &raw, &nraw, most + 64);
		if (why) goto fail;
	}
	img = (u8*)calloc((size_t)W * H, 4);
	prev = (u8*)calloc(((size_t)W * bits + 7) / 8 + 8, 1);
	cur = (u8*)calloc(((size_t)W * bits + 7) / 8 + 8, 1);
	if (!img || !prev || !cur) { why = "out of memory"; goto fail; }
	passes = inter ? 7 : 1;
	for (pass = 0; pass < passes; pass++) {
		u32 x0 = inter ? ax0[pass] : 0, y0 = inter ? ay0[pass] : 0, dx = inter ? adx[pass] : 1, dy = inter ? ady[pass] : 1;
		u32 pw = W > x0 ? (W - x0 + dx - 1) / dx : 0, ph = H > y0 ? (H - y0 + dy - 1) / dy : 0, y;
		size_t rb = ((size_t)pw * bits + 7) / 8;
		if (!pw || !ph) continue;
		memset(prev, 0, rb + 8);
		for (y = 0; y < ph; y++) {
			u32 x;
			size_t i;
			u8 f;
			if (used + 1 + rb > nraw) { why = "PNG: the image data is short"; goto fail; }
			f = raw[used];
			memcpy(cur, raw + used + 1, rb);
			used += 1 + rb;
			for (i = 0; i < rb; i++) {
				int a = i >= bpp ? cur[i - bpp] : 0, b = prev[i], c = i >= bpp ? prev[i - bpp] : 0;
				switch (f) {
				case 0: break;
				case 1: cur[i] = (u8)(cur[i] + a); break;
				case 2: cur[i] = (u8)(cur[i] + b); break;
				case 3: cur[i] = (u8)(cur[i] + ((a + b) >> 1)); break;
				case 4: cur[i] = (u8)(cur[i] + paeth(a, b, c)); break;
				default: why = "PNG: a bad filter"; goto fail;
				}
			}
			for (x = 0; x < pw; x++) {
				u8* o = img + 4 * ((size_t)(y0 + y * dy) * W + x0 + x * dx);
				u32 s0, s1, s2;
				switch (ctype) {
				case 0:
					s0 = sample(cur, x, depth);
					o[0] = o[1] = o[2] = to8(s0, depth);
					o[3] = have_key && s0 == key[0] ? 0 : 255;
					break;
				case 2:
					s0 = sample(cur, 3 * x, depth); s1 = sample(cur, 3 * x + 1, depth); s2 = sample(cur, 3 * x + 2, depth);
					o[0] = to8(s0, depth); o[1] = to8(s1, depth); o[2] = to8(s2, depth);
					o[3] = have_key && s0 == key[0] && s1 == key[1] && s2 == key[2] ? 0 : 255;
					break;
				case 3:
					s0 = sample(cur, x, depth);
					if (s0 >= npal) { why = "PNG: a colour past the palette"; goto fail; }
					memcpy(o, pal[s0], 4);
					break;
				case 4:
					o[0] = o[1] = o[2] = to8(sample(cur, 2 * x, depth), depth);
					o[3] = to8(sample(cur, 2 * x + 1, depth), depth);
					break;
				default:
					o[0] = to8(sample(cur, 4 * x, depth), depth); o[1] = to8(sample(cur, 4 * x + 1, depth), depth);
					o[2] = to8(sample(cur, 4 * x + 2, depth), depth); o[3] = to8(sample(cur, 4 * x + 3, depth), depth);
					break;
				}
			}
			memcpy(prev, cur, rb);
		}
	}
	free(idat); free(raw); free(prev); free(cur);
	*rgba = img;
	*w = W;
	*h = H;
	return NULL;
fail:
	free(idat); free(raw); free(img); free(prev); free(cur);
	return why;
}
