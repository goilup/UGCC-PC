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
#include "judge.h"
#include "media.h"
#include "render_project.h"
#include "score.h"
#include "src_chart.h"

extern const char* chart_last_reason;   /* chart.c */

struct UgccChart {
	Chart         chart;
	RenderCamKey* keys;
	u32           key_count;
	float         dist_scale;
	char          stem[32];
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
	c->dist_scale = dist_scale > 0.0f ? dist_scale : 1.0f;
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
}

const char* ugcc_game_root(const UgccGame* g) { return g ? g->d.root : ""; }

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
	return 1;
}

const char* ugcc_game_song_text(const UgccGame* g, int32_t index, int32_t which)
{
	if (!g || index < 0 || index >= (int32_t)g->d.count || which < 0 || which >= GD_TEXT_COUNT) return "";
	return g->d.songs[index].text[which];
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
	return chart_from_source(s->text[GD_TEXT_CHART_PATH + slot], s->text[GD_TEXT_CHART_STEM + slot],
	                         s->cam_dist_scale);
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
