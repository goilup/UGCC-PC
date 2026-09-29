/*
 * render_project.h -- implements the projection half of PLAN.md section 8
 * "render.h / render.c": PLAN.md 3.1's fixed orthographic view of the rail's
 * (x, z) plane (centred on rail(now), z up the screen, scaled so
 * RENDER_FIT_MS of rail fits the field) and, since M6 (PLAN.md 5 M6,
 * docs/camera.md), THE GAME'S OWN CAMERA: the section-4 keyframe track of
 * the chart (chart-format.md 3.4 -- it IS the camera, camera.md 2) evaluated
 * the way the retail binary evaluates it (0x50e60), a look-at view and the
 * 75-degree portrait perspective of 0x835f0, mapped onto the 1280x720 field
 * the way the Switch's "Gameplay Aspect Ratio" crops it.  Which of the two
 * projections render_project() applies is render_project_set_mode()
 * (Camera = fixed | game in wwp.cfg; default game).  Plus the arc-length
 * lookups on the .wch rail table (chart-format.md 3.2: seg_len / cum_len are
 * the loader's own numbers) the fixed scale is derived from, the slide
 * arrow's screen angle theta (docs/marks.md 4: the game's own projection of
 * the arrow vector through the camera at the mark's time -- what the judge
 * compares the stick with and what the arrow is drawn along; PLAN.md 4.2's
 * fB_deg reading is retired), and the presentation rules of docs/marks.md
 * that need no citro call: the way's beat window, pulse and alpha (marks.md
 * 1), a mark's lifetime and fade-out (2), the approach ring (3), read from
 * the <stem>.wstg stage sidecar (section 0's way scalars + section 1's
 * lookahead track, tools/wstg_export.py) the way the camera is read from
 * .wcam.
 *
 * M4 (PLAN.md 3.1 "M4+" column, 5 M4): the sprite-side geometry too -- the
 * citro2d rotation angle that points a right-facing sprite (the list-29
 * slide arrow of assets.md 2.1) along the provisional slide direction, the
 * hold-ribbon strip (assets.md 2.3: way_shader is an untextured triangle
 * strip lerping color -> color2), the judgement-popup fade and the HUD
 * score glyph layout (assets.md 2.5 "0,000,000", game-rules.md 4.5: the HUD
 * caps the displayed number at 999,999).
 *
 * Pure and portable (porttypes.h + formats.h + <math.h>, <stdio.h> for the
 * .wcam sidecar reader only): no citro call, no allocation; the one piece of
 * static state is the projection mode (render_project_set_mode).  render.c
 * calls it on the 3DS; tools/project_test.c compiles it with clang on the PC
 * and checks the geometry, including the game camera against the reference
 * frame (camera.md 4).
 *
 * Conventions (all game units are the 1280x720 field of PLAN.md 3.1, y down
 * as citro2d draws; rail units are the chart's -- the game's world unit,
 * camera.md 2.1):
 *   fixed:  sx = ox + (x - cx) * scale
 *           sy = oy - (z - cz) * scale          (z up the screen; the rail's
 *                                                y is ignored by construction)
 *   game:   clip = MVP * (x, y, z, 1);  ndc = clip.xy / clip.w;
 *           sx = view_ox + ndc.x * view_w / 2;  sy = view_oy - ndc.y * view_h / 2
 *           where (view_w, view_h) is the 9:16 portrait frame of the game
 *           (camera.md 3.2) placed on the field by render_cam_set_view().
 *           A point nearer the camera than the NEAR PLANE (view depth
 *           cam->fwd . (x, y, z, 1) < RENDER_CAM_NEAR = 1.0 world unit, where
 *           the game's GPU clips: 0xa24f0's near = 1, so z_clip < -w there;
 *           under the perspective the depth IS clip.w) projects to NaN, which
 *           draw_line_safe / render_point_visible reject -- so is everything
 *           behind the camera.  The depth test, not clip.w, is the rule, so
 *           the orthographic projection of 0x83790 (clip.w = 1 everywhere)
 *           clips its back side too.  render_project_segment clips a segment
 *           crossing the plane; a lone point past it is dropped.
 */
#ifndef WWP_RENDER_PROJECT_H
#define WWP_RENDER_PROJECT_H

#include <stdbool.h>
#include <stddef.h>
#include "porttypes.h"
#include "formats.h"

/* --- M6: the game's camera (docs/camera.md; every number there has an
 *     address in D:/WWP/tools/main.elf) ------------------------------------ */

/* Which projection render_project() applies (wwp.cfg Camera = fixed | game). */
typedef enum {
	RENDER_PROJ_FIXED = 0,   /* PLAN.md 3.1's orthographic (x, z) view */
	RENDER_PROJ_GAME  = 1    /* the game's camera (needs render_cam_update_game each frame) */
} RenderProjMode;

/* One camera keyframe: a section-4 record (chart-format.md 3.4) as the
 * loader keeps it (0x4d358-0x4d484: the 0x44-byte runtime record, hole at
 * +0x14 dropped) and as the .wcam sidecar stores it (camera.md 5).  60 bytes,
 * little-endian, 4-aligned. */
typedef struct {
	s32   time_ms;      /* keyframe time; section 4 is time-sorted in 4280/4280 charts */
	u8    place;        /* a: placement mode 0..6 (camera.md 2.3), the switch at 0x51304 */
	u8    interp;       /* b: 0 = cut, 1 = blend the two keyframe cameras, 2 = blend the parameters */
	u8    persp;        /* c: 1 = perspective, 0 = the orthographic projection of 0x83790 */
	u8    pad;          /* 0 */
	float dist;         /* x0: eye distance from the target */
	float yaw_deg;      /* y0: rotation of the eye offset about world +Y */
	float elev_deg;     /* z0: elevation of the eye offset (90 = straight above, 180 = level behind) */
	float off[3];       /* x1..z1: target = rail(t) + off (modes 0..3, 5) */
	float e[7];         /* e0..e2 absolute target (modes 4, 6), e3..e5 absolute eye (4, 5), e6 roll (deg) */
} RenderCamKey;
#define RENDER_CAMKEY_SIZE 60

/* The camera pose 0x50e60 returns: eye, look-at target, up (unit), and the
 * perspective weight (1 = perspective; 0 = orthographic; between = a blend,
 * 0x83890, which this module approximates linearly -- camera.md 6). */
typedef struct {
	float eye[3];
	float target[3];
	float up[3];
	float persp;
} RenderCamPose;

/* The .wcam sidecar next to a .wch (tools/camfit.py export): header 16 bytes
 * 'WCAM', u32 version, u32 count, f32 dist_scale (the song's camera distance
 * multiplier from boot/stage_param.dat, camera.md 2.5; 1.0 = none); then
 * count x RenderCamKey. */
#define RENDER_WCAM_MAGIC    "WCAM"
#define RENDER_WCAM_VERSION  1u
#define RENDER_WCAM_MAX_KEYS 1024u     /* sw_* charts carry 22..91 in the three samples; 1,024 caps the read */

/* A point is drawable when its view depth (distance in front of the camera
 * plane, cam->fwd . (p, 1)) is at least RENDER_CAM_NEAR (below): the near
 * plane of the game's perspective 0x835f0, where its GPU clips.  Review-m67
 * finding 1: the earlier rule drew down to clip.w > 0.05, i.e. 20x nearer
 * than the game, so the depth scale of a marker or ribbon there reached
 * 550x (single) / 980x (dual) its reference size instead of the 27x / 49x
 * the near plane allows -- measured over the 48 staged charts, 5,607 and
 * 7,250 frames respectively with a live marker inside the near plane. */

/* The camera: the fixed view of PLAN.md 3.1 (cx/cz/scale/ox/oy, untouched by
 * M6) and the game camera's per-frame state.  render.c owns one. */
typedef struct {
	float cx, cz;      /* rail(now).x / .z: the rail point the fixed view is centred on */
	float scale;       /* game units per rail unit (fixed view) */
	float ox, oy;      /* where (cx, cz) lands in game units (the field centre) */

	/* -- game camera (M6) -- */
	const RenderCamKey* keys;   /* the chart's keyframe track; NULL = render_cam_default_key() */
	u32   key_count;
	float view_w, view_h;       /* the game's 9:16 frame in game units (camera.md 3.2) */
	float view_ox, view_oy;     /* where the frame's centre (ndc 0,0) lands */
	float fov_scale;            /* x 75 degrees (the +0x31c factor, 1.0 measured) */
	float dist_scale;           /* the song's multiplier on |eye - target| and on the far plane (camera.md 2.5) */
	bool  dist_scale_on;        /* applied only in the 1:1 view, as the game applies it under that setting */
	float m[16];                /* MVP rows of the last render_cam_update_game */
	float fwd[4];               /* the view's depth row: fwd . (x, y, z, 1) = distance in front of the camera plane (= clip.w under the perspective); the near-plane test of every projection */
	RenderCamPose pose;         /* the pose it was built from */
	float dual_dist;            /* DualDist (docs/dual-screen.md 8.5): 1.0 = the game's own distance (inert) */
	float dual_pitch_deg;       /* DualPitch: 0 = the game's own elevation (inert) */
	float w_now;                /* clip.w of rail(now): the depth marker sizes are measured at (camera.md 3.3) */
	bool  game_ok;              /* m is valid for this frame */
} RenderCam;

/* The process-wide projection mode (default RENDER_PROJ_GAME).  Set from the
 * Camera key of wwp.cfg before the first frame; a change takes effect on the
 * next render_project. */
void render_project_set_mode(RenderProjMode mode);
RenderProjMode render_project_mode(void);
/* "fixed" -> RENDER_PROJ_FIXED, "game" -> RENDER_PROJ_GAME (case-insensitive,
 * surrounding blanks ignored); false and *out untouched otherwise. */
bool render_project_mode_parse(const char* text, RenderProjMode* out);

/* scale = 1, centre (0,0), origin (ox, oy); game camera: no track, the 1:1
 * view (render_cam_set_view_preset RENDER_VIEW_1_1), fov scale 1, game_ok
 * false. */
void render_cam_init(RenderCam* cam, float ox, float oy);

/* Centre the fixed view on a rail point (xyz as chart_rail_at fills it). */
void render_cam_center(RenderCam* cam, const float xyz[3]);

/* Project a rail point to game units: the fixed (x, z) view, or when the
 * mode is RENDER_PROJ_GAME and cam->game_ok, the game camera (NaN when the
 * point is nearer than the near plane or behind the camera). */
void render_project(const RenderCam* cam, float x, float y, float z, float* sx, float* sy);

/* Game units per world unit at a rail point under the game camera (the
 * fixed view: cam->scale in both), for scaling sprites with distance:
 * *ux across the screen, *uy down it (they differ only through the view
 * frame's two extents, camera.md 3.2).  0 when the point is not drawable
 * (nearer than the near plane), so the factor is bounded by the near plane:
 * at most |row 0| x view_w / 2 / RENDER_CAM_NEAR. */
void render_project_scale(const RenderCam* cam, float x, float y, float z, float* ux, float* uy);

/* A rail segment a->b projected and clipped against the near plane (view
 * depth RENDER_CAM_NEAR); out = {ax, ay, bx, by}.  False when nothing of it
 * is in front of the plane.  The fixed view never clips. */
bool render_project_segment(const RenderCam* cam, const float a[3], const float b[3], float out[4]);

/* -- the keyframe track -- */

/* Bind the chart's keyframes (time-sorted; the pointer must stay valid while
 * bound) and the song's distance multiplier (1.0 when unknown).  NULL / 0
 * selects the PROVISIONAL default track of render_cam_default_key(). */
void render_cam_set_track(RenderCam* cam, const RenderCamKey* keys, u32 count, float dist_scale);

/* The one keyframe used when a chart brings none (the corpus mode of every
 * field, tools/camfit.py stat: dist 20, yaw 0, elevation 120, target
 * offset (0, 0, 4), perspective; PROVISIONAL, camera.md 6). */
const RenderCamKey* render_cam_default_key(void);

/* A section-4 record as it sits in the chart (59 big-endian bytes,
 * chart-format.md 3.4) -> a keyframe.  Pure. */
void render_cam_key_from_s4(const u8 rec[59], RenderCamKey* out);

/* Read a .wcam sidecar into keys[0..max) (little-endian, this machine's
 * byte order on both the 3DS and the PC) and its distance multiplier into
 * *dist_scale (may be NULL; 1.0 when the header says 0).  Returns the count
 * read, 0 if the file is missing, malformed or empty. */
u32 render_cam_track_load(const char* path, RenderCamKey* keys, u32 max, float* dist_scale);

/* "<dir>/<stem>.wch" -> "<dir>/<stem>.wcam" (any other suffix: ".wcam" is
 * appended); false if it does not fit in `n` bytes. */
bool render_cam_track_path(const char* wch_path, char* out, size_t n);

/* -- the view: where the game's portrait frame lands on the field -- */

/* The Switch's "Gameplay Aspect Ratio" crops of the 9:16 frame (camera.md 3.2):
 * 9:16 shows the whole frame 405 units wide, 1:1 (the reference captures)
 * the central 720x720 of the frame scaled 720 wide, 16:9 the central band
 * of the frame scaled 1280 wide (UNVERIFIED against a capture).  1:1 also
 * turns the song's distance multiplier on (camera.md 2.5); the others turn
 * it off. */
typedef enum { RENDER_VIEW_9_16 = 0, RENDER_VIEW_1_1 = 1, RENDER_VIEW_16_9 = 2 } RenderViewPreset;
void render_cam_set_view_preset(RenderCam* cam, RenderViewPreset preset);

/* The frame explicitly: `w` x `h` game units (h = w * 16 / 9 for the game's
 * own geometry; any h is accepted for a two-screen field) centred on
 * (ox, oy). */
void render_cam_set_view(RenderCam* cam, float w, float h, float ox, float oy);

/* -- per frame -- */

/* Evaluate the game camera at `now_ms` on this rail and rebuild cam->m /
 * cam->pose / cam->w_now; sets cam->game_ok.  Returns game_ok.  The rail
 * must have >= 2 points (count as chart.rail_count).  now_ms below the first
 * keyframe uses the first keyframe (PROVISIONAL: the game indexes record -1
 * there, camera.md 6). */
bool render_cam_update_game(RenderCam* cam, const WchRail* rail, u32 count, s32 now_ms);

/* The pieces render_cam_update_game is made of, pure, for the PC tests: */

/* 0x50cd0: rail(t) by linear interpolation in time, clamped to the ends. */
void render_cam_rail_at(const WchRail* rail, u32 count, s32 t_ms, float out[3]);

/* 0x50e60: the camera pose at t under the keyframe track.  `interp` false
 * evaluates the keyframe in force without blending (the game's second
 * argument).  keys != NULL, key_count >= 1. */
void render_cam_pose_at(const RenderCamKey* keys, u32 key_count,
                        const WchRail* rail, u32 rail_count, s32 t_ms, bool interp,
                        RenderCamPose* out);

/* 0xa3260: the eye offset of a keyframe: dist * (cos(elev) sin(yaw), sin(elev), cos(elev) cos(yaw)). */
void render_cam_polar(float dist, float yaw_deg, float elev_deg, float out[3]);

/* The render round's dual camera offset (docs/dual-screen.md 8.7): in place,
 * the pose's eye and up are pitched `pitch_deg` about the look-at's -right
 * axis (the Rodrigues rotation of `v3_rotate_axis`, axis = -(forward x up)),
 * then the eye is pushed to `dist` x the target-eye distance.  `dist` 1 with
 * `pitch_deg` 0 is the identity.  render_cam_set_dual_offset stores the pair
 * on the camera (1.0 / 0 = inert, so `Dual = 0` is untouched);
 * render_cam_update_game applies it after the song multiplier and before the
 * MVP.  Both pure (render_cam_pose_offset) / a field write. */
void render_cam_pose_offset(RenderCamPose* pose, float dist, float pitch_deg);
void render_cam_set_dual_offset(RenderCam* cam, float dist, float pitch_deg);

/* The MVP rows (row-major, clip = M * (x, y, z, 1)) of a pose: the look-at of
 * 0xa2a50 (right = forward x up) times the perspective of 0xa24f0 (fovy =
 * 75 * fov_scale degrees, aspect 9/16, near 1, far 1000 * far_scale), or the
 * orthographic projection of 0x83790 when pose->persp is 0, a linear blend
 * between.  far_scale <= 1 means 1000 (0x8367c: only a multiplier above 1
 * stretches the far plane). */
#define RENDER_CAM_FOVY_DEG   75.0f      /* 0x835f0: const 0x4f6b00 */
#define RENDER_CAM_ASPECT     (9.0f / 16.0f)  /* the portrait frame: measured on the MVP, camera.md 3.1 */
#define RENDER_CAM_NEAR       1.0f       /* 0x835f0 */
#define RENDER_CAM_FAR        1000.0f    /* 0x835f0: const 0x4f6a84 */
void render_cam_mvp(const RenderCamPose* pose, float fov_scale, float far_scale, float m[16]);

/* clip = m * (x, y, z, 1): out = {x, y, z, w}. */
void render_cam_transform(const float m[16], float x, float y, float z, float out[4]);

/* --- the fixed view's scale --------------------------------------------- */

/* The scale that makes `arc_len` rail units span `fit_units` game units;
 * 0 when arc_len <= 0 (the caller falls back to its song average). */
float render_scale_for_fit(float arc_len, float fit_units);

/* True when (sx, sy) lies inside the field grown by `margin` on every side
 * (false for NaN). */
bool render_point_visible(float sx, float sy, float margin);

/* --- rail table helpers (chart-format.md 3.2; the table is time-ascending
 *     because RAIL_UNSORTED charts are refused, PLAN.md 2.1) --- */

/* Segment i with rail[i].time_ms <= t < rail[i+1].time_ms; 0 before the
 * rail, count-2 after it.  Binary search; count >= 2. */
u32 render_rail_seg_at(const WchRail* rail, u32 count, s32 t_ms);

/* Arc length from rail[0] to rail(t): rail[seg].cum_len + frac * seg_len,
 * frac the time fraction inside the segment (clamped to [0, 1]).
 * `seg` must be the segment of t (render_rail_seg_at). */
float render_rail_cum_len_at(const WchRail* rail, u32 count, u32 seg, s32 t_ms);

/* Arc length of the rail between t0 and t1 (>= 0; t0 <= t1 assumed, the
 * absolute value is returned otherwise).  Two segment searches. */
float render_rail_arc_len_between(const WchRail* rail, u32 count, s32 t0_ms, s32 t1_ms);

/* Arc length of the rail over the fit window [now - fit_ms/2, now + fit_ms/2],
 * with the window shifted (not shrunk) to stay inside the rail's time span,
 * so the automatic scale does not zoom during the pre-roll or at the end
 * (PLAN.md 1.3: game time starts at -520 ms).  A rail shorter than fit_ms
 * gives its whole length. */
float render_rail_arc_len_fit(const WchRail* rail, u32 count, s32 now, s32 fit_ms);

/* --- the visible windows (PLAN.md 3.1 rail row, 6.2 ceilings) --- */

/* The rail window of one frame.  Advances *first_seg monotonically to the
 * first segment that ends at or after now - lookback_ms (walks back only if
 * time went backwards), sets *last to the first point past now + lookahead_ms
 * (inclusive, so the crossing segment is drawn; capped at count-1) and
 * *stride to the point step that keeps the drawn lines <= max_segs (1 unless
 * the window is denser than the ceiling; sw_reality_* has 3,321 points).
 * Returns the number of lines the caller will draw: ceil(span / stride).
 * count >= 2, max_segs >= 1. */
u32 render_rail_window(const WchRail* rail, u32 count, s32 now, s32 lookback_ms, s32 lookahead_ms,
                       u32 max_segs, u32* first_seg, u32* last, u32* stride);

/* The time a note stops being interesting for the display: end_ms for a
 * sustained mark (WCH_CLS_SUSTAINED), its own time otherwise. */
s32 render_note_display_end(const WchNote* n);

/* The note scan front of one frame: advances *first monotonically past notes
 * whose display end is before t_back (a note that ended behind a still-running
 * hold is the caller's per-note skip), walks back if time went backwards. */
void render_note_window_front(const WchNote* notes, u32 count, s32 t_back, u32* first);

/* --- the slide arrow: theta, the game's projected screen angle (docs/marks.md 4) --- */

/* theta of a SLIDE / SLIDE HOLD mark -- the game's `mark+0x100` (func_4f4c0
 * 0x50a54..0x50b38): the screen angle, in degrees, of the mark's arrow
 * vector projected through the chart's own camera AT THE MARK'S TIME:
 *
 *   P     = rail(t)                                   0x4f874  (func_50cd0 at the mark's int time)
 *   D     = polar(fA, yaw fB, elev fC)                0x4f898  (sub_a3260: the camera's eye-offset routine, render_cam_polar)
 *   pose  = get_camera(t, interp = 1)                 0x50a84  (render_cam_pose_at; the per-song DISTANCE MULTIPLIER
 *                                                              of camera.md 2.5 is NOT applied: 0x50a98 -> 0x83890 directly)
 *   proj  = perspective(fov_scale = the literal 1.0)  0x50a9c  (render_cam_mvp)
 *   sA, sB = screen(P + D), screen(P)                 0x50ad0  (func_6d0e0: /|w|, x half_w + half_w, y half_h + half_h, y UP;
 *                                                              the game's frame is 9:16, so only the ratio 9 : 16 enters)
 *   theta = atan2(sA.x - sB.x, sA.y - sB.y) x 57.29578   0x50b20  (sub_a2e30 on (dx, dz, dy): atan2(d[0], d[2]))
 *
 * 0 = up the screen, 90 = right, clockwise -- the sector table of
 * game-rules.md 8.1 (sub_2430), which judge.c compares the stick against
 * and which render_arrow_dir draws.  Pure: `keys` is the chart's section-4
 * track (or render_cam_default_key(), count 1) and `n` any note record --
 * a section-3 note or a DUAL SLIDE partner from Chart.dual, each with its
 * own fA / fB / fC.  DATA: every one of the 36 + 57 arrows of Lemon HARD /
 * MASTER dumped from the port (docs/evidence/m7_port_slides_*.txt) is
 * reproduced to 0.05 degrees (tools/project_test.c).  The SLIDE HOLD branch
 * of func_4bbc0 for `small` >= 1 (mark+0x10c/+0x110, writers unread) is
 * not distinguished: PROVISIONAL, the same P / P + D. */
float render_project_arrow_theta(const RenderCamKey* keys, u32 key_count,
                                 const WchRail* rail, u32 rail_count, const WchNote* n);

/* Unit screen direction (y down) of an arrow at `deg` in the game's screen
 * convention (game-rules.md 8.1: 0 = up, 90 = right, clockwise) -- the one
 * place that turns theta into a screen vector. */
void render_arrow_dir(float deg, float* dx, float* dy);

/* The triangle of a slide arrow centred on (cx, cy): tip at `len` along the
 * direction, base `len`/2 behind it, half-width `half_w`.
 * out = {tip_x, tip_y, base0_x, base0_y, base1_x, base1_y}. */
void render_arrow_triangle(float cx, float cy, float deg, float len, float half_w, float out[6]);

/* --- M4 sprites --- */

/* The C2D_DrawParams.angle (radians) that turns a sprite whose art points
 * RIGHT (+x) along the unit screen direction (dx, dy), y down.  citro2d's
 * C2Di_RotatePoint is x' = x cos - y sin, y' = x sin + y cos (base.c), so
 * a positive angle turns clockwise ON SCREEN (the header's "counter-
 * clockwise" is the y-up reading); the angle is simply atan2(dy, dx). */
float render_sprite_angle(float dx, float dy);

/* render_sprite_angle of the arrow direction at `deg` (theta: 0 = up ->
 * -pi/2, +90 = right -> 0, -90 = left -> pi). */
float render_arrow_sprite_angle(float deg);

/* --- the stage track: section 0's way scalars and section 1 (docs/marks.md 1,
 *     docs/chart-sections.md 4) -- the <stem>.wstg sidecar of tools/wstg_export.py --- */

/* A section-1 record as the game keeps it (the +0 float of the 0x18-byte
 * runtime record at stage+0xb0; the other fields are the fog / tint tracks
 * of the 3D milestone): from `time_ms` the way is drawn `beats` beats ahead
 * of and behind the avatar.  8 bytes, little-endian, as the sidecar stores it. */
typedef struct {
	s32   time_ms;
	float beats;
} RenderStageKey;
#define RENDER_STAGEKEY_SIZE 8

/* What the way needs of section 0 (chart-format.md 3.0's tail; addresses in
 * marks.md 1): t1 = the lookahead in beats before the first section-1
 * record (stage+0x8c), t2 / t3 = the way-ahead / passed-way colours as the
 * chart packs them (0xRRGGBBAA, stage+0x90 / +0x94; WchNote.color's
 * packing, render_color_from_rgba), t0 = the first scalar (unused here). */
typedef struct {
	float t0, t1;
	u32   t2, t3;
	const RenderStageKey* keys;   /* section 1, time-sorted; NULL / 0 = none (61 of 797 charts have none) */
	u32   key_count;
} RenderStage;

/* The sidecar: header 32 bytes 'WSTG', u32 version, u32 count, u32 off
 * (32), f32 t0, f32 t1, u32 t2, u32 t3; then count x RenderStageKey. */
#define RENDER_WSTG_MAGIC    "WSTG"
#define RENDER_WSTG_VERSION  1u
#define RENDER_WSTG_HDR_SIZE 32u
#define RENDER_WSTG_MAX_KEYS 256u   /* corpus max 62 (sw_ourovoros_easy_1) */

/* The values of a chart without a sidecar: t1 = 8 beats (575 of 797 base
 * charts), t2 = cyan 0x00ffffff (740), t3 = white 0xffffffff (790), no
 * section-1 records.  STAT, tools/wstg_export.py. */
void render_stage_default(RenderStage* out);

/* Read a .wstg into keys[0..max) and *out (out->keys = keys, out->key_count
 * = the records read; a chart without section 1 has 0 and its t0..t3).
 * False -- with *out = the defaults -- when the file is missing, malformed,
 * of another version, unsorted or NaN. */
bool render_stage_track_load(const char* path, RenderStageKey* keys, u32 max, RenderStage* out);

/* "<dir>/<stem>.wch" -> "<dir>/<stem>.wstg"; false if it does not fit. */
bool render_stage_track_path(const char* wch_path, char* out, size_t n);

/* The lookahead in force at `now_ms` (0x6efb4..0x6effc): the last record
 * with time_ms <= now, else t1. */
float render_way_beats_at(const RenderStage* st, s32 now_ms);

/* --- the way window and its alpha (docs/marks.md 1.1, 1.3, 6) --- */

/* The two strips func_6e9e0 draws (0x6efa8..0x6f04c, 0x6f1d8..0x6f1f0):
 *   tq     = trunc(beat x (now / trunc(beat)))          the beat-quantisation quirk of 0x6f008..0x6f038
 *   ahead  : [now, min(tq + N x beat, song_end)]       0x6f044 adds s4 = N x beat itself (song_end = p0 x 1000)
 *   behind : [max(tq - max(N x beat, beat), 0), now]   0x6f1d8 subtracts s11 = the max of 0x6f028..0x6f02c
 * with N = beats (render_way_beats_at) and beat = the ms per beat in force
 * NOW (scene+0x28).  N = 0 (a section-1 record in 8 base songs) therefore
 * hides the way ahead and keeps one beat behind.  Times in ms; the ahead
 * end never precedes `now` (an empty strip, not a reversed one). */
typedef struct {
	s32 behind_from, behind_to;   /* the passed way: from the far end to the avatar */
	s32 ahead_from, ahead_to;     /* the way ahead: from the avatar to the far end */
} RenderWayWindow;
void render_way_window(float beats, float beat_ms, s32 now_ms, s32 song_end_ms, RenderWayWindow* out);

/* The beat pulse of the play scene (this+0x2c, 0x83dc4..0x83e1c): 1.0 on
 * every beat, 0.0 at every half beat, a triangle wave at the BPM:
 *   |((int)((now - t_bpm) / beat x 2000) mod 2000) - 1000| / 1000
 * `t_bpm_ms` is the time of the BPM record in force.  Negative time folds
 * as the C `%` does on the int (the game's own arithmetic). */
float render_beat_pulse(s32 now_ms, s32 t_bpm_ms, float beat_ms);

/* The way's alpha bytes (0x6f050..0x6f0f8): A = 0.4 + 0.6 x pulse,
 *   *a_now        = trunc(255 A)         at the avatar (both strips)
 *   *a_ahead_far  = trunc(0.5 x 255 A)   at the far end of the way ahead
 *   *a_behind_far = lerp(a_now, trunc(0.25 x 255 A), 0.4) = ~0.7 A at the far end of the passed way (0xa97d0, per byte)
 * The vertex shader lerps the two colours by the vertex's TIME fraction
 * (marks.md 1.2), so alpha at a vertex = lerp(a at the avatar, a at the far
 * end, |t_vertex - now| / span). */
void render_way_alpha(float pulse, u8* a_now, u8* a_ahead_far, u8* a_behind_far);

/* --- a mark's lifetime and its approach ring (docs/marks.md 2, 3) --- */

/* When a mark exists on screen (func_4f4c0 0x4fdc0..0x4fe58): from
 * `t - fD x beat` (fD = the note's own approach length in beats; never
 * before 0) to `window_end + 4 x beat`, where window_end is the judgement
 * window's end (t + 120, + 34 for a SLIDE, at retail settings, or the hold
 * end of a sustained mark -- the caller's number).  `beat_ms` is the ms per
 * beat AT THE MARK (0x4fa80). */
void render_mark_lifetime(const WchNote* n, float beat_ms, s32 window_end_ms, s32* appear_ms, s32* vanish_ms);

/* Alpha of a mark in its last 200 ms (0x73f2c..0x73f6c, 0x4f6be0 = 200):
 * min(1, (vanish - now) / 200), 1 before that, 0 after. */
float render_mark_fade_out(s32 now_ms, s32 vanish_ms);

/* The approach ring's radius in WORLD units (func_73990 0x754f0..0x75590):
 *   f = min(1, (end - now) / (2 (end - start)))      start / end = the judgement window (the hold end for a sustained mark)
 *   r = S (0.5 f + 0.11)                              S = TargetSize x item scale (1.5 on the reference save)
 * drawn while now < t and f > 0: returns 0 then. */
#define RENDER_RING_SIZE_TABLE_0 1.0f    /* .rodata 0x506ac4: TargetSize option 0 / 1 / 2 */
#define RENDER_RING_SIZE_TABLE_1 1.5f
#define RENDER_RING_SIZE_TABLE_2 2.0f
float render_ring_radius_world(s32 now_ms, s32 t_ms, s32 start_ms, s32 end_ms, float size_scale);

/* --- M4 hold ribbon (assets.md 2.3) --- */

/* Sample count for a ribbon from t0 to t1 ms: one point every `step_ms`
 * plus the two ends, at least 2, at most `max_pts`. */
u32 render_ribbon_samples(s32 t0_ms, s32 t1_ms, s32 step_ms, u32 max_pts);

/* The two edges of a strip of half-width `half_w` along the polyline
 * pts[n][2] (game units, y down), shifted `off` units to the polyline's
 * right-hand side (off = 0 centres it; a DUAL HOLD draws two bands at
 * +-off).  Each vertex is offset along the average normal of its two
 * segments (never a true miter, so a sharp bend narrows a little instead of
 * spiking); a zero-length segment reuses the previous tangent, a polyline
 * with no length at all points up.  left/right are n x 2 each.  n >= 2. */
void render_strip_edges(const float* pts, u32 n, float half_w, float off, float* left, float* right);

/* The same strip with `half_w` and `off` multiplied by k[i] at vertex i (the
 * game camera's game units per world unit at that rail point over the depth
 * the widths were measured at, render.c): a ribbon that narrows with
 * distance.  k == NULL is render_strip_edges. */
void render_strip_edges_scaled(const float* pts, u32 n, float half_w, float off, const float* k,
                               float* left, float* right);

/* Linear blend of two 0xAABBGGRR colours, per channel, f in [0, 1]. */
u32 render_color_lerp(u32 a, u32 b, float f);

/* --- M4 popups and HUD --- */

/* Alpha (0..1) of a judgement popup `age_ms` after its event: 1 for the
 * first `hold_ms` of `show_ms`, then linear to 0 at show_ms; 0 outside
 * [0, show_ms). */
float render_popup_alpha(s32 age_ms, s32 show_ms, s32 hold_ms);

/* The glyph sequence of the HUD score field "0,000,000" (assets.md 2.5,
 * the reference capture): the value capped at RENDER_SCORE_HUD_CAP, seven
 * digits zero-padded, a comma after the 1st and the 4th.  out[9] receives
 * RENDER_GLYPH_DIGIT(d) / RENDER_GLYPH_COMMA left to right; returns 9. */
#define RENDER_SCORE_HUD_CAP   999999u   /* game-rules.md 4.5: 0x713a0, 0x1769ac */
#define RENDER_SCORE_GLYPHS    9
#define RENDER_GLYPH_COMMA     10
#define RENDER_GLYPH_DIGIT(d)  ((u8)(d))
u32 render_score_glyphs(u32 value, u8 out[RENDER_SCORE_GLYPHS]);

#endif /* WWP_RENDER_PROJECT_H */
