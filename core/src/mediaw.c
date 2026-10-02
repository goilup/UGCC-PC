/*
 * mediaw.c -- the games' music and pictures, written (mediaw.h).
 */
#include <math.h>
#include <stdlib.h>
#include <string.h>

#include "mediaw.h"
#include "media.h"
#include "texdec.h"
#include "ufile.h"
#include "opus.h"

/* ---- the resampler: a windowed sinc (Kaiser, beta 8), 2 x RS_TAPS taps, the kernel tabulated
 * at RS_PHASES phases and interpolated between them; cut off a little below the lower Nyquist */

#define RS_TAPS   24
#define RS_PHASES 256
#define RS_READ   4096
#define RS_PI     3.14159265358979323846

typedef struct {
	MediaAudio a;
	bool       open;
	u32        from, to;
	double     step;              /* input frames per output frame */
	double     pos;               /* the next output's position in buf, in input frames */
	float*     buf;               /* stereo input frames, RS_TAPS of silence first */
	u32        nbuf, cap;
	float*     rd;
	bool       eof;
	u64        out_total, out_done;
	float*     kern;              /* (RS_PHASES + 1) x 2 RS_TAPS */
} Src;

static double bessel_i0(double x)
{
	double s = 1.0, t = 1.0;
	int k;
	for (k = 1; k < 40; k++) {
		t *= (x / (2.0 * k)) * (x / (2.0 * k));
		s += t;
	}
	return s;
}

static void src_close(Src* s)
{
	if (s->open) media_audio_close(&s->a);
	free(s->buf);
	free(s->rd);
	free(s->kern);
	memset(s, 0, sizeof *s);
}

static const char* src_open(Src* s, const char* path, u32 to)
{
	const char* e;
	u32 i;
	memset(s, 0, sizeof *s);
	e = media_audio_open(path, &s->a);
	if (e) return e;
	s->open = true;
	if (!s->a.rate || !s->a.channels) { src_close(s); return "the audio has no rate or channels"; }
	s->from = s->a.rate;
	s->to = to;
	s->step = (double)s->from / (double)to;
	s->out_total = (s->a.frames * to + s->from - 1) / s->from;
	s->rd = (float*)malloc((size_t)RS_READ * s->a.channels * sizeof(float));
	s->cap = RS_READ * 4;
	s->buf = (float*)calloc((size_t)s->cap * 2, sizeof(float));
	if (!s->rd || !s->buf) { src_close(s); return "out of memory"; }
	s->nbuf = RS_TAPS;
	s->pos = RS_TAPS;
	if (s->from != to) {
		double fc = (to < s->from ? (double)to / s->from : 1.0) * 0.96, beta = 8.0, i0b = bessel_i0(beta);
		u32 p;
		s->kern = (float*)malloc((size_t)(RS_PHASES + 1) * 2 * RS_TAPS * sizeof(float));
		if (!s->kern) { src_close(s); return "out of memory"; }
		for (p = 0; p <= RS_PHASES; p++)
			for (i = 0; i < 2 * RS_TAPS; i++) {
				/* tap i weighs input frame floor(pos) + (i - RS_TAPS + 1); the phase is pos's fraction */
				double x = (double)((int)i - RS_TAPS + 1) - (double)p / RS_PHASES, r = x / RS_TAPS, w, sn;
				w = fabs(r) >= 1.0 ? 0.0 : bessel_i0(beta * sqrt(1.0 - r * r)) / i0b;
				sn = fabs(x) < 1e-9 ? 1.0 : sin(RS_PI * fc * x) / (RS_PI * fc * x);
				s->kern[p * 2 * RS_TAPS + i] = (float)(fc * sn * w);
			}
	}
	return NULL;
}

/* more input into buf (stereo); at the end, RS_TAPS + 1 frames of silence once */
static bool src_fill(Src* s)
{
	s32 got;
	u32 k, ch = s->a.channels, need;
	if (s->eof) return false;
	got = media_audio_read(&s->a, s->rd, RS_READ);
	if (got <= 0) { s->eof = true; got = 0; }
	need = s->nbuf + (u32)got + RS_TAPS + 1;
	if (need > s->cap) {
		u32 cap = need * 2;
		float* nb = (float*)realloc(s->buf, (size_t)cap * 2 * sizeof(float));
		if (!nb) { s->eof = true; return false; }
		s->buf = nb;
		s->cap = cap;
	}
	for (k = 0; k < (u32)got; k++) {
		float l = s->rd[k * ch], r = ch > 1 ? s->rd[k * ch + 1] : l;
		s->buf[(s->nbuf + k) * 2] = l;
		s->buf[(s->nbuf + k) * 2 + 1] = r;
	}
	s->nbuf += (u32)got;
	if (s->eof) {
		memset(s->buf + (size_t)s->nbuf * 2, 0, (size_t)(RS_TAPS + 1) * 2 * sizeof(float));
		s->nbuf += RS_TAPS + 1;
	}
	return true;
}

/* up to `frames` stereo output frames; 0 at the end */
static u32 src_read(Src* s, float* out, u32 frames)
{
	u32 n = 0;
	while (n < frames && s->out_done < s->out_total) {
		u32 i0 = (u32)s->pos;
		if (i0 + RS_TAPS >= s->nbuf) {
			if (!src_fill(s) && i0 + RS_TAPS >= s->nbuf) {
				/* the input ran out early (a short read): silence to the length promised */
				out[n * 2] = out[n * 2 + 1] = 0.0f;
				n++;
				s->out_done++;
				continue;
			}
			continue;
		}
		if (!s->kern) {
			out[n * 2] = s->buf[i0 * 2];
			out[n * 2 + 1] = s->buf[i0 * 2 + 1];
		} else {
			double fr = (s->pos - i0) * RS_PHASES;
			u32 p = (u32)fr, i;
			float t = (float)(fr - p), l = 0.0f, r = 0.0f;
			const float *k0 = s->kern + (size_t)p * 2 * RS_TAPS, *k1 = k0 + 2 * RS_TAPS;
			const float* x = s->buf + (size_t)(i0 - RS_TAPS + 1) * 2;
			for (i = 0; i < 2 * RS_TAPS; i++) {
				float w = k0[i] + (k1[i] - k0[i]) * t;
				l += x[i * 2] * w;
				r += x[i * 2 + 1] * w;
			}
			out[n * 2] = l;
			out[n * 2 + 1] = r;
		}
		n++;
		s->out_done++;
		s->pos += s->step;
		/* drop what no output needs any more */
		if ((u32)s->pos > RS_TAPS + 65536) {
			u32 drop = (u32)s->pos - RS_TAPS;
			memmove(s->buf, s->buf + (size_t)drop * 2, (size_t)(s->nbuf - drop) * 2 * sizeof(float));
			s->nbuf -= drop;
			s->pos -= drop;
		}
	}
	return n;
}

/* ---- Nintendo Opus ---------------------------------------------------------------------------- */

#define OPUS_RATE     48000
#define OPUS_FRAME    960            /* 20 ms */
#define OPUS_PACKET   320            /* 128 kb/s CBR */

typedef struct { u8* b; size_t n, cap; } Buf;

static bool buf_put(Buf* b, const void* p, size_t n)
{
	if (b->n + n > b->cap) {
		size_t cap = (b->n + n) * 2 + 4096;
		u8* nb = (u8*)realloc(b->b, cap);
		if (!nb) return false;
		b->b = nb;
		b->cap = cap;
	}
	memcpy(b->b + b->n, p, n);
	b->n += n;
	return true;
}

static void put_le32(u8* p, u32 v) { p[0] = (u8)v; p[1] = (u8)(v >> 8); p[2] = (u8)(v >> 16); p[3] = (u8)(v >> 24); }
static void put_le16(u8* p, u32 v) { p[0] = (u8)v; p[1] = (u8)(v >> 8); }
static void put_le64(u8* p, u64 v) { put_le32(p, (u32)v); put_le32(p + 4, (u32)(v >> 32)); }
static void put_be32(u8* p, u32 v) { p[0] = (u8)(v >> 24); p[1] = (u8)(v >> 16); p[2] = (u8)(v >> 8); p[3] = (u8)v; }

const char* mw_opus_from(const char* src, const char* dst, u32* ms)
{
	Src s;
	OpusEncoder* enc;
	opus_int32 lookahead = 0;
	opus_uint32 rng = 0;
	int err = 0;
	const char* e;
	float pcm[OPUS_FRAME * 2];
	u8 hdr[0x28], rec[8 + OPUS_PACKET];
	Buf out = { 0 };
	u64 total, fed = 0, skip;
	bool ok = true;

	e = src_open(&s, src, OPUS_RATE);
	if (e) return e;
	enc = opus_encoder_create(OPUS_RATE, 2, OPUS_APPLICATION_RESTRICTED_LOWDELAY, &err);
	if (!enc || err != OPUS_OK) { src_close(&s); return "the Opus encoder failed to start"; }
	opus_encoder_ctl(enc, OPUS_SET_BITRATE(OPUS_PACKET * 8 * (OPUS_RATE / OPUS_FRAME)));
	opus_encoder_ctl(enc, OPUS_SET_VBR(0));
	opus_encoder_ctl(enc, OPUS_SET_COMPLEXITY(10));
	opus_encoder_ctl(enc, OPUS_GET_LOOKAHEAD(&lookahead));
	if (ms) *ms = (u32)(s.out_total * 1000u / OPUS_RATE);

	/* the decoder drops the pre-skip (the encoder's lookahead): feed that much more, silence */
	skip = (u64)lookahead;
	total = s.out_total + skip;
	memset(hdr, 0, sizeof hdr);
	put_le32(hdr + 0x00, 0x80000001u);
	put_le32(hdr + 0x04, 0x18);
	hdr[0x08] = 0;
	hdr[0x09] = 2;
	put_le16(hdr + 0x0a, 8 + OPUS_PACKET);
	put_le32(hdr + 0x0c, OPUS_RATE);
	put_le32(hdr + 0x10, 0x20);
	put_le32(hdr + 0x1c, (u32)skip);
	put_le32(hdr + 0x20, 0x80000004u);
	ok = buf_put(&out, hdr, sizeof hdr);
	while (ok && fed < total) {
		u32 got = src_read(&s, pcm, OPUS_FRAME), k;
		opus_int32 len;
		for (k = got; k < OPUS_FRAME; k++) pcm[k * 2] = pcm[k * 2 + 1] = 0.0f;
		for (k = 0; k < OPUS_FRAME * 2; k++) {
			/* above full scale the CELT encoder clips softly on its own; keep the input finite */
			if (!(pcm[k] == pcm[k])) pcm[k] = 0.0f;
		}
		len = opus_encode_float(enc, pcm, OPUS_FRAME, rec + 8, OPUS_PACKET);
		if (len > 0 && len < OPUS_PACKET && opus_packet_pad(rec + 8, len, OPUS_PACKET) == OPUS_OK) len = OPUS_PACKET;
		if (len != OPUS_PACKET) { ok = false; break; }
		opus_encoder_ctl(enc, OPUS_GET_FINAL_RANGE(&rng));
		put_be32(rec, (u32)len);
		put_be32(rec + 4, (u32)rng);
		ok = buf_put(&out, rec, 8 + OPUS_PACKET);
		fed += OPUS_FRAME;
	}
	opus_encoder_destroy(enc);
	src_close(&s);
	if (!ok) { free(out.b); return "the Opus encoder failed"; }
	put_le32(out.b + 0x24, (u32)(out.n - 0x28));
	ok = u_write_all(dst, out.b, out.n);
	free(out.b);
	return ok ? NULL : "cannot write the file";
}

/* ---- WAV ---------------------------------------------------------------------------------------- */

static s16 to_s16(float x)
{
	float v = x * 32767.0f;
	if (!(v == v)) return 0;
	if (v > 32767.0f) v = 32767.0f;
	if (v < -32768.0f) v = -32768.0f;
	return (s16)lrintf(v);
}

static void wav_header(u8 h[44], u64 frames, u32 ch, u32 rate)
{
	u32 data = (u32)(frames * ch * 2);
	memcpy(h, "RIFF", 4);
	put_le32(h + 4, 36 + data);
	memcpy(h + 8, "WAVEfmt ", 8);
	put_le32(h + 16, 16);
	put_le16(h + 20, 1);
	put_le16(h + 22, ch);
	put_le32(h + 24, rate);
	put_le32(h + 28, rate * ch * 2);
	put_le16(h + 32, ch * 2);
	put_le16(h + 34, 16);
	memcpy(h + 36, "data", 4);
	put_le32(h + 40, data);
}

bool mw_wav_write(const char* dst, const float* pcm, u64 frames, u32 channels, u32 rate)
{
	size_t n = 44 + (size_t)frames * channels * 2, i;
	u8* b = (u8*)malloc(n);
	bool ok;
	if (!b) return false;
	wav_header(b, frames, channels, rate);
	for (i = 0; i < (size_t)frames * channels; i++) put_le16(b + 44 + i * 2, (u16)to_s16(pcm[i]));
	ok = u_write_all(dst, b, n);
	free(b);
	return ok;
}

const char* mw_wav_from(const char* src, const char* dst, u32 rate, u32* ms)
{
	Src s;
	const char* e = src_open(&s, src, rate);
	float pcm[2048 * 2];
	size_t n, at = 44;
	u8* b;
	u32 got, k;
	bool ok;
	if (e) return e;
	if (s.out_total > (u64)rate * 3600u) { src_close(&s); return "the music is longer than an hour"; }
	n = 44 + (size_t)s.out_total * 4;
	b = (u8*)malloc(n);
	if (!b) { src_close(&s); return "out of memory"; }
	wav_header(b, s.out_total, 2, rate);
	while ((got = src_read(&s, pcm, 2048)) > 0)
		for (k = 0; k < got * 2 && at + 2 <= n; k++, at += 2) put_le16(b + at, (u16)to_s16(pcm[k]));
	if (ms) *ms = (u32)(s.out_total * 1000u / rate);
	src_close(&s);
	ok = u_write_all(dst, b, n);
	free(b);
	return ok ? NULL : "cannot write the file";
}

/* ---- pictures ------------------------------------------------------------------------------------ */

void mw_image_resize(const u8* src, u32 w, u32 h, u8* dst, u32 dw, u32 dh, bool square)
{
	u32 x0 = 0, y0 = 0, rw = w, rh = h, x, y, c;
	if (square) {
		u32 side = w < h ? w : h;
		x0 = (w - side) / 2;
		y0 = (h - side) / 2;
		rw = rh = side;
	}
	if (!w || !h || !dw || !dh) { if (dw && dh) memset(dst, 0, (size_t)dw * dh * 4); return; }
	for (y = 0; y < dh; y++)
		for (x = 0; x < dw; x++) {
			double acc[4] = { 0, 0, 0, 0 }, wsum = 0;
			u8* o = dst + ((size_t)y * dw + x) * 4;
			if (rw >= dw && rh >= dh) {
				/* the area under the pixel, edge pixels by their covered fraction, alpha-weighted */
				double sx0 = (double)x * rw / dw, sx1 = (double)(x + 1) * rw / dw;
				double sy0 = (double)y * rh / dh, sy1 = (double)(y + 1) * rh / dh;
				u32 ix, iy;
				for (iy = (u32)sy0; iy < rh && iy < sy1; iy++) {
					double wy = fmin(sy1, iy + 1.0) - fmax(sy0, (double)iy);
					for (ix = (u32)sx0; ix < rw && ix < sx1; ix++) {
						double wx = fmin(sx1, ix + 1.0) - fmax(sx0, (double)ix), wt = wx * wy;
						const u8* p = src + ((size_t)(y0 + iy) * w + (x0 + ix)) * 4;
						double a = p[3] * wt;
						acc[0] += p[0] * a; acc[1] += p[1] * a; acc[2] += p[2] * a; acc[3] += a;
						wsum += wt;
					}
				}
			} else {
				/* bilinear at the pixel's centre */
				double fx = ((double)x + 0.5) * rw / dw - 0.5, fy = ((double)y + 0.5) * rh / dh - 0.5;
				int ix = (int)floor(fx), iy = (int)floor(fy), dx, dy;
				double tx = fx - ix, ty = fy - iy;
				for (dy = 0; dy < 2; dy++)
					for (dx = 0; dx < 2; dx++) {
						int sx = ix + dx, sy = iy + dy;
						double wt = (dx ? tx : 1 - tx) * (dy ? ty : 1 - ty), a;
						const u8* p;
						if (sx < 0) sx = 0;
						if (sy < 0) sy = 0;
						if (sx >= (int)rw) sx = (int)rw - 1;
						if (sy >= (int)rh) sy = (int)rh - 1;
						p = src + ((size_t)(y0 + sy) * w + (x0 + sx)) * 4;
						a = p[3] * wt;
						acc[0] += p[0] * a; acc[1] += p[1] * a; acc[2] += p[2] * a; acc[3] += a;
						wsum += wt;
					}
			}
			for (c = 0; c < 3; c++) o[c] = acc[3] > 0 ? (u8)fmin(255.0, floor(acc[c] / acc[3] + 0.5)) : 0;
			o[3] = wsum > 0 ? (u8)fmin(255.0, floor(acc[3] / wsum + 0.5)) : 0;
		}
}

/* ---- BC7, mode 6 only: one subset, RGBA endpoints of 7 bits and a p-bit each, 4-bit indices.
 * The endpoints from the colours' principal axis, refined twice by least squares on the
 * indices; every p-bit pair tried. */

static const u8 k_w4[16] = { 0, 4, 9, 13, 17, 21, 26, 30, 34, 38, 43, 47, 51, 55, 60, 64 };

typedef struct { u32 q[2][4]; u32 p[2]; u8 idx[16]; u32 err; } Bc7Try;

static u32 bc7_eval(const u8 px[16][4], const float e[2][4], u32 p0, u32 p1, Bc7Try* t)
{
	u32 i, k, c, total = 0, pb[2];
	int ep[2][4];
	pb[0] = p0;
	pb[1] = p1;
	for (k = 0; k < 2; k++)
		for (c = 0; c < 4; c++) {
			float v = (e[k][c] - (float)pb[k]) * 0.5f;
			int q = (int)floorf(v + 0.5f);
			if (q < 0) q = 0;
			if (q > 127) q = 127;
			t->q[k][c] = (u32)q;
			ep[k][c] = q * 2 + (int)pb[k];
		}
	t->p[0] = p0;
	t->p[1] = p1;
	for (i = 0; i < 16; i++) {
		u32 best = 0xffffffffu, bi = 0;
		for (k = 0; k < 16; k++) {
			u32 err = 0;
			for (c = 0; c < 4; c++) {
				int v = (ep[0][c] * (64 - k_w4[k]) + ep[1][c] * k_w4[k] + 32) >> 6, d = v - px[i][c];
				err += (u32)(d * d);
			}
			if (err < best) { best = err; bi = k; }
		}
		t->idx[i] = (u8)bi;
		total += best;
	}
	t->err = total;
	return total;
}

static void bc7_best(const u8 px[16][4], const float e[2][4], Bc7Try* best)
{
	u32 a, b;
	Bc7Try t;
	best->err = 0xffffffffu;
	for (a = 0; a < 2; a++)
		for (b = 0; b < 2; b++)
			if (bc7_eval(px, e, a, b, &t) < best->err) *best = t;
}

typedef struct { u64 lo, hi; u32 pos; } BitW;

static void bits_put(BitW* w, u32 v, u32 n)
{
	u32 i;
	for (i = 0; i < n; i++, w->pos++) {
		u64 bit = (u64)((v >> i) & 1u);
		if (w->pos < 64) w->lo |= bit << w->pos;
		else w->hi |= bit << (w->pos - 64);
	}
}

static void bc7_block6(const u8 px[16][4], u8 out[16])
{
	float mean[4] = { 0, 0, 0, 0 }, cov[4][4], axis[4] = { 0.5f, 0.5f, 0.5f, 0.5f }, tmin = 1e30f, tmax = -1e30f, e[2][4];
	u32 i, c, k, it;
	Bc7Try best;
	BitW w = { 0, 0, 0 };

	for (i = 0; i < 16; i++) for (c = 0; c < 4; c++) mean[c] += px[i][c] / 16.0f;
	memset(cov, 0, sizeof cov);
	for (i = 0; i < 16; i++)
		for (c = 0; c < 4; c++)
			for (k = 0; k < 4; k++) cov[c][k] += (px[i][c] - mean[c]) * (px[i][k] - mean[k]);
	for (it = 0; it < 8; it++) {                 /* the principal axis by power iteration */
		float v[4], len = 0;
		for (c = 0; c < 4; c++) { v[c] = 0; for (k = 0; k < 4; k++) v[c] += cov[c][k] * axis[k]; }
		for (c = 0; c < 4; c++) len += v[c] * v[c];
		len = sqrtf(len);
		if (len < 1e-9f) break;
		for (c = 0; c < 4; c++) axis[c] = v[c] / len;
	}
	for (i = 0; i < 16; i++) {
		float t = 0;
		for (c = 0; c < 4; c++) t += (px[i][c] - mean[c]) * axis[c];
		if (t < tmin) tmin = t;
		if (t > tmax) tmax = t;
	}
	if (tmin > tmax) tmin = tmax = 0;
	for (c = 0; c < 4; c++) { e[0][c] = mean[c] + axis[c] * tmin; e[1][c] = mean[c] + axis[c] * tmax; }
	bc7_best(px, e, &best);

	for (it = 0; it < 2 && best.err; it++) {      /* least squares on the indices found */
		float aa = 0, ab = 0, bb = 0, ax[4] = { 0, 0, 0, 0 }, bx[4] = { 0, 0, 0, 0 }, det, ne[2][4];
		Bc7Try t;
		for (i = 0; i < 16; i++) {
			float b = k_w4[best.idx[i]] / 64.0f, a = 1.0f - b;
			aa += a * a; ab += a * b; bb += b * b;
			for (c = 0; c < 4; c++) { ax[c] += a * px[i][c]; bx[c] += b * px[i][c]; }
		}
		det = aa * bb - ab * ab;
		if (fabsf(det) < 1e-6f) break;
		for (c = 0; c < 4; c++) {
			ne[0][c] = (ax[c] * bb - bx[c] * ab) / det;
			ne[1][c] = (bx[c] * aa - ax[c] * ab) / det;
			for (k = 0; k < 2; k++) ne[k][c] = ne[k][c] < 0 ? 0 : ne[k][c] > 255 ? 255 : ne[k][c];
		}
		bc7_best(px, ne, &t);
		if (t.err >= best.err) break;
		best = t;
		memcpy(e, ne, sizeof e);
	}

	/* the anchor (pixel 0) has an implicit top index bit of 0: else swap the endpoints */
	if (best.idx[0] & 8u) {
		u32 tq[4], tp = best.p[0];
		memcpy(tq, best.q[0], sizeof tq);
		memcpy(best.q[0], best.q[1], sizeof tq);
		memcpy(best.q[1], tq, sizeof tq);
		best.p[0] = best.p[1];
		best.p[1] = tp;
		for (i = 0; i < 16; i++) best.idx[i] = (u8)(15u - best.idx[i]);
	}
	bits_put(&w, 1u << 6, 7);
	for (c = 0; c < 4; c++) { bits_put(&w, best.q[0][c], 7); bits_put(&w, best.q[1][c], 7); }
	bits_put(&w, best.p[0], 1);
	bits_put(&w, best.p[1], 1);
	bits_put(&w, best.idx[0], 3);
	for (i = 1; i < 16; i++) bits_put(&w, best.idx[i], 4);
	for (i = 0; i < 8; i++) { out[i] = (u8)(w.lo >> (8 * i)); out[8 + i] = (u8)(w.hi >> (8 * i)); }
}

void mw_bc7_encode(const u8* rgba, u32 w, u32 h, u8* out)
{
	u32 bx, by, i;
	for (by = 0; by < h / 4; by++)
		for (bx = 0; bx < w / 4; bx++) {
			u8 px[16][4];
			for (i = 0; i < 16; i++) memcpy(px[i], rgba + ((size_t)(by * 4 + i / 4) * w + bx * 4 + (i & 3)) * 4, 4);
			bc7_block6(px, out + ((size_t)by * (w / 4) + bx) * 16);
		}
}

/* ---- BNTX ------------------------------------------------------------------------------------------
 * The layout of every shipped jacket and title card (one texture, one mip): the header and NX
 * block, a memory pool of 0x140 zero bytes, the info pointer, _STR (an empty string and the
 * name) with the _DIC after it in the same block, BRTI (0x2a0 bytes of info, the texture and
 * view areas, the mip pointer), BRTD on the 4 KB boundary, the data, _RLT (the pointers). */

u32 mw_tegra_block_height_log2(u32 rows)
{
	u32 gobs = (rows + 7) / 8, bh = 1, lg = 0;
	while (bh < gobs && bh < 16) { bh <<= 1; lg++; }
	return lg;
}

u8* mw_bntx_wrap(const char* name, u32 w, u32 h, u32 bh_log2, const u8* data, u32 size, size_t* n)
{
	size_t nl = strlen(name), total;
	u32 dic, brti, brtd, dat, rlt, ref = 0, i, e;
	u8* b;
	if (nl == 0 || nl > 64) return NULL;
	dic = (u32)((0x1b8 + 2 + nl + 1 + 7) & ~(size_t)7);
	brti = dic + 0x28;
	dat = (brti + 0x2a8 + 0x10 + 0xfff) & ~0xfffu;
	brtd = dat - 0x10;
	rlt = (dat + size + 7) & ~7u;
	total = (size_t)rlt + 0x68;
	b = (u8*)calloc(total, 1);
	if (!b) return NULL;

	memcpy(b, "BNTX", 4);
	put_le32(b + 0x08, 0x00040100u);
	put_le16(b + 0x0c, 0xfeffu);
	b[0x0e] = 0x0c;                                  /* data aligned to 1 << 12 */
	b[0x0f] = 0x40;                                  /* 64-bit pointers */
	put_le32(b + 0x10, 0x1ba);                       /* the file's name: the texture's */
	put_le16(b + 0x16, 0x1a0);                       /* the first block */
	put_le32(b + 0x18, rlt);
	put_le32(b + 0x1c, (u32)total);
	memcpy(b + 0x20, "NX  ", 4);
	put_le32(b + 0x24, 1);
	put_le64(b + 0x28, 0x198);
	put_le64(b + 0x30, brtd);
	put_le64(b + 0x38, dic);
	put_le64(b + 0x40, 0x58);                        /* the memory pool, 0x140 bytes */
	put_le64(b + 0x198, brti);

	memcpy(b + 0x1a0, "_STR", 4);
	put_le32(b + 0x1a4, brti - 0x1a0);
	put_le32(b + 0x1a8, brti - 0x1a0);
	put_le32(b + 0x1b0, 1);
	put_le16(b + 0x1b8, (u32)nl);
	memcpy(b + 0x1ba, name, nl);

	/* the dictionary: a root and the name; the name's reference bit is its lowest set bit,
	 * counted from the last character's lowest bit */
	for (i = 0; i < nl * 8; i++) if (((u8)name[nl - 1 - i / 8] >> (i % 8)) & 1u) { ref = i; break; }
	memcpy(b + dic, "_DIC", 4);
	put_le32(b + dic + 4, 1);
	put_le32(b + dic + 8, 0xffffffffu);
	put_le16(b + dic + 12, 1);
	put_le16(b + dic + 14, 0);
	put_le64(b + dic + 16, 0x1b4);
	put_le32(b + dic + 24, ref);
	put_le16(b + dic + 28, 0);
	put_le16(b + dic + 30, 1);
	put_le64(b + dic + 32, 0x1b8);

	memcpy(b + brti, "BRTI", 4);
	put_le32(b + brti + 0x04, brtd - brti);
	put_le32(b + brti + 0x08, brtd - brti);
	b[brti + 0x10] = 0x09;                           /* flags */
	b[brti + 0x11] = 0x02;                           /* 2D */
	put_le16(b + brti + 0x16, 1);                    /* mips */
	put_le32(b + brti + 0x18, 1);                    /* samples */
	put_le32(b + brti + 0x1c, 0x2001);               /* BC7 UNORM */
	put_le32(b + brti + 0x20, 0x20);                 /* GPU access: texture */
	put_le32(b + brti + 0x24, w);
	put_le32(b + brti + 0x28, h);
	put_le32(b + brti + 0x2c, 1);                    /* depth */
	put_le32(b + brti + 0x30, 1);                    /* array length */
	put_le32(b + brti + 0x34, bh_log2);
	put_le32(b + brti + 0x38, 0x00010007u);
	put_le32(b + brti + 0x50, size);
	put_le32(b + brti + 0x54, 0x200);                /* alignment */
	put_le32(b + brti + 0x58, 0x05040302u);          /* channels R G B A */
	put_le32(b + brti + 0x5c, 1);                    /* 2D */
	put_le64(b + brti + 0x60, 0x1b8);
	put_le64(b + brti + 0x68, 0x20);
	put_le64(b + brti + 0x70, brti + 0x2a0);
	put_le64(b + brti + 0x80, brti + 0xa0);
	put_le64(b + brti + 0x88, brti + 0x1a0);
	put_le64(b + brti + 0x2a0, dat);

	memcpy(b + brtd, "BRTD", 4);
	put_le64(b + brtd + 8, (u64)size + 0x10);
	memcpy(b + dat, data, size);

	memcpy(b + rlt, "_RLT", 4);
	put_le32(b + rlt + 4, rlt);
	put_le32(b + rlt + 8, 2);
	/* sections {u64 0, u32 offset, u32 size, u32 first entry, u32 entries} */
	put_le32(b + rlt + 0x1c, brti + 0x2a8);          /* 0: the info, entries 0..3 */
	put_le32(b + rlt + 0x24, 4);
	put_le32(b + rlt + 0x30, brtd);                  /* 1: the data block, entry 4 */
	put_le32(b + rlt + 0x34, size + 0x10);
	put_le32(b + rlt + 0x38, 4);
	put_le32(b + rlt + 0x3c, 1);
	{
		/* {offset, structures, pointers each, then pointers skipped} */
		const u32 ent[5][4] = {
			{ 0x28, 2, 1, (0x198 - 0x28) / 8 - 1 },
			{ 0x38, 2, 2, (brti + 0x80 - 0x38) / 8 - 2 },
			{ dic + 0x10, 2, 1, 1 },
			{ brti + 0x60, 1, 3, 0 },
			{ 0x30, 2, 1, (brti + 0x2a0 - 0x30) / 8 - 1 },
		};
		for (e = 0; e < 5; e++) {
			u8* q = b + rlt + 0x40 + e * 8;
			put_le32(q, ent[e][0]);
			put_le16(q + 4, ent[e][1]);
			q[6] = (u8)ent[e][2];
			q[7] = (u8)ent[e][3];
		}
	}
	*n = total;
	return b;
}

u8* mw_bntx_bc7(const char* name, const u8* rgba, u32 w, u32 h, size_t* n)
{
	u32 bw = (w + 3) / 4, bh = (h + 3) / 4, lg = mw_tegra_block_height_log2(bh);
	size_t lin_n = (size_t)bw * bh * 16, sw_n = tex_tegra_size(bh, bw * 16, 1u << lg);
	u8 *lin, *sw, *out;
	if ((w & 3) || (h & 3)) return NULL;
	lin = (u8*)malloc(lin_n);
	sw = (u8*)malloc(sw_n);
	if (!lin || !sw) { free(lin); free(sw); return NULL; }
	mw_bc7_encode(rgba, w, h, lin);
	tex_swizzle_tegra(sw, sw_n, lin, bh, bw * 16, 1u << lg);
	out = mw_bntx_wrap(name, w, h, lg, sw, (u32)sw_n, n);
	free(lin);
	free(sw);
	return out;
}

/* ---- DDS ----------------------------------------------------------------------------------------- */

u8* mw_dds_rgba(const u8* rgba, u32 w, u32 h, size_t* n)
{
	size_t px = (size_t)w * h, i;
	u8* b = (u8*)calloc(128 + px * 4, 1);
	if (!b) return NULL;
	memcpy(b, "DDS ", 4);
	put_le32(b + 4, 124);
	put_le32(b + 8, 0x81007u);                       /* caps, height, width, pixel format, linear size */
	put_le32(b + 12, h);
	put_le32(b + 16, w);
	put_le32(b + 20, (u32)(px * 4));
	put_le32(b + 76, 32);                            /* the pixel format */
	put_le32(b + 80, 0x41u);                         /* RGB + alpha */
	put_le32(b + 88, 32);
	put_le32(b + 92, 0x00ff0000u);
	put_le32(b + 96, 0x0000ff00u);
	put_le32(b + 100, 0x000000ffu);
	put_le32(b + 104, 0xff000000u);
	put_le32(b + 108, 0x1000u);                      /* a texture */
	for (i = 0; i < px; i++) {
		b[128 + i * 4 + 0] = rgba[i * 4 + 2];
		b[128 + i * 4 + 1] = rgba[i * 4 + 1];
		b[128 + i * 4 + 2] = rgba[i * 4 + 0];
		b[128 + i * 4 + 3] = rgba[i * 4 + 3];
	}
	*n = 128 + px * 4;
	return b;
}
