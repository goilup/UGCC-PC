/*
 * media.h -- the games' music and pictures, read as they ship.
 *
 *   audio: RIFF WAVE (PCM 8/16/24/32, IEEE float 32) -- the arcade's BGM is
 *          PCM16 stereo 44.1 kHz.  (Wai Wai Party's Switch Opus: to come.)
 *   image: DDS, uncompressed RGB(A) by channel masks and BC1/BC2/BC3 -- the
 *          arcade's jackets are 512 x 256 RGBA8.  (Wai Wai Party's BNTX: to come.)
 */
#ifndef UGCC_MEDIA_H
#define UGCC_MEDIA_H

#include <stdio.h>
#include "porttypes.h"

typedef struct {
	FILE* f;
	u32   rate, channels, bits;
	u32   format;              /* 1 PCM, 3 IEEE float */
	u64   frames, pos;
	long  data_off;
	u8*   buf;                 /* conversion buffer */
	size_t buf_n;
} MediaAudio;

const char* media_audio_open(const char* path, MediaAudio* a);
/* Up to `frames` frames, interleaved float in [-1, 1]; returns the count
 * (0 at the end, -1 on a read error). */
s32  media_audio_read(MediaAudio* a, float* out, s32 frames);
bool media_audio_seek(MediaAudio* a, u64 frame);
void media_audio_close(MediaAudio* a);

typedef struct {
	u32 w, h;
	u8* rgba;                  /* w * h * 4, top row first */
} MediaImage;

const char* media_image_load(const char* path, MediaImage* img);
void        media_image_free(MediaImage* img);

#endif /* UGCC_MEDIA_H */
