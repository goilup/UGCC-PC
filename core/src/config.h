/*
 * config.h -- implements PLAN.md section 8 "config.h / config.c" (M2):
 * the constant table (every judgement key of game-rules.md 1.1 at its retail
 * value, baked as C constants -- they are pristine, game-rules.md 1.1 last
 * paragraph, and NOT in the user file) and the mutable user keys of PLAN.md
 * 2.5 parsed from sdmc:/wwp/wwp.cfg ("key = value", unknown keys ignored,
 * missing file = defaults), plus the two harness keys of docs/input-script.md
 * (InputScript = the boot-time input script, Se = SE loading on/off), and
 * the M5 select-screen key AutoStart (PLAN.md 5 M5, main.c: start the
 * preselected song without a key press, as the M2-M4 builds always did),
 * and the three EXPERIMENTAL dual-screen keys of docs/dual-screen.md
 * (Dual = 0|1|2, HingeGap = <px>, DualZoom = <factor>; render.c consumes
 * them through render_set_dual, main.c passes them at BOOT), and the M6
 * projection key Camera = fixed | game (docs/camera.md 5: the game's own
 * section-4 camera, or PLAN.md 3.1's fixed orthographic view; main.c passes
 * it to render_project_set_mode at BOOT), and the 3D-stage switch Stage =
 * 0 | 1 (docs/render-stage.md: the section-9 models and section-8 background
 * under the play layer; 0 = the layer off, the A/B control for its cost;
 * main.c passes it to render_stage_set_enabled at BOOT).
 *
 * Portable (porttypes.h + <stdio.h>): the same config.c is unit-tested on
 * the PC.  Consumers: clock (PLAN.md 1.3 offsets), judge (windows, rates),
 * score (nothing here; its pools are code constants in score.h), input
 * (Autoplay / Replay / InputScript), audio (Volume), main (DebugScreen,
 * Song, Se, AutoStart, Dual / HingeGap / DualZoom -> render_set_dual,
 * Camera -> render_project_set_mode, Stage -> render_stage_set_enabled).
 */
#ifndef WWP_CONFIG_H
#define WWP_CONFIG_H

#include <stdbool.h>
#include "porttypes.h"
#include "formats.h"          /* WWP_DIFF_COUNT */

/* ------------------------------------------------------------------------ */
/* Retail system.cfg values, game-rules.md 1.1 (Standard = "Key" controls;   */
/* the motion "Exp" variants are not shipped: the 3DS has no motion control, */
/* chart-format.md 5.3).  Names keep the .cfg key so the table is greppable. */
/* ------------------------------------------------------------------------ */

#define CFG_JUDG_TIME_OFFSET_MS            0       /* JudgTimeOffset (+0x28), ms, + = earlier */
#define CFG_GAME_TIME_OFFSET_MS          (-20)     /* GameTimeOffset (+0x2c): the Switch's value; the 3DS uses the user key below (PLAN.md 1.3) */
#define CFG_GAME_BEGIN_TIME_OFFSET_MS    500       /* GameBeginTimeOffset (+0x30), lead-in */
#define CFG_GREAT_MIN_TIME_MS             34       /* GreatMinTime (+0x34): "minimum GREAT time / 2" -- a half-width floor (3.4) */
#define CFG_MARK_MISS_TIME_BEATS           0.45f   /* MarkMissTime (+0x54), BEATS at a fixed 170 BPM: candidate lead = t - 0.45*60000/170 = t - 158.8 ms (3.2) */
#define CFG_MISS_LEAD_BASE_BPM           170.0f    /* func_4f4c0 0x4f518: buttons 170, motion 160 */
#define CFG_LEVER_CHATTERING_TIME_MS     100       /* LeverChatteringTime (+0x50): the INPUT layer (CJoyCon::Update sub_3d50 0x3fdc..0x4204) clears the direction bits opposite (+-45 deg) to a stick input for int(100 / 16.667) = 5 frames; not a judgement rule (game-rules.md 8.1) */
#define CFG_FREE_TAP_DISABLE_TIME_MS     200       /* FreeTapDisableTimeAfterMark (+0x58), sound only */
#define CFG_FREE_TAP_DISABLE_AFTER_MISS    1       /* FreeTapDisableAfterMissMark (+0x5c), sound only */
#define CFG_SCRATCH_ENABLE_TIME_MS       300       /* ScratchEnableTime (+0x60): a SCRATCH run is graded on [first input, last input] once Now - last input > 300 (func_31520 0x3179c..0x317a4, game-rules.md 8.3) */
#define CFG_BEAT_ENABLE_TIME_MS          250       /* BeatEnableTime (+0x64): a BEAT run is graded on [first press, last press of either side] once Now - last press > 250 (func_31e50 0x32078..0x32080, 8.4) */
#define CFG_HOLD_SAFE_FRAME                0       /* HoldSafeFrame (+0x68): the per-side countdown a HOLD reloads while its button is held and counts down while it is not; at 0 the side is graded on [press, Now] (func_30c50 0x30e28, 0x30ed8..0x30eec, 8.2) */
#define CFG_SLIDE_HOLD_SAFE_FRAME          0       /* SlideHoldSafeFrame (+0x6c): the same countdown for a SLIDE HOLD, reloaded while the stick stays within one sector of the arrow (func_32630 0x32820, 0x32aec, 8.2) */
#define CFG_LONGSHOT_JUDGETIME_OFFSET_RATE 0.25f   /* LongshotJudgetimeOffsetRate (+0x70): hold ticks start at t + 0.25*(t - window_start) = t + 30 ms (3.6) */
#define CFG_MISS_TIMING_OVERRIDE_MS      120       /* MissTimingOverrideKey (+0xac..), all four difficulties (never matters: MarkMissTime > 0 overrides it, 3.2) */
#define CFG_UNMUTE_TIMING_OVERRIDE_MS    120       /* UnmuteTimingOverrideKey: window START = t - 120 */
#define CFG_LIMIT_TIMING_OVERRIDE_MS     120       /* LimitTimingOverrideKey: window END = t + 120 (non-sustained) */
#define CFG_MUTE_TIMING_OVERRIDE_MS        0       /* MuteTimingOverrideKey: 0 = the chart's own Mute list (the only list that survives at retail values) */
#define CFG_SLIDE_OFFSET_TIMING_MS        34       /* SlideOffsetTimingOverrideKey (+0x12c): ms added on BOTH sides of a SLIDE (type 2 only, 0x4fae8..0x4fc78) window; it is milliseconds, not degrees -- the direction tolerance is the sector rule of game-rules.md 8.1 */
#define CFG_NORMAL_MARK_HIT_RATE_MISS   1000.0f    /* NormalMarkHitRateKey (+0x134): % of the half-window, order MISS, GOOD, COOL, GREAT */
#define CFG_NORMAL_MARK_HIT_RATE_GOOD   1000.0f
#define CFG_NORMAL_MARK_HIT_RATE_COOL     65.0f
#define CFG_NORMAL_MARK_HIT_RATE_GREAT    35.0f
#define CFG_LONG_MARK_HIT_RATE_MISS        0.0f    /* LongMarkHitRateKey (+0x154): % held, judged at >= */
#define CFG_LONG_MARK_HIT_RATE_GOOD       40.0f
#define CFG_LONG_MARK_HIT_RATE_COOL       60.0f
#define CFG_LONG_MARK_HIT_RATE_GREAT      80.0f
#define CFG_HOLD_MIN_SLACK_MS             66.66666412353516f /* func_34130 0x3425c: the 4-frame minimum slack of a hold */
#define CFG_DUAL_SIDE_WINDOW_MS           66       /* func_345b0 0x34a40: the other side must be judged within 0x42 ms (3.5) */

/* Derived numbers at retail settings (game-rules.md 3.4 table), for asserts */
#define CFG_TAP_WINDOW_MS                120       /* W for HIT/CRITICAL/HOLD heads */
#define CFG_SLIDE_WINDOW_MS              154       /* W for SLIDE (type 2): 120 + 34; a SLIDE HOLD has no offset (0x4fae8..0x4fc78) */
#define CFG_TAP_GREAT_MS                  42.0f    /* 35% of 120 (strict '<') */
#define CFG_TAP_COOL_MS                   78.0f    /* 65% of 120 */

/* ------------------------------------------------------------------------ */
/* The struct handed to the modules.  The rule fields are filled from the    */
/* defines above by config_init() and are never written again; they live in */
/* the struct so judge/score/clock take ONE const pointer and PC tests can   */
/* build a Config by hand.                                                  */
/* ------------------------------------------------------------------------ */

#define CFG_PATH_LEN  128
#define CFG_FILE      "sdmc:/wwp/wwp.cfg"

/* EXPERIMENTAL dual-screen play (docs/dual-screen.md 3): the parse clamps
 * and defaults.  The hinge gap in pixels is NOT published for any model and
 * the default is a guess (18.5 mm at the original 3DS's 5.2 px/mm; 2.4 of
 * the doc gives each model's pitch); Dual = 2 is the calibration pattern
 * that lets the user measure it on the console.  render.h carries the same
 * numbers for its own clamp; config.c is portable and does not include it. */
#define CFG_DUAL_OFF            0        /* Dual = 0: the 400x225 letterbox on the top screen (PLAN.md 3.1) */
#define CFG_DUAL_PLAY           1        /* Dual = 1: one field across both screens */
/* Dual = 2 (the HingeGap calibration pattern) was removed 2026-09-21 at the
 * user's request: it was a test-only page.  The hinge gap stays a cfg key. */
#define CFG_HINGE_GAP_DEFAULT   96       /* HingeGap = <px>, rows of the virtual canvas the hinge stands for (a GUESS) */
#define CFG_HINGE_GAP_MAX       400
#define CFG_DUAL_ZOOM_DEFAULT   1.0f     /* DualZoom = 1.0: the letterbox's 0.3125 px per game unit, so the lookahead grows; 1.5 = everything 1.5x bigger */
#define CFG_DUAL_ZOOM_MIN       0.5f
#define CFG_DUAL_ZOOM_MAX       3.0f

/* The render round (docs/hud-3ds.md 3.1, docs/dual-screen.md 8.5): four HUD
 * keys and the three dual-camera-offset keys.  All are floats parsed like
 * DualZoom (strtod, clamped, junk keeps the default) except DualHud, which is
 * `bottom` | `top` (case-insensitive) or 0 | 1.  render.c / render_project.c
 * consume them; config.c clamps to the doc's own ranges. */
#define CFG_HUD_SCALE_DEFAULT   2.0f     /* HudScale = 2.0: score/chain/gauge/labels/tag group size (docs/hud-3ds.md 3.2-3.4) */
#define CFG_HUD_SCALE_MIN       1.0f
#define CFG_HUD_SCALE_MAX       3.0f
#define CFG_HUD_ALPHA_DEFAULT   0.65f    /* HudAlpha = 0.65: the group's opacity, the field shows through */
#define CFG_HUD_ALPHA_MIN       0.2f
#define CFG_HUD_ALPHA_MAX       1.0f
#define CFG_JUDGE_SCALE_DEFAULT 1.5f     /* JudgeScale = 1.5: multiplies the judgement words' game-unit size */
#define CFG_JUDGE_SCALE_MIN     1.0f
#define CFG_JUDGE_SCALE_MAX     3.0f
#define CFG_DUAL_HUD_BOTTOM     0        /* DualHud = bottom (default): Dual = 1 draws the group on the bottom screen's band (3.3) */
#define CFG_DUAL_HUD_TOP        1        /* DualHud = top: the top screen's top band, the section-3.2 layout (3.3) */
#define CFG_DUAL_HUD_DEFAULT    CFG_DUAL_HUD_BOTTOM
#define CFG_DUAL_DIST_DEFAULT   1.6f     /* DualDist = 1.6: the camera distance multiplier in Dual = 1|2 (dual-screen.md 8.5) */
#define CFG_DUAL_DIST_MIN       0.5f
#define CFG_DUAL_DIST_MAX       3.0f
#define CFG_DUAL_PITCH_DEFAULT  20.0f    /* DualPitch = +20 deg: the eye raised about the target, 0 = the game's own elevation */
#define CFG_DUAL_PITCH_MIN      (-45.0f)
#define CFG_DUAL_PITCH_MAX      45.0f
#define CFG_DUAL_ANCHOR_DEFAULT 0.5f     /* DualAnchor = 0.50: the avatar's row as a fraction of the bottom screen */
#define CFG_DUAL_ANCHOR_MIN     0.0f
#define CFG_DUAL_ANCHOR_MAX     1.0f

/* The screen key Aspect = 1:1 | full (the 2026-09-21 screen options; the Wai
 * Wai Party wallpaper / Player panel were removed at the user's request, so
 * `full` is the default and the chart uses the whole top screen). */
#define CFG_ASPECT_SQUARE       0        /* Aspect = 1:1: the reference's 225x225 px square crop (the default, 2026-09-21) */
#define CFG_ASPECT_FULL         1        /* Aspect = full: the chart's camera across the whole 400x240 */
#define CFG_ASPECT_DEFAULT      CFG_ASPECT_SQUARE

/* NoBorder = 0 | 1 (the user's 2026-09-24 request): under Aspect = 1:1 on the
 * single screen, black bars cover everything outside the 225x225 play square
 * (the reference shows its wallpaper there; the bars are the old border code
 * without the image).  0 = the bars (the default); 1 = the world runs to the
 * screen edges as before -- the options row "No Border 1:1 (Experimental)". */
#define CFG_NO_BORDER_DEFAULT   false

/* FastSlow = 0 | 1 (the user's 2026-09-28 request): FAST / SLOW beside the
 * avatar when a judgement was early / late (render.c draw_fast_slow); the
 * options row "FAST / SLOW".  Default on. */
#define CFG_FAST_SLOW_DEFAULT   true

/* NetLogOn = 0 | 1 (the user's 2026-09-28 request: "the network logging ...
 * introduces lag like every half a second"): 1 opens the live link (NetLog)
 * and the diag stream (Diag); 0, the default, runs neither -- no sockets, no
 * per-second SD writes.  The options row "Network log". */
#define CFG_NETLOG_ON_DEFAULT   false

/* Fov = the field-of-view zoom of the chart's camera (the user's request: a
 * slider for songs that are hard to read).  Multiplies the game's 75 degrees
 * (render_project.h RENDER_CAM_FOVY_DEG); 1.0 is the game's own. */
#define CFG_FOV_DEFAULT         1.0f
#define CFG_FOV_MIN             0.5f
#define CFG_FOV_MAX             1.6f

/* Sort = the song list's order (the user's request, 2026-09-21; the WWP
 * select screen's own sort options): default (the manifest's id order),
 * title, the selected difficulty's level, BPM or genre; SortDesc reverses it. */
#define CFG_SORT_DEFAULT        0        /* Sort = default */
#define CFG_SORT_TITLE          1        /* Sort = title */
#define CFG_SORT_LEVEL          2        /* Sort = level  (the chosen difficulty's lv_std) */
#define CFG_SORT_BPM            3        /* Sort = bpm */
#define CFG_SORT_GENRE          4        /* Sort = genre */
#define CFG_SORT_COUNT          5

/* M6 (docs/camera.md 5): which projection draws the play field.  `game` is
 * the chart's own camera track (the .wcam sidecar beside the .wch; a chart
 * without one gets render_project.c's PROVISIONAL default keyframe) through
 * the 75-degree portrait frustum, cropped as the Switch's 1:1 Gameplay
 * Aspect Ratio crops it; `fixed` is PLAN.md 3.1's orthographic (x, z) view,
 * the M2-M5 picture.  The value maps to render_project.h RenderProjMode
 * (config.c is portable and does not include it). */
#define CFG_CAMERA_FIXED        0        /* Camera = fixed (also 0) */
#define CFG_CAMERA_GAME         1        /* Camera = game  (also 1) */
#define CFG_CAMERA_DEFAULT      CFG_CAMERA_GAME

typedef struct Config {
	/* -- game-rules.md 1.1, retail (read-only after config_init) -- */
	s32   judg_time_offset_ms;                 /* 0 */
	s32   game_time_offset_ms;                 /* -20 (Switch; the clock uses game_time_offset_3ds_ms) */
	s32   game_begin_time_offset_ms;           /* 500 */
	s32   great_min_time_ms;                   /* 34 */
	float mark_miss_time_beats;                /* 0.45 */
	float miss_lead_base_bpm;                  /* 170 */
	s32   lever_chattering_time_ms;            /* 100 */
	s32   free_tap_disable_time_ms;            /* 200 */
	s32   free_tap_disable_after_miss;         /* 1 */
	s32   scratch_enable_time_ms;              /* 300 */
	s32   beat_enable_time_ms;                 /* 250 */
	s32   hold_safe_frame;                     /* 0 */
	s32   slide_hold_safe_frame;               /* 0 */
	float longshot_judgetime_offset_rate;      /* 0.25 */
	s32   miss_timing_override_ms[WWP_DIFF_COUNT];   /* 120 x4 */
	s32   unmute_timing_override_ms[WWP_DIFF_COUNT]; /* 120 x4 */
	s32   limit_timing_override_ms[WWP_DIFF_COUNT];  /* 120 x4 */
	s32   mute_timing_override_ms[WWP_DIFF_COUNT];   /* 0 x4 */
	s32   slide_offset_timing_ms;              /* 34 */
	float normal_mark_hit_rate[4];             /* MISS, GOOD, COOL, GREAT = 1000, 1000, 65, 35 */
	float long_mark_hit_rate[4];               /* MISS, GOOD, COOL, GREAT = 0, 40, 60, 80 */
	bool  song_beats;                          /* UGCC: beat lengths are the song's (the arcade), else 60000 / miss_lead_base_bpm (rules.h) */

	/* -- PLAN.md 2.5, user keys of sdmc:/wwp/wwp.cfg (mutable) -- */
	s32   game_time_offset_3ds_ms;             /* GameTimeOffset3ds = -20: starts at the Switch value; the 3DS output latency is calibrated here (audio.md 6.3) */
	s32   user_bgm_offset_ms;                  /* UserBgmOffset = 0 */
	s32   user_judge_offset_ms;                /* UserJudgeOffset = 0 */
	bool  autoplay;                            /* Autoplay = 0 */
	char  replay[CFG_PATH_LEN];                /* Replay = <path or empty>: playback file; empty = HID */
	s32   volume;                              /* Volume = 100 (0..100, BGM and SE) */
	s32   se_volume;                           /* SeVolume = 100 (0..100): the SEs' own gain, on top of Volume (the user's request, 2026-09-21) */
	s32   se_set;                              /* SeSet = 0 (the song's own bank, audio.md 5.1) or 1..8: force a judgement SE bank */
	s32   item;                                /* Item = 0 (none) or 1..ITEM_COUNT-1: the play item (boot/item.dat ids; UGCC docs/items.md): the judge's are SAFE / SUPER SAFE / JUST / IMPOSSIBLE / BREAK, the chart's EASY TARGET / ONE HAND */
	s32   item_toggles;                        /* ItemToggles = a bit per item id: Wai Wai Party's free on / off items (MIRROR, NO WAY, REVERSE, HIDDEN, SUDDEN, JUST, STEALTH) beside the one Item */
	bool  fx;                                  /* Fx = 1: the optional additive extras (approach rings, hit bursts, guide lines); 0 = off, a hardware fill-rate bisect */
	s32   title;                               /* Title = -1 auto (the title unless Autoplay/Replay/InputScript), 1 always, 0 never */
	s32   title_art;                           /* TitleArt = -1 auto (the level class from progress) or 0..TITLE_REC_COUNT-1: the arcade player title the title screen shows (tools/gc1ex_titles.py) */
	bool  debug_screen;                        /* DebugScreen = 1: bottom page on at boot */
	s32   song;                                /* Song = 0: manifest index M2/SELECT starts from (main.c contract) */
	s32   difficulty;                          /* Difficulty = 0..3 (WWP_DIFF_*) for the M2 hard-coded start */
	char  input_script[CFG_PATH_LEN];          /* InputScript = <path or empty>: docs/input-script.md, loaded once in BOOT (input_script_load) */
	bool  se;                                  /* Se = 1: load the SE set at boot (audio_se_load_all); 0 = no SEs at all, for A/B tests */
	s8    auto_start;                          /* AutoStart = 0/1: start Song=/Difficulty= right after BOOT without a key (M5 select screen);
	                                              -1 = key absent: 1 when Autoplay or Replay is set (the M2-M4 harness flow), else 0 */
	s32   dual;                                /* Dual = 0|1 (CFG_DUAL_*): EXPERIMENTAL dual-screen field, docs/dual-screen.md; default 0 */
	s32   hinge_gap;                           /* HingeGap = <px> (0..CFG_HINGE_GAP_MAX): canvas rows between the two screens; default 96 (a guess) */
	float dual_zoom;                           /* DualZoom = <factor> (CFG_DUAL_ZOOM_MIN..MAX): px per game unit relative to the letterbox; default 1.0 */
	/* -- the render round (docs/hud-3ds.md 3.1, docs/dual-screen.md 8.5) -- */
	float hud_scale;                           /* HudScale = 1.0..3.0 (2.0): the score/chain/gauge/labels/tag group size */
	float hud_alpha;                           /* HudAlpha = 0.2..1.0 (0.65): that group's opacity */
	float judge_scale;                         /* JudgeScale = 1.0..3.0 (1.5): the judgement words' size multiplier */
	s32   dual_hud;                            /* DualHud = bottom | top (CFG_DUAL_HUD_*): Dual = 1's HUD band; default bottom */
	float dual_dist;                           /* DualDist = 0.5..3.0 (1.6): the Dual = 1|2 camera distance multiplier */
	float dual_pitch_deg;                      /* DualPitch = -45..45 (20): the eye raised about the target */
	float dual_anchor;                         /* DualAnchor = 0.0..1.0 (0.50): the avatar's row down the bottom screen */
	s32   aspect;                              /* Aspect = 1:1 | full (CFG_ASPECT_*): the game camera's crop on the top screen; default 1:1 (Dual = 0) */
	bool  no_border;                           /* NoBorder = 0|1: 1 = no black bars outside the 1:1 square (the options row "No Border 1:1 (Experimental)"); default 0 */
	bool  fast_slow;                           /* FastSlow = 0|1: FAST / SLOW beside the avatar; default 1 */
	bool  netlog_on;                           /* NetLogOn = 0|1: the live link + the diag stream at all; default 0 */
	float fov;                                 /* Fov = 0.5..1.6 (1.0): the chart camera's FOV zoom (render_set_fov) */
	s32   sort;                                /* Sort = default|title|level|bpm|genre (CFG_SORT_*): the song list's order */
	bool  sort_desc;                           /* SortDesc = 0/1: reverse that order */
	char  avatar[CFG_PATH_LEN];                /* Avatar = <name or empty>: sdmc:/wwp/avatars/<name>.t3x as the in-play character (tools/avatar2t3x.py); empty = the built-in crab */
	bool  preview;                             /* Preview = 1: play a short BGM preview of the highlighted song on the SELECT screen (the user's request, 2026-09-22) */
	s32   camera;                              /* Camera = fixed | game (CFG_CAMERA_*): the projection, docs/camera.md; default game */
	bool  stage;                               /* Stage = 1: the 3D stage layer (docs/render-stage.md) drawn under the play field; 0 = off, the A/B control for its cost */
	bool  uncapped;
	bool  howto;
	bool  diag;                                /* Diag = 1: write sdmc:/wwp/diag.log and open the live link (diag.h, netlog.h) */
	char  netlog[CFG_PATH_LEN];                /* NetLog = auto | <ip>[:<port>] | off: the live diagnostic link (netlog.h).  Opened at BOOT regardless of Diag (the PC sends `diag 1`); "auto" = UDP discovery, "off" disables it */
	bool  loaded;                              /* true when config_load found and read the file */
} Config;

/* Fill every rule field from the CFG_* retail values and every user key with
 * its PLAN.md 2.5 default.  Idempotent; call before config_load(). */
void config_init(void);

/* Parse `path` (CFG_FILE on the device) as "key = value" lines: '#' or ';'
 * starts a comment, whitespace is trimmed, keys are matched case-sensitively
 * against the 2.5 names (GameTimeOffset3ds, UserBgmOffset, UserJudgeOffset,
 * Autoplay, Replay, Volume, DebugScreen, Song, Difficulty, AutoStart), the
 * harness keys (InputScript, Se; docs/input-script.md) and the dual-screen
 * keys (Dual, HingeGap, DualZoom; docs/dual-screen.md 3 -- DualZoom is the
 * one float key, strtod) and the projection key (Camera = fixed | game,
 * case-insensitive, or 0 | 1; docs/camera.md 5) and the stage switch
 * (Stage = 0 | 1, a bool; docs/render-stage.md), unknown keys are
 * ignored, a missing or unreadable file leaves the defaults.  Rule fields are
 * never overridden by the file (game-rules.md 1.1: the constants are baked).
 * Returns true if the file was read. */
bool config_load(const char* path);

/* Write the live user keys back as "key = value" lines (the in-game options
 * screen saves through this; the file's comments are not preserved).  The
 * fields are written in the order config_init sets them.  Returns false when
 * the file cannot be opened. */
bool config_save(const char* path);

/* One line of the same grammar, for PC tests and a future in-game editor.
 * Returns true if `line` named a known key and was applied. */
bool config_apply_line(const char* line);

/* The live table.  Modules keep the pointer; it never moves. */
const Config* config_get(void);

/* AutoStart resolved (config.h auto_start): the key's value, or when the key
 * is absent 1 iff Autoplay or Replay is set -- the M2-M4 builds started the
 * preselected song without a key press, and the acceptance harness and the
 * oracle flow depend on that (PLAN.md 5 M5, main.c SELECT).  Pure. */
static inline bool config_auto_start(const Config* c)
{
	if (c->auto_start >= 0) return c->auto_start != 0;
	return c->autoplay || c->replay[0] != '\0';
}

/* The judgement-time chain of PLAN.md 1.3 / game-rules.md 3.1 from a game
 * time: judge = game + JudgTimeOffset + UserJudgeOffset.  Pure. */
static inline s32 config_judge_from_game_ms(const Config* c, s32 game_time_ms)
{
	return game_time_ms + c->judg_time_offset_ms + c->user_judge_offset_ms;
}

#endif /* WWP_CONFIG_H */
