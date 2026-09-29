/*
 * score.c -- implements PLAN.md section 8 "score.h / score.c" (M3):
 * ScoreInformation as game-rules.md 4, fed by JudgeEvents.
 *
 *   4.1  weights and the 850,000 pool   score_init(): weight_sum over every
 *        mark (+ tick[type] per 100 ms tick of a sustained mark, ticks =
 *        max(0, int((end - int(t + 0.25*(t - start))) / 100))), unit =
 *        850000 / weight_sum
 *   4.2  per-mark points               score_apply(): unit * weight * mult
 *        [0, .5, .75, 1], ticks at full value, base capped at 850,000
 *   4.3  CHAIN                         incr[type] << tier (tier 1 at > 9, 2 at
 *        > 99), CRITICAL / DUAL HOLD doubled by the table, ticks with no tier,
 *        MISS resets both counters (an ad-lib MISS does not, 3.8); the
 *        theoretical maximum by the all-GREAT simulation in the SAME event
 *        order as tools/gcrules.py (marks sorted by (end time, index); a
 *        sustained mark's ticks credited at its end before its own increment)
 *   4.4  GROOVE gauge                  start 30 on EVERY difficulty (the table
 *        .rodata 0x4f7190 is indexed by config+0x4370, which is 0 when the
 *        ScoreInformation is built -- game-rules.md 8.8), the 4x3x5 table
 *        (.rodata 0x4f89e0, indexed by the real difficulty) x 100/(notes -
 *        ad-libs), clamp 0..100 (max UNKNOWN, presumed 100), CLEAR = gauge >= 70
 *   8.6  DUAL SLIDE                    the slot-1 partner is a mark of lane 1:
 *        weight 2.0, chain +1, one more note in the gauge scale, and its own
 *        JUDGE event (reported on the main note) -- func_3dfb0 sums every
 *        lane (0x3e14c..0x3e43c) and the game's own theoretical max chain
 *        on Lemon MASTER is 1199 = the main-lane 1187 + 3 partners x 4
 *   4.5  the record                    score_finalize(): total = base + chain
 *        score + clear bonus, PERFECT == 1000000.0f, NO MISS / FULL CHAIN,
 *        medal 1..5, rank thresholds (letters INFERRED)
 *
 * Pure: no I/O, no rendering; the one temporary allocation (the sort of the
 * simulation) happens in score_init (LOAD) and is freed before it returns.
 * Portable (porttypes.h, chart.h): compiled on the PC by tools/pctest.c and
 * checked against `python tools/gcrules.py chart <stem>` (max chain 714 for
 * sw_lemon_normal_1) and WchHeader.max_chain_ref.
 *
 * One deliberate numeric choice: the game accumulates base in float32
 * (S+0x34) and the record's base (S+0x40) is derived from it in a way the
 * spec did not read; here base accumulates in double and is presented as
 * float, so an all-GREAT play sums to exactly 850000.0f and the PERFECT test
 * `total == 1000000.0f` (4.5) is decided by the rules, not by rounding order.
 */
#include <stdlib.h>
#include <string.h>

#include "score.h"
#include "chart.h"
#include "config.h"      /* the retail CFG_* constants of the tick-count formula */

/* ------------------------------------------------------------------------ */
/* The tables (game-rules.md 4.1-4.4; index = scoring type, 16 = AD-LIB)    */
/* ------------------------------------------------------------------------ */

/* .rodata 0x4f8ad0: HIT 1, SLIDE 2, HOLD .5, SCRATCH 1, BEAT 1, type6 1, CRITICAL 2,
 * SLIDE HOLD 1, DUAL HOLD 1, AD-LIB .5 */
const float SCORE_WEIGHT[WCH_TYPE_COUNT] =
	{ 0.0f, 1.0f, 2.0f, 0.5f, 1.0f, 1.0f, 1.0f, 0.0f, 0.0f, 2.0f, 1.0f, 1.0f, 2.0f, 2.0f, 2.0f, 1.0f, 0.5f };
/* .rodata 0x4f8b58: per 100 ms tick HOLD .1, SCRATCH/BEAT/SLIDE HOLD/DUAL HOLD .2 */
const float SCORE_TICK[WCH_TYPE_COUNT] =
	{ 0.0f, 0.0f, 0.0f, 0.1f, 0.2f, 0.2f, 0.0f, 0.0f, 0.0f, 0.0f, 0.2f, 0.2f, 0.0f, 0.2f, 0.0f, 0.2f, 0.0f };
/* .rodata 0x4f899c: chain increment per mark (CRITICAL 2, DUAL HOLD 2) */
const u8 SCORE_INCR[WCH_TYPE_COUNT] =
	{ 0, 1, 1, 1, 1, 1, 1, 0, 0, 2, 1, 1, 1, 1, 1, 2, 1 };
/* .rodata 0x4f8958: chain increment per tick, no tier shift */
const u8 SCORE_TICK_INCR[WCH_TYPE_COUNT] =
	{ 0, 0, 0, 1, 1, 1, 0, 0, 0, 0, 1, 1, 0, 1, 0, 2, 0 };
/* .rodata 0x4f7be0: MISS, GOOD, COOL, GREAT */
const float SCORE_MULT[JUDGE_RESULT_COUNT] = { 0.0f, 0.5f, 0.75f, 1.0f };
/* .rodata 0x4f7190: SIMPLE, NORMAL, HARD, MASTER -- but read with index
 * config+0x4370 (0x3d638..0x3d650), a slot the per-player update loops set to
 * the player's difficulty around each call and restore afterwards
 * (0x5bbd4/0x5be38, 0x59f5c, 0x5df88; constructor value 0 at 0xf828), and the
 * ScoreInformation init runs outside those loops: every play starts at
 * entry 0 = 30.  Measured on the PC port: HARD and MASTER both start at
 * 30.000 with cfg+0x4370 == 0 while cfg+0x7b8 == 2 / 3 (game-rules.md 8.8). */
const float SCORE_GAUGE_START[WWP_DIFF_COUNT] = { 30.0f, 20.0f, 10.0f, 10.0f };
#define SCORE_GAUGE_START_INDEX 0
/* .rodata 0x4f89e0, 4 x 3 x 5 floats: [difficulty][zone][MISS, GOOD, COOL, GREAT, tick]
 * zone 0 = gauge >= 70, 1 = 50..70, 2 = < 50 (game-rules.md 4.4 table) */
const float SCORE_GAUGE_TABLE[WWP_DIFF_COUNT][3][5] = {
	{ /* SIMPLE */
		{ -2.0f,  0.5f, 1.0f, 2.0f, 0.1f },
		{ -1.0f,  0.5f, 2.0f, 3.0f, 0.1f },
		{ -0.5f,  1.0f, 3.0f, 4.0f, 0.1f } },
	{ /* NORMAL */
		{ -6.0f,  0.2f, 0.7f, 1.0f, 0.1f },
		{ -3.0f,  0.2f, 1.0f, 1.5f, 0.1f },
		{ -1.0f,  0.5f, 2.0f, 3.0f, 0.1f } },
	{ /* HARD */
		{ -15.0f, 0.1f, 0.5f, 1.0f, 0.1f },
		{ -10.0f, 0.1f, 1.0f, 1.5f, 0.1f },
		{ -5.0f,  0.3f, 2.0f, 3.0f, 0.1f } },
	{ /* MASTER = HARD */
		{ -15.0f, 0.1f, 0.5f, 1.0f, 0.1f },
		{ -10.0f, 0.1f, 1.0f, 1.5f, 0.1f },
		{ -5.0f,  0.3f, 2.0f, 3.0f, 0.1f } },
};

/* ------------------------------------------------------------------------ */
/* State                                                                    */
/* ------------------------------------------------------------------------ */

static struct {
	const Chart* chart;
	ScoreInformation s;
	double base_d;        /* the double accumulator behind s.base */
	double unit_d;        /* 850000 / weight_sum in double */
	ScoreResult result;   /* the finalized record (idempotent finalize) */
} S;

/* ------------------------------------------------------------------------ */
/* Pure helpers                                                             */
/* ------------------------------------------------------------------------ */

u32 score_ticks_for(s32 t_ms, s32 window_start_ms, s32 end_ms)
{
	/* func_3dfb0 0x3e2f8..0x3e358: int((end - int(t + 0.25 * (t - start))) / 100.0) */
	s32 start_p = (s32)((float)t_ms + CFG_LONGSHOT_JUDGETIME_OFFSET_RATE * (float)(t_ms - window_start_ms));
	s32 ticks = (end_ms - start_p) / 100;
	return ticks > 0 ? (u32)ticks : 0u;
}

u8 score_rank_idx(float total)
{
	/* func_40380 */
	if (total >= 900000.0f) return 0;   /* S */
	if (total >= 800000.0f) return 1;   /* A */
	if (total >= 700000.0f) return 2;   /* B */
	if (total >= 500000.0f) return 3;   /* C */
	if (total >= 300000.0f) return 4;   /* D */
	return 5;                           /* E */
}

u8 score_rank_ss(float total)
{
	/* func_40400 */
	if (total >= 990000.0f) return 2;   /* SSS */
	if (total >= 950000.0f) return 1;   /* SS */
	return 0;
}

ScoreRank score_rank(float total)
{
	u8 ss = score_rank_ss(total);
	if (ss == 2) return RANK_SSS;
	if (ss == 1) return RANK_SS;
	switch (score_rank_idx(total)) {
	case 0:  return RANK_S;
	case 1:  return RANK_A;
	case 2:  return RANK_B;
	case 3:  return RANK_C;
	case 4:  return RANK_D;
	default: return RANK_E;
	}
}

const char* score_rank_name(ScoreRank r)
{
	/* The game's own badge art shows the DISPLAY text (ui/OutGame.arc
	 * PlayResult_rank_sss^u reads "S++", _ss^u "S+", _s^u "S"; dumped
	 * 2026-09-21).  The internal enum names stay SSS/SS/S. */
	static const char* const names[8] = { "S++", "S+", "S", "A", "B", "C", "D", "E" };
	return ((unsigned)r < 8u) ? names[r] : "?";
}

/* ------------------------------------------------------------------------ */
/* Init: weight sum, unit, gauge, the theoretical max chain                 */
/* ------------------------------------------------------------------------ */

/* the window start every mark gets at retail (game-rules.md 3.2): t - 120,
 * minus SlideOffset 34 for type 2 only -- the same expression gcrules.py uses
 * for `early` (its `start` for the tick count) */
static s32 window_start_retail(const WchNote* n)
{
	s32 start = (s32)n->time_ms - CFG_UNMUTE_TIMING_OVERRIDE_MS;
	if (n->type == WCH_TYPE_SLIDE) start -= CFG_SLIDE_OFFSET_TIMING_MS;
	return start;
}

typedef struct {
	double key;     /* gcrules.py event time: float end for sustained, t otherwise */
	u32    idx;     /* main note index (a partner carries its main note's index) */
	u32    partner; /* 1 = the DUAL SLIDE partner (lane 1): after its main note at the same time */
} SimEvent;

static int sim_event_cmp(const void* pa, const void* pb)
{
	const SimEvent* a = (const SimEvent*)pa;
	const SimEvent* b = (const SimEvent*)pb;
	if (a->key < b->key) return -1;
	if (a->key > b->key) return 1;
	if (a->idx != b->idx) return (a->idx < b->idx) ? -1 : 1;
	return (a->partner < b->partner) ? -1 : (a->partner > b->partner) ? 1 : 0;
}

static bool note_has_partner(const Chart* c, const WchNote* n)
{
	return n->type == WCH_TYPE_SLIDE && n->dual != WCH_DUAL_NONE && n->dual < c->dual_count;
}

/* game-rules.md 4.3 / gcrules.py analyse(): func_3d5d0 runs the live update in
 * all-GREAT mode over the marks of every lane sorted by end time; a sustained
 * mark's ticks are all due at its end and are credited (no tier) before its
 * own increment; a DUAL SLIDE partner (lane 1) is a SLIDE mark at its main
 * note's time, ordered right after it (game-rules.md 8.6) */
static u32 simulate_max_chain(const Chart* c)
{
	u32 n = c->note_count, i, k, chain = 0, total;
	SimEvent* ev;
	if (!n) return 0;
	total = n;
	for (i = 0; i < n; i++) if (note_has_partner(c, &c->notes[i])) total++;
	ev = (SimEvent*)malloc(total * sizeof *ev);
	if (!ev) {
		/* cannot sort: fall back to note order -- an APPROXIMATION (a sustained
		 * mark's ticks land at its start instead of its end, so the tier of every
		 * mark that ends inside it can differ); the result no longer equals
		 * max_chain_ref and the debug page's MATCH check will say so */
		for (i = 0; i < n; i++) {
			const WchNote* note = &c->notes[i];
			u32 type = chart_note_score_type(note);
			if (note->type == 0 || type >= WCH_TYPE_COUNT) continue;
			if (chart_note_is_sustained(note))
				chain += SCORE_TICK_INCR[type] * score_ticks_for((s32)note->time_ms, window_start_retail(note), (s32)note->end_ms);
			chain += (u32)SCORE_INCR[type] << (chain > 99 ? 2 : chain > 9 ? 1 : 0);
			if (note_has_partner(c, note))
				chain += (u32)SCORE_INCR[WCH_TYPE_SLIDE] << (chain > 99 ? 2 : chain > 9 ? 1 : 0);
		}
		return chain;
	}
	for (i = 0, k = 0; i < n; i++) {
		const WchNote* note = &c->notes[i];
		ev[k].idx = i;
		ev[k].partner = 0;
		if (chart_note_is_sustained(note)) {
			/* gcrules.py: end = t + length * 60000.0 / bpm_at(t) in double, from
			 * the float32 length -- the same IEEE operations, so ties sort alike */
			double bpm = (double)chart_bpm_at(c, (s32)note->time_ms);
			ev[k].key = (double)note->time_ms + (double)note->length_beats * 60000.0 / bpm;
		} else {
			ev[k].key = (double)note->time_ms;
		}
		k++;
		if (note_has_partner(c, note)) {
			ev[k].idx = i;
			ev[k].partner = 1;
			ev[k].key = (double)note->time_ms;
			k++;
		}
	}
	qsort(ev, total, sizeof *ev, sim_event_cmp);
	for (i = 0; i < total; i++) {
		const WchNote* note = &c->notes[ev[i].idx];
		u32 type = ev[i].partner ? WCH_TYPE_SLIDE : chart_note_score_type(note);
		u32 tier;
		if (note->type == 0 || type >= WCH_TYPE_COUNT) continue;
		if (!ev[i].partner && chart_note_is_sustained(note))
			chain += SCORE_TICK_INCR[type] * score_ticks_for((s32)note->time_ms, window_start_retail(note), (s32)note->end_ms);
		tier = chain > 99 ? 2 : chain > 9 ? 1 : 0;        /* func_409f0 0x40bbc..0x40bf0 */
		chain += (u32)SCORE_INCR[type] << tier;
	}
	free(ev);
	return chain;
}

u32 score_theo_max_chain(const struct Chart* chart)
{
	return simulate_max_chain(chart);
}

bool score_init(const struct Chart* chart, u8 difficulty)
{
	ScoreInformation* s = &S.s;
	double weight_sum = 0.0, notes_f = 0.0;
	u32 i;

	memset(&S, 0, sizeof S);
	S.chart = chart;
	if (difficulty >= WWP_DIFF_COUNT) difficulty = WWP_DIFF_EASY;
	s->difficulty = difficulty;

	for (i = 0; i < chart->note_count; i++) {
		const WchNote* n = &chart->notes[i];
		u32 type = chart_note_score_type(n);
		if (n->type == WCH_TYPE_6) return false;      /* the loader expands type 6 (chart.c); a leftover means the expansion could not allocate */
		if (n->type == 0 || type >= WCH_TYPE_COUNT) return false;
		weight_sum += SCORE_WEIGHT[type];              /* S+0x128 += weight[type] (0x3e2a0..0x3e2e8) */
		notes_f += 1.0;                                /* S+0x7c: 1 per mark */
		if (chart_note_is_adlib(n)) s->adlib_total++;
		if (note_has_partner(chart, n)) {              /* lane 1: the DUAL SLIDE partner is a SLIDE mark of its own (8.6) */
			weight_sum += SCORE_WEIGHT[WCH_TYPE_SLIDE];
			notes_f += 1.0;
		}
		if (chart_note_is_sustained(n)) {
			u32 ticks = score_ticks_for((s32)n->time_ms, window_start_retail(n), (s32)n->end_ms);
			weight_sum += (double)SCORE_TICK[type] * (double)ticks;   /* S+0x128 += tick[type] * ticks (0x3e37c) */
			s->ticks_total += ticks;
			notes_f += 0.1 * (double)ticks;            /* + 0.1 per tick (every tick: parity UNKNOWN, game-rules.md 6) */
		}
	}
	s->weight_sum = (float)weight_sum;
	S.unit_d = weight_sum > 0.0 ? (double)SCORE_BASE_POOL / weight_sum : 0.0;   /* S+0x190 (0x3e4c8..0x3e4e8) */
	s->unit = (float)S.unit_d;
	s->note_count_f = (float)notes_f;
	{
		double denom = notes_f - (double)s->adlib_total;   /* S+0x84 = 100 / (notes - ad-libs) (0x3dc44..0x3dc70) */
		s->gauge_scale = denom > 0.0 ? (float)(100.0 / denom) : 0.0f;
	}
	s->gauge = SCORE_GAUGE_START[SCORE_GAUGE_START_INDEX];   /* 0x3d638..0x3d66c: table[config+0x4370 == 0] = 30 on every difficulty (8.8) */
	s->theo_max_chain_true = simulate_max_chain(chart);   /* S+0x30 */
	s->theo_max_chain_shown = s->theo_max_chain_true;     /* S+0x2c (effect 4 absent) */
	s->no_miss = true;                                 /* S+0x88 */
	s->full_chain = true;                              /* S+0x8a */
	S.base_d = 0.0;
	s->base = 0.0f;
	s->finalized = false;
	return true;
}

/* ------------------------------------------------------------------------ */
/* Apply                                                                    */
/* ------------------------------------------------------------------------ */

static void gauge_apply(ScoreInformation* s, u32 column)
{
	/* func_413d0: zone from the gauge before the delta, table x scale, the
	 * challenge-life multiplier (100/100) on positive deltas, clamp */
	u32 zone = (s->gauge >= SCORE_GAUGE_ZONE_HI) ? 0u : (s->gauge >= SCORE_GAUGE_ZONE_MID) ? 1u : 2u;
	float delta = SCORE_GAUGE_TABLE[s->difficulty][zone][column] * s->gauge_scale;
	if (delta > 0.0f) delta *= SCORE_GAUGE_LIFE_MULT / 100.0f;
	s->gauge += delta;
	if (s->gauge < 0.0f) s->gauge = 0.0f;
	if (s->gauge > SCORE_GAUGE_MAX) s->gauge = SCORE_GAUGE_MAX;
}

static void chain_add(ScoreInformation* s, u32 incr, bool tiered)
{
	if (tiered) {
		/* func_409f0 0x40bb4..0x40c38: the tier is the counter's own */
		u32 tier_shown = s->chain_shown > 99 ? 2 : s->chain_shown > 9 ? 1 : 0;
		u32 tier_true  = s->chain_true  > 99 ? 2 : s->chain_true  > 9 ? 1 : 0;
		s->chain_shown += incr << tier_shown;
		s->chain_true  += incr << tier_true;
	} else {
		s->chain_shown += incr;                          /* ticks: 0x3ef4c..0x3ef84, no tier */
		s->chain_true  += incr;
	}
	if (s->chain_shown > s->max_chain_shown) s->max_chain_shown = s->chain_shown;   /* S+0x58 */
	if (s->chain_true  > s->max_chain_true)  s->max_chain_true  = s->chain_true;    /* S+0x60 */
}

static void base_add(ScoreInformation* s, double points)
{
	S.base_d += points;
	if (S.base_d > (double)SCORE_BASE_POOL) S.base_d = (double)SCORE_BASE_POOL;   /* 0x3f3fc..0x3f44c */
	s->base = (float)S.base_d;
}

static void miss_apply(ScoreInformation* s, bool adlib)
{
	if (adlib) {
		/* 3.8: a missed ad-lib adds nothing, keeps the chain, is not a MISS, does
		 * no gauge damage; it only forfeits FULL CHAIN (0x3f188) */
		s->full_chain = false;
		return;
	}
	s->chain_shown = 0;                                  /* 0x40db0..0x40db4 */
	s->chain_true = 0;
	s->no_miss = false;                                  /* S+0x88 (0x3eab0 / 0x3ee6c / 0x3f17c) */
	s->counts[JUDGE_MISS]++;                             /* S+0xa0[0] */
	gauge_apply(s, JUDGE_MISS);
}

void score_apply(const JudgeEvent* ev)
{
	ScoreInformation* s = &S.s;
	const WchNote* n;
	u32 type;
	if (!S.chart || ev->note >= S.chart->note_count || s->finalized) return;
	n = &S.chart->notes[ev->note];
	type = chart_note_score_type(n);
	if (type >= WCH_TYPE_COUNT) return;

	switch (ev->kind) {
	case JUDGE_KIND_TICK:
		/* 4.2: every completed 100 ms tick adds tick[type] * unit at full value
		 * (no result multiplier), 4.3: tick_incr[type] with no tier, 4.4: column 4 */
		base_add(s, (double)SCORE_TICK[type] * S.unit_d);
		chain_add(s, SCORE_TICK_INCR[type], false);
		gauge_apply(s, 4);
		s->ticks_credited++;
		break;

	case JUDGE_KIND_MISS:
		miss_apply(s, ev->adlib != 0);
		s->marks_judged++;
		break;

	case JUDGE_KIND_JUDGE:
	default:
		if (ev->result == JUDGE_MISS || ev->result >= JUDGE_RESULT_COUNT) {
			/* a hold graded MISS by fraction: the same as a MISS (mult 0) */
			miss_apply(s, ev->adlib != 0);
			s->marks_judged++;
			break;
		}
		base_add(s, (double)SCORE_WEIGHT[type] * S.unit_d * (double)SCORE_MULT[ev->result]);   /* func_409f0 x mult (0x3ea78..0x3ead8) */
		chain_add(s, SCORE_INCR[type], true);
		gauge_apply(s, ev->result);
		s->counts[ev->result]++;
		if (ev->adlib) s->adlib_hit++;                   /* S+0x98 */
		s->marks_judged++;
		break;
	}
}

/* ------------------------------------------------------------------------ */
/* Finalize                                                                 */
/* ------------------------------------------------------------------------ */

void score_finalize(ScoreResult* out)
{
	ScoreInformation* s = &S.s;
	ScoreResult* r = &S.result;
	if (!s->finalized) {
		s->finalized = true;
		/* S+0x8a is also cleared at song end if the play judged 0 ad-libs (0x3f640) */
		if (s->adlib_hit == 0) s->full_chain = false;

		memset(r, 0, sizeof *r);
		r->base = s->base;                                             /* R+0x80 */
		r->cleared = s->gauge >= SCORE_CLEAR_GAUGE;                    /* R+0x18, func_40610 */
		r->no_miss = s->no_miss;                                       /* R+0x19 */
		r->full_chain = s->full_chain && s->no_miss;                   /* R+0x1a */
		if (s->theo_max_chain_true > 0) {
			float cs = SCORE_CHAIN_POOL * (float)s->max_chain_true / (float)s->theo_max_chain_true;   /* 0x3f524..0x3f58c */
			r->chain_score = cs > SCORE_CHAIN_POOL ? SCORE_CHAIN_POOL : cs;
		}
		r->clear_bonus = r->cleared ? SCORE_CLEAR_BONUS : 0.0f;        /* func_41bb0 */
		r->total = r->base + r->chain_score + r->clear_bonus;
		r->perfect = (r->total == SCORE_PERFECT);                      /* 0x5b020..0x5b02c */
		memcpy(r->counts, s->counts, sizeof r->counts);                /* R+0x28..0x34 */
		r->max_chain = s->max_chain_true;                              /* R+0x38 */
		r->theo_max_chain = s->theo_max_chain_true;
		r->max_chain_pct = s->theo_max_chain_true ? 100u * s->max_chain_true / s->theo_max_chain_true : 0u;   /* R+0x3c */
		r->adlib_hit = s->adlib_hit;                                   /* R+0x40 */
		r->adlib_total = s->adlib_total;
		r->adlib_pct = s->adlib_total ? 100u * s->adlib_hit / s->adlib_total : 0u;   /* R+0x44 */
		r->rank_idx = score_rank_idx(r->total);                        /* R+0x48 */
		r->rank_ss = score_rank_ss(r->total);                          /* R+0x4c */
		r->rank = (u8)score_rank(r->total);
		/* func_de740 0xde83c..0xde894: the highest earned */
		r->medal = r->perfect ? MEDAL_PERFECT : r->full_chain ? MEDAL_FULL_CHAIN
		         : r->no_miss ? MEDAL_NO_MISS : r->cleared ? MEDAL_CLEAR : MEDAL_PLAYED;
		r->gauge = s->gauge;
		r->score_saved = (u32)r->total;                                /* 0x5b988..0x5b994 */
	}
	if (out) *out = *r;
}

const ScoreInformation* score_info(void)
{
	return &S.s;
}
