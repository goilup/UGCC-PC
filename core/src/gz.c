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

/* The deflate blocks from s->in_pos to the last one (s->err set on a bad one); in_pos ends on the byte after them. */
static void inflate_blocks(Inf* s)
{
	int last;
	do {
		int type, r;
		last = need_bits(s, 1);
		type = need_bits(s, 2);
		if (s->err) break;
		r = type == 0 ? stored(s) : type == 1 ? fixed(s) : type == 2 ? dynamic(s) : (s->err = "bad block type", -1);
		if (r < 0) break;
	} while (!last);
}

const char* gz_unzlib(const u8* data, size_t size, u8** out, size_t* out_size, size_t max_out)
{
	Inf s;
	u32 a = 1, b = 0;
	size_t i;
	*out = NULL;
	*out_size = 0;
	if (size < 6) return "zlib: truncated";
	if ((data[0] & 15) != 8 || ((u32)data[0] * 256 + data[1]) % 31) return "zlib: not deflate";
	if (data[1] & 32) return "zlib: a preset dictionary";
	memset(&s, 0, sizeof s);
	s.in = data;
	s.in_len = size;
	s.in_pos = 2;
	s.out_max = max_out;
	inflate_blocks(&s);
	if (!s.err) {
		/* the Adler-32 of the data, big-endian after it */
		for (i = 0; i < s.out_len; i++) { a = (a + s.out[i]) % 65521u; b = (b + a) % 65521u; }
		if (s.in_pos + 4 > s.in_len) s.err = "zlib: the checksum is missing";
		else if ((((u32)s.in[s.in_pos] << 24) | ((u32)s.in[s.in_pos + 1] << 16) | ((u32)s.in[s.in_pos + 2] << 8) | s.in[s.in_pos + 3]) != ((b << 16) | a))
			s.err = "zlib: checksum mismatch";
	}
	if (s.err) {
		free(s.out);
		return s.err;
	}
	if (!s.out) s.out = (u8*)malloc(1);
	*out = s.out;
	*out_size = s.out_len;
	return NULL;
}

const char* gz_gunzip(const u8* data, size_t size, u8** out, size_t* out_size, size_t max_out)
{
	Inf s;
	size_t pos = 10;
	u8 flg;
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
	inflate_blocks(&s);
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

/* ---- deflate: writing ------------------------------------------------------------
 * One block of fixed Huffman codes (RFC 1951 3.2.6) over a greedy LZ77 search
 * with hash chains: no tables to send, any inflater reads it, and charts shrink
 * to about what the games' own .dat.gz files are. */

#define GZ_WSIZE 32768
#define GZ_HBITS 15
#define GZ_CHAIN 128

typedef struct {
	u8*    b;
	size_t n, cap;
	u32    bits;
	int    nbits;
	bool   oom;
} Defl;

static void d_byte(Defl* d, u8 v)
{
	if (d->oom) return;
	if (d->n == d->cap) {
		size_t cap = d->cap ? d->cap * 2 : 65536;
		u8* nb = (u8*)realloc(d->b, cap);
		if (!nb) { d->oom = true; return; }
		d->b = nb;
		d->cap = cap;
	}
	d->b[d->n++] = v;
}

/* n bits of v, least significant first */
static void d_bits(Defl* d, u32 v, int n)
{
	d->bits |= v << d->nbits;
	d->nbits += n;
	while (d->nbits >= 8) { d_byte(d, (u8)d->bits); d->bits >>= 8; d->nbits -= 8; }
}

/* a Huffman code goes out most significant bit first */
static u32 d_rev(u32 code, int len)
{
	u32 r = 0;
	int i;
	for (i = 0; i < len; i++) { r = (r << 1) | (code & 1); code >>= 1; }
	return r;
}

/* a literal/length symbol in the fixed code */
static void d_sym(Defl* d, int sym)
{
	if (sym < 144) d_bits(d, d_rev(0x30 + sym, 8), 8);
	else if (sym < 256) d_bits(d, d_rev(0x190 + sym - 144, 9), 9);
	else if (sym < 280) d_bits(d, d_rev(sym - 256, 7), 7);
	else d_bits(d, d_rev(0xc0 + sym - 280, 8), 8);
}

static void d_match(Defl* d, int len, int dist)
{
	int i = 28, j = 29;
	while (i > 0 && k_lbase[i] > len) i--;
	d_sym(d, 257 + i);
	if (k_lext[i]) d_bits(d, (u32)(len - k_lbase[i]), k_lext[i]);
	while (j > 0 && k_dbase[j] > dist) j--;
	d_bits(d, d_rev((u32)j, 5), 5);
	if (k_dext[j]) d_bits(d, (u32)(dist - k_dbase[j]), k_dext[j]);
}

static u32 d_hash(const u8* p) { return (((u32)p[0] << 10) ^ ((u32)p[1] << 5) ^ p[2]) & ((1u << GZ_HBITS) - 1); }

const char* gz_gzip(const u8* data, size_t size, u8** out, size_t* out_size)
{
	static const u8 head_bytes[10] = { 0x1f, 0x8b, 8, 0, 0, 0, 0, 0, 0, 0xff };
	Defl d;
	int *head, *prev;
	size_t i = 0, k;
	u32 crc;
	*out = NULL;
	*out_size = 0;
	if (size > 0x7fffffffu) return "too large to compress";
	memset(&d, 0, sizeof d);
	head = (int*)malloc(sizeof(int) << GZ_HBITS);
	prev = (int*)malloc(sizeof(int) * GZ_WSIZE);
	if (!head || !prev) { free(head); free(prev); return "out of memory"; }
	for (k = 0; k < ((size_t)1 << GZ_HBITS); k++) head[k] = -1;
	for (k = 0; k < 10; k++) d_byte(&d, head_bytes[k]);
	d_bits(&d, 1, 1);                                       /* the last block */
	d_bits(&d, 1, 2);                                       /* fixed codes */
	while (i < size) {
		int best = 0, dist = 0;
		if (i + 3 <= size) {
			u32 h = d_hash(data + i);
			int p = head[h], chain = GZ_CHAIN;
			size_t maxlen = size - i < 258 ? size - i : 258;
			while (p >= 0 && (size_t)p < i && i - (size_t)p <= GZ_WSIZE && chain-- > 0) {
				const u8 *a = data + p, *b = data + i;
				if (a[best] == b[best] && a[0] == b[0]) {
					size_t l = 0;
					while (l < maxlen && a[l] == b[l]) l++;
					if ((int)l > best) {
						best = (int)l;
						dist = (int)(i - (size_t)p);
						if (l == maxlen) break;
					}
				}
				p = prev[(size_t)p & (GZ_WSIZE - 1)];
			}
			prev[i & (GZ_WSIZE - 1)] = head[h];
			head[h] = (int)i;
		}
		if (best >= 3) {
			d_match(&d, best, dist);
			for (k = 1; k < (size_t)best; k++) {
				size_t q = i + k;
				if (q + 3 <= size) {
					u32 h = d_hash(data + q);
					prev[q & (GZ_WSIZE - 1)] = head[h];
					head[h] = (int)q;
				}
			}
			i += (size_t)best;
		} else {
			d_sym(&d, data[i]);
			i++;
		}
	}
	d_sym(&d, 256);                                         /* end of block */
	if (d.nbits) d_bits(&d, 0, 8 - d.nbits);
	free(head);
	free(prev);
	crc = crc32_of(data, size);
	for (k = 0; k < 4; k++) d_byte(&d, (u8)(crc >> (8 * k)));
	for (k = 0; k < 4; k++) d_byte(&d, (u8)((u32)size >> (8 * k)));
	if (d.oom) { free(d.b); return "out of memory"; }
	*out = d.b;
	*out_size = d.n;
	return NULL;
}