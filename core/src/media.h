/*
 * media.h -- the games' music and pictures, read as they ship.
 *
 *   audio: RIFF WAVE (PCM 8/16/24/32, IEEE float 32) -- the arcade's BGM,
 *          PCM16 stereo 44.1 kHz;
 *          Nintendo Opus (".wav.opus": the 0x80000001 container around Opus
 *          packets, decoded by libopus) -- Wai Wai Party's BGM, 48 kHz.
 *   image: DDS (uncompressed by channel masks, BC1 / BC2 / BC3) -- the
 *          arcade's jackets, 512 x 256 RGBA8;
 *          BNTX (the Switch's texture container: RGBA8 / BC1 / BC2 / BC3 /
 *          BC7, block-linear) -- Wai Wai Party's jackets, 512 x 512 BC7.
 */
#ifndef UGCC_MEDIA_H
#define UGCC_MEDIA_H

#include <stdio.h>
#include "porttypes.h"

typedef struct MediaOpus MediaOpus;

typedef struct {
	u32   rate, channels;
	u64   frames, pos;
	/* WAV */
	FILE* f;
	u32   bits, format;            /* 1 PCM, 3 IEEE float */
	long  data_off;
	u8*   buf;                     /* conversion buffer */
	size_t buf_n;
	/* Nintendo Opus */
	MediaOpus* opus;
} MediaAudio;

const char* media_audio_open(const char* path, MediaAudio* a);
/* Up to `frames` frames, interleaved float in [-1, 1]; returns the count
 * (0 at the end, -1 on a read error). */
s32  media_audio_read(MediaAudio* a, float* out, s32 frames);
bool media_audio_seek(MediaAudio* a, u64 frame);
void media_audio_close(MediaAudio* a);

typedef struct {
	u32 w, h;
	u8* rgba;                      /* w * h * 4, top row first */
} MediaImage;

const char* media_image_load(const char* path, MediaImage* img);
void        media_image_free(MediaImage* img);

#endif /* UGCC_MEDIA_H */
