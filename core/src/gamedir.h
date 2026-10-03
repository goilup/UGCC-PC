/*
 * gamedir.h -- a game's own data folder, read as it ships: which game it is,
 * its song list, and where each song's charts, music and jacket are.
 *
 *   GROOVE COASTER arcade (GC1EX)   <root>/boot/stage_param.dat (the arcade layout),
 *                                   stage/<chart>.dat, stage/sound/<bgm>_BGM.wav,
 *                                   stage/2d/<short>_menu.dds
 *   Wai Wai Party (Switch romfs)    <root>/boot/stage_param.dat (the WWP layout),
 *                                   stage/data_gz/<chart>_<n>.dat.gz (n = 1 Standard,
 *                                   2 Active), stage/sound/<bgm>_bgm.wav.opus,
 *                                   stage/2d/(eng/)<asset>_menu.bntx
 *
 * The folder given may be a data root itself, the folder above one (the
 * arcade's install folder holding data/, a dump holding romfs/), or a folder
 * holding several: a Wai Wai Party dump is the base game, its update and the
 * DLC packs, each a romfs of its own -- they are found (up to four levels
 * down) and read as one game: the newest song list wins per song, and each
 * song's files are looked up in its own romfs first.
 */
#ifndef UGCC_GAMEDIR_H
#define UGCC_GAMEDIR_H

#include "porttypes.h"
#include "rules.h"

enum { GD_NONE = 0, GD_ARCADE = 1, GD_WWP = 2, GD_UGCC = 3 };    /* GD_UGCC: no game's data (gamedir_open_none) */

/* chart slots: style * 4 + difficulty (EASY NORMAL HARD EXTRA / MASTER);
 * style 0 Standard (the arcade has only this), 1 Active (Wai Wai Party) */
#define GD_SLOTS 8

enum {
	GD_TEXT_TITLE = 0, GD_TEXT_ARTIST, GD_TEXT_SORT, GD_TEXT_SHORT, GD_TEXT_BPM, GD_TEXT_DURATION,
	GD_TEXT_MUSIC_PATH, GD_TEXT_JACKET_PATH,
	GD_TEXT_CHART_PATH = 8,     /* + slot */
	GD_TEXT_CHART_STEM = 16,    /* + slot */
	GD_TEXT_HIT_TRACK = 24,     /* + slot: the arcade's hit-sound track (<bgm>[suffix]_SHOT.wav), "" in Wai Wai Party */
	GD_TEXT_START_PATH = 32,    /* the title card shown as a play starts (<short>_start.dds, <asset>_start.bntx) */
	GD_TEXT_CUSTOM_DIR = 33,    /* a custom song's folder (gamedir_add_custom), "" for the game's own */
	GD_TEXT_COUNT = 34
};

#define GD_GENRE_CUSTOM 99          /* a custom song's genre unless its song.ini names one */

typedef struct {
	u32   id;
	u32   genre;
	u32   level[GD_SLOTS];      /* 0 = none */
	bool  has_chart[GD_SLOTS];  /* level > 0 and the file is there */
	u32   preview_start_ms, preview_end_ms;
	bool  has_jacket;
	float cam_dist_scale;       /* the song's camera distance multiplier (1 in the arcade) */
	u32   se_set;               /* Wai Wai Party's judgement sound set 1..8 (game drum perc synth japan china invader darius), 0 in the arcade */
	u32   fx_skin;              /* the song's effect skin: a boot/skin.dat id (0 none) */
	char* text[GD_TEXT_COUNT];  /* UTF-8, never NULL ("" when none) */
} GdSong;

#define GD_MAX_ROOTS 256
#define GD_MAX_SKINS 64

typedef struct {
	int     kind;
	char    root[1024];         /* the folder given (or the data root found in it) */
	char*   roots[GD_MAX_ROOTS];/* the data roots, in lookup priority */
	u32     root_count;
	GdSong* songs;              /* by id */
	u32     count;
	u32     skipped;            /* list entries without music or any chart on disk */
	char**  notes;              /* what reading left out or found odd, a line each: which entry, which file is missing */
	u32     note_count;
	u32     skin_count;         /* boot/skin.dat: the effect skins by id */
	GameRules rules;          /* UGCC: the game's own judge rules (its system.cfg; rules.h) */
	char*   skin_name[GD_MAX_SKINS];   /* NULL for an id the file does not have */
	char*   skin_sheet[GD_MAX_SKINS];  /* skin/<dir>/img.dat's path, "" when it is not there */
	char*   skin_key[GD_MAX_SKINS];    /* its key (basic ...: its icon's name in 2d_boost/skin) */
} GameDir;

/* Detect and read.  NULL on success, else a reason; `g` is then empty. */
const char* gamedir_open(const char* folder, GameDir* g);
/* No game's data: no roots, no songs (gamedir_add_custom adds UGCC's), the
 * default rules (rules_defaults). */
void        gamedir_open_none(GameDir* g);
void        gamedir_close(GameDir* g);

/* UGCC-PC's custom songs (stagebuild.h builds them): each folder under
 * `folder` with a song.ini joins the list after the game's own songs --
 *
 *   [Song]
 *   Title = ...   Artist = ...   Sort = ...   Genre = 99   Bpm = 128   Duration = 0:47
 *   Music = music.wav            (anything media.h plays)
 *   Jacket = jacket.png          (optional)
 *   PreviewStart = 15000         PreviewEnd = 30000  (ms)
 *   CameraScale = 1.000   SeSet = 1   FxSkin = 0
 *   Easy = 2   Normal = 5   Hard = 7   Extra = 11   (levels; the charts are easy.dat ...)
 *   ShotHard = hard_shot.wav     (optional: a chart's hit track, the arcade's SHOT.wav;
 *                                 ShotEasy .. ShotExtra, or Shot for every chart)
 *
 * -- and plays under the game's rules.  A folder without its music or any
 * chart counts as skipped.  Returns how many were added. */
u32 gamedir_add_custom(GameDir* g, const char* folder);

/* `rel` (a path under a data root, "/" separators) in the first root that has
 * it, in lookup priority; into out (n bytes).  False if none has it. */
bool gamedir_find(const GameDir* g, const char* rel, char* out, size_t n);

#endif /* UGCC_GAMEDIR_H */
