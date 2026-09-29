/*
 * gz.c -- implements gz.h: a canonical-Huffman inflate (the structure of
 * zlib's contrib/puff: bit-at-a-time decoding over count / symbol tables)
 * and the gzip wrapper around it.
 */
#include <stdlib.h>
#include <string.h>

#include "gz.h"

#define GZ_MAXBITS 15
#define GZ_MAXLCODES 286
#define GZ_MAXDCODES 30
#define GZ_FIXLCODES 288

typedef struct {
	const u8*   in;
	size_t      in_len, in_pos;
	u32         bitbuf;
	int         bitcnt;
	u8*         out;
	size_t      out_len, out_cap, out_max;
	const char* err;
} Inf;

typedef struct {
	short count[GZ_MAXBITS + 1];   /* codes of each length */
	short symbol[GZ_FIXLCODES];    /* symbols ordered by code */
} Huff;

static int need_bits(Inf* s, int need)
{
	u32 val = s->bitbuf;
	while (s->bitcnt < need) {
		if (s->in_pos >= s->in_len) {
			if (!s->err) s->err = "deflate data truncated";
			return 0;
		}
		val |= (u32)s->in[s->in_pos++] << s->bitcnt;
		s->bitcnt += 8;
	}
	s->bitbuf = val >> need;
	s->bitcnt -= need;
	return (int)(val & ((1u << need) - 1u));
}

static bool out_put(Inf* s, u8 b)
{
	if (s->out_len == s->out_cap) {
		size_t cap = s->out_cap ? s->out_cap * 2 : 65536;
		u8* p;
		if (cap > s->out_max) cap = s->out_max;
		if (cap <= s->out_len) { s->err = "output larger than allowed"; return false; }
		p = (u8*)realloc(s->out, cap);
		if (!p) { s->err = "out of memory"; return false; }
		s->out = p;
		s->out_cap = cap;
	}
	s->out[s->out_len++] = b;
	return true;
}

static int stored(Inf* s)
{
	u32 len;
	s->bitbuf = 0;                      /* to a byte boundary */
	s->bitcnt = 0;
	if (s->in_pos + 4 > s->in_len) { s->err = "stored block truncated"; return -1; }
	len = s->in[s->in_pos] | ((u32)s->in[s->in_pos + 1] << 8);
	if (s->in[s->in_pos + 2] != (u8)~len || s->in[s->in_pos + 3] != (u8)(~len >> 8)) {
		s->err = "stored block length check";
		return -1;
	}
	s->in_pos += 4;
	if (s->in_pos + len > s->in_len) { s->err = "stored block truncated"; return -1; }
	while (len--) if (!out_put(s, s->in[s->in_pos++])) return -1;
	return 0;
}

/* <0 over-subscribed, 0 complete, >0 incomplete */
static int build(Huff* h, const short* length, int n)
{
	short offs[GZ_MAXBITS + 1];
	int len, sym, left;
	for (len = 0; len <= GZ_MAXBITS; len++) h->count[len] = 0;
	for (sym = 0; sym < n; sym++) h->count[length[sym]]++;
	if (h->count[0] == n) return 0;
	left = 1;
	for (len = 1; len <= GZ_MAXBITS; len++) {
		left <<= 1;
		left -= h->count[len];
		if (left < 0) return left;
	}
	offs[1] = 0;
	for (len = 1; len < GZ_MAXBITS; len++) offs[len + 1] = (short)(offs[len] + h->count[len]);
	for (sym = 0; sym < n; sym++)
		if (length[sym] != 0) h->symbol[offs[length[sym]]++] = (short)sym;
	return left;
}

static int decode(Inf* s, const Huff* h)
{
	int len, code = 0, first = 0, index = 0, count;
	for (len = 1; len <= GZ_MAXBITS; len++) {
		code |= need_bits(s, 1);
		if (s->err) return -1;
		count = h->count[len];
		if (code - count < first) return h->symbol[index + (code - first)];
		index += count;
		first += count;
		first <<= 1;
		code <<= 1;
	}
	s->err = "invalid Huffman code";
	return -1;
}

static const short k_lbase[29] = { 3, 4, 5, 6, 7, 8, 9, 10, 11, 13, 15, 17, 19, 23, 27, 31,
                                   35, 43, 51, 59, 67, 83, 99, 115, 131, 163, 195, 227, 258 };
static const short k_lext[29]  = { 0, 0, 0, 0, 0, 0, 0, 0, 1, 1, 1, 1, 2, 2, 2, 2,
                                   3, 3, 3, 3, 4, 4, 4, 4, 5, 5, 5, 5, 0 };
static const short k_dbase[30] = { 1, 2, 3, 4, 5, 7, 9, 13, 17, 25, 33, 49, 65, 97, 129, 193,
                                   257, 385, 513, 769, 1025, 1537, 2049, 3073, 4097, 6145,
                                   8193, 12289, 16385, 24577 };
static const short k_dext[30]  = { 0, 0, 0, 0, 1, 1, 2, 2, 3, 3, 4, 4, 5, 5, 6, 6,
                                   7, 7, 8, 8, 9, 9, 10, 10, 11, 11, 12, 12, 13, 13 };

static int codes(Inf* s, const Huff* lencode, const Huff* distcode)
{
	int sym;
	do {
		sym = decode(s, lencode);
		if (sym < 0) return -1;
		if (sym < 256) {
			if (!out_put(s, (u8)sym)) return -1;
		} else if (sym > 256) {
			int len;
			size_t dist;
			sym -= 257;
			if (sym >= 29) { s->err = "invalid length symbol"; return -1; }
			len = k_lbase[sym] + need_bits(s, k_lext[sym]);
			sym = decode(s, distcode);
			if (sym < 0) return -1;
			if (sym >= 30) { s->err = "invalid distance symbol"; return -1; }
			dist = (size_t)(k_dbase[sym] + need_bits(s, k_dext[sym]));
			if (s->err) return -1;
			if (dist > s->out_len) { s->err = "distance too far back"; return -1; }
			while (len--) if (!out_put(s, s->out[s->out_len - dist])) return -1;
		}
	} while (sym != 256);
	return 0;
}

static int fixed(Inf* s)
{
	static Huff lencode, distcode;
	static bool ready = false;
	if (!ready) {
		short lengths[GZ_FIXLCODES];
		int sym;
		for (sym = 0; sym < 144; sym++) lengths[sym] = 8;
		for (; sym < 256; sym++) lengths[sym] = 9;
		for (; sym < 280; sym++) lengths[sym] = 7;
		for (; sym < GZ_FIXLCODES; sym++) lengths[sym] = 8;
		build(&lencode, lengths, GZ_FIXLCODES);
		for (sym = 0; sym < GZ_MAXDCODES; sym++) lengths[sym] = 5;
		build(&distcode, lengths, GZ_MAXDCODES);
		ready = true;
	}
	return codes(s, &lencode, &distcode);
}

static int dynamic(Inf* s)
{
	static const short order[19] = { 16, 17, 18, 0, 8, 7, 9, 6, 10, 5, 11, 4, 12, 3, 13, 2, 14, 1, 15 };
	short lengths[GZ_MAXLCODES + GZ_MAXDCODES];
	Huff lencode, distcode;
	int nlen, ndist, ncode, index, err;

	nlen = need_bits(s, 5) + 257;
	ndist = need_bits(s, 5) + 1;
	ncode = need_bits(s, 4) + 4;
	if (s->err) return -1;
	if (nlen > GZ_MAXLCODES || ndist > GZ_MAXDCODES) { s->err = "bad code counts"; return -1; }
	for (index = 0; index < ncode; index++) lengths[order[index]] = (short)need_bits(s, 3);
	for (; index < 19; index++) lengths[order[index]] = 0;
	if (s->err) return -1;
	if (build(&lencode, lengths, 19) != 0) { s->err = "incomplete code-length code"; return -1; }

	index = 0;
	while (index < nlen + ndist) {
		int symbol = decode(s, &lencode), len, rep;
		if (symbol < 0) return -1;
		if (symbol < 16) {
			lengths[index++] = (short)symbol;
			continue;
		}
		len = 0;
		if (symbol == 16) {
			if (index == 0) { s->err = "repeat with no first length"; return -1; }
			len = lengths[index - 1];
			rep = 3 + need_bits(s, 2);
		} else if (symbol == 17) {
			rep = 3 + need_bits(s, 3);
		} else {
			rep = 11 + need_bits(s, 7);
		}
		if (s->err) return -1;
		if (index + rep > nlen + ndist) { s->err = "too many lengths"; return -1; }
		while (rep--) lengths[index++] = (short)len;
	}
	if (lengths[256] == 0) { s->err = "no end-of-block code"; return -1; }

	err = build(&lencode, lengths, nlen);
	if (err < 0 || (err > 0 && nlen - lencode.count[0] != 1)) { s->err = "bad literal/length code"; return -1; }
	err = build(&distcode, lengths + nlen, ndist);
	if (err < 0 || (err > 0 && ndist - distcode.count[0] != 1)) { s->err = "bad distance code"; return -1; }
	return codes(s, &lencode, &distcode);
}

static u32 crc32_of(const u8* p, size_t n)
{
	static u32 table[256];
	static bool ready = false;
	u32 c = 0xffffffffu;
	size_t i;
	if (!ready) {
		u32 k, b;
		for (k = 0; k < 256; k++) {
			u32 v = k;
			for (b = 0; b < 8; b++) v = (v & 1u) ? 0xedb88320u ^ (v >> 1) : v >> 1;
			table[k] = v;
		}
		ready = true;
	}
	for (i = 0; i < n; i++) c = table[(c ^ p[i]) & 0xffu] ^ (c >> 8);
	return c ^ 0xffffffffu;
}

bool gz_is_gzip(const u8* data, size_t size)
{
	return size >= 2 && data[0] == 0x1f && data[1] == 0x8b;
}

static u32 le32(const u8* p) { return p[0] | ((u32)p[1] << 8) | ((u32)p[2] << 16) | ((u32)p[3] << 24); }

const char* gz_gunzip(const u8* data, size_t size, u8** out, size_t* out_size, size_t max_out)
{
	Inf s;
	size_t pos = 10;
	u8 flg;
	int last;
	*out = NULL;
	*out_size = 0;
	if (size < 18 || !gz_is_gzip(data, size)) return "not gzip";
	if (data[2] != 8) return "gzip: not deflate";
	flg = data[3];
	if (flg & 4) {                                      /* FEXTRA */
		if (pos + 2 > size) return "gzip header truncated";
		pos += 2 + (data[pos] | ((size_t)data[pos + 1] << 8));
	}
	if (flg & 8) { while (pos < size && data[pos]) pos++; pos++; }   /* FNAME */
	if (flg & 16) { while (pos < size && data[pos]) pos++; pos++; }  /* FCOMMENT */
	if (flg & 2) pos += 2;                              /* FHCRC */
	if (pos >= size) return "gzip header truncated";

	memset(&s, 0, sizeof s);
	s.in = data;
	s.in_len = size;
	s.in_pos = pos;
	s.out_max = max_out;
	{
		/* the trailer's length as the first allocation (single-member files) */
		size_t hint = le32(data + size - 4);
		if (hint > 0 && hint <= max_out) {
			s.out = (u8*)malloc(hint);
			if (s.out) s.out_cap = hint;
		}
	}
	do {
		int type, r;
		last = need_bits(&s, 1);
		type = need_bits(&s, 2);
		if (s.err) break;
		r = type == 0 ? stored(&s) : type == 1 ? fixed(&s) : type == 2 ? dynamic(&s) : (s.err = "bad block type", -1);
		if (r < 0) break;
	} while (!last);
	if (!s.err) {
		if (s.in_pos + 8 > s.in_len) s.err = "gzip trailer missing";
		else if (le32(s.in + s.in_pos) != crc32_of(s.out, s.out_len)) s.err = "gzip CRC mismatch";
		else if (le32(s.in + s.in_pos + 4) != (u32)s.out_len) s.err = "gzip length mismatch";
	}
	if (s.err) {
		free(s.out);
		return s.err;
	}
	if (!s.out) s.out = (u8*)malloc(1);                /* an empty member */
	*out = s.out;
	*out_size = s.out_len;
	return NULL;
}
