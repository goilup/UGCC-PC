/*
 * judge.c -- implements PLAN.md section 8 "judge.h / judge.c" (M3, M7): the
 * judgement core of game-rules.md 3.2-3.8 and section 8 (the handlers read on
 * 2026-09-20) over the two sides of PLAN.md 4.1.
 *
 *   3.2  per-mark windows      judge_window_for(): lead = t - 0.45 beat@170
 *                              (158.8 ms), start = t - 120 (- 34 for SLIDE),
 *                              end = t + 120 (+ 34) or the chart's end_ms
 *   3.3  candidate scan        per side, unjudged marks with lead < now; side 0
 *                              walks them ascending, side 1 DESCENDING
 *                              (func_2b820 0x2bc80..0x2bc9c, 8.1); the first
 *                              handler that returns 1 ends the side's scan;
 *                              sustained marks return 0 on their starting input
 *                              (8.2), so that press still reaches later marks
 *   3.4  press marks           timeout MISS stamped per side at end <= now;
 *                              early press ignored; judge_classify_tap()
 *   3.5  fold                  fold_mark() = func_345b0: max for one-hand marks,
 *                              min for CRITICAL / DUAL HOLD; the 66 ms rule
 *                              counts from the EARLIEST PRESS and stamps only
 *                              the sides that never pressed (8.5)
 *   3.6  sustained marks       hold_handler / scratch_handler / beat_handler /
 *                              slide_hold_handler transcribed from func_30c50,
 *                              func_31520, func_31e50, func_32630 (8.2-8.4);
 *                              judge_classify_hold() = func_34130; ticks every
 *                              100 ms from t + 30 while a side holds
 *   3.7  SLIDE direction       slide_dir_match() = func_333f0 (8.1): the stick's
 *                              8-way sector against the sectors of theta-20,
 *                              theta, theta+20, where theta = mark+0x100, the
 *                              arrow's SCREEN angle through the chart's camera
 *                              at the mark's time (arrow_theta_deg() =
 *                              func_4f4c0 0x50a68..0x50b38, marks.md 4; the
 *                              camera track comes from judge_set_camera_track)
 *   3.8  AD-LIB                judged as HIT; the event carries adlib = 1
 *   8.6  DUAL SLIDE            the slot-1 partner is a mark of its own (lane 1):
 *                              judged, scored and chained separately; its events
 *                              are reported on the main note's index
 *
 * PROVISIONAL rules, each in ONE static function whose name contains
 * "provisional" (docs/game-rules.md 8.7 says what would settle each):
 *   slide_hold_hitlen_provisional   func_4bbc0 takes a second arrow-endpoint
 *                                   branch for a SLIDE HOLD whose `small`
 *                                   (mark+0x64) >= 1, built from mark+0x10c /
 *                                   +0x110 (0x4bc6c..0x4bd04) whose writers are
 *                                   unfound (chart-sections.md); no staged chart
 *                                   has such a mark, so its theta is the plain
 *                                   P / P + D projection like every other mark
 *   slide_fresh_input_provisional   the game's "fresh direction press" is a per-
 *                                   button hold count of 1 with nothing held more
 *                                   than 4 frames (0x3374c..0x33888); InputSide
 *                                   carries dir_edge, which stands for it
 *   dual_slide_side_lock_provisional the cross-lane lock (func_301f0) keeps a
 *                                   side that consumed one arrow of a DUAL SLIDE
 *                                   off the other while the pair is pending; how
 *                                   long the game keeps that record is unread
 * UNKNOWN with the stated fallback: type 6 is never judged (no event, never a
 * candidate); items / effects do not exist (free play); the Mute list is not in
 * the .wch (its only effect at retail values is a dead branch, 8.2).
 *
 * Portable (porttypes.h, chart.h, config.h, input.h, render_project.h for the
 * camera theta is projected through): compiled on the PC by tools/pctest.c
 * (with src/render_project.c).  One allocation in judge_init (LOAD); the
 * theta of every direction mark is computed at LOAD (judge_init /
 * judge_set_camera_track); nothing in PLAY.
 */
#include <stdlib.h>
#include <string.h>
#include <math.h>
#include <limits.h>

#include "judge.h"
#include "chart.h"
#include "config.h"
#include "rules.h"       /* UGCC: the chart's own timing lists */
#include "item_ids.h"    /* the play items (game-rules.md 3.4, boot/item.dat) */

/* ------------------------------------------------------------------------ */
/* State                                                                    */
/* ------------------------------------------------------------------------ */

#define T_NONE  INT32_MIN          /* "unjudged" / "never pressed" sentinel for every s32 time (the game's -1) */
#define T_STAMP (INT32_MIN + 1)    /* hit_t of a side the 66 ms rule stamped (the game writes -2, 0x4f66e4) */

#define JUDGE_NO_PAIR  0xffffu

/* the internal queue: judge_finish() may resolve a whole chart at once, so it
 * is larger than the per-frame batch JUDGE_MAX_EVENTS main.c polls with */
#define JUDGE_QUEUE_CAP  1024

/* SCRATCH direction markers (the game's combo-button ids 30..33, 0x3195c..0x31de8) */
#define DIR_NONE  0
#define DIR_UP    1
#define DIR_DOWN  2
#define DIR_LEFT  3
#define DIR_RIGHT 4

/* the four digital direction bits a side's 8-way input decomposes into
 * (CJoyCon mask bits 0..3 / 5..8, sub_2210 0x2210..0x2308) */
#define BIT_UP    1u
#define BIT_DOWN  2u
#define BIT_LEFT  4u
#define BIT_RIGHT 8u

/* One 40-byte sub-record per side (game-rules.md 3.5, state+0x18[side]:
 * {time, result, hit_t, hit_t2, vector<int> counters}, template 0x4f74a0) */
typedef struct {
	s32 time;         /* judged at (T_NONE = unjudged) */
	s32 hit_t;        /* first press / the consuming input (T_NONE = none, T_STAMP = stamped) */
	s32 hit_t2;       /* sustained: the last accepted input (BEAT: shared through side 0, 8.4) */
	s32 held_to;      /* sustained, once judged: the end of the held interval */
	s16 delta;        /* hit_t - t */
	s8  counter;      /* HoldSafeFrame / SlideHoldSafeFrame countdown (sub+0x10[0]) */
	u8  result;       /* JudgeResult once judged */
	u8  graded;       /* judged by the classifier / hold judge (else stamped) */
	u8  last_dir;     /* SCRATCH: DIR_* of the last accepted input (0 = the run cannot be extended) */
} JudgeSub;

typedef struct {
	JudgeWindow w;          /* lead, start, end, tick_start */
	float theta_deg;        /* SLIDE / SLIDE HOLD: mark+0x100, the arrow's screen angle the stick is compared with (0 = up, clockwise) */
	u16 note;               /* index into Chart.notes (a partner reports on its main note) */
	u16 pair;               /* DUAL SLIDE: the other mark of the pair (JUDGE_NO_PAIR) */
	u8  final;              /* resolved: its one event was emitted */
	u8  type;               /* WCH_TYPE_* */
	u8  adlib;
	u8  sustained;
	u8  direction;
	u8  fold_min;           /* both sides required: min (CRITICAL, DUAL HOLD; func_4be00) */
	u8  wait_other;         /* mask 0x418: types 3, 4, 10 wait for the other side like the min types (0x34a24) */
	u8  is_partner;         /* lane 1 (the slot-1 SLIDE of a DUAL SLIDE) */
	u16 ticks_total;        /* u16: a hold longer than 25.5 s would overflow the view's u8 (clamped there) */
	u16 ticks_passed;       /* tick boundaries <= now already examined */
	u16 ticks_done;         /* ticks credited (TICK events emitted) */
	JudgeSub sub[IN_SIDES];
} JudgeMark;

static struct {
	const Chart*   chart;
	const Config*  cfg;
	JudgeMark*     marks;       /* note_count main marks, then dual_count partners (one malloc with the views) */
	JudgeMarkView* views;
	u32   count;                /* main marks = Chart.note_count */
	u32   total;                /* count + partners */
	u32   first_open;           /* lowest main index whose mark (and partner) is not final */
	s32   now;
	bool  have_now;
	u8    dir_bits[IN_SIDES];   /* this frame's 4-bit digital direction of each side */
	u8    dir_prev[IN_SIDES];   /* last frame's */

	JudgeEvent q[JUDGE_QUEUE_CAP];
	u32   q_head, q_len;
	u32   q_dropped;

	u32   counts[JUDGE_RESULT_COUNT];
	u32   open, scanned_max;
	s32   last_time_ms;
	u16   last_note;
	u8    last_result, last_kind;
	u32   sustain_active;       /* JudgeView.sustain_active, computed per judge_update */
	u8    sustain_type;
	u8    item;                 /* the play item (Item, boot/item.dat); 0 = none, the oracle's default */
	u8    safe_left;            /* SAFE / SUPER SAFE: the MISSes still convertible this song */
	u8    just;                 /* JUST / IMPOSSIBLE (the Item or an on / off one): anything but GREAT is a MISS */
	u8    break_left;           /* BREAK: the MISSes left before the play is cut (10; the host ends it 2 s after 0) */
} J;

/* the camera track theta is projected through (judge_set_camera_track):
 * kept apart from J so it survives judge_init's memset when bound first;
 * NULL = render_cam_default_key() */
static struct {
	const RenderCamKey* keys;
	u32 count;
} CAM;

/* ------------------------------------------------------------------------ */
/* Pure pieces (game-rules.md 3.4, 3.6, 3.2)                                 */
/* ------------------------------------------------------------------------ */

JudgeResult judge_classify_tap(const struct Config* c, s32 delta_ms, s32 window_ms)
{
	/* func_33ac0: thr[i] = rate[i] * W / 100 (0x33bb0..0x33dc8), the GreatMinTime
	 * floor (0x33dcc..0x34090), then strict '>' against |d| (0x33e34..0x33e68) */
	const float* rate = c->normal_mark_hit_rate;
	float W = (float)window_ms;
	float good  = rate[1] * W / 100.0f;
	float cool  = rate[2] * W / 100.0f;
	float great = rate[3] * W / 100.0f;
	float gmin  = (float)c->great_min_time_ms;
	if (great < gmin) {
		float alt;
		great = gmin;
		alt = gmin + (good - gmin) * rate[2] / (rate[2] + rate[1]);
		cool = alt < good ? alt : good;
	}
	{
		float d = (float)(delta_ms < 0 ? -delta_ms : delta_ms);
		if (great > d) return JUDGE_GREAT;
		if (cool  > d) return JUDGE_COOL;
		if (good  > d) return JUDGE_GOOD;
		return JUDGE_MISS;
	}
}

JudgeResult judge_classify_hold(const struct Config* c, s32 held_ms, s32 total_ms)
{
	/* func_34130: slack = total - total*rate[3]/100 (0x34250), the 66.67 ms
	 * minimum (0x3425c..0x34268), pct >= rate (0x34334..0x34350) */
	const float* rate = c->long_mark_hit_rate;
	float total, held, slack, pct;
	if (total_ms <= 0) return JUDGE_MISS;
	total = (float)total_ms;
	held  = (float)held_ms;
	slack = total - total * rate[3] / 100.0f;
	if (slack < CFG_HOLD_MIN_SLACK_MS) held += CFG_HOLD_MIN_SLACK_MS - slack;
	pct = held / total * 100.0f;
	if (pct >= rate[3]) return JUDGE_GREAT;
	if (pct >= rate[2]) return JUDGE_COOL;
	if (pct >= rate[1]) return JUDGE_GOOD;
	return JUDGE_MISS;
}

/* UGCC: the chart's own timing lists, for the windows the game does not override (rules.h) */
static const TimingList* g_lists;

void judge_set_timing_lists(const void* lists) { g_lists = (const TimingList*)lists; }

void judge_window_for(const struct Config* c, const WchNote* n, JudgeWindow* w)
{
	/* game-rules.md 3.2 with the retail overrides.  The four per-difficulty
	 * override entries are identical at retail (120/120/0), so the EASY row
	 * stands for all; the header carries no difficulty argument. */
	const int diff = WWP_DIFF_EASY;
	s32 t = (s32)n->time_ms;
	/* a beat: Wai Wai Party's fixed 170 BPM, the arcade's the song's own (UGCC rules.h) */
	float beat = (c->song_beats && J.chart) ? 60000.0f / (float)chart_bpm_at(J.chart, t) : 60000.0f / c->miss_lead_base_bpm;
	s32 slide = (n->type != WCH_TYPE_SLIDE) ? 0 :                                    /* 0x4fae8..0x4fc78: type == 2 only (gcrules.py agrees) */
	            c->slide_offset_timing_ms > 0 ? c->slide_offset_timing_ms : (s32)(0.2f * beat + 0.5f);   /* 0 = 0.2 beat */
	float lead_f = (float)t - c->mark_miss_time_beats * beat;   /* 0x4fcc0..0x4fcd8 */
	w->lead  = (s32)floorf(lead_f);          /* the game tests float lead < Now: floor keeps 'lead < now' exact for integer now */
	{
		/* an override of 0 = the chart's list at t (game-rules.md 2, 3.2; UGCC rules.h); no list: 120 */
		s32 un = c->unmute_timing_override_ms[diff], li = c->limit_timing_override_ms[diff];
		if (un <= 0) un = rules_list_ms(g_lists ? &g_lists[TL_UNMUTE] : NULL, t, CFG_UNMUTE_TIMING_OVERRIDE_MS, beat);
		if (li <= 0) li = rules_list_ms(g_lists ? &g_lists[TL_LIMIT] : NULL, t, CFG_LIMIT_TIMING_OVERRIDE_MS, beat);
		w->start = t - un - slide;
		if (n->cls & WCH_CLS_SUSTAINED)
			w->end = (s32)n->end_ms;             /* mark+0xb0 = t + length_beats * beat (the converter integrated it) */
		else
			w->end = t + li + slide;
	}
	/* start' of the hold ticks: t + 0.25 * (t - start) = t + 30 (3.6, 0x3e320..0x3e330) */
	w->tick_start = (s32)((float)t + c->longshot_judgetime_offset_rate * (float)(t - w->start));
}

/* ------------------------------------------------------------------------ */
/* Directions (game-rules.md 8.1)                                           */
/* ------------------------------------------------------------------------ */

/* sub_2430 (0x2430..0x2600): an angle in degrees (0 = up, clockwise) to its
 * 8-way sector, 0 = up, 1 = up-right, ... 7 = up-left.  A negative angle is
 * folded as 360 - fmod(-a, 360) (0x2444..0x2458), a non-negative one as
 * fmod(a, 360); the sector k covers [22.5 + 45(k-1), 22.5 + 45k) and sector 0
 * covers [-22.5, 22.5) and [337.5, 382.5) (the table 0x4f6da8). */
int judge_dir_sector(float deg)
{
	float a;
	int k;
	if (deg < 0.0f) a = 360.0f - fmodf(-deg, 360.0f);
	else a = fmodf(deg, 360.0f);
	if (a < 22.5f || a >= 337.5f) return 0;
	for (k = 1; k < 8; k++)
		if (a < 22.5f + 45.0f * (float)k) return k;
	return 0;
}

/* the four direction bits of a sector (sub_2210 / sub_2350 read the other way) */
static u8 sector_bits(int sector)
{
	static const u8 bits[8] = {
		BIT_UP, BIT_UP | BIT_RIGHT, BIT_RIGHT, BIT_RIGHT | BIT_DOWN,
		BIT_DOWN, BIT_DOWN | BIT_LEFT, BIT_LEFT, BIT_LEFT | BIT_UP };
	return bits[sector & 7];
}

/* func_333f0 0x338a4..0x33a48, with the option / item remap sub_343e0 as the
 * identity (no MIRROR option, no items): the input sector must be the sector
 * of theta - 20, theta or theta + 20 (0x338b8..0x338f8); failing that, a
 * cardinal theta accepts a FRESH press whose digital decomposition contains
 * that cardinal (0x33918..0x33958, `fresh`: the adjacent diagonal sectors),
 * a diagonal theta accepts its two neighbouring sectors (0x339e8..0x33a18),
 * and in held mode (arg7 = 1, SLIDE HOLD continuation) a cardinal theta
 * accepts its neighbours too (0x33958 -> 0x3395c..0x33990). */
static bool judge_slide_dir_match(float dir_deg, float theta_deg, bool held_mode, bool fresh)
{
	int sd = judge_dir_sector(dir_deg);
	int s0 = judge_dir_sector(theta_deg);
	int sm = judge_dir_sector(theta_deg - 20.0f);
	int sp = judge_dir_sector(theta_deg + 20.0f);
	int cardinal = (s0 & 1) == 0;
	int neighbour = (sd == ((s0 + 1) & 7)) || (sd == ((s0 + 7) & 7));
	if (sd == s0 || sd == sm || sd == sp) return true;
	if (cardinal) {
		if (fresh && neighbour) return true;
		if (!held_mode) return false;
	}
	return neighbour != 0;
}

/* ------------------------------------------------------------------------ */
/* PROVISIONAL rules -- one static function each (file comment)             */
/* ------------------------------------------------------------------------ */

/* func_4bbc0 (0x4bbc0..0x4bd04), called at 0x50acc with s0 = 1.0 for the
 * two points theta is measured between: out1 = P + D always (0x4bbe4..
 * 0x4bc28); out2 = P when mark+0x64 (`small`) < 1 or the type is not 10
 * (0x4bc2c..0x4bc64); otherwise -- a SLIDE HOLD with small >= 1 -- out2 is
 * built from mark+0x10c / +0x110 (0x4bc6c..0x4bd04), two floats no writer
 * in the loader was found for (chart-sections.md; the template's zeros at
 * load time as far as this reading goes, which collapses the branch to P
 * again).  No staged chart carries such a mark (0 of 48 .wch, 2026-09-20),
 * so this branch is the plain P / P + D projection like every other mark.
 * Settled by a chart with such a mark under WWP_SLIDE_DUMP. */
static float slide_hold_hitlen_provisional(const Chart* c, const RenderCamKey* keys, u32 count, const WchNote* n)
{
	return render_project_arrow_theta(keys, count, c->rail, c->rail_count, n);
}

/* theta = mark+0x100 (game-rules.md 8.1 addendum, marks.md 4): func_4f4c0
 * 0x50a54..0x50b38, per mark of type 2 or 10 (0x50a74..0x50a80: type | 8 ==
 * 10), at LOAD:
 *   P    = rail(t)                          mark+0xdc, func_50cd0 at 0x4f874 (t = the mark's int time)
 *   D    = polar(fA, fB, fC)                mark+0xe8, sub_a3260 at 0x4f8a0 with (fB, fC, 0) and s0 = fA
 *   pose = get_camera(stage, (int)t, 1)     0x50a84..0x50a98: ldr s0, [mark+0xc0] (the note time as float,
 *                                           game-rules.md 2) -> fcvtzs -> func_50e60 with interp = 1;
 *                                           the section-4 track at the MARK's OWN time, NOT the play
 *                                           camera: no distance multiplier (camera.md 2.5 is applied at
 *                                           0x83f18 in the frame update, never here), fov scale s0 = 1.0
 *                                           (fmov s8, #1.0 at 0x50a4c) into func_83890 at 0x50aa8
 *   view = look_at(pose)                    func_a2a50 at 0x50ab4
 *   A, B = P + D, P                         func_4bbc0 at 0x50acc (above)
 *   sA, sB = screen(A), screen(B)           func_6d0e0 at 0x50adc / 0x50af8: (v, 1) * view * proj, / |w|
 *                                           (fabs at 0x6d164), x * half_w + half_w, y * half_h + half_h
 *                                           (0x6d18c..0x6d1a0, y UP, half sizes from 0x1a5af0 / 0x1a5b00 =
 *                                           the 9:16 portrait frame: only the ratio reaches theta)
 *   d    = (sA.x - sB.x, sA.z - sB.z, sA.y - sB.y)   0x50afc..0x50b1c, stored as (dx, dz, dy)
 *   theta = atan2(d[0], d[2]) * 57.29578    sub_a2e30 at 0x50b20: normalise, then atan2f(x, z) in degrees;
 *                                           x == 0 -> 0 or 180 by the sign of z (0xa2f04..0xa2f1c)
 * The composition is render_project_arrow_theta (render_project.c, from its
 * transcriptions render_cam_rail_at = 0x50cd0, render_cam_polar = 0xa3260,
 * render_cam_pose_at = 0x50e60, render_cam_mvp = 0x83890 + 0xa2a50 +
 * 0xa24f0) -- the same function render.c draws the arrow with, so the
 * arrow on screen and the angle judged are one number.  DATA: the .wch +
 * .wcam reproduce the port's own mark+0x100 on 36 Lemon HARD and 57 Lemon
 * MASTER arrows to 0.006 deg (docs/evidence/m7_port_slides_*.txt,
 * game-rules.md 8.1 addendum).  Pure; no allocation. */
static float arrow_theta_deg(const Chart* c, const RenderCamKey* keys, u32 count, const WchNote* n)
{
	if (n->type == WCH_TYPE_SLIDE_HOLD && n->small >= 1) return slide_hold_hitlen_provisional(c, keys, count, n);
	return render_project_arrow_theta(keys, count, c->rail, c->rail_count, n);
}

float judge_arrow_theta_deg(const struct Chart* chart, const RenderCamKey* keys, u32 count, const WchNote* n)
{
	if (!chart || !chart->rail || chart->rail_count < 2 || !keys || !count || !n) return 0.0f;
	return arrow_theta_deg(chart, keys, count, n);
}

/* the track theta is computed with right now: the bound one, else the default keyframe */
static const RenderCamKey* cam_keys(u32* count)
{
	if (CAM.keys && CAM.count) { *count = CAM.count; return CAM.keys; }
	*count = 1;
	return render_cam_default_key();
}

/* A SLIDE input is a fresh direction press: the game requires a direction
 * button whose hold count is 1 this frame, not held two frames ago, and no
 * direction button held longer than 4 frames (func_333f0 0x3374c..0x33888).
 * InputSide has no per-button counts; dir_edge (a new direction, or one
 * turned by >= IN_DIR_EDGE_DEG) stands for the fresh press. */
static bool slide_fresh_input_provisional(const InputSide* in)
{
	return in->dir_edge;
}

/* func_301f0: a side that consumed a direction mark in another lane is
 * refused the direction marks of this lane while that lane's last-consumed
 * record stands.  For the DUAL SLIDE pair (lane 0 main, lane 1 partner) that
 * keeps one hand from taking both arrows; how long the record outlives the
 * consumption is unread (CMarkInformation+0x1e8/+0x200, aged at 0x2d3b4..
 * 0x2d424), so here it stands while the pair is pending. */
static bool dual_slide_side_lock_provisional(const JudgeMark* m, u32 side)
{
	const JudgeMark* o;
	if (m->pair == JUDGE_NO_PAIR) return false;
	o = &J.marks[m->pair];
	return o->sub[side].time != T_NONE && o->sub[side].graded;   /* this side already took the other arrow */
}

/* ------------------------------------------------------------------------ */
/* Queue and view helpers                                                   */
/* ------------------------------------------------------------------------ */

static void q_push(const JudgeMark* m, u8 result, u8 kind, s32 delta, u8 side)
{
	JudgeMarkView* v = &J.views[m->note];
	JudgeEvent* e;
	if (J.q_len >= JUDGE_QUEUE_CAP) { J.q_dropped++; return; }
	e = &J.q[(J.q_head + J.q_len) % JUDGE_QUEUE_CAP];
	J.q_len++;
	e->note = m->note;
	e->result = result;
	e->kind = kind;
	if (delta > 32767) delta = 32767;
	if (delta < -32768) delta = -32768;
	e->delta_ms = (s16)delta;
	e->side = side;
	e->adlib = m->adlib;

	v->result = result;
	v->kind = kind;
	v->delta_ms = (s16)delta;
	v->time_ms = J.now;
	J.last_time_ms = J.now;
	J.last_note = m->note;
	J.last_result = result;
	J.last_kind = kind;
	if (kind != JUDGE_KIND_TICK) {
		/* line 12 counters; an ad-lib MISS is not a MISS (game-rules.md 3.8),
		 * so the counter agrees with the score's counts[] */
		if (!(result == JUDGE_MISS && m->adlib) && result < JUDGE_RESULT_COUNT)
			J.counts[result]++;
	}
}

/* ------------------------------------------------------------------------ */
/* Sub-record transitions                                                   */
/* ------------------------------------------------------------------------ */

static s32 mark_t(const JudgeMark* m)
{
	return (s32)J.chart->notes[m->note].time_ms;   /* a partner shares its main note's time (chart-format.md 4.4) */
}

/* the classifier's or the hold judge's verdict on one side */
static void sub_judged(JudgeSub* s, u8 result, s32 now, s32 hit_t, s32 t)
{
	s32 d = hit_t - t;
	s->result = result;
	s->time = now;
	if (d > 32767) d = 32767;
	if (d < -32768) d = -32768;
	s->delta = (s16)d;
	s->graded = 1;
}

/* the handler's timeout: sub.result = 0, sub.time = Now, hit_t untouched
 * (func_32fc0 0x332c0..0x332dc, func_308a0 0x30b04, func_30c50 0x310e0, ...) */
static void sub_timeout(JudgeSub* s, s32 now)
{
	s->result = JUDGE_MISS;
	s->time = now;
	s->delta = 0;
	s->graded = 0;
}

/* the 66 ms rule's stamp of a side that never pressed (0x34a58..0x34ab0:
 * time = Now, result 0, hit_t = -2) or the min-fold's stamp of every
 * unjudged side (0x34910..0x34924) */
static void sub_stamp(JudgeSub* s, s32 now, bool mark_hit)
{
	s->result = JUDGE_MISS;
	s->time = now;
	s->delta = 0;
	s->graded = 0;
	if (mark_hit) s->hit_t = T_STAMP;
}

/* func_34130 on [held_from, held_to] of a sustained mark, then sub.time = Now */
static void sub_grade_hold(const JudgeMark* m, JudgeSub* s, s32 now, s32 held_from, s32 held_to)
{
	s32 t = mark_t(m);
	s32 from = held_from > t ? held_from : t;                 /* max(held_from, start) 0x34154..0x3417c */
	s32 to   = held_to < m->w.end ? held_to : m->w.end;       /* min(held_to, end) */
	s->held_to = held_to;
	sub_judged(s, (u8)judge_classify_hold(J.cfg, to - from, m->w.end - t), now, held_from, t);
}

/* ------------------------------------------------------------------------ */
/* Per-side handlers (game-rules.md 3.3 step 2 dispatch, 8.2-8.4)            */
/* return 1 = the game's "consumed" (ends the side's scan)                    */
/* ------------------------------------------------------------------------ */

/* func_32fc0 (HIT / CRITICAL / AD-LIB; types 7, 8 share the handler) */
static int press_handler(JudgeMark* m, u32 side, const InputSide* in, s32 now)
{
	JudgeSub* s = &m->sub[side];
	s32 t = mark_t(m);
	s32 W;
	if (m->w.end <= now) { sub_timeout(s, now); return 0; }   /* 0x331e0..0x332dc */
	if (!in->down) return 0;                                   /* the side's button has no edge this frame (0x3321c..0x33238) */
	if (now < m->w.start) return 0;                            /* early press IGNORED, not consumed (0x3326c..0x33284) */
	W = (t < now) ? (m->w.end - t) : (t - m->w.start);         /* W = |edge - t|, edge = end if t < now (late) else start (0x33ae0..0x33af4) */
	s->hit_t = s->hit_t2 = now;                                /* 0x33248 */
	sub_judged(s, (u8)judge_classify_tap(J.cfg, now - t, W), now, now, t);
	return 1;
}

/* func_308a0 (SLIDE) with the stick helper func_333f0 in fresh mode (arg7 = 0) */
static int slide_handler(JudgeMark* m, u32 side, const InputSide* in, s32 now)
{
	JudgeSub* s = &m->sub[side];
	s32 t = mark_t(m);
	s32 W;
	if (m->w.end <= now) { sub_timeout(s, now); return 0; }                     /* 0x30ac4..0x30b20 */
	if (dual_slide_side_lock_provisional(m, side)) return 0;                     /* func_301f0 at 0x334b4 */
	if (!slide_fresh_input_provisional(in)) return 0;                            /* 0x3387c: a fresh press, nothing held > 4 frames */
	if (!judge_slide_dir_match(in->dir_deg, m->theta_deg, false, true)) return 0;
	s->hit_t = s->hit_t2 = now;                                                  /* 0x30b4c, before the window test */
	if (now < m->w.start) return 0;                                              /* early: recorded, not judged (0x30b9c) */
	W = (t < now) ? (m->w.end - t) : (t - m->w.start);                           /* 154 at retail */
	sub_judged(s, (u8)judge_classify_tap(J.cfg, now - t, W), now, now, t);
	return 1;
}

/* func_30c50 (HOLD; DUAL HOLD's func_32e10 calls it and adds the cut below).
 * hit_t == T_NONE: not started on this side -- a timeout stamps it, a press
 * edge starts it whether or not `start` has passed (0x31034..0x31084, the
 * early press is recorded and judged from max(hit_t, t)); the start returns
 * 0.  Started: the button held resets the safe-frame counter, a dropped
 * frame counts it down, and at 0 the side is judged on [hit_t, Now]
 * (0x30dec..0x30f10, 0x31200..0x31230); the end passing while held judges
 * [hit_t, end] (0x30f14..0x30fb0).  The mute-point branch at 0x30f7c is dead
 * for any Mute value above 38.8 ms (game-rules.md 8.2). */
static int hold_handler(JudgeMark* m, u32 side, const InputSide* in, s32 now)
{
	JudgeSub* s = &m->sub[side];
	if (s->hit_t == T_NONE) {
		if (m->w.end <= now) { sub_timeout(s, now); return 0; }
		if (!in->down) return 0;
		s->hit_t = s->hit_t2 = now;
		s->counter = (s8)J.cfg->hold_safe_frame;
		return 0;
	}
	if (in->held) {
		s->counter = (s8)J.cfg->hold_safe_frame;
	} else if (s->counter > 0) {
		s->counter--;
	} else if (m->w.end >= s->hit_t) {
		sub_grade_hold(m, s, now, s->hit_t, now);            /* released */
		return s->result != JUDGE_MISS;
	}
	if (m->w.end <= now) {
		sub_grade_hold(m, s, now, s->hit_t, m->w.end);       /* the hold's end passed while held */
		return s->result != JUDGE_MISS;
	}
	return 0;
}

/* func_32e10 (DUAL HOLD): the HOLD handler for this side, then, when the
 * other side is already judged, this side is judged at once on [hit_t, Now]
 * (0x32f14..0x32fbc; a side that never pressed gets result 0). */
static int dual_hold_handler(JudgeMark* m, u32 side, const InputSide* in, s32 now)
{
	JudgeSub* s = &m->sub[side];
	int r = hold_handler(m, side, in, now);
	if (s->time == T_NONE && m->sub[side ^ 1].time != T_NONE) {
		if (s->hit_t != T_NONE && s->hit_t != T_STAMP) sub_grade_hold(m, s, now, s->hit_t, now);
		else sub_stamp(s, now, false);
	}
	return r;
}

/* the SCRATCH priority tables (func_31520 0x319ec..0x31bb4): after an input
 * in direction `last`, the next accepted edge is the first of these */
static u8 scratch_pick(u8 edges, u8 last)
{
	static const u8 order[5][4] = {
		{ DIR_LEFT, DIR_RIGHT, DIR_UP, DIR_DOWN },     /* start (0x3195c..0x31de8) */
		{ DIR_RIGHT, DIR_DOWN, DIR_LEFT, DIR_NONE },   /* after UP */
		{ DIR_LEFT, DIR_UP, DIR_RIGHT, DIR_NONE },     /* after DOWN */
		{ DIR_UP, DIR_RIGHT, DIR_DOWN, DIR_NONE },     /* after LEFT */
		{ DIR_DOWN, DIR_LEFT, DIR_UP, DIR_NONE },      /* after RIGHT */
	};
	static const u8 bit_of[5] = { 0, BIT_UP, BIT_DOWN, BIT_LEFT, BIT_RIGHT };
	int i;
	for (i = 0; i < 4; i++) {
		u8 d = order[last][i];
		if (d != DIR_NONE && (edges & bit_of[d])) return d;
	}
	return DIR_NONE;
}

/* func_31520 (SCRATCH).  An input is an EDGE on one of the side's four
 * direction bits (0x316dc..0x31734); the run starts on any of them and is
 * extended by an edge on a direction other than the last accepted one
 * (0x319b0..0x31bc8), hit_t2 = its time.  A gap over ScratchEnableTime since
 * the last input judges [hit_t, hit_t2] (0x3177c..0x317ec); the end passing
 * judges [hit_t, end] (0x31bd4..0x31c74).  An input before `start` records
 * hit_t but no direction marker, so nothing can extend it (0x31958). */
static int scratch_handler(JudgeMark* m, u32 side, s32 now)
{
	JudgeSub* s = &m->sub[side];
	u8 edges = (u8)(J.dir_bits[side] & ~J.dir_prev[side]);
	if (s->hit_t == T_NONE) {
		if (m->w.end <= now) { sub_timeout(s, now); return 0; }
		if (!edges) return 0;
		s->hit_t = s->hit_t2 = now;
		if (now < m->w.start) return 0;
		s->last_dir = scratch_pick(edges, DIR_NONE);
		return 0;
	}
	if (now - s->hit_t2 > J.cfg->scratch_enable_time_ms) {
		sub_grade_hold(m, s, now, s->hit_t, s->hit_t2);
		return s->result != JUDGE_MISS;
	}
	if (s->last_dir != DIR_NONE && edges) {
		u8 d = scratch_pick(edges, s->last_dir);
		if (d != DIR_NONE) { s->hit_t2 = now; s->last_dir = d; }
	}
	if (m->w.end <= now) {
		sub_grade_hold(m, s, now, s->hit_t, m->w.end);
		return s->result != JUDGE_MISS;
	}
	return 0;
}

/* func_31e50 (BEAT).  An input is a press EDGE on the side's button
 * (0x31fe8); the LAST press of either side lives in side 0's hit_t2
 * (0x32014..0x32020, 0x32238..0x3224c), so both hands feed one cadence.  A
 * gap over BeatEnableTime since that last press judges [hit_t, last]
 * (0x32054..0x320b8); the end passing judges [hit_t, end] (0x32284..0x32344).
 * A press before `start` on side 1 records hit_t without touching the shared
 * time (0x32234 -> 0x32250), so that side judges MISS a frame later unless
 * another press follows at once (game-rules.md 8.4). */
static int beat_handler(JudgeMark* m, u32 side, const InputSide* in, s32 now)
{
	JudgeSub* s = &m->sub[side];
	JudgeSub* shared = &m->sub[IN_SIDE_LEFT];
	s32 last;
	if (s->hit_t == T_NONE) {
		if (m->w.end <= now) { sub_timeout(s, now); return 0; }
		if (!in->down) return 0;
		s->hit_t = s->hit_t2 = now;
		if (now < m->w.start) return 0;
		if (shared->hit_t2 == T_NONE || shared->hit_t2 < now) shared->hit_t2 = now;
		return 0;
	}
	if (in->down && (shared->hit_t2 == T_NONE || shared->hit_t2 < now)) shared->hit_t2 = now;
	last = (shared->hit_t2 == T_NONE) ? -1 : shared->hit_t2;   /* the game's -1: an unset shared time judges the side MISS */
	s->hit_t2 = last;
	if (now - last > J.cfg->beat_enable_time_ms) {
		sub_grade_hold(m, s, now, s->hit_t, last);
		return s->result != JUDGE_MISS;
	}
	if (m->w.end <= now) {
		sub_grade_hold(m, s, now, s->hit_t, m->w.end);
		return s->result != JUDGE_MISS;
	}
	return 0;
}

/* func_32630 (SLIDE HOLD): starts like a SLIDE (func_333f0 in fresh mode,
 * 0x32a50..0x32b04, the early input recorded), then each frame the stick
 * must still match in held mode (arg7 = 1: a direction held, within one
 * sector of theta, 0x327c8..0x3282c) or the SlideHoldSafeFrame counter runs
 * down to a release judged on [hit_t, Now] (0x328b8..0x329a8); the end
 * passing judges [hit_t, end] (0x328e0..0x329f0). */
static int slide_hold_handler(JudgeMark* m, u32 side, const InputSide* in, s32 now)
{
	JudgeSub* s = &m->sub[side];
	if (s->hit_t == T_NONE) {
		if (m->w.end <= now) { sub_timeout(s, now); return 0; }
		if (!slide_fresh_input_provisional(in)) return 0;
		if (!judge_slide_dir_match(in->dir_deg, m->theta_deg, false, true)) return 0;
		s->hit_t = s->hit_t2 = now;
		s->counter = (s8)J.cfg->slide_hold_safe_frame;
		return 0;
	}
	if (in->dir_valid && judge_slide_dir_match(in->dir_deg, m->theta_deg, true, in->dir_edge)) {
		s->counter = (s8)J.cfg->slide_hold_safe_frame;
	} else if (s->counter > 0) {
		s->counter--;
	} else if (m->w.end >= s->hit_t) {
		sub_grade_hold(m, s, now, s->hit_t, now);
		return s->result != JUDGE_MISS;
	}
	if (m->w.end <= now) {
		sub_grade_hold(m, s, now, s->hit_t, m->w.end);
		return s->result != JUDGE_MISS;
	}
	return 0;
}

/* CheckHitMarkDevice = func_2e190: dispatch by type (0x2e224..0x2e284) */
static int dispatch(JudgeMark* m, u32 side, const InputSide* in, s32 now)
{
	switch (m->type) {
	case WCH_TYPE_SLIDE:      return slide_handler(m, side, in, now);
	case WCH_TYPE_HOLD:       return hold_handler(m, side, in, now);
	case WCH_TYPE_SCRATCH:    return scratch_handler(m, side, now);
	case WCH_TYPE_BEAT:       return beat_handler(m, side, in, now);
	case WCH_TYPE_SLIDE_HOLD: return slide_hold_handler(m, side, in, now);
	case WCH_TYPE_DUAL_HOLD:  return dual_hold_handler(m, side, in, now);
	default:                  return press_handler(m, side, in, now);   /* 1, 7, 8, 9 (+ AD-LIB) */
	}
}

/* ------------------------------------------------------------------------ */
/* Ticks (game-rules.md 4.2): boundary k at tick_start + 100 k, credited     */
/* when the mark was held across it                                          */
/* ------------------------------------------------------------------------ */

static bool side_holds_at(const JudgeSub* s, s32 at)
{
	if (s->hit_t == T_NONE || s->hit_t == T_STAMP || s->hit_t > at) return false;
	if (s->time == T_NONE) return true;                       /* the run is alive */
	return s->graded && s->held_to >= at;                     /* judged: up to where it was held */
}

static bool mark_held_at(const JudgeMark* m, s32 at)
{
	bool a = side_holds_at(&m->sub[IN_SIDE_LEFT], at);
	bool b = side_holds_at(&m->sub[IN_SIDE_RIGHT], at);
	return m->fold_min ? (a && b) : (a || b);
}

static void credit_ticks(JudgeMark* m, s32 upto)
{
	while (m->ticks_passed < m->ticks_total) {
		s32 b = m->w.tick_start + JUDGE_TICK_MS * (s32)(m->ticks_passed + 1);
		u8 side;
		if (b > upto) break;
		m->ticks_passed++;
		if (!mark_held_at(m, b)) continue;      /* a boundary passed while not held is lost */
		m->ticks_done++;
		J.views[m->note].ticks_done = (u8)(m->ticks_done > 255 ? 255 : m->ticks_done);
		side = m->fold_min ? JUDGE_SIDE_BOTH
		     : (side_holds_at(&m->sub[IN_SIDE_LEFT], b) ? IN_SIDE_LEFT : IN_SIDE_RIGHT);
		q_push(m, JUDGE_GREAT, JUDGE_KIND_TICK, 0, side);
	}
}

/* ------------------------------------------------------------------------ */
/* Fold across sides (func_345b0 / func_35100, game-rules.md 3.5, 8.5)       */
/* ------------------------------------------------------------------------ */

static void mark_finalize(JudgeMark* m, u8 result, u8 kind, s32 delta, u8 side)
{
	m->final = 1;
	J.views[m->note].open = 0;
	J.views[m->note].held = 0;
	q_push(m, result, kind, delta, side);
}

/* func_35100 over the judged sides: mode 0 = min, mode 1 = max; emits the
 * mark's one event.  Kind: JUDGE when the deciding side was graded
 * (classifier or hold judge, even to MISS), MISS when it was stamped. */
static void fold_finalize(JudgeMark* m)
{
	const JudgeSub* a = &m->sub[IN_SIDE_LEFT];
	const JudgeSub* b = &m->sub[IN_SIDE_RIGHT];
	int ja = a->time != T_NONE, jb = b->time != T_NONE;
	const JudgeSub* dec;
	u8 side;
	if (m->fold_min) {
		if (ja && jb) dec = (b->result < a->result) ? b : a;
		else dec = ja ? a : b;
		side = JUDGE_SIDE_BOTH;
	} else {
		if (ja && jb) dec = (b->result > a->result) ? b : a;
		else dec = ja ? a : b;
		side = (u8)(dec == a ? IN_SIDE_LEFT : IN_SIDE_RIGHT);
	}
	{
		u8 res = (dec->time != T_NONE) ? dec->result : JUDGE_MISS;
		u8 kind = (res == JUDGE_MISS && !dec->graded) ? JUDGE_KIND_MISS : JUDGE_KIND_JUDGE;
		int i;
		/* the item's judge override (game-rules.md 3.4; boot/item.dat).  Inert
		 * for Item = none (the oracle's default), so the C engine still equals
		 * the Python model there.  JUST / IMPOSSIBLE: every result but GREAT
		 * becomes a MISS.  SAFE / SUPER SAFE: the first 10 / 20 MISSes of the
		 * song become GOODs (an ad-lib MISS is not a MISS, 3.8). */
		/* JUST first (per side in the game, the same on the fold), then SAFE, which can turn
		 * JUST's MISS back into a GOOD (UGCC docs/items.md 3; func_345b0 0x346ec..0x347d8) */
		if (J.just) {
			if (res != JUDGE_GREAT) res = JUDGE_MISS;
		}
		if ((J.item == ITEM_SAFE || J.item == ITEM_SUPERSAFE) &&
		           res == JUDGE_MISS && !m->adlib && J.safe_left > 0) {
			J.safe_left--;
			res = JUDGE_GOOD;
			kind = JUDGE_KIND_JUDGE;
		}
		/* BREAK: each MISS (not an ad-lib's) counts down from 10 (0x34720..0x34738) */
		if (J.item == ITEM_BREAK && res == JUDGE_MISS && !m->adlib && J.break_left > 0) J.break_left--;
		/* func_35100 0x35270..0x352c0: every side still unjudged is stamped
		 * {result 0, time = the mark's} so the side's cursor moves on (8.1) */
		for (i = 0; i < IN_SIDES; i++)
			if (m->sub[i].time == T_NONE) sub_stamp(&m->sub[i], J.now, false);
		mark_finalize(m, res, kind, dec->delta, side);
	}
}

/* func_345b0 for one mark at Now (game-rules.md 8.5); `force` = judge_finish */
static void fold_mark(JudgeMark* m, s32 now, bool force)
{
	JudgeSub* a = &m->sub[IN_SIDE_LEFT];
	JudgeSub* b = &m->sub[IN_SIDE_RIGHT];
	int ja, jb, any_miss, i;
	s32 earliest_hit = T_NONE;

	if (force && m->sustained) credit_ticks(m, now < m->w.end ? now : m->w.end);
	if (force) {
		s32 to = now < m->w.end ? now : m->w.end;
		for (i = 0; i < IN_SIDES; i++) {
			JudgeSub* s = &m->sub[i];
			if (s->time != T_NONE) continue;
			if (m->sustained && s->hit_t != T_NONE && s->hit_t != T_STAMP) sub_grade_hold(m, s, now, s->hit_t, to);
			else sub_stamp(s, now, false);
		}
		fold_finalize(m);
		return;
	}

	ja = a->time != T_NONE;
	jb = b->time != T_NONE;
	any_miss = (ja && a->result == JUDGE_MISS) || (jb && b->result == JUDGE_MISS);
	for (i = 0; i < IN_SIDES; i++) {
		s32 h = m->sub[i].hit_t;
		if (h != T_NONE && h != T_STAMP && (earliest_hit == T_NONE || h < earliest_hit)) earliest_hit = h;
	}
	if (ja && jb) { fold_finalize(m); return; }                         /* all judged: 0x34950 */
	if (m->fold_min && any_miss) {                                      /* 0x34900..0x34944: a MISS on a min type stamps the rest */
		if (!ja) sub_stamp(a, now, false);
		if (!jb) sub_stamp(b, now, false);
		fold_finalize(m);
		return;
	}
	if (m->fold_min || m->wait_other) {                                 /* 0x34a1c..0x34a3c: the min types and mask 0x418 */
		if (earliest_hit == T_NONE) return;                             /* 0x34a40: no press yet */
		if (earliest_hit + CFG_DUAL_SIDE_WINDOW_MS > now) return;       /* 0x34a44..0x34a4c: first press + 66 > Now -> wait */
		for (i = 0; i < IN_SIDES; i++) {                                /* 0x34a58..0x34ab0: stamp the sides that never pressed */
			JudgeSub* s = &m->sub[i];
			if (s->hit_t == T_NONE && s->time == T_NONE) sub_stamp(s, now, true);
		}
		return;                                                         /* folded on a later call, once every side is judged */
	}
	if (!ja && !jb) return;                                             /* 0x34ab8: nothing judged yet */
	fold_finalize(m);                                                   /* 0x34ac0..0x34ad0: max over the judged sides, now */
}

/* ------------------------------------------------------------------------ */
/* Init / free                                                              */
/* ------------------------------------------------------------------------ */

static void marks_set_theta(void);

static void mark_setup(JudgeMark* m, u16 note, u16 pair, bool is_partner)
{
	const WchNote* n = is_partner ? &J.chart->dual[J.chart->notes[note].dual] : &J.chart->notes[note];
	memset(m, 0, sizeof *m);
	if (J.chart->orig_type) {
		/* a chart item changed the type: the window is the chart's own type's (UGCC items.c) */
		WchNote w = J.chart->notes[note];
		w.type = J.chart->orig_type[note];
		judge_window_for(J.cfg, &w, &m->w);
	} else {
		judge_window_for(J.cfg, &J.chart->notes[note], &m->w);   /* a partner shares its main note's window (same time, type 2) */
	}
	m->note = note;
	m->pair = pair;
	m->is_partner = is_partner;
	m->type = n->type;
	m->adlib = n->flags != 0;
	m->sustained = (n->cls & WCH_CLS_SUSTAINED) != 0;
	m->direction = (n->cls & WCH_CLS_DIRECTION) != 0;
	m->theta_deg = 0.0f;                                      /* set by marks_set_theta once every mark exists */
	/* func_4be00: CRITICAL and DUAL HOLD fold by min */
	m->fold_min = (n->type == WCH_TYPE_CRITICAL || n->type == WCH_TYPE_DUAL_HOLD);
	/* the 66 ms rule: mask 0x418 = types 3, 4, 10 wait for the other side in mode 1 (0x34a24..0x34a3c) */
	m->wait_other = (n->type == WCH_TYPE_HOLD || n->type == WCH_TYPE_SCRATCH || n->type == WCH_TYPE_SLIDE_HOLD);
	if (m->sustained) {
		s32 ticks = (m->w.end - m->w.tick_start) / JUDGE_TICK_MS;   /* 4.1: max(0, int((end - int(start')) / 100)) */
		if (ticks < 0) ticks = 0;
		if (ticks > 65535) ticks = 65535;
		m->ticks_total = (u16)ticks;
	}
	{
		int i;
		for (i = 0; i < IN_SIDES; i++) {
			JudgeSub* s = &m->sub[i];
			s->time = T_NONE; s->hit_t = T_NONE; s->hit_t2 = T_NONE; s->held_to = T_NONE;
			s->result = JUDGE_NONE;
		}
	}
	/* UNKNOWN fallback: type 6 is never judged -- final from the start, no event */
	if (n->type == WCH_TYPE_6) m->final = 1;
}

static void free_marks(void)
{
	free(J.marks);
	J.marks = NULL;
	J.views = NULL;
	J.count = 0;
	J.total = 0;
	J.chart = NULL;
}

bool judge_init(const struct Chart* chart, const struct Config* config)
{
	u32 i, k;
	free_marks();                          /* not judge_free: a track bound before judge_init stays bound */
	memset(&J, 0, sizeof J);
	J.chart = chart;
	J.cfg = config;
	J.item = (config && config->item >= 0 && config->item < ITEM_COUNT) ? (u8)config->item : 0;
	J.safe_left = (J.item == ITEM_SAFE) ? 10u : (J.item == ITEM_SUPERSAFE) ? 20u : 0u;   /* boot/item.dat's descriptions */
	{
		u32 tog = config ? (u32)config->item_toggles : 0u;
		J.just = (J.item == ITEM_JUST || J.item == ITEM_IMPOSSIBLE || (tog & ((1u << ITEM_JUST) | (1u << ITEM_IMPOSSIBLE)))) ? 1u : 0u;
	}
	J.break_left = (J.item == ITEM_BREAK) ? 10u : 0u;                                        /* the 10th MISS cuts the play (func_2a4f0) */
	J.count = chart->note_count;
	J.total = chart->note_count;
	for (i = 0; i < chart->note_count; i++) {
		const WchNote* n = &chart->notes[i];
		if (n->type == WCH_TYPE_SLIDE && n->dual != WCH_DUAL_NONE && n->dual < chart->dual_count) J.total++;
	}
	if (J.total) {
		size_t sz = J.total * sizeof(JudgeMark) + J.count * sizeof(JudgeMarkView);
		u8* mem = (u8*)malloc(sz);
		if (!mem) { J.count = J.total = 0; return false; }
		J.marks = (JudgeMark*)mem;
		J.views = (JudgeMarkView*)(mem + J.total * sizeof(JudgeMark));
	}
	k = J.count;
	for (i = 0; i < J.count; i++) {
		JudgeMarkView* v = &J.views[i];
		const WchNote* n = &chart->notes[i];
		bool has_partner = (n->type == WCH_TYPE_SLIDE && n->dual != WCH_DUAL_NONE && n->dual < chart->dual_count);
		mark_setup(&J.marks[i], (u16)i, has_partner ? (u16)k : JUDGE_NO_PAIR, false);
		if (has_partner) { mark_setup(&J.marks[k], (u16)i, (u16)i, true); k++; }
		v->result = JUDGE_NONE;
		v->kind = 0;
		v->delta_ms = 0;
		v->time_ms = INT32_MIN;
		v->ticks_done = 0;
		v->ticks_total = (u8)(J.marks[i].ticks_total > 255 ? 255 : J.marks[i].ticks_total);
		v->open = 0;
		v->held = 0;
	}
	J.first_open = 0;
	while (J.first_open < J.count && J.marks[J.first_open].final) J.first_open++;
	J.last_time_ms = INT32_MIN;
	marks_set_theta();
	return true;
}

/* the per-mark note record: the main note, or the slot-1 partner */
static const WchNote* mark_note(const JudgeMark* m)
{
	const WchNote* n = &J.chart->notes[m->note];
	return m->is_partner ? &J.chart->dual[n->dual] : n;
}

/* theta of every direction mark (main notes and partners) with the track in
 * force -- the once-per-mark pass of func_4f4c0 0x50a54..0x50b4c */
static void marks_set_theta(void)
{
	u32 i, count;
	const RenderCamKey* keys = cam_keys(&count);
	if (!J.marks || !J.chart || !J.chart->rail || J.chart->rail_count < 2) return;
	for (i = 0; i < J.total; i++) {
		JudgeMark* m = &J.marks[i];
		m->theta_deg = m->direction ? arrow_theta_deg(J.chart, keys, count, mark_note(m)) : 0.0f;
	}
}

void judge_set_camera_track(const RenderCamKey* keys, u32 count)
{
	if (keys && count) { CAM.keys = keys; CAM.count = count; }
	else { CAM.keys = NULL; CAM.count = 0; }
	marks_set_theta();
}

float judge_slide_theta_deg(const WchNote* n)
{
	const Chart* c = J.chart;
	if (!c || !J.marks || !n) return NAN;
	if (n >= c->notes && n < c->notes + c->note_count) {
		u32 i = (u32)(n - c->notes);
		return J.marks[i].theta_deg;
	}
	if (c->dual && n >= c->dual && n < c->dual + c->dual_count) {
		/* a partner: the mark whose main note names this slot-1 record */
		u32 i = n->dual;
		if (i < c->note_count && J.marks[i].pair != JUDGE_NO_PAIR) return J.marks[J.marks[i].pair].theta_deg;
	}
	return NAN;
}

void judge_free(void)
{
	free_marks();
	CAM.keys = NULL;                       /* the next song binds its own track (a stale pointer would outlive render.c's) */
	CAM.count = 0;
}

/* ------------------------------------------------------------------------ */
/* The frame                                                                */
/* ------------------------------------------------------------------------ */

/* index one past the last main mark whose lead < now (marks are time-ascending,
 * and lead is monotonic in t) */
static u32 open_limit(s32 now)
{
	u32 i = J.first_open;
	while (i < J.count && J.marks[i].w.lead < now) i++;
	return i;
}

static bool pair_final(const JudgeMark* m)
{
	return m->final && (m->pair == JUDGE_NO_PAIR || J.marks[m->pair].final);
}

/* The candidate list of func_2d9f0 (game-rules.md 8.1): ONE mark per lane --
 * the lane's cursor, i.e. its first mark that `side` has not judged
 * (sub[side].time < 0, 0x2ddf4..0x2de14; for the fold pass, side -1, its
 * first unresolved mark, 0x2de28..0x2de34) -- provided its candidate lead has
 * passed (0x2bd78 / 0x2c1c4); the marks are sorted by time (0x2df7c..0x2e028)
 * and then TRUNCATED: a later candidate survives only while its time is not
 * past the previous candidate's time, or its end for a sustained one
 * (0x2e034..0x2e138).  With the main lane and the DUAL SLIDE partner lane
 * that is at most two marks, so the list is built in place.  Returns the
 * count; out[] is in time order, the main note before its partner. */
static u32 candidates(u32 side, s32 now, JudgeMark** out)
{
	JudgeMark* lane[2] = { NULL, NULL };
	u32 i, n = 0;
	/* lane 0: the main notes; lane 1: the partners, in main-note order */
	for (i = J.first_open; i < J.count; i++) {
		JudgeMark* m = &J.marks[i];
		if (m->final) continue;
		if (side < IN_SIDES ? m->sub[side].time != T_NONE : 0) continue;
		if (m->w.lead < now) lane[0] = m;
		break;
	}
	for (i = J.first_open; i < J.count; i++) {
		JudgeMark* m = &J.marks[i];
		JudgeMark* pm;
		if (m->pair == JUDGE_NO_PAIR) continue;
		pm = &J.marks[m->pair];
		if (pm->final) continue;
		if (side < IN_SIDES ? pm->sub[side].time != T_NONE : 0) continue;
		if (pm->w.lead < now) lane[1] = pm;
		break;
	}
	if (lane[0]) out[n++] = lane[0];
	if (lane[1]) {
		if (n && mark_t(lane[1]) < mark_t(lane[0])) { out[1] = out[0]; out[0] = lane[1]; n = 2; }
		else out[n++] = lane[1];
	}
	if (n == 2) {
		const JudgeMark* first = out[0];
		s32 limit = first->sustained ? first->w.end : mark_t(first);
		if (mark_t(out[1]) > limit) n = 1;
	}
	return n;
}

/* func_2b820's per-side candidate loop: side 0 from the earliest candidate
 * up, side 1 from the latest down (0x2bc80..0x2bc9c: the start index is 0 or
 * count - 1 and the step +1 or -1 by the side); the first handler that
 * returns 1 ends the side's scan (0x2bdcc, 0x2bf60..0x2bf68) */
static void scan_side(u32 side, const InputSide* in, s32 now)
{
	JudgeMark* c[2];
	u32 n = candidates(side, now, c);
	u32 k;
	if (n > J.scanned_max) J.scanned_max = n;
	for (k = 0; k < n; k++) {
		JudgeMark* m = c[side == IN_SIDE_LEFT ? k : n - 1 - k];
		if (dispatch(m, side, in, now)) break;
	}
}

void judge_update(s32 judge_time_ms, const InputFrame* in)
{
	s32 now = judge_time_ms;
	u32 i, lim, side;
	u32 open = 0;
	if (!J.marks && J.count) return;
	/* time never goes back (clamp); a repeated time re-runs the input handling at
	 * the same instant -- every pass below is idempotent at a fixed now (boundaries
	 * already passed, marks already final), so an edge is never dropped */
	if (J.have_now && now < J.now) now = J.now;
	J.now = now;
	J.have_now = true;

	/* this frame's digital direction bits of each side (the game's four
	 * direction buttons; a diagonal is two of them) and their edges */
	for (side = 0; side < IN_SIDES; side++) {
		const InputSide* is = &in->side[side];
		J.dir_bits[side] = is->dir_valid ? sector_bits(judge_dir_sector(is->dir_deg)) : 0u;
	}

	lim = open_limit(now);

	/* the two scans (3.3), side 0 then side 1 (the side loop of 0x2bc3c..0x2c034) */
	for (side = 0; side < IN_SIDES; side++)
		scan_side(side, &in->side[side], now);

	/* ticks of every open sustained mark, by time (4.2) */
	for (i = J.first_open; i < lim; i++) {
		JudgeMark* m = &J.marks[i];
		if (!m->final && m->sustained) credit_ticks(m, now < m->w.end ? now : m->w.end);
	}

	/* the fold pass (0x2c0d8..0x2c1e4, func_2e730 -> func_345b0): the first
	 * unresolved mark of each lane, in time order -- the 66 ms rule and the
	 * folds; a later mark judged on one side resolves once the marks before
	 * it have (8.1) */
	{
		JudgeMark* c[2];
		u32 n = candidates(IN_SIDES, now, c), k;
		for (k = 0; k < n; k++) fold_mark(c[k], now, false);
	}

	/* the game's lane record of a live sustained run (JudgeView.sustain_active,
	 * judge.h): counted BEFORE first_open moves past this frame's finals, since
	 * a side judged or stamped this frame still counts this frame */
	J.sustain_active = 0;
	J.sustain_type = 0;
	for (i = J.first_open; i < lim; i++) {
		const JudgeMark* m = &J.marks[i];
		bool live = false;
		if (!m->sustained) continue;
		for (side = 0; side < IN_SIDES; side++) {
			const JudgeSub* s = &m->sub[side];
			if (s->hit_t == T_NONE || s->hit_t == T_STAMP) continue;
			if (s->time == T_NONE || s->time == now) live = true;
		}
		if (!live) continue;
		J.sustain_active++;
		if (J.sustain_type == 0 || m->type < J.sustain_type) J.sustain_type = m->type;
	}

	/* bookkeeping: first_open, the view's open/held flags */
	while (J.first_open < J.count && pair_final(&J.marks[J.first_open])) J.first_open++;
	for (i = J.first_open; i < lim; i++) {
		JudgeMark* m = &J.marks[i];
		JudgeMarkView* v = &J.views[i];
		if (pair_final(m)) { v->open = 0; v->held = 0; continue; }
		v->open = 1;
		v->held = (u8)(side_holds_at(&m->sub[0], now) || side_holds_at(&m->sub[1], now));
		open++;
	}
	J.open = open;
	for (side = 0; side < IN_SIDES; side++) J.dir_prev[side] = J.dir_bits[side];
}

u32 judge_poll(JudgeEvent* out, u32 max)
{
	u32 n = 0;
	while (n < max && J.q_len) {
		out[n++] = J.q[J.q_head];
		J.q_head = (J.q_head + 1) % JUDGE_QUEUE_CAP;
		J.q_len--;
	}
	return n;
}

void judge_finish(s32 judge_time_ms)
{
	u32 i;
	if (!J.marks) return;
	if (!J.have_now || judge_time_ms > J.now) { J.now = judge_time_ms; J.have_now = true; }
	for (i = J.first_open; i < J.count; i++) {
		JudgeMark* m = &J.marks[i];
		if (!m->final) fold_mark(m, J.now, true);
		if (m->pair != JUDGE_NO_PAIR && !J.marks[m->pair].final) fold_mark(&J.marks[m->pair], J.now, true);
	}
	J.first_open = J.count;
	J.open = 0;
	J.sustain_active = 0;
	J.sustain_type = 0;
	for (i = 0; i < J.count; i++) { J.views[i].open = 0; J.views[i].held = 0; }
}

void judge_get_view(JudgeView* v)
{
	u32 i;
	memset(v, 0, sizeof *v);
	v->marks = J.views;
	v->count = J.count;
	for (i = 0; i < JUDGE_RESULT_COUNT; i++) v->counts[i] = J.counts[i];
	v->next_unjudged = J.first_open;
	v->open = J.open;
	v->scanned_max = J.scanned_max;
	v->last_time_ms = J.last_time_ms;
	v->last_note = J.last_note;
	v->last_result = J.last_result;
	v->last_kind = J.last_kind;
	v->sustain_active = J.sustain_active;
	v->sustain_type = J.sustain_type;
}

u32 judge_count(JudgeResult r)
{
	return ((u32)r < JUDGE_RESULT_COUNT) ? J.counts[r] : 0;
}

int judge_item(void) { return (int)J.item; }

int judge_item_left(void)
{
	if (J.item == ITEM_BREAK) return (int)J.break_left;
	return (J.item == ITEM_SAFE || J.item == ITEM_SUPERSAFE) ? (int)J.safe_left : -1;
}
