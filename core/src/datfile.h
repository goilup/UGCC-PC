/*
 * datfile.h -- the games' chart files, whole and lossless: read into a model
 * that keeps every field of every section, and written back.  The base of the
 * stage editor (docs/chart-editor.md): what is read is written back byte for
 * byte, so a chart the editor saves is a chart the games load.
 *
 * Three files make a chart (wwp3ds chart-format.md, chart-sections.md;
 * D:/WWP/tools/fmt_chart_sections.py, whose field list this follows):
 *   <stem>.dat(.gz)       the chart: a header of section offsets, sections 0..9,
 *                         then the extension area;
 *   <stem>_ext.dat(.gz)   the sidecar: tagged blocks, tag 2 the partner lane
 *                         (the DUAL SLIDE arrows), tag 3 a byte per object;
 *   <stem>_clip.dat(.gz)  a visibility bitmap, a byte per object per 60 Hz frame.
 * Big-endian throughout.  Wai Wai Party gzips them (gz.h); the arcade does not.
 *
 * Nothing is interpreted or corrected on the way in: a note's type stays the
 * file's even where the game rewrites it on load, floats keep their bits, and
 * whatever a section holds past the records it is known to hold is kept as
 * bytes (`rest`) and written back in place.  Section 7, whose layout nobody
 * has solved, is kept as bytes.
 */
#ifndef UGCC_DATFILE_H
#define UGCC_DATFILE_H

#include "porttypes.h"

/* A run of bytes with its length (a string, or something kept as it is). */
typedef struct { u8* b; u32 n; } DatBytes;

/* ---- the chart: sections 0..9 ---------------------------------------------- */

typedef struct { u32 time_ms, bpm; } DatBpm;
/* a timing-list entry (game-rules.md 2): kind 1 ms, 3 the gap to the next note, else beats */
typedef struct { u32 time, kind; float value; } DatTiming;
typedef struct { u32 n; DatTiming* e; } DatTimingList;          /* s16 count on disk */

/* section 0: the stage parameters */
typedef struct {
	float         p0, p1, p2;            /* song length, rail end, course end (s) */
	u32           bpm_n;                 /* s16 on disk */
	DatBpm*       bpm;
	u8            nlists, nnames;        /* how many of the lists and names the section holds (4 and 4; fewer in an old chart) */
	DatTimingList lists[4];              /* Miss, Unmute, Limit, Mute */
	DatBytes      names[4];              /* u16 length: chart, chart, bgm, shot (the loader skips them) */
	bool          has_t;                 /* the 25 bytes t0..t6 follow */
	float         t0, t1;                /* particle spread; the way's default lookahead (beats) */
	u32           t2, t3;                /* the way's colours ahead / passed (RGBA) */
	u8            t4;                    /* fog on */
	float         t5;                    /* fog density */
	u32           t6;                    /* fog colour */
} DatS0;

typedef struct { u32 time; float value; } DatS1;                    /* the way's lookahead (beats) */
typedef struct { u32 time; float x, y, z; } DatRailPt;              /* section 2: the rail */
typedef struct { DatBytes s; u32 v; } DatStr32;                     /* section 3's string table (empty in every chart) */

/* section 3: a note, the 99-byte record (chart-format.md 4.2, hit-effects.md 1) */
typedef struct {
	u32   time_ms;
	u8    type, flags;                   /* flags != 0: an AD-LIB */
	s16   s[9];                          /* [0] head sprite, [1] effect list, [2]/[3] clip, [5]/[6] sparks, [7] effect kind */
	u8    flag_18;
	float fA, fB, fC;                    /* the arrow vector: fA x polar(fB, fC) */
	u8    flag_25, flag_26;              /* fly-in; the slide's guide line */
	float fD, fE, fF;                    /* appear lead; fly-in start, end (beats) */
	float length;                        /* sustain, beats */
	u32   color, color2, small;
	float g43;
	u32   g47;                           /* type 6: sub-hits */
	float g4b, g4f, g53, g57, g5b;       /* g4b: type 6's spacing (beats) */
	u32   chain;
} DatNote;

/* section 4: a camera key, the 59-byte record (camera.md 2.2) */
typedef struct {
	u32   time_ms;
	u8    place, interp;                 /* placement mode 0..6; 0 cut, 1 poses, 2 parameters */
	float dist, yaw, elev;
	float off[3];
	u8    persp;                         /* 1 perspective, 0 orthographic */
	float e[7];                          /* absolute target e0..2, eye e3..5, roll e6 */
} DatCamKey;

/* section 5: a particle spawner (44 bytes, chart-sections.md 6) */
typedef struct { u32 time, a, mode, res, rgba; float f[5]; u32 d; } DatS5;
/* section 6: a screen effect (12 bytes) */
typedef struct { u32 time, kind, rgba; } DatS6;
/* section 8: a background key (22 bytes) */
typedef struct { u32 time; u32 c[4]; u8 lerp, pulse; } DatS8;

/* section 9: the scene */
typedef struct { u32 time; u8 loop, interp, vis; } DatKeyVis;       /* channel 0, 7 bytes */
typedef struct { u32 time; u8 loop, interp; float v[3]; } DatKeyVec;/* channels 1..3, 18 bytes */
typedef struct { u32 time; u8 loop, interp; u32 rgba; } DatKeyCol;  /* channel 4, 10 bytes */
typedef struct {
	u32        idA, idB;                 /* model name (table A), table B; 0xffffffff none */
	u8         wire, pulse, nofade;      /* b0 b1 b2 */
	float      f[16];                    /* T 0..2, S 3..5, R 6..8 (deg), RGBA 9..12, 13..15 */
	u32        nvis;
	DatKeyVis* vis;
	u32        nvec[3];                  /* translation, scale, rotation */
	DatKeyVec* vec[3];
	u32        ncol;
	DatKeyCol* col;
} DatObject;
typedef struct {
	u32        nA, nB;
	DatBytes*  A;                        /* u8 length: model names */
	DatBytes*  B;
	u32        nobj;
	DatObject* obj;
} DatS9;

/* the extension area after section 9 (chart-sections.md 9.5): u32 rel[] then
 * four count-prefixed blocks */
typedef struct { u32 x; u8 b; } DatX0;                              /* per section-1 record: the avatar tint */
typedef struct { u8 b; u32 c[5]; } DatX1;                           /* per section-8 record: five more colours */
typedef struct { u8 b; u32 x; float y; u8 c, d; } DatX3;            /* per section-1 record: fog */
typedef struct {
	bool     present;                    /* bytes follow section 9 */
	bool     blocks;                     /* they read as rel[] + four blocks (else `raw`) */
	u32      nrel;
	u32      rel[8];
	u32      n0, n1, n2, n3;
	DatX0*   x0;
	DatX1*   x1;
	s16*     x2;                         /* a parent per object (-1 none) */
	DatX3*   x3;
	DatBytes raw;
} DatExtArea;

typedef struct {
	u32        header;                   /* 44 (the arcade's legacy header) or 52 */
	u32        ver_ptr, version;         /* the 52-byte header: 48, and the version (10705 Wai Wai Party) */
	u32        end9;                     /* the header's end-of-section-9 word as read (written recomputed) */
	DatS0      s0;
	u32        n1, n2, nstr, nnotes, n4, n5, n6, n8;
	DatS1*     s1;
	DatRailPt* s2;
	DatStr32*  strs;
	DatNote*   notes;
	DatCamKey* s4;
	DatS5*     s5;
	DatS6*     s6;
	DatBytes   s7;                       /* not solved: kept as it is */
	DatS8*     s8;
	DatS9      s9;
	DatExtArea ext;
	DatBytes   rest[10];                 /* bytes of each section past its records (none known) */
} DatChart;

/* ---- the sidecar (_ext) ------------------------------------------------------- */

typedef struct {
	u8            slot;                  /* 1: the partner lane */
	DatTimingList lists[4];              /* the partner lane's Miss, Unmute, Limit, Mute */
	u32           nstr;
	DatStr32*     strs;
	u32           nnotes;
	DatNote*      notes;
} DatLane;

typedef struct {
	u8       tag;
	bool     parsed;                     /* tag 2 read as a lane, tag 3 as bytes (else `raw`) */
	bool     size_kept;                  /* write `size` as the block's size: every shipped tag 3 states
	                                        4 n + 1 for its 4 + n bytes (the last block, so it reads anyway) */
	u32      size;
	DatLane  lane;                       /* tag 2 */
	u32      n3;                         /* tag 3: a byte per object */
	u8*      b3;
	DatBytes raw;                        /* any other tag, or one that did not read */
	DatBytes rest;                       /* bytes of the block past what was read */
} DatSideBlock;

typedef struct {
	u32           n;
	DatSideBlock* b;
	DatBytes      tail;                  /* bytes after the last block: every shipped sidecar ends with one 0
	                                        (a zero tag, the end of the list) */
} DatSidecar;

/* ---- the visibility bitmap (_clip) ------------------------------------------------ */

typedef struct {
	bool     parsed;                     /* u32 objects, frames + the bytes (else `raw`) */
	u32      objects, frames;
	u8*      bits;                       /* objects x frames: bits[o * frames + f] */
	DatBytes rest, raw;
} DatClip;

/* ---- reading and writing ----------------------------------------------------------- */

/* Read `n` bytes (already gunzipped) into *out.  NULL on success, else a short
 * reason (and *out is empty).  `err` (optional) receives details. */
const char* dat_chart_read(const u8* d, size_t n, DatChart* out, char* err, size_t err_n);
const char* dat_sidecar_read(const u8* d, size_t n, DatSidecar* out);
const char* dat_clip_read(const u8* d, size_t n, DatClip* out);

/* The file's bytes in a new malloc block (not gzipped), *n its size; NULL if out of memory. */
u8* dat_chart_write(const DatChart* c, size_t* n);
u8* dat_sidecar_write(const DatSidecar* s, size_t* n);
u8* dat_clip_write(const DatClip* c, size_t* n);

void dat_chart_free(DatChart* c);
void dat_sidecar_free(DatSidecar* s);
void dat_clip_free(DatClip* c);

/* Where each section starts in a file dat_chart_write makes (offs[10], then the
 * end of section 9 and the end of the file) -- for reports. */
void dat_chart_layout(const DatChart* c, u32 offs[12]);

#endif /* UGCC_DATFILE_H */
