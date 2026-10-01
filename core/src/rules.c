/*
 * rules.c -- implements rules.h (UGCC).
 */
#include <math.h>
#include <stdlib.h>
#include <string.h>

#include "config.h"
#include "rules.h"

void rules_defaults(GameRules* r)
{
	int d;
	memset(r, 0, sizeof *r);
	r->judg_time_offset_ms = CFG_JUDG_TIME_OFFSET_MS;
	r->game_time_offset_ms = CFG_GAME_TIME_OFFSET_MS;
	r->great_min_time_ms = CFG_GREAT_MIN_TIME_MS;
	r->scratch_enable_time_ms = CFG_SCRATCH_ENABLE_TIME_MS;
	r->beat_enable_time_ms = CFG_BEAT_ENABLE_TIME_MS;
	r->lever_chattering_time_ms = CFG_LEVER_CHATTERING_TIME_MS;
	r->hold_safe_frame = CFG_HOLD_SAFE_FRAME;
	r->slide_hold_safe_frame = CFG_SLIDE_HOLD_SAFE_FRAME;
	r->mark_miss_time_beats = CFG_MARK_MISS_TIME_BEATS;
	r->longshot_rate = CFG_LONGSHOT_JUDGETIME_OFFSET_RATE;
	for (d = 0; d < 4; d++) {
		r->miss[d] = CFG_MISS_TIMING_OVERRIDE_MS;
		r->unmute[d] = CFG_UNMUTE_TIMING_OVERRIDE_MS;
		r->limit[d] = CFG_LIMIT_TIMING_OVERRIDE_MS;
		r->mute[d] = CFG_MUTE_TIMING_OVERRIDE_MS;
	}
	r->slide_offset_ms = CFG_SLIDE_OFFSET_TIMING_MS;
	r->normal_rate[0] = CFG_NORMAL_MARK_HIT_RATE_MISS;
	r->normal_rate[1] = CFG_NORMAL_MARK_HIT_RATE_GOOD;
	r->normal_rate[2] = CFG_NORMAL_MARK_HIT_RATE_COOL;
	r->normal_rate[3] = CFG_NORMAL_MARK_HIT_RATE_GREAT;
	r->long_rate[0] = CFG_LONG_MARK_HIT_RATE_MISS;
	r->long_rate[1] = CFG_LONG_MARK_HIT_RATE_GOOD;
	r->long_rate[2] = CFG_LONG_MARK_HIT_RATE_COOL;
	r->long_rate[3] = CFG_LONG_MARK_HIT_RATE_GREAT;
}

/* up to `max` numbers of "v" or "(a, b, c, d)"; the count read */
static int numbers(const char* s, float* out, int max)
{
	int k = 0;
	char* end;
	while (*s && k < max) {
		while (*s == ' ' || *s == '\t' || *s == '(' || *s == ',') s++;
		if (!*s || *s == ')' || *s == '/' || *s == ';') break;
		out[k] = strtof(s, &end);
		if (end == s) break;
		k++;
		s = end;
	}
	return k;
}

static void set4i(s32* dst, const float* v, int n) { int d; for (d = 0; d < 4; d++) dst[d] = (s32)lroundf(v[n == 1 ? 0 : (d < n ? d : n - 1)]); }
static void set4f(float* dst, const float* v, int n) { int d; for (d = 0; d < 4; d++) dst[d] = v[n == 1 ? 0 : (d < n ? d : n - 1)]; }

/* the key `name` names: base (arcade) or base + "Key" (Wai Wai Party's button mode) */
static bool is_key(const char* name, const char* base, bool wwp)
{
	size_t l = strlen(base);
	if (strncmp(name, base, l) != 0) return false;
	return wwp ? strcmp(name + l, "Key") == 0 : name[l] == '\0';
}

void rules_parse(GameRules* r, const u8* text, size_t n, bool wwp)
{
	size_t i = 0;
	bool block = false;
	int d;
	r->song_beats = !wwp;
	if (!wwp)   /* the arcade: no override key = the chart's own lists */
		for (d = 0; d < 4; d++) r->miss[d] = r->unmute[d] = r->limit[d] = r->mute[d] = 0, r->slide_offset_ms = 0;
	while (i < n) {
		char line[512], name[64];
		size_t l = 0, j, k;
		float v[4];
		int cnt;
		while (i < n && text[i] != '\n') { if (l + 1 < sizeof line) line[l++] = (char)text[i]; i++; }
		i++;
		line[l] = '\0';
		/* block comments (slash-star .. star-slash) may span lines */
		if (block) { if (strstr(line, "*/")) block = false; continue; }
		for (j = 0; line[j] == ' ' || line[j] == '\t'; j++) {}
		if (line[j] == '/' && line[j + 1] == '*') { if (!strstr(line + j + 2, "*/")) block = true; continue; }
		if (line[j] == '/' || line[j] == ';' || line[j] == '#' || !line[j]) continue;
		for (k = 0; (line[j] >= 'A' && line[j] <= 'Z') || (line[j] >= 'a' && line[j] <= 'z') || (line[j] >= '0' && line[j] <= '9') || line[j] == '_'; j++)
			if (k + 1 < sizeof name) name[k++] = line[j];
		name[k] = '\0';
		while (line[j] == ' ' || line[j] == '\t') j++;
		if (line[j] != '=' || !k) continue;
		cnt = numbers(line + j + 1, v, 4);
		if (cnt <= 0) continue;
		if (!strcmp(name, "JudgTimeOffset")) r->judg_time_offset_ms = (s32)v[0];
		else if (!strcmp(name, "GameTimeOffset")) r->game_time_offset_ms = (s32)v[0];
		else if (!strcmp(name, "GreatMinTime")) r->great_min_time_ms = (s32)v[0];
		else if (!strcmp(name, "ScratchEnableTime")) r->scratch_enable_time_ms = (s32)v[0];
		else if (!strcmp(name, "BeatEnableTime")) r->beat_enable_time_ms = (s32)v[0];
		else if (!strcmp(name, "LeverChatteringTime")) r->lever_chattering_time_ms = (s32)v[0];
		else if (!strcmp(name, "HoldSafeFrame")) r->hold_safe_frame = (s32)v[0];
		else if (!strcmp(name, "SlideHoldSafeFrame")) r->slide_hold_safe_frame = (s32)v[0];
		else if (!strcmp(name, "MarkMissTime")) r->mark_miss_time_beats = v[0];
		else if (!strcmp(name, "LongshotJudgetimeOffsetRate")) r->longshot_rate = v[0];
		else if (is_key(name, "MissTimingOverride", wwp)) set4i(r->miss, v, cnt);
		else if (is_key(name, "UnmuteTimingOverride", wwp)) set4i(r->unmute, v, cnt);
		else if (is_key(name, "LimitTimingOverride", wwp)) set4i(r->limit, v, cnt);
		else if (is_key(name, "MuteTimingOverride", wwp)) set4i(r->mute, v, cnt);
		else if (is_key(name, "SlideOffsetTimingOverride", wwp)) r->slide_offset_ms = (s32)v[0];
		else if (is_key(name, "NormalMarkHitRate", wwp) && cnt == 4) set4f(r->normal_rate, v, cnt);
		else if (is_key(name, "LongMarkHitRate", wwp) && cnt == 4) set4f(r->long_rate, v, cnt);
	}
	r->loaded = true;
}

s32 rules_list_ms(const TimingList* l, s32 t, s32 fallback, float beat_ms)
{
	const TimingEntry* e;
	u32 i;
	if (!l || l->n == 0) return fallback;
	e = &l->e[0];
	for (i = 1; i < l->n; i++) if ((s32)l->e[i].time_ms <= t) e = &l->e[i];
	if (e->kind == 3) return fallback;
	if (e->kind == 1) return (s32)lroundf(e->value);
	return (s32)lroundf(e->value * beat_ms);
}
