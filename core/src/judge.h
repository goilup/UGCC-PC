/*
 * judge.h -- implements PLAN.md section 8 "judge.h / judge.c" (M3): the
 * judgement core of game-rules.md 3.2-3.8 over two sides -- per-mark windows,
 * the candidate scan, the per-type handlers, the 66 ms two-side rule, hold
 * ticks, timeout MISS -- emitting JudgeEvents into a fixed queue that score
 * drains.  Portable (porttypes.h): judge.c is unit-tested on the PC with a
 * scripted InputFrame stream (PLAN.md 5 M3 acceptance 4, the window test).
 *
 * Since M7 (2026-09-20, game-rules.md 8: the handlers func_30c50 / func_31520 /
 * func_31e50 / func_32630 / func_333f0, the candidate builder func_2d9f0 and
 * the fold func_345b0 read and transcribed) the seven PROVISIONAL rules of
 * PLAN.md 4.2 that M3 carried here (slide tolerance, hold interval, slide
 * hold, scratch / beat cadence, dual slide pair, one-hand sustain side) are
 * gone.  Since the theta round (2026-09-20, game-rules.md 8.1 addendum,
 * marks.md 4) the SLIDE / SLIDE HOLD direction is judged against the arrow's
 * SCREEN angle mark+0x100 -- the game's own projection of the arrow through
 * the chart's camera at the mark's time (func_4f4c0 0x50a68..0x50b38) --
 * computed per mark by judge_init / judge_set_camera_track from the .wcam
 * track, and no longer against the chart's fB_deg.  What is still
 * PROVISIONAL, each ONE static function in judge.c whose name contains
 * "provisional" (game-rules.md 8.7 says what would settle it):
 *   slide_fresh_input_provisional    the game's per-button "fresh press" test;
 *                                    here InputSide.dir_edge
 *   dual_slide_side_lock_provisional the cross-lane lock's lifetime (func_301f0);
 *                                    here: while the pair is pending
 *   slide_hold_hitlen_provisional    the arrow end points of a SLIDE HOLD whose
 *                                    `small` >= 1 (func_4bbc0's mark+0x10c/+0x110
 *                                    branch, no writer found; no staged chart
 *                                    has one): here the plain P / P + D pair
 * UNKNOWN with a stated fallback: type 6 (never judged; the converter flags such
 * charts, none in the base slice); items/effects (none: free play); the Mute
 * list (a dead branch at retail, 8.2).
 */
#ifndef WWP_JUDGE_H
#define WWP_JUDGE_H

#include <stdbool.h>
#include "porttypes.h"
#include "formats.h"
#include "input.h"
#include "render_project.h"   /* RenderCamKey: the camera track theta is projected through (pure, portable) */

struct Chart;
struct Config;

/* Result code = the game's own order (game-rules.md vocabulary; the index of
 * every rate/multiplier table and of counts[]) */
typedef enum {
	JUDGE_MISS  = 0,
	JUDGE_GOOD  = 1,
	JUDGE_COOL  = 2,
	JUDGE_GREAT = 3,
	JUDGE_RESULT_COUNT = 4,
	JUDGE_NONE  = 0xff        /* unjudged (JudgeMarkView.result) */
} JudgeResult;

/* What an event is */
typedef enum {
	JUDGE_KIND_JUDGE = 0,     /* the mark's one judgement (press classified, hold graded, ...) */
	JUDGE_KIND_TICK  = 1,     /* one completed 100 ms tick of a sustained mark (game-rules.md 4.2) */
	JUDGE_KIND_MISS  = 2      /* timeout MISS (window passed unconsumed, 3.4) or a two-side MISS (3.5) */
} JudgeKind;

/* PLAN.md section 8: JudgeEvent {u16 note; u8 result; u8 kind; s16 delta_ms; u8 side}
 * plus one byte the score module needs without a chart lookup. */
typedef struct {
	u16 note;        /* index into Chart.notes (never a dual record: the pair reports on its main note) */
	u8  result;      /* JudgeResult (JUDGE_MISS for KIND_MISS; JUDGE_GREAT for every TICK) */
	u8  kind;        /* JudgeKind */
	s16 delta_ms;    /* judge_time - note time at the consuming input (+ = late/SLOW, - = early/FAST, text 11024); 0 for ticks/timeouts */
	u8  side;        /* IN_SIDE_LEFT / IN_SIDE_RIGHT that consumed the input; 2 = both (min aggregate) or none */
	u8  adlib;       /* 1 if the note's flags != 0 (game-rules.md 3.8: a missed ad-lib is free) */
} JudgeEvent;
WWP_STATIC_ASSERT(sizeof(JudgeEvent) == 8, "JudgeEvent must be 8 bytes");

#define JUDGE_SIDE_BOTH   2
#define JUDGE_MAX_EVENTS  64     /* fixed queue; > the marks that can resolve in one frame */

/* The two-side aggregation of game-rules.md 3.5 / 8.5 (judge.c reads the
 * rule constant config.h CFG_DUAL_SIDE_WINDOW_MS; this is the same 0x42 ms
 * for readers of the events) */
#define JUDGE_DUAL_WINDOW_MS   66      /* the other side within 0x42 ms of the first PRESS, else stamped MISS */
#define JUDGE_TICK_MS          100     /* hold ticks every 100 ms from start' (4.1-4.2) */

/* Per-mark state the render and result modules may read (PLAN.md section 8
 * render: "a small JudgeView (last result + time per mark)") */
typedef struct {
	u8  result;      /* JudgeResult or JUDGE_NONE */
	u8  kind;        /* JudgeKind of the last event on this mark */
	s16 delta_ms;    /* of the judging input */
	s32 time_ms;     /* judge time of the last event; INT32_MIN while unjudged */
	u8  ticks_done;  /* completed ticks so far (sustained marks) */
	u8  ticks_total; /* ticks the mark carries (score_init computes the same number) */
	u8  open;        /* window is open (lead < now, not yet judged) */
	u8  held;        /* a side is currently holding this sustained mark */
} JudgeMarkView;

typedef struct {
	const JudgeMarkView* marks;   /* note_count entries, owned by judge */
	u32 count;                    /* == Chart.note_count */
	u32 counts[JUDGE_RESULT_COUNT]; /* [JUDGE_MISS], [GOOD], [COOL], [GREAT] events of kind JUDGE/MISS (line 12) */
	u32 next_unjudged;            /* lowest index whose result is JUDGE_NONE (line 10 "note 61/88") */
	u32 open;                     /* marks currently in their window (line 10 "open 1") */
	u32 scanned_max;              /* largest candidate list length seen (PLAN.md 6.2: < 20 asserted by counter) */
	s32 last_time_ms;             /* judge time of the most recent event (popups) */
	u16 last_note;
	u8  last_result;
	u8  last_kind;
	/* The game's per-lane "sustained run" record, summed over the lanes (the
	 * SE trigger's +0xcc[type] flags, audio.md 8.1): a sustained mark counts
	 * on every frame a side of it has a real first press (hit_t, not the 66 ms
	 * stamp) and is either still unjudged or was judged / stamped THIS frame
	 * -- the record the handlers write while the run is alive (func_30c50
	 * 0x313a8..0x31458 and the SCRATCH / BEAT / SLIDE HOLD twins at 0x31d18 /
	 * 0x32364 / 0x32c94) outlives the side's judgement frame by that one frame
	 * whatever the grade (measured, audio.md 8.2).  sustain_type = the lowest
	 * WCH_TYPE_* among them (the game scans kinds 0..16 upwards, 0x84bc0), 0
	 * when none.  main.c starts the hold / scratch / beat SE on the 0 -> 1 edge
	 * and fades it on the 1 -> 0 edge. */
	u32 sustain_active;
	u8  sustain_type;
} JudgeView;

/* Allocate the per-mark state (one mark per note plus one per DUAL SLIDE
 * partner, 8.6; 2 sides x the game's sub-record {time, hit_t, hit_t2,
 * counter, result}, 3.5, + the window lead/start/end/tick_start per 3.2,
 * end_ms from the chart) -- the only allocation of the module, done in LOAD.
 * `config` supplies the rule constants.  Every SLIDE / SLIDE HOLD mark gets
 * its screen angle theta (below) from the camera track bound by
 * judge_set_camera_track, or from render_cam_default_key() when none is
 * bound yet.  Returns false on allocation failure. */
bool judge_init(const struct Chart* chart, const struct Config* config);

/* Bind the song's camera track -- the .wcam keyframes render_song_begin
 * loads (render.h), time-sorted, the pointer valid for the song -- and
 * recompute theta of every direction mark with it (the game does this once
 * per mark at load, func_4f4c0; here it is a LOAD-time call, no per-frame
 * cost).  keys == NULL / count == 0 selects render_cam_default_key(), the
 * same PROVISIONAL keyframe render.c draws with when a chart has no .wcam.
 * May be called before or after judge_init; judge_free forgets the track (a
 * new song must bind its own).  main.c: call it right after
 * render_song_begin, before the first judge_update. */
void judge_set_camera_track(const RenderCamKey* keys, u32 count);

/* The screen angle of the arrow of `n` (a main note or a slot-1 DUAL SLIDE
 * partner of the chart bound by judge_init): the game's mark+0x100, degrees,
 * 0 = up, 90 = right (clockwise) -- what judge_slide_dir_match compares the
 * stick with, what the autoplay must press, what render.c must draw the
 * arrow along.  0 for a non-direction mark; NAN when no chart is bound or
 * `n` is not one of its records. */
float judge_slide_theta_deg(const WchNote* n);

/* The pure computation behind it (game-rules.md 8.1 addendum, marks.md 4;
 * CODE func_4f4c0 0x50a68..0x50b38): P = rail(t), D = polar(fA, fB, fC),
 * pose = the section-4 camera at the MARK's own time with interpolation on
 * and WITHOUT the per-song distance multiplier, MVP = perspective(75, 9/16,
 * fov scale 1) x look_at(pose), both P + D and P through it, /|w|, then
 * theta = atan2(dx * 9, dy * 16) in degrees (y up; sub_a2e30's dx == 0 ->
 * 0 or 180 by the sign of dy).  keys != NULL, count >= 1; the chart's rail
 * must have >= 2 points. */
float judge_arrow_theta_deg(const struct Chart* chart, const RenderCamKey* keys, u32 count, const WchNote* n);

/* Free the per-mark state (and forget the camera track). */
void judge_free(void);

/* Step 5 of PLAN.md 1.2.  Runs game-rules.md 3.3 / 8.1 for this frame at
 * judge_time_ms with the frame's InputFrame:
 *   per side: the candidate list is ONE mark per lane -- the side's cursor
 *   (its first mark not judged on that side) once its lead has passed, the
 *   DUAL SLIDE partner lane included, sorted by time and truncated at the
 *   first candidate's time / end (8.1); side 0 walks it up, side 1 down;
 *   dispatch by type to the transcribed handlers (8.2-8.4); the first handler
 *   that returns 1 ends the side's scan; a mark whose window end <= now times
 *   out as MISS per side (3.4); then the fold pass (8.5): max over the judged
 *   sides (one-hand marks) or min (CRITICAL, DUAL HOLD) with the 66 ms rule
 *   counted from the earliest press (also for HOLD / SCRATCH / SLIDE HOLD);
 *   hold ticks are credited as time passes (4.2).  Events are appended to the
 *   queue in resolution order.
 * Time may not go backwards (an earlier time is clamped to the last one); a
 * repeated time re-runs the input handling at that instant, which is
 * idempotent for everything already resolved, so a press edge in such a frame
 * is still consumed.  No allocation. */
void judge_update(s32 judge_time_ms, const InputFrame* in);

/* Drain up to `max` events from the queue in order; returns the count.
 * main.c hands each to score_apply() (step 6) in the same frame. */
u32 judge_poll(JudgeEvent* out, u32 max);

/* Force every still-open mark to resolve (song end / START exit) so the
 * counters and the score are final; emits the remaining timeout events. */
void judge_finish(s32 judge_time_ms);

/* Fill *v from the module state (pointer to the per-mark array + counters). */
void judge_get_view(JudgeView* v);

/* Counters for line 12 of the debug page. */
u32 judge_count(JudgeResult r);

/* The play item (Item, boot/item.dat) in force this song; 0 = none. */
int judge_item(void);

/* For SAFE / SUPER SAFE: the MISS->GOOD conversions still available this song
 * (the HUD counter); -1 for an item with no counter. */
int judge_item_left(void);

/* --- pure pieces, exposed for the PC tests (game-rules.md 3.4, 3.6) --- */

/* The tap classifier func_33ac0 at retail settings: |d| against a window of
 * half-width W (120, or 154 for slides) with the 35%/65% fractions and the
 * GreatMinTime floor; strict '<'.  Returns JUDGE_GREAT/COOL/GOOD (never
 * MISS inside the window, since thrGOOD = 10 W). */
JudgeResult judge_classify_tap(const struct Config* c, s32 delta_ms, s32 window_ms);

/* The hold judge func_34130: held/total with the 66.67 ms minimum slack,
 * >= 80 GREAT, >= 60 COOL, >= 40 GOOD, else MISS. */
JudgeResult judge_classify_hold(const struct Config* c, s32 held_ms, s32 total_ms);

/* sub_2430 (0x2430..0x2600): an angle in degrees (0 = up, clockwise) to its
 * 8-way sector 0..7 (0 = up, 1 = up-right, ...).  A negative angle is folded
 * as 360 - fmodf(-a, 360), a non-negative one as fmodf(a, 360); sector 0 is
 * [-22.5, 22.5) and [337.5, 382.5), sector k is [22.5 + 45(k-1), 22.5 + 45k)
 * -- the table 0x4f6da8 read as 0..7 instead of the numpad codes 8 9 6 3 2 1
 * 4 7.  Float32 throughout, as the game.  The one implementation: the judge,
 * the stick's digital decomposition and pctest --theta all sector with it;
 * gcplay.py mirrors it. */
int judge_dir_sector(float deg);

/* Window of a note at retail settings (game-rules.md 3.2): lead = t - 0.45
 * beat@170 = t - 158.8 (floored: lead < now <=> now >= t - 158, as the game's
 * float compare); start = t - 120 (- 34 for type 2 SLIDE only, 0x4fae8..0x4fc78
 * -- a SLIDE HOLD gets no offset, gcrules.py agrees); end = t + 120 (+ 34) for
 * non-sustained, end_ms for sustained; tick_start = t + 0.25 * (t - start). */
typedef struct { s32 lead, start, end, tick_start; } JudgeWindow;
void judge_window_for(const struct Config* c, const WchNote* n, JudgeWindow* w);

/* UGCC: the chart's own Miss / Unmute / Limit / Mute lists (rules.h TimingList[4], kept by the caller),
 * used for a window whose override is 0 (the arcade's GC1EX); NULL: none (120 ms). */
void judge_set_timing_lists(const void* lists);

#endif /* WWP_JUDGE_H */
