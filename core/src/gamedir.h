/*
 * gamedir.h -- a game's own data folder, read as it ships: which game it is,
 * its song list, and where each song's charts, music and jacket are.
 *
 *   GROOVE COASTER arcade (GC1EX)   <root>/boot/stage_param.dat (the arcade layout),
 *                                   stage/<chart>.dat, stage/sound/<bgm>_BGM.wav,
 *                                   stage/2d/<short>_menu.dds
 *   Wai Wai Party (Switch romfs)    <root>/boot/stage_param.dat (the WWP layout),
 *                                   stage/data_gz/<chart>_<n>.dat.gz,
 *                                   stage/sound/<bgm>_bgm.wav.opus, stage/2d/<s2>_menu.bntx
 *
 * The folder given may be the root itself or the folder above it (the
 * arcade's install folder holding data/, a dump holding romfs/).
 */
#ifndef UGCC_GAMEDIR_H
#define UGCC_GAMEDIR_H

#include "porttypes.h"

enum { GD_NONE = 0, GD_ARCADE = 1, GD_WWP = 2 };

enum {
	GD_TEXT_TITLE = 0, GD_TEXT_ARTIST, GD_TEXT_SORT, GD_TEXT_SHORT, GD_TEXT_BPM, GD_TEXT_DURATION,
	GD_TEXT_MUSIC_PATH, GD_TEXT_JACKET_PATH,
	GD_TEXT_CHART_PATH = 8,     /* + difficulty 0..3 */
	GD_TEXT_CHART_STEM = 12,    /* + difficulty 0..3 */
	GD_TEXT_COUNT = 16
};

typedef struct {
	u32   id;
	u32   genre;
	u32   level[4];            /* EASY NORMAL HARD EXTRA/MASTER; 0 = none */
	bool  has_chart[4];        /* level > 0 and the file is there */
	u32   preview_start_ms, preview_end_ms;
	bool  has_jacket;
	float cam_dist_scale;      /* the song's camera distance multiplier (1 in the arcade) */
	char* text[GD_TEXT_COUNT]; /* UTF-8, never NULL ("" when none) */
} GdSong;

typedef struct {
	int     kind;
	char    root[1024];
	GdSong* songs;
	u32     count;
	u32     skipped;           /* list entries without music or any chart on disk */
} GameDir;

/* Detect and read.  NULL on success, else a reason; `g` is then empty. */
const char* gamedir_open(const char* folder, GameDir* g);
void        gamedir_close(GameDir* g);

#endif /* UGCC_GAMEDIR_H */
