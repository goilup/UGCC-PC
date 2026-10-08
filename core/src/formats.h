/*
 * formats.h -- implements PLAN.md section 8 "formats.h": the C mirror of
 * PLAN.md section 2 (the offline pipeline's binary formats), byte for byte.
 *
 *   2.1  .wch chart          WchHeader (128), WchBpm (8), WchRail (24), WchNote (120)
 *   2.2  .wpcm audio stream  WpcmHeader (32)
 *   2.4  songs.bin manifest  SongsHeader (16), SongRec (64)
 *
 * Every struct is little-endian, 4-byte aligned by construction and packed, so
 * a file is loadable with one read plus pointer fix-up (section 2, design
 * rules).  The layouts are the `struct` format strings printed by
 * `python tools/budget.py --layout`; the _Static_asserts below hold this
 * header to those strings.  tools/wchdump.c compiles this header unchanged on
 * the PC (clang), tools/mk_dummy_wch.py writes with the Python strings, and
 * the two agreeing field for field is the round-trip proof PLAN.md 2.6 asks for.
 *
 * No functions.  Portable: includes porttypes.h, never <3ds.h>.
 */
#ifndef WWP_FORMATS_H
#define WWP_FORMATS_H

#include <stddef.h>
#include "porttypes.h"

/* Four-character magic as the little-endian u32 the device compares */
#define WWP_FOURCC(a, b, c, d) \
	((u32)(u8)(a) | ((u32)(u8)(b) << 8) | ((u32)(u8)(c) << 16) | ((u32)(u8)(d) << 24))

/* ------------------------------------------------------------------------ */
/* 2.1  Chart: <stem>.wch                                                   */
/* ------------------------------------------------------------------------ */

#define WCH_MAGIC          "WCH1"
#define WCH_MAGIC_U32      WWP_FOURCC('W', 'C', 'H', '1')   /* 0x31484357 */
#define WCH_VERSION        1u
#define WCH_SRC_VERSION    10705u     /* chart header word at 0x30 (chart-format.md 2) */
#define WCH_SRC_VERSION_ARCADE 10702u /* UGCC: the GC1EX arcade charts (no 10703 extension blocks) */
#define WCH_STEM_LEN       32

/* WchHeader.flags */
#define WCH_FLAG_RAIL_UNSORTED  (1u << 0)   /* rail time not monotonic; M2-M5 refuse (chart-format.md 3.2) */
#define WCH_FLAG_HAS_DUAL       (1u << 1)   /* dual_count > 0 (slot-1 notes, chart-format.md 4.4) */
#define WCH_FLAG_VARIANT_2      (1u << 2)   /* converted from a _2 (Active controls) chart */

/* fmt <4sIIIIIIIIIIIfffIII32s24s  size 128 */
typedef struct __attribute__((packed)) {
	char magic[4];        /* 0x00 'WCH1' */
	u32  version;         /* 0x04 WCH_VERSION */
	u32  flags;           /* 0x08 WCH_FLAG_* */
	u32  src_version;     /* 0x0c WCH_SRC_VERSION */
	u32  note_count;      /* 0x10 */
	u32  dual_count;      /* 0x14 slot-1 notes */
	u32  rail_count;      /* 0x18 */
	u32  bpm_count;       /* 0x1c */
	u32  off_bpm;         /* 0x20 byte offset from file start */
	u32  off_rail;        /* 0x24 */
	u32  off_notes;       /* 0x28 */
	u32  off_dual;        /* 0x2c */
	float p0_s;           /* 0x30 section-0 f32 */
	float p1_s;           /* 0x34 rail end (s) */
	float p2_s;           /* 0x38 */
	u32  last_note_ms;    /* 0x3c */
	u32  max_chain_ref;   /* 0x40 gcrules.py theoretical max chain (cross-check only) */
	u32  reserved0;       /* 0x44 0 */
	char stem[WCH_STEM_LEN]; /* 0x48 chart stem, NUL-padded */
	u8   reserved[24];    /* 0x68 zero */
} WchHeader;

/* fmt <II  size 8   [chart-format.md 3.0] */
typedef struct __attribute__((packed)) {
	u32 time_ms;
	u32 bpm;              /* integer BPM */
} WchBpm;

/* fmt <Ifffff  size 24   [chart-format.md 3.2: the loader's |p[i+1]-p[i]| pass;
 * file order kept, never re-sorted] */
typedef struct __attribute__((packed)) {
	u32   time_ms;
	float x, y, z;
	float seg_len;        /* |p[i+1]-p[i]|, 0 on the last point */
	float cum_len;        /* running total */
} WchRail;

/* WchNote.type -- marker type id after the flags!=0 -> 1 rewrite
 * (chart-format.md 5.1; legal set {1..10, 15}) */
#define WCH_TYPE_HIT         1
#define WCH_TYPE_SLIDE       2
#define WCH_TYPE_HOLD        3
#define WCH_TYPE_SCRATCH     4
#define WCH_TYPE_BEAT        5
#define WCH_TYPE_6           6    /* multi-hit, UNKNOWN rule (game-rules.md 3.9); not supported */
#define WCH_TYPE_7           7    /* legal, unused (press handler) */
#define WCH_TYPE_8           8    /* legal, unused (press handler) */
#define WCH_TYPE_CRITICAL    9
#define WCH_TYPE_SLIDE_HOLD  10
#define WCH_TYPE_DUAL_HOLD   15
#define WCH_TYPE_ADLIB       16   /* scoring pseudo-type: type 1 with flags != 0 (game-rules.md 3.8) */
#define WCH_TYPE_COUNT       17   /* size of the per-type tables of game-rules.md 4.1 */

/* WchNote.flags (file +0x05, chart-format.md 4.2) */
#define WCH_NFLAG_BIT0       (1u << 0)   /* 15 notes in sw_mukan_*, meaning UNKNOWN */
#define WCH_NFLAG_ADLIB      (1u << 1)   /* AD-LIB; any non-zero flags byte forces type 1 */

/* WchNote.cls -- input class bits (chart-format.md 5.1):
 * 0 press {1,6,7,8,9}, 1 direction {2,10}, 2 sustained {3,4,5,10,15}, 3 = direction+sustained (10) */
#define WCH_CLS_PRESS        0u
#define WCH_CLS_DIRECTION    (1u << 0)
#define WCH_CLS_SUSTAINED    (1u << 1)

/* WchNote.dual */
#define WCH_DUAL_NONE        0xffffu

/* fmt <IIBBBB9hBB7f3IfI5fIHH3f  size 120 */
typedef struct __attribute__((packed)) {
	u32 time_ms;          /* 0x00 file +0x00 */
	u32 end_ms;           /* 0x04 derived: t + length_beats*60000/bpm(t), the tempo where it starts (src_chart.c end_ms); 0 if not sustained */
	u8  type;             /* 0x08 file +0x04 AFTER the flags!=0 -> 1 rewrite  [chart-format.md 4.1 rewrite 1] */
	u8  flags;            /* 0x09 file +0x05 */
	u8  cls;              /* 0x0a derived WCH_CLS_* */
	u8  flag_18;          /* 0x0b file +0x18 */
	s16 gfx;              /* 0x0c s16_0: graphic id (file +0x06) */
	s16 s16_1;            /* 0x0e file +0x08 */
	s16 s16_2;            /* 0x10 file +0x0a */
	s16 s16_3;            /* 0x12 file +0x0c */
	s16 s16_4;            /* 0x14 file +0x0e */
	s16 s16_5;            /* 0x16 file +0x10 */
	s16 s16_6;            /* 0x18 file +0x12 */
	s16 kind;             /* 0x1a s16_7: kind (file +0x14) */
	s16 s16_8;            /* 0x1c file +0x16 (always -1) */
	u8  flag_25;          /* 0x1e file +0x25 */
	u8  flag_26;          /* 0x1f file +0x26 */
	float fA;             /* 0x20 file +0x19 AFTER the type 2/10 <=0 -> 1.0 rewrite  [chart-format.md 4.1 rewrite 2] */
	float fB_deg;         /* 0x24 file +0x1d: slide arrow direction (sign/zero convention UNKNOWN, chart-format.md 6.4) */
	float fC_deg;         /* 0x28 file +0x21 */
	float fD;             /* 0x2c file +0x27 */
	float fE;             /* 0x30 file +0x2b */
	float fF;             /* 0x34 file +0x2f */
	float length_beats;   /* 0x38 file +0x33  [chart-format.md 6.2] */
	u32 color;            /* 0x3c file +0x37 RGBA */
	u32 color2;           /* 0x40 file +0x3b */
	u32 small;            /* 0x44 file +0x3f */
	float g43;            /* 0x48 file +0x43 */
	u32   g47;            /* 0x4c file +0x47 */
	float g4b;            /* 0x50 file +0x4b */
	float g4f;            /* 0x54 file +0x4f */
	float g53;            /* 0x58 file +0x53 */
	float g57;            /* 0x5c file +0x57 */
	float g5b;            /* 0x60 file +0x5b */
	u32 chain;            /* 0x64 file +0x5f */
	u16 dual;             /* 0x68 index into the dual table (WCH_DUAL_NONE); in a dual record: index of the main note */
	u16 rail_seg;         /* 0x6a derived: rail segment i with rail[i].time_ms <= t < rail[i+1].time_ms */
	float rail_x;         /* 0x6c derived: rail(t) by linear interpolation (chart-format.md 6.3 -- an inference) */
	float rail_y;         /* 0x70 */
	float rail_z;         /* 0x74 */
} WchNote;

/* ------------------------------------------------------------------------ */
/* 2.2  Audio stream: <bgm>.wpcm and se/<name>.wpcm                          */
/* ------------------------------------------------------------------------ */

#define WPCM_MAGIC          "WPCM"
#define WPCM_MAGIC_U32      WWP_FOURCC('W', 'P', 'C', 'M')   /* 0x4d435057 */
#define WPCM_RATE           48000u
#define WPCM_BITS           16u
#define WPCM_DATA_OFF       32u
#define WPCM_PRESKIP        120u     /* audio.md 1.2: frame 0 = the game's BGM position 0 */

/* fmt <4sIHHIIIII  size 32 */
typedef struct __attribute__((packed)) {
	char magic[4];        /* 0x00 'WPCM' */
	u32  rate;            /* 0x04 48000 */
	u16  channels;        /* 0x08 1 or 2 */
	u16  bits;            /* 0x0a 16 */
	u32  frames;          /* 0x0c PCM frames after the pre-skip drop (Lemon 5,032,200 = audio.md 2.1) */
	u32  data_off;        /* 0x10 32 */
	u32  preskip_dropped; /* 0x14 120 */
	u32  src_packets;     /* 0x18 NX-Opus records */
	u32  reserved;        /* 0x1c 0 */
	/* 0x20 ... s16le interleaved */
} WpcmHeader;

/* ------------------------------------------------------------------------ */
/* 2.4  Song manifest: sdmc:/wwp/songs.bin                                   */
/* ------------------------------------------------------------------------ */

#define WSNG_MAGIC          "WSNG"
#define WSNG_MAGIC_U32      WWP_FOURCC('W', 'S', 'N', 'G')   /* 0x474e5357 */

/* Difficulty index into lv_std[] / off_chart[] (Standard E/N/H/M) and into
 * the per-difficulty tables of game-rules.md 3.2 / 4.4 */
#define WWP_DIFF_EASY       0
#define WWP_DIFF_NORMAL     1
#define WWP_DIFF_HARD       2
#define WWP_DIFF_MASTER     3
#define WWP_DIFF_COUNT      4

/* fmt <4sIII  size 16 */
typedef struct __attribute__((packed)) {
	char magic[4];        /* 0x00 'WSNG' */
	u32  count;           /* 0x04 */
	u32  off_records;     /* 0x08 byte offset of SongRec[count] */
	u32  off_strings;     /* 0x0c byte offset of the NUL-terminated UTF-8 string pool */
} SongsHeader;

/* fmt <IHBB4B4B11II  size 64; string fields are offsets into the pool
 * (relative to off_strings), "" = none */
typedef struct __attribute__((packed)) {
	u32 id;               /* 0x00 stage_param id                [assets.md 1.1] */
	u16 genre;            /* 0x04 */
	u8  se_set;           /* 0x06 stage_param u8[3][1]          [audio.md 5.1: StageParam+0xe8] */
	u8  kind;             /* 0x07 u8[3][2] (0 song)             [assets.md 1.1] */
	u8  lv_std[WWP_DIFF_COUNT]; /* 0x08 Standard E/N/H/M */
	u8  lv_act[WWP_DIFF_COUNT]; /* 0x0c Active (informational only) */
	u32 off_title_jp;     /* 0x10 */
	u32 off_title_en;     /* 0x14 */
	u32 off_artist;       /* 0x18 */
	u32 off_bpm_str;      /* 0x1c */
	u32 off_duration;     /* 0x20 */
	u32 off_audio;        /* 0x24 sdmc path of the .wpcm */
	u32 off_jacket;       /* 0x28 sdmc path of the jacket .t3x */
	u32 off_chart[WWP_DIFF_COUNT]; /* 0x2c sdmc paths of the .wch per difficulty ("" = none) */
	u32 off_sort;         /* 0x3c the SELECT search key (2026-09-23): the title's romaji
	                       *      readings joined by '|' -- the JP reading romanized, the
	                       *      English title's romaji, and the half-width-katakana JP
	                       *      reading ("" = none; the search then uses the titles) */
} SongRec;

/* ------------------------------------------------------------------------ */
/* Layout proofs (PLAN.md section 8: sizeof 128, 8, 24, 120, 32, 16, 64 and  */
/* the offsets of end_ms, cls, fA, chain, dual, rail_x; the rest from        */
/* `budget.py --layout`)                                                     */
/* ------------------------------------------------------------------------ */

WWP_STATIC_ASSERT(sizeof(WchHeader)   == 128, "WchHeader must be 128 bytes");
WWP_STATIC_ASSERT(sizeof(WchBpm)      == 8,   "WchBpm must be 8 bytes");
WWP_STATIC_ASSERT(sizeof(WchRail)     == 24,  "WchRail must be 24 bytes");
WWP_STATIC_ASSERT(sizeof(WchNote)     == 120, "WchNote must be 120 bytes");
WWP_STATIC_ASSERT(sizeof(WpcmHeader)  == 32,  "WpcmHeader must be 32 bytes");
WWP_STATIC_ASSERT(sizeof(SongsHeader) == 16,  "SongsHeader must be 16 bytes");
WWP_STATIC_ASSERT(sizeof(SongRec)     == 64,  "SongRec must be 64 bytes");

WWP_STATIC_ASSERT(offsetof(WchHeader, version)       == 0x04, "WchHeader.version");
WWP_STATIC_ASSERT(offsetof(WchHeader, flags)         == 0x08, "WchHeader.flags");
WWP_STATIC_ASSERT(offsetof(WchHeader, src_version)   == 0x0c, "WchHeader.src_version");
WWP_STATIC_ASSERT(offsetof(WchHeader, note_count)    == 0x10, "WchHeader.note_count");
WWP_STATIC_ASSERT(offsetof(WchHeader, dual_count)    == 0x14, "WchHeader.dual_count");
WWP_STATIC_ASSERT(offsetof(WchHeader, rail_count)    == 0x18, "WchHeader.rail_count");
WWP_STATIC_ASSERT(offsetof(WchHeader, bpm_count)     == 0x1c, "WchHeader.bpm_count");
WWP_STATIC_ASSERT(offsetof(WchHeader, off_bpm)       == 0x20, "WchHeader.off_bpm");
WWP_STATIC_ASSERT(offsetof(WchHeader, off_rail)      == 0x24, "WchHeader.off_rail");
WWP_STATIC_ASSERT(offsetof(WchHeader, off_notes)     == 0x28, "WchHeader.off_notes");
WWP_STATIC_ASSERT(offsetof(WchHeader, off_dual)      == 0x2c, "WchHeader.off_dual");
WWP_STATIC_ASSERT(offsetof(WchHeader, p0_s)          == 0x30, "WchHeader.p0_s");
WWP_STATIC_ASSERT(offsetof(WchHeader, p1_s)          == 0x34, "WchHeader.p1_s");
WWP_STATIC_ASSERT(offsetof(WchHeader, p2_s)          == 0x38, "WchHeader.p2_s");
WWP_STATIC_ASSERT(offsetof(WchHeader, last_note_ms)  == 0x3c, "WchHeader.last_note_ms");
WWP_STATIC_ASSERT(offsetof(WchHeader, max_chain_ref) == 0x40, "WchHeader.max_chain_ref");
WWP_STATIC_ASSERT(offsetof(WchHeader, reserved0)     == 0x44, "WchHeader.reserved0");
WWP_STATIC_ASSERT(offsetof(WchHeader, stem)          == 0x48, "WchHeader.stem");
WWP_STATIC_ASSERT(offsetof(WchHeader, reserved)      == 0x68, "WchHeader.reserved");

WWP_STATIC_ASSERT(offsetof(WchBpm, bpm)              == 0x04, "WchBpm.bpm");
WWP_STATIC_ASSERT(offsetof(WchRail, x)               == 0x04, "WchRail.x");
WWP_STATIC_ASSERT(offsetof(WchRail, seg_len)         == 0x10, "WchRail.seg_len");
WWP_STATIC_ASSERT(offsetof(WchRail, cum_len)         == 0x14, "WchRail.cum_len");

WWP_STATIC_ASSERT(offsetof(WchNote, end_ms)          == 0x04, "WchNote.end_ms");
WWP_STATIC_ASSERT(offsetof(WchNote, type)            == 0x08, "WchNote.type");
WWP_STATIC_ASSERT(offsetof(WchNote, flags)           == 0x09, "WchNote.flags");
WWP_STATIC_ASSERT(offsetof(WchNote, cls)             == 0x0a, "WchNote.cls");
WWP_STATIC_ASSERT(offsetof(WchNote, flag_18)         == 0x0b, "WchNote.flag_18");
WWP_STATIC_ASSERT(offsetof(WchNote, gfx)             == 0x0c, "WchNote.gfx (s16_0)");
WWP_STATIC_ASSERT(offsetof(WchNote, kind)            == 0x1a, "WchNote.kind (s16_7)");
WWP_STATIC_ASSERT(offsetof(WchNote, s16_8)           == 0x1c, "WchNote.s16_8");
WWP_STATIC_ASSERT(offsetof(WchNote, flag_25)         == 0x1e, "WchNote.flag_25");
WWP_STATIC_ASSERT(offsetof(WchNote, flag_26)         == 0x1f, "WchNote.flag_26");
WWP_STATIC_ASSERT(offsetof(WchNote, fA)              == 0x20, "WchNote.fA");
WWP_STATIC_ASSERT(offsetof(WchNote, fB_deg)          == 0x24, "WchNote.fB_deg");
WWP_STATIC_ASSERT(offsetof(WchNote, fC_deg)          == 0x28, "WchNote.fC_deg");
WWP_STATIC_ASSERT(offsetof(WchNote, fD)              == 0x2c, "WchNote.fD");
WWP_STATIC_ASSERT(offsetof(WchNote, fE)              == 0x30, "WchNote.fE");
WWP_STATIC_ASSERT(offsetof(WchNote, fF)              == 0x34, "WchNote.fF");
WWP_STATIC_ASSERT(offsetof(WchNote, length_beats)    == 0x38, "WchNote.length_beats");
WWP_STATIC_ASSERT(offsetof(WchNote, color)           == 0x3c, "WchNote.color");
WWP_STATIC_ASSERT(offsetof(WchNote, color2)          == 0x40, "WchNote.color2");
WWP_STATIC_ASSERT(offsetof(WchNote, small)           == 0x44, "WchNote.small");
WWP_STATIC_ASSERT(offsetof(WchNote, g43)             == 0x48, "WchNote.g43");
WWP_STATIC_ASSERT(offsetof(WchNote, g47)             == 0x4c, "WchNote.g47");
WWP_STATIC_ASSERT(offsetof(WchNote, g4b)             == 0x50, "WchNote.g4b");
WWP_STATIC_ASSERT(offsetof(WchNote, g4f)             == 0x54, "WchNote.g4f");
WWP_STATIC_ASSERT(offsetof(WchNote, g53)             == 0x58, "WchNote.g53");
WWP_STATIC_ASSERT(offsetof(WchNote, g57)             == 0x5c, "WchNote.g57");
WWP_STATIC_ASSERT(offsetof(WchNote, g5b)             == 0x60, "WchNote.g5b");
WWP_STATIC_ASSERT(offsetof(WchNote, chain)           == 0x64, "WchNote.chain");
WWP_STATIC_ASSERT(offsetof(WchNote, dual)            == 0x68, "WchNote.dual");
WWP_STATIC_ASSERT(offsetof(WchNote, rail_seg)        == 0x6a, "WchNote.rail_seg");
WWP_STATIC_ASSERT(offsetof(WchNote, rail_x)          == 0x6c, "WchNote.rail_x");
WWP_STATIC_ASSERT(offsetof(WchNote, rail_y)          == 0x70, "WchNote.rail_y");
WWP_STATIC_ASSERT(offsetof(WchNote, rail_z)          == 0x74, "WchNote.rail_z");

WWP_STATIC_ASSERT(offsetof(WpcmHeader, rate)            == 0x04, "WpcmHeader.rate");
WWP_STATIC_ASSERT(offsetof(WpcmHeader, channels)        == 0x08, "WpcmHeader.channels");
WWP_STATIC_ASSERT(offsetof(WpcmHeader, bits)            == 0x0a, "WpcmHeader.bits");
WWP_STATIC_ASSERT(offsetof(WpcmHeader, frames)          == 0x0c, "WpcmHeader.frames");
WWP_STATIC_ASSERT(offsetof(WpcmHeader, data_off)        == 0x10, "WpcmHeader.data_off");
WWP_STATIC_ASSERT(offsetof(WpcmHeader, preskip_dropped) == 0x14, "WpcmHeader.preskip_dropped");
WWP_STATIC_ASSERT(offsetof(WpcmHeader, src_packets)     == 0x18, "WpcmHeader.src_packets");
WWP_STATIC_ASSERT(offsetof(WpcmHeader, reserved)        == 0x1c, "WpcmHeader.reserved");

WWP_STATIC_ASSERT(offsetof(SongsHeader, count)       == 0x04, "SongsHeader.count");
WWP_STATIC_ASSERT(offsetof(SongsHeader, off_records) == 0x08, "SongsHeader.off_records");
WWP_STATIC_ASSERT(offsetof(SongsHeader, off_strings) == 0x0c, "SongsHeader.off_strings");

WWP_STATIC_ASSERT(offsetof(SongRec, genre)        == 0x04, "SongRec.genre");
WWP_STATIC_ASSERT(offsetof(SongRec, se_set)       == 0x06, "SongRec.se_set");
WWP_STATIC_ASSERT(offsetof(SongRec, kind)         == 0x07, "SongRec.kind");
WWP_STATIC_ASSERT(offsetof(SongRec, lv_std)       == 0x08, "SongRec.lv_std");
WWP_STATIC_ASSERT(offsetof(SongRec, lv_act)       == 0x0c, "SongRec.lv_act");
WWP_STATIC_ASSERT(offsetof(SongRec, off_title_jp) == 0x10, "SongRec.off_title_jp");
WWP_STATIC_ASSERT(offsetof(SongRec, off_title_en) == 0x14, "SongRec.off_title_en");
WWP_STATIC_ASSERT(offsetof(SongRec, off_artist)   == 0x18, "SongRec.off_artist");
WWP_STATIC_ASSERT(offsetof(SongRec, off_bpm_str)  == 0x1c, "SongRec.off_bpm_str");
WWP_STATIC_ASSERT(offsetof(SongRec, off_duration) == 0x20, "SongRec.off_duration");
WWP_STATIC_ASSERT(offsetof(SongRec, off_audio)    == 0x24, "SongRec.off_audio");
WWP_STATIC_ASSERT(offsetof(SongRec, off_jacket)   == 0x28, "SongRec.off_jacket");
WWP_STATIC_ASSERT(offsetof(SongRec, off_chart)    == 0x2c, "SongRec.off_chart");
WWP_STATIC_ASSERT(offsetof(SongRec, off_sort)     == 0x3c, "SongRec.off_sort");

/* Worst case in the base tree (PLAN.md 2.1): 888 notes, 3,321 rail points ->
 * .wch <= 186,392 B.  A loader may size a static bound from these. */
#define WCH_MAX_NOTES_BASE   888u
#define WCH_MAX_RAIL_BASE    3321u
#define WCH_MAX_BYTES_BASE   186392u

#endif /* WWP_FORMATS_H */
