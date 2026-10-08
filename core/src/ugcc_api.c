/*
 * ugcc_api.c -- implements include/ugcc_core.h over the wwp3ds engine
 * modules (chart, judge, score, render_project, config) and input_sides.
 *
 * The play steps the judge in 1 ms increments between the times the front
 * end reports (docs/PLAN.md 2): the judge then sees the same sequence of
 * instants whatever the frame rate, and the autoplay -- synthesised inside
 * the step -- plays identically at 30 or 540 fps.  A 3DS replay record is
 * the exception: it is one judge call at its own time, as on the console, so
 * a console replay reproduces the console's result.
 */
#include <math.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#define UGCC_CORE_BUILD
#include "../include/ugcc_core.h"

#include "chart.h"
#include "config.h"
#include "gamedir.h"
#include "input_sides.h"
#include "items.h"
#include "judge.h"
#include "media.h"
#include "render_project.h"
#include "score.h"
#include "src_chart.h"
#include "stage.h"
#include "rules.h"
#include "project.h"
#include "stagebuild.h"
#include "export.h"
#include "importer.h"
#include "difficulty.h"
#include "ufile.h"
#include "mediaw.h"
#include "picture.h"
#include "png.h"

extern const char* chart_last_reason;   /* chart.c */

struct UgccChart {
	Chart         chart;
	GameRules     rules;           /* the game's judge rules (Wai Wai Party's for a bare .wch) */
	TimingList    lists[TL_COUNT]; /* the chart's own timing lists (rules.h) */
	RenderCamKey* keys;
	u32           key_count;
	float         dist_scale;
	char          stem[32];
	char          path[1024];      /* the game's chart file (a stage reads it again), "" for a .wch */
};

#define UGCC_EVENT_Q 4096u

static struct {
	bool       cfg_ready;
	bool       active;
	bool       autoplay;
	bool       started;          /* the first update has fixed the start time */
	UgccChart* c;
	s32        now;              /* the judge's time */
	UgccInput  in;               /* the input in force since the last update */
	InputFrame prev;
	bool       have_prev;
	UgccEvent  q[UGCC_EVENT_Q];
	u32        q_head, q_count;
	u32        dropped;
} P;

static char g_err[256];

static void set_err(const char* what, const char* detail)
{
	snprintf(g_err, sizeof g_err, "%s%s%s", what, detail && detail[0] ? ": " : "", detail ? detail : "");
}

static void cfg_ready(void)
{
	if (!P.cfg_ready) { config_init(); P.cfg_ready = true; }
}

int32_t ugcc_api_version(void) { return UGCC_API_VERSION; }
const char* ugcc_last_error(void) { return g_err; }

int32_t ugcc_struct_size(int32_t which)
{
	switch (which) {
	case UGCC_STRUCT_CHART_INFO:    return (int32_t)sizeof(UgccChartInfo);
	case UGCC_STRUCT_NOTE:          return (int32_t)sizeof(UgccNote);
	case UGCC_STRUCT_RAIL_POINT:    return (int32_t)sizeof(UgccRailPoint);
	case UGCC_STRUCT_CAMERA:        return (int32_t)sizeof(UgccCamera);
	case UGCC_STRUCT_INPUT:         return (int32_t)sizeof(UgccInput);
	case UGCC_STRUCT_REPLAY_RECORD: return (int32_t)sizeof(UgccReplayRecord);
	case UGCC_STRUCT_EVENT:         return (int32_t)sizeof(UgccEvent);
	case UGCC_STRUCT_MARK_STATE:    return (int32_t)sizeof(UgccMarkState);
	case UGCC_STRUCT_PLAY_STATE:    return (int32_t)sizeof(UgccPlayState);
	case UGCC_STRUCT_RESULT:        return (int32_t)sizeof(UgccResult);
	case UGCC_STRUCT_GAME_INFO:     return (int32_t)sizeof(UgccGameInfo);
	case UGCC_STRUCT_SONG:          return (int32_t)sizeof(UgccSong);
	case UGCC_STRUCT_AUDIO_INFO:    return (int32_t)sizeof(UgccAudioInfo);
	case UGCC_STRUCT_IMAGE_INFO:    return (int32_t)sizeof(UgccImageInfo);
	case UGCC_STRUCT_STAGE_INFO:    return (int32_t)sizeof(UgccStageInfo);
	case UGCC_STRUCT_MODEL_INFO:    return (int32_t)sizeof(UgccModelInfo);
	case UGCC_STRUCT_STAGE_ITEM:    return (int32_t)sizeof(UgccStageItem);
	case UGCC_STRUCT_STAGE_ENV:     return (int32_t)sizeof(UgccStageEnv);
	case UGCC_STRUCT_SPAWNER:       return (int32_t)sizeof(UgccSpawner);
	case UGCC_STRUCT_BUILD_OPTIONS: return (int32_t)sizeof(UgccBuildOptions);
	case UGCC_STRUCT_BUILD_RESULT:  return (int32_t)sizeof(UgccBuildResult);
	case UGCC_STRUCT_ISSUE:         return (int32_t)sizeof(UgccIssue);
	case UGCC_STRUCT_EXPORT_RESULT: return (int32_t)sizeof(UgccExportResult);
	case UGCC_STRUCT_EXPORT_FILE:   return (int32_t)sizeof(UgccExportFile);
	case UGCC_STRUCT_MODEL_REPORT:  return (int32_t)sizeof(UgccModelReport);
	case UGCC_STRUCT_PICTURE_REPORT: return (int32_t)sizeof(UgccPictureReport);
	case UGCC_STRUCT_CAM_KEY:       return (int32_t)sizeof(UgccCamKey);
	default:                        return -1;
	}
}

void ugcc_config_reset(void)
{
	config_init();
	P.cfg_ready = true;
}

int32_t ugcc_config_line(const char* line)
{
	cfg_ready();
	return line && config_apply_line(line) ? 1 : 0;
}

/* ---- charts ------------------------------------------------------------ */

/* A game's own chart file (.dat / .dat.gz), read natively (src_chart.h). */
static UgccChart* chart_from_source(const char* path, const char* stem, float dist_scale)
{
	UgccChart* c;
	SrcChart s;
	char why[256];
	const char* e = src_chart_read(path, stem, &s, why, sizeof why);
	if (e) { set_err(path, e); return NULL; }
	c = (UgccChart*)calloc(1, sizeof *c);
	if (!c) { src_chart_free(&s); set_err("chart", "out of memory"); return NULL; }
	chart_last_reason = "";
	if (!chart_load_blob(s.blob, s.size, &c->chart)) {        /* takes the blob */
		s.blob = NULL;
		src_chart_free(&s);
		set_err(path, chart_last_reason);
		free(c);
		return NULL;
	}
	/* max_chain_ref: the converter's gcrules.py max chain = the core's own
	 * all-GREAT simulation (score.h; M3 acceptance 1 of wwp3ds) */
	((WchHeader*)c->chart.blob)->max_chain_ref = score_theo_max_chain(&c->chart);
	c->keys = s.keys;
	c->key_count = s.key_count;
	memcpy(c->lists, s.lists, sizeof c->lists);
	rules_defaults(&c->rules);
	c->dist_scale = dist_scale > 0.0f ? dist_scale : 1.0f;
	snprintf(c->path, sizeof c->path, "%s", path);
	memcpy(c->stem, c->chart.hdr->stem, sizeof c->stem);
	c->stem[sizeof c->stem - 1] = '\0';
	return c;
}

UgccChart* ugcc_chart_load(const char* wch_path)
{
	UgccChart* c;
	char cam[512];
	const char *slash, *base;
	size_t n;
	g_err[0] = '\0';
	if (!wch_path) { set_err("chart", "no path"); return NULL; }
	if (src_chart_is_source_name(wch_path)) return chart_from_source(wch_path, NULL, 1.0f);
	c = (UgccChart*)calloc(1, sizeof *c);
	if (!c) { set_err("chart", "out of memory"); return NULL; }
	chart_last_reason = "";
	if (!chart_load(wch_path, &c->chart)) {
		set_err(wch_path, chart_last_reason);
		free(c);
		return NULL;
	}
	c->dist_scale = 1.0f;
	if (render_cam_track_path(wch_path, cam, sizeof cam)) {
		c->keys = (RenderCamKey*)calloc(RENDER_WCAM_MAX_KEYS, sizeof *c->keys);
		if (c->keys) {
			c->key_count = render_cam_track_load(cam, c->keys, RENDER_WCAM_MAX_KEYS, &c->dist_scale);
			if (!c->key_count) { free(c->keys); c->keys = NULL; }
		}
		if (!(c->dist_scale > 0.0f)) c->dist_scale = 1.0f;
	}
	slash = strrchr(wch_path, '/');
	base = strrchr(wch_path, '\\');
	if (!slash || (base && base > slash)) slash = base;
	base = slash ? slash + 1 : wch_path;
	n = strcspn(base, ".");
	if (n >= sizeof c->stem) n = sizeof c->stem - 1;
	memcpy(c->stem, base, n);
	return c;
}

void ugcc_chart_free(UgccChart* c)
{
	if (!c) return;
	if (P.active && P.c == c) ugcc_play_end();
	chart_free(&c->chart);
	free(c->keys);
	free(c);
}

int32_t ugcc_chart_image(const UgccChart* c, uint8_t* out, int32_t cap)
{
	if (!c || !c->chart.blob) return 0;
	if (out && cap >= (int32_t)c->chart.blob_size) memcpy(out, c->chart.blob, c->chart.blob_size);
	return (int32_t)c->chart.blob_size;
}

int32_t ugcc_chart_camera_image(const UgccChart* c, uint8_t* out, int32_t cap)
{
	int32_t size;
	if (!c) return 0;
	size = 16 + (int32_t)(c->key_count * sizeof(RenderCamKey));
	if (out && cap >= size) {
		u32 v = RENDER_WCAM_VERSION, cnt = c->key_count;
		memcpy(out, RENDER_WCAM_MAGIC, 4);
		memcpy(out + 4, &v, 4);                     /* little-endian hosts, as the .wch */
		memcpy(out + 8, &cnt, 4);
		memcpy(out + 12, &c->dist_scale, 4);
		if (cnt) memcpy(out + 16, c->keys, cnt * sizeof(RenderCamKey));
	}
	return size;
}

void ugcc_chart_info(const UgccChart* c, UgccChartInfo* out)
{
	if (!out) return;
	memset(out, 0, sizeof *out);
	if (!c) return;
	out->note_count = (int32_t)c->chart.note_count;
	out->dual_count = (int32_t)c->chart.dual_count;
	out->rail_count = (int32_t)c->chart.rail_count;
	out->bpm_count = (int32_t)c->chart.bpm_count;
	out->last_note_ms = (int32_t)c->chart.last_note_ms;
	out->rail_end_ms = (int32_t)c->chart.rail_end_ms;
	out->end_ms = (int32_t)lroundf(c->chart.hdr->p0_s * 1000.0f);
	out->src_version = (int32_t)c->chart.hdr->src_version;
	out->max_chain_ref = (int32_t)c->chart.hdr->max_chain_ref;
	out->cam_key_count = (int32_t)c->key_count;
	out->cam_dist_scale = c->dist_scale;
	memcpy(out->stem, c->stem, sizeof out->stem);
}

static void note_out(const UgccChart* c, const WchNote* n, UgccNote* o)
{
	float xyz[3];
	o->time_ms = (int32_t)n->time_ms;
	o->end_ms = n->end_ms ? (int32_t)n->end_ms : (int32_t)n->time_ms;
	o->type = n->type;
	o->flags = n->flags;
	o->dual = (n->dual == WCH_DUAL_NONE) ? -1 : (int32_t)n->dual;
	o->dir_deg = n->fB_deg;
	o->theta_deg = (P.active && P.c == c) ? judge_slide_theta_deg(n) : NAN;
	chart_rail_at(&c->chart, (s32)n->time_ms, xyz);
	o->pos[0] = xyz[0]; o->pos[1] = xyz[1]; o->pos[2] = xyz[2];
	{
		/* the mark's time on screen: its window ends t + 120 (+ 34 for a SLIDE) at retail
		 * settings, or at the hold's end (wwp3ds render_mark_lifetime) */
		s32 we = chart_note_is_sustained(n) ? (s32)n->end_ms : (s32)n->time_ms + 120 + (n->type == WCH_TYPE_SLIDE ? 34 : 0), ap, va;
		float beat = chart_beat_ms_at(&c->chart, (s32)n->time_ms);
		render_mark_lifetime(n, beat, we, &ap, &va);
		o->appear_ms = ap;
		o->vanish_ms = va;
		/* the fly-in (0x741a8..0x742dc, 0x4bbc0; types other than SLIDE HOLD): from the arrow vector's
		 * head onto the rail, between the appear time + fE beats and the mark's time - fF beats */
		o->fly[0] = o->fly[1] = o->fly[2] = 0.0f;
		o->fly_from_ms = o->fly_to_ms = 0;
		o->bounce_a = o->bounce_ph = 0.0f;
		if (n->flag_25 && n->type != WCH_TYPE_SLIDE_HOLD && n->fA != 0.0f) {
			float yaw = n->fB_deg * (float)(3.14159265358979 / 180.0), el = n->fC_deg * (float)(3.14159265358979 / 180.0);
			o->fly[0] = n->fA * cosf(el) * sinf(yaw);
			o->fly[1] = n->fA * sinf(el);
			o->fly[2] = n->fA * cosf(el) * cosf(yaw);
			o->fly_from_ms = ap + (s32)lroundf(n->fE * beat);
			o->fly_to_ms = (s32)n->time_ms - (s32)lroundf(n->fF * beat);
			/* BOUND (small >= 1): the bounce of 0x5e8f40, its hitLen and phase set at load (0x5ecb0e..0x5ecb8b:
			 * 2 - g43 above 1 -- fsubrp; asin -- the CRT's fpatan form); the game asserts hitLen within [-1, 1] */
			if ((s32)n->small >= 1) {
				float a = n->g43 > 1.0f ? 2.0f - n->g43 : n->g43;
				if (a < -1.0f) a = -1.0f;
				if (a > 1.0f) a = 1.0f;
				o->bounce_a = a;
				o->bounce_ph = asinf(a) + (float)n->small * 3.14159265f;
			}
		}
	}
	/* the hit effect: list s16[1]; clip s16[3], else s16[2] (docs/hit-effects.md) */
	o->fx_list = n->s16_1;
	o->fx_clip = n->s16_1 < 0 ? -1 : n->s16_3 >= 0 ? n->s16_3 : n->s16_2 >= 0 ? n->s16_2 : -1;
	o->fx_dir = n->kind;
	o->spark_list = (n->s16_5 >= 0 && n->s16_6 >= 0) ? n->s16_5 : -1;
	o->spark_clip = (n->s16_5 >= 0 && n->s16_6 >= 0) ? n->s16_6 : -1;
	/* the guide line (0x64c332, a SLIDE's twin 0x64c93b): flag_26 on a mark that is not a SLIDE HOLD
	 * (the first path skips types 2 and 10, the twin draws type 2's) nor an AD-LIB (0x5e8b50); its far end
	 * pos + arrow (the arrow vector 0x5e01a0, every mark's), or pos + hitLen x arrow on a mark that bounces
	 * (0x5e8f40: small >= 1, not type 10 -- with or without the fly-in) */
	{
		float yaw = n->fB_deg * (float)(3.14159265358979 / 180.0), el = n->fC_deg * (float)(3.14159265358979 / 180.0);
		o->arrow[0] = n->fA * cosf(el) * sinf(yaw);
		o->arrow[1] = n->fA * sinf(el);
		o->arrow[2] = n->fA * cosf(el) * cosf(yaw);
		o->guide = (n->flag_26 && n->type != WCH_TYPE_SLIDE_HOLD && !n->flags) ? 1 : 0;
		o->guide_reach = 1.0f;
		if ((s32)n->small >= 1 && n->type != WCH_TYPE_SLIDE_HOLD) {
			float a = n->g43 > 1.0f ? 2.0f - n->g43 : n->g43;
			o->guide_reach = a < -1.0f ? -1.0f : a > 1.0f ? 1.0f : a;
		}
	}
	o->rgba = n->color;
	o->fx_rgba = n->color2;
}

int32_t ugcc_chart_notes(const UgccChart* c, int32_t first, int32_t count, UgccNote* out)
{
	int32_t i, n = 0;
	if (!c || !out || first < 0 || count <= 0) return 0;
	for (i = first; i < (int32_t)c->chart.note_count && n < count; i++) note_out(c, &c->chart.notes[i], &out[n++]);
	return n;
}

int32_t ugcc_chart_duals(const UgccChart* c, int32_t first, int32_t count, UgccNote* out)
{
	int32_t i, n = 0;
	if (!c || !out || first < 0 || count <= 0) return 0;
	for (i = first; i < (int32_t)c->chart.dual_count && n < count; i++) note_out(c, &c->chart.dual[i], &out[n++]);
	return n;
}

int32_t ugcc_chart_rail(const UgccChart* c, int32_t first, int32_t count, UgccRailPoint* out)
{
	int32_t i, n = 0;
	if (!c || !out || first < 0 || count <= 0) return 0;
	for (i = first; i < (int32_t)c->chart.rail_count && n < count; i++, n++) {
		const WchRail* r = &c->chart.rail[i];
		out[n].time_ms = (int32_t)r->time_ms;
		out[n].pos[0] = r->x; out[n].pos[1] = r->y; out[n].pos[2] = r->z;
		out[n].cum_len = r->cum_len;
	}
	return n;
}

void ugcc_chart_rail_at(const UgccChart* c, int32_t t_ms, float out_xyz[3])
{
	if (!c || !out_xyz) return;
	chart_rail_at(&c->chart, t_ms, out_xyz);
}

int32_t ugcc_chart_bpm_at(const UgccChart* c, int32_t t_ms) { return c ? (int32_t)chart_bpm_at(&c->chart, t_ms) : 0; }
float ugcc_chart_beat_at(const UgccChart* c, int32_t t_ms) { return c ? chart_beat_at(&c->chart, t_ms) : 0.0f; }

/* ---- camera -------------------------------------------------------------- */

void ugcc_camera_at(const UgccChart* c, int32_t t_ms, UgccCamera* out)
{
	RenderCamPose pose;
	float scale;
	int k;
	if (!out) return;
	memset(out, 0, sizeof *out);
	if (!c) return;
	render_cam_pose_at(c->keys ? c->keys : render_cam_default_key(), c->keys ? c->key_count : 1u,
	                   c->chart.rail, c->chart.rail_count, t_ms, true, &pose);
	/* render_cam_update_game: eye = target + (eye - target) * the song's distance multiplier */
	scale = c->dist_scale > 0.0f ? c->dist_scale : 1.0f;
	for (k = 0; k < 3; k++) {
		out->target[k] = pose.target[k];
		out->eye[k] = pose.target[k] + (pose.eye[k] - pose.target[k]) * scale;
		out->up[k] = pose.up[k];
	}
	out->persp = pose.persp;
	out->fovy_deg = RENDER_CAM_FOVY_DEG;
	out->near_z = RENDER_CAM_NEAR;
	out->far_z = RENDER_CAM_FAR * (scale > 1.0f ? scale : 1.0f);
	out->frame_aspect = RENDER_CAM_ASPECT;
}

_Static_assert(sizeof(UgccCamKey) == sizeof(RenderCamKey), "UgccCamKey is RenderCamKey");

void ugcc_camera_eval(const UgccCamKey* keys, int32_t key_count, const UgccRailPoint* rail, int32_t rail_count,
                      float dist_scale, const int32_t* times, int32_t count, UgccCamera* out)
{
	WchRail* wr;
	int32_t i, k;
	float scale = dist_scale > 0.0f ? dist_scale : 1.0f;
	if (!out || !times || count <= 0) return;
	memset(out, 0, (size_t)count * sizeof *out);
	if (!rail || rail_count <= 0) return;
	wr = (WchRail*)calloc((size_t)rail_count, sizeof *wr);
	if (!wr) return;
	for (i = 0; i < rail_count; i++) {
		wr[i].time_ms = (u32)(rail[i].time_ms < 0 ? 0 : rail[i].time_ms);
		wr[i].x = rail[i].pos[0];
		wr[i].y = rail[i].pos[1];
		wr[i].z = rail[i].pos[2];
		wr[i].cum_len = rail[i].cum_len;
		if (i > 0) {
			float dx = wr[i].x - wr[i - 1].x, dy = wr[i].y - wr[i - 1].y, dz = wr[i].z - wr[i - 1].z;
			wr[i - 1].seg_len = sqrtf(dx * dx + dy * dy + dz * dz);
		}
	}
	for (i = 0; i < count; i++) {
		RenderCamPose pose;
		/* a UgccCamKey is a RenderCamKey byte for byte */
		render_cam_pose_at(keys && key_count > 0 ? (const RenderCamKey*)keys : render_cam_default_key(), keys && key_count > 0 ? (u32)key_count : 1u,
		                   wr, (u32)rail_count, times[i], true, &pose);
		for (k = 0; k < 3; k++) {
			out[i].target[k] = pose.target[k];
			out[i].eye[k] = pose.target[k] + (pose.eye[k] - pose.target[k]) * scale;
			out[i].up[k] = pose.up[k];
		}
		out[i].persp = pose.persp;
		out[i].fovy_deg = RENDER_CAM_FOVY_DEG;
		out[i].near_z = RENDER_CAM_NEAR;
		out[i].far_z = RENDER_CAM_FAR * (scale > 1.0f ? scale : 1.0f);
		out[i].frame_aspect = RENDER_CAM_ASPECT;
	}
	free(wr);
}

/* ---- play ------------------------------------------------------------------ */

static void q_push(const JudgeEvent* e)
{
	UgccEvent* o;
	if (P.q_count >= UGCC_EVENT_Q) { P.dropped++; return; }
	o = &P.q[(P.q_head + P.q_count) % UGCC_EVENT_Q];
	o->note = e->note;
	o->result = e->result;
	o->kind = e->kind;
	o->delta_ms = e->delta_ms;
	o->side = e->side;
	o->adlib = e->adlib;
	P.q_count++;
}

static void drain_judge(void)
{
	JudgeEvent ev[JUDGE_MAX_EVENTS];
	u32 n, i;
	while ((n = judge_poll(ev, JUDGE_MAX_EVENTS)) > 0)
		for (i = 0; i < n; i++) {
			score_apply(&ev[i]);
			q_push(&ev[i]);
		}
}

/* one judge instant with the input in force */
static void step(s32 t)
{
	InputFrame f;
	memset(&f, 0, sizeof f);
	if (P.autoplay) {
		autoplay_input(t, &f, P.have_prev ? &P.prev : NULL);
		f.source = INPUT_SRC_AUTOPLAY;
	} else {
		bool held[IN_SIDES], dv[IN_SIDES];
		float deg[IN_SIDES];
		int sd;
		for (sd = 0; sd < IN_SIDES; sd++) {
			held[sd] = P.in.held[sd] != 0;
			dv[sd] = P.in.dir_valid[sd] != 0;
			deg[sd] = P.in.dir_deg[sd];
		}
		input_sides_from_state(&f, held, dv, deg, P.have_prev ? &P.prev : NULL);
		f.source = INPUT_SRC_HID;
	}
	f.judge_time_ms = t;
	judge_update(t, &f);
	drain_judge();
	P.prev = f;
	P.have_prev = true;
}

int32_t ugcc_play_begin(UgccChart* c, int32_t difficulty, int32_t autoplay)
{
	g_err[0] = '\0';
	if (!c) { set_err("play", "no chart"); return 0; }
	if (P.active) ugcc_play_end();
	cfg_ready();
	if (difficulty < 0) difficulty = 0;
	if (difficulty > 3) difficulty = 3;
	/* the game's own judge rules at this difficulty, the chart's lists where it sets no window (rules.h) */
	config_apply_rules(&c->rules, difficulty);
	judge_set_timing_lists(c->lists);
	/* the chart items (EASY TARGET, ONE HAND) change the marks first (items.c) */
	if (!chart_apply_item(&c->chart, config_get()->item)) { set_err("play", "out of memory"); return 0; }
	if (!judge_init(&c->chart, config_get())) { set_err("play", "judge_init failed"); return 0; }
	judge_set_camera_track(c->keys, c->keys ? c->key_count : 0u);
	if (difficulty < 0) difficulty = 0;
	if (difficulty > 3) difficulty = 3;
	if (!score_init(&c->chart, (u8)difficulty)) { judge_free(); set_err("play", "score_init failed"); return 0; }
	memset(&P.in, 0, sizeof P.in);
	memset(&P.prev, 0, sizeof P.prev);
	P.have_prev = false;
	P.q_head = P.q_count = 0;
	P.dropped = 0;
	P.c = c;
	P.autoplay = autoplay != 0;
	P.started = false;
	P.now = 0;
	P.active = true;
	if (P.autoplay) autoplay_begin(&c->chart, -0x40000000);
	return 1;
}

void ugcc_play_update(int32_t judge_ms, const UgccInput* in)
{
	if (!P.active) return;
	if (!P.started) {
		P.started = true;
		P.now = judge_ms - 1;
	}
	if (judge_ms < P.now) judge_ms = P.now;
	/* the input in force so far, 1 ms at a time, up to the instant before the change */
	while (P.now + 1 < judge_ms) step(++P.now);
	if (in) P.in = *in;
	else memset(&P.in, 0, sizeof P.in);
	P.now = judge_ms;
	step(P.now);
}

void ugcc_play_update_replay(const UgccReplayRecord* rec)
{
	InputFrame f;
	s32 t;
	if (!P.active || !rec) return;
	t = rec->judge_time_ms;
	if (P.started && t < P.now) t = P.now;
	P.started = true;
	memset(&f, 0, sizeof f);
	input_derive_sides(&f, rec->held_mask, (s16)(rec->lx * 2), (s16)(rec->ly * 2), (s16)(rec->rx * 2), (s16)(rec->ry * 2),
	                   P.have_prev ? &P.prev : NULL);
	f.source = INPUT_SRC_REPLAY;
	f.judge_time_ms = t;
	judge_update(t, &f);
	drain_judge();
	P.prev = f;
	P.have_prev = true;
	P.now = t;
}

int32_t ugcc_play_events(UgccEvent* out, int32_t max)
{
	int32_t n = 0;
	if (!out) return 0;
	while (P.q_count && n < max) {
		out[n++] = P.q[P.q_head];
		P.q_head = (P.q_head + 1u) % UGCC_EVENT_Q;
		P.q_count--;
	}
	return n;
}

void ugcc_play_state(UgccPlayState* out)
{
	JudgeView v;
	const ScoreInformation* s;
	int k;
	if (!out) return;
	memset(out, 0, sizeof *out);
	if (!P.active) return;
	judge_get_view(&v);
	s = score_info();
	out->judge_ms = P.now;
	out->score = s ? s->base : 0.0f;
	out->chain = s ? (int32_t)s->chain_shown : 0;
	out->max_chain = s ? (int32_t)s->max_chain_shown : 0;
	out->gauge = s ? s->gauge : 0.0f;
	for (k = 0; k < 4; k++) out->counts[k] = (int32_t)v.counts[k];
	out->next_unjudged = (int32_t)v.next_unjudged;
	out->open = (int32_t)v.open;
	out->sustain_active = (int32_t)v.sustain_active;
	out->sustain_type = v.sustain_type;
	out->item_left = judge_item_left();
	out->events_dropped = (int32_t)P.dropped;
}

int32_t ugcc_play_marks(int32_t first, int32_t count, UgccMarkState* out)
{
	JudgeView v;
	int32_t i, n = 0;
	if (!P.active || !out || first < 0 || count <= 0) return 0;
	judge_get_view(&v);
	for (i = first; i < (int32_t)v.count && n < count; i++, n++) {
		const JudgeMarkView* m = &v.marks[i];
		out[n].result = m->result;
		out[n].kind = m->kind;
		out[n].delta_ms = m->delta_ms;
		out[n].time_ms = m->time_ms;
		out[n].ticks_done = m->ticks_done;
		out[n].ticks_total = m->ticks_total;
		out[n].open = m->open;
		out[n].held = m->held;
	}
	return n;
}

void ugcc_play_finish(int32_t judge_ms, UgccResult* out)
{
	ScoreResult r;
	int k;
	if (out) memset(out, 0, sizeof *out);
	if (!P.active) return;
	if (judge_ms < P.now) judge_ms = P.now;
	judge_finish(judge_ms);
	drain_judge();
	score_finalize(&r);
	if (!out) return;
	out->total = r.total;
	out->base = r.base;
	out->chain_score = r.chain_score;
	out->clear_bonus = r.clear_bonus;
	out->gauge = r.gauge;
	out->cleared = r.cleared;
	out->no_miss = r.no_miss;
	out->full_chain = r.full_chain;
	out->perfect = r.perfect;
	for (k = 0; k < 4; k++) out->counts[k] = (int32_t)r.counts[k];
	out->max_chain = (int32_t)r.max_chain;
	out->max_chain_pct = (int32_t)r.max_chain_pct;
	out->theo_max_chain = (int32_t)r.theo_max_chain;
	out->adlib_hit = (int32_t)r.adlib_hit;
	out->adlib_total = (int32_t)r.adlib_total;
	out->adlib_pct = (int32_t)r.adlib_pct;
	out->rank_idx = r.rank_idx;
	out->rank_ss = r.rank_ss;
	out->medal = r.medal;
	out->score_saved = (int32_t)r.score_saved;
}

void ugcc_play_end(void)
{
	if (!P.active) return;
	judge_free();
	P.active = false;
	P.c = NULL;
}

/* ---- game folders -------------------------------------------------------- */

struct UgccGame {
	GameDir d;
	char    found[1400];     /* ugcc_game_find's answer */
};

UgccGame* ugcc_game_open(const char* folder)
{
	UgccGame* g;
	const char* e;
	g_err[0] = '\0';
	g = (UgccGame*)calloc(1, sizeof *g);
	if (!g) { set_err("game", "out of memory"); return NULL; }
	e = gamedir_open(folder, &g->d);
	if (e) {
		set_err(folder ? folder : "game", e);
		free(g);
		return NULL;
	}
	return g;
}

UgccGame* ugcc_game_open_none(void)
{
	UgccGame* g;
	g_err[0] = '\0';
	g = (UgccGame*)calloc(1, sizeof *g);
	if (!g) { set_err("game", "out of memory"); return NULL; }
	gamedir_open_none(&g->d);
	return g;
}

void ugcc_game_close(UgccGame* g)
{
	if (!g) return;
	gamedir_close(&g->d);
	free(g);
}

void ugcc_game_info(const UgccGame* g, UgccGameInfo* out)
{
	if (!out) return;
	memset(out, 0, sizeof *out);
	if (!g) return;
	out->kind = g->d.kind;
	out->song_count = (int32_t)g->d.count;
	out->skipped = (int32_t)g->d.skipped;
	out->layers = (int32_t)g->d.root_count;
	out->fx_skin_count = (int32_t)g->d.skin_count;
	out->judg_time_offset_ms = g->d.rules.judg_time_offset_ms;
	out->game_time_offset_ms = g->d.rules.game_time_offset_ms;
	out->lever_chattering_ms = g->d.rules.lever_chattering_time_ms;
}

int32_t ugcc_game_add_songs(UgccGame* g, const char* folder)
{
	return g ? (int32_t)gamedir_add_custom(&g->d, folder) : 0;
}

const char* ugcc_game_root(const UgccGame* g) { return g ? g->d.root : ""; }

int32_t ugcc_game_note_count(const UgccGame* g) { return g ? (int32_t)g->d.note_count : 0; }

const char* ugcc_game_note(const UgccGame* g, int32_t index)
{
	return (g && index >= 0 && index < (int32_t)g->d.note_count) ? g->d.notes[index] : "";
}

const char* ugcc_game_layer(const UgccGame* g, int32_t index)
{
	return (g && index >= 0 && index < (int32_t)g->d.root_count) ? g->d.roots[index] : "";
}

int32_t ugcc_game_song(const UgccGame* g, int32_t index, UgccSong* out)
{
	const GdSong* s;
	int k;
	if (!out) return 0;
	memset(out, 0, sizeof *out);
	if (!g || index < 0 || index >= (int32_t)g->d.count) return 0;
	s = &g->d.songs[index];
	out->id = (int32_t)s->id;
	out->genre = (int32_t)s->genre;
	for (k = 0; k < UGCC_SLOTS; k++) {
		out->level[k] = (int32_t)s->level[k];
		out->has_chart[k] = s->has_chart[k] ? 1 : 0;
	}
	out->preview_start_ms = (int32_t)s->preview_start_ms;
	out->preview_end_ms = (int32_t)s->preview_end_ms;
	out->has_jacket = s->has_jacket ? 1 : 0;
	out->cam_dist_scale = s->cam_dist_scale;
	out->se_set = (int32_t)s->se_set;
	out->fx_skin = (int32_t)s->fx_skin;
	return 1;
}

const char* ugcc_game_fx_skin(const UgccGame* g, int32_t id, int32_t which)
{
	const char* v;
	if (!g || id < 0 || id >= (int32_t)g->d.skin_count) return "";
	v = which == 0 ? g->d.skin_name[id] : which == 1 ? g->d.skin_sheet[id] : which == 2 ? g->d.skin_key[id] : NULL;
	return v ? v : "";
}

const char* ugcc_game_song_text(const UgccGame* g, int32_t index, int32_t which)
{
	if (!g || index < 0 || index >= (int32_t)g->d.count || which < 0 || which >= GD_TEXT_COUNT) return "";
	return g->d.songs[index].text[which];
}

const char* ugcc_game_find(const UgccGame* g, const char* rel)
{
	UgccGame* m = (UgccGame*)g;
	if (!m || !gamedir_find(&m->d, rel, m->found, sizeof m->found)) return "";
	return m->found;
}

UgccChart* ugcc_game_chart_load(const UgccGame* g, int32_t index, int32_t slot)
{
	const GdSong* s;
	g_err[0] = '\0';
	if (!g || index < 0 || index >= (int32_t)g->d.count || slot < 0 || slot >= GD_SLOTS) {
		set_err("game", "no such song / chart slot");
		return NULL;
	}
	s = &g->d.songs[index];
	if (!s->has_chart[slot]) { set_err(s->text[GD_TEXT_TITLE], "no chart in this slot"); return NULL; }
	{
		UgccChart* c = chart_from_source(s->text[GD_TEXT_CHART_PATH + slot], s->text[GD_TEXT_CHART_STEM + slot],
		                                 s->cam_dist_scale);
		if (c) c->rules = g->d.rules;
		return c;
	}
}

UgccChart* ugcc_game_chart_load_path(const UgccGame* g, const char* path, float cam_dist_scale)
{
	UgccChart* c;
	g_err[0] = '\0';
	if (!g || !path) { set_err("chart", "no game / path"); return NULL; }
	c = chart_from_source(path, NULL, cam_dist_scale);
	if (c) c->rules = g->d.rules;
	return c;
}

/* ---- stage projects ----------------------------------------------------------- */

static PjIssues g_issues;

int32_t ugcc_project_build(const char* project, const char* songs_dir, const UgccBuildOptions* opt, const UgccGame* models_from,
                           UgccBuildResult* out)
{
	Project p;
	SbOptions o;
	char made[1100] = "";
	bool ok;
	pj_issues_free(&g_issues);
	memset(&p, 0, sizeof p);
	memset(&o, 0, sizeof o);
	o.only_diff = -1;
	o.from_beat = NAN;
	if (opt) {
		o.check_only = opt->check_only != 0;
		o.link_media = opt->link_media != 0;
		o.only_diff = opt->only_diff;
		o.from_beat = opt->from_beat;
		if (opt->game_models && models_from) o.models_from = &models_from->d;
	}
	ok = project && songs_dir && pj_load(project, &p, &g_issues);
	if (ok) ok = sb_write_song(&p, songs_dir, &o, made, sizeof made, &g_issues);
	else if (!project || !songs_dir) pj_issue(&g_issues, PJ_ERROR, "", NAN, "no project / songs folder");
	pj_free(&p);
	if (out) {
		memset(out, 0, sizeof *out);
		out->ok = ok ? 1 : 0;
		out->errors = (int32_t)g_issues.errors;
		out->warnings = (int32_t)g_issues.warnings;
		out->issues = (int32_t)g_issues.n;
		out->game_limits = (int32_t)g_issues.game_limits;
		snprintf(out->folder, sizeof out->folder, "%s", ok && !o.check_only ? made : "");
	}
	return ok ? 1 : 0;
}

int32_t ugcc_project_import(const UgccGame* g, int32_t index, int32_t style, const char* projects_dir, const char* name,
                            int32_t replace, UgccBuildResult* out)
{
	ImOptions o;
	char made[1400] = "";
	bool ok;
	pj_issues_free(&g_issues);
	o.style = style;
	o.name = name && name[0] ? name : NULL;
	o.replace = replace != 0;
	ok = g && projects_dir && index >= 0 && im_import(&g->d, (u32)index, &o, projects_dir, made, sizeof made, &g_issues);
	if (!g || !projects_dir) pj_issue(&g_issues, PJ_ERROR, "", NAN, "no game / projects folder");
	if (out) {
		memset(out, 0, sizeof *out);
		out->ok = ok ? 1 : 0;
		out->errors = (int32_t)g_issues.errors;
		out->warnings = (int32_t)g_issues.warnings;
		out->issues = (int32_t)g_issues.n;
		snprintf(out->folder, sizeof out->folder, "%s", made);
	}
	return ok ? 1 : 0;
}

static ExResult g_export;

int32_t ugcc_project_export(const char* project, const UgccGame* g, int32_t song_id, const char* out_dir, int32_t check_only,
                            const uint8_t* jacket_rgba, int32_t jacket_w, int32_t jacket_h, const UgccGame* models_from,
                            UgccExportResult* out)
{
	Project p;
	ExOptions o;
	bool ok;
	pj_issues_free(&g_issues);
	ex_result_free(&g_export);
	memset(&p, 0, sizeof p);
	memset(&o, 0, sizeof o);
	o.song_id = (u32)song_id;
	o.out_dir = out_dir;
	o.check_only = check_only != 0;
	o.models_from = models_from ? &models_from->d : NULL;
	if (jacket_rgba && jacket_w > 0 && jacket_h > 0) {
		o.jacket_rgba = jacket_rgba;
		o.jacket_w = (u32)jacket_w;
		o.jacket_h = (u32)jacket_h;
	}
	ok = project && g && out_dir && pj_load(project, &p, &g_issues);
	if (ok) ok = ex_export(&p, &g->d, &o, &g_export, &g_issues);
	else if (!project || !g || !out_dir) pj_issue(&g_issues, PJ_ERROR, "", NAN, "no project / game / folder");
	pj_free(&p);
	if (out) {
		memset(out, 0, sizeof *out);
		out->ok = ok ? 1 : 0;
		out->errors = (int32_t)g_issues.errors;
		out->warnings = (int32_t)g_issues.warnings;
		out->issues = (int32_t)g_issues.n;
		out->files = (int32_t)g_export.n;
		snprintf(out->root, sizeof out->root, "%s", g_export.root);
	}
	return ok ? 1 : 0;
}

int32_t ugcc_project_export_file(int32_t index, UgccExportFile* out)
{
	const ExFile* f;
	if (!out || index < 0 || index >= (int32_t)g_export.n) return 0;
	f = &g_export.v[index];
	memset(out, 0, sizeof *out);
	snprintf(out->rel, sizeof out->rel, "%s", f->rel);
	out->kind = f->kind;
	out->diff = f->diff;
	out->slot = f->slot;
	out->written = f->written ? 1 : 0;
	return 1;
}

int32_t ugcc_game_song_replaceable(const UgccGame* g, int32_t index, char* why, int32_t why_n)
{
	if (why && why_n > 0) why[0] = '\0';
	if (!g || index < 0 || index >= (int32_t)g->d.count) return 0;
	return ex_song_replaceable(&g->d, &g->d.songs[index], why, why && why_n > 0 ? (size_t)why_n : 0) ? 1 : 0;
}

int32_t ugcc_model_convert(const char* src, float scale, int32_t z_up, int32_t mirror, const char* dst, UgccModelReport* out)
{
	SbModel m;
	char why[200] = "";
	bool ok;
	int k;
	pj_issues_free(&g_issues);
	if (out) memset(out, 0, sizeof *out);
	ok = src && sb_model_from_file(src, scale > 0.0f ? scale : 1.0f, z_up != 0, mirror != 0, &m, why, sizeof why);
	if (ok) {
		const char* name = u_basename(src);
		sb_model_check(&m, name, false, &g_issues);
		if (dst && dst[0] && !u_write_all(dst, m.bytes, m.n)) { ok = false; snprintf(why, sizeof why, "cannot write %s", dst); }
	}
	if (out) {
		out->ok = ok ? 1 : 0;
		snprintf(out->error, sizeof out->error, "%s", ok ? "" : why[0] ? why : "no model");
		if (ok || m.bytes) {
			out->vertices = (int32_t)m.st.vertices;
			out->triangles = (int32_t)m.st.triangles;
			out->segments = (int32_t)m.st.segments;
			out->edges = (int32_t)m.st.edges;
			out->bytes = (int32_t)m.n;
			for (k = 0; k < 3; k++) { out->bbox_min[k] = m.mn[k]; out->bbox_max[k] = m.mx[k]; }
		}
		out->game_limits = (int32_t)g_issues.game_limits;
		out->issues = (int32_t)g_issues.n;
	}
	if (src && m.bytes) sb_model_free(&m);
	return ok ? 1 : 0;
}

int32_t ugcc_picture_convert(const char* src, int32_t colors, int32_t triangles, int32_t pixels, int32_t one_side, float scale,
                             uint8_t* rgba, int32_t rgba_cap, UgccPictureReport* out)
{
	PjModel pm;
	SbModel m;
	char why[200] = "";
	bool ok;
	u32 k;
	pj_issues_free(&g_issues);
	if (out) memset(out, 0, sizeof *out);
	memset(&pm, 0, sizeof pm);
	memset(&m, 0, sizeof m);
	snprintf(pm.name, sizeof pm.name, "%s", src ? u_basename(src) : "");
	pm.picture = true;
	pm.scale = scale > 0.0f ? scale : 1.0f;
	pm.pic_colors = colors < 2 ? 2 : colors > 32 ? 32 : (u32)colors;
	pm.pic_triangles = triangles < 100 ? 100 : (u32)triangles;
	pm.pic_pixels = pixels < 8 ? 8 : pixels > 512 ? 512 : (u32)pixels;
	pm.pic_one_side = one_side != 0;
	ok = src && sb_picture_from_file(src, &pm, &m, why, sizeof why);
	if (ok) for (k = 0; k < m.nlayers; k++) sb_model_check(&m.layer[k], pm.name, false, &g_issues);
	if (ok && rgba && rgba_cap > 0) {
		/* the picture as its layers show it (the same making again: it is quick, and the models are cached) */
		size_t n = 0;
		u8* raw = u_read_all(src, &n, 64u << 20);
		u8* img = NULL;
		u32 w, h;
		PicOptions o = { pm.pic_colors, pm.pic_triangles, pm.pic_pixels, !pm.pic_one_side, 10.0f * pm.scale };
		PicResult r;
		if (raw && !png_decode(raw, n, &img, &w, &h) && !pic_make(img, w, h, &o, &r)) {
			size_t need = (size_t)r.w * r.h * 4;
			if (need <= (size_t)rgba_cap) memcpy(rgba, r.rgba, need);
			pic_free(&r);
		}
		free(raw);
		free(img);
	}
	if (out) {
		out->ok = ok ? 1 : 0;
		snprintf(out->error, sizeof out->error, "%s", ok ? "" : why[0] ? why : "no picture");
		if (ok) {
			out->width = (int32_t)m.pic_w;
			out->height = (int32_t)m.pic_h;
			out->colors = (int32_t)m.nlayers;
			out->triangles = (int32_t)m.pic_triangles;
			out->fits = m.pic_fits ? 1 : 0;
			for (k = 0; k < m.nlayers; k++) {
				out->bytes += (int32_t)m.layer[k].n;
				if ((int32_t)m.layer[k].st.max_object_vertices > out->max_vertices) out->max_vertices = (int32_t)m.layer[k].st.max_object_vertices;
			}
		}
		out->game_limits = (int32_t)g_issues.game_limits;
		out->issues = (int32_t)g_issues.n;
	}
	sb_model_free(&m);
	return ok ? 1 : 0;
}

int32_t ugcc_chart_rate(const char* path, int32_t diff, float* out)
{
	DfFeatures f;
	float lv[DF_SCALES];
	int k;
	if (!path || !out || !df_rate_file(path, diff, &f, lv)) return 0;
	for (k = 0; k < DF_SCALES; k++) out[k] = lv[k];
	out[3] = f.nps;
	out[4] = f.peak;
	return 1;
}

int32_t ugcc_wav_write(const char* path, const float* pcm, int32_t frames, int32_t channels, int32_t rate)
{
	if (!path || !pcm || frames < 0 || channels < 1 || rate < 1) return 0;
	return mw_wav_write(path, pcm, (u64)frames, (u32)channels, (u32)rate) ? 1 : 0;
}

int32_t ugcc_project_issue(int32_t index, UgccIssue* out)
{
	const PjIssue* x;
	if (!out || index < 0 || index >= (int32_t)g_issues.n) return 0;
	x = &g_issues.v[index];
	memset(out, 0, sizeof *out);
	out->severity = x->severity;
	out->has_beat = isnan(x->beat) ? 0 : 1;
	out->beat = isnan(x->beat) ? 0.0 : x->beat;
	snprintf(out->file, sizeof out->file, "%s", x->file);
	snprintf(out->text, sizeof out->text, "%s", x->text);
	return 1;
}

/* ---- music ----------------------------------------------------------------- */

struct UgccAudio {
	MediaAudio a;
};

UgccAudio* ugcc_audio_open(const char* path)
{
	UgccAudio* a;
	const char* e;
	g_err[0] = '\0';
	if (!path) { set_err("audio", "no path"); return NULL; }
	a = (UgccAudio*)calloc(1, sizeof *a);
	if (!a) { set_err("audio", "out of memory"); return NULL; }
	e = media_audio_open(path, &a->a);
	if (e) { set_err(path, e); free(a); return NULL; }
	return a;
}

void ugcc_audio_info(const UgccAudio* a, UgccAudioInfo* out)
{
	if (!out) return;
	memset(out, 0, sizeof *out);
	if (!a) return;
	out->rate = (int32_t)a->a.rate;
	out->channels = (int32_t)a->a.channels;
	out->frames = (int32_t)a->a.frames;
}

int32_t ugcc_audio_read(UgccAudio* a, float* out, int32_t frames)
{
	return (a && out) ? media_audio_read(&a->a, out, frames) : 0;
}

int32_t ugcc_audio_seek(UgccAudio* a, int32_t frame)
{
	return (a && frame >= 0 && media_audio_seek(&a->a, (u64)frame)) ? 1 : 0;
}

void ugcc_audio_close(UgccAudio* a)
{
	if (!a) return;
	media_audio_close(&a->a);
	free(a);
}

/* ---- pictures ---------------------------------------------------------------- */

struct UgccImage {
	MediaImage m;
};

UgccImage* ugcc_image_load(const char* path)
{
	UgccImage* im;
	const char* e;
	g_err[0] = '\0';
	if (!path) { set_err("image", "no path"); return NULL; }
	im = (UgccImage*)calloc(1, sizeof *im);
	if (!im) { set_err("image", "out of memory"); return NULL; }
	e = media_image_load(path, &im->m);
	if (e) { set_err(path, e); free(im); return NULL; }
	return im;
}

void ugcc_image_info(const UgccImage* im, UgccImageInfo* out)
{
	if (!out) return;
	memset(out, 0, sizeof *out);
	if (!im) return;
	out->width = (int32_t)im->m.w;
	out->height = (int32_t)im->m.h;
}

int32_t ugcc_image_pixels(const UgccImage* im, uint8_t* out, int32_t cap, int32_t bottom_up)
{
	size_t row, y;
	int32_t size;
	if (!im || !im->m.rgba) return 0;
	row = (size_t)im->m.w * 4;
	size = (int32_t)(row * im->m.h);
	if (!out || cap < size) return size;
	for (y = 0; y < im->m.h; y++)
		memcpy(out + y * row, im->m.rgba + (bottom_up ? (im->m.h - 1 - y) : y) * row, row);
	return size;
}

void ugcc_image_free(UgccImage* im)
{
	if (!im) return;
	media_image_free(&im->m);
	free(im);
}

/* ---- the 3D stage --------------------------------------------------------------- */

struct UgccStage {
	StageScene      sc;
	const UgccChart* c;
	StageItem*      items;
	u32             cap;
};

/* a file of the stage: beside the chart first (a custom song's own models, <song>/model/), then the game's */
typedef struct { const UgccGame* g; char dir[1024]; } StageFindCtx;

static bool stage_find(const char* rel, char* out, size_t n, void* ctx)
{
	const StageFindCtx* f = (const StageFindCtx*)ctx;
	if (f->dir[0] && u_join(out, n, f->dir, rel) && u_is_file(out)) return true;
	return gamedir_find(&f->g->d, rel, out, n);
}

UgccStage* ugcc_stage_load(const UgccGame* g, const UgccChart* c)
{
	UgccStage* s;
	const char* e;
	StageFindCtx fc;
	char* slash;
	g_err[0] = '\0';
	if (!g || !c || !c->path[0]) { set_err("stage", "no game chart"); return NULL; }
	s = (UgccStage*)calloc(1, sizeof *s);
	if (!s) { set_err("stage", "out of memory"); return NULL; }
	fc.g = g;
	snprintf(fc.dir, sizeof fc.dir, "%s", c->path);
	slash = strrchr(fc.dir, '/');
	if (!slash || (strrchr(fc.dir, '\\') && strrchr(fc.dir, '\\') > slash)) slash = strrchr(fc.dir, '\\');
	if (slash) *slash = '\0'; else fc.dir[0] = '\0';
	e = stage_load(c->path, stage_find, &fc, &s->sc);
	if (e) { set_err(c->path, e); free(s); return NULL; }
	s->c = c;
	s->cap = s->sc.nobj ? s->sc.nobj : 1;
	s->items = (StageItem*)malloc(s->cap * sizeof *s->items);
	if (!s->items) { stage_free(&s->sc); free(s); set_err("stage", "out of memory"); return NULL; }
	return s;
}

void ugcc_stage_free(UgccStage* s)
{
	if (!s) return;
	stage_free(&s->sc);
	free(s->items);
	free(s);
}

void ugcc_stage_info(const UgccStage* s, UgccStageInfo* out)
{
	u32 i;
	if (!out) return;
	memset(out, 0, sizeof *out);
	if (!s) return;
	out->object_count = (int32_t)s->sc.nobj;
	out->model_count = (int32_t)s->sc.nnames;
	for (i = 0; i < s->sc.nnames; i++) if (s->sc.models[i].ok) out->models_loaded++;
	out->end_s = s->sc.p[2];
}

int32_t ugcc_stage_model_info(const UgccStage* s, int32_t model, UgccModelInfo* out)
{
	const StModel* m;
	if (!out) return 0;
	memset(out, 0, sizeof *out);
	if (!s || model < 0 || model >= (int32_t)s->sc.nnames) return 0;
	m = &s->sc.models[model];
	if (!m->ok) return 0;
	out->ok = 1;
	out->vertex_count = (int32_t)m->vcount;
	out->tri_index_count = (int32_t)m->ntri_idx;
	out->line_index_count = (int32_t)m->nline_idx;
	out->edge_index_count = (int32_t)m->nedge_idx;
	memcpy(out->bbox_min, m->bmin, sizeof out->bbox_min);
	memcpy(out->bbox_max, m->bmax, sizeof out->bbox_max);
	return 1;
}

int32_t ugcc_stage_model_data(const UgccStage* s, int32_t model, float* verts, int32_t* tris, int32_t* lines, int32_t* edges)
{
	const StModel* m;
	if (!s || model < 0 || model >= (int32_t)s->sc.nnames) return 0;
	m = &s->sc.models[model];
	if (!m->ok) return 0;
	if (verts) memcpy(verts, m->v, (size_t)m->vcount * 3 * sizeof(float));
	if (tris && m->ntri_idx) memcpy(tris, m->tri, (size_t)m->ntri_idx * sizeof(u32));
	if (lines && m->nline_idx) memcpy(lines, m->line, (size_t)m->nline_idx * sizeof(u32));
	if (edges && m->nedge_idx) memcpy(edges, m->edge, (size_t)m->nedge_idx * sizeof(u32));
	return 1;
}

/* ---- the game's models by name (the stage editor's library) ---------------------------------------- */

static struct { const UgccGame* g; char name[1100]; StModel m; bool ok; } g_lib;

static const StModel* lib_model(const UgccGame* g, const char* name)
{
	char rel[128], path[1400];
	bool file = name && (strchr(name, '/') || strchr(name, '\\'));    /* a .tumo by its path (the author's own) */
	if ((!g && !file) || !name || strlen(name) >= sizeof g_lib.name) return NULL;
	if (g_lib.g == g && !strcmp(g_lib.name, name)) return g_lib.ok ? &g_lib.m : NULL;
	stage_model_free(&g_lib.m);
	g_lib.g = g;
	snprintf(g_lib.name, sizeof g_lib.name, "%s", name);
	if (file) { g_lib.ok = stage_model_read(name, &g_lib.m); return g_lib.ok ? &g_lib.m : NULL; }
	snprintf(rel, sizeof rel, "model/%s.tumo", name);
	g_lib.ok = gamedir_find(&g->d, rel, path, sizeof path) && stage_model_read(path, &g_lib.m);
	return g_lib.ok ? &g_lib.m : NULL;
}

int32_t ugcc_game_model_info(const UgccGame* g, const char* name, UgccModelInfo* out)
{
	const StModel* m = lib_model(g, name);
	if (!out) return 0;
	memset(out, 0, sizeof *out);
	if (!m) return 0;
	out->ok = 1;
	out->vertex_count = (int32_t)m->vcount;
	out->tri_index_count = (int32_t)m->ntri_idx;
	out->line_index_count = (int32_t)m->nline_idx;
	out->edge_index_count = (int32_t)m->nedge_idx;
	memcpy(out->bbox_min, m->bmin, sizeof out->bbox_min);
	memcpy(out->bbox_max, m->bmax, sizeof out->bbox_max);
	return 1;
}

int32_t ugcc_game_model_data(const UgccGame* g, const char* name, float* verts, int32_t* tris, int32_t* lines, int32_t* edges)
{
	const StModel* m = lib_model(g, name);
	if (!m) return 0;
	if (verts) memcpy(verts, m->v, (size_t)m->vcount * 3 * sizeof(float));
	if (tris && m->ntri_idx) memcpy(tris, m->tri, (size_t)m->ntri_idx * sizeof(u32));
	if (lines && m->nline_idx) memcpy(lines, m->line, (size_t)m->nline_idx * sizeof(u32));
	if (edges && m->nedge_idx) memcpy(edges, m->edge, (size_t)m->nedge_idx * sizeof(u32));
	return 1;
}

/* the beat pulse at t (render_beat_pulse over the chart's BPM map) */
static float stage_pulse(const Chart* ch, s32 t)
{
	u32 i, k = 0;
	for (i = 0; i < ch->bpm_count; i++) if ((s32)ch->bpm[i].time_ms <= t) k = i;
	return render_beat_pulse(t, (s32)ch->bpm[k].time_ms, chart_beat_ms_at(ch, t));
}

int32_t ugcc_stage_eval(UgccStage* s, int32_t t_ms, UgccStageItem* out, int32_t max)
{
	u32 n, i;
	float pulse;
	if (!s || !out || max <= 0) return 0;
	/* before the song (the play's lead-in, a cursor before the music): the scene as it is at its start -- the
	 * visibility keys begin at 0, and before them every object reads as shown, which flashed the whole
	 * scene up through the lead-in (the games never draw a time before 0) */
	if (t_ms < 0) t_ms = 0;
	pulse = stage_pulse(&s->c->chart, t_ms);
	n = stage_eval(&s->sc, t_ms, pulse, s->items, (u32)max < s->cap ? (u32)max : s->cap);
	for (i = 0; i < n; i++) {
		out[i].model = (int32_t)s->items[i].model;
		out[i].wire = s->items[i].wire ? 1 : 0;
		memcpy(out[i].m, s->items[i].m, sizeof out[i].m);
		memcpy(out[i].rgba, s->items[i].rgba, sizeof out[i].rgba);
	}
	return (int32_t)n;
}

static void unpack_rgba(u32 u, float out[4])
{
	out[0] = (float)((u >> 24) & 0xffu) / 255.0f;
	out[1] = (float)((u >> 16) & 0xffu) / 255.0f;
	out[2] = (float)((u >> 8) & 0xffu) / 255.0f;
	out[3] = (float)(u & 0xffu) / 255.0f;
}

void ugcc_stage_env(const UgccStage* s, int32_t t_ms, UgccStageEnv* out)
{
	float bg[9][4], beats;
	bool on, grid;
	RenderWayWindow w;
	u8 a0, a1, a2;
	int k;
	if (!out) return;
	memset(out, 0, sizeof *out);
	if (!s) return;
	out->pulse = stage_pulse(&s->c->chart, t_ms);
	out->has_bg = stage_bg(&s->sc, t_ms, out->pulse, bg, &grid) ? 1 : 0;
	for (k = 0; k < 4; k++) memcpy(out->bg + k * 4, bg[k], 4 * sizeof(float));
	out->bg_grid = grid ? 1 : 0;
	for (k = 0; k < 5; k++) memcpy(out->bg_mid + k * 4, bg[4 + k], 4 * sizeof(float));
	stage_fog(&s->sc, t_ms, &on, &out->fog_density, out->fog_rgba);
	out->fog_on = on ? 1 : 0;
	beats = stage_way_beats(&s->sc, t_ms);
	render_way_window(beats, chart_beat_ms_at(&s->c->chart, t_ms), t_ms, (s32)(s->sc.p[0] * 1000.0f), &w);
	out->way_behind_from = w.behind_from;
	out->way_behind_to = w.behind_to;
	out->way_ahead_from = w.ahead_from;
	out->way_ahead_to = w.ahead_to;
	unpack_rgba(s->sc.t2, out->way_ahead_rgba);
	unpack_rgba(s->sc.t3, out->way_behind_rgba);
	render_way_alpha(out->pulse, &a0, &a1, &a2);
	out->way_alpha_now = a0 / 255.0f;
	out->way_alpha_ahead_far = a1 / 255.0f;
	out->way_alpha_behind_far = a2 / 255.0f;
	out->beat_ms = chart_beat_ms_at(&s->c->chart, t_ms);
	{
		float b = chart_beat_at(&s->c->chart, t_ms);
		out->beat_phase = b - floorf(b);
	}
	{
		u32 kind;
		if (stage_fx(&s->sc, t_ms, out->beat_ms, &kind, out->fx_rgba)) out->fx_kind = (int32_t)kind;
	}
	{
		/* 0x81490: P = stage+0x08 x 1000, ta = max(min(P, t) - mspb / 2, 0), tb = min(P, ta + mspb / 2),
		 * i.e. the half beat before t.  The arcade recording of Play merrily (twelve frames of its
		 * kind-3 events against these charts) matches the half beat CENTRED on t instead: the
		 * window is taken a quarter beat later here (docs/screen-effects.md, kind 3) */
		float P = s->sc.p[0] * 1000.0f, half = out->beat_ms * 0.5f;
		float ta = fminf(P, (float)t_ms + half * 0.5f) - half, tb;
		if (ta < 0.0f) ta = 0.0f;
		tb = fminf(P, ta + half);
		out->fx_rail_from_ms = (int32_t)ta;
		out->fx_rail_to_ms = (int32_t)tb;
	}
}

int32_t ugcc_stage_spawners(const UgccStage* s, UgccSpawner* out, int32_t max)
{
	u32 i, k;
	if (!s) return 0;
	for (i = 0; out && i < s->sc.n5 && (int32_t)i < max; i++) {
		const StS5* r = &s->sc.s5[i];
		UgccSpawner* o = &out[i];
		o->time_ms = r->time_ms;
		o->a = (int32_t)r->a; o->mode = (int32_t)r->mode; o->res = (int32_t)r->res;
		unpack_rgba(r->rgba, o->rgba);
		for (k = 0; k < 3; k++) o->drift[k] = r->drift[k];
		o->every_beats = r->every;
		o->life_beats = r->life;
		o->arc = r->arc;
	}
	return (int32_t)s->sc.n5;
}
