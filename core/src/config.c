/*
 * config.c -- implements PLAN.md section 8 "config.h / config.c" (M2) and
 * PLAN.md 2.5: every judgement key of game-rules.md 1.1 baked at its retail
 * value (config_init copies the CFG_* constants into the struct; nothing
 * ever writes those fields again), and the user keys of sdmc:/wwp/wwp.cfg
 * parsed as "key = value" lines -- unknown keys ignored, missing or
 * unreadable file = defaults -- plus the two harness keys of
 * docs/input-script.md (InputScript = <path>, Se = 0/1), the M5 key
 * AutoStart = 0/1 (absent = 1 iff Autoplay or Replay is set, config.h
 * config_auto_start), the EXPERIMENTAL dual-screen keys of
 * docs/dual-screen.md 3 (Dual = 0|1|2, HingeGap = <px>, DualZoom = <factor>)
 * and the M6 projection key Camera = fixed | game (docs/camera.md 5), and
 * the 3D-stage switch Stage = 0 | 1 (docs/render-stage.md; default 1), and
 * the render round's seven keys: the four HUD keys of docs/hud-3ds.md 3.1
 * (HudScale, HudAlpha, JudgeScale, DualHud = bottom | top) and the three
 * dual-camera-offset keys of docs/dual-screen.md 8.5 (DualDist, DualPitch,
 * DualAnchor).
 *
 * Portable: porttypes.h + <stdio.h>/<string.h>/<stdlib.h> only, so
 * tools/config_test.c compiles this file on the PC unchanged.  No allocation.
 */
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <ctype.h>

#include "config.h"
#include "rules.h"

static Config g_cfg;

/* ---- defaults --------------------------------------------------------- */

void config_init(void)
{
	Config* c = &g_cfg;
	memset(c, 0, sizeof *c);

	/* game-rules.md 1.1, retail system.cfg (pristine; never in the user file) */
	c->judg_time_offset_ms            = CFG_JUDG_TIME_OFFSET_MS;
	c->game_time_offset_ms            = CFG_GAME_TIME_OFFSET_MS;
	c->game_begin_time_offset_ms      = CFG_GAME_BEGIN_TIME_OFFSET_MS;
	c->great_min_time_ms              = CFG_GREAT_MIN_TIME_MS;
	c->mark_miss_time_beats           = CFG_MARK_MISS_TIME_BEATS;
	c->miss_lead_base_bpm             = CFG_MISS_LEAD_BASE_BPM;
	c->lever_chattering_time_ms       = CFG_LEVER_CHATTERING_TIME_MS;
	c->free_tap_disable_time_ms       = CFG_FREE_TAP_DISABLE_TIME_MS;
	c->free_tap_disable_after_miss    = CFG_FREE_TAP_DISABLE_AFTER_MISS;
	c->scratch_enable_time_ms         = CFG_SCRATCH_ENABLE_TIME_MS;
	c->beat_enable_time_ms            = CFG_BEAT_ENABLE_TIME_MS;
	c->hold_safe_frame                = CFG_HOLD_SAFE_FRAME;
	c->slide_hold_safe_frame          = CFG_SLIDE_HOLD_SAFE_FRAME;
	c->longshot_judgetime_offset_rate = CFG_LONGSHOT_JUDGETIME_OFFSET_RATE;
	for (int d = 0; d < WWP_DIFF_COUNT; d++) {
		c->miss_timing_override_ms[d]   = CFG_MISS_TIMING_OVERRIDE_MS;
		c->unmute_timing_override_ms[d] = CFG_UNMUTE_TIMING_OVERRIDE_MS;
		c->limit_timing_override_ms[d]  = CFG_LIMIT_TIMING_OVERRIDE_MS;
		c->mute_timing_override_ms[d]   = CFG_MUTE_TIMING_OVERRIDE_MS;
	}
	c->slide_offset_timing_ms         = CFG_SLIDE_OFFSET_TIMING_MS;
	c->normal_mark_hit_rate[0]        = CFG_NORMAL_MARK_HIT_RATE_MISS;
	c->normal_mark_hit_rate[1]        = CFG_NORMAL_MARK_HIT_RATE_GOOD;
	c->normal_mark_hit_rate[2]        = CFG_NORMAL_MARK_HIT_RATE_COOL;
	c->normal_mark_hit_rate[3]        = CFG_NORMAL_MARK_HIT_RATE_GREAT;
	c->long_mark_hit_rate[0]          = CFG_LONG_MARK_HIT_RATE_MISS;
	c->long_mark_hit_rate[1]          = CFG_LONG_MARK_HIT_RATE_GOOD;
	c->long_mark_hit_rate[2]          = CFG_LONG_MARK_HIT_RATE_COOL;
	c->long_mark_hit_rate[3]          = CFG_LONG_MARK_HIT_RATE_GREAT;

	/* PLAN.md 2.5 user keys, defaults */
	c->game_time_offset_3ds_ms = CFG_GAME_TIME_OFFSET_MS;   /* starts at the Switch's -20 (PLAN.md 1.3) */
	c->user_bgm_offset_ms      = 0;
	c->user_judge_offset_ms    = 0;
	c->autoplay                = false;
	c->replay[0]               = '\0';
	c->volume                  = 100;
	c->se_volume               = 100;                      /* the SEs' own gain (SeVolume) */
	c->se_set                  = 0;                        /* the song's own judgement SE bank (SeSet) */
	c->item                    = 0;                        /* no play item (Item) */
	c->item_toggles            = 0;                        /* no on / off items (ItemToggles) */
	c->fx                      = true;                     /* the additive extras (Fx) */
	c->title                   = -1;                       /* the title screen: auto */
	c->title_art               = -1;                       /* the title screen's arcade title: auto (the level class) */
	c->debug_screen            = false;                    /* the stats page is OFF by default (the user's 2026-09-23 perf round: drawing it costs ~5.5 ms at 804 MHz / ~16 ms at 268, which is the difference between 60 and 30 fps on an old 3DS); SELECT toggles it */
	c->song                    = 0;
	c->difficulty              = WWP_DIFF_EASY;
	c->input_script[0]         = '\0';                      /* docs/input-script.md: no script */
	c->se                      = true;
	c->auto_start              = -1;                        /* absent: follows Autoplay / Replay (config_auto_start) */
	c->dual                    = CFG_DUAL_OFF;              /* docs/dual-screen.md 3: off, the letterbox */
	c->hinge_gap               = CFG_HINGE_GAP_DEFAULT;
	c->dual_zoom               = CFG_DUAL_ZOOM_DEFAULT;
	/* the render round (docs/hud-3ds.md 3.1, docs/dual-screen.md 8.5) */
	c->hud_scale               = CFG_HUD_SCALE_DEFAULT;
	c->hud_alpha               = CFG_HUD_ALPHA_DEFAULT;
	c->judge_scale             = CFG_JUDGE_SCALE_DEFAULT;
	c->dual_hud                = CFG_DUAL_HUD_DEFAULT;
	c->dual_dist               = CFG_DUAL_DIST_DEFAULT;
	c->dual_pitch_deg          = CFG_DUAL_PITCH_DEFAULT;
	c->dual_anchor             = CFG_DUAL_ANCHOR_DEFAULT;
	c->aspect                  = CFG_ASPECT_DEFAULT;       /* 1:1 on the single screen (2026-09-21) */
	c->no_border               = CFG_NO_BORDER_DEFAULT;    /* the 1:1 border bars on */
	c->fast_slow               = CFG_FAST_SLOW_DEFAULT;    /* FAST / SLOW beside the avatar */
	c->netlog_on               = CFG_NETLOG_ON_DEFAULT;    /* no link, no diag stream unless asked for */
	c->fov                     = CFG_FOV_DEFAULT;
	c->sort                    = CFG_SORT_GENRE;           /* the genre folders (the user's 2026-09-28 ask) */
	c->sort_desc               = false;
	c->avatar[0]               = '\0';                     /* the built-in crab until wwp.cfg Avatar names one */
	c->preview                 = true;                      /* SELECT plays a short BGM preview of the highlighted song */
	c->camera                  = CFG_CAMERA_DEFAULT;        /* docs/camera.md 5: the game's camera */
	c->stage                   = true;                      /* docs/render-stage.md: the 3D stage drawn; Stage = 0 is the A/B control */
	c->uncapped                = false;                     /* Uncapped = 1: do not wait for VBlank (the game is frame-rate independent: the clock is the audio position) */
	c->howto                   = true;                      /* HowToPlay = 1: the pre-song note guide (render.h render_draw_howto) */
	c->diag                    = false;                     /* Diag: the on-device diagnostic log + the live link */
	strcpy(c->netlog, "auto");                              /* NetLog: discover the PC (netlog.h) */
	c->loaded                  = false;
}

/* rules.h (UGCC): a game's own rules for the play at `d`; the judge reads the
 * per-difficulty rows at index 0 (judge.c judge_window_for), so the play's row
 * goes into all four. */
void config_apply_rules(const GameRules* r, int d)
{
	Config* c = &g_cfg;
	int k;
	if (d < 0) d = 0;
	if (d > 3) d = 3;
	c->judg_time_offset_ms = r->judg_time_offset_ms;
	c->game_time_offset_ms = r->game_time_offset_ms;
	c->great_min_time_ms = r->great_min_time_ms;
	c->scratch_enable_time_ms = r->scratch_enable_time_ms;
	c->beat_enable_time_ms = r->beat_enable_time_ms;
	c->lever_chattering_time_ms = r->lever_chattering_time_ms;
	c->hold_safe_frame = r->hold_safe_frame;
	c->slide_hold_safe_frame = r->slide_hold_safe_frame;
	c->mark_miss_time_beats = r->mark_miss_time_beats;
	c->longshot_judgetime_offset_rate = r->longshot_rate;
	for (k = 0; k < WWP_DIFF_COUNT; k++) {
		c->miss_timing_override_ms[k] = r->miss[d];
		c->unmute_timing_override_ms[k] = r->unmute[d];
		c->limit_timing_override_ms[k] = r->limit[d];
		c->mute_timing_override_ms[k] = r->mute[d];
	}
	c->slide_offset_timing_ms = r->slide_offset_ms;   /* 0 = 0.2 beat (judge.c) */
	c->song_beats = r->song_beats;
	for (k = 0; k < 4; k++) {
		c->normal_mark_hit_rate[k] = r->normal_rate[k];
		c->long_mark_hit_rate[k] = r->long_rate[k];
	}
}

const Config* config_get(void)
{
	return &g_cfg;
}

/* ---- the line grammar ------------------------------------------------- */

/* trim leading/trailing whitespace in place; returns the start */
static char* cfg_trim(char* s)
{
	while (*s && isspace((unsigned char)*s)) s++;
	size_t n = strlen(s);
	while (n > 0 && isspace((unsigned char)s[n - 1])) s[--n] = '\0';
	return s;
}

/* strtol with the whole value consumed (trailing whitespace allowed);
 * false and *out untouched otherwise */
static bool cfg_parse_int(const char* v, s32* out)
{
	if (*v == '\0') return false;
	char* end = NULL;
	long x = strtol(v, &end, 10);
	if (end == v) return false;
	while (*end && isspace((unsigned char)*end)) end++;
	if (*end != '\0') return false;
	if (x > 0x7fffffffL) x = 0x7fffffffL;
	if (x < -0x7fffffffL - 1) x = -0x7fffffffL - 1;
	*out = (s32)x;
	return true;
}

/* strtod with the whole value consumed (trailing whitespace allowed), finite;
 * false and *out untouched otherwise.  "1", "1.5", ".75" all parse. */
static bool cfg_parse_float(const char* v, float* out)
{
	if (*v == '\0') return false;
	char* end = NULL;
	double x = strtod(v, &end);
	if (end == v) return false;
	while (*end && isspace((unsigned char)*end)) end++;
	if (*end != '\0') return false;
	if (!(x == x) || x > 1e9 || x < -1e9) return false;     /* NaN / inf / absurd */
	*out = (float)x;
	return true;
}

/* 0/1, true/false, yes/no, on/off (case-insensitive) */
static bool cfg_parse_bool(const char* v, bool* out)
{
	s32 i;
	if (cfg_parse_int(v, &i)) { *out = (i != 0); return true; }
	char low[8];
	size_t n = strlen(v);
	if (n == 0 || n >= sizeof low) return false;
	for (size_t k = 0; k < n; k++) low[k] = (char)tolower((unsigned char)v[k]);
	low[n] = '\0';
	if (!strcmp(low, "true") || !strcmp(low, "yes") || !strcmp(low, "on"))   { *out = true;  return true; }
	if (!strcmp(low, "false") || !strcmp(low, "no") || !strcmp(low, "off")) { *out = false; return true; }
	return false;
}

static s32 cfg_clamp(s32 v, s32 lo, s32 hi)
{
	return v < lo ? lo : (v > hi ? hi : v);
}

static float cfg_clampf(float v, float lo, float hi)
{
	return v < lo ? lo : (v > hi ? hi : v);
}

/* DualHud = bottom | top (case-insensitive), or 0 | 1; false and *out
 * untouched otherwise (docs/hud-3ds.md 3.1). */
static bool cfg_parse_dual_hud(const char* v, s32* out)
{
	char low[8];
	size_t n = strlen(v);
	s32 i;
	if (cfg_parse_int(v, &i)) {
		if (i != CFG_DUAL_HUD_BOTTOM && i != CFG_DUAL_HUD_TOP) return false;
		*out = i;
		return true;
	}
	if (n == 0 || n >= sizeof low) return false;
	for (size_t k = 0; k < n; k++) low[k] = (char)tolower((unsigned char)v[k]);
	low[n] = '\0';
	if (!strcmp(low, "bottom")) { *out = CFG_DUAL_HUD_BOTTOM; return true; }
	if (!strcmp(low, "top"))    { *out = CFG_DUAL_HUD_TOP;    return true; }
	return false;
}

/* Aspect = 1:1 | full (case-insensitive), or 0 | 1; false and *out untouched
 * otherwise (the 2026-09-21 screen key). */
static bool cfg_parse_aspect(const char* v, s32* out)
{
	char low[8];
	size_t n = strlen(v);
	s32 i;
	if (cfg_parse_int(v, &i)) {
		if (i != CFG_ASPECT_SQUARE && i != CFG_ASPECT_FULL) return false;
		*out = i;
		return true;
	}
	if (n == 0 || n >= sizeof low) return false;
	for (size_t k = 0; k < n; k++) low[k] = (char)tolower((unsigned char)v[k]);
	low[n] = '\0';
	if (!strcmp(low, "1:1") || !strcmp(low, "square")) { *out = CFG_ASPECT_SQUARE; return true; }
	if (!strcmp(low, "full") || !strcmp(low, "wide"))  { *out = CFG_ASPECT_FULL;   return true; }
	return false;
}

/* Sort = default | title | level | bpm | genre (case-insensitive), or 0..4;
 * false and *out untouched otherwise (the 2026-09-21 sort keys). */
static bool cfg_parse_sort(const char* v, s32* out)
{
	static const char* const names[CFG_SORT_COUNT] = { "default", "title", "level", "bpm", "genre" };
	char low[12];
	size_t n = strlen(v);
	s32 i;
	if (cfg_parse_int(v, &i)) {
		if (i < 0 || i >= CFG_SORT_COUNT) return false;
		*out = i;
		return true;
	}
	if (n == 0 || n >= sizeof low) return false;
	for (size_t k = 0; k < n; k++) low[k] = (char)tolower((unsigned char)v[k]);
	low[n] = '\0';
	for (i = 0; i < CFG_SORT_COUNT; i++)
		if (!strcmp(low, names[i])) { *out = i; return true; }
	return false;
}

/* Camera = fixed | game (case-insensitive), or 0 | 1; false and *out
 * untouched otherwise (docs/camera.md 5). */
static bool cfg_parse_camera(const char* v, s32* out)
{
	char low[8];
	size_t n = strlen(v);
	s32 i;
	if (cfg_parse_int(v, &i)) {
		if (i != CFG_CAMERA_FIXED && i != CFG_CAMERA_GAME) return false;
		*out = i;
		return true;
	}
	if (n == 0 || n >= sizeof low) return false;
	for (size_t k = 0; k < n; k++) low[k] = (char)tolower((unsigned char)v[k]);
	low[n] = '\0';
	if (!strcmp(low, "fixed")) { *out = CFG_CAMERA_FIXED; return true; }
	if (!strcmp(low, "game"))  { *out = CFG_CAMERA_GAME;  return true; }
	return false;
}

/* a path value into a CFG_PATH_LEN field, truncated; empty = the feature off */
static void cfg_copy_path(char* dst, const char* val)
{
	size_t n = strlen(val);
	if (n >= CFG_PATH_LEN) n = CFG_PATH_LEN - 1;
	memcpy(dst, val, n);
	dst[n] = '\0';
}

bool config_apply_line(const char* line)
{
	char buf[CFG_PATH_LEN + 64];
	size_t n = strlen(line);
	if (n >= sizeof buf) n = sizeof buf - 1;
	memcpy(buf, line, n);
	buf[n] = '\0';

	/* '#' or ';' starts a comment, anywhere on the line */
	for (char* p = buf; *p; p++) {
		if (*p == '#' || *p == ';') { *p = '\0'; break; }
	}
	char* eq = strchr(buf, '=');
	if (!eq) return false;
	*eq = '\0';
	char* key = cfg_trim(buf);
	char* val = cfg_trim(eq + 1);
	if (*key == '\0') return false;

	/* a quoted value keeps its inside verbatim (paths with spaces) */
	size_t vn = strlen(val);
	if (vn >= 2 && ((val[0] == '"' && val[vn - 1] == '"') || (val[0] == '\'' && val[vn - 1] == '\''))) {
		val[vn - 1] = '\0';
		val++;
	}

	Config* c = &g_cfg;
	s32 i; bool b;
	if (!strcmp(key, "GameTimeOffset3ds")) { if (cfg_parse_int(val, &i)) c->game_time_offset_3ds_ms = cfg_clamp(i, -1000, 1000); return true; }
	if (!strcmp(key, "UserBgmOffset"))     { if (cfg_parse_int(val, &i)) c->user_bgm_offset_ms      = cfg_clamp(i, -1000, 1000); return true; }
	if (!strcmp(key, "UserJudgeOffset"))   { if (cfg_parse_int(val, &i)) c->user_judge_offset_ms    = cfg_clamp(i, -1000, 1000); return true; }
	if (!strcmp(key, "Autoplay"))          { if (cfg_parse_bool(val, &b)) c->autoplay = b; return true; }
	if (!strcmp(key, "Replay"))            { cfg_copy_path(c->replay, val); return true; }
	if (!strcmp(key, "InputScript"))       { cfg_copy_path(c->input_script, val); return true; }
	if (!strcmp(key, "Se"))                { if (cfg_parse_bool(val, &b)) c->se = b; return true; }
	if (!strcmp(key, "AutoStart"))         { if (cfg_parse_bool(val, &b)) c->auto_start = b ? 1 : 0; return true; }
	if (!strcmp(key, "Volume"))            { if (cfg_parse_int(val, &i)) c->volume = cfg_clamp(i, 0, 100); return true; }
	if (!strcmp(key, "SeVolume"))          { if (cfg_parse_int(val, &i)) c->se_volume = cfg_clamp(i, 0, 100); return true; }
	if (!strcmp(key, "SeSet"))             { if (cfg_parse_int(val, &i)) c->se_set = cfg_clamp(i, 0, 8); return true; }
	if (!strcmp(key, "Item"))              { if (cfg_parse_int(val, &i)) c->item = cfg_clamp(i, 0, 21); return true; }   /* 0 = none, 1..21 the boot/item.dat order */
	if (!strcmp(key, "ItemToggles"))       { if (cfg_parse_int(val, &i)) c->item_toggles = (s32)((u32)i & 0x3fffffu); return true; }   /* bit id: an on / off item */
	if (!strcmp(key, "Fx"))                { if (cfg_parse_bool(val, &b)) c->fx = b; return true; }
	if (!strcmp(key, "Title"))             { if (cfg_parse_bool(val, &b)) c->title = b ? 1 : 0; return true; }
	if (!strcmp(key, "TitleArt"))          { if (cfg_parse_int(val, &i)) c->title_art = cfg_clamp(i, -1, 4095); return true; }   /* the arcade player-title index; -1 = auto */
	if (!strcmp(key, "DebugScreen"))       { if (cfg_parse_bool(val, &b)) c->debug_screen = b; return true; }
	if (!strcmp(key, "Song"))              { if (cfg_parse_int(val, &i)) c->song = i < 0 ? 0 : i; return true; }
	if (!strcmp(key, "Difficulty"))        { if (cfg_parse_int(val, &i)) c->difficulty = cfg_clamp(i, 0, WWP_DIFF_COUNT - 1); return true; }
	/* docs/dual-screen.md 3 (EXPERIMENTAL) */
	if (!strcmp(key, "Dual"))              { if (cfg_parse_int(val, &i)) c->dual = cfg_clamp(i, CFG_DUAL_OFF, CFG_DUAL_PLAY); return true; }
	if (!strcmp(key, "HingeGap"))          { if (cfg_parse_int(val, &i)) c->hinge_gap = cfg_clamp(i, 0, CFG_HINGE_GAP_MAX); return true; }
	if (!strcmp(key, "DualZoom"))          { float z; if (cfg_parse_float(val, &z)) c->dual_zoom = z < CFG_DUAL_ZOOM_MIN ? CFG_DUAL_ZOOM_MIN : z > CFG_DUAL_ZOOM_MAX ? CFG_DUAL_ZOOM_MAX : z; return true; }
	/* docs/hud-3ds.md 3.1 (the render round) */
	if (!strcmp(key, "HudScale"))          { float v; if (cfg_parse_float(val, &v)) c->hud_scale = cfg_clampf(v, CFG_HUD_SCALE_MIN, CFG_HUD_SCALE_MAX); return true; }
	if (!strcmp(key, "HudAlpha"))          { float v; if (cfg_parse_float(val, &v)) c->hud_alpha = cfg_clampf(v, CFG_HUD_ALPHA_MIN, CFG_HUD_ALPHA_MAX); return true; }
	if (!strcmp(key, "JudgeScale"))        { float v; if (cfg_parse_float(val, &v)) c->judge_scale = cfg_clampf(v, CFG_JUDGE_SCALE_MIN, CFG_JUDGE_SCALE_MAX); return true; }
	if (!strcmp(key, "DualHud"))           { cfg_parse_dual_hud(val, &c->dual_hud); return true; }
	/* docs/dual-screen.md 8.5 (the dual camera offset) */
	if (!strcmp(key, "DualDist"))          { float v; if (cfg_parse_float(val, &v)) c->dual_dist = cfg_clampf(v, CFG_DUAL_DIST_MIN, CFG_DUAL_DIST_MAX); return true; }
	if (!strcmp(key, "DualPitch"))         { float v; if (cfg_parse_float(val, &v)) c->dual_pitch_deg = cfg_clampf(v, CFG_DUAL_PITCH_MIN, CFG_DUAL_PITCH_MAX); return true; }
	if (!strcmp(key, "DualAnchor"))        { float v; if (cfg_parse_float(val, &v)) c->dual_anchor = cfg_clampf(v, CFG_DUAL_ANCHOR_MIN, CFG_DUAL_ANCHOR_MAX); return true; }
	/* the 2026-09-21 screen keys */
	if (!strcmp(key, "Aspect"))            { cfg_parse_aspect(val, &c->aspect); return true; }
	if (!strcmp(key, "NoBorder"))          { if (cfg_parse_bool(val, &b)) c->no_border = b; return true; }
	if (!strcmp(key, "FastSlow"))          { if (cfg_parse_bool(val, &b)) c->fast_slow = b; return true; }
	if (!strcmp(key, "NetLogOn"))          { if (cfg_parse_bool(val, &b)) c->netlog_on = b; return true; }
	if (!strcmp(key, "Fov"))               { float v; if (cfg_parse_float(val, &v)) c->fov = cfg_clampf(v, CFG_FOV_MIN, CFG_FOV_MAX); return true; }
	if (!strcmp(key, "Sort"))              { cfg_parse_sort(val, &c->sort); return true; }
	if (!strcmp(key, "SortDesc"))          { if (cfg_parse_bool(val, &b)) c->sort_desc = b; return true; }
	if (!strcmp(key, "Avatar"))            { cfg_copy_path(c->avatar, val); return true; }
	if (!strcmp(key, "Preview"))           { if (cfg_parse_bool(val, &b)) c->preview = b; return true; }
	/* docs/camera.md 5 (M6) */
	if (!strcmp(key, "Camera"))            { cfg_parse_camera(val, &c->camera); return true; }
	/* docs/render-stage.md (the 3D stage): the layer's on/off switch */
	if (!strcmp(key, "Stage"))             { if (cfg_parse_bool(val, &b)) c->stage = b; return true; }
	if (!strcmp(key, "Uncapped"))          { if (cfg_parse_bool(val, &b)) c->uncapped = b; return true; }
	if (!strcmp(key, "HowToPlay"))         { if (cfg_parse_bool(val, &b)) c->howto = b; return true; }
	if (!strcmp(key, "Diag"))              { if (cfg_parse_bool(val, &b)) c->diag = b; return true; }
	if (!strcmp(key, "NetLog"))            { cfg_copy_path(c->netlog, val); return true; }
	return false;   /* unknown key: ignored (PLAN.md 2.5) */
}

bool config_load(const char* path)
{
	FILE* f = fopen(path, "r");
	if (!f) return false;
	char line[CFG_PATH_LEN + 64];
	while (fgets(line, sizeof line, f)) {
		/* a line longer than the buffer: drop its tail (nothing legal is that long) */
		if (!strchr(line, '\n') && !feof(f)) {
			int ch;
			while ((ch = fgetc(f)) != EOF && ch != '\n') { }
		}
		config_apply_line(line);
	}
	fclose(f);
	g_cfg.loaded = true;
	return true;
}

bool config_save(const char* path)
{
#ifdef WWP_GPU_DIAG
	/* the hardware GPU diagnostic build runs on sdmc:/wwp/gpudiag.txt's
	 * in-memory overrides (gpudiag.h): the user's wwp.cfg is never written */
	(void)path;
	return true;
#else
	FILE* f = fopen(path, "w");
	const Config* c = &g_cfg;
	if (!f) return false;
	fprintf(f, "# Untitled Groove Coaster Clone -- user config (written by the in-game options screen)\n");
	fprintf(f, "GameTimeOffset3ds = %ld\n", (long)c->game_time_offset_3ds_ms);
	fprintf(f, "UserBgmOffset = %ld\n", (long)c->user_bgm_offset_ms);
	fprintf(f, "UserJudgeOffset = %ld\n", (long)c->user_judge_offset_ms);
	fprintf(f, "Volume = %ld\n", (long)c->volume);
	fprintf(f, "SeVolume = %ld\n", (long)c->se_volume);
	fprintf(f, "SeSet = %ld\n", (long)c->se_set);
	fprintf(f, "Item = %ld\n", (long)c->item);
	fprintf(f, "ItemToggles = %ld\n", (long)c->item_toggles);
	fprintf(f, "Fx = %d\n", c->fx ? 1 : 0);
	fprintf(f, "Autoplay = %d\n", c->autoplay ? 1 : 0);
	fprintf(f, "AutoStart = %d\n", c->auto_start >= 0 ? c->auto_start : (config_auto_start(c) ? 1 : 0));
	fprintf(f, "DebugScreen = %d\n", c->debug_screen ? 1 : 0);
	fprintf(f, "Se = %d\n", c->se ? 1 : 0);
	fprintf(f, "Song = %ld\n", (long)c->song);
	fprintf(f, "Difficulty = %ld\n", (long)c->difficulty);
	fprintf(f, "Replay = \"%s\"\n", c->replay);
	fprintf(f, "InputScript = \"%s\"\n", c->input_script);
	fprintf(f, "Dual = %ld\n", (long)c->dual);
	fprintf(f, "HingeGap = %ld\n", (long)c->hinge_gap);
	fprintf(f, "DualZoom = %.2f\n", (double)c->dual_zoom);
	fprintf(f, "DualDist = %.2f\n", (double)c->dual_dist);
	fprintf(f, "DualPitch = %.0f\n", (double)c->dual_pitch_deg);
	fprintf(f, "DualAnchor = %.2f\n", (double)c->dual_anchor);
	fprintf(f, "DualHud = %s\n", c->dual_hud == CFG_DUAL_HUD_TOP ? "top" : "bottom");
	fprintf(f, "Camera = %s\n", c->camera == CFG_CAMERA_FIXED ? "fixed" : "game");
	fprintf(f, "Stage = %d\n", c->stage ? 1 : 0);
	fprintf(f, "Uncapped = %d\n", c->uncapped ? 1 : 0);
	fprintf(f, "HowToPlay = %d\n", c->howto ? 1 : 0);
	fprintf(f, "Diag = %d\n", c->diag ? 1 : 0);
	fprintf(f, "NetLog = \"%s\"\n", c->netlog);
	fprintf(f, "HudScale = %.2f\n", (double)c->hud_scale);
	fprintf(f, "HudAlpha = %.2f\n", (double)c->hud_alpha);
	fprintf(f, "JudgeScale = %.2f\n", (double)c->judge_scale);
	fprintf(f, "Aspect = %s\n", c->aspect == CFG_ASPECT_FULL ? "full" : "1:1");
	fprintf(f, "NoBorder = %d\n", c->no_border ? 1 : 0);
	fprintf(f, "FastSlow = %d\n", c->fast_slow ? 1 : 0);
	fprintf(f, "NetLogOn = %d\n", c->netlog_on ? 1 : 0);
	fprintf(f, "Fov = %.2f\n", (double)c->fov);
	fprintf(f, "Sort = %s\n", c->sort == CFG_SORT_TITLE ? "title" : c->sort == CFG_SORT_LEVEL ? "level" :
	                         c->sort == CFG_SORT_BPM ? "bpm" : c->sort == CFG_SORT_GENRE ? "genre" : "default");
	fprintf(f, "SortDesc = %d\n", c->sort_desc ? 1 : 0);
	fprintf(f, "Avatar = \"%s\"\n", c->avatar);
	fprintf(f, "Preview = %d\n", c->preview ? 1 : 0);
	fprintf(f, "TitleArt = %ld\n", (long)c->title_art);
	if (fclose(f) != 0) return false;
	return true;
#endif
}
