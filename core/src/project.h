/*
 * project.h -- a stage project (docs/stage-project.md): what the author
 * edits, in beats, read from its folder of JSON files.  stagebuild.h turns
 * it into the games' chart files.
 *
 *   <name>.ugcproj/project.json      the song: title, music, tempo, levels ...
 *                  charts/<diff>.json the notes of each difficulty (easy normal hard extra)
 *                  course.json        the rail, as segments (optional: a straight course)
 *                  camera.json        the camera keys (optional: the follow camera)
 *                  stage.json         background, fog, the way's colours, the scenery (optional)
 *                  models/            the author's own models (stage.json names them)
 *
 * Reading never stops at the first problem: every one goes to the issue list
 * (an error, a warning or a note, with the file and the beat), and what can
 * be read is read.
 */
#ifndef UGCC_PROJECT_H
#define UGCC_PROJECT_H

#include "porttypes.h"

/* ---- issues ---------------------------------------------------------------------- */

enum { PJ_NOTE = 0, PJ_WARN = 1, PJ_ERROR = 2 };

typedef struct {
	u8     severity;
	char   file[48];          /* "charts/hard.json", "camera.json" ... ("" for the project as a whole) */
	double beat;              /* NAN when the issue has no time */
	char   text[240];
} PjIssue;

typedef struct {
	PjIssue* v;
	u32      n, cap;
	u32      errors, warnings;
	u32      game_limits;       /* rules only the real games impose that the project breaks (pj_game_limit) */
} PjIssues;

void pj_issue(PjIssues* is, u8 severity, const char* file, double beat, const char* fmt, ...);
/* A rule only the real games impose (their budgets, their 16-bit model indices ...): severity for a
 * project made for them, a note for one made for UGCC only (ugcc_only); an error counts in
 * is->game_limits either way (the stage then plays in UGCC only). */
void pj_game_limit(PjIssues* is, bool ugcc_only, u8 severity, const char* file, double beat, const char* fmt, ...);
void pj_issues_free(PjIssues* is);

/* ---- the model ------------------------------------------------------------------------ */

enum { PJ_EASY = 0, PJ_NORMAL, PJ_HARD, PJ_EXTRA, PJ_DIFFS };
extern const char* const pj_diff_names[PJ_DIFFS];    /* "easy" "normal" "hard" "extra" */

/* note types: the file's type ids */
enum { PJ_HIT = 1, PJ_SLIDE = 2, PJ_HOLD = 3, PJ_SCRATCH = 4, PJ_BEAT = 5, PJ_MULTI = 6,
       PJ_CRITICAL = 9, PJ_SLIDE_HOLD = 10, PJ_DUAL_HOLD = 15 };

typedef struct {
	double beat;
	u8     type;
	bool   adlib;
	float  dir;               /* SLIDE / SLIDE HOLD: the screen direction (0 up, 90 right, clockwise) */
	bool   dual;              /* a DUAL SLIDE: a second arrow at dir2 */
	float  dir2;
	double length;            /* sustained types: beats */
	u32    hits;              /* MULTI: the presses */
	float  spacing;           /* MULTI: beats between them */
	bool   flyin;             /* flies in onto the rail */
	float  fly_dist, fly_yaw, fly_elev;   /* from where (world units, degrees) */
	float  fly_end;           /* it lands this many beats before its time */
	bool   fly_line;          /* the guide line from the arrow head to the rail */
	float  appear;            /* beats on screen before its time (NaN: the way's length; 0: only at its time) */
	bool   has_color;
	u32    color;             /* 0xRRGGBBAA */
	bool   fake;              /* not judged: a stage object that looks like the note (stagebuild.h) */
	/* what a game's chart says of the note beyond the above (kept by an import, docs/stage-project.md) */
	float  fly_from;          /* the fly-in sets off this many beats after the note appears (fE) */
	s8     guide;             /* the guide line from the arrow head to the rail (flag_26): -1 the build's (a MULTI's on), 0 off, 1 on */
	bool   has_look;
	s16    look[9];           /* its sprite and hit effect ids (section 3 s[]): the type's when not given */
	bool   has_fx_color;
	u32    fx_color;          /* the hit effect's tint (color2) */
	u8     flags;             /* the AD-LIB flag as the chart has it (0: 2 for an AD-LIB) */
	/* the bounce (GC4MAX's BOUND notes, game.decrypted.exe 0x5e8f40): a fly-in that bounces in, this many whole hops
	 * (small), from bounce_at (g43, as the game has it: the bounce point is that much of the fly-in's distance out,
	 * above 1 counted down from 2; 1.4 the games' default) */
	u32    bounces;
	float  bounce_at;
	/* the note's own arrow (fA, fB, fC: its length, yaw and elevation), as an import keeps it where the games use more of
	 * it than the build makes: a slide's (its fly-in path and guide line in 3D; used while it still points `dir` on
	 * screen), a guide line's without a fly-in, a MULTI's */
	bool   has_arrow;
	float  arrow[3];
	u8     flag_18;           /* the chart's flag 18, as an import keeps it (the arcade copies it into a judge field nothing reads:
	                           * game.decrypted.exe 0x5d07a0; no effect) */
	bool   has_spin;
	float  spin;              /* a MULTI's turn (g4f; the build's 112.5 when not given) */
	/* a DUAL SLIDE's second arrow's own values, where the game's chart has them differ from the note's (an import's):
	 * PJ_PART_* says which; the arrow used while it still points dir2 */
	u32    part_mask;
	s16    part_s[9];
	u8     part_flag_18, part_flag_25, part_flag_26;
	float  part_arrow[3], part_fD, part_fE, part_fF, part_length, part_g43;
	u32    part_color, part_color2, part_small;
} PjNote;

enum { PJ_PART_ARROW = 1u << 0, PJ_PART_LOOK = 1u << 1, PJ_PART_FLAG18 = 1u << 2, PJ_PART_FLY = 1u << 3, PJ_PART_GUIDE = 1u << 4,
       PJ_PART_APPEAR = 1u << 5, PJ_PART_FLY_FROM = 1u << 6, PJ_PART_FLY_END = 1u << 7, PJ_PART_LENGTH = 1u << 8, PJ_PART_COLOR = 1u << 9,
       PJ_PART_COLOR2 = 1u << 10, PJ_PART_SMALL = 1u << 11, PJ_PART_G43 = 1u << 12 };

/* a chart's own timing lists (section 0: Miss, Unmute, Limit, Mute), kept by an import */
typedef struct { u32 time, kind; float value; } PjTiming;

typedef struct {
	bool      present;
	u32       level;
	PjNote*   notes;
	u32       n;
	bool      has_timing;
	PjTiming* timing[4];
	u32       ntiming[4];
	u32*      tempo_ms;           /* the chart's own BPM records [ms, bpm] pairs (an import's chart whose tempo differs from the song's) */
	u32       ntempo_ms;
	/* the chart's own ends (section 0's p0 the song's, p1 the rail's, p2 the course's: seconds), as an import keeps them
	 * where they are not the project's end; NaN: the build's (the project's end) */
	float     ends[3];
} PjChart;

/* the course: segments from the music's start, or the points as they are */
typedef struct {
	double beats;
	float  turn;              /* degrees to the right as the rider sees it (negative: left) */
	float  climb;             /* degrees up (negative: down) */
	float  speed;             /* units per beat; 0 = the course's */
} PjSegment;

typedef struct { double beat; float x, y, z; } PjPoint;

typedef struct {
	float      speed;         /* units per beat (the games: 5 to 9, mostly 6 or 7) */
	float      start[3];
	float      heading;       /* degrees about +Y; 0 = along +z */
	float      pitch;         /* degrees up */
	PjSegment* seg;
	u32        nseg;
	PjPoint*   pts;           /* when given, the course is these points */
	u32        npts;
	bool       extend;        /* the points held from the music's start and carried on to the end (false: as they are, an import's) */
} PjCourse;

/* a camera key: the game's own record (camera.md), in beats */
typedef struct {
	double beat;
	u8     place;             /* 0 follow, 1 fixed, 2 hold, 3 tripod, 4 free, 5 free eye, 6 free target */
	u8     blend;             /* to the next key: 0 cut, 1 the two poses, 2 the parameters */
	float  dist, yaw, elev;
	float  off[3];
	float  roll;
	bool   ortho;
	float  target[3], eye[3]; /* the free modes */
} PjCamKey;

/* a camera shot (camera.json "shots"): from its beat to the next shot's; the build
 * makes the keys, following the course's heading unless `course` is false */
typedef struct {
	double beat;
	char   kind[16];          /* follow near far high low top behind side_right side_left front spin tripod fixed free */
	u8     place;             /* the kind's placement (0 follow, 1 fixed, 3 tripod, 4 free) */
	double blend;             /* beats of turning into this shot from the one before (0: a cut) */
	bool   course;            /* yaw and offset turn with the course's heading */
	float  dist, yaw, elev, roll;
	float  off[3];
	bool   ortho;
	float  spin;              /* degrees of roll over the shot (the spin kind: 360) */
	float  target[3], eye[3]; /* free */
} PjShot;

typedef struct {
	double beat;
	u32    c[4];              /* 0xRRGGBBAA: the gradient's corners */
	bool   lerp, pulse;
	bool   has_grid;          /* Wai Wai Party's 3x3 background (extension block 1): its flag and five more colours */
	u8     grid_b;
	u32    grid[5];
} PjBack;

/* a scene object (stage.json "objects"): a model of the game, placed at a beat on the
 * course (repeated every so many beats) or in the world, with its behaviours */
typedef struct {
	char   model[32];
	bool   on_course;         /* at a beat on the course (else at pos) */
	double at, every, until;  /* beats; every 0: once */
	float  off[3];            /* right, up, ahead of the rider there */
	float  pos[3];            /* in the world (not on the course) */
	bool   mirror;            /* also on the other side */
	bool   face;              /* turned to the course's heading */
	float  scale[3];
	float  rot[3];            /* pitch, yaw, roll (degrees) */
	u32    color;             /* 0xRRGGBBAA */
	bool   wire, hue, nofade;
	bool   has_show, has_near, has_fade;
	double show[2];           /* visible from, to (beats) */
	double near_[2];          /* visible this many beats before and after its own beat */
	double fade[2];           /* fading out from, to (beats) */
	float  pulse;             /* bigger by this much on every beat */
	float  spin;              /* degrees a beat about its up axis */
	float  bob;               /* up and down this far, a cycle every two beats */
	u32    scatter;           /* (in the world) this many, scattered round pos */
	float  spread[3];         /* over this much (x, up, z) */
	u32    seed;
	s32    custom;            /* the project's own model it names (Project.models), -1: one of the game's */
} PjObject;

/* a model of the author's own (stage.json "models"): a file in the project, made into the games' .tumo */
typedef struct {
	char   name[26];          /* what objects call it */
	char   game_name[32];     /* in the chart and the song's model/ folder: u<tag>_<name>, never one of the games' */
	char*  file;              /* in the project folder: .obj .gltf .glb .tumo, or a .png picture */
	float  scale;
	bool   z_up, mirror;
	/* a picture (picture.c): made into one flat model per colour, u<tag>_<name>_<1..n>, its objects one per colour;
	 * at most pic_colors colours and pic_triangles triangles, pic_pixels across, on both sides unless pic_one_side */
	bool   picture;
	u32    pic_colors, pic_triangles, pic_pixels;
	bool   pic_one_side;
} PjModel;

/* the way's lookahead and the fog over the song (stage.json "way" / "fog" "keys": section 1 and its extension blocks) */
typedef struct {
	double beat;
	float  beats;             /* the way drawn this many beats ahead (0: none) */
	u32    tint;              /* the rider's tint from here (extension block 0; white: none) */
	u8     tint_b;
} PjWayKey;
typedef struct { double beat; bool on, blend; float density; u32 color; } PjFogKey;   /* blend: fades into the next key */

typedef struct { double beat; u32 kind, rgba; } PjEffect;              /* section 6: kind 0 off, 1..7 */
typedef struct {                                                     /* section 5 */
	double beat;
	u32    mode, sprite, rgba, size;   /* mode 0 off, 1 scattered, 2 grid, 3 circle; sprite 1..5 */
	float  drift[3], every, life;
	u32    a;                          /* the record's first word (1 in the build; a game's own kept) */
	s32    res;                        /* the effect list as the record has it when it is not a sprite's (-1: from sprite) */
} PjParticles;

/* a scene object as a game's chart has it (stage.json "scene", kept by an import): the model, its
 * transform and look, its parent, and its key channels -- visibility, translation, scale, rotation,
 * colour -- each key [beat, loop, interp, values...] */
typedef struct { double beat; u8 loop, interp; float v[3]; u32 rgba; } PjSceneKey;
typedef struct {
	char        model[256];           /* the model's name (the games' are up to 255 bytes; one shipped is 38) */
	s32         custom;               /* the project's own model it names, -1: the game's */
	s32         b;                    /* its table-B entry, -1 none */
	bool        wire, pulse, nofade;
	bool        hidden;               /* the editor's: kept (its children move with it) but never drawn */
	float       f[16];                /* T 0..2, S 3..5, R 6..8 (the game's angles), RGBA 9..12, 13..15 */
	s16         parent;               /* the scene object it moves with, -1 none */
	u8          tag3;                 /* its byte in the sidecar's tag-3 block */
	u32         nk[5];                /* vis, move, size, turn, colors */
	PjSceneKey* k[5];
} PjSceneObj;

typedef struct {
	char      folder[1024];
	char*     title, *artist, *sort, *music, *jacket;
	u32       genre;
	double    offset_ms;      /* the music's time of beat 0 */
	u32       ntempo;
	double*   tempo_beat;     /* the tempo map: from tempo_beat[i] on, tempo_bpm[i] */
	u32*      tempo_bpm;
	bool      has_preview;
	double    preview[2];     /* beats */
	double    end_beat;       /* where the stage ends; NAN = the music's end */
	float     cam_scale;      /* Wai Wai Party's camera distance multiplier (1) */
	u32       se_set, fx_skin;
	PjChart   charts[PJ_DIFFS];
	PjCourse  course;
	PjCamKey* cam;
	u32       ncam;
	PjShot*   shots;          /* when given, the camera is these (the keys are made from them) */
	u32       nshots;
	PjBack*   back;
	u32       nback;
	PjObject* objs;
	u32       nobjs;
	PjModel*  models;
	u32       nmodels;
	PjEffect* fx;
	u32       nfx;
	PjParticles* parts;
	u32       nparts;
	float     way_beats;      /* how far the way is drawn ahead (beats) */
	u32       way_ahead, way_passed;   /* its colours */
	bool      fog;
	float     fog_density;
	u32       fog_color;
	float     particle_spread;
	PjWayKey* way_keys;
	u32       nway_keys;
	PjFogKey* fog_keys;
	u32       nfog_keys;
	bool      track_start;    /* the way / fog track gets a record at 0 ms (stage.json "way": "start": false: the keys as they are, an import's) */
	bool      ugcc_only;      /* project.json "target": "ugcc": made for UGCC only (the games' limits are notes) */
	/* project.json "shot": each chart's hit track (the arcade's SHOT.wav, played with the music and muted
	 * by a miss): an audio file of the author's (relative to the project), "make" (the stage editor renders
	 * it from the chart into the built song), NULL none; "shot_sounds": the sound pack "make" uses */
	char*     shot[PJ_DIFFS];
	char*     shot_sounds;
	/* a game's own scene, kept by an import (stage.json "scene", "table_b"): drawn before the objects */
	PjSceneObj* scene;
	u32       nscene;
	char**    table_b;
	u32       ntable_b;
	/* the difficulties with a course, camera or stage of their own (course.<diff>.json ...): the build
	 * reads the project again for them (pj_load_diff) */
	bool      own_stage[PJ_DIFFS];
	int       diff_files;     /* -1, or the difficulty whose own files this load read */
} Project;

/* Read the project in `folder` (the .ugcproj folder or its project.json).
 * False when it cannot be read at all (no project.json, not JSON); the
 * reasons are in `is`.  Free with pj_free in every case. */
bool pj_load(const char* folder, Project* p, PjIssues* is);
/* The same with difficulty `diff`'s own course.<diff>.json, camera.<diff>.json and
 * stage.<diff>.json in place of the shared ones where it has them. */
bool pj_load_diff(const char* folder, int diff, Project* p, PjIssues* is);
void pj_free(Project* p);

/* The tempo map: beat <-> the music's time in ms (offset_ms + the beats
 * integrated over the map; before the first entry, its tempo). */
double pj_ms_at(const Project* p, double beat);
double pj_beat_at(const Project* p, double ms);
/* the tempo in force at a beat */
u32 pj_bpm_at(const Project* p, double beat);

/* "#rrggbb" / "#rrggbbaa" / "rrggbb" -> 0xRRGGBBAA; false if it is not one. */
bool pj_parse_color(const char* s, u32* out);

#endif /* UGCC_PROJECT_H */
