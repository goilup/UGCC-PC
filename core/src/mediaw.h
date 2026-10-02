/*
 * mediaw.h -- the games' music and pictures, written the way they ship
 * (media.h reads them): what an export (export.h) puts in a game's folders.
 *
 *   audio  any audio media.h reads, resampled (a windowed-sinc filter) to
 *          -- Wai Wai Party: Nintendo Opus, 48 kHz stereo, CELT only, 20 ms
 *             frames of 320 bytes CBR, pre-skip 120: every shipped
 *             <bgm>_bgm.wav.opus is exactly this (libopus's restricted
 *             low-delay mode at 128 kb/s);
 *          -- the arcade: RIFF WAVE PCM16 stereo 44.1 kHz.
 *   image  RGBA8, resized (an area average down, bilinear up) and cropped to
 *          the centre square when asked, into
 *          -- BNTX: one texture, BC7 (mode 6), Tegra block-linear, one mip, the
 *             container laid out as every shipped jacket and title card is
 *             (byte-identical for the same name, size and data: tests/media_write.c);
 *          -- DDS: uncompressed A8R8G8B8, no mips, the arcade's own header.
 */
#ifndef UGCC_MEDIAW_H
#define UGCC_MEDIAW_H

#include "porttypes.h"

/* ---- audio ------------------------------------------------------------------------ */

/* The audio file `src` (anything media_audio_open reads) written as Nintendo Opus
 * (`dst`).  NULL on success, else a reason; *ms (optional) gets the length. */
const char* mw_opus_from(const char* src, const char* dst, u32* ms);

/* ... as RIFF WAVE PCM16 stereo at `rate`. */
const char* mw_wav_from(const char* src, const char* dst, u32 rate, u32* ms);

/* Interleaved float samples (frames x channels, [-1, 1]) as a PCM16 WAV file at
 * `rate`, `channels` as given. */
bool mw_wav_write(const char* dst, const float* pcm, u64 frames, u32 channels, u32 rate);

/* ---- pictures --------------------------------------------------------------------- */

/* `src` (w x h RGBA8, top row first) resized to dw x dh into dst (dw * dh * 4); with
 * `square`, the centre square of src is what is resized. */
void mw_image_resize(const u8* src, u32 w, u32 h, u8* dst, u32 dw, u32 dh, bool square);

/* RGBA8 (w, h multiples of 4) to BC7 blocks, row by row (w/4 * h/4 * 16 bytes). */
void mw_bc7_encode(const u8* rgba, u32 w, u32 h, u8* out);

/* A BNTX holding one BC7 texture named `name` (the file's own name, without .bntx):
 * w x h RGBA8, encoded and laid out block-linear.  A new malloc block, *n its size;
 * NULL if out of memory or the name is too long (64 bytes). */
u8* mw_bntx_bc7(const char* name, const u8* rgba, u32 w, u32 h, size_t* n);

/* The container alone around BC7 blocks already block-linear (`data`, `size` bytes,
 * the GOB rows per block 1 << bh_log2): the test's way in. */
u8* mw_bntx_wrap(const char* name, u32 w, u32 h, u32 bh_log2, const u8* data, u32 size, size_t* n);

/* The block height (log2 of GOB rows per block) the Switch's tools pick for a
 * surface `rows` blocks high. */
u32 mw_tegra_block_height_log2(u32 rows);

/* A DDS of w x h RGBA8, written as the arcade's A8R8G8B8 with no mips. */
u8* mw_dds_rgba(const u8* rgba, u32 w, u32 h, size_t* n);

#endif /* UGCC_MEDIAW_H */
