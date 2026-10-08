/*
 * stage.h -- the 3D stage of a chart, read from the game's own files and
 * evaluated per frame: the transcription of wwp3ds src/render_stage.c's
 * portable half (itself the game's pass 0x6e530; docs/stage.md,
 * chart-sections.md, tumo.md of wwp3ds), without the 3DS machinery.
 *
 *   the chart   section 0 (p2 end fade, t4..t6 fog fallback), section 1 (+ the
 *               extension blocks 0 tint and 3 fog), section 8 (+ block 1: the
 *               background colours), section 9 (the scene objects: static TRS
 *               and colour, five key channels; block 2: the parent links)
 *   the models  model/<name>.tumo for each name of section 9's table A
 *
 * The _clip culling bitmap is not used: it was cut for the 9:16 frame, and
 * the PC's wider views would lose objects to it (a pure optimisation).
 * Neither is the bounds test (the GPU clips).
 */
#ifndef UGCC_STAGE_H
#define UGCC_STAGE_H

#include "porttypes.h"
#include "chart.h"

#define STAGE_NO_MODEL 0xffffffffu

typedef struct { s32 time_ms; u8 loop, interp, vis, pad; } StKey;              /* ch0 (and every key's head) */
typedef struct { StKey h; float v[3]; } StKeyVec3;                             /* ch1 T, ch2 S, ch3 R */
typedef struct { StKey h; float v[4]; } StKeyRgba;                             /* ch4 colour */

typedef struct {
	u32   model;               /* STAGE_NO_MODEL = a group node */
	s32   parent;              /* -1 none */
	u8    b0, b1, b2;          /* wireframe, hue cycle, exempt from the end fade */
	float f[16];               /* T 0..2, S 3..5, R 6..8 (degrees), RGBA 9..12, 13..15 unknown */
	u32   key_off[5], key_count[5];
} StObject;

typedef struct {
	s32   time_ms;
	float beats;
	u32   tint_rgba;
	u8    tint_lerp, fog_on, fog_lerp_c, fog_lerp_d;
	u32   fog_rgba;
	float fog_density;
} StS1;

typedef struct {
	s32 time_ms;
	u32 c[9];                  /* c0..c3 the corners, c4..c8 (block 1) the 3 x 3 grid's rest */
	u8  lerp, pulse;
	u8  grid;                  /* block 1's flag: draw the 3 x 3 grid (0x641db0) */
} StS8;

/* section 5, the spawner track (chart-sections.md 6): from time_ms on, every `every`
 * beats spawn effect `res` in `mode`, colour rgba, drifting by drift per beat, living
 * `life` beats; arc = the file's d x 1.8 (mode 3's arc, degrees) */
typedef struct {
	s32   time_ms;
	u32   a, mode, res, rgba;
	float drift[3], every, life;
	s32   arc;
} StS5;

/* section 6, the screen effects (chart-sections.md 7): from time_ms on, effect `kind`
 * (0 = none, 1..7 the drawers) in rgba */
typedef struct {
	s32 time_ms;
	u32 kind, rgba;
} StS6;

typedef struct {
	float* v;                  /* xyz x vcount */
	u32    vcount;
	u32*   tri;                /* 3 per triangle */
	u32    ntri_idx;
	u32*   line;               /* 2 per segment: the line layers */
	u32    nline_idx;
	u32*   edge;               /* 2 per edge: the wireframe edge list */
	u32    nedge_idx;
	float  bmin[3], bmax[3];
	bool   ok;
} StModel;

typedef struct {
	u32        version;
	float      p[3];
	float      t0, t1, t5;
	u32        t2, t3, t6;
	u8         t4;
	StS1*      s1;   u32 n1;
	StS8*      s8;   u32 n8;
	StS5*      s5;   u32 n5;
	StS6*      s6;   u32 n6;
	StObject*  obj;  u32 nobj;
	char**     names; u32 nnames;      /* section 9 name table A = the models */
	StModel*   models;
	StKey*     kb;   u32 nkb;
	StKeyVec3* kv;   u32 nkv;
	StKeyRgba* kc;   u32 nkc;
	/* the evaluation cache (per object): static own matrices, this frame's
	 * matrices and colours, the key-search hints */
	float*     own_m;  u8* own_static; s32* own_t;
	float*     own_c;  s32* own_ct;
	s32*       hint;
} StageScene;

typedef struct {
	u32   index, model;
	float m[16];               /* row-major, column vectors: world = m . v */
	float rgba[4];
	bool  wire;
} StageItem;

/* Read the stage of the chart file at `chart_path` (.dat / .dat.gz; the same
 * file src_chart.c reads) and its models through `find(rel, out, n, ctx)`.
 * NULL on success, else a reason. */
typedef bool (*StageFind)(const char* rel, char* out, size_t n, void* ctx);
const char* stage_load(const char* chart_path, StageFind find, void* ctx, StageScene* sc);
void        stage_free(StageScene* sc);

/* One model file read on its own (the stage editor's library); free with stage_model_free. */
bool stage_model_read(const char* path, StModel* m);
void stage_model_free(StModel* m);

/* The objects to draw at t, in section-9 order; pulse = the beat pulse. */
u32  stage_eval(StageScene* sc, s32 t_ms, float pulse, StageItem* out, u32 max);

/* The background's colours (RGBA 0..1) at t: the four corners TL TR BL BR, then
 * (when *grid: the 3 x 3 grid) the centre, top, bottom, left and right middles;
 * false when the chart has none. */
bool stage_bg(const StageScene* sc, s32 t_ms, float pulse, float c[9][4], bool* grid);

/* The fog at t. */
void stage_fog(const StageScene* sc, s32 t_ms, bool* on, float* density, float rgba[4]);

/* The way's lookahead in beats at t (section 1, else t1). */
float stage_way_beats(const StageScene* sc, s32 t_ms);

/* The screen effect at t (section 6): its kind (0 = none) and colour, the alpha faded in
 * over the beat after the event and out over the beat before the next; beat_ms = the
 * length of a beat at t.  False when none shows. */
bool stage_fx(const StageScene* sc, s32 t_ms, float beat_ms, u32* kind, float rgba[4]);

#endif /* UGCC_STAGE_H */
