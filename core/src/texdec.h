/*
 * texdec.h -- texture data to RGBA8: the block-compressed formats the games
 * ship (BC1, BC2, BC3, BC7) and the Switch GPU's block-linear layout.
 *
 * The block formats follow Microsoft's documentation ("Texture Block
 * Compression in Direct3D 11", "BC7 Format", "BC7 Format Mode Reference");
 * the BC7 decoder and the de-swizzle are C transcriptions of the user's PC
 * port's own spec-derived decoders (bc_decode.cpp, tegra_swizzle.h).
 */
#ifndef UGCC_TEXDEC_H
#define UGCC_TEXDEC_H

#include "porttypes.h"

enum { TEX_RGBA8 = 1, TEX_BC1, TEX_BC2, TEX_BC3, TEX_BC7 };

/* Bytes per 4x4 block (BCn) or per texel (RGBA8). */
u32  tex_unit_bytes(int fmt);
bool tex_is_block(int fmt);

/* A linear surface of `fmt`, w x h texels, into RGBA8 (w*h*4, top row
 * first).  False if src_size is too small. */
bool tex_decode(int fmt, const u8* src, size_t src_size, u32 w, u32 h, u8* rgba);

/* A Tegra block-linear surface (GOBs of 64 bytes x 8 rows, `block_height`
 * GOB rows per block) into a linear one of `rows` x `row_bytes` (rows and
 * bytes of blocks for a BCn format).  Reads never pass src_size. */
void tex_deswizzle_tegra(u8* dst, const u8* src, size_t src_size, u32 rows, u32 row_bytes, u32 block_height);

/* The other way (mediaw.h writes the Switch's textures): a linear surface into a
 * block-linear one of tex_tegra_size bytes (the gaps zero). */
size_t tex_tegra_size(u32 rows, u32 row_bytes, u32 block_height);
void   tex_swizzle_tegra(u8* dst, size_t dst_size, const u8* src, u32 rows, u32 row_bytes, u32 block_height);

#endif /* UGCC_TEXDEC_H */
