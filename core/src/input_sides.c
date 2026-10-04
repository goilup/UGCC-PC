/*
 * input_sides.c -- the platform-free half of wwp3ds src/input.c, for the
 * shared core: the side derivation (buttons + sticks -> the two InputSides
 * the judge reads) and the autoplay synthesiser.
 *
 * input_derive_sides() is the 3DS function unchanged (a replay recorded on
 * the 3DS derives the same sides here).  The autoplay is the 3DS one with its
 * frame counts turned into milliseconds, so it presses the same way at any
 * update rate: a PRESS is held UGCC_AP_PRESS_MS, a flick keeps its direction
 * UGCC_AP_DIR_MS (the 3DS's one frame and IN_AUTOPLAY_DIR_FRAMES frames at 60
 * Hz).  Everything else -- which side, the lead, the SCRATCH / BEAT cadence,
 * theta as the direction -- is the 3DS logic, with two UGCC fixes that make
 * 7,225 of the 7,226 official charts GREAT throughout (tools/test_all_charts_game.py;
 * GC4MAX's tellyour NORMAL keeps one COOL: its SCRATCH cannot be held 80 % and
 * let go in time for the DUAL HOLD inside it):
 *   - a SCRATCH or BEAT makes no new input from its own end on (the 3DS's
 *     ran on 8 ms past it, and the next mark took that last wiggle or press
 *     as its own, early: 16 GC4MAX charts lost a GOOD or a MISS to it);
 *   - a SCRATCH or HOLD with a mark inside it that needs both hands (a
 *     CRITICAL, a DUAL HOLD, a DUAL SLIDE) lets go early enough to be graded
 *     before it, as a player does (ap_cut): the lane is the sustained mark's
 *     until then.  It is graded on what was held; the ticks after are lost.
 */
#include <math.h>
#include <string.h>

#include "input_sides.h"
#include "judge.h"
#include "config.h"

#define IN_PI                3.14159265358979323846f
#define IN_AUTOPLAY_SLOTS    8
#define UGCC_AP_PRESS_MS     17    /* the 3DS: pressed on the trigger frame, released the next (one 60 Hz frame) */
#define UGCC_AP_DIR_MS       50    /* the 3DS: IN_AUTOPLAY_DIR_FRAMES (3) frames at 60 Hz */

/* ---- the mapping (wwp3ds input.c, PLAN.md 4.1) --------------------------- */

static float in_wrap_deg(float d)
{
	d = fmodf(d, 360.0f);
	if (d < 0.0f) d += 360.0f;
	return d;
}

/* smallest angle between two headings, 0..180 */
static float in_ang_dist(float a, float b)
{
	float d = fmodf(fabsf(a - b), 360.0f);
	return d > 180.0f ? 360.0f - d : d;
}

/* 0 = up, clockwise; +y = up (the 3DS circle pad), hence atan2(x, y) */
static float dir_provisional_deg_from_stick(s16 x, s16 y)
{
	return in_wrap_deg(atan2f((float)x, (float)y) * (180.0f / IN_PI));
}

static void in_stick_from_deg(float deg, s16* x, s16* y)
{
	float r = deg * (IN_PI / 180.0f);
	*x = (s16)lroundf(sinf(r) * (float)IN_STICK_RANGE);
	*y = (s16)lroundf(cosf(r) * (float)IN_STICK_RANGE);
}

/* 8-way digital direction of a side from its four direction bits (D-pad on
 * the LEFT; X up / B down / Y left / A right on the RIGHT) */
static bool in_digital_dir(u32 held, int side, float* deg)
{
	bool up, down, left, right;
	int vx, vy;
	static const float tab[3][3] = {
		{ 225.0f, 180.0f, 135.0f },
		{ 270.0f,   0.0f,  90.0f },
		{ 315.0f,   0.0f,  45.0f },
	};
	if (side == IN_SIDE_LEFT) {
		up = held & IN_KEY_DUP;   down = held & IN_KEY_DDOWN;
		left = held & IN_KEY_DLEFT; right = held & IN_KEY_DRIGHT;
	} else {
		up = held & IN_KEY_X;     down = held & IN_KEY_B;
		left = held & IN_KEY_Y;   right = held & IN_KEY_A;
	}
	vy = (up ? 1 : 0) - (down ? 1 : 0);
	vx = (right ? 1 : 0) - (left ? 1 : 0);
	if (vx == 0 && vy == 0) return false;
	*deg = tab[vy + 1][vx + 1];
	return true;
}

void input_derive_sides(InputFrame* out, u32 held, s16 cpad_x, s16 cpad_y,
                        s16 cstick_x, s16 cstick_y, const InputFrame* prev)
{
	u32 prev_held = prev ? prev->raw_held : 0;
	int side;
	out->raw_held = held;
	out->cpad_x = cpad_x;     out->cpad_y = cpad_y;
	out->cstick_x = cstick_x; out->cstick_y = cstick_y;
	for (side = 0; side < IN_SIDES; side++) {
		InputSide* s = &out->side[side];
		const InputSide* ps = prev ? &prev->side[side] : NULL;
		u32 mask = (side == IN_SIDE_LEFT) ? IN_LEFT_PRESS_MASK : IN_RIGHT_PRESS_MASK;
		u32 h = held & mask, ph = prev_held & mask;
		s16 sx = (side == IN_SIDE_LEFT) ? cpad_x : cstick_x;
		s16 sy = (side == IN_SIDE_LEFT) ? cpad_y : cstick_y;
		float deg = 0.0f;
		bool valid;
		s->held = (h != 0);
		s->down = ((h & ~ph) != 0);
		s->up   = (ph != 0 && h == 0);
		s->stick_x = sx;
		s->stick_y = sy;
		valid = in_digital_dir(held, side, &deg);
		if (!valid) {
			s32 r2 = (s32)sx * sx + (s32)sy * sy;
			if (r2 > (s32)IN_DEADZONE * IN_DEADZONE) {
				deg = dir_provisional_deg_from_stick(sx, sy);
				valid = true;
			}
		}
		s->dir_valid = valid;
		s->dir_deg = valid ? deg : 0.0f;
		s->dir_edge = valid && (!ps || !ps->dir_valid || in_ang_dist(deg, ps->dir_deg) >= IN_DIR_EDGE_DEG);
	}
	out->any_press_down = out->side[0].down || out->side[1].down;
	out->any_press_held = out->side[0].held || out->side[1].held;
}

void input_sides_from_state(InputFrame* out, const bool held[IN_SIDES], const bool dir_valid[IN_SIDES],
                            const float dir_deg[IN_SIDES], const InputFrame* prev)
{
	int sd;
	for (sd = 0; sd < IN_SIDES; sd++) {
		InputSide* s = &out->side[sd];
		const InputSide* ps = prev ? &prev->side[sd] : NULL;
		bool ph = ps ? ps->held : false;
		float deg = in_wrap_deg(dir_deg[sd]);
		s->held = held[sd];
		s->down = held[sd] && !ph;
		s->up = ph && !held[sd];
		s->dir_valid = dir_valid[sd];
		s->dir_deg = dir_valid[sd] ? deg : 0.0f;
		s->dir_edge = dir_valid[sd] && (!ps || !ps->dir_valid || in_ang_dist(deg, ps->dir_deg) >= IN_DIR_EDGE_DEG);
		if (dir_valid[sd]) in_stick_from_deg(deg, &s->stick_x, &s->stick_y);
		else { s->stick_x = 0; s->stick_y = 0; }
	}
	out->any_press_down = out->side[0].down || out->side[1].down;
	out->any_press_held = out->side[0].held || out->side[1].held;
}

/* ---- the autoplay (wwp3ds input.c ap_*, frame counts as time) -------------- */

typedef enum { AP_NONE = 0, AP_PRESS, AP_HOLD, AP_DIR, AP_DIR_HOLD, AP_SCRATCH, AP_BEAT } ApKind;

typedef struct {
	u8    kind, side, phase, started;
	s32   start_ms;   /* judge time the slot opened */
	s32   end_ms;     /* sustained kinds: release at */
	s32   mark_end_ms;   /* the mark's own end: SCRATCH and BEAT make no new input from it on */
	s32   cut_ms;        /* let go here, so the run is graded before a both-hands mark (ap_cut; INT32_MAX: no cut) */
	s32   next_ms;    /* SCRATCH / BEAT: next toggle */
	float deg;
} ApSlot;

static struct {
	const Chart* chart;
	u32    cursor;
	u8     next_side;
	ApSlot ap[IN_AUTOPLAY_SLOTS];
	u32    dropped;
} A;

static s32 ap_cadence_ms(u8 type)
{
	return (type == WCH_TYPE_SCRATCH) ? IN_AUTOPLAY_SCRATCH_MS : IN_AUTOPLAY_BEAT_MS;
}

void autoplay_begin(const Chart* chart, s32 from_judge_ms)
{
	memset(&A, 0, sizeof A);
	A.chart = chart;
	while (chart && A.cursor < chart->note_count && (s32)chart->notes[A.cursor].time_ms < from_judge_ms) A.cursor++;
	A.next_side = IN_SIDE_LEFT;
}

static ApSlot* ap_alloc(void)
{
	int i;
	for (i = 0; i < IN_AUTOPLAY_SLOTS; i++) if (A.ap[i].kind == AP_NONE) return &A.ap[i];
	A.dropped++;
	return NULL;
}

static bool ap_side_busy(int side)
{
	int i;
	for (i = 0; i < IN_AUTOPLAY_SLOTS; i++) if (A.ap[i].kind != AP_NONE && A.ap[i].side == side) return true;
	return false;
}

static u8 ap_pick_side(void)
{
	bool b0 = ap_side_busy(IN_SIDE_LEFT), b1 = ap_side_busy(IN_SIDE_RIGHT);
	u8 side = (b0 != b1) ? (b0 ? IN_SIDE_RIGHT : IN_SIDE_LEFT) : A.next_side;
	A.next_side = (u8)(side ^ 1);
	return side;
}

static ApSlot* ap_open(ApKind kind, u8 side, const WchNote* n, s32 t)
{
	ApSlot* s = ap_alloc();
	float th;
	if (!s) return NULL;
	memset(s, 0, sizeof *s);
	s->kind = (u8)kind;
	s->side = side;
	s->start_ms = t;
	th = (kind == AP_DIR || kind == AP_DIR_HOLD) ? judge_slide_theta_deg(n) : n->fB_deg;
	s->deg = in_wrap_deg(th == th ? th : n->fB_deg);
	s->end_ms = (s32)n->end_ms + IN_AUTOPLAY_LEAD_MS;
	s->mark_end_ms = (s32)n->end_ms;
	s->cut_ms = INT32_MAX;
	s->next_ms = t + ap_cadence_ms(n->type);
	if (kind == AP_SCRATCH) s->deg = 90.0f;
	return s;
}

/* A sustained mark holds its side's lane until it is graded, so a mark that needs both hands inside it
 * (a CRITICAL, a DUAL HOLD, a DUAL SLIDE) could not be taken: the slot lets go early enough for the run
 * to be graded first -- `gap` before that mark (a SCRATCH: ScratchEnableTime of no wiggle; a HOLD: a
 * release) -- what a player does; the run is graded on what was held (GREAT from 80 %). */
static void ap_cut(ApSlot* s, s32 gap)
{
	const Chart* c = A.chart;
	u32 i;
	for (i = A.cursor; i < c->note_count; i++) {
		const WchNote* n = &c->notes[i];
		s32 press = (s32)n->time_ms - IN_AUTOPLAY_LEAD_MS;
		if (press >= s->mark_end_ms) break;
		if (n->type == WCH_TYPE_CRITICAL || n->type == WCH_TYPE_DUAL_HOLD ||
		    (n->type == WCH_TYPE_SLIDE && n->dual != WCH_DUAL_NONE && n->dual < c->dual_count)) {
			s->cut_ms = press - gap;
			break;
		}
	}
}

static void ap_trigger(s32 t)
{
	const Chart* c = A.chart;
	while (A.cursor < c->note_count) {
		const WchNote* n = &c->notes[A.cursor];
		if ((s32)n->time_ms - IN_AUTOPLAY_LEAD_MS > t) break;
		A.cursor++;
		switch (n->type) {
		case WCH_TYPE_HIT: case WCH_TYPE_6: case WCH_TYPE_7: case WCH_TYPE_8:
			ap_open(AP_PRESS, ap_pick_side(), n, t); break;
		case WCH_TYPE_CRITICAL:
			ap_open(AP_PRESS, IN_SIDE_LEFT, n, t); ap_open(AP_PRESS, IN_SIDE_RIGHT, n, t); break;
		case WCH_TYPE_HOLD: {
			ApSlot* s = ap_open(AP_HOLD, ap_pick_side(), n, t);
			if (s) ap_cut(s, 1);
			break;
		}
		case WCH_TYPE_DUAL_HOLD: {
			ApSlot* a = ap_open(AP_HOLD, IN_SIDE_LEFT, n, t), *b = ap_open(AP_HOLD, IN_SIDE_RIGHT, n, t);
			if (a) ap_cut(a, 1);
			if (b) ap_cut(b, 1);
			break;
		}
		case WCH_TYPE_SLIDE:
			if (n->dual != WCH_DUAL_NONE && n->dual < c->dual_count) {
				ap_open(AP_DIR, IN_SIDE_LEFT, n, t);
				ap_open(AP_DIR, IN_SIDE_RIGHT, &c->dual[n->dual], t);
			} else {
				ap_open(AP_DIR, ap_pick_side(), n, t);
			}
			break;
		case WCH_TYPE_SLIDE_HOLD: {
			ApSlot* s = ap_open(AP_DIR_HOLD, ap_pick_side(), n, t);
			if (s) ap_cut(s, 1);
			break;
		}
		case WCH_TYPE_SCRATCH: {
			ApSlot* s = ap_open(AP_SCRATCH, ap_pick_side(), n, t);
			if (s) ap_cut(s, CFG_SCRATCH_ENABLE_TIME_MS + 2);
			break;
		}
		case WCH_TYPE_BEAT:
			ap_open(AP_BEAT, ap_pick_side(), n, t); break;
		default: break;
		}
	}
}

void autoplay_input(s32 t, InputFrame* out, const InputFrame* prev)
{
	bool pressing[IN_SIDES] = { false, false }, edge[IN_SIDES] = { false, false };
	bool dvalid[IN_SIDES] = { false, false }, dedge[IN_SIDES] = { false, false };
	float ddeg[IN_SIDES] = { 0.0f, 0.0f };
	int i, sd;
	if (!A.chart) return;
	ap_trigger(t);
	for (i = 0; i < IN_AUTOPLAY_SLOTS; i++) {
		ApSlot* s = &A.ap[i];
		bool first, done = false;
		if (s->kind == AP_NONE) continue;
		sd = s->side;
		first = !s->started;
		s->started = 1;
		switch (s->kind) {
		case AP_PRESS:
			pressing[sd] = true;
			if (first) edge[sd] = true;
			done = (t - s->start_ms >= UGCC_AP_PRESS_MS);
			break;
		case AP_HOLD:
			if (!first && t >= s->cut_ms) { done = true; break; }        /* let go (ap_cut): up this very step */
			pressing[sd] = true;
			if (first) edge[sd] = true;
			done = (t >= s->end_ms);
			break;
		case AP_DIR:
			dvalid[sd] = true; ddeg[sd] = s->deg;
			if (first) dedge[sd] = true;
			done = (t - s->start_ms >= UGCC_AP_DIR_MS);
			break;
		case AP_DIR_HOLD:
			if (!first && t >= s->cut_ms) { done = true; break; }
			pressing[sd] = true; if (first) edge[sd] = true;
			dvalid[sd] = true; ddeg[sd] = s->deg; if (first) dedge[sd] = true;
			done = (t >= s->end_ms);
			break;
		case AP_SCRATCH: {
			/* no new edge from the mark's end on: the judge has moved the side on to the next mark by then,
			 * which would take a late wiggle as its own early input (a run alive at the end is graded whole);
			 * a run cut short (ap_cut) wiggles once more at the last moment it can, to be held the longest */
			s32 stop = s->cut_ms < s->mark_end_ms ? s->cut_ms : s->mark_end_ms;
			bool last = s->cut_ms < s->mark_end_ms && t == stop - 1;
			if (!first && ((t >= s->next_ms && t < stop) || last)) {
				s->phase ^= 1;
				s->next_ms += ap_cadence_ms(WCH_TYPE_SCRATCH);
				if (s->next_ms <= t) s->next_ms = t + ap_cadence_ms(WCH_TYPE_SCRATCH);
				dedge[sd] = true;
			}
			if (first) dedge[sd] = true;
			dvalid[sd] = true;
			ddeg[sd] = in_wrap_deg(s->deg + (s->phase ? 180.0f : 0.0f));
			done = !first && t >= stop;                              /* (the stick let go: a release is no edge) */
			break;
		}
		case AP_BEAT:
			/* a press edge every cadence: pressed for UGCC_AP_PRESS_MS each time */
			if (first || (t >= s->next_ms && t < s->mark_end_ms)) {          /* (as SCRATCH: no press from the end on) */
				if (!first) {
					s->next_ms += ap_cadence_ms(WCH_TYPE_BEAT);
					if (s->next_ms <= t) s->next_ms = t + ap_cadence_ms(WCH_TYPE_BEAT);
				}
				s->phase = 1;
				s->start_ms = t;
				edge[sd] = true;
			} else if (t - s->start_ms >= UGCC_AP_PRESS_MS) {
				s->phase = 0;
			}
			if (s->phase) pressing[sd] = true;
			done = !first && t >= s->mark_end_ms;
			break;
		default:
			done = true;
			break;
		}
		if (done) s->kind = AP_NONE;
	}
	for (sd = 0; sd < IN_SIDES; sd++) {
		InputSide* s = &out->side[sd];
		const InputSide* ps = prev ? &prev->side[sd] : NULL;
		bool prev_held = ps ? ps->held : false;
		s->held = pressing[sd];
		s->down = edge[sd];
		s->up = prev_held && !pressing[sd];
		s->dir_valid = dvalid[sd];
		s->dir_deg = dvalid[sd] ? ddeg[sd] : 0.0f;
		s->dir_edge = dvalid[sd] && (dedge[sd] || !ps || !ps->dir_valid || in_ang_dist(ddeg[sd], ps->dir_deg) >= IN_DIR_EDGE_DEG);
		if (dvalid[sd]) in_stick_from_deg(ddeg[sd], &s->stick_x, &s->stick_y);
		else { s->stick_x = 0; s->stick_y = 0; }
	}
	out->any_press_down = out->side[0].down || out->side[1].down;
	out->any_press_held = out->side[0].held || out->side[1].held;
}
