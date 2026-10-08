/*
 * export.h -- a stage project put into a real game's own folders, in place
 * of one of its songs (docs/chart-editor.md 6 and 11.6, step E5).  Nothing of
 * the game's is copied: every file written is made from the project.
 *
 *   Wai Wai Party (Switch)   <out>/atmosphere/contents/0100EB500D92E000/romfs/
 *                              stage/data_gz/<chart>_<1|2>.dat.gz, _ext, _clip   (gzipped)
 *                              stage/sound/<bgm>_bgm.wav.opus                   (Nintendo Opus)
 *                              <the jacket's folder>/<asset>_menu.bntx          (BC7, optional)
 *                              model/<u<tag>_name>.tumo                          (the stage's own models)
 *                            -- the LayeredFS folder of Atmosphere, copied to the SD card
 *   the arcade (GC1EX, GC4MAX)  <out>/data/
 *                              stage/<chart>.dat, _ext, _clip                   (the game's chart version)
 *                              stage/sound/<bgm>_BGM.wav                        (PCM16 44.1 kHz stereo)
 *                              stage/sound/<bgm>[suffix]_SHOT.wav               (the hit track: the caller
 *                                                                                renders it, EX_HIT_TRACK)
 *                              stage/2d/<short>_menu.dds                        (the jacket atlas, optional)
 *                            -- copied over the cabinet's data folder
 *
 * The names are the replaced song's own (its list entry, gamedir.h): its list
 * entry is not changed, so the song select still shows its title, artist,
 * levels and preview times (and Wai Wai Party its camera distance multiplier).
 * Every chart slot the song has gets a chart: the project's of that difficulty,
 * else the nearest it has (a warning).  Every chart written is read back by
 * UGCC's own loader.
 *
 * The _clip written is an empty bitmap (no objects), which the game refuses
 * (its object count is not the chart's) and then tests every object's bounds
 * itself -- the way it plays every song whose camera distance is over 1 (102
 * of Wai Wai Party's 144 base songs; wwp3ds stage.md 3.4, render-stage.md).
 * A bitmap of our own would only save that test, and one frame wrong would
 * hide an object; and one left out would let the replaced song's own bitmap
 * cull the new scene.
 */
#ifndef UGCC_EXPORT_H
#define UGCC_EXPORT_H

#include "datfile.h"
#include "gamedir.h"
#include "project.h"

#define EX_WWP_PROGRAM "0100EB500D92E000"

enum { EX_CHART = 0, EX_SIDECAR, EX_CLIP, EX_MUSIC, EX_JACKET, EX_HIT_TRACK, EX_MODEL };

typedef struct {
	char rel[400];            /* under ExResult.root, "/" separators */
	u8   kind;                /* EX_CHART ... */
	s8   diff;                /* the project's difficulty it is made from (-1: none) */
	s8   slot;                /* the game's chart slot (-1: none) */
	bool written;             /* false: the caller makes it (EX_HIT_TRACK) */
} ExFile;

typedef struct {
	char    root[1100];       /* the folder the files are under (inside out_dir) */
	ExFile* v;
	u32     n, cap;
	u32     clip_frames;      /* (for the report) */
} ExResult;

typedef struct {
	u32         song_id;      /* the game's song to replace */
	const char* out_dir;
	bool        check_only;   /* everything checked, nothing written */
	const u8*   jacket_rgba;  /* the jacket (top row first; NULL: the game's stays) */
	u32         jacket_w, jacket_h;
	const GameDir* models_from;   /* non-NULL: a model the target game has not got is copied in from this one (the author
	                               * accepted that it is that game's file) */
} ExOptions;

/* Export `p` over the song `o->song_id` of the game `g` (Wai Wai Party or an
 * arcade version, by g->kind).  False on any error (the reasons are in `is`);
 * the files written so far stay.  Free r with ex_result_free either way. */
bool ex_export(const Project* p, const GameDir* g, const ExOptions* o, ExResult* r, PjIssues* is);
void ex_result_free(ExResult* r);

/* Whether a song of g's can be replaced (Wai Wai Party: its files are in the
 * game's own romfs, not a DLC pack's), and why not. */
bool ex_song_replaceable(const GameDir* g, const GdSong* s, char* why, size_t why_n);

/* The newest chart version among the game's charts (the 52-byte header's; 0
 * when it has only the 44-byte legacy header): the arcade export's. */
u32 ex_game_chart_version(const GameDir* g);

#endif /* UGCC_EXPORT_H */
