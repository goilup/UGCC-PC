/*
 * rules.h -- a game's own judgement rules, read from its system.cfg, and a
 * chart's own timing lists (UGCC).
 *
 * The games ship their judge settings in a system.cfg (Shift-JIS text,
 * "Key = value" or "Key = (a, b, c, d)" lines, // and slash-star comments):
 * the arcade's data/system.cfg and Wai Wai Party's romfs config/system.cfg.
 * The core's config.h has Wai Wai Party's button-mode values baked in
 * (wwp3ds game-rules.md 1.1); the arcade's differ:
 *
 *                             Wai Wai Party   GC1EX          GC4MAX
 *   JudgTimeOffset            0               -32            -32
 *   GameTimeOffset            -20             12             12
 *   GreatMinTime              34              0              32
 *   ScratchEnableTime         300             250            250
 *   BeatEnableTime            250             200            200
 *   Unmute/LimitTimingOverride  120 x4 (Key)  (none: 0)      202 168 134 134
 *   SlideOffsetTimingOverride 34 (Key)        (none: 0)      34
 *
 * An override of 0 means "the chart's own list" (game-rules.md 3.2): the
 * main lane's four timing lists (Miss, Unmute, Limit, Mute) in the chart's
 * section 0 after the BPM map (the _ext sidecar's are the partner lane's),
 * {time, kind, value} entries, kind 1 = ms, kind 3 = the gap to the next
 * note, any other kind = beats.  Wai Wai Party counts those beats (and
 * MarkMissTime's 0.45) at a fixed 170 BPM (its button mode, game-rules.md
 * 3.2); the arcade's program has no such constant (no 170.0 in GC4MAX's
 * game.exe, only 60000.0), so on the arcade they are the song's own beats --
 * Play merrily (GC1EX, 132 BPM): 0.45 beat = 205 ms on SIMPLE, 0.3 = 136 ms
 * on HARD and EXTRA, as GC4MAX's fixed 202 / 134.  A SLIDE offset of 0 is
 * 0.2 beat.
 */
#ifndef UGCC_RULES_H
#define UGCC_RULES_H

#include <stdbool.h>
#include <stddef.h>
#include "porttypes.h"

#define RULES_LIST_MAX 32

typedef struct { u32 time_ms; u32 kind; float value; } TimingEntry;
typedef struct { u32 n; TimingEntry e[RULES_LIST_MAX]; } TimingList;

enum { TL_MISS = 0, TL_UNMUTE, TL_LIMIT, TL_MUTE, TL_COUNT };

typedef struct GameRules {
	bool  loaded;                        /* the game's system.cfg was read */
	s32   judg_time_offset_ms;           /* JudgTimeOffset: judge time = game time + this (+ = the judge later) */
	s32   game_time_offset_ms;           /* GameTimeOffset: game time = the sound's time + this */
	s32   great_min_time_ms;
	s32   scratch_enable_time_ms;
	s32   beat_enable_time_ms;
	s32   lever_chattering_time_ms;
	s32   hold_safe_frame, slide_hold_safe_frame;
	float mark_miss_time_beats;
	float longshot_rate;
	s32   miss[4], unmute[4], limit[4], mute[4];   /* per difficulty, ms one side; 0 = the chart's list */
	s32   slide_offset_ms;               /* 0 = 0.2 beat */
	float normal_rate[4], long_rate[4];  /* MISS GOOD COOL GREAT */
	bool  song_beats;                    /* beats are the song's (the arcade), else at 170 BPM (Wai Wai Party) */
} GameRules;

/* Wai Wai Party's button-mode rules (config.h's CFG_* values). */
void rules_defaults(GameRules* r);

/* Read a system.cfg over `r`: the keys present replace the values (Wai Wai
 * Party's *Key variants when `wwp`); on the arcade (`!wwp`) an override key
 * that is absent is 0 -- the chart's own list.  Sets r->loaded. */
void rules_parse(GameRules* r, const u8* text, size_t n, bool wwp);

/* A list's value at time t in ms (the last entry at or before t, else the
 * first), a beat being `beat_ms`; `fallback` when the list is NULL or empty
 * or the entry is a "gap" kind (3). */
s32 rules_list_ms(const TimingList* l, s32 t, s32 fallback, float beat_ms);

/* Apply `r` to the core's config for a play at `difficulty` (0..3): the
 * rule fields set from r, the difficulty's row in every slot (the judge
 * reads one row). */
void config_apply_rules(const GameRules* r, int difficulty);

#endif /* UGCC_RULES_H */
