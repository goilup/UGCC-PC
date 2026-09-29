/*
 * formats_stage.h -- the C mirror of tools/wmdlfmt.py, byte for byte: the two
 * sidecars of the 3D-stage milestone (docs/stage.md 5 item 1, docs/chart-
 * sections.md 12, docs/tumo.md), in the conventions of formats.h (PLAN.md 2):
 * little-endian, every record a multiple of 4 bytes, every table 4-byte
 * aligned from the file start, so a file is loadable with one read plus
 * pointer fix-up.
 *
 *   <stem>.wstg2   the stage sidecar v2 beside <stem>.wch (tools/stage_export.py):
 *                  the v1 .wstg fields (section 0's way scalars, section 1's
 *                  lookahead) + the fog track, sections 5/6/8 with extension
 *                  blocks 0/1/3, p2, section 9's objects with their five key
 *                  channels and ext block 2's parents, and the _clip bitmap as
 *                  run-length rows.  Wstg2Header (192), Wstg2S1 (24), Wstg2S5
 *                  (44), Wstg2S6 (12), Wstg2S8 (44), Wstg2Object (124),
 *                  Wstg2KeyBool (8), Wstg2KeyVec3 (20), Wstg2KeyRgba (24),
 *                  Wstg2ClipRun (4).
 *   <name>.wmdl    one stage model in sdmc:/wwp/models/ (tools/tumo2wmdl.py from
 *                  model/<name>.tumo): positions, per-layer u16 indices (3 per
 *                  triangle with the game's 1-3 quad split, 2 per line segment),
 *                  the file's edge list, the boxes.  WmdlHeader (160),
 *                  WmdlObject (64), WmdlLayer (24), WmdlVert (12), WmdlEdge (4).
 *
 * The v1 .wstg (render_project.h RenderStage, magic 'WSTG') is untouched: v2
 * is a NEW file with its own magic and extension, so the current loader
 * cannot mistake one for the other while the renderer stream switches.
 *
 * Every field's meaning and the address of the rule that reads it are in
 * tools/wmdlfmt.py's docstring (the format reference) and the docs it cites;
 * the comments here repeat the load-bearing ones.  tools/wmdldump.c compiles
 * this header unchanged on the PC (clang) and tools/stage_roundtrip.py holds
 * its output to the Python decoders, which is the round-trip proof PLAN.md
 * 2.6 asks for.
 *
 * No functions.  Portable: includes porttypes.h / formats.h, never <3ds.h>.
 */
#ifndef WWP_FORMATS_STAGE_H
#define WWP_FORMATS_STAGE_H

#include <stddef.h>
#include "porttypes.h"
#include "formats.h"          /* WWP_FOURCC */

/* ------------------------------------------------------------------------ */
/* <stem>.wstg2 -- the stage sidecar, version 2                              */
/* ------------------------------------------------------------------------ */

#define WSTG2_MAGIC          "WST2"
#define WSTG2_MAGIC_U32      WWP_FOURCC('W', 'S', 'T', '2')   /* 0x32545357 */
#define WSTG2_VERSION        2u
#define WSTG2_STEM_LEN       32
#define WSTG2_NAME_LEN       32           /* a model base name, NUL-padded (corpus max 31 over the staged set) */
#define WSTG2_NO_MODEL       0xffffffffu  /* Wstg2Object.model: a group node, never drawn (0x6e714) */
#define WSTG2_NO_PARENT      (-1)         /* Wstg2Object.parent */
#define WSTG2_CHANNELS       5            /* ch0 visibility, ch1 T, ch2 S, ch3 R deg, ch4 colour */

/* Wstg2Header.flags */
#define WSTG2_FLAG_HAS_CLIP  (1u << 0)    /* the _clip bitmap was accepted (A == object count, fmt_clip.py);
                                           * clear = the game draws everything (clip_ok false) and runs the
                                           * bounds test 0x7d2f0 instead (stage.md 3.4) */

/* The three key heads share one 8-byte layout, the game's own {t, interp,
 * loop} key (chart-sections.md 9.1: file k0 -> key+5 = loop, k1 -> key+4 =
 * interp), so ONE transcription of the search 0x51940 serves every channel
 * through a stride.  `vis` is ch0's k2 (its own bool array at obj+0xb8); 0 in
 * the vec3 / rgba keys. */
#define WSTG2_KEY_HEAD \
	u32 time_ms;      /* 0x00 */ \
	u8  loop;         /* 0x04 wrap t into the run of loop-flagged keys (0x5199c-0x51a38) */ \
	u8  interp;       /* 0x05 lerp towards the next key (frac, 0x51a44-0x51abc); on ch0: a 250 ms cross-fade before the NEXT key (0x6e768) */ \
	u8  vis;          /* 0x06 ch0 only: visible (0x6e74c-0x6e7a0) */ \
	u8  pad           /* 0x07 0 */

/* fmt <4sIIIffIIIfIf11I10II32s24s  size 192 */
typedef struct __attribute__((packed)) {
	char  magic[4];         /* 0x00 'WST2' */
	u32   version;          /* 0x04 WSTG2_VERSION */
	u32   size;             /* 0x08 the whole file in bytes (the one-read check) */
	u32   flags;            /* 0x0c WSTG2_FLAG_* */
	float t0;               /* 0x10 section 0's first scalar (particle spread; not read by the 3DS) */
	float t1;               /* 0x14 DEFAULT way lookahead, beats (stage+0x8c, 0x6efa8) */
	u32   t2;               /* 0x18 way colour A 0xRRGGBBAA (stage+0x90, 0x6f058) */
	u32   t3;               /* 0x1c way colour B (stage+0x94, 0x6f080) */
	u32   t4;               /* 0x20 fog on: the fallback when the section-1 record has no fog (0x6e320) */
	float t5;               /* 0x24 fog density fallback (0x6e33c); faded to 0 over the 100 ms after p2 (0x6e32c) */
	u32   t6;               /* 0x28 fog colour fallback RGBA (0x6e370) */
	float p2_s;             /* 0x2c the course end: objects fade out over the 100 ms after p2 (0x6e5ac-0x6e5e0) */
	u32   s1_count;         /* 0x30 */
	u32   s5_count;         /* 0x34 */
	u32   s6_count;         /* 0x38 */
	u32   s8_count;         /* 0x3c */
	u32   model_count;      /* 0x40 name table A */
	u32   obj_count;        /* 0x44 section 9 objects, file order = the _clip row order */
	u32   key_bool_count;   /* 0x48 the ch0 pool */
	u32   key_vec3_count;   /* 0x4c the ch1..3 pool */
	u32   key_rgba_count;   /* 0x50 the ch4 pool */
	u32   clip_run_count;   /* 0x54 */
	u32   clip_frame_count; /* 0x58 the bitmap's B; a frame >= B is not culled (0x6e6e4) */
	u32   off_s1;           /* 0x5c byte offsets from the file start, 4-byte aligned */
	u32   off_s5;           /* 0x60 */
	u32   off_s6;           /* 0x64 */
	u32   off_s8;           /* 0x68 */
	u32   off_models;       /* 0x6c model_count x char[WSTG2_NAME_LEN] */
	u32   off_objects;      /* 0x70 */
	u32   off_key_bool;     /* 0x74 */
	u32   off_key_vec3;     /* 0x78 */
	u32   off_key_rgba;     /* 0x7c */
	u32   off_clip_runs;    /* 0x80 */
	u32   reserved0;        /* 0x84 0 */
	char  stem[WSTG2_STEM_LEN]; /* 0x88 chart stem, NUL-padded */
	u8    reserved[24];     /* 0xa8 zero */
} Wstg2Header;

/* fmt <IfIBBBBIf  size 24 -- section 1 with ext blocks 0 (tint) and 3 (fog)
 * riding on the same records (chart-sections.md 4, 5); a block whose count
 * differs from section 1's is skipped by the loader (0x4e0a0), leaving the
 * defaults tint 0xffffffff / 0 */
typedef struct __attribute__((packed)) {
	u32   time_ms;      /* 0x00 */
	float beats;        /* 0x04 the way lookahead in beats from time_ms (0x6efb4..0x6effc) */
	u32   tint_rgba;    /* 0x08 ext0.x: the player-draw tint (5.1), 0xffffffff = none */
	u8    tint_lerp;    /* 0x0c ext0.b */
	u8    fog_on;       /* 0x0d ext3.b: this record sets the fog (else t4/t5/t6) */
	u8    fog_lerp_c;   /* 0x0e ext3.c: lerp the colour to the next record's (or t6) by (t - t_i) / (t_i+1 - t_i) */
	u8    fog_lerp_d;   /* 0x0f ext3.d: lerp the density likewise (or t5) */
	u32   fog_rgba;     /* 0x10 ext3.x */
	float fog_density;  /* 0x14 ext3.y (exp2: f = 1 - exp(-(density * depth)^2), stage.md 2.3) */
} Wstg2S1;

/* fmt <IIIIIfffffI  size 44 -- section 5, the spawner (chart-sections.md 6);
 * stored for the effects milestone, not drawn this round */
typedef struct __attribute__((packed)) {
	u32   time_ms;      /* 0x00 */
	u32   a;            /* 0x04 UNKNOWN */
	u32   mode;         /* 0x08 b: 1 random screen scatter, 2, 3 ring; else no spawn */
	u32   res;          /* 0x0c c: resource id 34..38 (the table behind 0x49e40 untraced) */
	u32   rgba;         /* 0x10 the instance colour */
	float v[3];         /* 0x14 f0..f2: drift per beat (PROVISIONAL) */
	float every_beats;  /* 0x20 f3: spawn interval in beats */
	float life_beats;   /* 0x24 f4: instance lifetime in beats */
	u32   d_raw;        /* 0x28 the file's d; the runtime keeps (int)(d * 1.8f) (0x4d5f4, const 0x4f69dc) */
} Wstg2S5;

/* fmt <III  size 12 -- section 6, screen-effect events (chart-sections.md 7) */
typedef struct __attribute__((packed)) {
	u32 time_ms;        /* 0x00 */
	u32 kind;           /* 0x04 a: 0 none, 1..7 the handlers of the 0x4fa75c table */
	u32 rgba;           /* 0x08 b: colour; alpha = the low byte, faded over one beat in / out (0x6e058-0x6e0bc) */
} Wstg2S6;

/* fmt <I9IBBBB  size 44 -- section 8, the background (chart-sections.md 8) */
typedef struct __attribute__((packed)) {
	u32 time_ms;        /* 0x00 */
	u32 c[9];           /* 0x04 c0..c3 the corners (0,0) (w,0) (0,h) (w,h) of 0x129c0; c4..c8 ext block 1's five
	                     *      (the 3x3 grid when grid3, 0x13790 x4); each | 0xff as the loader stores them */
	u8  lerp;           /* 0x28 a: lerp every colour towards record i+1's by (t - t_i) / (t_i+1 - t_i) (0x6d72c) */
	u8  pulse;          /* 0x29 b: scale every colour by 0.5 + 0.25 x beat pulse (0x6d5d4) */
	u8  grid3;          /* 0x2a ext1.b: the 3x3 variant */
	u8  pad;            /* 0x2b 0 */
} Wstg2S8;

/* fmt <IiBBBB16f5I5III  size 124 -- one section-9 object (chart-sections.md 9, stage.md 3.1-3.2) */
typedef struct __attribute__((packed)) {
	u32   model;        /* 0x00 index into the model table; WSTG2_NO_MODEL = group node (skipped at 0x6e714) */
	s32   parent;       /* 0x04 ext block 2: colour multiply + M = own x parent (0x6e7ac, 0x6e83c); -1 none */
	u8    b0;           /* 0x08 draw as wireframe: the edge list as lines (0xa5200, 0x6e96c) */
	u8    b1;           /* 0x09 hue-cycle the colour by mgr+0x2c (0x6e8f8-0x6e968; the scalar is UNKNOWN) */
	u8    b2;           /* 0x0a exempt from the end fade after p2 (0x6e7e8) */
	u8    pad;          /* 0x0b 0 */
	float f[16];        /* 0x0c f[0..2] T, f[3..5] S (only when any is non-zero, 0x7d1bc), f[6..8] R deg (0xa30e0),
	                     *      f[9..12] RGBA (the default colour, 0x7ceb0), f[13..15] not read by the pass (UNKNOWN) */
	u32   key_off[WSTG2_CHANNELS];    /* 0x4c the first key of each channel in its pool:
	                                   *      [0] -> key_bool, [1..3] -> key_vec3, [4] -> key_rgba */
	u32   key_count[WSTG2_CHANNELS];  /* 0x60 */
	u32   clip_off;     /* 0x74 this object's runs in the clip-run pool */
	u32   clip_count;   /* 0x78 0 when WSTG2_FLAG_HAS_CLIP is clear */
} Wstg2Object;

/* fmt <IBBBB  size 8 -- ch0 visibility key */
typedef struct __attribute__((packed)) {
	WSTG2_KEY_HEAD;
} Wstg2KeyBool;

/* fmt <IBBBB3f  size 20 -- ch1 translation, ch2 scale, ch3 rotation (degrees);
 * M = T(f0..2) T(ch1) R(f6..8) R(ch3) S(f3..5) S(ch2) (0x7cf90; the multiply
 * side of 0xa1d30 is PROVISIONAL, stage.md 3.2) */
typedef struct __attribute__((packed)) {
	WSTG2_KEY_HEAD;
	float v[3];         /* 0x08 */
} Wstg2KeyVec3;

/* fmt <IBBBB4f  size 24 -- ch4 colour, unpacked as the loader does (0xa36a0 at
 * 0x4e024: r = (u >> 24) / 255, g, b, a = (u & 0xff) / 255) */
typedef struct __attribute__((packed)) {
	WSTG2_KEY_HEAD;
	float v[4];         /* 0x08 r g b a */
} Wstg2KeyRgba;

/* fmt <HH  size 4 -- the frames [first, end) in which the object's _clip byte
 * is non-zero (a lossless run-length row of fmt_clip.py; the frame at time t
 * is (u32)(t / 16.66666603f), 0x6e604) */
typedef struct __attribute__((packed)) {
	u16 first;
	u16 end;
} Wstg2ClipRun;

/* ------------------------------------------------------------------------ */
/* <name>.wmdl -- one stage model                                             */
/* ------------------------------------------------------------------------ */

#define WMDL_MAGIC           "WMDL"
#define WMDL_MAGIC_U32       WWP_FOURCC('W', 'M', 'D', 'L')   /* 0x4c444d57 */
#define WMDL_VERSION         1u
#define WMDL_NAME_LEN        32
#define WMDL_MAX_VERTS       65535u       /* u16 indices; the engine narrows its edge indices to u16 too (0xa6520) */

/* WmdlHeader.flags */
#define WMDL_FLAG_HAS_NODES  (1u << 0)    /* the source has a skeleton: the rest-pose positions are exported, the
                                           * .tusc clip is not (PROVISIONAL: drawn static) */
#define WMDL_FLAG_BBOX_ZERO  (1u << 1)    /* an object ships an all-zero bbox (tumo.md 2); vbox_* is the real extent */

/* WmdlLayer.mode (the .tumo's layer.mode; Draw passes primitive 4 / 2, tumo.md 4) */
#define WMDL_MODE_POLY       0            /* indices are a triangle list (3 per triangle) */
#define WMDL_MODE_LINE       1            /* indices are a line list (2 per segment) */

/* fmt <4sIII8I5I12fI32s8s  size 160 */
typedef struct __attribute__((packed)) {
	char  magic[4];         /* 0x00 'WMDL' */
	u32   version;          /* 0x04 WMDL_VERSION */
	u32   size;             /* 0x08 the whole file in bytes */
	u32   flags;            /* 0x0c WMDL_FLAG_* */
	u32   object_count;     /* 0x10 objects in the .tumo (1 in 6,761 of 6,810 files; Lemon's city has 7).  PROVISIONAL:
	                         *      every object is drawn with the record's matrix and colour (no capture of a
	                         *      multi-object model exists; the per-object table lets a renderer restrict it) */
	u32   vertex_count;     /* 0x14 the merged pool, <= WMDL_MAX_VERTS */
	u32   layer_count;      /* 0x18 */
	u32   index_count;      /* 0x1c u16 indices over all layers */
	u32   edge_count;       /* 0x20 */
	u32   tri_count;        /* 0x24 triangles over the polygon layers (a budget number) */
	u32   seg_count;        /* 0x28 line segments over the line layers */
	u32   node_count;       /* 0x2c skeleton nodes in the source (not exported) */
	u32   off_objects;      /* 0x30 WmdlObject[object_count] */
	u32   off_verts;        /* 0x34 WmdlVert[vertex_count] */
	u32   off_layers;       /* 0x38 WmdlLayer[layer_count] */
	u32   off_indices;      /* 0x3c u16[index_count], padded to 4 */
	u32   off_edges;        /* 0x40 WmdlEdge[edge_count] */
	float bbox_min[3];      /* 0x44 the union of the FILE boxes: what the game copies to obj+0x44/+0x50 for 0x7d2f0 */
	float bbox_max[3];      /* 0x50 */
	float vbox_min[3];      /* 0x5c the union of the boxes recomputed from the vertices */
	float vbox_max[3];      /* 0x68 */
	u32   src_size;         /* 0x74 the .tumo's byte size */
	char  name[WMDL_NAME_LEN]; /* 0x78 the model base name, NUL-padded */
	u8    reserved[8];      /* 0x98 zero */
} WmdlHeader;

/* fmt <8I3f3fff  size 64 -- one source object; its vertices / layers / edges
 * are the slices [base, base + count) of the pools */
typedef struct __attribute__((packed)) {
	u32   vert_base;        /* 0x00 */
	u32   vert_count;       /* 0x04 */
	u32   layer_base;       /* 0x08 */
	u32   layer_count;      /* 0x0c */
	u32   edge_base;        /* 0x10 */
	u32   edge_count;       /* 0x14 */
	u32   node_count;       /* 0x18 */
	u32   texture_count;    /* 0x1c 0 in every staged model (textured layers assert on an unskinned model, tumo.md 4) */
	float bbox_min[3];      /* 0x20 the file's, verbatim (all-zero in 2,731 corpus objects) */
	float bbox_max[3];      /* 0x2c */
	float bbox_min_len;     /* 0x38 the file's |bbox_min| */
	float bbox_max_len;     /* 0x3c the file's |bbox_max| */
} WmdlObject;

/* fmt <IiiIII  size 24 -- one layer = one draw call */
typedef struct __attribute__((packed)) {
	u32 object;             /* 0x00 the source object */
	s32 mode;               /* 0x04 WMDL_MODE_* */
	s32 texture_no;         /* 0x08 -1 untextured (every staged layer) */
	u32 face_count;         /* 0x0c source faces (3- or 4-corner for polygons, 2-corner for lines) */
	u32 index_base;         /* 0x10 into the u16 pool */
	u32 index_count;        /* 0x14 == the game's layer.index_count: 3 per triangle, 6 per quad, 2 per segment */
} WmdlLayer;

/* fmt <3f  size 12 */
typedef struct __attribute__((packed)) {
	float x, y, z;
} WmdlVert;

/* fmt <HH  size 4 -- the file's unique undirected edge set of all faces of all layers (tumo.md 3 row 6) */
typedef struct __attribute__((packed)) {
	u16 a, b;
} WmdlEdge;

/* ------------------------------------------------------------------------ */
/* Layout proofs (tools/wmdlfmt.py: the same offsets from the format strings) */
/* ------------------------------------------------------------------------ */

WWP_STATIC_ASSERT(sizeof(Wstg2Header)  == 192, "Wstg2Header must be 192 bytes");
WWP_STATIC_ASSERT(sizeof(Wstg2S1)      == 24,  "Wstg2S1 must be 24 bytes");
WWP_STATIC_ASSERT(sizeof(Wstg2S5)      == 44,  "Wstg2S5 must be 44 bytes");
WWP_STATIC_ASSERT(sizeof(Wstg2S6)      == 12,  "Wstg2S6 must be 12 bytes");
WWP_STATIC_ASSERT(sizeof(Wstg2S8)      == 44,  "Wstg2S8 must be 44 bytes");
WWP_STATIC_ASSERT(sizeof(Wstg2Object)  == 124, "Wstg2Object must be 124 bytes");
WWP_STATIC_ASSERT(sizeof(Wstg2KeyBool) == 8,   "Wstg2KeyBool must be 8 bytes");
WWP_STATIC_ASSERT(sizeof(Wstg2KeyVec3) == 20,  "Wstg2KeyVec3 must be 20 bytes");
WWP_STATIC_ASSERT(sizeof(Wstg2KeyRgba) == 24,  "Wstg2KeyRgba must be 24 bytes");
WWP_STATIC_ASSERT(sizeof(Wstg2ClipRun) == 4,   "Wstg2ClipRun must be 4 bytes");
WWP_STATIC_ASSERT(sizeof(WmdlHeader)   == 160, "WmdlHeader must be 160 bytes");
WWP_STATIC_ASSERT(sizeof(WmdlObject)   == 64,  "WmdlObject must be 64 bytes");
WWP_STATIC_ASSERT(sizeof(WmdlLayer)    == 24,  "WmdlLayer must be 24 bytes");
WWP_STATIC_ASSERT(sizeof(WmdlVert)     == 12,  "WmdlVert must be 12 bytes");
WWP_STATIC_ASSERT(sizeof(WmdlEdge)     == 4,   "WmdlEdge must be 4 bytes");

WWP_STATIC_ASSERT(offsetof(Wstg2Header, version)          == 0x04, "Wstg2Header.version");
WWP_STATIC_ASSERT(offsetof(Wstg2Header, size)             == 0x08, "Wstg2Header.size");
WWP_STATIC_ASSERT(offsetof(Wstg2Header, flags)            == 0x0c, "Wstg2Header.flags");
WWP_STATIC_ASSERT(offsetof(Wstg2Header, t0)               == 0x10, "Wstg2Header.t0");
WWP_STATIC_ASSERT(offsetof(Wstg2Header, t1)               == 0x14, "Wstg2Header.t1");
WWP_STATIC_ASSERT(offsetof(Wstg2Header, t2)               == 0x18, "Wstg2Header.t2");
WWP_STATIC_ASSERT(offsetof(Wstg2Header, t3)               == 0x1c, "Wstg2Header.t3");
WWP_STATIC_ASSERT(offsetof(Wstg2Header, t4)               == 0x20, "Wstg2Header.t4");
WWP_STATIC_ASSERT(offsetof(Wstg2Header, t5)               == 0x24, "Wstg2Header.t5");
WWP_STATIC_ASSERT(offsetof(Wstg2Header, t6)               == 0x28, "Wstg2Header.t6");
WWP_STATIC_ASSERT(offsetof(Wstg2Header, p2_s)             == 0x2c, "Wstg2Header.p2_s");
WWP_STATIC_ASSERT(offsetof(Wstg2Header, s1_count)         == 0x30, "Wstg2Header.s1_count");
WWP_STATIC_ASSERT(offsetof(Wstg2Header, s5_count)         == 0x34, "Wstg2Header.s5_count");
WWP_STATIC_ASSERT(offsetof(Wstg2Header, s6_count)         == 0x38, "Wstg2Header.s6_count");
WWP_STATIC_ASSERT(offsetof(Wstg2Header, s8_count)         == 0x3c, "Wstg2Header.s8_count");
WWP_STATIC_ASSERT(offsetof(Wstg2Header, model_count)      == 0x40, "Wstg2Header.model_count");
WWP_STATIC_ASSERT(offsetof(Wstg2Header, obj_count)        == 0x44, "Wstg2Header.obj_count");
WWP_STATIC_ASSERT(offsetof(Wstg2Header, key_bool_count)   == 0x48, "Wstg2Header.key_bool_count");
WWP_STATIC_ASSERT(offsetof(Wstg2Header, key_vec3_count)   == 0x4c, "Wstg2Header.key_vec3_count");
WWP_STATIC_ASSERT(offsetof(Wstg2Header, key_rgba_count)   == 0x50, "Wstg2Header.key_rgba_count");
WWP_STATIC_ASSERT(offsetof(Wstg2Header, clip_run_count)   == 0x54, "Wstg2Header.clip_run_count");
WWP_STATIC_ASSERT(offsetof(Wstg2Header, clip_frame_count) == 0x58, "Wstg2Header.clip_frame_count");
WWP_STATIC_ASSERT(offsetof(Wstg2Header, off_s1)           == 0x5c, "Wstg2Header.off_s1");
WWP_STATIC_ASSERT(offsetof(Wstg2Header, off_s5)           == 0x60, "Wstg2Header.off_s5");
WWP_STATIC_ASSERT(offsetof(Wstg2Header, off_s6)           == 0x64, "Wstg2Header.off_s6");
WWP_STATIC_ASSERT(offsetof(Wstg2Header, off_s8)           == 0x68, "Wstg2Header.off_s8");
WWP_STATIC_ASSERT(offsetof(Wstg2Header, off_models)       == 0x6c, "Wstg2Header.off_models");
WWP_STATIC_ASSERT(offsetof(Wstg2Header, off_objects)      == 0x70, "Wstg2Header.off_objects");
WWP_STATIC_ASSERT(offsetof(Wstg2Header, off_key_bool)     == 0x74, "Wstg2Header.off_key_bool");
WWP_STATIC_ASSERT(offsetof(Wstg2Header, off_key_vec3)     == 0x78, "Wstg2Header.off_key_vec3");
WWP_STATIC_ASSERT(offsetof(Wstg2Header, off_key_rgba)     == 0x7c, "Wstg2Header.off_key_rgba");
WWP_STATIC_ASSERT(offsetof(Wstg2Header, off_clip_runs)    == 0x80, "Wstg2Header.off_clip_runs");
WWP_STATIC_ASSERT(offsetof(Wstg2Header, reserved0)        == 0x84, "Wstg2Header.reserved0");
WWP_STATIC_ASSERT(offsetof(Wstg2Header, stem)             == 0x88, "Wstg2Header.stem");
WWP_STATIC_ASSERT(offsetof(Wstg2Header, reserved)         == 0xa8, "Wstg2Header.reserved");

WWP_STATIC_ASSERT(offsetof(Wstg2S1, beats)       == 0x04, "Wstg2S1.beats");
WWP_STATIC_ASSERT(offsetof(Wstg2S1, tint_rgba)   == 0x08, "Wstg2S1.tint_rgba");
WWP_STATIC_ASSERT(offsetof(Wstg2S1, tint_lerp)   == 0x0c, "Wstg2S1.tint_lerp");
WWP_STATIC_ASSERT(offsetof(Wstg2S1, fog_on)      == 0x0d, "Wstg2S1.fog_on");
WWP_STATIC_ASSERT(offsetof(Wstg2S1, fog_lerp_c)  == 0x0e, "Wstg2S1.fog_lerp_c");
WWP_STATIC_ASSERT(offsetof(Wstg2S1, fog_lerp_d)  == 0x0f, "Wstg2S1.fog_lerp_d");
WWP_STATIC_ASSERT(offsetof(Wstg2S1, fog_rgba)    == 0x10, "Wstg2S1.fog_rgba");
WWP_STATIC_ASSERT(offsetof(Wstg2S1, fog_density) == 0x14, "Wstg2S1.fog_density");

WWP_STATIC_ASSERT(offsetof(Wstg2S5, a)           == 0x04, "Wstg2S5.a");
WWP_STATIC_ASSERT(offsetof(Wstg2S5, mode)        == 0x08, "Wstg2S5.mode");
WWP_STATIC_ASSERT(offsetof(Wstg2S5, res)         == 0x0c, "Wstg2S5.res");
WWP_STATIC_ASSERT(offsetof(Wstg2S5, rgba)        == 0x10, "Wstg2S5.rgba");
WWP_STATIC_ASSERT(offsetof(Wstg2S5, v)           == 0x14, "Wstg2S5.v");
WWP_STATIC_ASSERT(offsetof(Wstg2S5, every_beats) == 0x20, "Wstg2S5.every_beats");
WWP_STATIC_ASSERT(offsetof(Wstg2S5, life_beats)  == 0x24, "Wstg2S5.life_beats");
WWP_STATIC_ASSERT(offsetof(Wstg2S5, d_raw)       == 0x28, "Wstg2S5.d_raw");

WWP_STATIC_ASSERT(offsetof(Wstg2S6, kind)        == 0x04, "Wstg2S6.kind");
WWP_STATIC_ASSERT(offsetof(Wstg2S6, rgba)        == 0x08, "Wstg2S6.rgba");

WWP_STATIC_ASSERT(offsetof(Wstg2S8, c)           == 0x04, "Wstg2S8.c");
WWP_STATIC_ASSERT(offsetof(Wstg2S8, lerp)        == 0x28, "Wstg2S8.lerp");
WWP_STATIC_ASSERT(offsetof(Wstg2S8, pulse)       == 0x29, "Wstg2S8.pulse");
WWP_STATIC_ASSERT(offsetof(Wstg2S8, grid3)       == 0x2a, "Wstg2S8.grid3");
WWP_STATIC_ASSERT(offsetof(Wstg2S8, pad)         == 0x2b, "Wstg2S8.pad");

WWP_STATIC_ASSERT(offsetof(Wstg2Object, parent)     == 0x04, "Wstg2Object.parent");
WWP_STATIC_ASSERT(offsetof(Wstg2Object, b0)         == 0x08, "Wstg2Object.b0");
WWP_STATIC_ASSERT(offsetof(Wstg2Object, b1)         == 0x09, "Wstg2Object.b1");
WWP_STATIC_ASSERT(offsetof(Wstg2Object, b2)         == 0x0a, "Wstg2Object.b2");
WWP_STATIC_ASSERT(offsetof(Wstg2Object, f)          == 0x0c, "Wstg2Object.f");
WWP_STATIC_ASSERT(offsetof(Wstg2Object, key_off)    == 0x4c, "Wstg2Object.key_off");
WWP_STATIC_ASSERT(offsetof(Wstg2Object, key_count)  == 0x60, "Wstg2Object.key_count");
WWP_STATIC_ASSERT(offsetof(Wstg2Object, clip_off)   == 0x74, "Wstg2Object.clip_off");
WWP_STATIC_ASSERT(offsetof(Wstg2Object, clip_count) == 0x78, "Wstg2Object.clip_count");

WWP_STATIC_ASSERT(offsetof(Wstg2KeyBool, loop)   == 0x04, "Wstg2KeyBool.loop");
WWP_STATIC_ASSERT(offsetof(Wstg2KeyBool, interp) == 0x05, "Wstg2KeyBool.interp");
WWP_STATIC_ASSERT(offsetof(Wstg2KeyBool, vis)    == 0x06, "Wstg2KeyBool.vis");
WWP_STATIC_ASSERT(offsetof(Wstg2KeyVec3, loop)   == 0x04, "Wstg2KeyVec3.loop");
WWP_STATIC_ASSERT(offsetof(Wstg2KeyVec3, interp) == 0x05, "Wstg2KeyVec3.interp");
WWP_STATIC_ASSERT(offsetof(Wstg2KeyVec3, v)      == 0x08, "Wstg2KeyVec3.v");
WWP_STATIC_ASSERT(offsetof(Wstg2KeyRgba, loop)   == 0x04, "Wstg2KeyRgba.loop");
WWP_STATIC_ASSERT(offsetof(Wstg2KeyRgba, interp) == 0x05, "Wstg2KeyRgba.interp");
WWP_STATIC_ASSERT(offsetof(Wstg2KeyRgba, v)      == 0x08, "Wstg2KeyRgba.v");
WWP_STATIC_ASSERT(offsetof(Wstg2ClipRun, end)    == 0x02, "Wstg2ClipRun.end");

WWP_STATIC_ASSERT(offsetof(WmdlHeader, object_count) == 0x10, "WmdlHeader.object_count");
WWP_STATIC_ASSERT(offsetof(WmdlHeader, vertex_count) == 0x14, "WmdlHeader.vertex_count");
WWP_STATIC_ASSERT(offsetof(WmdlHeader, layer_count)  == 0x18, "WmdlHeader.layer_count");
WWP_STATIC_ASSERT(offsetof(WmdlHeader, index_count)  == 0x1c, "WmdlHeader.index_count");
WWP_STATIC_ASSERT(offsetof(WmdlHeader, edge_count)   == 0x20, "WmdlHeader.edge_count");
WWP_STATIC_ASSERT(offsetof(WmdlHeader, tri_count)    == 0x24, "WmdlHeader.tri_count");
WWP_STATIC_ASSERT(offsetof(WmdlHeader, seg_count)    == 0x28, "WmdlHeader.seg_count");
WWP_STATIC_ASSERT(offsetof(WmdlHeader, node_count)   == 0x2c, "WmdlHeader.node_count");
WWP_STATIC_ASSERT(offsetof(WmdlHeader, off_objects)  == 0x30, "WmdlHeader.off_objects");
WWP_STATIC_ASSERT(offsetof(WmdlHeader, off_verts)    == 0x34, "WmdlHeader.off_verts");
WWP_STATIC_ASSERT(offsetof(WmdlHeader, off_layers)   == 0x38, "WmdlHeader.off_layers");
WWP_STATIC_ASSERT(offsetof(WmdlHeader, off_indices)  == 0x3c, "WmdlHeader.off_indices");
WWP_STATIC_ASSERT(offsetof(WmdlHeader, off_edges)    == 0x40, "WmdlHeader.off_edges");
WWP_STATIC_ASSERT(offsetof(WmdlHeader, bbox_min)     == 0x44, "WmdlHeader.bbox_min");
WWP_STATIC_ASSERT(offsetof(WmdlHeader, bbox_max)     == 0x50, "WmdlHeader.bbox_max");
WWP_STATIC_ASSERT(offsetof(WmdlHeader, vbox_min)     == 0x5c, "WmdlHeader.vbox_min");
WWP_STATIC_ASSERT(offsetof(WmdlHeader, vbox_max)     == 0x68, "WmdlHeader.vbox_max");
WWP_STATIC_ASSERT(offsetof(WmdlHeader, src_size)     == 0x74, "WmdlHeader.src_size");
WWP_STATIC_ASSERT(offsetof(WmdlHeader, name)         == 0x78, "WmdlHeader.name");
WWP_STATIC_ASSERT(offsetof(WmdlHeader, reserved)     == 0x98, "WmdlHeader.reserved");

WWP_STATIC_ASSERT(offsetof(WmdlObject, vert_count)    == 0x04, "WmdlObject.vert_count");
WWP_STATIC_ASSERT(offsetof(WmdlObject, layer_base)    == 0x08, "WmdlObject.layer_base");
WWP_STATIC_ASSERT(offsetof(WmdlObject, edge_base)     == 0x10, "WmdlObject.edge_base");
WWP_STATIC_ASSERT(offsetof(WmdlObject, node_count)    == 0x18, "WmdlObject.node_count");
WWP_STATIC_ASSERT(offsetof(WmdlObject, texture_count) == 0x1c, "WmdlObject.texture_count");
WWP_STATIC_ASSERT(offsetof(WmdlObject, bbox_min)      == 0x20, "WmdlObject.bbox_min");
WWP_STATIC_ASSERT(offsetof(WmdlObject, bbox_max)      == 0x2c, "WmdlObject.bbox_max");
WWP_STATIC_ASSERT(offsetof(WmdlObject, bbox_min_len)  == 0x38, "WmdlObject.bbox_min_len");
WWP_STATIC_ASSERT(offsetof(WmdlObject, bbox_max_len)  == 0x3c, "WmdlObject.bbox_max_len");

WWP_STATIC_ASSERT(offsetof(WmdlLayer, mode)        == 0x04, "WmdlLayer.mode");
WWP_STATIC_ASSERT(offsetof(WmdlLayer, texture_no)  == 0x08, "WmdlLayer.texture_no");
WWP_STATIC_ASSERT(offsetof(WmdlLayer, face_count)  == 0x0c, "WmdlLayer.face_count");
WWP_STATIC_ASSERT(offsetof(WmdlLayer, index_base)  == 0x10, "WmdlLayer.index_base");
WWP_STATIC_ASSERT(offsetof(WmdlLayer, index_count) == 0x14, "WmdlLayer.index_count");
WWP_STATIC_ASSERT(offsetof(WmdlVert, z)            == 0x08, "WmdlVert.z");
WWP_STATIC_ASSERT(offsetof(WmdlEdge, b)            == 0x02, "WmdlEdge.b");

/* Measured over the 12 staged songs (tools/stage_export.py / tumo2wmdl.py,
 * 2026-09-20): a loader may size static bounds from these.  The base tree's
 * worst case is larger (the biggest section 9 has 2,904 objects: the
 * sw_sweetstar _clip's A); a chart beyond the bounds is refused, not truncated. */
#define WSTG2_MAX_OBJECTS_STAGED   1710u   /* sw_losto_* */
#define WSTG2_MAX_KEYS_STAGED      9841u   /* sw_dontfight_hard_1, all five channels */
#define WSTG2_MAX_CLIP_RUNS_STAGED 8949u   /* sw_usa_hard_1 */
#define WMDL_MAX_VERTS_STAGED      5366u   /* the largest staged model's merged pool */

#endif /* WWP_FORMATS_STAGE_H */
