/*
 * picture.h -- a picture (RGBA pixels, png.c) made into flat colour models for a stage (stagebuild.c).  The games
 * draw each stage object in one colour, and a stage model's textures are never loaded (only the player's avatar
 * loads a model's pictures: GC4 MAX game.decrypted.exe 0x5DCE30 / 0x5DCF03, Wai Wai Party 0xA6CA0), so a picture is
 * one model per colour -- that colour's pixels as rectangles -- and one object per model, all in one plane.
 *
 * It fits a triangle budget: the largest size, then the most colours, whose rectangles fit.  Pixel art at its own
 * size with no more colours than asked comes out exactly; a bigger or more colourful picture is scaled down (area
 * averaged) and its colours reduced (median cut, no dithering; a lone pixel among one other colour takes it).
 * Pixels under half opaque are left out.
 */
#ifndef UGCC_PICTURE_H
#define UGCC_PICTURE_H

#include "porttypes.h"

#define PIC_MAX_COLORS 32u

typedef struct {
	u32   colors;      /* at most this many colours (layers), 2..32 */
	u32   triangles;   /* at most this many triangles in all, both sides counted */
	u32   pixels;      /* at most this many pixels along the longer side, 8..512 */
	bool  both_sides;  /* each rectangle faces both ways (the arcade culls the back of a face) */
	float width;       /* the longer side in world units */
} PicOptions;

typedef struct {
	u32    rgba;       /* its colour, 0xRRGGBBAA (opaque) */
	u32    pixels;     /* the picture's pixels it covers */
	u32    rects;
	float* v;          /* xyz: 4 corners per rectangle (each a 50th of a pixel wider, so no crack shows where they meet) */
	u32    nv;
	u32*   tri;        /* 2 per rectangle and side */
	u32    ntri;
} PicLayer;

typedef struct {
	u32       w, h;        /* the pixels it is made of (after the crop to its opaque part and any scaling down) */
	u32       nlayers;
	PicLayer* layers;      /* the most pixels first */
	u32       triangles;   /* in all */
	u32       max_vertices;/* of one layer (a model object: under 65,536 for the games) */
	bool      fits;        /* within the triangle budget (else the smallest it could be made) */
	u8*       rgba;        /* the picture as the layers show it, w x h RGBA from the top */
} PicResult;

/* w x h RGBA pixels (from the top) into layers.  Returns NULL on success, else a short static reason. */
const char* pic_make(const u8* rgba, u32 w, u32 h, const PicOptions* o, PicResult* out);
void pic_free(PicResult* r);

#endif /* UGCC_PICTURE_H */
