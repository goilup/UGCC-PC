/*
 * media_write.c -- the media writers' proof (mediaw.h; docs/chart-editor.md step E5):
 *
 *   media_write <folder>...
 *
 * Under the folders given:
 *   - every .bntx holding one BC7 texture (Wai Wai Party's jackets and title cards):
 *     its data wrapped again by mw_bntx_wrap must give the file back byte for byte, and
 *     the Tegra layout undone and redone must give the data back;
 *   - every uncompressed .dds without mips (the arcade's): its pixels written again by
 *     mw_dds_rgba must give the file back byte for byte;
 *   - a sample of both, decoded and encoded again (BC7 mode 6): the PSNR against the
 *     shipped picture;
 *   - a sample of the music (.wav, .wav.opus): written as Nintendo Opus and decoded
 *     again by media.h -- the header as shipped, every packet 320 bytes, the signal in
 *     time with the source (the best lag 0) and its SNR; written as a 44.1 kHz WAV and
 *     back to the source's rate -- the resampler's SNR.
 * Exit 1 if any container is not identical or a check fails.
 */
#include <math.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <ctype.h>

#include "../src/media.h"
#include "../src/mediaw.h"
#include "../src/texdec.h"
#include "../src/ufile.h"

typedef struct { char** p; size_t n, cap; } List;

static void add(List* l, const char* s)
{
	if (l->n == l->cap) {
		l->cap = l->cap ? l->cap * 2 : 1024;
		l->p = (char**)realloc(l->p, l->cap * sizeof *l->p);
	}
	l->p[l->n++] = strdup(s);
}

static bool ends_ci(const char* s, const char* suf)
{
	size_t a = strlen(s), b = strlen(suf), i;
	if (a < b) return false;
	for (i = 0; i < b; i++) if (tolower((unsigned char)s[a - b + i]) != tolower((unsigned char)suf[i])) return false;
	return true;
}

typedef struct { const char* dir; List *bntx, *dds, *audio; } Walk;
static void walk(const char* dir, List* bntx, List* dds, List* audio);

static void each(const char* name, bool is_dir, void* ctx)
{
	Walk* w = (Walk*)ctx;
	char path[2048];
	if (!u_join(path, sizeof path, w->dir, name)) return;
	if (is_dir) { walk(path, w->bntx, w->dds, w->audio); return; }
	if (ends_ci(name, ".bntx")) add(w->bntx, path);
	else if (ends_ci(name, ".dds")) add(w->dds, path);
	else if (ends_ci(name, "_bgm.wav.opus") || ends_ci(name, "_BGM.wav")) add(w->audio, path);
}

static void walk(const char* dir, List* bntx, List* dds, List* audio)
{
	Walk w;
	w.dir = dir;
	w.bntx = bntx;
	w.dds = dds;
	w.audio = audio;
	u_dir_each(dir, each, &w);
}

static u32 le16(const u8* p) { return p[0] | ((u32)p[1] << 8); }
static u32 le32(const u8* p) { return p[0] | ((u32)p[1] << 8) | ((u32)p[2] << 16) | ((u32)p[3] << 24); }
static u64 le64(const u8* p) { return le32(p) | ((u64)le32(p + 4) << 32); }

static double psnr(const u8* a, const u8* b, size_t px)
{
	double se = 0;
	size_t i;
	for (i = 0; i < px * 4; i++) { double d = (double)a[i] - b[i]; se += d * d; }
	se /= (double)(px * 4);
	return se <= 0 ? 99.0 : 10.0 * log10(255.0 * 255.0 / se);
}

static float* read_all_audio(const char* path, u32* rate, u32* ch, u64* frames)
{
	MediaAudio a;
	float* out;
	u64 got = 0;
	s32 n;
	if (media_audio_open(path, &a)) return NULL;
	out = (float*)malloc((size_t)(a.frames + 4096) * a.channels * sizeof(float));
	if (!out) { media_audio_close(&a); return NULL; }
	while ((n = media_audio_read(&a, out + got * a.channels, 4096)) > 0) got += (u64)n;
	*rate = a.rate;
	*ch = a.channels;
	*frames = got;
	media_audio_close(&a);
	return out;
}

/* the SNR of y against x (channel 0) at lag `lag` (y[i + lag] ~ x[i]) over the middle of the song */
static double snr_at(const float* x, u32 xc, u64 xn, const float* y, u32 yc, u64 yn, long lag)
{
	double s = 0, e = 0;
	u64 i, from = xn / 4, to = xn / 4 + 48000 * 10;
	if (to > xn) to = xn;
	for (i = from; i < to; i++) {
		long j = (long)i + lag;
		double a, b;
		if (j < 0 || (u64)j >= yn) continue;
		a = x[i * xc];
		b = y[(u64)j * yc];
		s += a * a;
		e += (a - b) * (a - b);
	}
	return e <= 0 ? 199.0 : 10.0 * log10(s / e);
}

int main(int argc, char** argv)
{
	List bntx = { 0 }, dds = { 0 }, audio = { 0 };
	char tmp[1024], p1[1100], p2[1100];
	int i, bad = 0;
	int b_files = 0, b_same = 0, b_swz = 0, d_files = 0, d_same = 0, b_skip = 0, d_skip = 0;
	double psnr_min = 99, psnr_sum = 0;
	int psnr_n = 0;
	if (argc < 2) { fprintf(stderr, "usage: media_write <folder>...\n"); return 2; }
	for (i = 1; i < argc; i++) walk(argv[i], &bntx, &dds, &audio);
	snprintf(tmp, sizeof tmp, "%s", getenv("TEMP") ? getenv("TEMP") : ".");

	for (i = 0; i < (int)bntx.n; i++) {
		size_t n = 0, wn = 0;
		u8* d = u_read_all(bntx.p[i], &n, 64u << 20);
		u64 arr, bp, mips_ptr, data;
		u32 w, h, lg, size, nl, str;
		char name[80];
		u8* re;
		if (!d) continue;
		if (n < 0x200 || memcmp(d, "BNTX", 4) || le32(d + 0x24) != 1) { b_skip++; free(d); continue; }
		arr = le64(d + 0x28);
		bp = le64(d + arr);
		str = le16(d + 0x16);
		if (bp + 0x2a8 > n || le32(d + bp + 0x1c) != 0x2001 || le16(d + bp + 0x16) != 1 || memcmp(d + str, "_STR", 4)) { b_skip++; free(d); continue; }
		w = le32(d + bp + 0x24);
		h = le32(d + bp + 0x28);
		lg = le32(d + bp + 0x34) & 0xffu;
		size = le32(d + bp + 0x50);
		mips_ptr = le64(d + bp + 0x70);
		data = le64(d + mips_ptr);
		nl = le16(d + str + 0x18);
		if (nl >= sizeof name || data + size > n) { b_skip++; free(d); continue; }
		memcpy(name, d + str + 0x1a, nl);
		name[nl] = '\0';
		b_files++;
		re = mw_bntx_wrap(name, w, h, lg, d + data, size, &wn);
		if (re && wn == n && !memcmp(re, d, n)) b_same++;
		else if (bad++ < 10) {
			size_t k = 0;
			while (re && k < wn && k < n && re[k] == d[k]) k++;
			printf("  BNTX differs: %s (%s %ux%u bh %u): %zu vs %zu bytes, first difference at 0x%zx\n", bntx.p[i], name, w, h, lg, wn, n, k);
		}
		free(re);
		{
			/* the layout undone and redone */
			u32 rows = (h + 3) / 4, rb = (w + 3) / 4 * 16;
			size_t sn = tex_tegra_size(rows, rb, 1u << lg);
			u8 *lin = (u8*)malloc((size_t)rows * rb), *sw = (u8*)malloc(sn);
			if (lin && sw && sn == size) {
				tex_deswizzle_tegra(lin, d + data, size, rows, rb, 1u << lg);
				tex_swizzle_tegra(sw, sn, lin, rows, rb, 1u << lg);
				if (!memcmp(sw, d + data, sn)) b_swz++;
			}
			free(lin);
			free(sw);
		}
		/* a sample re-encoded: every 25th */
		if (i % 25 == 0) {
			MediaImage a, b;
			if (!media_image_load(bntx.p[i], &a)) {
				u8* f = mw_bntx_bc7(name, a.rgba, a.w, a.h, &wn);
				snprintf(p1, sizeof p1, "%s/ugcc_media_write.bntx", tmp);
				if (f && u_write_all(p1, f, wn) && !media_image_load(p1, &b)) {
					double q = psnr(a.rgba, b.rgba, (size_t)a.w * a.h);
					if (q < psnr_min) psnr_min = q;
					psnr_sum += q;
					psnr_n++;
					media_image_free(&b);
				} else bad++;
				free(f);
				media_image_free(&a);
			}
		}
		free(d);
	}

	for (i = 0; i < (int)dds.n; i++) {
		size_t n = 0, wn = 0;
		u8* d = u_read_all(dds.p[i], &n, 64u << 20);
		MediaImage a;
		u8* re;
		if (!d) continue;
		if (n < 128 || le32(d + 80) != 0x41 || le32(d + 88) != 32 || le32(d + 28) > 1 || le32(d + 8) != 0x81007u) { d_skip++; free(d); continue; }
		if (media_image_load(dds.p[i], &a)) { d_skip++; free(d); continue; }
		d_files++;
		re = mw_dds_rgba(a.rgba, a.w, a.h, &wn);
		if (re && wn == n && !memcmp(re, d, n)) d_same++;
		else if (bad++ < 10) {
			size_t k = 0;
			while (re && k < wn && k < n && re[k] == d[k]) k++;
			printf("  DDS differs: %s: %zu vs %zu bytes, first difference at 0x%zx\n", dds.p[i], wn, n, k);
		}
		free(re);
		media_image_free(&a);
		free(d);
	}

	printf("BNTX (one BC7 texture): %d files, %d written back byte-identical, %d with the layout undone and redone the same (%d other BNTX skipped)\n",
	       b_files, b_same, b_swz, b_skip);
	if (psnr_n) printf("BC7 (mode 6) on %d of them, decoded and encoded again: PSNR %.2f dB on average, %.2f at worst\n", psnr_n, psnr_sum / psnr_n, psnr_min);
	printf("DDS (A8R8G8B8, no mips): %d files, %d written back byte-identical (%d other DDS skipped)\n", d_files, d_same, d_skip);
	if (b_same != b_files || b_swz != b_files || d_same != d_files) bad++;

	/* the music: the first three found */
	for (i = 0; i < (int)audio.n && i < 3; i++) {
		u32 rate = 0, ch = 0, r2 = 0, c2 = 0, r3 = 0, c3 = 0, ms = 0;
		u64 fn = 0, n2 = 0, n3 = 0;
		float *x, *y = NULL, *z = NULL;
		size_t on = 0;
		u8* ob;
		long lag, best_lag = 0;
		double best = -1e9, s0;
		const char* e;
		bool pk = true;
		x = read_all_audio(audio.p[i], &rate, &ch, &fn);
		if (!x) continue;
		snprintf(p1, sizeof p1, "%s/ugcc_media_write.wav.opus", tmp);
		e = mw_opus_from(audio.p[i], p1, &ms);
		if (e) { printf("  Opus failed on %s: %s\n", audio.p[i], e); bad++; free(x); continue; }
		ob = u_read_all(p1, &on, 256u << 20);
		if (ob) {
			size_t o = 0x28;
			static const u8 k_head[0x20] = { 0x01, 0, 0, 0x80, 0x18, 0, 0, 0, 0, 2, 0x48, 1, 0x80, 0xbb, 0, 0, 0x20, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0x78, 0, 0, 0 };
			if (memcmp(ob, k_head, 0x20) || le32(ob + 0x24) != on - 0x28) pk = false;
			for (; o + 8 <= on; o += 8 + 320)
				if (ob[o] != 0 || ob[o + 1] != 0 || ob[o + 2] != 1 || ob[o + 3] != 0x40 || ob[o + 8] != 0xfc) { pk = false; break; }
			if (o != on) pk = false;
			free(ob);
		}
		y = read_all_audio(p1, &r2, &c2, &n2);
		/* the source at 48 kHz through the resampler, as the reference */
		snprintf(p2, sizeof p2, "%s/ugcc_media_write_48k.wav", tmp);
		if (!mw_wav_from(audio.p[i], p2, 48000, NULL)) z = read_all_audio(p2, &r3, &c3, &n3);
		if (y && z) {
			for (lag = -400; lag <= 400; lag++) {
				double s = snr_at(z, c3, n3, y, c2, n2, lag);
				if (s > best) { best = s; best_lag = lag; }
			}
			printf("Nintendo Opus from %s: %u ms, header as shipped and every packet 320 bytes CBR (TOC 0xfc): %s; decoded %llu frames for %llu (whole packets), in time at lag %ld, SNR %.1f dB\n",
			       audio.p[i], ms, pk ? "yes" : "NO", (unsigned long long)n2, (unsigned long long)n3, best_lag, best);
			if (!pk || best_lag != 0 || best < 12.0 || n2 < n3 || n2 - n3 >= 960) bad++;      /* whole 20 ms packets: up to 959 frames of padding */
		} else bad++;
		/* the resampler there and back: 48 kHz and back to the source's rate */
		snprintf(p1, sizeof p1, "%s/ugcc_media_write_back.wav", tmp);
		if (z && rate != 48000 && !mw_wav_from(p2, p1, rate, NULL)) {
			u32 r4, c4;
			u64 n4;
			float* v = read_all_audio(p1, &r4, &c4, &n4);
			if (v) {
				s0 = snr_at(x, ch, fn, v, c4, n4, 0);
				printf("  the resampler, %u -> 48000 -> %u Hz: %llu frames for %llu, SNR %.1f dB\n", rate, rate, (unsigned long long)n4, (unsigned long long)fn, s0);
				if (s0 < 40.0) bad++;
				free(v);
			}
		}
		free(x);
		free(y);
		free(z);
	}
	return bad ? 1 : 0;
}
