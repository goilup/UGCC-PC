/*
 * project.c -- implements project.h: the stage project's JSON files read into
 * the model (the format: docs/stage-project.md).
 */
#include <math.h>
#include <stdarg.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <ctype.h>

#include "json.h"
#include "project.h"
#include "ufile.h"

#define PJ_MAX_FILE (16u << 20)

const char* const pj_diff_names[PJ_DIFFS] = { "easy", "normal", "hard", "extra" };

/* ---- issues ------------------------------------------------------------------------- */

void pj_issue(PjIssues* is, u8 severity, const char* file, double beat, const char* fmt, ...)
{
	PjIssue* x;
	va_list ap;
	if (!is) return;
	if (is->n == is->cap) {
		u32 cap = is->cap ? is->cap * 2 : 32;
		PjIssue* nv = (PjIssue*)realloc(is->v, cap * sizeof *nv);
		if (!nv) return;
		is->v = nv;
		is->cap = cap;
	}
	x = &is->v[is->n++];
	x->severity = severity;
	snprintf(x->file, sizeof x->file, "%s", file ? file : "");
	x->beat = beat;
	va_start(ap, fmt);
	vsnprintf(x->text, sizeof x->text, fmt, ap);
	va_end(ap);
	if (severity == PJ_ERROR) is->errors++;
	else if (severity == PJ_WARN) is->warnings++;
}

void pj_game_limit(PjIssues* is, bool ugcc_only, u8 severity, const char* file, double beat, const char* fmt, ...)
{
	char text[240];
	va_list ap;
	if (!is) return;
	va_start(ap, fmt);
	vsnprintf(text, sizeof text, fmt, ap);
	va_end(ap);
	if (severity == PJ_ERROR) is->game_limits++;
	if (ugcc_only) pj_issue(is, PJ_NOTE, file, beat, "%s (made for UGCC only: the real games would not take this)", text);
	else pj_issue(is, severity, file, beat, "%s", text);
}

void pj_issues_free(PjIssues* is)
{
	if (!is) return;
	free(is->v);
	memset(is, 0, sizeof *is);
}

/* ---- small helpers ---------------------------------------------------------------------- */

static char* dup_s(const char* s)
{
	size_t n = strlen(s ? s : "");
	char* p = (char*)malloc(n + 1);
	if (p) memcpy(p, s ? s : "", n + 1);
	return p;
}

static bool eq_ci(const char* a, const char* b)
{
	for (; *a && *b; a++, b++) if (tolower((unsigned char)*a) != tolower((unsigned char)*b)) return false;
	return *a == *b;
}

/* "slide_hold", "slide hold", "SlideHold" -> "slidehold" */
static void squash(const char* s, char* out, size_t n)
{
	size_t k = 0;
	for (; *s && k + 1 < n; s++) if (*s != '_' && *s != ' ' && *s != '-') out[k++] = (char)tolower((unsigned char)*s);
	out[k] = '\0';
}

bool pj_parse_color(const char* s, u32* out)
{
	u32 v = 0;
	size_t n, i;
	if (!s) return false;
	if (*s == '#') s++;
	n = strlen(s);
	if (n != 6 && n != 8) return false;
	for (i = 0; i < n; i++) {
		char c = s[i];
		v <<= 4;
		if (c >= '0' && c <= '9') v |= (u32)(c - '0');
		else if (c >= 'a' && c <= 'f') v |= (u32)(c - 'a' + 10);
		else if (c >= 'A' && c <= 'F') v |= (u32)(c - 'A' + 10);
		else return false;
	}
	*out = n == 6 ? (v << 8) | 0xffu : v;
	return true;
}

/* The members of `obj` not in `known` (NULL-terminated): a warning each -- a
 * misspelt key would otherwise be silently ignored. */
static void check_keys(const Js* obj, const char* const* known, const char* file, double beat, PjIssues* is)
{
	u32 i, k;
	if (!obj || obj->kind != JS_OBJ) return;
	for (i = 0; i < obj->n; i++) {
		for (k = 0; known[k] && strcmp(known[k], obj->keys[i]); k++) {}
		if (!known[k]) pj_issue(is, PJ_WARN, file, beat, "unknown key \"%s\" (ignored)", obj->keys[i]);
	}
}

static bool read_json(const char* folder, const char* rel, Js* out, bool required, PjIssues* is)
{
	char path[1400], err[200];
	size_t n = 0;
	u8* b;
	const char* why;
	if (!u_join(path, sizeof path, folder, rel)) { pj_issue(is, PJ_ERROR, rel, NAN, "the path is too long"); return false; }
	if (!u_is_file(path)) {
		if (required) pj_issue(is, PJ_ERROR, rel, NAN, "missing");
		return false;
	}
	b = u_read_all(path, &n, PJ_MAX_FILE);
	if (!b) { pj_issue(is, PJ_ERROR, rel, NAN, "cannot be read"); return false; }
	why = js_parse((const char*)b, n, out, err, sizeof err);
	free(b);
	if (why) { pj_issue(is, PJ_ERROR, rel, NAN, "not valid JSON: %s", err); return false; }
	if (out->kind != JS_OBJ) { pj_issue(is, PJ_ERROR, rel, NAN, "must be a { ... } object"); js_free(out); return false; }
	return true;
}

/* a number -- or one a game's chart has that JSON has none for, as an import writes it: "f32:<its bits>"
 * (a NaN, an infinity) */
static bool js_number(const Js* v, double* out)
{
	if (!v) return false;
	if (v->kind == JS_NUM) { *out = v->num; return true; }
	if (v->kind == JS_STR && !strncmp(v->str, "f32:", 4)) {
		u32 bits = (u32)strtoul(v->str + 4, NULL, 16);
		float f;
		memcpy(&f, &bits, 4);
		*out = (double)f;
		return true;
	}
	return false;
}

/* a number member, with a check that it is one */
static double num_of(const Js* obj, const char* key, double def, const char* file, double beat, PjIssues* is)
{
	const Js* v = js_get(obj, key);
	double x;
	if (!v) return def;
	if (!js_number(v, &x) || (v->kind == JS_NUM && !isfinite(x))) {
		pj_issue(is, PJ_ERROR, file, beat, "\"%s\" must be a number", key);
		return def;
	}
	return x;
}

static const char* str_of(const Js* obj, const char* key, const char* file, PjIssues* is)
{
	const Js* v = js_get(obj, key);
	if (!v) return NULL;
	if (v->kind != JS_STR) { pj_issue(is, PJ_ERROR, file, NAN, "\"%s\" must be \"text\"", key); return NULL; }
	return v->str;
}

static bool bool_of(const Js* obj, const char* key, bool def, const char* file, double beat, PjIssues* is)
{
	const Js* v = js_get(obj, key);
	if (!v) return def;
	if (v->kind != JS_BOOL) { pj_issue(is, PJ_ERROR, file, beat, "\"%s\" must be true or false", key); return def; }
	return v->b;
}

/* [x, y, z] */
static bool vec3_of(const Js* obj, const char* key, float out[3], const char* file, double beat, PjIssues* is)
{
	const Js* v = js_get(obj, key);
	u32 k;
	if (!v) return false;
	if (v->kind != JS_ARR || v->n != 3) { pj_issue(is, PJ_ERROR, file, beat, "\"%s\" must be [x, y, z]", key); return false; }
	for (k = 0; k < 3; k++) {
		double x;
		if (!js_number(&v->items[k], &x)) { pj_issue(is, PJ_ERROR, file, beat, "\"%s\" must be [x, y, z] numbers", key); return false; }
		out[k] = (float)x;
	}
	return true;
}

/* item k of an array as a number (0 when it is not one) */
static double item_num(const Js* a, u32 k)
{
	double x = 0.0;
	if (a && a->kind == JS_ARR && k < a->n && js_number(&a->items[k], &x)) return x;
	return 0.0;
}

static bool color_of(const Js* obj, const char* key, u32* out, const char* file, double beat, PjIssues* is)
{
	const Js* v = js_get(obj, key);
	if (!v) return false;
	if (v->kind != JS_STR || !pj_parse_color(v->str, out)) {
		pj_issue(is, PJ_ERROR, file, beat, "\"%s\" must be a colour like \"#00ffff\" or \"#00ffff80\"", key);
		return false;
	}
	return true;
}

/* ---- the tempo map ------------------------------------------------------------------------ */

u32 pj_bpm_at(const Project* p, double beat)
{
	u32 i, bpm;
	if (!p->ntempo) return 120;
	bpm = p->tempo_bpm[0];
	for (i = 1; i < p->ntempo && p->tempo_beat[i] <= beat; i++) bpm = p->tempo_bpm[i];
	return bpm;
}

/* ms from beat 0 to `beat` (negative before it): the pieces between the tempo changes */
static double span_ms(const Project* p, double beat)
{
	double lo = beat < 0.0 ? beat : 0.0, hi = beat < 0.0 ? 0.0 : beat, at = lo, sum = 0.0;
	u32 i;
	for (i = 1; i <= p->ntempo; i++) {
		double b = i < p->ntempo ? p->tempo_beat[i] : hi;
		if (b <= at) continue;
		if (b > hi) b = hi;
		sum += (b - at) * 60000.0 / (double)pj_bpm_at(p, 0.5 * (at + b));
		at = b;
		if (at >= hi) break;
	}
	if (at < hi) sum += (hi - at) * 60000.0 / (double)pj_bpm_at(p, hi);
	return beat < 0.0 ? -sum : sum;
}

double pj_ms_at(const Project* p, double beat)
{
	return p->offset_ms + span_ms(p, beat);
}

double pj_beat_at(const Project* p, double ms)
{
	/* the map is increasing: bisect */
	double lo = -1.0, hi = 1.0;
	int i;
	while (pj_ms_at(p, lo) > ms) lo *= 2.0;
	while (pj_ms_at(p, hi) < ms) hi *= 2.0;
	for (i = 0; i < 80; i++) {
		double mid = 0.5 * (lo + hi);
		if (pj_ms_at(p, mid) < ms) lo = mid; else hi = mid;
	}
	return 0.5 * (lo + hi);
}

/* ---- project.json ------------------------------------------------------------------------- */

static const char* const k_project_keys[] = {
	"format", "title", "artist", "sort", "genre", "music", "jacket", "offset", "bpm", "tempo",
	"preview", "end", "levels", "camera_scale", "se_set", "fx_skin", "sections", "target", "shot", "shot_sounds", "imported", NULL
};

static void read_project(Project* p, const Js* j, PjIssues* is)
{
	const char* F = "project.json";
	const Js *v, *t;
	u32 i, k;
	check_keys(j, k_project_keys, F, NAN, is);
	v = js_get(j, "format");
	if (v && (v->kind != JS_STR || strcmp(v->str, "ugcproj 1")))
		pj_issue(is, PJ_WARN, F, NAN, "\"format\" is \"%s\"; this build reads \"ugcproj 1\"", js_str(v, "?"));
	p->title = dup_s(str_of(j, "title", F, is));
	p->artist = dup_s(str_of(j, "artist", F, is));
	p->sort = dup_s(str_of(j, "sort", F, is));
	p->music = dup_s(str_of(j, "music", F, is));
	p->jacket = dup_s(str_of(j, "jacket", F, is));
	if (!p->title[0]) pj_issue(is, PJ_ERROR, F, NAN, "no \"title\"");
	if (!p->music[0]) pj_issue(is, PJ_ERROR, F, NAN, "no \"music\" (the song's audio file, e.g. \"audio/song.wav\")");
	p->genre = (u32)num_of(j, "genre", 99, F, NAN, is);
	p->offset_ms = num_of(j, "offset", 0.0, F, NAN, is);
	p->cam_scale = (float)num_of(j, "camera_scale", 1.0, F, NAN, is);
	if (!(p->cam_scale >= 0.5f && p->cam_scale <= 3.0f)) { pj_issue(is, PJ_ERROR, F, NAN, "\"camera_scale\" must be 0.5 to 3 (the games use 1 to 1.4)"); p->cam_scale = 1.0f; }
	p->se_set = (u32)num_of(j, "se_set", 1, F, NAN, is);
	p->fx_skin = (u32)num_of(j, "fx_skin", 0, F, NAN, is);
	p->end_beat = num_of(j, "end", NAN, F, NAN, is);
	v = js_get(j, "target");
	if (v) {
		const char* tg = js_str(v, "");
		if (!strcmp(tg, "ugcc")) p->ugcc_only = true;
		else if (strcmp(tg, "games")) pj_issue(is, PJ_ERROR, F, NAN, "\"target\" is \"games\" (made for the real games: their limits hold) or \"ugcc\" (UGCC only)");
	}

	/* the tempo: "bpm": 150, or "tempo": [{"beat": 0, "bpm": 150}, ...] */
	t = js_get(j, "tempo");
	v = js_get(j, "bpm");
	if (t && v) pj_issue(is, PJ_WARN, F, NAN, "both \"bpm\" and \"tempo\": \"tempo\" is used");
	if (t) {
		if (t->kind != JS_ARR || !t->n) pj_issue(is, PJ_ERROR, F, NAN, "\"tempo\" must be a list like [{\"beat\": 0, \"bpm\": 150}]");
		else {
			static const char* const keys[] = { "beat", "bpm", NULL };
			p->tempo_beat = (double*)calloc(t->n, sizeof *p->tempo_beat);
			p->tempo_bpm = (u32*)calloc(t->n, sizeof *p->tempo_bpm);
			for (i = 0; i < t->n && p->tempo_beat && p->tempo_bpm; i++) {
				const Js* e = &t->items[i];
				double b = num_of(e, "beat", NAN, F, NAN, is), bpm = num_of(e, "bpm", NAN, F, NAN, is);
				check_keys(e, keys, F, b, is);
				if (e->kind != JS_OBJ || isnan(b) || isnan(bpm)) { pj_issue(is, PJ_ERROR, F, NAN, "tempo entry %u needs a \"beat\" and a \"bpm\"", (unsigned)i + 1); continue; }
				if (bpm != floor(bpm) || bpm < 1 || bpm > 9999) { pj_issue(is, PJ_ERROR, F, b, "tempo %g: the games take whole BPMs from 1 to 9999", bpm); continue; }
				if (p->ntempo && b <= p->tempo_beat[p->ntempo - 1]) { pj_issue(is, PJ_ERROR, F, b, "tempo changes must be in beat order"); continue; }
				p->tempo_beat[p->ntempo] = b;
				p->tempo_bpm[p->ntempo++] = (u32)bpm;
			}
		}
	} else if (v) {
		double bpm = num_of(j, "bpm", NAN, F, NAN, is);
		if (bpm != floor(bpm) || bpm < 1 || bpm > 9999) pj_issue(is, PJ_ERROR, F, NAN, "\"bpm\" %g: the games take whole BPMs from 1 to 9999", bpm);
		else {
			p->tempo_beat = (double*)calloc(1, sizeof *p->tempo_beat);
			p->tempo_bpm = (u32*)calloc(1, sizeof *p->tempo_bpm);
			if (p->tempo_beat && p->tempo_bpm) { p->tempo_bpm[0] = (u32)bpm; p->ntempo = 1; }
		}
	}
	if (!p->ntempo) {
		pj_issue(is, PJ_ERROR, F, NAN, "no tempo: give \"bpm\": 150 or a \"tempo\" list");
		free(p->tempo_beat); free(p->tempo_bpm);
		p->tempo_beat = (double*)calloc(1, sizeof *p->tempo_beat);
		p->tempo_bpm = (u32*)calloc(1, sizeof *p->tempo_bpm);
		if (p->tempo_beat && p->tempo_bpm) { p->tempo_bpm[0] = 120; p->ntempo = 1; }
	}

	v = js_get(j, "preview");
	if (v) {
		static const char* const keys[] = { "from", "to", NULL };
		check_keys(v, keys, F, NAN, is);
		p->preview[0] = num_of(v, "from", NAN, F, NAN, is);
		p->preview[1] = num_of(v, "to", NAN, F, NAN, is);
		if (v->kind != JS_OBJ || isnan(p->preview[0]) || isnan(p->preview[1]) || p->preview[1] <= p->preview[0])
			pj_issue(is, PJ_WARN, F, NAN, "\"preview\" must be {\"from\": beat, \"to\": a later beat}; the song list plays from the start");
		else p->has_preview = true;
	}

	v = js_get(j, "levels");
	if (v && v->kind != JS_OBJ) pj_issue(is, PJ_ERROR, F, NAN, "\"levels\" must be {\"easy\": 3, \"normal\": 6, ...}");
	for (i = 0; v && v->kind == JS_OBJ && i < v->n; i++) {
		for (k = 0; k < PJ_DIFFS && strcmp(v->keys[i], pj_diff_names[k]); k++) {}
		if (k == PJ_DIFFS) { pj_issue(is, PJ_WARN, F, NAN, "\"levels\": \"%s\" is not a difficulty (easy, normal, hard, extra)", v->keys[i]); continue; }
		if (v->items[i].kind != JS_NUM || v->items[i].num < 1 || v->items[i].num > 99 || v->items[i].num != floor(v->items[i].num)) {
			pj_issue(is, PJ_ERROR, F, NAN, "\"levels\": %s must be a whole number from 1", v->keys[i]);
			continue;
		}
		p->charts[k].level = (u32)v->items[i].num;
	}

	/* the hit tracks: "shot": {"hard": "make", "extra": "audio/extra_shot.wav"} */
	v = js_get(j, "shot");
	if (v && v->kind != JS_OBJ) pj_issue(is, PJ_ERROR, F, NAN, "\"shot\" must be {\"hard\": \"make\", \"extra\": \"audio/extra_shot.wav\", ...}");
	for (i = 0; v && v->kind == JS_OBJ && i < v->n; i++) {
		char src[1400];
		for (k = 0; k < PJ_DIFFS && strcmp(v->keys[i], pj_diff_names[k]); k++) {}
		if (k == PJ_DIFFS) { pj_issue(is, PJ_WARN, F, NAN, "\"shot\": \"%s\" is not a difficulty (easy, normal, hard, extra)", v->keys[i]); continue; }
		if (v->items[i].kind != JS_STR || !v->items[i].str[0]) { pj_issue(is, PJ_ERROR, F, NAN, "\"shot\": %s is \"make\" or an audio file", v->keys[i]); continue; }
		if (strcmp(v->items[i].str, "make") && (!u_resolve(src, sizeof src, p->folder, v->items[i].str) || !u_is_file(src))) {
			pj_issue(is, PJ_WARN, F, NAN, "\"shot\": the %s hit track %s is not there: the chart plays without one", v->keys[i], v->items[i].str);
			continue;
		}
		p->shot[k] = dup_s(v->items[i].str);
	}
	p->shot_sounds = dup_s(str_of(j, "shot_sounds", F, is));
}

/* ---- the charts ------------------------------------------------------------------------------ */

static const struct { const char* name; u8 type; } k_types[] = {
	{ "hit", PJ_HIT }, { "tap", PJ_HIT }, { "slide", PJ_SLIDE }, { "hold", PJ_HOLD }, { "scratch", PJ_SCRATCH },
	{ "beat", PJ_BEAT }, { "multi", PJ_MULTI }, { "critical", PJ_CRITICAL }, { "slidehold", PJ_SLIDE_HOLD },
	{ "dualhold", PJ_DUAL_HOLD }, { "adlib", 0 }, { "dualslide", 0 }
};

static bool type_sustained(u8 t) { return t == PJ_HOLD || t == PJ_SCRATCH || t == PJ_BEAT || t == PJ_SLIDE_HOLD || t == PJ_DUAL_HOLD; }

/* a direction: degrees, or up / up-right / right ... */
static bool dir_of(const Js* v, float* out)
{
	static const char* const names[8] = { "up", "upright", "right", "downright", "down", "downleft", "left", "upleft" };
	char s[32];
	u32 k;
	if (v->kind == JS_NUM) {
		double d = fmod(v->num, 360.0);
		*out = (float)(d < 0.0 ? d + 360.0 : d);
		return true;
	}
	if (v->kind != JS_STR) return false;
	squash(v->str, s, sizeof s);
	for (k = 0; k < 8; k++) if (!strcmp(s, names[k])) { *out = 45.0f * (float)k; return true; }
	return false;
}

static const char* const k_note_keys[] = {
	"beat", "type", "dir", "dir2", "length", "adlib", "flyin", "appear", "color", "hits", "spacing", "fake",
	"look", "fx_color", "flags", "guide", "bounces", "bounce_at", "arrow", "flag_18", "spin", "partner", NULL
};

/* a "look": nine ids; false (and an error) when it is not */
static bool look_of(const Js* v, s16 out[9], const char* F, double beat, PjIssues* is)
{
	u32 k;
	if (v->kind != JS_ARR || v->n != 9) { pj_issue(is, PJ_ERROR, F, beat, "\"look\" is the note's nine sprite and effect ids, [1, 14, 4, -1, -1, -1, -1, 0, -1]"); return false; }
	for (k = 0; k < 9; k++) out[k] = (s16)(v->items[k].kind == JS_NUM ? v->items[k].num : -1);
	return true;
}

/* an "arrow": [length, yaw, elevation]; false (and an error) when it is not */
static bool arrow_of(const Js* v, float out[3], const char* F, double beat, PjIssues* is)
{
	u32 k;
	if (v->kind != JS_ARR || v->n != 3) { pj_issue(is, PJ_ERROR, F, beat, "\"arrow\" is the note's arrow as the game's chart has it: [length, yaw, elevation]"); return false; }
	for (k = 0; k < 3; k++) {
		if (v->items[k].kind != JS_NUM) { pj_issue(is, PJ_ERROR, F, beat, "\"arrow\" takes three numbers"); return false; }
		out[k] = (float)v->items[k].num;
	}
	return true;
}

/* "partner": a DUAL SLIDE's second arrow's own values (an import's) */
static void read_partner(const Js* v, PjNote* n, const char* F, PjIssues* is)
{
	static const char* const keys[] = { "arrow", "look", "flag_18", "flyin", "guide", "appear", "from", "lands", "length", "color", "fx_color",
		"bounces", "bounce_at", NULL };
	const Js* w;
	if (v->kind != JS_OBJ) { pj_issue(is, PJ_ERROR, F, n->beat, "\"partner\" is the second arrow's own values, {\"color\": ..., ...}"); return; }
	check_keys(v, keys, F, n->beat, is);
	if ((w = js_get(v, "arrow")) != NULL && arrow_of(w, n->part_arrow, F, n->beat, is)) n->part_mask |= PJ_PART_ARROW;
	if ((w = js_get(v, "look")) != NULL && look_of(w, n->part_s, F, n->beat, is)) n->part_mask |= PJ_PART_LOOK;
	if (js_get(v, "flag_18")) { n->part_flag_18 = (u8)num_of(v, "flag_18", 0, F, n->beat, is); n->part_mask |= PJ_PART_FLAG18; }
	if (js_get(v, "flyin")) { n->part_flag_25 = bool_of(v, "flyin", false, F, n->beat, is) ? 1 : 0; n->part_mask |= PJ_PART_FLY; }
	if (js_get(v, "guide")) { n->part_flag_26 = bool_of(v, "guide", false, F, n->beat, is) ? 1 : 0; n->part_mask |= PJ_PART_GUIDE; }
	if (js_get(v, "appear")) { n->part_fD = (float)num_of(v, "appear", 0, F, n->beat, is); n->part_mask |= PJ_PART_APPEAR; }
	if (js_get(v, "from")) { n->part_fE = (float)num_of(v, "from", 0, F, n->beat, is); n->part_mask |= PJ_PART_FLY_FROM; }
	if (js_get(v, "lands")) { n->part_fF = (float)num_of(v, "lands", 0, F, n->beat, is); n->part_mask |= PJ_PART_FLY_END; }
	if (js_get(v, "length")) { n->part_length = (float)num_of(v, "length", 0, F, n->beat, is); n->part_mask |= PJ_PART_LENGTH; }
	if (color_of(v, "color", &n->part_color, F, n->beat, is)) n->part_mask |= PJ_PART_COLOR;
	if (color_of(v, "fx_color", &n->part_color2, F, n->beat, is)) n->part_mask |= PJ_PART_COLOR2;
	if (js_get(v, "bounces")) { n->part_small = (u32)num_of(v, "bounces", 0, F, n->beat, is); n->part_mask |= PJ_PART_SMALL; }
	if (js_get(v, "bounce_at")) { n->part_g43 = (float)num_of(v, "bounce_at", 1.4, F, n->beat, is); n->part_mask |= PJ_PART_G43; }
}

static void read_note(const Js* e, PjNote* n, const char* F, PjIssues* is, bool* ok)
{
	const Js *v;
	char tn[32];
	u32 k;
	memset(n, 0, sizeof *n);
	*ok = false;
	if (e->kind != JS_OBJ) { pj_issue(is, PJ_ERROR, F, NAN, "line %u: a note must be {\"beat\": ..., \"type\": ...}", (unsigned)e->line); return; }
	n->beat = num_of(e, "beat", NAN, F, NAN, is);
	if (isnan(n->beat)) { pj_issue(is, PJ_ERROR, F, NAN, "line %u: a note without a \"beat\"", (unsigned)e->line); return; }
	check_keys(e, k_note_keys, F, n->beat, is);
	v = js_get(e, "type");
	n->type = PJ_HIT;
	if (v && v->kind == JS_NUM) {
		u32 t = (u32)v->num;
		if (v->num != t || !(t == 1 || t == 2 || t == 3 || t == 4 || t == 5 || t == 6 || t == 9 || t == 10 || t == 15)) {
			pj_issue(is, PJ_ERROR, F, n->beat, "type %g is not a note the games have (7 and 8 are invisible and score nothing)", v->num);
			return;
		}
		n->type = (u8)t;
	} else if (v) {
		if (v->kind != JS_STR) { pj_issue(is, PJ_ERROR, F, n->beat, "\"type\" must be a name (hit, slide, hold ...)"); return; }
		squash(v->str, tn, sizeof tn);
		for (k = 0; k < sizeof k_types / sizeof k_types[0] && strcmp(tn, k_types[k].name); k++) {}
		if (k == sizeof k_types / sizeof k_types[0]) {
			pj_issue(is, PJ_ERROR, F, n->beat, "\"%s\" is not a note type (hit slide hold scratch beat multi critical slide_hold dual_hold adlib dual_slide)", v->str);
			return;
		}
		if (!strcmp(tn, "adlib")) { n->type = PJ_HIT; n->adlib = true; }
		else if (!strcmp(tn, "dualslide")) { n->type = PJ_SLIDE; n->dual = true; }
		else n->type = k_types[k].type;
	}
	n->adlib = bool_of(e, "adlib", n->adlib, F, n->beat, is);

	v = js_get(e, "dir");
	if (n->type == PJ_SLIDE || n->type == PJ_SLIDE_HOLD) {
		if (!v) { pj_issue(is, PJ_ERROR, F, n->beat, "a slide needs \"dir\": the way to flick (0 up, 90 right, or \"left\" ...)"); return; }
		if (!dir_of(v, &n->dir)) { pj_issue(is, PJ_ERROR, F, n->beat, "\"dir\" must be degrees (0 up, 90 right) or up, up-right, right ..."); return; }
	} else if (v) pj_issue(is, PJ_WARN, F, n->beat, "\"dir\" only means something on a slide (ignored)");
	v = js_get(e, "dir2");
	if (v || n->dual) {
		if (n->type != PJ_SLIDE) pj_issue(is, PJ_ERROR, F, n->beat, "\"dir2\" (a DUAL SLIDE's second arrow) only goes on a slide");
		else if (!v) { pj_issue(is, PJ_ERROR, F, n->beat, "a dual slide needs \"dir2\", the second arrow"); return; }
		else if (!dir_of(v, &n->dir2)) { pj_issue(is, PJ_ERROR, F, n->beat, "\"dir2\" must be degrees or up, right ..."); return; }
		else n->dual = true;
	}

	n->length = num_of(e, "length", 0.0, F, n->beat, is);
	if (type_sustained(n->type)) {
		if (!js_get(e, "length") || n->length < 0.0) { pj_issue(is, PJ_ERROR, F, n->beat, "this note needs a \"length\" in beats"); return; }
		if (n->length == 0.0) pj_issue(is, PJ_WARN, F, n->beat, "a sustained note of no length: it plays as a press");
	} else if (js_get(e, "length")) pj_issue(is, PJ_WARN, F, n->beat, "\"length\" only means something on hold, scratch, beat, slide_hold, dual_hold (ignored)");

	if (n->type == PJ_MULTI) {
		n->hits = (u32)num_of(e, "hits", 2, F, n->beat, is);
		n->spacing = (float)num_of(e, "spacing", 0.75, F, n->beat, is);
		if (n->hits < 1 || n->hits > 64 || !(n->spacing > 0.0f)) pj_issue(is, PJ_WARN, F, n->beat, "a multi takes \"hits\" 1 to 64 and a \"spacing\" in beats (kept as given)");
	} else if (js_get(e, "hits") || js_get(e, "spacing")) pj_issue(is, PJ_WARN, F, n->beat, "\"hits\" and \"spacing\" only mean something on a multi (ignored)");

	v = js_get(e, "flyin");
	if (v && !(v->kind == JS_BOOL && !v->b)) {
		static const char* const keys[] = { "dist", "yaw", "elev", "lands", "from", "line", NULL };
		n->flyin = true;
		n->fly_dist = 20.0f;      /* the corpus' most common */
		n->fly_yaw = 90.0f;
		n->fly_elev = 0.0f;
		n->fly_end = 1.0f;
		if (v->kind == JS_OBJ) {
			check_keys(v, keys, F, n->beat, is);
			n->fly_dist = (float)num_of(v, "dist", n->fly_dist, F, n->beat, is);
			n->fly_yaw = (float)num_of(v, "yaw", n->fly_yaw, F, n->beat, is);
			n->fly_elev = (float)num_of(v, "elev", n->fly_elev, F, n->beat, is);
			n->fly_end = (float)num_of(v, "lands", n->fly_end, F, n->beat, is);
			n->fly_from = (float)num_of(v, "from", 0.0, F, n->beat, is);
			n->fly_line = bool_of(v, "line", false, F, n->beat, is);
		} else if (v->kind != JS_BOOL) pj_issue(is, PJ_ERROR, F, n->beat, "\"flyin\" must be true or {\"dist\": 20, \"yaw\": 90, \"elev\": 0, \"lands\": 1}");
		/* a slide flies in along its own arrow (the direction solved from the camera): only "dist" and the times count */
	}
	n->appear = (float)num_of(e, "appear", NAN, F, n->beat, is);       /* absent: the way's; 0 (a game's ghost notes): only at its time */
	if (n->appear < 0.0f || n->appear > 1000.0f) { pj_issue(is, PJ_WARN, F, n->beat, "\"appear\" is beats on screen before the note (the games: 0 to 96)"); n->appear = NAN; }
	n->has_color = color_of(e, "color", &n->color, F, n->beat, is);
	n->fake = bool_of(e, "fake", false, F, n->beat, is);
	if (n->fake && n->adlib) pj_issue(is, PJ_WARN, F, n->beat, "a fake AD-LIB shows nothing: an AD-LIB is invisible");
	/* a game's own values, as an import keeps them */
	v = js_get(e, "look");
	if (v && look_of(v, n->look, F, n->beat, is)) n->has_look = true;
	v = js_get(e, "arrow");
	if (v && arrow_of(v, n->arrow, F, n->beat, is)) n->has_arrow = true;
	n->flag_18 = (u8)num_of(e, "flag_18", 0, F, n->beat, is);
	if (js_get(e, "spin")) {
		n->spin = (float)num_of(e, "spin", 112.5, F, n->beat, is);
		n->has_spin = true;
		if (n->type != PJ_MULTI) pj_issue(is, PJ_WARN, F, n->beat, "\"spin\" only means something on a multi (ignored)");
	}
	v = js_get(e, "partner");
	if (v) {
		if (!n->dual) pj_issue(is, PJ_WARN, F, n->beat, "\"partner\" only means something on a dual slide (ignored)");
		else read_partner(v, n, F, is);
	}
	n->has_fx_color = color_of(e, "fx_color", &n->fx_color, F, n->beat, is);
	n->flags = (u8)num_of(e, "flags", 0, F, n->beat, is);
	if (n->flags) n->adlib = true;
	n->guide = js_get(e, "guide") ? (bool_of(e, "guide", false, F, n->beat, is) ? 1 : 0) : -1;
	/* the bounce: whole hops (0: straight in) from bounce_at; the games check the bounce point (above 1: 2 - it) is
	 * within -1..1 of the fly-in's distance */
	{
		double b = num_of(e, "bounces", 0.0, F, n->beat, is);
		if (b < 0.0 || b > 255.0 || b != floor(b)) { pj_issue(is, PJ_ERROR, F, n->beat, "\"bounces\" is a whole number of hops, 0 to 255"); b = 0.0; }
		n->bounces = (u32)b;
		n->bounce_at = (float)num_of(e, "bounce_at", 1.4, F, n->beat, is);
		if (n->bounces && n->flyin && !(n->bounce_at >= -1.0f && n->bounce_at <= 3.0f)) { pj_issue(is, PJ_ERROR, F, n->beat, "\"bounce_at\" is -1 to 3 (the bounce point: that much of the fly-in's distance out, above 1 counted down from 2)"); n->bounce_at = 1.4f; }
	}
	*ok = true;
}

static void read_chart(Project* p, int d, const Js* j, const char* F, PjIssues* is)
{
	static const char* const keys[] = { "notes", "timing", "tempo_ms", "ends", NULL };
	const Js* notes = js_get(j, "notes");
	const Js* tl = js_get(j, "timing");
	const Js* tm = js_get(j, "tempo_ms");
	const Js* en = js_get(j, "ends");
	PjChart* c = &p->charts[d];
	u32 i, k;
	check_keys(j, keys, F, NAN, is);
	c->present = true;
	/* the chart's own ends ({"song": s, "rail": s, "course": s}), as an import keeps them */
	c->ends[0] = c->ends[1] = c->ends[2] = NAN;
	if (en) {
		static const char* const ekeys[] = { "song", "rail", "course", NULL };
		if (en->kind != JS_OBJ) pj_issue(is, PJ_ERROR, F, NAN, "\"ends\" is the chart's own ends in seconds, {\"song\": ..., \"rail\": ..., \"course\": ...}");
		else {
			check_keys(en, ekeys, F, NAN, is);
			for (k = 0; k < 3; k++) {
				c->ends[k] = (float)num_of(en, ekeys[k], NAN, F, NAN, is);
				if (!isnan(c->ends[k]) && !(c->ends[k] > 0.0f && c->ends[k] < 100000.0f)) { pj_issue(is, PJ_ERROR, F, NAN, "\"ends\": \"%s\" is seconds, above 0", ekeys[k]); c->ends[k] = NAN; }
			}
		}
	}
	/* the chart's own BPM records ([[ms, bpm], ...] in time order), as an import keeps a chart whose tempo is not the song's */
	if (tm) {
		if (tm->kind != JS_ARR || !tm->n) pj_issue(is, PJ_ERROR, F, NAN, "\"tempo_ms\" is the chart's BPM records, [[ms, bpm], ...]");
		else if ((c->tempo_ms = (u32*)calloc(tm->n, 2 * sizeof *c->tempo_ms)) != NULL)
			for (i = 0; i < tm->n; i++) {
				const Js* e = &tm->items[i];
				if (e->kind != JS_ARR || e->n != 2 || e->items[0].kind != JS_NUM || e->items[1].kind != JS_NUM || e->items[0].num < 0 || e->items[1].num < 1) {
					pj_issue(is, PJ_ERROR, F, NAN, "\"tempo_ms\" record %u is not [ms, bpm]", (unsigned)i + 1);
					continue;
				}
				if (c->ntempo_ms && (u32)e->items[0].num < c->tempo_ms[2 * (c->ntempo_ms - 1)]) { pj_issue(is, PJ_ERROR, F, NAN, "\"tempo_ms\" records must be in time order"); continue; }
				c->tempo_ms[2 * c->ntempo_ms] = (u32)e->items[0].num;
				c->tempo_ms[2 * c->ntempo_ms + 1] = (u32)e->items[1].num;
				c->ntempo_ms++;
			}
	}
	/* a game's own timing lists (Miss, Unmute, Limit, Mute: [[ms, kind, value], ...] each), as an import keeps them */
	if (tl) {
		if (tl->kind != JS_ARR || tl->n != 4) pj_issue(is, PJ_ERROR, F, NAN, "\"timing\" is the four timing lists, each [[ms, kind, value], ...]");
		else {
			c->has_timing = true;
			for (k = 0; k < 4; k++) {
				const Js* L = &tl->items[k];
				if (L->kind != JS_ARR) { c->has_timing = false; break; }
				c->timing[k] = (PjTiming*)calloc(L->n ? L->n : 1, sizeof *c->timing[k]);
				for (i = 0; c->timing[k] && i < L->n; i++) {
					const Js* e = &L->items[i];
					if (e->kind != JS_ARR || e->n != 3) continue;
					c->timing[k][c->ntiming[k]].time = (u32)e->items[0].num;
					c->timing[k][c->ntiming[k]].kind = (u32)e->items[1].num;
					c->timing[k][c->ntiming[k]].value = (float)item_num(e, 2);
					c->ntiming[k]++;
				}
			}
		}
	}
	if (!notes || notes->kind != JS_ARR) { pj_issue(is, PJ_ERROR, F, NAN, "needs \"notes\": [ ... ]"); return; }
	c->notes = (PjNote*)calloc(notes->n ? notes->n : 1, sizeof *c->notes);
	if (!c->notes) { pj_issue(is, PJ_ERROR, F, NAN, "out of memory"); return; }
	for (i = 0; i < notes->n; i++) {
		bool ok;
		read_note(&notes->items[i], &c->notes[c->n], F, is, &ok);
		if (ok) c->n++;
	}
	if (!c->level) pj_issue(is, PJ_WARN, F, NAN, "no level for %s in project.json's \"levels\": 1 is used", pj_diff_names[d]);
	if (!c->level) c->level = 1;
}

/* the names the course, camera and stage readers give their issues: course.json, or course.hard.json when
 * a difficulty's own is read (pj_load_diff) */
static _Thread_local char s_course_F[40] = "course.json", s_camera_F[40] = "camera.json", s_stage_F[40] = "stage.json";

/* ---- course.json --------------------------------------------------------------------------- */

static void read_course(Project* p, const Js* j, PjIssues* is)
{
	static const char* const keys[] = { "speed", "start", "heading", "pitch", "segments", "points", "extend", NULL };
	static const char* const seg_keys[] = { "beats", "turn", "climb", "speed", NULL };
	const char* F = s_course_F;
	PjCourse* c = &p->course;
	const Js *v;
	u32 i;
	check_keys(j, keys, F, NAN, is);
	c->speed = (float)num_of(j, "speed", c->speed, F, NAN, is);
	if (!(c->speed > 0.0f && c->speed <= 100.0f)) { pj_issue(is, PJ_ERROR, F, NAN, "\"speed\" is units per beat (the games: 5 to 9)"); c->speed = 7.0f; }
	vec3_of(j, "start", c->start, F, NAN, is);
	c->heading = (float)num_of(j, "heading", 0.0, F, NAN, is);
	c->pitch = (float)num_of(j, "pitch", 0.0, F, NAN, is);
	c->extend = bool_of(j, "extend", true, F, NAN, is);
	v = js_get(j, "points");
	if (v) {
		if (js_get(j, "segments")) pj_issue(is, PJ_WARN, F, NAN, "both \"points\" and \"segments\": the points are used");
		if (v->kind != JS_ARR || v->n < 2) { pj_issue(is, PJ_ERROR, F, NAN, "\"points\" must be at least two [beat, x, y, z]"); return; }
		c->pts = (PjPoint*)calloc(v->n, sizeof *c->pts);
		if (!c->pts) return;
		for (i = 0; i < v->n; i++) {
			const Js* e = &v->items[i];
			if (e->kind != JS_ARR || e->n != 4 || e->items[0].kind != JS_NUM) {
				pj_issue(is, PJ_ERROR, F, NAN, "point %u must be [beat, x, y, z]", (unsigned)i + 1);
				continue;
			}
			c->pts[c->npts].beat = e->items[0].num;
			c->pts[c->npts].x = (float)item_num(e, 1);
			c->pts[c->npts].y = (float)item_num(e, 2);
			c->pts[c->npts].z = (float)item_num(e, 3);
			if (c->npts && c->pts[c->npts].beat < c->pts[c->npts - 1].beat) {
				if (c->extend) { pj_issue(is, PJ_ERROR, F, c->pts[c->npts].beat, "points must be in beat order"); continue; }
				pj_issue(is, PJ_NOTE, F, c->pts[c->npts].beat, "a point before the one ahead of it: kept as it is");
			}
			c->npts++;
		}
		return;
	}
	v = js_get(j, "segments");
	if (!v) return;
	if (v->kind != JS_ARR) { pj_issue(is, PJ_ERROR, F, NAN, "\"segments\" must be a list"); return; }
	c->seg = (PjSegment*)calloc(v->n ? v->n : 1, sizeof *c->seg);
	if (!c->seg) return;
	for (i = 0; i < v->n; i++) {
		const Js* e = &v->items[i];
		PjSegment* s = &c->seg[c->nseg];
		check_keys(e, seg_keys, F, NAN, is);
		s->beats = num_of(e, "beats", NAN, F, NAN, is);
		if (e->kind != JS_OBJ || !(s->beats > 0.0)) { pj_issue(is, PJ_ERROR, F, NAN, "segment %u needs \"beats\" (its length in beats)", (unsigned)i + 1); continue; }
		s->turn = (float)num_of(e, "turn", 0.0, F, NAN, is);
		s->climb = (float)num_of(e, "climb", 0.0, F, NAN, is);
		s->speed = (float)num_of(e, "speed", 0.0, F, NAN, is);
		if (s->speed < 0.0f || s->speed > 100.0f) { pj_issue(is, PJ_ERROR, F, NAN, "segment %u: \"speed\" is units per beat", (unsigned)i + 1); s->speed = 0.0f; }
		c->nseg++;
	}
}

/* ---- camera.json ---------------------------------------------------------------------------- */

typedef struct { const char* name; float dist, yaw, elev, off_z; } CamPreset;

/* follow is the corpus mode of every field (render_cam_default_key); the rest are starting points */
static const CamPreset k_presets[] = {
	{ "follow", 20.0f, 0.0f, 120.0f, 4.0f },
	{ "near", 14.0f, 0.0f, 125.0f, 4.0f },
	{ "far", 32.0f, 0.0f, 120.0f, 4.0f },
	{ "high", 24.0f, 0.0f, 100.0f, 4.0f },
	{ "low", 16.0f, 0.0f, 160.0f, 4.0f },
	{ "top", 30.0f, 0.0f, 90.0f, 4.0f },
	{ "behind", 20.0f, 0.0f, 175.0f, 4.0f },
	{ "side_right", 20.0f, 90.0f, 145.0f, 4.0f },
	{ "side_left", 20.0f, -90.0f, 145.0f, 4.0f },
	{ "front", 22.0f, 180.0f, 140.0f, 4.0f },
};

static const char* const k_places[] = { "follow", "fixed", "hold", "tripod", "free", "freeeye", "freetarget" };
static const char* const k_blends[] = { "cut", "poses", "params" };

static bool name_index(const Js* v, const char* const* names, u32 count, u8* out)
{
	char s[32];
	u32 k;
	if (v->kind == JS_NUM && v->num >= 0 && v->num < count && v->num == floor(v->num)) { *out = (u8)v->num; return true; }
	if (v->kind != JS_STR) return false;
	squash(v->str, s, sizeof s);
	for (k = 0; k < count; k++) if (!strcmp(s, names[k])) { *out = (u8)k; return true; }
	return false;
}

/* the shot kinds: a preset's numbers and a placement (spin: a follow shot that rolls) */
static const char* const k_shot_kinds[] = { "follow", "near", "far", "high", "low", "top", "behind", "sideright", "sideleft", "front",
                                            "spin", "tripod", "fixed", "free" };

static void read_shots(Project* p, const Js* v, PjIssues* is)
{
	static const char* const shot_keys[] = { "beat", "shot", "blend", "course", "dist", "yaw", "elev", "offset", "roll", "ortho",
	                                         "spin", "target", "eye", NULL };
	const char* F = s_camera_F;
	u32 i, k;
	if (v->kind != JS_ARR) { pj_issue(is, PJ_ERROR, F, NAN, "\"shots\" must be a list of {\"beat\": 0, \"shot\": \"follow\"}"); return; }
	p->shots = (PjShot*)calloc(v->n ? v->n : 1, sizeof *p->shots);
	if (!p->shots) return;
	for (i = 0; i < v->n; i++) {
		const Js* e = &v->items[i];
		PjShot* s = &p->shots[p->nshots];
		const CamPreset* pr = &k_presets[0];
		char kind[32];
		s->beat = num_of(e, "beat", NAN, F, NAN, is);
		if (e->kind != JS_OBJ || isnan(s->beat)) { pj_issue(is, PJ_ERROR, F, NAN, "shot %u needs a \"beat\"", (unsigned)i + 1); continue; }
		check_keys(e, shot_keys, F, s->beat, is);
		squash(js_str(js_get(e, "shot"), "follow"), kind, sizeof kind);
		for (k = 0; k < sizeof k_shot_kinds / sizeof k_shot_kinds[0] && strcmp(kind, k_shot_kinds[k]); k++) {}
		if (k == sizeof k_shot_kinds / sizeof k_shot_kinds[0]) {
			pj_issue(is, PJ_ERROR, F, s->beat, "\"%s\" is not a shot (follow near far high low top behind side_right side_left front spin tripod fixed free)",
			         js_str(js_get(e, "shot"), "?"));
			k = 0;
		}
		snprintf(s->kind, sizeof s->kind, "%s", k_shot_kinds[k]);
		if (k < sizeof k_presets / sizeof k_presets[0]) pr = &k_presets[k];
		s->place = !strcmp(s->kind, "tripod") ? 3 : !strcmp(s->kind, "fixed") ? 1 : !strcmp(s->kind, "free") ? 4 : 0;
		s->dist = (float)num_of(e, "dist", pr->dist, F, s->beat, is);
		s->yaw = (float)num_of(e, "yaw", pr->yaw, F, s->beat, is);
		s->elev = (float)num_of(e, "elev", pr->elev, F, s->beat, is);
		s->off[2] = pr->off_z;
		vec3_of(e, "offset", s->off, F, s->beat, is);
		s->roll = (float)num_of(e, "roll", 0.0, F, s->beat, is);
		s->spin = (float)num_of(e, "spin", !strcmp(s->kind, "spin") ? 360.0 : 0.0, F, s->beat, is);
		s->ortho = bool_of(e, "ortho", false, F, s->beat, is);
		s->course = bool_of(e, "course", s->place != 4, F, s->beat, is);
		s->blend = num_of(e, "blend", 0.0, F, s->beat, is);
		if (s->blend < 0.0) { pj_issue(is, PJ_ERROR, F, s->beat, "\"blend\" is beats of turning into the shot (0: a cut)"); s->blend = 0.0; }
		if (s->place == 4 && ((int)vec3_of(e, "target", s->target, F, s->beat, is) + (int)vec3_of(e, "eye", s->eye, F, s->beat, is)) < 2)   /* both read, both reported */
			pj_issue(is, PJ_ERROR, F, s->beat, "a free shot needs \"target\" and \"eye\" ([x, y, z] each)");
		if (!(s->dist > 0.0f) && s->place != 4) pj_issue(is, PJ_ERROR, F, s->beat, "\"dist\" must be above 0");
		if (p->nshots && s->beat <= p->shots[p->nshots - 1].beat) { pj_issue(is, PJ_ERROR, F, s->beat, "shots must be in beat order, one per beat"); continue; }
		if (p->nshots && s->blend > s->beat - p->shots[p->nshots - 1].beat) {
			pj_issue(is, PJ_WARN, F, s->beat, "the blend is longer than the shot before it: shortened to it");
			s->blend = s->beat - p->shots[p->nshots - 1].beat;
		}
		p->nshots++;
	}
}

static void read_camera(Project* p, const Js* j, PjIssues* is)
{
	static const char* const keys[] = { "keys", "shots", NULL };
	static const char* const key_keys[] = { "beat", "preset", "place", "blend", "dist", "yaw", "elev", "offset", "roll",
	                                        "ortho", "target", "eye", NULL };
	const char* F = s_camera_F;
	const Js* v = js_get(j, "keys");
	u32 i, k;
	check_keys(j, keys, F, NAN, is);
	if (js_get(j, "shots")) {
		if (v) pj_issue(is, PJ_WARN, F, NAN, "both \"shots\" and \"keys\": the shots are used");
		read_shots(p, js_get(j, "shots"), is);
		return;
	}
	if (!v || v->kind != JS_ARR) { pj_issue(is, PJ_ERROR, F, NAN, "needs \"shots\": [ ... ] or \"keys\": [ ... ]"); return; }
	p->cam = (PjCamKey*)calloc(v->n ? v->n : 1, sizeof *p->cam);
	if (!p->cam) return;
	for (i = 0; i < v->n; i++) {
		const Js* e = &v->items[i];
		PjCamKey* c = &p->cam[p->ncam];
		const Js* x;
		const CamPreset* pr = &k_presets[0];
		c->beat = num_of(e, "beat", NAN, F, NAN, is);
		if (e->kind != JS_OBJ || isnan(c->beat)) { pj_issue(is, PJ_ERROR, F, NAN, "camera key %u needs a \"beat\"", (unsigned)i + 1); continue; }
		check_keys(e, key_keys, F, c->beat, is);
		x = js_get(e, "preset");
		if (x) {
			char s[32];
			squash(js_str(x, ""), s, sizeof s);
			for (k = 0; k < sizeof k_presets / sizeof k_presets[0]; k++) {
				char pn[32];
				squash(k_presets[k].name, pn, sizeof pn);
				if (!strcmp(s, pn)) break;
			}
			if (k == sizeof k_presets / sizeof k_presets[0])
				pj_issue(is, PJ_ERROR, F, c->beat, "\"%s\" is not a camera preset (follow near far high low top behind side_right side_left front)", js_str(x, "?"));
			else pr = &k_presets[k];
		}
		c->dist = (float)num_of(e, "dist", pr->dist, F, c->beat, is);
		c->yaw = (float)num_of(e, "yaw", pr->yaw, F, c->beat, is);
		c->elev = (float)num_of(e, "elev", pr->elev, F, c->beat, is);
		c->off[2] = pr->off_z;
		vec3_of(e, "offset", c->off, F, c->beat, is);
		c->roll = (float)num_of(e, "roll", 0.0, F, c->beat, is);
		c->ortho = bool_of(e, "ortho", false, F, c->beat, is);
		c->blend = 0;
		x = js_get(e, "place");
		if (x && !name_index(x, k_places, 7, &c->place))
			pj_issue(is, PJ_ERROR, F, c->beat, "\"place\" must be follow, fixed, hold, tripod, free, free_eye or free_target");
		x = js_get(e, "blend");
		if (x && !name_index(x, k_blends, 3, &c->blend))
			pj_issue(is, PJ_ERROR, F, c->beat, "\"blend\" (how this key moves to the next) must be cut, poses or params");
		if (vec3_of(e, "target", c->target, F, c->beat, is) && !(c->place == 4 || c->place == 6))
			pj_issue(is, PJ_NOTE, F, c->beat, "\"target\" is only used by place free and free_target");
		if (vec3_of(e, "eye", c->eye, F, c->beat, is) && !(c->place == 4 || c->place == 5))
			pj_issue(is, PJ_NOTE, F, c->beat, "\"eye\" is only used by place free and free_eye");
		if (c->dist < 0.0f) pj_issue(is, PJ_ERROR, F, c->beat, "\"dist\" must be 0 or more");
		else if (c->dist == 0.0f && c->place != 2 && c->place != 4 && c->place != 5) pj_issue(is, PJ_WARN, F, c->beat, "\"dist\" 0: the camera sits on the point it looks at");
		if (p->ncam && c->beat < p->cam[p->ncam - 1].beat) { pj_issue(is, PJ_ERROR, F, c->beat, "camera keys must be in beat order"); continue; }
		p->ncam++;
	}
}

/* ---- stage.json ------------------------------------------------------------------------------- */

/* [a, b] beats */
static bool span_of(const Js* obj, const char* key, double out[2], const char* file, double beat, PjIssues* is)
{
	const Js* v = js_get(obj, key);
	if (!v) return false;
	if (v->kind != JS_ARR || v->n != 2 || v->items[0].kind != JS_NUM || v->items[1].kind != JS_NUM) {
		pj_issue(is, PJ_ERROR, file, beat, "\"%s\" must be [from, to] in beats", key);
		return false;
	}
	out[0] = v->items[0].num;
	out[1] = v->items[1].num;
	return true;
}

/* the author's own models: {"name": "spiral", "file": "models/spiral.obj", "scale": 1, "up": "y", "mirror": false, "tag": "3fa2"} */
static void read_models(Project* p, const Js* v, PjIssues* is)
{
	static const char* const keys[] = { "name", "file", "scale", "up", "mirror", "tag", "colors", "triangles", "pixels", "sides", NULL };
	const char* F = s_stage_F;
	u32 i, k;
	if (v->kind != JS_ARR) { pj_issue(is, PJ_ERROR, F, NAN, "\"models\" must be a list of {\"name\": \"spiral\", \"file\": \"models/spiral.obj\"}"); return; }
	p->models = (PjModel*)calloc(v->n ? v->n : 1, sizeof *p->models);
	if (!p->models) return;
	for (i = 0; i < v->n; i++) {
		const Js* e = &v->items[i];
		PjModel* m = &p->models[p->nmodels];
		const char* name = str_of(e, "name", F, is);
		const char* file = str_of(e, "file", F, is);
		const char* tag = js_str(js_get(e, "tag"), "");
		const char* up = js_str(js_get(e, "up"), "y");
		size_t nl = strlen(name);
		bool ok = nl >= 1 && nl <= 25;
		char tg[8];
		if (e->kind != JS_OBJ) { pj_issue(is, PJ_ERROR, F, NAN, "model %u must be { ... }", (unsigned)i + 1); continue; }
		check_keys(e, keys, F, NAN, is);
		for (k = 0; k < nl && ok; k++) ok = isalnum((unsigned char)name[k]) || name[k] == '_' || name[k] == '-';
		if (!ok) { pj_issue(is, PJ_ERROR, F, NAN, "model %u: \"name\" is 1 to 25 letters, digits, _ or -", (unsigned)i + 1); continue; }
		for (k = 0; k < p->nmodels && strcmp(p->models[k].name, name); k++) {}
		if (k < p->nmodels) { pj_issue(is, PJ_ERROR, F, NAN, "two models are called \"%s\"", name); continue; }
		if (!file[0]) { pj_issue(is, PJ_ERROR, F, NAN, "the model \"%s\" needs a \"file\" in the project folder", name); continue; }
		snprintf(m->name, sizeof m->name, "%s", name);
		m->file = dup_s(file);
		m->scale = (float)num_of(e, "scale", 1.0, F, NAN, is);
		if (!(m->scale > 0.0f)) { pj_issue(is, PJ_ERROR, F, NAN, "the model \"%s\": \"scale\" must be above 0", name); m->scale = 1.0f; }
		m->z_up = !strcmp(up, "z");
		if (strcmp(up, "y") && strcmp(up, "z")) pj_issue(is, PJ_WARN, F, NAN, "the model \"%s\": \"up\" is \"y\" or \"z\"", name);
		m->mirror = bool_of(e, "mirror", false, F, NAN, is);
		/* a picture: a model per colour, named u<tag>_<name>_<n> (n up to 32: the name keeps to 22 so that fits the
		 * games' 31); its options as the editor's library sets them */
		{
			size_t fl = strlen(file);
			m->picture = fl > 4 && (!strcmp(file + fl - 4, ".png") || !strcmp(file + fl - 4, ".PNG"));
		}
		if (m->picture) {
			double v;
			if (nl > 22) { pj_issue(is, PJ_ERROR, F, NAN, "the picture \"%s\": a picture's name is at most 22 letters (each colour is a model of its own, named after it)", name); free(m->file); m->file = NULL; continue; }
			v = num_of(e, "colors", 16, F, NAN, is);
			m->pic_colors = v < 2 ? 2 : v > 32 ? 32 : (u32)v;
			v = num_of(e, "triangles", 5000, F, NAN, is);
			m->pic_triangles = v < 100 ? 100 : v > 1000000 ? 1000000 : (u32)v;
			v = num_of(e, "pixels", 128, F, NAN, is);
			m->pic_pixels = v < 8 ? 8 : v > 512 ? 512 : (u32)v;
			m->pic_one_side = num_of(e, "sides", 2, F, NAN, is) == 1;
		}
		/* the name in the game: u<tag>_<name>, the tag four hex digits (stage.json's, else from the name and the file) */
		ok = strlen(tag) == 4;
		for (k = 0; k < 4 && ok; k++) ok = isxdigit((unsigned char)tag[k]) != 0;
		if (ok) {
			for (k = 0; k < 4; k++) tg[k] = (char)tolower((unsigned char)tag[k]);
			tg[4] = '\0';
		} else {
			u32 h = 2166136261u;
			const char* s;
			for (s = name; *s; s++) { h ^= (u8)*s; h *= 16777619u; }
			for (s = file; *s; s++) { h ^= (u8)*s; h *= 16777619u; }
			snprintf(tg, sizeof tg, "%04x", (unsigned)(h & 0xffffu));
		}
		snprintf(m->game_name, sizeof m->game_name, "u%s_%s", tg, name);
		p->nmodels++;
	}
}

static void read_objects(Project* p, const Js* v, PjIssues* is)
{
	static const char* const keys[] = { "name", "model", "at", "every", "until", "offset", "pos", "mirror", "face", "scale", "rotate", "color",
	                                    "wire", "hue", "nofade", "show", "near", "fade", "pulse", "spin", "bob", "scatter", "spread", "seed", NULL };
	const char* F = s_stage_F;
	u32 i;
	if (v->kind != JS_ARR) { pj_issue(is, PJ_ERROR, F, NAN, "\"objects\" must be a list"); return; }
	p->objs = (PjObject*)calloc(v->n ? v->n : 1, sizeof *p->objs);
	if (!p->objs) return;
	for (i = 0; i < v->n; i++) {
		const Js* e = &v->items[i];
		PjObject* o = &p->objs[p->nobjs];
		const char* m = str_of(e, "model", F, is);
		const Js* sc;
		double beat = num_of(e, "at", NAN, F, NAN, is);
		if (e->kind != JS_OBJ) { pj_issue(is, PJ_ERROR, F, NAN, "object %u must be { ... }", (unsigned)i + 1); continue; }
		check_keys(e, keys, F, beat, is);
		if (!m || !m[0] || strlen(m) > 31) { pj_issue(is, PJ_ERROR, F, beat, "object %u needs \"model\": a model of the game (its name, at most 31 letters)", (unsigned)i + 1); continue; }
		snprintf(o->model, sizeof o->model, "%s", m);
		for (o->custom = 0; o->custom < (s32)p->nmodels && strcmp(p->models[o->custom].name, m); o->custom++) {}
		if (o->custom == (s32)p->nmodels) o->custom = -1;
		o->on_course = !isnan(beat);
		o->at = o->on_course ? beat : 0.0;
		if (!o->on_course && !vec3_of(e, "pos", o->pos, F, NAN, is)) { pj_issue(is, PJ_ERROR, F, NAN, "object %u (%s) needs \"at\" (a beat on the course) or \"pos\" ([x, y, z])", (unsigned)i + 1, m); continue; }
		o->every = num_of(e, "every", 0.0, F, beat, is);
		o->until = num_of(e, "until", o->at, F, beat, is);
		if (o->every < 0.0 || (o->every > 0.0 && o->every < 0.25)) { pj_issue(is, PJ_ERROR, F, beat, "\"every\" is beats between copies (a quarter at least)"); o->every = 0.0; }
		vec3_of(e, "offset", o->off, F, beat, is);
		o->mirror = bool_of(e, "mirror", false, F, beat, is);
		o->face = bool_of(e, "face", o->on_course, F, beat, is);
		o->scale[0] = o->scale[1] = o->scale[2] = 1.0f;
		sc = js_get(e, "scale");
		if (sc && sc->kind == JS_NUM) o->scale[0] = o->scale[1] = o->scale[2] = (float)sc->num;
		else if (sc) vec3_of(e, "scale", o->scale, F, beat, is);
		vec3_of(e, "rotate", o->rot, F, beat, is);
		o->color = 0xffffffffu;
		color_of(e, "color", &o->color, F, beat, is);
		o->wire = bool_of(e, "wire", false, F, beat, is);
		o->hue = bool_of(e, "hue", false, F, beat, is);
		o->nofade = bool_of(e, "nofade", false, F, beat, is);
		o->has_show = span_of(e, "show", o->show, F, beat, is);
		o->has_near = span_of(e, "near", o->near_, F, beat, is);
		o->has_fade = span_of(e, "fade", o->fade, F, beat, is);
		o->pulse = (float)num_of(e, "pulse", 0.0, F, beat, is);
		o->spin = (float)num_of(e, "spin", 0.0, F, beat, is);
		o->bob = (float)num_of(e, "bob", 0.0, F, beat, is);
		o->scatter = (u32)num_of(e, "scatter", 0, F, beat, is);
		o->spread[0] = 60.0f; o->spread[1] = 40.0f; o->spread[2] = 60.0f;
		vec3_of(e, "spread", o->spread, F, beat, is);
		o->seed = (u32)num_of(e, "seed", 1, F, beat, is);
		if (o->scatter && o->on_course) pj_issue(is, PJ_WARN, F, beat, "\"scatter\" is for objects in the world (\"pos\"): ignored");
		if (o->scatter > 2000) { pj_issue(is, PJ_ERROR, F, beat, "\"scatter\": %u is far past the games' budget", (unsigned)o->scatter); o->scatter = 0; }
		p->nobjs++;
	}
}

static void read_effects(Project* p, const Js* v, PjIssues* is)
{
	static const char* const keys[] = { "beat", "effect", "color", NULL };
	static const char* const names[] = { "off", "spokes", "bands", "spectrum", "rings", "rays", "wheel", "arcs" };
	const char* F = s_stage_F;
	u32 i, k;
	if (v->kind != JS_ARR) { pj_issue(is, PJ_ERROR, F, NAN, "\"effects\" must be a list of {\"beat\": 0, \"effect\": \"rays\"}"); return; }
	p->fx = (PjEffect*)calloc(v->n ? v->n : 1, sizeof *p->fx);
	if (!p->fx) return;
	for (i = 0; i < v->n; i++) {
		const Js* e = &v->items[i];
		const Js* x = js_get(e, "effect");
		PjEffect* f = &p->fx[p->nfx];
		f->beat = num_of(e, "beat", NAN, F, NAN, is);
		if (e->kind != JS_OBJ || isnan(f->beat)) { pj_issue(is, PJ_ERROR, F, NAN, "effect %u needs a \"beat\"", (unsigned)i + 1); continue; }
		check_keys(e, keys, F, f->beat, is);
		if (x && x->kind == JS_NUM && x->num >= 0 && x->num <= 7) f->kind = (u32)x->num;
		else {
			char s[32];
			squash(js_str(x, "off"), s, sizeof s);
			for (k = 0; k < 8 && strcmp(s, names[k]); k++) {}
			if (k == 8) { pj_issue(is, PJ_ERROR, F, f->beat, "\"effect\" must be off, spokes, bands, spectrum, rings, rays, wheel or arcs"); continue; }
			f->kind = k;
		}
		f->rgba = 0xffffff4cu;                          /* the corpus' most common: white at 0.3 */
		color_of(e, "color", &f->rgba, F, f->beat, is);
		if (p->nfx && f->beat < p->fx[p->nfx - 1].beat) pj_issue(is, PJ_NOTE, F, f->beat, "effects out of beat order: kept in the order given");
		p->nfx++;
	}
}

static void read_particles(Project* p, const Js* v, PjIssues* is)
{
	static const char* const keys[] = { "beat", "sprite", "mode", "every", "life", "drift", "size", "color", "a", "res", NULL };
	static const char* const modes[] = { "off", "scatter", "grid", "circle" };
	const char* F = s_stage_F;
	u32 i, k;
	if (v->kind == JS_NUM) { p->particle_spread = (float)v->num; return; }   /* an older project's spread */
	if (v->kind != JS_ARR) { pj_issue(is, PJ_ERROR, F, NAN, "\"particles\" must be a list of {\"beat\": 0, \"sprite\": 3}"); return; }
	p->parts = (PjParticles*)calloc(v->n ? v->n : 1, sizeof *p->parts);
	if (!p->parts) return;
	for (i = 0; i < v->n; i++) {
		const Js* e = &v->items[i];
		const Js* m = js_get(e, "mode");
		PjParticles* q = &p->parts[p->nparts];
		q->beat = num_of(e, "beat", NAN, F, NAN, is);
		if (e->kind != JS_OBJ || isnan(q->beat)) { pj_issue(is, PJ_ERROR, F, NAN, "particles %u need a \"beat\"", (unsigned)i + 1); continue; }
		check_keys(e, keys, F, q->beat, is);
		q->mode = 1;
		if (m) {
			char s[32];
			squash(js_str(m, ""), s, sizeof s);
			for (k = 0; k < 4 && strcmp(s, modes[k]); k++) {}
			if (k == 4) { pj_issue(is, PJ_ERROR, F, q->beat, "\"mode\" must be off, scatter, grid or circle"); continue; }
			q->mode = k;
		}
		q->sprite = (u32)num_of(e, "sprite", 3, F, q->beat, is);
		if (q->sprite < 1 || q->sprite > 5) { pj_issue(is, PJ_ERROR, F, q->beat, "\"sprite\" is 1 to 5 (the game's particle pictures)"); q->sprite = 3; }
		q->res = (s32)num_of(e, "res", -1, F, q->beat, is);       /* a game's record whose list is not a sprite's, as kept */
		q->a = (u32)num_of(e, "a", 1, F, q->beat, is);
		q->every = (float)num_of(e, "every", 0.5, F, q->beat, is);
		q->life = (float)num_of(e, "life", 8.0, F, q->beat, is);
		vec3_of(e, "drift", q->drift, F, q->beat, is);
		q->size = (u32)num_of(e, "size", 120, F, q->beat, is);
		q->rgba = 0xffffff7fu;                          /* the corpus' most common: white at 0.5 */
		color_of(e, "color", &q->rgba, F, q->beat, is);
		/* (an "every" of 0 spawns once, on the cue's first frame: game.decrypted.exe 0x5ef870) */
		if (q->mode != 0 && (q->every < 0.0f || !(q->life > 0.0f))) pj_issue(is, PJ_WARN, F, q->beat, "\"life\" is beats (above 0) and \"every\" beats (0: once): this spawner spawns nothing");
		if (p->nparts && q->beat < p->parts[p->nparts - 1].beat) pj_issue(is, PJ_NOTE, F, q->beat, "particles out of beat order: kept in the order given");
		p->nparts++;
	}
}

/* "way": { "keys": [{"beat": 32, "beats": 0}, ...] }: how far ahead the way is drawn from each beat on (0 hides it) */
static void read_way_keys(Project* p, const Js* v, PjIssues* is)
{
	static const char* const keys[] = { "beat", "beats", "tint", "tint_b", NULL };
	const char* F = s_stage_F;
	u32 i;
	if (!v) return;
	if (v->kind != JS_ARR) { pj_issue(is, PJ_ERROR, F, NAN, "\"way\": \"keys\" must be a list of {\"beat\": 32, \"beats\": 0}"); return; }
	p->way_keys = (PjWayKey*)calloc(v->n ? v->n : 1, sizeof *p->way_keys);
	if (!p->way_keys) return;
	for (i = 0; i < v->n; i++) {
		const Js* e = &v->items[i];
		PjWayKey* k = &p->way_keys[p->nway_keys];
		k->beat = num_of(e, "beat", NAN, F, NAN, is);
		if (e->kind != JS_OBJ || isnan(k->beat)) { pj_issue(is, PJ_ERROR, F, NAN, "way key %u needs a \"beat\"", (unsigned)i + 1); continue; }
		check_keys(e, keys, F, k->beat, is);
		k->beats = (float)num_of(e, "beats", p->way_beats, F, k->beat, is);
		if (!(k->beats >= 0.0f && k->beats <= 1000.0f)) { pj_issue(is, PJ_ERROR, F, k->beat, "\"beats\" is how far ahead the way is drawn: 0 (hidden) to 32 (999: as far as it goes)"); continue; }
		if (k->beats > 32.0f && k->beats < 999.0f) pj_issue(is, PJ_NOTE, F, k->beat, "the way drawn %g beats ahead: past the 32 the editor offers", k->beats);
		k->tint = 0xffffffffu;                         /* the rider's tint: white, none */
		color_of(e, "tint", &k->tint, F, k->beat, is);
		k->tint_b = (u8)num_of(e, "tint_b", 0, F, k->beat, is);
		if (p->nway_keys && k->beat < p->way_keys[p->nway_keys - 1].beat) { pj_issue(is, PJ_ERROR, F, k->beat, "way keys must be in beat order"); continue; }
		p->nway_keys++;
	}
}

/* "fog": { "keys": [{"beat": 16, "on": true, "density": 0.03, "color": "#200040", "blend": true}] }: the fog from each beat on;
 * "blend" fades it into the next key's */
static void read_fog_keys(Project* p, const Js* v, PjIssues* is)
{
	static const char* const keys[] = { "beat", "on", "density", "color", "blend", NULL };
	const char* F = s_stage_F;
	u32 i;
	if (!v) return;
	if (v->kind != JS_ARR) { pj_issue(is, PJ_ERROR, F, NAN, "\"fog\": \"keys\" must be a list of {\"beat\": 16, \"density\": 0.03}"); return; }
	p->fog_keys = (PjFogKey*)calloc(v->n ? v->n : 1, sizeof *p->fog_keys);
	if (!p->fog_keys) return;
	for (i = 0; i < v->n; i++) {
		const Js* e = &v->items[i];
		PjFogKey* k = &p->fog_keys[p->nfog_keys];
		k->beat = num_of(e, "beat", NAN, F, NAN, is);
		if (e->kind != JS_OBJ || isnan(k->beat)) { pj_issue(is, PJ_ERROR, F, NAN, "fog key %u needs a \"beat\"", (unsigned)i + 1); continue; }
		check_keys(e, keys, F, k->beat, is);
		k->on = bool_of(e, "on", true, F, k->beat, is);
		k->density = (float)num_of(e, "density", p->fog_density, F, k->beat, is);
		k->color = p->fog_color;
		color_of(e, "color", &k->color, F, k->beat, is);
		k->blend = bool_of(e, "blend", false, F, k->beat, is);
		if (!(k->density >= 0.0f)) { pj_issue(is, PJ_ERROR, F, k->beat, "\"density\" is 0 to 1 (0.01 the usual)"); continue; }
		if (k->density > 1.0f) pj_issue(is, PJ_NOTE, F, k->beat, "a fog density over 1: everything past the near plane is fog");
		if (p->nfog_keys && k->beat < p->fog_keys[p->nfog_keys - 1].beat) { pj_issue(is, PJ_ERROR, F, k->beat, "fog keys must be in beat order"); continue; }
		p->nfog_keys++;
	}
}

/* "scene": a game's own objects as an import keeps them -- each {"model", "pos", "scale", "rot" (the game's
 * angles), "rgba" (0..1), "f13", "wire", "pulse", "nofade", "parent", "b", "tag3", and the key channels "vis"
 * [[beat, loop, interp, on]], "move" / "size" / "turn" [[beat, loop, interp, x, y, z]], "colors"
 * [[beat, loop, interp, "#rrggbbaa"]]}, and the editor's "hidden" (never drawn; kept, its children move with it) */
static void read_scene(Project* p, const Js* v, PjIssues* is)
{
	static const char* const keys[] = { "model", "pos", "scale", "rot", "rgba", "f13", "wire", "pulse", "nofade", "parent", "b", "tag3",
	                                    "vis", "move", "size", "turn", "colors", "hidden", NULL };
	static const char* const ch[5] = { "vis", "move", "size", "turn", "colors" };
	const char* F = s_stage_F;
	u32 i, c, k, m;
	if (v->kind != JS_ARR) { pj_issue(is, PJ_ERROR, F, NAN, "\"scene\" must be a list of objects"); return; }
	p->scene = (PjSceneObj*)calloc(v->n ? v->n : 1, sizeof *p->scene);
	if (!p->scene) return;
	for (i = 0; i < v->n; i++) {
		const Js* e = &v->items[i];
		PjSceneObj* o = &p->scene[p->nscene];
		const char* mn;
		float tmp[4];
		if (e->kind != JS_OBJ) { pj_issue(is, PJ_ERROR, F, NAN, "scene object %u must be { ... }", (unsigned)i + 1); continue; }
		check_keys(e, keys, F, NAN, is);
		mn = js_str(js_get(e, "model"), "");
		snprintf(o->model, sizeof o->model, "%s", mn);
		o->custom = -1;
		for (m = 0; m < p->nmodels; m++) if (!strcmp(p->models[m].name, mn)) o->custom = (s32)m;
		o->f[3] = o->f[4] = o->f[5] = 1.0f;
		o->f[9] = o->f[10] = o->f[11] = o->f[12] = 1.0f;
		vec3_of(e, "pos", &o->f[0], F, NAN, is);
		vec3_of(e, "scale", &o->f[3], F, NAN, is);
		vec3_of(e, "rot", &o->f[6], F, NAN, is);
		vec3_of(e, "f13", &o->f[13], F, NAN, is);
		{
			const Js* q = js_get(e, "rgba");
			if (q && q->kind == JS_ARR && q->n == 4) { for (k = 0; k < 4; k++) tmp[k] = (float)item_num(q, k); memcpy(&o->f[9], tmp, sizeof tmp); }
		}
		o->wire = bool_of(e, "wire", false, F, NAN, is);
		o->pulse = bool_of(e, "pulse", false, F, NAN, is);
		o->nofade = bool_of(e, "nofade", false, F, NAN, is);
		o->hidden = bool_of(e, "hidden", false, F, NAN, is);
		o->parent = (s16)num_of(e, "parent", -1, F, NAN, is);
		o->b = (s32)num_of(e, "b", -1, F, NAN, is);
		o->tag3 = (u8)num_of(e, "tag3", 0, F, NAN, is);
		for (c = 0; c < 5; c++) {
			const Js* L = js_get(e, ch[c]);
			if (!L) continue;
			if (L->kind != JS_ARR) { pj_issue(is, PJ_ERROR, F, NAN, "scene object %u: \"%s\" must be a list of keys", (unsigned)i + 1, ch[c]); continue; }
			o->k[c] = (PjSceneKey*)calloc(L->n ? L->n : 1, sizeof(PjSceneKey));
			for (k = 0; o->k[c] && k < L->n; k++) {
				const Js* x = &L->items[k];
				PjSceneKey* q = &o->k[c][o->nk[c]];
				u32 need = c == 0 ? 4 : c == 4 ? 4 : 6;
				if (x->kind != JS_ARR || x->n != need || x->items[0].kind != JS_NUM) {
					pj_issue(is, PJ_ERROR, F, NAN, "scene object %u: a \"%s\" key must be [beat, loop, interp, %s]", (unsigned)i + 1, ch[c],
					         c == 0 ? "on" : c == 4 ? "\"#rrggbbaa\"" : "x, y, z");
					continue;
				}
				q->beat = x->items[0].num;
				q->loop = (u8)x->items[1].num;
				q->interp = (u8)x->items[2].num;
				if (c == 0) q->v[0] = (float)item_num(x, 3);
				else if (c == 4) { if (x->items[3].kind != JS_STR || !pj_parse_color(x->items[3].str, &q->rgba)) pj_issue(is, PJ_ERROR, F, q->beat, "a colour key needs \"#rrggbbaa\""); }
				else for (m = 0; m < 3; m++) q->v[m] = (float)item_num(x, 3 + m);
				o->nk[c]++;
			}
		}
		p->nscene++;
	}
}

static void read_stage(Project* p, const Js* j, PjIssues* is)
{
	static const char* const keys[] = { "background", "fog", "way", "particles", "particle_spread", "objects", "effects", "models", "scene", "table_b", NULL };
	static const char* const back_keys[] = { "beat", "colors", "lerp", "pulse", "grid", NULL };
	static const char* const fog_keys[] = { "on", "density", "color", "keys", NULL };
	static const char* const way_keys[] = { "beats", "ahead", "passed", "keys", "start", NULL };
	const char* F = s_stage_F;
	const Js* v;
	u32 i, k;
	check_keys(j, keys, F, NAN, is);
	v = js_get(j, "background");
	if (v && v->kind != JS_ARR) pj_issue(is, PJ_ERROR, F, NAN, "\"background\" must be a list of {\"beat\": 0, \"colors\": [4 colours]}");
	if (v && v->kind == JS_ARR && v->n) {
		p->back = (PjBack*)calloc(v->n, sizeof *p->back);
		for (i = 0; p->back && i < v->n; i++) {
			const Js* e = &v->items[i];
			const Js* cs = js_get(e, "colors");
			PjBack* b = &p->back[p->nback];
			bool ok = true;
			b->beat = num_of(e, "beat", NAN, F, NAN, is);
			check_keys(e, back_keys, F, b->beat, is);
			if (isnan(b->beat)) { pj_issue(is, PJ_ERROR, F, NAN, "background %u needs a \"beat\"", (unsigned)i + 1); continue; }
			if (!cs || cs->kind != JS_ARR || (cs->n != 1 && cs->n != 2 && cs->n != 4)) {
				pj_issue(is, PJ_ERROR, F, b->beat, "\"colors\" must be 1 (flat), 2 (top, bottom) or 4 (top-left, top-right, bottom-left, bottom-right) colours");
				continue;
			}
			for (k = 0; k < cs->n; k++) if (cs->items[k].kind != JS_STR || !pj_parse_color(cs->items[k].str, &b->c[k])) ok = false;
			if (!ok) { pj_issue(is, PJ_ERROR, F, b->beat, "a background colour must be like \"#102040\""); continue; }
			if (cs->n == 1) b->c[1] = b->c[2] = b->c[3] = b->c[0];
			else if (cs->n == 2) { b->c[2] = b->c[3] = b->c[1]; b->c[1] = b->c[0]; }
			b->lerp = bool_of(e, "lerp", true, F, b->beat, is);
			b->pulse = bool_of(e, "pulse", false, F, b->beat, is);
			{
				/* Wai Wai Party's 3x3 background: {"b": 1, "colors": [five colours]} (extension block 1), as an import keeps it */
				const Js* gr = js_get(e, "grid");
				if (gr) {
					const Js* gc = js_get(gr, "colors");
					b->grid_b = (u8)num_of(gr, "b", 0, F, b->beat, is);
					if (gc && gc->kind == JS_ARR && gc->n == 5)
						for (k = 0; k < 5; k++) if (gc->items[k].kind == JS_STR) pj_parse_color(gc->items[k].str, &b->grid[k]);
					b->has_grid = true;
				}
			}
			if (p->nback && b->beat < p->back[p->nback - 1].beat) pj_issue(is, PJ_NOTE, F, b->beat, "background keys out of beat order: kept in the order given");
			p->nback++;
		}
	}
	v = js_get(j, "fog");
	if (v) {
		check_keys(v, fog_keys, F, NAN, is);
		p->fog = bool_of(v, "on", true, F, NAN, is);
		p->fog_density = (float)num_of(v, "density", p->fog_density, F, NAN, is);
		color_of(v, "color", &p->fog_color, F, NAN, is);
		read_fog_keys(p, js_get(v, "keys"), is);
	}
	v = js_get(j, "way");
	if (v) {
		check_keys(v, way_keys, F, NAN, is);
		p->way_beats = (float)num_of(v, "beats", p->way_beats, F, NAN, is);
		if (!(p->way_beats >= 0.0f && p->way_beats <= 1000.0f)) { pj_issue(is, PJ_WARN, F, NAN, "\"way\": \"beats\" is how far ahead the way is drawn (the games: 4 to 16)"); p->way_beats = 8.0f; }
		color_of(v, "ahead", &p->way_ahead, F, NAN, is);
		color_of(v, "passed", &p->way_passed, F, NAN, is);
		read_way_keys(p, js_get(v, "keys"), is);
		p->track_start = bool_of(v, "start", true, F, NAN, is);
	}
	p->particle_spread = (float)num_of(j, "particle_spread", p->particle_spread, F, NAN, is);
	v = js_get(j, "models");
	if (v) read_models(p, v, is);
	v = js_get(j, "objects");
	if (v) read_objects(p, v, is);
	v = js_get(j, "effects");
	if (v) read_effects(p, v, is);
	v = js_get(j, "particles");
	if (v) read_particles(p, v, is);
	v = js_get(j, "table_b");
	if (v && v->kind == JS_ARR) {
		p->table_b = (char**)calloc(v->n ? v->n : 1, sizeof *p->table_b);
		for (i = 0; p->table_b && i < v->n; i++) p->table_b[p->ntable_b++] = dup_s(v->items[i].kind == JS_STR ? v->items[i].str : "");
	}
	v = js_get(j, "scene");
	if (v) read_scene(p, v, is);
}

/* ---- the whole project ------------------------------------------------------------------------- */

static void defaults(Project* p)
{
	p->course.speed = 7.0f;          /* units per beat: the games' most common (6 and 7) */
	p->course.extend = true;
	p->track_start = true;
	p->way_beats = 8.0f;             /* section 0's t1 in 280 of 403 base charts */
	p->way_ahead = 0x00ffffffu;      /* cyan (t2, 371 / 403) */
	p->way_passed = 0xffffffffu;     /* white (t3) */
	p->fog = true;                   /* t4..t6: fog on, density 0.01, black */
	p->fog_density = 0.01f;
	p->fog_color = 0x000000ffu;
	p->particle_spread = 7.0f;       /* t0 */
	p->cam_scale = 1.0f;
	p->end_beat = NAN;
}

bool pj_load(const char* folder, Project* p, PjIssues* is)
{
	return pj_load_diff(folder, -1, p, is);
}

/* "course.json", or "course.hard.json" when difficulty `diff` has one of its own */
static const char* own_file(const Project* p, const char* base, int diff, char* out, size_t n)
{
	char path[1400];
	snprintf(out, n, "%s.json", base);
	if (diff < 0) return out;
	snprintf(out, n, "%s.%s.json", base, pj_diff_names[diff]);
	if (u_join(path, sizeof path, p->folder, out) && u_is_file(path)) return out;
	snprintf(out, n, "%s.json", base);
	return out;
}

bool pj_load_diff(const char* folder, int diff, Project* p, PjIssues* is)
{
	Js j;
	char rel[64];
	int d;
	size_t l;
	memset(p, 0, sizeof *p);
	defaults(p);
	p->diff_files = diff;
	snprintf(p->folder, sizeof p->folder, "%s", folder ? folder : "");
	l = strlen(p->folder);
	if (l > 13 && eq_ci(p->folder + l - 13, "/project.json")) p->folder[l - 13] = '\0';
	else if (l > 13 && eq_ci(p->folder + l - 13, "\\project.json")) p->folder[l - 13] = '\0';
	if (!u_is_dir(p->folder)) { pj_issue(is, PJ_ERROR, "", NAN, "no such folder: %s", p->folder); return false; }
	if (!read_json(p->folder, "project.json", &j, true, is)) return false;
	read_project(p, &j, is);
	js_free(&j);
	for (d = 0; d < PJ_DIFFS; d++) {
		snprintf(rel, sizeof rel, "charts/%s.json", pj_diff_names[d]);
		char path[1400];
		if (read_json(p->folder, rel, &j, false, is)) { read_chart(p, d, &j, rel, is); js_free(&j); }
		else if (p->charts[d].level && !(u_join(path, sizeof path, p->folder, rel) && u_is_file(path)))
			pj_issue(is, PJ_WARN, "project.json", NAN, "a level for %s but no charts/%s.json", pj_diff_names[d], pj_diff_names[d]);
	}
	own_file(p, "course", diff, s_course_F, sizeof s_course_F);
	own_file(p, "camera", diff, s_camera_F, sizeof s_camera_F);
	own_file(p, "stage", diff, s_stage_F, sizeof s_stage_F);
	if (read_json(p->folder, s_course_F, &j, false, is)) { read_course(p, &j, is); js_free(&j); }
	if (read_json(p->folder, s_camera_F, &j, false, is)) { read_camera(p, &j, is); js_free(&j); }
	if (read_json(p->folder, s_stage_F, &j, false, is)) { read_stage(p, &j, is); js_free(&j); }
	snprintf(s_course_F, sizeof s_course_F, "course.json");
	snprintf(s_camera_F, sizeof s_camera_F, "camera.json");
	snprintf(s_stage_F, sizeof s_stage_F, "stage.json");
	/* which difficulties have files of their own */
	for (d = 0; d < PJ_DIFFS; d++) {
		static const char* const bases[3] = { "course", "camera", "stage" };
		int b;
		for (b = 0; b < 3 && !p->own_stage[d]; b++) {
			char path[1400];
			snprintf(rel, sizeof rel, "%s.%s.json", bases[b], pj_diff_names[d]);
			p->own_stage[d] = u_join(path, sizeof path, p->folder, rel) && u_is_file(path);
		}
	}
	for (d = 0; d < PJ_DIFFS && !p->charts[d].present; d++) {}
	if (d == PJ_DIFFS) pj_issue(is, PJ_ERROR, "", NAN, "no chart: add charts/easy.json, normal.json, hard.json or extra.json");
	return true;
}

void pj_free(Project* p)
{
	int d;
	if (!p) return;
	free(p->title); free(p->artist); free(p->sort); free(p->music); free(p->jacket); free(p->shot_sounds);
	{ u32 d; for (d = 0; d < PJ_DIFFS; d++) free(p->shot[d]); }
	free(p->tempo_beat); free(p->tempo_bpm);
	for (d = 0; d < PJ_DIFFS; d++) {
		int k;
		free(p->charts[d].notes);
		free(p->charts[d].tempo_ms);
		for (k = 0; k < 4; k++) free(p->charts[d].timing[k]);
	}
	{
		u32 i, c;
		for (i = 0; i < p->nscene; i++) for (c = 0; c < 5; c++) free(p->scene[i].k[c]);
		free(p->scene);
		for (i = 0; i < p->ntable_b; i++) free(p->table_b[i]);
		free(p->table_b);
	}
	free(p->course.seg); free(p->course.pts);
	free(p->cam);
	free(p->shots);
	free(p->back);
	free(p->objs);
	{
		u32 i;
		for (i = 0; i < p->nmodels; i++) free(p->models[i].file);
		free(p->models);
	}
	free(p->fx);
	free(p->way_keys);
	free(p->fog_keys);
	free(p->parts);
	memset(p, 0, sizeof *p);
}
