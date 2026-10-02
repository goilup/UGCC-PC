/*
 * stagebuild.h -- a stage project (project.h) built into the games' own files
 * (docs/chart-editor.md, step E1): beats into milliseconds through the tempo
 * map, the course into the rail, the camera keys into section 4, every field
 * the author never types filled from the shipped charts' own values, every
 * slide's arrow solved from the camera so it points the way the author drew
 * it, and the checks of chart-editor.md 12.
 *
 * What is written is a chart the games' loaders read (datfile.h writes it);
 * sb_write_song puts the song where UGCC-PC lists it beside the game's own:
 *
 *   <Songs>/<name>/song.ini            the song list entry (gamedir.h reads it)
 *                  <diff>.dat          the chart (52-byte header, version 10705, not gzipped)
 *                  <diff>_ext.dat      the sidecar (the DUAL SLIDE partners)
 *                  music.<ext>         the project's music, as it is
 *                  jacket.<ext>        the project's jacket, as it is
 */
#ifndef UGCC_STAGEBUILD_H
#define UGCC_STAGEBUILD_H

#include "datfile.h"
#include "project.h"
#include "render_project.h"

/* One difficulty: the chart and its sidecar.  `music_ms` is the music's
 * length (0 when unknown): the stage ends there unless the project says
 * otherwise.  `from_beat` (NAN: none) leaves out the notes before it -- a
 * playtest from the middle of the song.  False when errors keep it from
 * being built (the reasons are in `is`); free *c and *s with
 * dat_chart_free / dat_sidecar_free either way. */
bool sb_build_chart(const Project* p, int diff, u32 music_ms, double from_beat, DatChart* c, DatSidecar* s, PjIssues* is);

typedef struct {
	bool   check_only;    /* build and check, write nothing */
	bool   link_media;    /* song.ini names the project's music and jacket where they are (no copies): the editor's builds */
	int    only_diff;     /* -1: every chart; else only this difficulty */
	double from_beat;     /* sb_build_chart's (NAN: every note) */
} SbOptions;

/* The whole song as a UGCC-PC custom song folder, <songs_dir>/<name>/ (name:
 * the project folder's, without .ugcproj); the folder made goes to out.
 * Every chart written is read back through UGCC's own loader.  False on any
 * error (nothing is half-written: the files are replaced one by one, each
 * whole).  `opt` NULL: every chart, copies of the media. */
bool sb_write_song(const Project* p, const char* songs_dir, const SbOptions* opt, char* out, size_t out_n, PjIssues* is);

/* The arrow of a SLIDE at t_ms that the game shows at `theta_deg` on screen
 * (0 up, 90 right, clockwise): the vector of length fA in the camera's image
 * plane at that time, as the note's (fB yaw, fC elevation).  It is solved
 * against render_project_arrow_theta itself, the game's own projection, so
 * the game computes theta back to within `*err_deg` (NULL: not reported).
 * False when the camera there gives no direction (looking along the rail). */
bool sb_solve_arrow(const RenderCamKey* keys, u32 nkeys, const WchRail* rail, u32 nrail, u32 t_ms,
                    float theta_deg, float fA, float* fB, float* fC, float* err_deg);

/* Where the rail point of a note at t_ms is on screen at at_ms, through the
 * camera with the song's distance multiplier: 0 inside the 1:1 view (the
 * central square of the 9:16 frame, the reference crop), 1 outside it but
 * in the frame, 3 outside the 9:16 frame, 2 behind the camera or nearer
 * than its near plane. */
int sb_note_view(const RenderCamKey* keys, u32 nkeys, const WchRail* rail, u32 nrail, u32 t_ms, s32 at_ms, float dist_scale);

#endif /* UGCC_STAGEBUILD_H */
