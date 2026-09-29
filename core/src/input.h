/*
 * input.h -- implements PLAN.md section 8 "input.h / input.c" (M1 raw, M3
 * mapping) and PLAN.md section 4 (the two sides, the per-type input rules):
 * HID -> InputFrame for the current video frame, the replay log, and
 * autoplay synthesis from the chart; plus the input-script harness of
 * docs/input-script.md (the 3DS twin of the PC port's WWP_INPUT_SCRIPT):
 * a text file of timed key/stick/touch/stall lines, merged into the HID
 * keys so every consumer -- menus and the judge alike -- sees them.
 *
 * The TYPES here are portable (judge.c takes a const InputFrame* and is
 * unit-tested on the PC; tools/gcplay.py reads the same ReplayRecord), so
 * this header includes porttypes.h only and spells the libctru key bits as
 * literals (identical to <3ds/services/hid.h>, checked by input.c with
 * _Static_asserts against KEY_*).  input.c itself is 3DS-only.
 */
#ifndef WWP_INPUT_H
#define WWP_INPUT_H

#include <stdbool.h>
#include "porttypes.h"

struct Chart;

/* ---- libctru KEY_* bit values (hid.h:12-34), as literals ---------------- */
#define IN_KEY_A            (1u << 0)
#define IN_KEY_B            (1u << 1)
#define IN_KEY_SELECT       (1u << 2)
#define IN_KEY_START        (1u << 3)
#define IN_KEY_DRIGHT       (1u << 4)
#define IN_KEY_DLEFT        (1u << 5)
#define IN_KEY_DUP          (1u << 6)
#define IN_KEY_DDOWN        (1u << 7)
#define IN_KEY_R            (1u << 8)
#define IN_KEY_L            (1u << 9)
#define IN_KEY_X            (1u << 10)
#define IN_KEY_Y            (1u << 11)
#define IN_KEY_ZL           (1u << 14)
#define IN_KEY_ZR           (1u << 15)
#define IN_KEY_TOUCH        (1u << 20)
#define IN_KEY_CSTICK_RIGHT (1u << 24)
#define IN_KEY_CSTICK_LEFT  (1u << 25)
#define IN_KEY_CSTICK_UP    (1u << 26)
#define IN_KEY_CSTICK_DOWN  (1u << 27)
#define IN_KEY_CPAD_RIGHT   (1u << 28)
#define IN_KEY_CPAD_LEFT    (1u << 29)
#define IN_KEY_CPAD_UP      (1u << 30)
#define IN_KEY_CPAD_DOWN    (1u << 31)

/* ---- PLAN.md 4.1: the two sides -------------------------------------------
 * LEFT  (side 0): press = D-pad any, L, ZL;  direction = D-pad (8 ways) or the
 *                 circle pad past the dead zone.
 * RIGHT (side 1): press = A B X Y, R, ZR;   direction = X up, B down, Y left,
 *                 A right (pairs = diagonals) or the C-stick past the dead zone.
 * Sides map to the game's button ids 4 / 9 (game-rules.md 3.3; which physical
 * buttons those are is UNKNOWN there -- this split mirrors the Joy-Con L/R). */
#define IN_SIDE_LEFT   0
#define IN_SIDE_RIGHT  1
#define IN_SIDES       2

#define IN_LEFT_PRESS_MASK   (IN_KEY_DUP | IN_KEY_DDOWN | IN_KEY_DLEFT | IN_KEY_DRIGHT | IN_KEY_L | IN_KEY_ZL)
#define IN_RIGHT_PRESS_MASK  (IN_KEY_A | IN_KEY_B | IN_KEY_X | IN_KEY_Y | IN_KEY_R | IN_KEY_ZR)
#define IN_LEFT_DIR_MASK     (IN_KEY_DUP | IN_KEY_DDOWN | IN_KEY_DLEFT | IN_KEY_DRIGHT)
#define IN_RIGHT_DIR_MASK    (IN_KEY_X | IN_KEY_B | IN_KEY_Y | IN_KEY_A)   /* up, down, left, right */
#define IN_ANY_PRESS_MASK    (IN_LEFT_PRESS_MASK | IN_RIGHT_PRESS_MASK)

/* Analogue dead zone: 40 of the ~0x9C = 156 range (3ds-platform.md 3.1; the
 * KEY_CPAD_* threshold libctru uses is undocumented, so input.c has its own). */
#define IN_DEADZONE          40
#define IN_STICK_RANGE       156

/* Direction convention (PROVISIONAL, PLAN.md 4.2 SLIDE row): dir_deg is
 * 0 = up, positive = clockwise, in [0, 360); the sign/zero convention of the
 * chart's fB_deg is UNKNOWN (chart-format.md 6.4) and M3 verifies it against
 * the PC port.  Only judge.c's provisional slide rule compares the two. */

typedef enum {
	INPUT_SRC_HID      = 0,   /* hidScanInput every frame */
	INPUT_SRC_REPLAY   = 1,   /* sdmc:/wwp/replay.bin drives the frame AND the clock (clock_override) */
	INPUT_SRC_AUTOPLAY = 2    /* perfect presses/holds/directions synthesised from the chart */
} InputSource;

typedef struct {
	bool  down;        /* a press edge on this side's press mask this frame */
	bool  held;        /* any of the side's press mask held */
	bool  up;          /* the last held press of the side released this frame */
	bool  dir_valid;   /* a direction is being input (digital pad, or analogue past IN_DEADZONE) */
	bool  dir_edge;    /* dir_valid and (it was not valid last frame, or dir_deg changed by >= IN_DIR_EDGE_DEG) */
	float dir_deg;     /* valid only when dir_valid; see the convention above */
	s16   stick_x;     /* raw analogue of this side (cpad / cstick), -156..156 */
	s16   stick_y;
} InputSide;

#define IN_DIR_EDGE_DEG  45.0f   /* a new direction = the angle moved at least this much (PROVISIONAL) */

typedef struct {
	InputSide side[IN_SIDES];   /* [IN_SIDE_LEFT], [IN_SIDE_RIGHT] */
	bool any_press_down;        /* a press edge on either side (HIT "any corresponding button", chart-format.md 5.2 text 11025) */
	bool any_press_held;

	/* raw view (M1 line 6 of the debug page, PLAN.md 3.2) */
	u32  raw_down;              /* hidKeysDown() */
	u32  raw_held;              /* hidKeysHeld() */
	u32  raw_up;                /* hidKeysUp() */
	s16  cpad_x, cpad_y;        /* hidCircleRead */
	s16  cstick_x, cstick_y;    /* hidCstickRead (New 3DS) */
	u16  touch_x, touch_y;      /* hidTouchRead; valid when touch */
	bool touch;

	InputSource source;         /* where side[] came from this frame */
	s32  judge_time_ms;         /* REPLAY: the record's time (authoritative, handed to clock_override);
	                               HID/AUTOPLAY: the time input_set_judge_time() last received (informational) */
	u32  frame;                 /* video frame counter of the capture */
	bool replay_ended;          /* REPLAY: the log is exhausted (this frame is a copy of the last record) */
} InputFrame;

/* ---- the replay record, PLAN.md 5 M3 acceptance 3 ---------------------------
 * One 12-byte record per video frame, no file header:
 *   {u32 judge_time_ms; u32 held_mask; s8 lx, ly, rx, ry}
 * judge_time_ms is stored as the s32 two's-complement image (the pre-roll is
 * negative); gcplay.py unpacks '<iI4b'.  held_mask is raw_held (all KEY_ bits,
 * so START/SELECT are replayed too); lx/ly/rx/ry are the sticks / 2 (range
 * -78..78, i.e. -156..156 halved to fit s8).  Edges are re-derived on playback
 * from consecutive held masks, so a recording and its playback see the same
 * InputFrame. */
typedef struct __attribute__((packed)) {
	s32 judge_time_ms;
	u32 held_mask;
	s8  lx, ly, rx, ry;
} ReplayRecord;
WWP_STATIC_ASSERT(sizeof(ReplayRecord) == 12, "ReplayRecord must be 12 bytes");

#define IN_REPLAY_FILE   "sdmc:/wwp/replay.bin"

/* Select the source; must precede the first input_capture() of a PLAY.
 * REPLAY opens `replay_path` for reading (false if it cannot); AUTOPLAY binds
 * `chart` (must be non-NULL); HID ignores both.  Resets edge state. */
bool input_init(InputSource src, const char* replay_path, const struct Chart* chart);

/* Close files; safe to call twice. */
void input_exit(void);

/* Step 1 of PLAN.md 1.2, after hidScanInput(): fill *out for this frame.
 * First the input script advances (its lines due at this frame fire).
 * HID: raw masks, sticks, touch -- the HID reading merged with the script's
 *   keys (held = HID | script; the edges of both), the script's stick/touch
 *   replacing HID's while a scripted one is active -- then the mapped side[]
 *   view of PLAN.md 4.1.
 * REPLAY: raw fields from the next record, side[] derived from them exactly as
 *   HID would, judge_time_ms = the record's; at EOF the last record repeats
 *   with replay_ended = true.  The script's keys reach input_keys_down/held
 *   (and the START/SELECT/Y bits of raw_down, like the live HID's) only.
 * AUTOPLAY: raw fields from HID + script (so START/SELECT/Y still work), side[]
 *   overwritten by the synthesis at the judge time from input_set_judge_time():
 *   a press edge on the mark's side(s) in the frame the judge time first
 *   reaches time_ms - IN_AUTOPLAY_LEAD_MS, held through end_ms for sustained
 *   marks, dir_deg = fB_deg for direction marks, alternating directions every
 *   IN_AUTOPLAY_SCRATCH_MS for SCRATCH, press edges every IN_AUTOPLAY_BEAT_MS
 *   for BEAT (PROVISIONAL cadences, PLAN.md 4.2).
 * Never allocates.  Never reads game state other than the bound chart. */
void input_capture(InputFrame* out);

/* Append the current frame to the replay file when recording is enabled
 * (input_record_start); a no-op otherwise.  The record's judge_time_ms is the
 * value passed to input_set_judge_time() this frame, so call it AFTER
 * clock_update() and input_set_judge_time(), at the end of the frame. */
void input_record(void);

/* Open `path` for recording (truncates); false if it cannot.  HID source only. */
bool input_record_start(const char* path);
void input_record_stop(void);

/* Hand the frame's judge time to the module: autoplay synthesises against it
 * (one frame behind the clock by construction -- the capture of frame N+1
 * uses the time of frame N; IN_AUTOPLAY_LEAD_MS absorbs that), and the
 * replay recorder stamps it.  main.c calls it right after clock_update(). */
void input_set_judge_time(s32 judge_time_ms);

/* REPLAY: the judge time of the record captured this frame (for clock_override). */
s32  input_replay_judge_time_ms(void);

#ifdef WWP_GPU_DIAG
/* The hardware GPU diagnostic build (gpudiag.h) re-enacts the user's run:
 * hold = the log stands still (each frame repeats the last record, no edges);
 * pos = the next record's index; peek_down = the next record's new keys. */
void input_replay_hold(bool on);
u32  input_replay_pos(void);
u32  input_replay_peek_down(void);
#endif

InputSource input_source(void);

/* Switch the autoplay on / off mid-song (the options' AUTOPLAY in the pause
 * menu): on starts at the next mark ahead of the judge time and stops the
 * recorder; off releases its keys.  No-op for a replay or when unchanged. */
struct Chart;
void input_set_autoplay(bool on, const struct Chart* chart);

#define IN_AUTOPLAY_LEAD_MS      8     /* press issued when judge_time >= t - 8: lands at |d| <= 16 ms < GREAT 42 */
#define IN_AUTOPLAY_SCRATCH_MS   150   /* PROVISIONAL: alternate direction every 150 ms (< ScratchEnableTime 300) */
#define IN_AUTOPLAY_BEAT_MS      125   /* PROVISIONAL: a press edge every 125 ms (< BeatEnableTime 250) */

/* Pure helper shared by HID and REPLAY decoding: from a held mask and the two
 * sticks build side[] (press masks, 8-way digital directions, analogue past
 * the dead zone).  `prev` supplies the edge state (NULL = no previous frame). */
void input_derive_sides(InputFrame* out, u32 held, s16 cpad_x, s16 cpad_y,
                        s16 cstick_x, s16 cstick_y, const InputFrame* prev);

/* ---- the live keys ---------------------------------------------------------
 * What main.c's global keys (START / SELECT / Y / A / D-pad in SELECT and
 * RESULT) read: the HID keys of this frame merged with the input script's,
 * never a replay log's.  Valid after input_capture(); 0 before the first. */
u32 input_keys_down(void);
u32 input_keys_held(void);

/* Remote input injection (the netlog `key` command): hold `keys` for `frames`
 * frames, ORed into the keys the menus read.  input_inject_clear() releases. */
void input_inject(u32 keys, u32 frames);
void input_inject_clear(void);

/* ---- input scripts, docs/input-script.md -----------------------------------
 * A text file named by wwp.cfg `InputScript = sdmc:/wwp/scripts/<name>.txt`,
 * one action per line, `<t_ms> <action> <args>`, t_ms measured from BOOT
 * (the tick at input_script_load) and quantised to the video frame: a line
 * fires on the first input_capture() whose boot time is >= t_ms; several
 * lines due on the same frame fire together, in file order.
 *
 *   press KEYS [hold_ms]     KEYS = A|B|X|Y|L|R|ZL|ZR|START|SELECT|DUP|DDOWN|
 *                            DLEFT|DRIGHT joined with '+'; held from the
 *                            firing frame for hold_ms (default
 *                            IN_SCRIPT_HOLD_MS; 0 = exactly one frame)
 *   hold KEYS / release KEYS latched until released
 *   cpad X Y [hold_ms]       the circle pad / C-stick / touch position for
 *   cstick X Y [hold_ms]     hold_ms (sticks -156..156, touch 0..319 x 0..239);
 *   touch X Y [hold_ms]      replaces the HID reading while active
 *   stall MS [for_ms]        main.c burns MS of CPU per frame for for_ms
 *                            (default one frame): the M2 stall test
 *                            (PLAN.md 5 M2 acceptance 4) without the Y key;
 *                            "stall 30 for 3000" is also accepted
 *   exit                     a one-frame START press (main.c's exit)
 *
 * Scripted keys MERGE with the HID keys (a human can still interrupt) and
 * feed the same InputFrame path as HID: raw_held/raw_down/raw_up, the
 * sticks, touch, and through them side[] for the judge.  While a song plays
 * the REPLAY and AUTOPLAY sources still take precedence for side[] (see
 * input_capture); in REPLAY the script reaches the live keys only.  The
 * script state survives input_init/input_exit (it belongs to the boot, not
 * to a play).  No allocation: IN_SCRIPT_MAX_LINES fixed slots. */
#define IN_SCRIPT_MAX_LINES  512
#define IN_SCRIPT_HOLD_MS    100     /* default press / stick / touch hold: 6 frames, like the PC port's WWP_INPUT_HOLD */
#define IN_SCRIPT_ERR_LEN    40

typedef enum {
	IN_SCR_PRESS = 0, IN_SCR_HOLD, IN_SCR_RELEASE,
	IN_SCR_CPAD, IN_SCR_CSTICK, IN_SCR_TOUCH,
	IN_SCR_STALL, IN_SCR_EXIT
} InputScriptOp;

typedef struct {
	u32  t_ms;        /* boot time the line is due at */
	u8   op;          /* InputScriptOp */
	u8   fired;       /* has fired */
	u32  keys;        /* PRESS/HOLD/RELEASE/EXIT: the key mask */
	s16  x, y;        /* CPAD/CSTICK/TOUCH */
	u32  dur_ms;      /* PRESS/CPAD/CSTICK/TOUCH: hold; STALL: for; 0 = one frame */
	u32  arg;         /* STALL: ms to burn per frame */
	u32  end_ms;      /* set at firing: boot time the effect stops (exclusive) */
} InputScriptLine;

/* Parse one script line into *out (the grammar above; '#' or ';' starts a
 * comment, blank lines are skipped).  Returns 1 = a line, 0 = blank/comment,
 * -1 = a syntax error described in err (IN_SCRIPT_ERR_LEN).  Pure. */
int  input_script_parse_line(const char* line, InputScriptLine* out, char* err);

/* Key names <-> masks of the grammar ("A+B+DUP"); pure.  Returns false on an
 * unknown name. */
bool input_script_parse_keys(const char* s, u32* mask);

/* Read `path`, sort its lines by t_ms (stable), start the boot clock at now.
 * false: no file / a bad line (input_script_error says which) and no script
 * is active.  BOOT state; call once. */
bool input_script_load(const char* path);
void input_script_unload(void);

bool        input_script_active(void);    /* a script is loaded and lines remain or effects are live */
bool        input_script_loaded(void);
u32         input_script_count(void);     /* lines in the script */
u32         input_script_fired(void);     /* lines that have fired so far (line 14: "script: fired/count") */
const char* input_script_error(void);     /* NULL, or "L<n>: <what>" from the last load */
u32         input_script_now_ms(void);    /* the boot time the last input_capture used */

/* The stall of this frame: ms to burn (0 = none).  main.c calls sys_burn_ms
 * with it right after input_capture, where the Y-key stall lives. */
u32  input_script_stall_ms(void);

#endif /* WWP_INPUT_H */
