#ifndef UGCC_CORE_H
#define UGCC_CORE_H
/*
 * ugcc_core.h -- the C API of the shared game core (ugcc_core.dll / .so / .a).
 *
 * The core is the platform-free engine of the wwp3ds port: charts (.wch),
 * the camera track (.wcam), judgement and scoring. The front end (Unity)
 * calls it through P/Invoke, so the API is flat C: opaque chart handles,
 * plain structs of 32-bit fields, no callbacks, no allocation by the caller
 * beyond the arrays it passes in.
 *
 * Time: every *_ms is JUDGE time in milliseconds (the song's time plus the
 * judgement offsets, docs/PLAN.md 2). One play is active at a time.
 */
#include <stdint.h>

#if defined(_WIN32)
#  if defined(UGCC_CORE_BUILD)
#    define UGCC_API __declspec(dllexport)
#  else
#    define UGCC_API __declspec(dllimport)
#  endif
#else
#  define UGCC_API __attribute__((visibility("default")))
#endif

#ifdef __cplusplus
extern "C" {
#endif

#define UGCC_API_VERSION 20

/* -------------------------------------------------------------------------
 * general
 * ------------------------------------------------------------------------- */

UGCC_API int32_t     ugcc_api_version(void);
/* The last failure's text ("" when none); owned by the core. */
UGCC_API const char* ugcc_last_error(void);

/* sizeof of each struct below, for the front end to check its own copies
 * against (a layout mismatch is caught at start-up, not as corrupt data). */
enum {
	UGCC_STRUCT_CHART_INFO = 0, UGCC_STRUCT_NOTE, UGCC_STRUCT_RAIL_POINT, UGCC_STRUCT_CAMERA,
	UGCC_STRUCT_INPUT, UGCC_STRUCT_REPLAY_RECORD, UGCC_STRUCT_EVENT, UGCC_STRUCT_MARK_STATE,
	UGCC_STRUCT_PLAY_STATE, UGCC_STRUCT_RESULT, UGCC_STRUCT_GAME_INFO, UGCC_STRUCT_SONG,
	UGCC_STRUCT_AUDIO_INFO, UGCC_STRUCT_IMAGE_INFO, UGCC_STRUCT_STAGE_INFO, UGCC_STRUCT_MODEL_INFO,
	UGCC_STRUCT_STAGE_ITEM, UGCC_STRUCT_STAGE_ENV, UGCC_STRUCT_SPAWNER, UGCC_STRUCT_BUILD_OPTIONS,
	UGCC_STRUCT_BUILD_RESULT, UGCC_STRUCT_ISSUE, UGCC_STRUCT_EXPORT_RESULT, UGCC_STRUCT_EXPORT_FILE, UGCC_STRUCT_MODEL_REPORT, UGCC_STRUCT_CAM_KEY, UGCC_STRUCT_PICTURE_REPORT, UGCC_STRUCT_COUNT
};
UGCC_API int32_t     ugcc_struct_size(int32_t which);

/* -------------------------------------------------------------------------
 * rules: the engine's Config ("Key = value" lines, the wwp.cfg grammar)
 * ------------------------------------------------------------------------- */

/* Back to the defaults (the retail rule constants). */
UGCC_API void    ugcc_config_reset(void);
/* One "Key = value" line; 1 if the key was known and applied. */
UGCC_API int32_t ugcc_config_line(const char* line);

/* -------------------------------------------------------------------------
 * charts
 * ------------------------------------------------------------------------- */

typedef struct UgccChart UgccChart;

typedef struct {
	int32_t note_count;      /* main notes */
	int32_t dual_count;      /* DUAL SLIDE partner records */
	int32_t rail_count;
	int32_t bpm_count;
	int32_t last_note_ms;
	int32_t rail_end_ms;
	int32_t end_ms;          /* the chart's song end (section 0) */
	int32_t src_version;     /* 10705 Wai Wai Party, 10702 arcade */
	int32_t max_chain_ref;   /* the converter's theoretical max chain (a cross-check) */
	int32_t cam_key_count;   /* .wcam keyframes found beside the chart (0 = the default camera) */
	float   cam_dist_scale;  /* the song's camera distance multiplier */
	char    stem[32];
} UgccChartInfo;

enum {
	UGCC_NOTE_HIT = 1, UGCC_NOTE_SLIDE = 2, UGCC_NOTE_HOLD = 3, UGCC_NOTE_SCRATCH = 4,
	UGCC_NOTE_BEAT = 5, UGCC_NOTE_MULTI = 6, UGCC_NOTE_CRITICAL = 9, UGCC_NOTE_SLIDE_HOLD = 10,
	UGCC_NOTE_DUAL_HOLD = 15
};

typedef struct {
	int32_t time_ms;
	int32_t end_ms;          /* == time_ms for a one-shot mark */
	int32_t type;            /* UGCC_NOTE_* */
	int32_t flags;           /* non-zero = AD-LIB (bit 1 on most, bit 0 on a few; the judge: flags != 0) */
	int32_t dual;            /* DUAL SLIDE partner index (ugcc_chart_duals), -1 none */
	float   dir_deg;         /* the chart's direction (fB) */
	float   theta_deg;       /* the arrow's screen angle, 0 = up, clockwise; valid while a play is bound, else NAN */
	float   pos[3];          /* the rail at time_ms, world units */
	int32_t appear_ms;       /* when the mark comes on screen: t - its approach length (fD beats) */
	int32_t vanish_ms;       /* and when it is gone: its window's end + 4 beats (render_mark_lifetime) */
	/* the hit effect the chart asks for: one of the game's effect clips over a sprite list
	 * of the song's effect skin (docs/hit-effects.md) */
	int16_t fx_list;         /* the list a GOOD / COOL / GREAT's effect draws (uv.dat 14..21), -1 none */
	int16_t fx_clip;         /* its clip (effect.dat 4..26), -1 none */
	int16_t fx_dir;          /* clips 25 / 26's line: 0 none, 1 the rail's way turned at random, 2 sideways */
	int16_t spark_list;      /* a held mark's sparks: their list (18, 20, 21), -1 none */
	int16_t spark_clip;      /* ... and clip (16, 18, 19) */
	int16_t guide;           /* 1: the guide line is drawn while the mark waits (flag_26; not on a SLIDE HOLD or an AD-LIB) */
	uint32_t rgba;           /* the mark's colour in the chart, 0xRRGGBBAA */
	uint32_t fx_rgba;        /* the effect's tint (color2), 0xRRGGBBAA */
	/* the fly-in (flag_25; wwp3ds note-looks.md 2.2): the head, its ring and arrow are drawn at
	 * pos + fly x (1 - p), p = clamp((now - fly_from_ms) / (fly_to_ms - fly_from_ms), 0, 1) (1 when
	 * fly_to_ms <= fly_from_ms) -- fly = fA x (cos fC sin fB, sin fC, cos fC cos fB), from the mark's
	 * appear time + fE beats to its time - fF beats; fly is zero for a mark that does not fly in */
	float   fly[3];
	int32_t fly_from_ms, fly_to_ms;
	/* the bounce (GC4MAX's BOUND notes: small >= 1 on a fly-in that is not a SLIDE HOLD; game.decrypted.exe
	 * 0x5eb1e0 / 0x5e8f40): the head bounces along fly instead, drawn at pos + fly x (bounce_a - |sin(bounce_ph x p)|) --
	 * waiting at pos + bounce_a x fly, `small` whole hops and part of one, landing on pos at p = 1.  bounce_a = the
	 * game's "hitLen", g43 folded at 1 (g43 > 1: 2 - g43); bounce_ph = asin(bounce_a) + small x pi; 0: no bounce */
	float   bounce_a, bounce_ph;
	/* the guide line (flag_26; game.decrypted.exe 0x64c332, a SLIDE's 0x64c93b, its ends from 0x5e8f40): one line
	 * from pos + arrow x guide_reach to pos -- or, on a bouncing mark, to where its head is -- in the mark's colour,
	 * its value x (0.3 + 0.35 x the beat pulse), alpha 0xb0, added, unfogged, one frame pixel wide.  arrow =
	 * fA x (cos fC sin fB, sin fC, cos fC cos fB), the same as fly but on every mark; guide_reach = the bounce's
	 * hitLen when small >= 1 (and not a SLIDE HOLD), else 1 */
	float   arrow[3];
	float   guide_reach;
} UgccNote;

typedef struct {
	int32_t time_ms;
	float   pos[3];
	float   cum_len;         /* arc length from the rail's start */
} UgccRailPoint;

/* A chart file, NULL on failure:
 *   <stem>.wch                the engine's own format (wwp3ds), with the .wcam
 *                             camera track beside it (same stem)
 *   <stem>.dat / <stem>.dat.gz a game's chart as it ships (the arcade's / Wai
 *                             Wai Party's), with its _ext sibling; the camera
 *                             track is read from the chart itself
 * A chart of a song in a game folder is better loaded with
 * ugcc_game_chart_load (it applies the song's camera settings). */
UGCC_API UgccChart* ugcc_chart_load(const char* path);
UGCC_API void       ugcc_chart_free(UgccChart* c);
UGCC_API void       ugcc_chart_info(const UgccChart* c, UgccChartInfo* out);
/* The chart as a .wch file / its camera track as a .wcam file (the wwp3ds
 * formats: what the 3DS port loads).  Returns the size; the bytes are copied
 * only if cap >= size. */
UGCC_API int32_t    ugcc_chart_image(const UgccChart* c, uint8_t* out, int32_t cap);
UGCC_API int32_t    ugcc_chart_camera_image(const UgccChart* c, uint8_t* out, int32_t cap);
/* Copy `count` records from `first`; returns how many were written. */
UGCC_API int32_t    ugcc_chart_notes(const UgccChart* c, int32_t first, int32_t count, UgccNote* out);
UGCC_API int32_t    ugcc_chart_duals(const UgccChart* c, int32_t first, int32_t count, UgccNote* out);
UGCC_API int32_t    ugcc_chart_rail(const UgccChart* c, int32_t first, int32_t count, UgccRailPoint* out);
UGCC_API void       ugcc_chart_rail_at(const UgccChart* c, int32_t t_ms, float out_xyz[3]);
UGCC_API int32_t    ugcc_chart_bpm_at(const UgccChart* c, int32_t t_ms);
/* Beats since the chart's start at t (fractional). */
UGCC_API float      ugcc_chart_beat_at(const UgccChart* c, int32_t t_ms);

/* -------------------------------------------------------------------------
 * camera: the game camera at a time (the chart's .wcam track, the song's
 * distance multiplier applied). The projection is the game's portrait one
 * (vertical fovy over a frame_aspect = 9/16 frame); the front end builds its
 * own projection from it for any window shape.
 * ------------------------------------------------------------------------- */

typedef struct {
	float eye[3];
	float target[3];
	float up[3];
	float persp;             /* 1 perspective, 0 orthographic, between = blend */
	float fovy_deg;          /* over the 9:16 frame */
	float near_z;
	float far_z;
	float frame_aspect;      /* 9/16 */
} UgccCamera;

UGCC_API void ugcc_camera_at(const UgccChart* c, int32_t t_ms, UgccCamera* out);

/* A camera key as the charts store it (60 bytes): the stage editor's keys, evaluated before a build. */
typedef struct {
	int32_t time_ms;
	uint8_t place;           /* 0 follow, 1 fixed, 2 hold, 3 tripod, 4 free, 5 free_eye, 6 free_target */
	uint8_t blend;           /* into the next key: 0 cut, 1 poses, 2 params */
	uint8_t persp;           /* 1 perspective, 0 orthographic */
	uint8_t pad;
	float   dist, yaw_deg, elev_deg;
	float   offset[3];       /* target = the course + offset (world axes) */
	float   e[7];            /* e0..e2 the free target, e3..e5 the free eye, e6 roll (degrees) */
} UgccCamKey;

/* The camera of `keys` (time ascending; none: the default follow key) over the course `rail` (time
 * ascending, as ugcc_chart_rail gives it; at least 1 point) at each of `times` (count of them), with the
 * song's distance multiplier: what ugcc_camera_at gives for a chart built from them.  The stage editor
 * shows camera and course edits with it as they are made. */
UGCC_API void ugcc_camera_eval(const UgccCamKey* keys, int32_t key_count, const UgccRailPoint* rail, int32_t rail_count,
                               float dist_scale, const int32_t* times, int32_t count, UgccCamera* out);

/* -------------------------------------------------------------------------
 * play: judgement + score of one chart
 * ------------------------------------------------------------------------- */

/* The player's input at one instant: per side (0 = left, 1 = right) whether
 * a press is held and whether a direction is held (0 = up, clockwise). The
 * core derives the press / release / new-direction edges from the previous
 * call. */
typedef struct {
	uint8_t held[2];
	uint8_t dir_valid[2];
	float   dir_deg[2];
} UgccInput;

/* The 3DS replay record (wwp3ds src/input.h ReplayRecord): 3DS HID bits and
 * the two sticks / 2 -- a replay recorded on the console plays here. */
typedef struct {
	int32_t  judge_time_ms;
	uint32_t held_mask;
	int8_t   lx, ly, rx, ry;
} UgccReplayRecord;

typedef struct {
	int32_t note;            /* index into the chart's notes */
	int32_t result;          /* 0 MISS, 1 GOOD, 2 COOL, 3 GREAT */
	int32_t kind;            /* 0 judgement, 1 hold tick, 2 timeout miss */
	int32_t delta_ms;        /* + late (SLOW), - early (FAST) */
	int32_t side;            /* 0, 1, or 2 = both / none */
	int32_t adlib;
} UgccEvent;

typedef struct {
	uint8_t result;          /* 0..3, or 255 = not judged yet */
	uint8_t kind;
	int16_t delta_ms;
	int32_t time_ms;         /* judge time of the last event on the mark */
	uint8_t ticks_done;
	uint8_t ticks_total;
	uint8_t open;            /* in its window now */
	uint8_t held;            /* a sustained mark is being held */
} UgccMarkState;

typedef struct {
	int32_t judge_ms;        /* the latest time the judge has run to */
	float   score;           /* the live base score (the final adds chain + clear) */
	int32_t chain;
	int32_t max_chain;
	float   gauge;           /* % */
	int32_t counts[4];       /* MISS, GOOD, COOL, GREAT */
	int32_t next_unjudged;
	int32_t open;
	int32_t sustain_active;  /* a hold / scratch / beat is being played (its sound) */
	int32_t sustain_type;
	int32_t item_left;
	int32_t events_dropped;  /* events that did not fit the queue (should stay 0) */
} UgccPlayState;

typedef struct {
	float   total;           /* 0 .. 1,000,000 */
	float   base;
	float   chain_score;
	float   clear_bonus;
	float   gauge;
	int32_t cleared, no_miss, full_chain, perfect;
	int32_t counts[4];       /* MISS, GOOD, COOL, GREAT */
	int32_t max_chain, max_chain_pct, theo_max_chain;
	int32_t adlib_hit, adlib_total, adlib_pct;
	int32_t rank_idx;        /* 0 S .. 5 E */
	int32_t rank_ss;         /* 1 SS, 2 SSS */
	int32_t medal;
	int32_t score_saved;
} UgccResult;

/* Start judging `c` at `difficulty` (0 EASY, 1 NORMAL, 2 HARD, 3 EXTRA/MASTER).
 * autoplay = 1: the core plays every mark itself (the input is ignored).
 * Returns 1 on success. */
UGCC_API int32_t ugcc_play_begin(UgccChart* c, int32_t difficulty, int32_t autoplay);

/* Run the judge to judge_ms with this input (NULL = nothing held). Call it
 * once per input change at the change's own time, and at the frame's time;
 * the judge advances in steps of at most 1 ms in between, so the result does
 * not depend on the frame rate. Time never goes backwards (clamped). */
UGCC_API void    ugcc_play_update(int32_t judge_ms, const UgccInput* in);
/* The same with a 3DS replay record (its own time). */
UGCC_API void    ugcc_play_update_replay(const UgccReplayRecord* rec);

/* Drain up to `max` judgement events (they are also applied to the score). */
UGCC_API int32_t ugcc_play_events(UgccEvent* out, int32_t max);
UGCC_API void    ugcc_play_state(UgccPlayState* out);
/* Per-mark states for drawing: `count` from `first`. */
UGCC_API int32_t ugcc_play_marks(int32_t first, int32_t count, UgccMarkState* out);
/* Resolve every open mark, finalise the score. */
UGCC_API void    ugcc_play_finish(int32_t judge_ms, UgccResult* out);
UGCC_API void    ugcc_play_end(void);

/* -------------------------------------------------------------------------
 * game folders: a game's own data, read as it ships (no import step)
 *
 *   GROOVE COASTER arcade (GC1EX)  the install folder or its data/ folder
 *   Wai Wai Party (Switch)         a romfs dump; a folder holding the base
 *                                  game, its update and DLC packs (each a
 *                                  romfs) is read as one game
 * ------------------------------------------------------------------------- */

typedef struct UgccGame UgccGame;

/* UGCC_GAME_UGCC: no game's data, only custom songs (ugcc_game_open_none) */
enum { UGCC_GAME_NONE = 0, UGCC_GAME_ARCADE = 1, UGCC_GAME_WWP = 2, UGCC_GAME_UGCC = 3 };

typedef struct {
	int32_t kind;            /* UGCC_GAME_* */
	int32_t song_count;      /* playable songs (music and at least one chart on disk) */
	int32_t skipped;         /* list entries whose files are missing */
	int32_t layers;          /* data roots read (romfs: base, update, DLC ...) */
	int32_t fx_skin_count;   /* the effect skins of boot/skin.dat (ids 0 .. count-1; 0 = none) */
	/* the game's own timing (its system.cfg): judge time = game time + judg_time_offset_ms, game time =
	 * the sound's time + game_time_offset_ms -- the arcade -32 / +12 (the picture 32 ms ahead of the
	 * judge), Wai Wai Party 0 / -20; and its stick guard (LeverChatteringTime, 100) */
	int32_t judg_time_offset_ms;
	int32_t game_time_offset_ms;
	int32_t lever_chattering_ms;
} UgccGameInfo;

/* Chart slots: style * 4 + difficulty (EASY NORMAL HARD, then EXTRA in the
 * arcade / MASTER in Wai Wai Party); style 0 Standard -- the arcade's only --
 * and 1 Active (Wai Wai Party's second chart set). */
#define UGCC_SLOTS 8

typedef struct {
	int32_t id;
	int32_t genre;
	int32_t level[UGCC_SLOTS];     /* 0 = none */
	int32_t has_chart[UGCC_SLOTS];
	int32_t preview_start_ms;
	int32_t preview_end_ms;
	int32_t has_jacket;
	float   cam_dist_scale;
	int32_t se_set;          /* Wai Wai Party's judgement sound set 1..8 (game drum perc synth japan
	                            china invader darius: sound/se_<name>_<role>.wav.opus), 0 in the arcade */
	int32_t fx_skin;         /* the song's effect skin (boot/skin.dat id: 1 BASIC, 2 FLOWER ...; 0 none) */
} UgccSong;

enum {
	UGCC_TEXT_TITLE = 0, UGCC_TEXT_ARTIST, UGCC_TEXT_SORT, UGCC_TEXT_SHORT, UGCC_TEXT_BPM,
	UGCC_TEXT_DURATION, UGCC_TEXT_MUSIC_PATH, UGCC_TEXT_JACKET_PATH,
	UGCC_TEXT_CHART_PATH = 8,    /* + slot */
	UGCC_TEXT_CHART_STEM = 16,   /* + slot */
	UGCC_TEXT_HIT_TRACK = 24,    /* + slot: the arcade's hit-sound track, played with the music and
	                                muted after a miss until the next hit; "" when none */
	UGCC_TEXT_START_PATH = 32,   /* the title card the game shows as a play starts (white on clear, 1024 x 256); "" when none */
	UGCC_TEXT_CUSTOM_DIR = 33,   /* a custom song's folder (ugcc_game_add_songs); "" for the game's own */
	UGCC_TEXT_COUNT = 34
};

#define UGCC_GENRE_CUSTOM 99     /* a custom song's genre unless its song.ini names one */

/* `folder` in UTF-8.  NULL on failure (ugcc_last_error says why). */
UGCC_API UgccGame*   ugcc_game_open(const char* folder);
/* No game's data at all: an empty song list for ugcc_game_add_songs to fill,
 * UGCC's default rules, no data roots (ugcc_game_find finds nothing).  Never NULL
 * but for want of memory. */
UGCC_API UgccGame*   ugcc_game_open_none(void);
UGCC_API void        ugcc_game_close(UgccGame* g);
UGCC_API void        ugcc_game_info(const UgccGame* g, UgccGameInfo* out);
/* Custom songs (the stage editor's, docs/stage-project.md): each folder under
 * `folder` with a song.ini joins the song list after the game's own, and
 * plays under the game's rules with the game's models.  Returns how many
 * were added (call it before reading the songs). */
UGCC_API int32_t     ugcc_game_add_songs(UgccGame* g, const char* folder);
/* The folder given, and each data root found in it (UTF-8, "/" separators). */
UGCC_API const char* ugcc_game_root(const UgccGame* g);
UGCC_API const char* ugcc_game_layer(const UgccGame* g, int32_t index);
/* What reading the folder left out or found odd, a line each: a song list entry whose music or
 * charts are not there (and where they were looked for), a list whose count is not its records', two
 * songs with one id.  For the log: a modder can see why a song is not listed. */
UGCC_API int32_t     ugcc_game_note_count(const UgccGame* g);
UGCC_API const char* ugcc_game_note(const UgccGame* g, int32_t index);
UGCC_API int32_t     ugcc_game_song(const UgccGame* g, int32_t index, UgccSong* out);
/* UTF-8, "" when none; owned by the game (valid until ugcc_game_close). */
UGCC_API const char* ugcc_game_song_text(const UgccGame* g, int32_t index, int32_t which);
/* The chart in `slot` (style * 4 + difficulty); play it with ugcc_play_begin(c, slot & 3, ...). */
UGCC_API UgccChart*  ugcc_game_chart_load(const UgccGame* g, int32_t index, int32_t slot);
/* A chart file that is not in the song list (the stage editor's playtest build),
 * under the game's rules; `cam_dist_scale` as a song's (1). */
UGCC_API UgccChart*  ugcc_game_chart_load_path(const UgccGame* g, const char* path, float cam_dist_scale);
/* A file of the game by its path under a data root ("sound/SEList.csv"), from the
 * first root that has it; "" when none.  Valid until the next call on this game. */
UGCC_API const char* ugcc_game_find(const UgccGame* g, const char* rel);
/* An effect skin (boot/skin.dat id): which 0 = its name (BASIC ...), 1 = its sprite
 * sheet (skin/<dir>/img.dat, for ugcc_image_load), 2 = its key (basic ..., the name
 * of its icon, 2d_boost/skin/<key>.dds / .bntx); "" when none. */
UGCC_API const char* ugcc_game_fx_skin(const UgccGame* g, int32_t id, int32_t which);

/* -------------------------------------------------------------------------
 * music: decoded to float PCM (WAV; the Switch's Nintendo Opus)
 * ------------------------------------------------------------------------- */

typedef struct UgccAudio UgccAudio;

typedef struct {
	int32_t rate;
	int32_t channels;
	int32_t frames;
} UgccAudioInfo;

UGCC_API UgccAudio* ugcc_audio_open(const char* path);
UGCC_API void       ugcc_audio_info(const UgccAudio* a, UgccAudioInfo* out);
/* Up to `frames` frames, interleaved, from the read position; returns the
 * count (0 at the end, -1 on an error). */
UGCC_API int32_t    ugcc_audio_read(UgccAudio* a, float* out, int32_t frames);
UGCC_API int32_t    ugcc_audio_seek(UgccAudio* a, int32_t frame);
UGCC_API void       ugcc_audio_close(UgccAudio* a);

/* -------------------------------------------------------------------------
 * pictures: decoded to RGBA8 (DDS; the Switch's BNTX; either inside a skin's
 * img.dat -- the arcade's img.dat holds a PNG, which is left to the host)
 * ------------------------------------------------------------------------- */

typedef struct UgccImage UgccImage;

typedef struct {
	int32_t width;
	int32_t height;
} UgccImageInfo;

UGCC_API UgccImage* ugcc_image_load(const char* path);
UGCC_API void       ugcc_image_info(const UgccImage* im, UgccImageInfo* out);
/* RGBA8, width*height*4 bytes; bottom_up = 1 puts the last row first (the
 * order Unity's textures use).  Returns the size; copies only if cap >= size. */
UGCC_API int32_t    ugcc_image_pixels(const UgccImage* im, uint8_t* out, int32_t cap, int32_t bottom_up);
UGCC_API void       ugcc_image_free(UgccImage* im);

/* -------------------------------------------------------------------------
 * the 3D stage: the chart's scene (section 9: objects placing the game's
 * .tumo models, animated by key channels), its background colours and fog,
 * and the way (the rail's window, colours and beat pulse) -- evaluated per
 * frame in the game's order (wwp3ds render_stage.c; docs of wwp3ds:
 * stage.md, chart-sections.md, tumo.md).  Loaded for a chart that came from
 * a game folder (ugcc_game_chart_load); the chart must outlive the stage.
 * ------------------------------------------------------------------------- */

typedef struct UgccStage UgccStage;

typedef struct {
	int32_t object_count;
	int32_t model_count;     /* section 9's model name slots (an object's model indexes them; an empty name = none) */
	int32_t models_loaded;   /* ... whose .tumo was found and read */
	float   end_s;           /* p2: the stage fades out 100 ms after it */
} UgccStageInfo;

typedef struct {
	int32_t ok;              /* 0: the model could not be read (nothing to draw) */
	int32_t vertex_count;
	int32_t tri_index_count;   /* 3 per triangle (quads split along 1-3, as the game) */
	int32_t line_index_count;  /* 2 per segment: the line layers */
	int32_t edge_index_count;  /* 2 per edge: drawn instead for a wireframe object */
	float   bbox_min[3];
	float   bbox_max[3];
} UgccModelInfo;

typedef struct {
	int32_t model;
	int32_t wire;            /* draw the model's edge list as lines, not its faces */
	float   m[16];           /* row-major, column vectors: world = m . v */
	float   rgba[4];         /* flat colour (the stage's models are untextured), alpha blended */
} UgccStageItem;

typedef struct {
	int32_t has_bg;
	float   bg[16];          /* the background's corners TL TR BL BR, RGBA each (opaque) */
	int32_t bg_grid;         /* 1: a 3 x 3 grid -- bg_mid holds the centre, top, bottom, left and right middles */
	float   bg_mid[20];      /* (each quarter split from the centre to its corner; game.decrypted.exe 0x642693..) */
	int32_t fog_on;
	float   fog_density;     /* f = 1 - exp(-(density x view depth)^2) towards fog_rgba */
	float   fog_rgba[4];
	float   pulse;           /* the beat pulse: 1 on every beat, 0 half-way */
	int32_t way_behind_from, way_behind_to;   /* the rail's two strips, ms */
	int32_t way_ahead_from, way_ahead_to;
	float   way_ahead_rgba[4];                /* at the rider; lerped by time to *_far */
	float   way_behind_rgba[4];
	float   way_alpha_now, way_alpha_ahead_far, way_alpha_behind_far;
	int32_t fx_kind;         /* the screen effect now (section 6): 0 none, 1..7 the drawers */
	float   fx_rgba[4];      /* its colour, the alpha with its one-beat fades */
	float   beat_ms;         /* a beat's length at t */
	float   beat_phase;      /* where t is in its beat, 0..1 */
	int32_t fx_rail_from_ms, fx_rail_to_ms;   /* kind 3's direction: the rail from .. to (the half beat before t, clamped at the rail's end) */
} UgccStageEnv;

/* A spawner record (section 5): from time_ms on, every every_beats spawn effect `res`
 * of the game's effect list in `mode` (0 none, 1 scattered, 2, 3 a ring over `arc`
 * degrees), colour rgba, drifting by drift per beat, living life_beats. */
typedef struct {
	int32_t time_ms;
	int32_t a, mode, res;
	float   rgba[4];
	float   drift[3];
	float   every_beats, life_beats;
	int32_t arc;
} UgccSpawner;

UGCC_API UgccStage* ugcc_stage_load(const UgccGame* g, const UgccChart* c);
UGCC_API void       ugcc_stage_free(UgccStage* s);
UGCC_API void       ugcc_stage_info(const UgccStage* s, UgccStageInfo* out);
UGCC_API int32_t    ugcc_stage_model_info(const UgccStage* s, int32_t model, UgccModelInfo* out);
/* Copy a model's vertices (xyz) and index lists (any may be NULL); 1 if it has any. */
UGCC_API int32_t    ugcc_stage_model_data(const UgccStage* s, int32_t model, float* verts, int32_t* tris, int32_t* lines, int32_t* edges);
/* The objects to draw at t, in the game's order; returns the count (<= max).  A time before 0 (a lead-in)
 * shows the scene as it is at 0. */
UGCC_API int32_t    ugcc_stage_eval(UgccStage* s, int32_t t_ms, UgccStageItem* out, int32_t max);
UGCC_API void       ugcc_stage_env(const UgccStage* s, int32_t t_ms, UgccStageEnv* out);
/* A model of the game by its name (model/<name>.tumo, the stage editor's library), or a .tumo by its path
 * (g may then be NULL):
 * its counts and bounds; then its vertices and index lists (any may be NULL). 1 if it read. */
UGCC_API int32_t    ugcc_game_model_info(const UgccGame* g, const char* name, UgccModelInfo* out);
UGCC_API int32_t    ugcc_game_model_data(const UgccGame* g, const char* name, float* verts, int32_t* tris, int32_t* lines, int32_t* edges);
/* The spawner records (out may be NULL); returns how many there are. */
UGCC_API int32_t    ugcc_stage_spawners(const UgccStage* s, UgccSpawner* out, int32_t max);

/* -------------------------------------------------------------------------
 * stage projects: the stage editor's build (docs/stage-project.md)
 * ------------------------------------------------------------------------- */

typedef struct {
	int32_t check_only;      /* build and check, write nothing */
	int32_t link_media;      /* the song.ini names the project's music and jacket where they are (no copies) */
	int32_t only_diff;       /* -1: every chart; else 0..3 */
	int32_t game_models;     /* 1: the game's models the stage uses are copied into the song (from models_from: the
	                          * author accepted that the files are the game's and that sharing them is theirs to decide) */
	double  from_beat;       /* a playtest from this beat: the notes before it are left out (NaN: every note) */
} UgccBuildOptions;

typedef struct {
	int32_t ok;              /* built (warnings allowed) */
	int32_t errors, warnings;
	int32_t issues;          /* ugcc_project_issue's count */
	int32_t game_limits;     /* the real games' limits the project breaks (0: they would take it; project.h pj_game_limit) */
	int32_t reserved;
	char    folder[1024];    /* the song folder written (UTF-8), "" when none */
} UgccBuildResult;

enum { UGCC_ISSUE_NOTE = 0, UGCC_ISSUE_WARNING = 1, UGCC_ISSUE_ERROR = 2 };

typedef struct {
	int32_t severity;        /* UGCC_ISSUE_* */
	int32_t has_beat;
	double  beat;
	char    file[48];        /* "charts/hard.json" ..., "" for the project as a whole (UTF-8) */
	char    text[240];
} UgccIssue;

/* Build the project in `project` (its folder) into <songs_dir>/<name>/ as
 * ugcc_build does; `opt` may be NULL; models_from (may be NULL): the game whose
 * models opt->game_models copies into the song.  Returns out->ok.  The issues stay
 * readable until the next build. */
UGCC_API int32_t ugcc_project_build(const char* project, const char* songs_dir, const UgccBuildOptions* opt, const UgccGame* models_from,
                                    UgccBuildResult* out);
UGCC_API int32_t ugcc_project_issue(int32_t index, UgccIssue* out);

/* A song of the game made into a stage project (importer.h): <projects_dir>/<name>.ugcproj, `name`
 * NULL for the song's short name; style 0 Standard, 1 Active (Wai Wai Party); `replace` writes over a
 * project of that name (else " 2" ... after it).  The folder made is out->folder; the issues are read
 * as a build's.  Returns out->ok. */
UGCC_API int32_t ugcc_project_import(const UgccGame* g, int32_t index, int32_t style, const char* projects_dir, const char* name,
                                     int32_t replace, UgccBuildResult* out);

/* ---- the export to a real game (export.h: in place of one of its songs) ---- */

typedef struct {
	int32_t ok;              /* exported (warnings allowed) */
	int32_t errors, warnings;
	int32_t issues;          /* ugcc_project_issue's count */
	int32_t files;           /* ugcc_project_export_file's count */
	int32_t reserved;
	char    root[1100];      /* the folder the files are under (UTF-8) */
} UgccExportResult;

enum { UGCC_EXPORT_CHART = 0, UGCC_EXPORT_SIDECAR, UGCC_EXPORT_CLIP, UGCC_EXPORT_MUSIC, UGCC_EXPORT_JACKET, UGCC_EXPORT_HIT_TRACK, UGCC_EXPORT_MODEL };

typedef struct {
	char    rel[400];        /* under the result's root, "/" separators (UTF-8) */
	int32_t kind;            /* UGCC_EXPORT_* */
	int32_t diff;            /* the project's difficulty it is made from (-1 none) */
	int32_t slot;            /* the game's chart slot (-1 none) */
	int32_t written;         /* 0: the caller makes it (the arcade's hit track: a PCM16 44.1 kHz WAV) */
} UgccExportFile;

/* Export the project in place of the song song_id of the game g (Wai Wai Party's
 * LayeredFS folder or the arcade's data folder, under out_dir); the jacket (RGBA8, top
 * row first) may be NULL: the game's stays.  models_from (may be NULL): a game whose
 * models are copied in where g has not got one the stage uses (the author accepted that
 * the files are that game's).  Returns out->ok; the issues and files stay readable
 * until the next build or export. */
UGCC_API int32_t ugcc_project_export(const char* project, const UgccGame* g, int32_t song_id, const char* out_dir, int32_t check_only,
                                     const uint8_t* jacket_rgba, int32_t jacket_w, int32_t jacket_h, const UgccGame* models_from,
                                     UgccExportResult* out);
UGCC_API int32_t ugcc_project_export_file(int32_t index, UgccExportFile* out);
/* Whether the song (by index) can be replaced; why not into why (UTF-8, why_n bytes). */
UGCC_API int32_t ugcc_game_song_replaceable(const UgccGame* g, int32_t index, char* why, int32_t why_n);
/* ---- the author's own models (stage.json "models"; mesh.h, tumo.h) ---- */

typedef struct {
	int32_t ok;
	int32_t vertices;        /* after welding: one per distinct position */
	int32_t triangles, segments, edges;
	int32_t bytes;           /* as the games' .tumo */
	int32_t game_limits;     /* the real games' limits it breaks (0: they would take it) */
	int32_t issues;          /* ugcc_project_issue's count: what the checks said */
	float   bbox_min[3], bbox_max[3];
	char    error[200];      /* why it did not read (UTF-8) */
} UgccModelReport;

/* A model file (.obj .gltf .glb .tumo) made into the games' .tumo at dst (NULL: not written):
 * scaled, a Z-up source turned Y-up, mirrored; checked against the games' limits.  Returns out->ok. */
UGCC_API int32_t ugcc_model_convert(const char* src, float scale, int32_t z_up, int32_t mirror, const char* dst, UgccModelReport* out);

/* A picture (a .png) made into flat colour models (stage.json "models" with a .png file: picture.c), as the build
 * makes it -- a model and an object per colour, fitted to at most `colors` colours and `triangles` triangles (both
 * sides counted unless one_side), at most `pixels` across, its longer side 10 units x scale.  `rgba` (optional,
 * rgba_cap bytes) receives the picture as the games will draw it: width x height RGBA from the top. */
typedef struct {
	int32_t ok;
	int32_t width, height;    /* the pixels it is made of (cropped to its opaque part, scaled down to fit) */
	int32_t colors;           /* its colours: as many models and objects */
	int32_t triangles;        /* in all */
	int32_t max_vertices;     /* of one colour's model (the games: under 65,536) */
	int32_t bytes;            /* its colours' .tumo files */
	int32_t fits;             /* within `triangles` (else the smallest it could be made) */
	int32_t game_limits, issues;
	char    error[200];
} UgccPictureReport;
UGCC_API int32_t ugcc_picture_convert(const char* src, int32_t colors, int32_t triangles, int32_t pixels, int32_t one_side, float scale,
                                      uint8_t* rgba, int32_t rgba_cap, UgccPictureReport* out);

/* How hard a chart file plays (difficulty.h): out[0..2] the level Wai Wai Party, GC1EX and GC4MAX would
 * list for it as a chart of slot diff (0 EASY .. 3 EXTRA), out[3] its notes a second, out[4] over the
 * densest 5 s.  1 if it read. */
UGCC_API int32_t ugcc_chart_rate(const char* path, int32_t diff, float* out);
/* Interleaved float samples as a PCM16 WAV file; 1 if written. */
UGCC_API int32_t ugcc_wav_write(const char* path, const float* pcm, int32_t frames, int32_t channels, int32_t rate);

#ifdef __cplusplus
}
#endif
#endif /* UGCC_CORE_H */
