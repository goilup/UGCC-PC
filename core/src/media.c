/*
 * media.c -- implements media.h.
 */
#include <stdlib.h>
#include <string.h>

#include "media.h"
#include "ufile.h"

static u32 le16(const u8* p) { return p[0] | ((u32)p[1] << 8); }
static u32 le32(const u8* p) { return p[0] | ((u32)p[1] << 8) | ((u32)p[2] << 16) | ((u32)p[3] << 24); }

/* ---- WAV ------------------------------------------------------------------------------ */

const char* media_audio_open(const char* path, MediaAudio* a)
{
	u8 h[12], ck[8], fmt[40];
	bool have_fmt = false;
	memset(a, 0, sizeof *a);
	a->f = u_fopen(path, "rb");
	if (!a->f) return "cannot open the audio file";
	if (fread(h, 1, 12, a->f) != 12 || memcmp(h, "RIFF", 4) || memcmp(h + 8, "WAVE", 4)) {
		media_audio_close(a);
		return "not a RIFF WAVE file";
	}
	for (;;) {
		u32 size;
		if (fread(ck, 1, 8, a->f) != 8) { media_audio_close(a); return "WAVE: no data chunk"; }
		size = le32(ck + 4);
		if (!memcmp(ck, "fmt ", 4)) {
			u32 take = size < sizeof fmt ? size : (u32)sizeof fmt;
			if (size < 16 || fread(fmt, 1, take, a->f) != take) { media_audio_close(a); return "WAVE: bad fmt chunk"; }
			if (size > take) fseek(a->f, (long)(size - take), SEEK_CUR);
			a->format = le16(fmt);
			a->channels = le16(fmt + 2);
			a->rate = le32(fmt + 4);
			a->bits = le16(fmt + 14);
			if (a->format == 0xfffe && take >= 26) a->format = le16(fmt + 24);   /* EXTENSIBLE: the subformat GUID's first word */
			have_fmt = true;
		} else if (!memcmp(ck, "data", 4)) {
			if (!have_fmt) { media_audio_close(a); return "WAVE: data before fmt"; }
			a->data_off = ftell(a->f);
			if (!a->channels || !a->bits) { media_audio_close(a); return "WAVE: no channels"; }
			a->frames = size / (a->channels * (a->bits / 8));
			break;
		} else {
			fseek(a->f, (long)(size + (size & 1)), SEEK_CUR);
		}
	}
	if (!((a->format == 1 && (a->bits == 8 || a->bits == 16 || a->bits == 24 || a->bits == 32)) ||
	      (a->format == 3 && a->bits == 32))) {
		media_audio_close(a);
		return "WAVE: not PCM 8/16/24/32 or float 32";
	}
	if (a->channels > 8 || a->rate < 8000 || a->rate > 192000) { media_audio_close(a); return "WAVE: unsupported layout"; }
	return NULL;
}

s32 media_audio_read(MediaAudio* a, float* out, s32 frames)
{
	u32 bps = a->bits / 8, fsz = bps * a->channels;
	size_t want, got, i, n;
	if (!a->f || frames <= 0) return 0;
	if ((u64)frames > a->frames - a->pos) frames = (s32)(a->frames - a->pos);
	if (frames <= 0) return 0;
	want = (size_t)frames * fsz;
	if (a->buf_n < want) {
		u8* nb = (u8*)realloc(a->buf, want);
		if (!nb) return -1;
		a->buf = nb;
		a->buf_n = want;
	}
	got = fread(a->buf, 1, want, a->f);
	frames = (s32)(got / fsz);
	n = (size_t)frames * a->channels;
	for (i = 0; i < n; i++) {
		const u8* p = a->buf + i * bps;
		float v;
		switch (a->bits) {
		case 8:  v = ((float)p[0] - 128.0f) / 128.0f; break;
		case 16: v = (float)(s16)le16(p) / 32768.0f; break;
		case 24: v = (float)((s32)(((u32)p[0] << 8) | ((u32)p[1] << 16) | ((u32)p[2] << 24)) >> 8) / 8388608.0f; break;
		default:
			if (a->format == 3) { u32 u = le32(p); memcpy(&v, &u, 4); }
			else v = (float)((double)(s32)le32(p) / 2147483648.0);
			break;
		}
		out[i] = v;
	}
	a->pos += (u64)frames;
	return frames;
}

bool media_audio_seek(MediaAudio* a, u64 frame)
{
	if (!a->f) return false;
	if (frame > a->frames) frame = a->frames;
	if (fseek(a->f, a->data_off + (long)(frame * a->channels * (a->bits / 8)), SEEK_SET) != 0) return false;
	a->pos = frame;
	return true;
}

void media_audio_close(MediaAudio* a)
{
	if (!a) return;
	if (a->f) fclose(a->f);
	free(a->buf);
	memset(a, 0, sizeof *a);
}

/* ---- DDS ------------------------------------------------------------------------------- */

static u32 mask_shift(u32 m) { u32 s = 0; if (!m) return 0; while (!(m & 1u)) { m >>= 1; s++; } return s; }
static u32 mask_max(u32 m) { return m ? m >> mask_shift(m) : 0; }

static u8 chan(u32 px, u32 m, u8 dflt)
{
	u32 mx = mask_max(m);
	if (!mx) return dflt;
	return (u8)((((px & m) >> mask_shift(m)) * 255u + mx / 2) / mx);
}

static void rgb565(u32 c, u8 out[4])
{
	u32 r = (c >> 11) & 31, g = (c >> 5) & 63, b = c & 31;
	out[0] = (u8)((r * 527 + 23) >> 6);
	out[1] = (u8)((g * 259 + 33) >> 6);
	out[2] = (u8)((b * 527 + 23) >> 6);
	out[3] = 255;
}

/* one 4x4 colour block (BC1; `four` = the 4-colour mode BC2/BC3 always use) */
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
	if (a[0] > a[1]) for (i = 1; i < 7; i++) a[i + 1] = ((7 - i) * a[0] + i * a[1] + 3) / 7;
	else {
		for (i = 1; i < 5; i++) a[i + 1] = ((5 - i) * a[0] + i * a[1] + 2) / 5;
		a[6] = 0;
		a[7] = 255;
	}
	for (i = 0; i < 6; i++) bits |= (u64)b[2 + i] << (8 * i);
	for (i = 0; i < 16; i++) px[i][3] = (u8)a[(bits >> (3 * i)) & 7];
}

const char* media_image_load(const char* path, MediaImage* img)
{
	size_t n = 0;
	u8* d = u_read_all(path, &n, 64u << 20);
	u32 w, h, flags, fourcc, bits, rm, gm, bm, am, x, y;
	const u8* p;
	memset(img, 0, sizeof *img);
	if (!d) return "cannot read the image";
	if (n < 128 || memcmp(d, "DDS ", 4) || le32(d + 4) != 124) { free(d); return "not a DDS file"; }
	h = le32(d + 12);
	w = le32(d + 16);
	flags = le32(d + 80);
	fourcc = le32(d + 84);
	bits = le32(d + 88);
	rm = le32(d + 92); gm = le32(d + 96); bm = le32(d + 100); am = le32(d + 104);
	if (!w || !h || w > 8192 || h > 8192) { free(d); return "DDS: bad size"; }
	img->rgba = (u8*)malloc((size_t)w * h * 4);
	if (!img->rgba) { free(d); return "out of memory"; }
	img->w = w;
	img->h = h;
	p = d + 128;

	if (flags & 0x4u) {                                   /* DDPF_FOURCC */
		bool dxt1 = !memcmp(&fourcc, "DXT1", 4), dxt3 = !memcmp(&fourcc, "DXT3", 4), dxt5 = !memcmp(&fourcc, "DXT5", 4);
		u32 bw = (w + 3) / 4, bh = (h + 3) / 4, bsz = dxt1 ? 8 : 16, bx, by, i;
		if (!dxt1 && !dxt3 && !dxt5) { media_image_free(img); free(d); return "DDS: compression not supported"; }
		if (128 + (size_t)bw * bh * bsz > n) { media_image_free(img); free(d); return "DDS: truncated"; }
		for (by = 0; by < bh; by++)
			for (bx = 0; bx < bw; bx++) {
				const u8* b = p + ((size_t)by * bw + bx) * bsz;
				u8 px[16][4];
				if (dxt1) bc1_block(b, px, false);
				else {
					bc1_block(b + 8, px, true);
					if (dxt3) for (i = 0; i < 16; i++) px[i][3] = (u8)(((b[i / 2] >> (4 * (i & 1))) & 15) * 17);
					else bc3_alpha(b, px);
				}
				for (i = 0; i < 16; i++) {
					u32 X = bx * 4 + (i & 3), Y = by * 4 + i / 4;
					if (X < w && Y < h) memcpy(img->rgba + ((size_t)Y * w + X) * 4, px[i], 4);
				}
			}
	} else if (flags & (0x40u | 0x20000u)) {            /* DDPF_RGB / DDPF_LUMINANCE */
		u32 bpp = bits / 8;
		bool alpha = (flags & 0x1u) != 0;
		size_t pitch = (size_t)w * bpp;
		if (bpp < 1 || bpp > 4) { media_image_free(img); free(d); return "DDS: pixel size not supported"; }
		if (128 + pitch * h > n) { media_image_free(img); free(d); return "DDS: truncated"; }
		for (y = 0; y < h; y++)
			for (x = 0; x < w; x++) {
				const u8* s = p + y * pitch + (size_t)x * bpp;
				u32 px = 0, k;
				u8* o = img->rgba + ((size_t)y * w + x) * 4;
				for (k = 0; k < bpp; k++) px |= (u32)s[k] << (8 * k);
				if (flags & 0x20000u) {
					o[0] = o[1] = o[2] = chan(px, rm, 0);
				} else {
					o[0] = chan(px, rm, 0);
					o[1] = chan(px, gm, 0);
					o[2] = chan(px, bm, 0);
				}
				o[3] = alpha ? chan(px, am, 255) : 255;
			}
	} else {
		media_image_free(img);
		free(d);
		return "DDS: pixel format not supported";
	}
	free(d);
	return NULL;
}

void media_image_free(MediaImage* img)
{
	if (!img) return;
	free(img->rgba);
	memset(img, 0, sizeof *img);
}
