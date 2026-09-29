/*
 * score.h -- implements PLAN.md section 8 "score.h / score.c" (M3):
 * ScoreInformation as game-rules.md 4 (weights sum, unit, base, the two chain
 * counters, gauge, flags, counts, theoretical max chain) fed by JudgeEvents,
 * and ScoreResult = the per-play record of game-rules.md 4.5.
 *
 * Pure: no I/O, no rendering, no allocation after score_init; unit-testable
 * on the PC against tools/gcrules.py with the same .wch (the theoretical max
 * chain must equal WchHeader.max_chain_ref, PLAN.md 5 M3 acceptance 1).
 * Portable (porttypes.h).
 */
#ifndef WWP_SCORE_H
#define WWP_SCORE_H

#include <stdbool.h>
#include "porttypes.h"
#include "formats.h"
#include "judge.h"

struct Chart;

/* ---- code constants of game-rules.md 4 (named after the .rodata address) -- */
#define SCORE_BASE_POOL      850000.0f   /* 0x4f74b0, all four difficulties (4.1) */
#define SCORE_CHAIN_POOL     100000.0f   /* 0x4f7860 (4.3) */
#define SCORE_CLEAR_BONUS     50000.0f   /* 0x4f7d20 (4.5) */
#define SCORE_PERFECT       1000000.0f   /* 0x4f6cb4: PERFECT = total == 1000000.0f (4.5) */
#define SCORE_CLEAR_GAUGE        70.0f   /* 0x4f6a18, func_40610: CLEAR = gauge >= 70 (4.4) */
#define SCORE_GAUGE_ZONE_HI      70.0f   /* zone 0 at >= 70 */
#define SCORE_GAUGE_ZONE_MID     50.0f   /* zone 1 at >= 50, zone 2 below (0x4f6c00) */
#define SCORE_GAUGE_MAX         100.0f   /* param+0x68: UNKNOWN, presumed 100 (game-rules.md 4.4, 6) */
#define SCORE_GAUGE_LIFE_MULT   100.0f   /* param+0x74: UNKNOWN, presumed 100 (challenge-mode life; free play) */
#define SCORE_TICK_MS           100.0f   /* 0x4f6c94 */
#define SCORE_HUD_CAP           999999   /* the HUD's display cap (0x713a0); the record keeps the true total */
#define SCORE_CHAIN_TIER1           9    /* +2 per mark when chain > 9  (4.3) */
#define SCORE_CHAIN_TIER2          99    /* +4 per mark when chain > 99 */

/* Per-type tables indexed by the scoring type (WCH_TYPE_*, 16 = AD-LIB),
 * defined in score.c, declared here for the PC tests:
 *   SCORE_WEIGHT   .rodata 0x4f8ad0  [0,1,2,.5,1,1,1,0,0,2,1,1,2,2,2,1,.5]
 *   SCORE_TICK     .rodata 0x4f8b58  [0,0,0,.1,.2,.2,0,0,0,0,.2,.2,0,.2,0,.2,0]
 *   SCORE_INCR     .rodata 0x4f899c  [0,1,1,1,1,1,1,0,0,2,1,1,1,1,1,2,1]
 *   SCORE_TICK_INCR .rodata 0x4f8958 [0,0,0,1,1,1,0,0,0,0,1,1,0,1,0,2,0]
 *   SCORE_MULT     .rodata 0x4f7be0  [MISS 0, GOOD .5, COOL .75, GREAT 1]
 *   SCORE_GAUGE_START .rodata 0x4f7190 [30, 20, 10, 10] -- read with index config+0x4370,
 *                  which is 0 when the object is built, so every play starts at 30 (8.8)
 *   SCORE_GAUGE_TABLE .rodata 0x4f89e0 [difficulty][zone][MISS,GOOD,COOL,GREAT,tick] */
extern const float SCORE_WEIGHT[WCH_TYPE_COUNT];
extern const float SCORE_TICK[WCH_TYPE_COUNT];
extern const u8    SCORE_INCR[WCH_TYPE_COUNT];
extern const u8    SCORE_TICK_INCR[WCH_TYPE_COUNT];
extern const float SCORE_MULT[JUDGE_RESULT_COUNT];
extern const float SCORE_GAUGE_START[WWP_DIFF_COUNT];
extern const float SCORE_GAUGE_TABLE[WWP_DIFF_COUNT][3][5];

/* Rank letters: thresholds are CODE (func_40380 / func_40400), the letters
 * INFERRED from the eight ScoreRate_e..sss icons (game-rules.md 4.5) */
typedef enum {
	RANK_SSS = 0,   /* >= 990,000 */
	RANK_SS  = 1,   /* >= 950,000 */
	RANK_S   = 2,   /* >= 900,000 */
	RANK_A   = 3,   /* >= 800,000 */
	RANK_B   = 4,   /* >= 700,000 */
	RANK_C   = 5,   /* >= 500,000 */
	RANK_D   = 6,   /* >= 300,000 */
	RANK_E   = 7    /* else */
} ScoreRank;

/* Medal written to the save (func_de740, 4.5) */
typedef enum {
	MEDAL_PLAYED     = 1,   /* played / failed */
	MEDAL_CLEAR      = 2,
	MEDAL_NO_MISS    = 3,
	MEDAL_FULL_CHAIN = 4,
	MEDAL_PERFECT    = 5
} ScoreMedal;

/* The live object S (offsets are the Switch's ScoreInformation fields) */
typedef struct ScoreInformation {
	u8    difficulty;          /* WWP_DIFF_*: the gauge table row (not the start: 8.8) */
	float weight_sum;          /* S+0x128: sum of weight[type] (+ tick[type] * ticks) over every mark (4.1) */
	float unit;                /* S+0x190: 850000 / weight_sum -- points per weight unit */
	float base;                /* S+0x34: sum of unit * weight * mult + ticks, capped at 850,000 (4.2) */
	u32   chain_shown;         /* S+0x48: the displayed chain (effect 4 would double its gain; none here) */
	u32   chain_true;          /* S+0x5c: the true chain */
	u32   max_chain_shown;     /* S+0x58 */
	u32   max_chain_true;      /* S+0x60: what the save records as MAX CHAIN */
	u32   theo_max_chain_shown;/* S+0x2c: all-GREAT simulation at init (4.3) */
	u32   theo_max_chain_true; /* S+0x30 */
	float gauge;               /* S+0x6c: %, starts at SCORE_GAUGE_START[0] = 30 on every difficulty (8.8) */
	float gauge_scale;         /* S+0x84: 100 / (note_count_f - adlibs) */
	float note_count_f;        /* S+0x7c: 1 per mark + 0.1 per tick */
	bool  no_miss;             /* S+0x88: cleared by any non-ad-lib MISS */
	bool  full_chain;          /* S+0x8a: cleared by a missed ad-lib, or at song end if 0 ad-libs were judged */
	u32   counts[JUDGE_RESULT_COUNT]; /* S+0xa0: [MISS], [GOOD], [COOL], [GREAT] (ad-lib MISS not counted) */
	u32   adlib_total;         /* S+0x94 */
	u32   adlib_hit;           /* S+0x98 */
	u32   ticks_total;         /* sum over sustained marks of int((end - int(t + 0.25*(t - start))) / 100) */
	u32   ticks_credited;      /* TICK events applied */
	u32   marks_judged;        /* events of kind JUDGE + MISS applied (non-ad-lib MISS included) */
	bool  finalized;
} ScoreInformation;

/* The per-play result record R (game-rules.md 4.5, 140-byte record fields) */
typedef struct {
	float total;               /* base + chain_score + clear_bonus (<= 1,000,000) */
	float base;                /* R+0x80 = S+0x40 */
	float chain_score;         /* R+0x84: min(100000 * max_chain_true / theo_max_chain_true, 100000) (4.3, best chain not final) */
	float clear_bonus;         /* R+0x88: 50,000 iff cleared */
	bool  cleared;             /* R+0x18: gauge >= 70 at the end */
	bool  no_miss;             /* R+0x19 */
	bool  full_chain;          /* R+0x1a = S+0x8a && S+0x88 */
	bool  perfect;             /* R+0x1b: total == 1000000.0f */
	u32   counts[JUDGE_RESULT_COUNT]; /* R+0x28..0x34: [MISS], [GOOD], [COOL], [GREAT] */
	u32   max_chain;           /* R+0x38 = S+0x60 */
	u32   max_chain_pct;       /* R+0x3c = 100 * S+0x60 / S+0x30 */
	u32   theo_max_chain;      /* S+0x30, shown next to max_chain and WchHeader.max_chain_ref */
	u32   adlib_hit;           /* R+0x40 = S+0x98 */
	u32   adlib_total;         /* S+0x94 */
	u32   adlib_pct;           /* R+0x44 = 100 * S+0x98 / S+0x90 (0 when no ad-libs) */
	u8    rank_idx;            /* R+0x48 = func_40380(total): 0 S, 1 A, 2 B, 3 C, 4 D, 5 E */
	u8    rank_ss;             /* R+0x4c = func_40400(total): 1 SS, 2 SSS, 0 neither */
	u8    rank;                /* ScoreRank letter from the two above (INFERRED assignment) */
	u8    medal;               /* ScoreMedal 1..5 */
	float gauge;               /* final gauge % */
	u32   score_saved;         /* (u32) total: what func_de740 saves */
} ScoreResult;

/* Bind `chart`, sum weights and ticks (4.1: ticks = max(0, int((end -
 * int(t + 0.25*(t - start))) / 100)) with start = t - 120 (- 34 for slides)),
 * set unit = 850000 / sum, run the theoretical-max-chain simulation (4.3,
 * the same event order as gcrules.py: marks sorted by end time, ticks
 * credited as time advances), set gauge = SCORE_GAUGE_START[0] (30, 8.8)
 * and gauge_scale, zero the counters.  Returns false if the chart has a type
 * the tables cannot score (type 6 -- UNKNOWN, PLAN.md 4.2). */
bool score_init(const struct Chart* chart, u8 difficulty);

/* Step 6 of PLAN.md 1.2, one event (game-rules.md 4.2-4.4):
 *   KIND_JUDGE: base += unit * weight[type] * mult[result] (capped 850,000);
 *     non-MISS: both chains += incr[type] << tier (tier 0/1/2 at > 9 / > 99),
 *     maxima updated; gauge += table[diff][zone][result] * gauge_scale;
 *     counts[result]++.  An ad-lib hit also adlib_hit++.
 *   KIND_MISS: non-ad-lib -> chains = 0, no_miss = false, counts[MISS]++,
 *     gauge damage; ad-lib -> full_chain = false only (3.8).
 *   KIND_TICK: base += unit * tick[type]; chains += tick_incr[type] (no tier);
 *     gauge += table[diff][zone][4] * gauge_scale; ticks_credited++.
 *   The event's `adlib` byte decides ad-lib handling; `note` selects the type. */
void score_apply(const JudgeEvent* ev);

/* Close the play (game-rules.md 4.5): full_chain &= no_miss (and cleared if
 * the chart judged 0 ad-libs), cleared = gauge >= 70, chain_score, clear
 * bonus, total, PERFECT (float ==), rank from the thresholds, medal, counts,
 * percentages.  Idempotent. */
void score_finalize(ScoreResult* out);

/* The live object (render's gauge/chain, line 12 of the debug page). */
const ScoreInformation* score_info(void);

/* --- pure helpers, exposed for the PC tests --- */

/* func_40380: 0 S (>= 900k), 1 A (800k), 2 B (700k), 3 C (500k), 4 D (300k), 5 E */
u8 score_rank_idx(float total);
/* func_40400: 2 SSS (>= 990k), 1 SS (>= 950k), else 0 */
u8 score_rank_ss(float total);
/* the ScoreRank letter for a total */
ScoreRank score_rank(float total);
/* "SSS" ... "E" */
const char* score_rank_name(ScoreRank r);
/* The number of 100 ms ticks of a sustained mark (4.1) from its time, window
 * start and end: max(0, (end - (s32)(t + 0.25f * (t - start))) / 100). */
u32 score_ticks_for(s32 t_ms, s32 window_start_ms, s32 end_ms);

/* UGCC: the all-GREAT theoretical max chain score_init computes (4.3), for
 * the native chart readers' WchHeader.max_chain_ref.  Pure. */
u32 score_theo_max_chain(const struct Chart* chart);

#endif /* WWP_SCORE_H */
