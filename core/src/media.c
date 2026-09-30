/*
 * media.c -- implements media.h.
 */
#include <stdlib.h>
#include <string.h>

#include <opus.h>

#include "media.h"
#include "texdec.h"
#include "ufile.h"

static u32 le16(const u8* p) { return p[0] | ((u32)p[1] << 8); }
static u32 le32(const u8* p) { return p[0] | ((u32)p[1] << 8) | ((u32)p[2] << 16) | ((u32)p[3] << 24); }
static u64 le64(const u8* p) { return le32(p) | ((u64)le32(p + 4) << 32); }
static u32 be32(const u8* p) { return ((u32)p[0] << 24) | ((u32)p[1] << 16) | ((u32)p[2] << 8) | p[3]; }

/* ---- Nintendo Opus -------------------------------------------------------------------
 *
 * The container (wwp3ds tools/nxopus2pcm.c documents each field against the
 * game's own loader):
 *   0x00 u32 LE 0x80000001  0x04 u32 size  0x09 s8 channels  0x0a s16 record size
 *   0x0c u32 rate  0x10 u32 data chunk offset  0x1c s16 pre-skip
 *   data chunk: u32 LE 0x80000004, u32 size, then records of
 *               { u32 BE packet length, u32 BE encoder final range, packet }
 * Frame 0 is the game's position 0: the pre-skip frames are dropped. */

#define OPUS_MAX_FRAMES 5760           /* 120 ms at 48 kHz, libopus's largest packet */

struct MediaOpus {
	u8*          file;
	size_t       size;
	size_t       data_start, data_end, next;   /* records */
	OpusDecoder* dec;
	u32          preskip;
	u64          skip;                          /* frames still to drop before output */
	float*       pcm;                           /* one decoded packet */
	u32          pcm_frames, pcm_at;
};

static const char* opus_open(const char* path, MediaAudio* a)
{
	MediaOpus* o;
	size_t n = 0, p;
	u32 data_off, dsize;
	int err = 0;
	u64 total = 0;
	u8* b = u_read_all(path, &n, 512u << 20);
	if (!b) return "cannot read the audio file";
	if (n < 0x20 || le32(b) != 0x80000001u) { free(b); return "not a Nintendo Opus file"; }
	a->channels = (u32)(s8)b[0x09];
	a->rate = le32(b + 0x0c);
	data_off = le32(b + 0x10);
	if (a->channels < 1 || a->channels > 2) { free(b); return "Nintendo Opus: channel count"; }
	if (a->rate != 48000 && a->rate != 24000 && a->rate != 16000 && a->rate != 12000 && a->rate != 8000) {
		free(b);
		return "Nintendo Opus: sample rate";
	}
	if ((size_t)data_off + 8 > n || le32(b + data_off) != 0x80000004u) { free(b); return "Nintendo Opus: no data chunk"; }
	dsize = le32(b + data_off + 4);
	if ((size_t)data_off + 8 + dsize > n) { free(b); return "Nintendo Opus: data chunk runs past the end"; }

	o = (MediaOpus*)calloc(1, sizeof *o);
	if (!o) { free(b); return "out of memory"; }
	o->file = b;
	o->size = n;
	o->data_start = o->next = (size_t)data_off + 8;
	o->data_end = o->data_start + dsize;
	o->preskip = (u32)(s16)le16(b + 0x1c);
	o->skip = o->preskip;
	o->pcm = (float*)malloc(sizeof(float) * OPUS_MAX_FRAMES * a->channels);
	o->dec = opus_decoder_create((opus_int32)a->rate, (int)a->channels, &err);
	if (!o->pcm || !o->dec || err != OPUS_OK) {
		if (o->dec) opus_decoder_destroy(o->dec);
		free(o->pcm);
		free(b);
		free(o);
		return "Nintendo Opus: decoder";
	}
	for (p = o->data_start; p + 8 <= o->data_end;) {        /* the length: every packet's frame count */
		u32 len = be32(b + p);
		int f;
		if (len == 0 || p + 8 + len > o->data_end) break;
		f = opus_packet_get_nb_samples(b + p + 8, (opus_int32)len, (opus_int32)a->rate);
		if (f > 0) total += (u64)f;
		p += 8 + len;
	}
	a->frames = total > o->preskip ? total - o->preskip : 0;
	a->opus = o;
	return NULL;
}

static s32 opus_read(MediaAudio* a, float* out, s32 frames)
{
	MediaOpus* o = a->opus;
	s32 done = 0;
	u32 ch = a->channels;
	while (done < frames) {
		if (o->pcm_at >= o->pcm_frames) {
			u32 len;
			int got;
			if (o->next + 8 > o->data_end) break;
			len = be32(o->file + o->next);
			if (len == 0 || o->next + 8 + len > o->data_end) break;
			got = opus_decode_float(o->dec, o->file + o->next + 8, (opus_int32)len, o->pcm, OPUS_MAX_FRAMES, 0);
			o->next += 8 + len;
			if (got < 0) return done ? done : -1;
			o->pcm_frames = (u32)got;
			o->pcm_at = 0;
			if (o->skip) {
				u32 drop = o->skip < (u64)o->pcm_frames ? (u32)o->skip : o->pcm_frames;
				o->pcm_at = drop;
				o->skip -= drop;
			}
			continue;
		}
		{
			u32 take = o->pcm_frames - o->pcm_at;
			if (take > (u32)(frames - done)) take = (u32)(frames - done);
			memcpy(out + (size_t)done * ch, o->pcm + (size_t)o->pcm_at * ch, sizeof(float) * take * ch);
			o->pcm_at += take;
			done += (s32)take;
		}
	}
	a->pos += (u64)done;
	return done;
}

/* Seek: whole packets that end more than 80 ms before the target are skipped
 * undecoded (their frame counts come from their TOCs); from there the
 * decoder runs, its output dropped up to the target -- the 80 ms pre-roll
 * lets it converge (RFC 7845 4.6), so a seek costs a few packets, not the
 * whole song before it.  The samples are close to a decode from the start
 * (mean difference ~2e-4 on a Wai Wai Party song), not bit-equal: fine for
 * previews, not for anything that is compared. */
static bool opus_seek(MediaAudio* a, u64 frame)
{
	MediaOpus* o = a->opus;
	u64 want = frame + o->preskip, preroll = (u64)a->rate * 80u / 1000u, at = 0;
	size_t p = o->data_start;
	opus_decoder_ctl(o->dec, OPUS_RESET_STATE);
	while (p + 8 <= o->data_end) {
		u32 len = be32(o->file + p);
		int f;
		if (len == 0 || p + 8 + len > o->data_end) break;
		f = opus_packet_get_nb_samples(o->file + p + 8, (opus_int32)len, (opus_int32)a->rate);
		if (f <= 0 || at + (u64)f + preroll > want) break;
		at += (u64)f;
		p += 8 + len;
	}
	o->next = p;
	o->pcm_frames = o->pcm_at = 0;
	o->skip = want - at;
	a->pos = frame;
	return true;
}

static void opus_close(MediaOpus* o)
{
	if (!o) return;
	if (o->dec) opus_decoder_destroy(o->dec);
	free(o->pcm);
	free(o->file);
	free(o);
}

/* ---- WAV ------------------------------------------------------------------------------ */

const char* media_audio_open(const char* path, MediaAudio* a)
{
	u8 h[12], ck[8], fmt[40];
	bool have_fmt = false;
	memset(a, 0, sizeof *a);
	a->f = u_fopen(path, "rb");
	if (!a->f) return "cannot open the audio file";
	if (fread(h, 1, 12, a->f) != 12) { media_audio_close(a); return "audio file too short"; }
	if (le32(h) == 0x80000001u) {
		const char* e;
		fclose(a->f);
		a->f = NULL;
		e = opus_open(path, a);
		if (e) media_audio_close(a);
		return e;
	}
	if (memcmp(h, "RIFF", 4) || memcmp(h + 8, "WAVE", 4)) { media_audio_close(a); return "not a RIFF WAVE or Nintendo Opus file"; }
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
	u32 bps, fsz;
	size_t want, got, i, n;
	if (a->opus) return frames > 0 ? opus_read(a, out, frames) : 0;
	bps = a->bits / 8;
	fsz = bps * a->channels;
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
	if (frame > a->frames) frame = a->frames;
	if (a->opus) return opus_seek(a, frame);
	if (!a->f) return false;
	if (fseek(a->f, a->data_off + (long)(frame * a->channels * (a->bits / 8)), SEEK_SET) != 0) return false;
	a->pos = frame;
	return true;
}

void media_audio_close(MediaAudio* a)
{
	if (!a) return;
	if (a->f) fclose(a->f);
	opus_close(a->opus);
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

static const char* dds_load(const u8* d, size_t n, MediaImage* img)
{
	u32 w, h, flags, fourcc, bits, rm, gm, bm, am, x, y;
	const u8* p;
	if (n < 128 || le32(d + 4) != 124) return "DDS: bad header";
	h = le32(d + 12);
	w = le32(d + 16);
	flags = le32(d + 80);
	fourcc = le32(d + 84);
	bits = le32(d + 88);
	rm = le32(d + 92); gm = le32(d + 96); bm = le32(d + 100); am = le32(d + 104);
	if (!w || !h || w > 8192 || h > 8192) return "DDS: bad size";
	img->rgba = (u8*)malloc((size_t)w * h * 4);
	if (!img->rgba) return "out of memory";
	img->w = w;
	img->h = h;
	p = d + 128;
	if (flags & 0x4u) {                                   /* DDPF_FOURCC */
		int fmt = !memcmp(&fourcc, "DXT1", 4) ? TEX_BC1 : !memcmp(&fourcc, "DXT3", 4) ? TEX_BC2 :
		          !memcmp(&fourcc, "DXT5", 4) ? TEX_BC3 : 0;
		if (!fmt) return "DDS: compression not supported";
		if (!tex_decode(fmt, p, n - 128, w, h, img->rgba)) return "DDS: truncated";
	} else if (flags & (0x40u | 0x20000u)) {            /* DDPF_RGB / DDPF_LUMINANCE */
		u32 bpp = bits / 8;
		bool alpha = (flags & 0x1u) != 0;
		size_t pitch = (size_t)w * bpp;
		if (bpp < 1 || bpp > 4) return "DDS: pixel size not supported";
		if (128 + pitch * h > n) return "DDS: truncated";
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
		return "DDS: pixel format not supported";
	}
	return NULL;
}

/* ---- BNTX -------------------------------------------------------------------------------
 *
 * Little-endian (wwp3ds tools/bntx_extract.py documents the layout):
 *   header "BNTX"; +0x20 "NX  ", +0x24 u32 texture count, +0x28 u64 -> u64[count] BRTI
 *   BRTI: +0x12 u16 tile mode (0 block-linear, 1 linear), +0x16 u16 mips,
 *         +0x1c u32 format (type << 8 | 01 UNORM / 06 SRGB), +0x24 u32 width,
 *         +0x28 u32 height, +0x34 u32 layout (low byte: log2 of the GOB rows per
 *         block), +0x70 u64 -> u64[mips] data pointers
 * The first texture's first mip is decoded. */

static const char* bntx_load(const u8* d, size_t n, MediaImage* img)
{
	u64 arr, bp, mips_ptr, data;
	u32 count, tile, fmt_code, w, h, bh_log2, rows, row_bytes, unit;
	int fmt;
	u8* linear;
	bool ok;
	if (n < 0x48 || memcmp(d + 0x20, "NX  ", 4)) return "BNTX: bad header";
	count = le32(d + 0x24);
	arr = le64(d + 0x28);
	if (!count || arr + 8 > n) return "BNTX: no texture";
	bp = le64(d + arr);
	if (bp + 0x78 > n || memcmp(d + bp, "BRTI", 4)) return "BNTX: bad texture info";
	tile = le16(d + bp + 0x12);
	fmt_code = le32(d + bp + 0x1c);
	w = le32(d + bp + 0x24);
	h = le32(d + bp + 0x28);
	bh_log2 = le32(d + bp + 0x34) & 0xffu;
	mips_ptr = le64(d + bp + 0x70);
	if (!w || !h || w > 8192 || h > 8192 || mips_ptr + 8 > n) return "BNTX: bad texture size";
	data = le64(d + mips_ptr);
	if (data >= n) return "BNTX: bad data pointer";
	switch (fmt_code >> 8) {
	case 0x0b: fmt = TEX_RGBA8; break;
	case 0x1a: fmt = TEX_BC1; break;
	case 0x1b: fmt = TEX_BC2; break;
	case 0x1c: fmt = TEX_BC3; break;
	case 0x20: fmt = TEX_BC7; break;
	default: return "BNTX: texture format not supported";
	}
	unit = tex_unit_bytes(fmt);
	rows = tex_is_block(fmt) ? (h + 3) / 4 : h;
	row_bytes = (tex_is_block(fmt) ? (w + 3) / 4 : w) * unit;
	linear = (u8*)malloc((size_t)rows * row_bytes);
	img->rgba = (u8*)malloc((size_t)w * h * 4);
	if (!linear || !img->rgba) { free(linear); return "out of memory"; }
	if (tile == 0) tex_deswizzle_tegra(linear, d + data, n - (size_t)data, rows, row_bytes, 1u << (bh_log2 > 5 ? 5 : bh_log2));
	else if ((size_t)rows * row_bytes <= n - (size_t)data) memcpy(linear, d + data, (size_t)rows * row_bytes);
	else { free(linear); return "BNTX: truncated"; }
	ok = tex_decode(fmt, linear, (size_t)rows * row_bytes, w, h, img->rgba);
	free(linear);
	if (!ok) return "BNTX: decode failed";
	img->w = w;
	img->h = h;
	return NULL;
}

/* A skin's img.dat: u32 size (big-endian), u16 n, (n + 1) u32 offsets, the
 * entries; the sheet is the last non-empty one (entry 2 in every skin).  It is
 * moved to the buffer's start (aligned); false if `d` is not such a file. */
static bool container_unwrap(u8* d, size_t* n)
{
	u32 size, count, i, from = 0, to = 0, prev;
	if (*n < 10) return false;
	size = ((u32)d[0] << 24) | ((u32)d[1] << 16) | ((u32)d[2] << 8) | d[3];
	count = ((u32)d[4] << 8) | d[5];
	if (size != *n || count < 1 || count > 16 || 6 + 4 * (count + 1) > *n) return false;
	prev = 6 + 4 * (count + 1);
	for (i = 0; i <= count; i++) {
		const u8* q = d + 6 + 4 * i;
		u32 o = ((u32)q[0] << 24) | ((u32)q[1] << 16) | ((u32)q[2] << 8) | q[3];
		if (o < prev || o > size) return false;
		if (i > 0 && o > prev) { from = prev; to = o; }
		prev = o;
	}
	if (to <= from) return false;
	memmove(d, d + from, to - from);
	*n = to - from;
	return true;
}

const char* media_image_load(const char* path, MediaImage* img)
{
	size_t n = 0;
	u8* d = u_read_all(path, &n, 64u << 20);
	const char* e;
	memset(img, 0, sizeof *img);
	if (!d) return "cannot read the image";
	if (n >= 4 && memcmp(d, "DDS ", 4) && memcmp(d, "BNTX", 4) && container_unwrap(d, &n) && n >= 4 && !memcmp(d, "\x89PNG", 4)) {
		free(d);
		return "a PNG (the host reads those)";
	}
	if (n >= 4 && !memcmp(d, "DDS ", 4)) e = dds_load(d, n, img);
	else if (n >= 4 && !memcmp(d, "BNTX", 4)) e = bntx_load(d, n, img);
	else e = "not a DDS or BNTX file";
	free(d);
	if (e) media_image_free(img);
	return e;
}

void media_image_free(MediaImage* img)
{
	if (!img) return;
	free(img->rgba);
	memset(img, 0, sizeof *img);
}
