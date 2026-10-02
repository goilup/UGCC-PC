/*
 * texdec.c -- implements texdec.h.
 */
#include <string.h>

#include "texdec.h"

static u32 le16(const u8* p) { return p[0] | ((u32)p[1] << 8); }
static u32 le32(const u8* p) { return p[0] | ((u32)p[1] << 8) | ((u32)p[2] << 16) | ((u32)p[3] << 24); }

u32 tex_unit_bytes(int fmt)
{
	switch (fmt) {
	case TEX_RGBA8: return 4;
	case TEX_BC1:   return 8;
	case TEX_BC2: case TEX_BC3: case TEX_BC7: return 16;
	default: return 0;
	}
}

bool tex_is_block(int fmt) { return fmt == TEX_BC1 || fmt == TEX_BC2 || fmt == TEX_BC3 || fmt == TEX_BC7; }

/* ---- BC1 / BC2 / BC3 ------------------------------------------------------------- */

static void rgb565(u32 c, u8 out[4])
{
	u32 r = (c >> 11) & 31, g = (c >> 5) & 63, b = c & 31;
	out[0] = (u8)((r * 527 + 23) >> 6);
	out[1] = (u8)((g * 259 + 33) >> 6);
	out[2] = (u8)((b * 527 + 23) >> 6);
	out[3] = 255;
}

/* one colour block; `four` = the 4-colour mode BC2 / BC3 always use */
static void bc1_block(const u8* b, u8 px[16][4], bool four)
{
	u8 c[4][4];
	u32 c0 = le16(b), c1 = le16(b + 2), bits = le32(b + 4), i, k;
	rgb565(c0, c[0]);
	rgb565(c1, c[1]);
	if (c0 > c1 || four) {
		for (k = 0; k < 3; k++) {
			c[2][k] = (u8)((2 * c[0][k] + c[1][k] + 1) / 3);
			c[3][k] = (u8)((c[0][k] + 2 * c[1][k] + 1) / 3);
		}
		c[2][3] = c[3][3] = 255;
	} else {
		for (k = 0; k < 3; k++) c[2][k] = (u8)((c[0][k] + c[1][k]) / 2);
		c[2][3] = 255;
		c[3][0] = c[3][1] = c[3][2] = c[3][3] = 0;
	}
	for (i = 0; i < 16; i++) memcpy(px[i], c[(bits >> (2 * i)) & 3], 4);
}

static void bc3_alpha(const u8* b, u8 px[16][4])
{
	u32 a[8], i;
	u64 bits = 0;
	a[0] = b[0];
	a[1] = b[1];
	if (a[0] > a[1]) {
		for (i = 1; i < 7; i++) a[i + 1] = ((7 - i) * a[0] + i * a[1] + 3) / 7;
	} else {
		for (i = 1; i < 5; i++) a[i + 1] = ((5 - i) * a[0] + i * a[1] + 2) / 5;
		a[6] = 0;
		a[7] = 255;
	}
	for (i = 0; i < 6; i++) bits |= (u64)b[2 + i] << (8 * i);
	for (i = 0; i < 16; i++) px[i][3] = (u8)a[(bits >> (3 * i)) & 7];
}

/* ---- BC7 ("BC7 Format", "BC7 Format Mode Reference") ----------------------------- */

typedef struct {
	u8 subsets, partition_bits, rotation_bits, index_sel_bits;
	u8 colour_bits, alpha_bits;
	u8 pbits;                     /* 0 none, 1 one per endpoint, 2 one shared per subset */
	u8 index_bits, index2_bits;
} Bc7Mode;

static const Bc7Mode k_modes[8] = {
	{ 3, 4, 0, 0, 4, 0, 1, 3, 0 }, { 2, 6, 0, 0, 6, 0, 2, 3, 0 },
	{ 3, 6, 0, 0, 5, 0, 0, 2, 0 }, { 2, 6, 0, 0, 7, 0, 1, 2, 0 },
	{ 1, 0, 2, 1, 5, 6, 0, 2, 3 }, { 1, 0, 2, 0, 7, 8, 0, 2, 2 },
	{ 1, 0, 0, 0, 7, 7, 1, 4, 0 }, { 2, 6, 0, 0, 5, 5, 1, 2, 0 },
};

/* the subset of each texel for the 64 two- and three-subset partitions (D3D11 19.5.10) */
static const u8 k_part2[64][16] = {
	{0,0,1,1,0,0,1,1,0,0,1,1,0,0,1,1}, {0,0,0,1,0,0,0,1,0,0,0,1,0,0,0,1},
	{0,1,1,1,0,1,1,1,0,1,1,1,0,1,1,1}, {0,0,0,1,0,0,1,1,0,0,1,1,0,1,1,1},
	{0,0,0,0,0,0,0,1,0,0,0,1,0,0,1,1}, {0,0,1,1,0,1,1,1,0,1,1,1,1,1,1,1},
	{0,0,0,1,0,0,1,1,0,1,1,1,1,1,1,1}, {0,0,0,0,0,0,0,1,0,0,1,1,0,1,1,1},
	{0,0,0,0,0,0,0,0,0,0,0,1,0,0,1,1}, {0,0,1,1,0,1,1,1,1,1,1,1,1,1,1,1},
	{0,0,0,0,0,0,0,1,0,1,1,1,1,1,1,1}, {0,0,0,0,0,0,0,0,0,0,0,1,0,1,1,1},
	{0,0,0,1,0,1,1,1,1,1,1,1,1,1,1,1}, {0,0,0,0,0,0,0,0,1,1,1,1,1,1,1,1},
	{0,0,0,0,1,1,1,1,1,1,1,1,1,1,1,1}, {0,0,0,0,0,0,0,0,0,0,0,0,1,1,1,1},
	{0,0,0,0,1,0,0,0,1,1,1,0,1,1,1,1}, {0,1,1,1,0,0,0,1,0,0,0,0,0,0,0,0},
	{0,0,0,0,0,0,0,0,1,0,0,0,1,1,1,0}, {0,1,1,1,0,0,1,1,0,0,0,1,0,0,0,0},
	{0,0,1,1,0,0,0,1,0,0,0,0,0,0,0,0}, {0,0,0,0,1,0,0,0,1,1,0,0,1,1,1,0},
	{0,0,0,0,0,0,0,0,1,0,0,0,1,1,0,0}, {0,1,1,1,0,0,1,1,0,0,1,1,0,0,0,1},
	{0,0,1,1,0,0,0,1,0,0,0,1,0,0,0,0}, {0,0,0,0,1,0,0,0,1,0,0,0,1,1,0,0},
	{0,1,1,0,0,1,1,0,0,1,1,0,0,1,1,0}, {0,0,1,1,0,1,1,0,0,1,1,0,1,1,0,0},
	{0,0,0,1,0,1,1,1,1,1,1,0,1,0,0,0}, {0,0,0,0,1,1,1,1,1,1,1,1,0,0,0,0},
	{0,1,1,1,0,0,0,1,1,0,0,0,1,1,1,0}, {0,0,1,1,1,0,0,1,1,0,0,1,1,1,0,0},
	{0,1,0,1,0,1,0,1,0,1,0,1,0,1,0,1}, {0,0,0,0,1,1,1,1,0,0,0,0,1,1,1,1},
	{0,1,0,1,1,0,1,0,0,1,0,1,1,0,1,0}, {0,0,1,1,0,0,1,1,1,1,0,0,1,1,0,0},
	{0,0,1,1,1,1,0,0,0,0,1,1,1,1,0,0}, {0,1,0,1,0,1,0,1,1,0,1,0,1,0,1,0},
	{0,1,1,0,1,0,0,1,0,1,1,0,1,0,0,1}, {0,1,0,1,1,0,1,0,1,0,1,0,0,1,0,1},
	{0,1,1,1,0,0,1,1,1,1,0,0,1,1,1,0}, {0,0,0,1,0,0,1,1,1,1,0,0,1,0,0,0},
	{0,0,1,1,0,0,1,0,0,1,0,0,1,1,0,0}, {0,0,1,1,1,0,1,1,1,1,0,1,1,1,0,0},
	{0,1,1,0,1,0,0,1,1,0,0,1,0,1,1,0}, {0,0,1,1,1,1,0,0,1,1,0,0,0,0,1,1},
	{0,1,1,0,0,1,1,0,1,0,0,1,1,0,0,1}, {0,0,0,0,0,1,1,0,0,1,1,0,0,0,0,0},
	{0,1,0,0,1,1,1,0,0,1,0,0,0,0,0,0}, {0,0,1,0,0,1,1,1,0,0,1,0,0,0,0,0},
	{0,0,0,0,0,0,1,0,0,1,1,1,0,0,1,0}, {0,0,0,0,0,1,0,0,1,1,1,0,0,1,0,0},
	{0,1,1,0,1,1,0,0,1,0,0,1,0,0,1,1}, {0,0,1,1,0,1,1,0,1,1,0,0,1,0,0,1},
	{0,1,1,0,0,0,1,1,1,0,0,1,1,1,0,0}, {0,0,1,1,1,0,0,1,1,1,0,0,0,1,1,0},
	{0,1,1,0,1,1,0,0,1,1,0,0,1,0,0,1}, {0,1,1,0,0,0,1,1,0,0,1,1,1,0,0,1},
	{0,1,1,1,1,1,1,0,1,0,0,0,0,0,0,1}, {0,0,0,1,1,0,0,0,1,1,1,0,0,1,1,1},
	{0,0,0,0,1,1,1,1,0,0,1,1,0,0,1,1}, {0,0,1,1,0,0,1,1,1,1,1,1,0,0,0,0},
	{0,0,1,0,0,0,1,0,1,1,1,0,1,1,1,0}, {0,1,0,0,0,1,0,0,0,1,1,1,0,1,1,1},
};
static const u8 k_part3[64][16] = {
	{0,0,1,1,0,0,1,1,0,2,2,1,2,2,2,2}, {0,0,0,1,0,0,1,1,2,2,1,1,2,2,2,1},
	{0,0,0,0,2,0,0,1,2,2,1,1,2,2,1,1}, {0,2,2,2,0,0,2,2,0,0,1,1,0,1,1,1},
	{0,0,0,0,0,0,0,0,1,1,2,2,1,1,2,2}, {0,0,1,1,0,0,1,1,0,0,2,2,0,0,2,2},
	{0,0,2,2,0,0,2,2,1,1,1,1,1,1,1,1}, {0,0,1,1,0,0,1,1,2,2,1,1,2,2,1,1},
	{0,0,0,0,0,0,0,0,1,1,1,1,2,2,2,2}, {0,0,0,0,1,1,1,1,1,1,1,1,2,2,2,2},
	{0,0,0,0,1,1,1,1,2,2,2,2,2,2,2,2}, {0,0,1,2,0,0,1,2,0,0,1,2,0,0,1,2},
	{0,1,1,2,0,1,1,2,0,1,1,2,0,1,1,2}, {0,1,2,2,0,1,2,2,0,1,2,2,0,1,2,2},
	{0,0,1,1,0,1,1,2,1,1,2,2,1,2,2,2}, {0,0,1,1,2,0,0,1,2,2,0,0,2,2,2,0},
	{0,0,0,1,0,0,1,1,0,1,1,2,1,1,2,2}, {0,1,1,1,0,0,1,1,2,0,0,1,2,2,0,0},
	{0,0,0,0,1,1,2,2,1,1,2,2,1,1,2,2}, {0,0,2,2,0,0,2,2,0,0,2,2,1,1,1,1},
	{0,1,1,1,0,1,1,1,0,2,2,2,0,2,2,2}, {0,0,0,1,0,0,0,1,2,2,2,1,2,2,2,1},
	{0,0,0,0,0,0,1,1,0,1,2,2,0,1,2,2}, {0,0,0,0,1,1,0,0,2,2,1,0,2,2,1,0},
	{0,1,2,2,0,1,2,2,0,0,1,1,0,0,0,0}, {0,0,1,2,0,0,1,2,1,1,2,2,2,2,2,2},
	{0,1,1,0,1,2,2,1,1,2,2,1,0,1,1,0}, {0,0,0,0,0,1,1,0,1,2,2,1,1,2,2,1},
	{0,0,2,2,1,1,0,2,1,1,0,2,0,0,2,2}, {0,1,1,0,0,1,1,0,2,0,0,2,2,2,2,2},
	{0,0,1,1,0,1,2,2,0,1,2,2,0,0,1,1}, {0,0,0,0,2,0,0,0,2,2,1,1,2,2,2,1},
	{0,0,0,0,0,0,0,2,1,1,2,2,1,2,2,2}, {0,2,2,2,0,0,2,2,0,0,1,2,0,0,1,1},
	{0,0,1,1,0,0,1,2,0,0,2,2,0,2,2,2}, {0,1,2,0,0,1,2,0,0,1,2,0,0,1,2,0},
	{0,0,0,0,1,1,1,1,2,2,2,2,0,0,0,0}, {0,1,2,0,1,2,0,1,2,0,1,2,0,1,2,0},
	{0,1,2,0,2,0,1,2,1,2,0,1,0,1,2,0}, {0,0,1,1,2,2,0,0,1,1,2,2,0,0,1,1},
	{0,0,1,1,1,1,2,2,2,2,0,0,0,0,1,1}, {0,1,0,1,0,1,0,1,2,2,2,2,2,2,2,2},
	{0,0,0,0,0,0,0,0,2,1,2,1,2,1,2,1}, {0,0,2,2,1,1,2,2,0,0,2,2,1,1,2,2},
	{0,0,2,2,0,0,1,1,0,0,2,2,0,0,1,1}, {0,2,2,0,1,2,2,1,0,2,2,0,1,2,2,1},
	{0,1,0,1,2,2,2,2,2,2,2,2,0,1,0,1}, {0,0,0,0,2,1,2,1,2,1,2,1,2,1,2,1},
	{0,1,0,1,0,1,0,1,0,1,0,1,2,2,2,2}, {0,2,2,2,0,1,1,1,0,2,2,2,0,1,1,1},
	{0,0,0,2,1,1,1,2,0,0,0,2,1,1,1,2}, {0,0,0,0,2,1,1,2,2,1,1,2,2,1,1,2},
	{0,2,2,2,0,1,1,1,0,1,1,1,0,2,2,2}, {0,0,0,2,1,1,1,2,1,1,1,2,0,0,0,2},
	{0,1,1,0,0,1,1,0,0,1,1,0,2,2,2,2}, {0,0,0,0,0,0,0,0,2,1,1,2,2,1,1,2},
	{0,1,1,0,0,1,1,0,2,2,2,2,2,2,2,2}, {0,0,2,2,0,0,1,1,0,0,1,1,0,0,2,2},
	{0,0,2,2,1,1,2,2,1,1,2,2,0,0,2,2}, {0,0,0,0,0,0,0,0,0,0,0,0,2,1,1,2},
	{0,0,0,2,0,0,0,1,0,0,0,2,0,0,0,1}, {0,2,2,2,1,2,2,2,0,2,2,2,1,2,2,2},
	{0,1,0,1,2,2,2,2,2,2,2,2,2,2,2,2}, {0,1,1,1,2,0,1,1,2,2,0,1,2,2,2,0},
};
/* anchor ("fix-up") texels of the second / third subsets (D3D11 19.5.10) */
static const u8 k_anchor2[64] = {
	15,15,15,15,15,15,15,15, 15,15,15,15,15,15,15,15,
	15, 2, 8, 2, 2, 8, 8,15,  2, 8, 2, 2, 8, 8, 2, 2,
	15,15, 6, 8, 2, 8,15,15,  2, 8, 2, 2, 2,15,15, 6,
	 6, 2, 6, 8,15,15, 2, 2, 15,15,15,15,15, 2, 2,15,
};
static const u8 k_anchor3a[64] = {
	 3, 3,15,15, 8, 3,15,15,  8, 8, 6, 6, 6, 5, 3, 3,
	 3, 3, 8,15, 3, 3, 6,10,  5, 8, 8, 6, 8, 5,15,15,
	 8,15, 3, 5, 6,10, 8,15, 15, 3,15, 5,15,15,15,15,
	 3,15, 5, 5, 5, 8, 5,10,  5,10, 8,13,15,12, 3, 3,
};
static const u8 k_anchor3b[64] = {
	15, 8, 8, 3,15,15, 3, 8, 15,15,15,15,15,15,15, 8,
	15, 8,15, 3,15, 8,15, 8,  3,15, 6,10,15,15,10, 8,
	15, 3,15,10,10, 8, 9,10,  6,15, 8,15, 3, 6, 6, 8,
	15, 3,15,15,15,15,15,15, 15,15,15,15, 3,15,15, 8,
};
static const u8 k_w2[4] = { 0, 21, 43, 64 };
static const u8 k_w3[8] = { 0, 9, 18, 27, 37, 46, 55, 64 };
static const u8 k_w4[16] = { 0, 4, 9, 13, 17, 21, 26, 30, 34, 38, 43, 47, 51, 55, 60, 64 };

static const u8* weights_for(u32 bits) { return bits == 2 ? k_w2 : bits == 3 ? k_w3 : k_w4; }
static u8 interp(u32 e0, u32 e1, u32 w) { return (u8)((e0 * (64 - w) + e1 * w + 32) >> 6); }

typedef struct {
	u64 lo, hi;
	u32 pos;
} Bits;

/* bits from the LSB of byte 0 upwards */
static u32 bits_get(Bits* b, u32 n)
{
	u64 v;
	if (n == 0) return 0;
	if (b->pos >= 64) v = b->hi >> (b->pos - 64);
	else if (b->pos + n <= 64) v = b->lo >> b->pos;
	else v = (b->lo >> b->pos) | (b->hi << (64 - b->pos));
	b->pos += n;
	return (u32)(v & ((1ull << n) - 1));
}

/* an n-bit endpoint to 8 bits: shift up, replicate the top bits below */
static u8 expand(u32 v, u32 bits)
{
	if (bits >= 8) return (u8)v;
	v <<= (8 - bits);
	return (u8)(v | (v >> bits));
}

static void bc7_block(const u8* src, u8 px[16][4])
{
	const Bc7Mode* m;
	Bits br;
	u32 mode = 0, partition, rotation, index_sel, ne, ch, e, s, i, nch, cbits, abits;
	u32 ep[6][4], idx1[16], idx2[16], cbw, abw;
	const u32 *cidx, *aidx;
	const u8 *cw, *aw;
	u8 subset[16], anchor[16];

	while (mode < 8 && !((src[0] >> mode) & 1)) mode++;
	if (mode == 8) { memset(px, 0, 64); return; }                /* reserved: transparent black */
	m = &k_modes[mode];
	br.lo = 0;
	br.hi = 0;
	for (i = 0; i < 8; i++) { br.lo |= (u64)src[i] << (8 * i); br.hi |= (u64)src[8 + i] << (8 * i); }
	br.pos = 0;
	bits_get(&br, mode + 1);
	partition = bits_get(&br, m->partition_bits);
	rotation = bits_get(&br, m->rotation_bits);
	index_sel = bits_get(&br, m->index_sel_bits);

	ne = m->subsets * 2u;
	for (ch = 0; ch < 3; ch++)
		for (e = 0; e < ne; e++) ep[e][ch] = bits_get(&br, m->colour_bits);
	for (e = 0; e < ne; e++) ep[e][3] = m->alpha_bits ? bits_get(&br, m->alpha_bits) : 0;

	nch = m->alpha_bits ? 4 : 3;
	cbits = m->colour_bits;
	abits = m->alpha_bits;
	if (m->pbits) {
		cbits++;
		if (abits) abits++;
		if (m->pbits == 1) {
			for (e = 0; e < ne; e++) {
				u32 p = bits_get(&br, 1);
				for (ch = 0; ch < nch; ch++) ep[e][ch] = (ep[e][ch] << 1) | p;
			}
		} else {
			for (s = 0; s < m->subsets; s++) {
				u32 p = bits_get(&br, 1);
				for (ch = 0; ch < nch; ch++) {
					ep[2 * s][ch] = (ep[2 * s][ch] << 1) | p;
					ep[2 * s + 1][ch] = (ep[2 * s + 1][ch] << 1) | p;
				}
			}
		}
	}
	for (e = 0; e < ne; e++) {
		for (ch = 0; ch < 3; ch++) ep[e][ch] = expand(ep[e][ch], cbits);
		ep[e][3] = m->alpha_bits ? expand(ep[e][3], abits) : 255u;
	}

	for (i = 0; i < 16; i++) {
		subset[i] = m->subsets == 3 ? k_part3[partition][i] : m->subsets == 2 ? k_part2[partition][i] : 0;
		anchor[i] = 0;
	}
	anchor[0] = 1;
	if (m->subsets == 2) anchor[k_anchor2[partition]] = 1;
	if (m->subsets == 3) { anchor[k_anchor3a[partition]] = 1; anchor[k_anchor3b[partition]] = 1; }

	for (i = 0; i < 16; i++) idx1[i] = bits_get(&br, m->index_bits - anchor[i]);
	if (m->index2_bits)
		for (i = 0; i < 16; i++) idx2[i] = bits_get(&br, m->index2_bits - anchor[i]);

	/* mode 4's index selection swaps which index set drives colour and alpha */
	cidx = idx1;
	aidx = m->index2_bits ? idx2 : idx1;
	cbw = m->index_bits;
	abw = m->index2_bits ? m->index2_bits : m->index_bits;
	if (index_sel) { cidx = idx2; aidx = idx1; cbw = m->index2_bits; abw = m->index_bits; }
	cw = weights_for(cbw);
	aw = weights_for(abw);

	for (i = 0; i < 16; i++) {
		const u32 *e0 = ep[2 * subset[i]], *e1 = ep[2 * subset[i] + 1];
		u8 r = interp(e0[0], e1[0], cw[cidx[i]]);
		u8 g = interp(e0[1], e1[1], cw[cidx[i]]);
		u8 b = interp(e0[2], e1[2], cw[cidx[i]]);
		u8 a = interp(e0[3], e1[3], aw[aidx[i]]), t;
		switch (rotation) {                                /* modes 4 and 5: alpha <-> a colour */
		case 1: t = a; a = r; r = t; break;
		case 2: t = a; a = g; g = t; break;
		case 3: t = a; a = b; b = t; break;
		default: break;
		}
		px[i][0] = r; px[i][1] = g; px[i][2] = b; px[i][3] = a;
	}
}

/* ---- surfaces --------------------------------------------------------------------------- */

bool tex_decode(int fmt, const u8* src, size_t src_size, u32 w, u32 h, u8* rgba)
{
	u32 x, y, i;
	if (fmt == TEX_RGBA8) {
		if ((size_t)w * h * 4 > src_size) return false;
		memcpy(rgba, src, (size_t)w * h * 4);
		return true;
	}
	if (tex_is_block(fmt)) {
		u32 bw = (w + 3) / 4, bh = (h + 3) / 4, bs = tex_unit_bytes(fmt);
		if ((size_t)bw * bh * bs > src_size) return false;
		for (y = 0; y < bh; y++)
			for (x = 0; x < bw; x++) {
				const u8* b = src + ((size_t)y * bw + x) * bs;
				u8 px[16][4];
				switch (fmt) {
				case TEX_BC1: bc1_block(b, px, false); break;
				case TEX_BC2:
					bc1_block(b + 8, px, true);
					for (i = 0; i < 16; i++) px[i][3] = (u8)(((b[i / 2] >> (4 * (i & 1))) & 15) * 17);
					break;
				case TEX_BC3: bc1_block(b + 8, px, true); bc3_alpha(b, px); break;
				default: bc7_block(b, px); break;
				}
				for (i = 0; i < 16; i++) {
					u32 X = x * 4 + (i & 3), Y = y * 4 + i / 4;
					if (X < w && Y < h) memcpy(rgba + ((size_t)Y * w + X) * 4, px[i], 4);
				}
			}
		return true;
	}
	return false;
}

/* one GOB is 512 bytes: offset = (x/32)*256 + (y/2)*64 + ((x%32)/16)*32 + (y%2)*16 + x%16,
 * x a byte within the GOB row, y a row within the GOB */
static u64 tegra_offset(u32 x, u32 y, u32 width_in_gobs, u32 block_height)
{
	u32 gob_x = x / 64, gob_y = y / 8, block_y = gob_y / block_height, in_block = gob_y % block_height;
	u64 block_addr = (u64)(block_y * width_in_gobs + gob_x) * 512ull * block_height;
	u32 xi = x % 64, yi = y % 8;
	return block_addr + (u64)in_block * 512ull + (xi / 32) * 256 + (yi / 2) * 64 + ((xi % 32) / 16) * 32 + (yi % 2) * 16 + (xi % 16);
}

void tex_deswizzle_tegra(u8* dst, const u8* src, size_t src_size, u32 rows, u32 row_bytes, u32 block_height)
{
	u32 width_in_gobs = (row_bytes + 63) / 64, x, y;
	if (!block_height) block_height = 1;
	for (y = 0; y < rows; y++) {
		u8* d = dst + (size_t)y * row_bytes;
		for (x = 0; x < row_bytes; x += 16) {
			u64 off = tegra_offset(x, y, width_in_gobs, block_height);
			u32 n = row_bytes - x < 16 ? row_bytes - x : 16;
			if (off + n <= src_size) memcpy(d + x, src + off, n);
			else memset(d + x, 0, n);
		}
	}
}

size_t tex_tegra_size(u32 rows, u32 row_bytes, u32 block_height)
{
	u32 width_in_gobs = (row_bytes + 63) / 64, gob_rows = (rows + 7) / 8;
	if (!block_height) block_height = 1;
	return (size_t)width_in_gobs * 512u * block_height * ((gob_rows + block_height - 1) / block_height);
}

void tex_swizzle_tegra(u8* dst, size_t dst_size, const u8* src, u32 rows, u32 row_bytes, u32 block_height)
{
	u32 width_in_gobs = (row_bytes + 63) / 64, x, y;
	if (!block_height) block_height = 1;
	memset(dst, 0, dst_size);
	for (y = 0; y < rows; y++) {
		const u8* s = src + (size_t)y * row_bytes;
		for (x = 0; x < row_bytes; x += 16) {
			u64 off = tegra_offset(x, y, width_in_gobs, block_height);
			u32 n = row_bytes - x < 16 ? row_bytes - x : 16;
			if (off + n <= dst_size) memcpy(dst + off, s + x, n);
		}
	}
}
