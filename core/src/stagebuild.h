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
 *                  model/<name>.tumo   the author's own models the scene uses
 */
#ifndef UGCC_STAGEBUILD_H
#define UGCC_STAGEBUILD_H

#include "datfile.h"
#include "gamedir.h"
#include "project.h"
#include "render_project.h"
#include "tumo.h"

/* One difficulty: the chart and its sidecar.  `music_ms` is the music's
 * length (0 when unknown): the stage ends there unless the project says
 * otherwise.  `from_beat` (NAN: none) leaves out the notes before it -- a
 * playtest from the middle of the song.  False when errors keep it from
 * being built (the reasons are in `is`); free *c and *s with
 * dat_chart_free / dat_sidecar_free either way. */
bool sb_build_chart(const Project* p, int diff, u32 music_ms, double from_beat, DatChart* c, DatSidecar* s, PjIssues* is);

/* What the build gives a note of `type` when the project says nothing of its look: the sprite and
 * hit effect ids (section 3 s[]) and the colour -- the shipped charts' commonest for the type, an
 * AD-LIB's, a fly-in HIT's star.  (An import writes a note's own only where they differ.) */
void sb_note_look(u8 type, bool adlib, bool flyin, s16 s[9], u32* color);

typedef struct {
	bool   check_only;    /* build and check, write nothing */
	bool   link_media;    /* song.ini names the project's music and jacket where they are (no copies): the editor's builds */
	int    only_diff;     /* -1: every chart; else only this difficulty */
	double from_beat;     /* sb_build_chart's (NAN: every note) */
	const GameDir* models_from;   /* non-NULL: the game's models the stage uses are copied from it into <song>/model/ (the
	                               * author accepted that they are the game's files) */
} SbOptions;

/* The whole song as a UGCC-PC custom song folder, <songs_dir>/<name>/ (name:
 * the project folder's, without .ugcproj); the folder made goes to out.
 * Every chart written is read back through UGCC's own loader.  False on any
 * error (nothing is half-written: the files are replaced one by one, each
 * whole).  `opt` NULL: every chart, copies of the media. */
bool sb_write_song(const Project* p, const char* songs_dir, const SbOptions* opt, char* out, size_t out_n, PjIssues* is);

/* ---- the author's own models (stage.json "models") ------------------------------------
 *
 * Each one an object uses is made into the games' .tumo (tumo.h) and written as
 * <song>/model/<its game name>.tumo, where UGCC looks before the game's folders. */

typedef struct SbModel {
	u8*       bytes;           /* the .tumo */
	size_t    n;
	TumoStats st;
	float     mn[3], mx[3];    /* its bounds */
	bool      had_textures, had_colors, had_points;
	u32       dropped;         /* faces that collapsed */
	/* a picture (PjModel.picture, picture.c): its colours, each a model of its own (bytes above unused), written as
	 * <game name>_<1..n> and drawn in layer_rgba by an object each */
	u32       nlayers;
	struct SbModel* layer;
	u32       layer_rgba[32];
	u32       pic_w, pic_h, pic_triangles;
	bool      pic_fits;
} SbModel;

/* A model file (mesh.h reads it) made into the games' .tumo: scaled, turned Y-up,
 * mirrored.  False with the reason in `why`. */
bool sb_model_from_file(const char* path, float scale, bool z_up, bool mirror, SbModel* out, char* why, size_t why_n);
void sb_model_free(SbModel* m);
/* A picture (a .png: PjModel.picture) made into a model per colour (picture.c), its longer side 10 units x its scale:
 * out->layer[0..nlayers), out->layer_rgba.  False with the reason in `why`. */
bool sb_picture_from_file(const char* path, const PjModel* pm, SbModel* out, char* why, size_t why_n);
/* What the games make of it: their limits as pj_game_limit rules, what is left out as notes. */
void sb_model_check(const SbModel* m, const char* name, bool ugcc_only, PjIssues* is);
/* Every model of the project's own an object uses, made and checked: out[i] for p->models[i]
 * (p->nmodels of them; the unused ones empty; free each with sb_model_free); the games' budget
 * for new model bytes per song (1 MB, 2 MB at most).  False on an error. */
bool sb_build_models(const Project* p, SbModel* out, PjIssues* is);

/* ---- fake notes (a chart note's "fake": true) ---------------------------------------------
 *
 * Not judged: drawn as stage objects that look like the note, with UGCC's own models of the
 * marks (a ring, a slide's diamond and arrow, a CRITICAL's gear, the approach ring), written
 * beside the song's charts like the author's own. */

#define SB_FAKE_MODELS 4
extern const char* const sb_fake_names[SB_FAKE_MODELS];
bool sb_fake_models(SbModel out[SB_FAKE_MODELS]);
/* whether any chart of the project has a fake note */
bool sb_uses_fakes(const Project* p);

/* The arrow of a SLIDE at t_ms that the game shows at `theta_deg` on screen
 * (0 up, 90 right, clockwise): the vector of length fA in the camera's image
 * plane at that time, as the note's (fB yaw, fC elevation).  It is solved
 * against render_project_arrow_theta itself, the game's own projection, so
 * the game computes theta back to within `*err_deg` (NULL: not reported).
 * False when the camera there gives no direction (looking along the rail). */
bool sb_solve_arrow(const RenderCamKey* keys, u32 nkeys, const WchRail* rail, u32 nrail, u32 t_ms,
                    float theta_deg, float fA, float* fB, float* fC, float* err_deg);
/* ...and the other way: the screen angle the game shows the vector fA polar(fB, fC) at at t_ms */
float sb_arrow_theta(const RenderCamKey* keys, u32 nkeys, const WchRail* rail, u32 nrail, u32 t_ms, float fA, float fB, float fC);
/* a chart's camera keys and rail in render_project's form (the theta functions take these) */
void sb_render_keys(const DatCamKey* s4, u32 n, RenderCamKey* out);
void sb_wch_rail(const DatRailPt* r, u32 n, WchRail* out);

/* Where the rail point of a note at t_ms is on screen at at_ms, through the
 * camera with the song's distance multiplier: 0 inside the 1:1 view (the
 * central square of the 9:16 frame, the reference crop), 1 outside it but
 * in the frame, 3 outside the 9:16 frame, 2 behind the camera or nearer
 * than its near plane. */
int sb_note_view(const RenderCamKey* keys, u32 nkeys, const WchRail* rail, u32 nrail, u32 t_ms, s32 at_ms, float dist_scale);

#endif /* UGCC_STAGEBUILD_H */
