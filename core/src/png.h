/*
 * png.h -- a PNG file read into 8-bit RGBA (the stage editor's pictures, picture.c).  Every colour type and bit
 * depth of the standard (greyscale, truecolour, palette, each with or without alpha; 1 to 16 bits), tRNS, the five
 * filters, and Adam7 interlacing.  Self-contained but for gz.c's inflate.
 */
#ifndef UGCC_PNG_H
#define UGCC_PNG_H

#include "porttypes.h"

#define PNG_MAX_SIDE 8192u

/* `n` bytes of a PNG file into a new malloc block of w x h RGBA pixels (row by row from the top).  Returns NULL on
 * success, else a short static reason (*rgba is then NULL). */
const char* png_decode(const u8* d, size_t n, u8** rgba, u32* w, u32* h);

#endif /* UGCC_PNG_H */
