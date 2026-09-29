/*
 * render_project.c -- implements the projection half of PLAN.md section 8
 * "render.h / render.c": PLAN.md 3.1's fixed orthographic (x, z) view
 * (centred on rail(now), z up, scaled so RENDER_FIT_MS of rail fits the
 * field), M6's game camera (docs/camera.md: the section-4 keyframe track
 * evaluated as 0x50e60 does, the look-at of 0xa2a50, the perspective of
 * 0x835f0 / 0xa24f0, the Switch's aspect crops), the arc-length helpers over
 * the .wch rail table (chart-format.md 3.2), plus the M4 sprite-side pieces
 * (PLAN.md 3.1 "M4+" column): the citro2d angle for the list-29 slide
 * arrow, the hold-ribbon strip edges (assets.md 2.3), the popup fade and
 * the HUD score glyphs (assets.md 2.5), and the fidelity round's rules
 * (docs/marks.md, 2026-09-20): theta -- the slide arrow's screen angle as
 * the game projects it (render_project_arrow_theta, checked against 93 of
 * the port's own values), the .wstg stage sidecar, the way's beat window /
 * pulse / alpha, a mark's lifetime and fade-out, the approach ring.  See
 * render_project.h for the conventions, camera.md for every address the
 * camera rests on and marks.md for those of the presentation rules.
 *
 * Portable: compiled by the 3DS build and by clang for tools/project_test.c.
 * Pure functions, no allocation; the projection mode is the one static.
 * Nothing here runs per frame beyond a few dozen flops
 * (render_cam_update_game: one keyframe search, two rail lookups, a
 * handful of vec3 ops and a 4x4 multiply).
 */
#include <math.h>
#include <stdio.h>
#include <string.h>
#include "render_project.h"

/* The field of PLAN.md 3.1 in game units (mirrors RENDER_GAME_W/H of
 * render.h without pulling the 3DS headers in). */
#define PROJ_FIELD_W 1280.0f
#define PROJ_FIELD_H 720.0f

#ifndef M_PI
#define M_PI 3.14159265358979323846
#endif
#define DEG2RAD ((float)(M_PI / 180.0))

/* ---- the projection mode ---------------------------------------------------- */

static RenderProjMode g_proj_mode = RENDER_PROJ_GAME;

void render_project_set_mode(RenderProjMode mode)
{
	g_proj_mode = (mode == RENDER_PROJ_FIXED) ? RENDER_PROJ_FIXED : RENDER_PROJ_GAME;
}

RenderProjMode render_project_mode(void)
{
	return g_proj_mode;
}

static int lower_ascii(int c) { return (c >= 'A' && c <= 'Z') ? c + ('a' - 'A') : c; }

/* token == word, ignoring case */
static bool word_is(const char* tok, size_t n, const char* word)
{
	size_t i;
	for (i = 0; i < n; i++) {
		if (!word[i] || lower_ascii((unsigned char)tok[i]) != word[i]) return false;
	}
	return word[n] == '\0';
}

bool render_project_mode_parse(const char* text, RenderProjMode* out)
{
	const char* e;
	size_t n;
	if (!text) return false;
	while (*text == ' ' || *text == '\t') text++;
	e = text;
	while (*e && *e != ' ' && *e != '\t' && *e != '\r' && *e != '\n') e++;
	n = (size_t)(e - text);
	while (*e == ' ' || *e == '\t' || *e == '\r' || *e == '\n') e++;
	if (*e || n == 0) return false;
	if (word_is(text, n, "fixed")) { *out = RENDER_PROJ_FIXED; return true; }
	if (word_is(text, n, "game"))  { *out = RENDER_PROJ_GAME;  return true; }
	return false;
}

/* ---- vec3 --------------------------------------------------------------------- */

static void v3_set(float o[3], float x, float y, float z) { o[0] = x; o[1] = y; o[2] = z; }
static void v3_copy(float o[3], const float a[3]) { o[0] = a[0]; o[1] = a[1]; o[2] = a[2]; }
static void v3_add(float o[3], const float a[3], const float b[3]) { o[0] = a[0] + b[0]; o[1] = a[1] + b[1]; o[2] = a[2] + b[2]; }
static void v3_sub(float o[3], const float a[3], const float b[3]) { o[0] = a[0] - b[0]; o[1] = a[1] - b[1]; o[2] = a[2] - b[2]; }
static void v3_scale(float o[3], const float a[3], float s) { o[0] = a[0] * s; o[1] = a[1] * s; o[2] = a[2] * s; }
static float v3_dot(const float a[3], const float b[3]) { return a[0] * b[0] + a[1] * b[1] + a[2] * b[2]; }
static void v3_cross(float o[3], const float a[3], const float b[3])
{
	float x = a[1] * b[2] - a[2] * b[1];
	float y = a[2] * b[0] - a[0] * b[2];
	float z = a[0] * b[1] - a[1] * b[0];
	o[0] = x; o[1] = y; o[2] = z;
}
static float v3_len(const float a[3]) { return sqrtf(v3_dot(a, a)); }
/* 0xa1300: scale to unit length; a zero vector stays zero */
static void v3_norm(float o[3])
{
	float l = v3_len(o);
	float s = (l > 0.0f) ? 1.0f / l : 0.0f;
	o[0] *= s; o[1] *= s; o[2] *= s;
}
static void v3_lerp(float o[3], const float a[3], const float b[3], float f)
{
	o[0] = a[0] + (b[0] - a[0]) * f;
	o[1] = a[1] + (b[1] - a[1]) * f;
	o[2] = a[2] + (b[2] - a[2]) * f;
}
/* Rodrigues: v rotated about the unit axis k by `rad` (the matrix 0xa1f50
 * builds and 0xa1450 applies). */
static void v3_rotate_axis(float o[3], const float v[3], const float k[3], float rad)
{
	float c = cosf(rad), s = sinf(rad), kv = v3_dot(k, v);
	float kxv[3];
	v3_cross(kxv, k, v);
	o[0] = v[0] * c + kxv[0] * s + k[0] * kv * (1.0f - c);
	o[1] = v[1] * c + kxv[1] * s + k[1] * kv * (1.0f - c);
	o[2] = v[2] * c + kxv[2] * s + k[2] * kv * (1.0f - c);
}

/* ---- the game camera (camera.md 2) ------------------------------------------- */

void render_cam_rail_at(const WchRail* rail, u32 count, s32 t_ms, float out[3])
{
	u32 seg;
	float t0, t1;
	if (count == 0) { v3_set(out, 0.0f, 0.0f, 0.0f); return; }
	if (count == 1 || t_ms <= (s32)rail[0].time_ms) { v3_set(out, rail[0].x, rail[0].y, rail[0].z); return; }
	if (t_ms >= (s32)rail[count - 1].time_ms) {
		v3_set(out, rail[count - 1].x, rail[count - 1].y, rail[count - 1].z);
		return;
	}
	/* 0x50cd0: the last point with time <= t, then p + (p' - p) * (t - t0) / (t1 - t0) */
	seg = render_rail_seg_at(rail, count, t_ms);
	t0 = (float)(s32)rail[seg].time_ms;
	t1 = (float)(s32)rail[seg + 1].time_ms;
	if (t1 > t0 && (float)t_ms > t0) {
		float f = ((float)t_ms - t0) / (t1 - t0);
		out[0] = rail[seg].x + (rail[seg + 1].x - rail[seg].x) * f;
		out[1] = rail[seg].y + (rail[seg + 1].y - rail[seg].y) * f;
		out[2] = rail[seg].z + (rail[seg + 1].z - rail[seg].z) * f;
	} else {
		v3_set(out, rail[seg].x, rail[seg].y, rail[seg].z);
	}
}

void render_cam_polar(float dist, float yaw_deg, float elev_deg, float out[3])
{
	/* 0xa3260: the quaternion R_y(yaw) * R_x(-elev) applied to (0, 0, dist)
	 * (camera.md 2.2); the third Euler angle is the record's +0x14 hole, 0 */
	float cy = cosf(yaw_deg * DEG2RAD), sy = sinf(yaw_deg * DEG2RAD);
	float ce = cosf(elev_deg * DEG2RAD), se = sinf(elev_deg * DEG2RAD);
	out[0] = dist * ce * sy;
	out[1] = dist * se;
	out[2] = dist * ce * cy;
}

/* 0xa2a60: the camera's up vector from its view direction -- world +Y
 * orthogonalised against the forward axis, (0, 0, 1) instead when the view
 * is vertical -- then rolled by `roll_deg` about the forward axis. */
static void cam_up(const float eye[3], const float target[3], float roll_deg, float up[3])
{
	float f[3], ref[3], r[3], tmp[3];
	v3_sub(f, target, eye);
	v3_norm(f);
	if (fabsf(f[0]) + fabsf(fabsf(f[1]) - 1.0f) + fabsf(f[2]) < 1e-4f) v3_set(ref, 0.0f, 0.0f, 1.0f);
	else v3_set(ref, 0.0f, 1.0f, 0.0f);
	v3_cross(r, f, ref);
	v3_norm(r);
	v3_cross(up, r, f);
	v3_norm(up);
	if (roll_deg != 0.0f) {
		v3_rotate_axis(tmp, up, f, roll_deg * DEG2RAD);
		v3_copy(up, tmp);
	}
}

/* 0x50e60's search: the last keyframe with time <= t.  The game returns -1
 * before the first keyframe and reads the record before the array;
 * PROVISIONAL: keyframe 0 (camera.md 6). */
static u32 key_index(const RenderCamKey* keys, u32 count, s32 t_ms)
{
	u32 lo, hi;
	if (count < 2 || t_ms < keys[0].time_ms) return 0;
	if (t_ms >= keys[count - 1].time_ms) return count - 1;
	lo = 0;
	hi = count - 1;                     /* keys[lo].t <= t < keys[hi].t */
	while (hi - lo > 1) {
		u32 mid = lo + (hi - lo) / 2;
		if (keys[mid].time_ms <= t_ms) lo = mid;
		else hi = mid;
	}
	return lo;
}

static void pose_at(const RenderCamKey* keys, u32 key_count, const WchRail* rail, u32 rail_count,
                    s32 t_ms, bool interp, u32 depth, RenderCamPose* out);

/* The mode switch at 0x51304 on one keyframe `k` (index i in the track). */
static void place(const RenderCamKey* keys, u32 key_count, const RenderCamKey* k, u32 i,
                  const WchRail* rail, u32 rail_count, s32 t_ms, u32 depth, RenderCamPose* out)
{
	float r[3], pol[3];
	u8 mode = k->place;
	if (mode == 2 && i < 2) mode = 0;            /* 0x51338: cmp w25, #2; b.lt */
	switch (mode) {
	default:
	case 0:  /* target follows the rail, eye on the polar offset */
		render_cam_rail_at(rail, rail_count, t_ms, r);
		v3_add(out->target, r, k->off);
		render_cam_polar(k->dist, k->yaw_deg, k->elev_deg, pol);
		v3_add(out->eye, out->target, pol);
		break;
	case 1:  /* the same, frozen at the keyframe's own time */
		render_cam_rail_at(rail, rail_count, keys[i].time_ms, r);
		v3_add(out->target, r, k->off);
		render_cam_polar(k->dist, k->yaw_deg, k->elev_deg, pol);
		v3_add(out->eye, out->target, pol);
		break;
	case 2:  /* hold whatever camera was in force one ms before this keyframe */
		if (depth < 8) {
			pose_at(keys, key_count, rail, rail_count, keys[i].time_ms - 1, false, depth + 1, out);
			return;                              /* 0xa2dd0 copies the whole pose: no up/persp recompute */
		}
		render_cam_rail_at(rail, rail_count, t_ms, r);
		v3_add(out->target, r, k->off);
		render_cam_polar(k->dist, k->yaw_deg, k->elev_deg, pol);
		v3_add(out->eye, out->target, pol);
		break;
	case 3:  /* target follows, eye fixed at the keyframe's rail point */
		render_cam_rail_at(rail, rail_count, t_ms, r);
		v3_add(out->target, r, k->off);
		render_cam_rail_at(rail, rail_count, keys[i].time_ms, r);
		render_cam_polar(k->dist, k->yaw_deg, k->elev_deg, pol);
		v3_add(out->eye, pol, r);
		break;
	case 4:  /* both absolute */
		v3_set(out->target, k->e[0], k->e[1], k->e[2]);
		v3_set(out->eye, k->e[3], k->e[4], k->e[5]);
		break;
	case 5:  /* target follows, eye absolute */
		render_cam_rail_at(rail, rail_count, t_ms, r);
		v3_add(out->target, r, k->off);
		v3_set(out->eye, k->e[3], k->e[4], k->e[5]);
		break;
	case 6:  /* target absolute, eye on the polar offset from the rail */
		render_cam_rail_at(rail, rail_count, t_ms, r);
		v3_set(out->target, k->e[0], k->e[1], k->e[2]);
		render_cam_polar(k->dist, k->yaw_deg, k->elev_deg, pol);
		v3_add(out->eye, pol, r);
		break;
	}
	/* 0x514d4: up from the view direction rolled by e6; persp from c */
	cam_up(out->eye, out->target, k->e[6], out->up);
	out->persp = k->persp ? 1.0f : 0.0f;
}

static void pose_at(const RenderCamKey* keys, u32 key_count, const WchRail* rail, u32 rail_count,
                    s32 t_ms, bool interp, u32 depth, RenderCamPose* out)
{
	u32 i = key_index(keys, key_count, t_ms);
	const RenderCamKey* k = &keys[i];
	const RenderCamKey* n = (i + 1 < key_count) ? &keys[i + 1] : NULL;
	RenderCamKey blend;

	if (interp && k->interp != 0 && n && k->time_ms < t_ms && n->time_ms > t_ms && depth < 8) {
		float frac = (float)(t_ms - k->time_ms) / (float)(n->time_ms - k->time_ms);
		if (k->interp == 1) {
			/* 0x50fc4-0x51174: the two keyframe cameras, each at ITS OWN time,
			 * blended linearly; up recomputed without roll first, then the
			 * blended roll applied about the blended view axis */
			RenderCamPose A, B;
			float roll = k->e[6] + (n->e[6] - k->e[6]) * frac, f[3], tmp[3];
			pose_at(keys, key_count, rail, rail_count, n->time_ms, true, depth + 1, &A);
			pose_at(keys, key_count, rail, rail_count, k->time_ms, true, depth + 1, &B);
			cam_up(A.eye, A.target, 0.0f, A.up);
			cam_up(B.eye, B.target, 0.0f, B.up);
			v3_lerp(out->eye, B.eye, A.eye, frac);
			v3_lerp(out->target, B.target, A.target, frac);
			v3_lerp(out->up, B.up, A.up, frac);
			v3_norm(out->up);
			out->persp = B.persp + (A.persp - B.persp) * frac;
			if (roll != 0.0f) {
				v3_sub(f, out->target, out->eye);
				v3_norm(f);
				v3_rotate_axis(tmp, out->up, f, roll * DEG2RAD);
				v3_copy(out->up, tmp);
			}
			return;
		}
		if (k->interp == 2) {
			/* 0x51178-0x51300: the record's numbers interpolated, then the
			 * placement runs on rail(t) with them; a, b, c are keyframe i's */
			int j;
			blend = *k;
			blend.dist = k->dist + (n->dist - k->dist) * frac;
			blend.yaw_deg = k->yaw_deg + (n->yaw_deg - k->yaw_deg) * frac;
			blend.elev_deg = k->elev_deg + (n->elev_deg - k->elev_deg) * frac;
			v3_lerp(blend.off, k->off, n->off, frac);
			for (j = 0; j < 7; j++) blend.e[j] = k->e[j] + (n->e[j] - k->e[j]) * frac;
			k = &blend;
		}
	}
	place(keys, key_count, k, i, rail, rail_count, t_ms, depth, out);
}

void render_cam_pose_at(const RenderCamKey* keys, u32 key_count,
                        const WchRail* rail, u32 rail_count, s32 t_ms, bool interp,
                        RenderCamPose* out)
{
	pose_at(keys, key_count, rail, rail_count, t_ms, interp, 0, out);
}

/* ---- matrices (row-major, clip = M * p) --------------------------------------- */

static void mat_mul(float o[16], const float a[16], const float b[16])
{
	float r[16];
	int i, j, k;
	for (i = 0; i < 4; i++)
		for (j = 0; j < 4; j++) {
			float s = 0.0f;
			for (k = 0; k < 4; k++) s += a[i * 4 + k] * b[k * 4 + j];
			r[i * 4 + j] = s;
		}
	memcpy(o, r, sizeof r);
}

/* 0xa2a50 as the port receives it (camera.md 3.1): right = forward x up,
 * up' = right x forward, rows (right, up', -forward) and the eye folded in. */
static void mat_look_at(float m[16], const float eye[3], const float target[3], const float up[3])
{
	float f[3], r[3], u[3];
	v3_sub(f, target, eye);
	v3_norm(f);
	v3_cross(r, f, up);
	v3_norm(r);
	v3_cross(u, r, f);
	m[0] = r[0];  m[1] = r[1];  m[2] = r[2];  m[3] = -v3_dot(r, eye);
	m[4] = u[0];  m[5] = u[1];  m[6] = u[2];  m[7] = -v3_dot(u, eye);
	m[8] = -f[0]; m[9] = -f[1]; m[10] = -f[2]; m[11] = v3_dot(f, eye);
	m[12] = 0.0f; m[13] = 0.0f; m[14] = 0.0f; m[15] = 1.0f;
}

/* 0xa24f0: the GL-style perspective (z in [-1, 1]; the port's z remap is
 * D3D's business and does not touch the x / y this module uses). */
static void mat_perspective(float m[16], float fovy_deg, float aspect, float n, float f)
{
	float ct = 1.0f / tanf(fovy_deg * 0.5f * DEG2RAD);
	memset(m, 0, 16 * sizeof(float));
	m[0] = ct / aspect;
	m[5] = ct;
	m[10] = -(f + n) / (f - n);
	m[11] = -2.0f * f * n / (f - n);
	m[14] = -1.0f;
}

/* 0x83790: the orthographic projection whose window at the target's depth
 * matches the perspective's (half-height = |eye - target| * tan(fovy / 2)). */
static void mat_ortho_like(float m[16], float fovy_deg, float aspect, float n, float f, float dist)
{
	float hh = dist * tanf(fovy_deg * 0.5f * DEG2RAD), hw = hh * aspect;
	memset(m, 0, 16 * sizeof(float));
	m[0] = (hw > 0.0f) ? 1.0f / hw : 0.0f;
	m[5] = (hh > 0.0f) ? 1.0f / hh : 0.0f;
	m[10] = -2.0f / (f - n);
	m[11] = -(f + n) / (f - n);
	m[15] = 1.0f;
}

void render_cam_mvp(const RenderCamPose* pose, float fov_scale, float far_scale, float m[16])
{
	float v[16], p[16];
	float fovy = RENDER_CAM_FOVY_DEG * (fov_scale > 0.0f ? fov_scale : 1.0f);
	float far = RENDER_CAM_FAR * (far_scale > 1.0f ? far_scale : 1.0f);
	mat_look_at(v, pose->eye, pose->target, pose->up);
	if (pose->persp >= 1.0f) {
		mat_perspective(p, fovy, RENDER_CAM_ASPECT, RENDER_CAM_NEAR, far);
	} else {
		float d[3], o[16];
		v3_sub(d, pose->eye, pose->target);
		mat_ortho_like(o, fovy, RENDER_CAM_ASPECT, RENDER_CAM_NEAR, far, v3_len(d));
		if (pose->persp <= 0.0f) {
			memcpy(p, o, sizeof p);
		} else {
			/* 0x83890 blends the two with weight persp^3 through a matrix
			 * interpolation this module has not read (0xa1c40/0xa1b20/0xa1b50);
			 * PROVISIONAL: a linear blend of the entries with that weight */
			float w = pose->persp * pose->persp * pose->persp, q[16];
			int i;
			mat_perspective(q, fovy, RENDER_CAM_ASPECT, RENDER_CAM_NEAR, far);
			for (i = 0; i < 16; i++) p[i] = o[i] + (q[i] - o[i]) * w;
		}
	}
	mat_mul(m, p, v);
}

void render_cam_transform(const float m[16], float x, float y, float z, float out[4])
{
	int i;
	for (i = 0; i < 4; i++) out[i] = m[i * 4] * x + m[i * 4 + 1] * y + m[i * 4 + 2] * z + m[i * 4 + 3];
}

/* ---- the keyframe track -------------------------------------------------------- */

/* the sidecar is read straight into the struct: its layout must be the
 * file's (C99 has no _Static_assert; a negative array size is the check) */
typedef char render_camkey_size_check[(sizeof(RenderCamKey) == RENDER_CAMKEY_SIZE) ? 1 : -1];

/* PROVISIONAL default (camera.md 6): the corpus mode of each field over the
 * 793 distinct base-game charts (tools/camfit.py stat: dist 20 x9961, yaw 0
 * x19971, elevation 120 x6977, offset (0, 0, 4) x11818, perspective x45431). */
static const RenderCamKey k_default_key = {
	0, 0, 0, 1, 0,
	20.0f, 0.0f, 120.0f,
	{ 0.0f, 0.0f, 4.0f },
	{ 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f }
};

const RenderCamKey* render_cam_default_key(void)
{
	return &k_default_key;
}

void render_cam_set_track(RenderCam* cam, const RenderCamKey* keys, u32 count, float dist_scale)
{
	if (keys && count) { cam->keys = keys; cam->key_count = count; }
	else { cam->keys = NULL; cam->key_count = 0; }
	cam->dist_scale = (dist_scale > 0.0f) ? dist_scale : 1.0f;
	cam->game_ok = false;
}

static u32 be_u32(const u8* p) { return ((u32)p[0] << 24) | ((u32)p[1] << 16) | ((u32)p[2] << 8) | (u32)p[3]; }
static u32 le_u32(const u8* p) { return (u32)p[0] | ((u32)p[1] << 8) | ((u32)p[2] << 16) | ((u32)p[3] << 24); }
static float be_f32(const u8* p)
{
	u32 u = be_u32(p);
	float f;
	memcpy(&f, &u, 4);
	return f;
}

void render_cam_key_from_s4(const u8 rec[59], RenderCamKey* out)
{
	/* chart-format.md 3.4: u32 time; u8 a; u8 b; f32 x0,y0,z0; f32 x1,y1,z1; u8 c; f32 e0..e6 */
	int i;
	out->time_ms = (s32)be_u32(rec);
	out->place = rec[4];
	out->interp = rec[5];
	out->dist = be_f32(rec + 6);
	out->yaw_deg = be_f32(rec + 10);
	out->elev_deg = be_f32(rec + 14);
	out->off[0] = be_f32(rec + 18);
	out->off[1] = be_f32(rec + 22);
	out->off[2] = be_f32(rec + 26);
	out->persp = rec[30];
	out->pad = 0;
	for (i = 0; i < 7; i++) out->e[i] = be_f32(rec + 31 + i * 4);
}

u32 render_cam_track_load(const char* path, RenderCamKey* keys, u32 max, float* dist_scale)
{
	FILE* f;
	u8 hdr[16];
	u32 count, got, i;
	if (dist_scale) *dist_scale = 1.0f;
	if (!path || !keys || !max) return 0;
	f = fopen(path, "rb");
	if (!f) return 0;
	if (fread(hdr, 1, sizeof hdr, f) != sizeof hdr || memcmp(hdr, RENDER_WCAM_MAGIC, 4) != 0 ||
	    le_u32(hdr + 4) != RENDER_WCAM_VERSION) {
		fclose(f);
		return 0;
	}
	count = le_u32(hdr + 8);
	if (dist_scale) {
		u32 u = le_u32(hdr + 12);
		float sc;
		memcpy(&sc, &u, 4);
		*dist_scale = (sc > 0.0f && sc == sc) ? sc : 1.0f;
	}
	if (count == 0 || count > RENDER_WCAM_MAX_KEYS) { fclose(f); return 0; }
	if (count > max) count = max;
	got = (u32)fread(keys, RENDER_CAMKEY_SIZE, count, f);
	fclose(f);
	if (got != count) return 0;
	/* the track must be time-sorted for the search; refuse one that is not */
	for (i = 1; i < got; i++) if (keys[i].time_ms < keys[i - 1].time_ms) return 0;
	return got;
}

bool render_cam_track_path(const char* wch_path, char* out, size_t n)
{
	size_t len, base;
	if (!wch_path || !out || n == 0) return false;
	len = strlen(wch_path);
	base = (len >= 4 && strcmp(wch_path + len - 4, ".wch") == 0) ? len - 4 : len;
	if (base + 5 + 1 > n) return false;
	memcpy(out, wch_path, base);
	memcpy(out + base, ".wcam", 6);
	return true;
}

/* ---- the view ------------------------------------------------------------------- */

void render_cam_set_view(RenderCam* cam, float w, float h, float ox, float oy)
{
	cam->view_w = w;
	cam->view_h = h;
	cam->view_ox = ox;
	cam->view_oy = oy;
}

void render_cam_set_view_preset(RenderCam* cam, RenderViewPreset preset)
{
	/* the 9:16 frame scaled to the chosen width and centred on the field
	 * (camera.md 3.2: 9:16 = 405 wide, 1:1 = 720 wide cropped to 720 tall,
	 * 16:9 = 1280 wide cropped -- the last unverified) */
	float w = (preset == RENDER_VIEW_9_16) ? PROJ_FIELD_H * 9.0f / 16.0f
	        : (preset == RENDER_VIEW_16_9) ? PROJ_FIELD_W : PROJ_FIELD_H;
	render_cam_set_view(cam, w, w * 16.0f / 9.0f, PROJ_FIELD_W * 0.5f, PROJ_FIELD_H * 0.5f);
	/* 0x62104-0x62128: the song's distance multiplier applies when the
	 * settings byte at +0x34 is 1 -- the reference save's state, whose
	 * Gameplay Aspect Ratio is 1:1 (camera.md 2.5) */
	cam->dist_scale_on = (preset == RENDER_VIEW_1_1);
}

/* ---- per frame ------------------------------------------------------------------ */

void render_cam_pose_offset(RenderCamPose* pose, float dist, float pitch_deg)
{
	float f[3], r[3], k[3], d[3], up[3], tmp[3];
	/* f = normalize(target - eye); r = normalize(f x up): the look-at's
	 * right, mat_look_at row 0 (docs/dual-screen.md 8.7). */
	v3_sub(f, pose->target, pose->eye);
	v3_norm(f);
	v3_cross(r, f, pose->up);
	v3_norm(r);
	/* the rotation axis is -r: with +r the same pitch LOWERS the eye
	 * (the tool's first attempt; camera.md 3.1's right points along -x of
	 * the game's polar frame). */
	v3_scale(k, r, -1.0f);
	/* d = rotate(eye - target, -r, pitch); up = rotate(up, -r, pitch);
	 * eye = target + d x dist.  k . d = k . up = 0 (both lie in the
	 * look-at's screen plane). */
	v3_sub(d, pose->eye, pose->target);
	v3_rotate_axis(tmp, d, k, pitch_deg * DEG2RAD);
	v3_copy(d, tmp);
	v3_rotate_axis(tmp, pose->up, k, pitch_deg * DEG2RAD);
	v3_norm(tmp);
	v3_copy(up, tmp);
	v3_scale(d, d, dist);
	v3_add(pose->eye, pose->target, d);
	v3_copy(pose->up, up);
}

void render_cam_set_dual_offset(RenderCam* cam, float dist, float pitch_deg)
{
	cam->dual_dist = dist;
	cam->dual_pitch_deg = pitch_deg;
}

bool render_cam_update_game(RenderCam* cam, const WchRail* rail, u32 count, s32 now_ms)
{
	const RenderCamKey* keys = cam->keys ? cam->keys : &k_default_key;
	u32 n = cam->keys ? cam->key_count : 1u;
	float r[3], clip[4];
	float scale = (cam->dist_scale_on && cam->dist_scale > 0.0f) ? cam->dist_scale : 1.0f;
	if (!rail || count < 2 || n == 0) { cam->game_ok = false; return false; }
	render_cam_pose_at(keys, n, rail, count, now_ms, true, &cam->pose);
	if (scale != 1.0f) {
		/* 0x83f18-0x83f70: eye = target + (eye - target) * scale */
		float d[3];
		v3_sub(d, cam->pose.eye, cam->pose.target);
		v3_scale(d, d, scale);
		v3_add(cam->pose.eye, cam->pose.target, d);
	}
	/* the render round's dual camera offset (docs/dual-screen.md 8.7):
	 * inert at its 1.0 / 0 defaults, so Dual = 0 is untouched */
	if (cam->dual_dist > 0.0f && (cam->dual_dist != 1.0f || cam->dual_pitch_deg != 0.0f))
		render_cam_pose_offset(&cam->pose, cam->dual_dist, cam->dual_pitch_deg);
	render_cam_mvp(&cam->pose, cam->fov_scale, scale, cam->m);
	{
		/* the depth row for the near-plane test (render_project.h): the
		 * look-at's forward axis and its offset, the same arithmetic as
		 * mat_look_at row 2, so under the perspective it equals clip.w */
		float f[3];
		v3_sub(f, cam->pose.target, cam->pose.eye);
		v3_norm(f);
		cam->fwd[0] = f[0];
		cam->fwd[1] = f[1];
		cam->fwd[2] = f[2];
		cam->fwd[3] = -v3_dot(f, cam->pose.eye);
	}
	render_cam_rail_at(rail, count, now_ms, r);
	render_cam_transform(cam->m, r[0], r[1], r[2], clip);
	cam->w_now = clip[3];
	cam->game_ok = true;
	return true;
}

/* ---- the fixed view and the shared entry points ----------------------------------- */

void render_cam_init(RenderCam* cam, float ox, float oy)
{
	memset(cam, 0, sizeof *cam);
	cam->cx = 0.0f;
	cam->cz = 0.0f;
	cam->scale = 1.0f;
	cam->ox = ox;
	cam->oy = oy;
	cam->keys = NULL;
	cam->key_count = 0;
	cam->fov_scale = 1.0f;
	cam->dist_scale = 1.0f;
	cam->dual_dist = 1.0f;          /* the render round's DualDist: inert */
	cam->dual_pitch_deg = 0.0f;     /* DualPitch: inert */
	cam->game_ok = false;
	render_cam_set_view_preset(cam, RENDER_VIEW_1_1);
}

void render_cam_center(RenderCam* cam, const float xyz[3])
{
	cam->cx = xyz[0];
	cam->cz = xyz[2];
}

static bool use_game(const RenderCam* cam)
{
	return g_proj_mode == RENDER_PROJ_GAME && cam->game_ok;
}

/* View depth of a world point: its distance in front of the camera plane
 * (cam->fwd, render_cam_update_game).  Under the perspective this is clip.w
 * to the bit; under the orthographic projection clip.w is 1 for every point
 * and only this says which side of the camera the point is on. */
static float cam_depth(const RenderCam* cam, float x, float y, float z)
{
	return cam->fwd[0] * x + cam->fwd[1] * y + cam->fwd[2] * z + cam->fwd[3];
}

/* The game's GPU clips at the near plane (0x835f0 near = 1: z_clip = -w
 * there, GL range), so nothing nearer is ever drawn; false for NaN too. */
static bool cam_in_front(const RenderCam* cam, float x, float y, float z)
{
	return cam_depth(cam, x, y, z) >= RENDER_CAM_NEAR;
}

void render_project(const RenderCam* cam, float x, float y, float z, float* sx, float* sy)
{
	if (use_game(cam)) {
		float c[4];
		if (!cam_in_front(cam, x, y, z)) {       /* nearer than the near plane, behind the camera, or NaN: not drawable */
			*sx = NAN;
			*sy = NAN;
			return;
		}
		render_cam_transform(cam->m, x, y, z, c);   /* c[3] >= ~1: the perspective's w is the depth, the orthographic's 1 */
		*sx = cam->view_ox + (c[0] / c[3]) * (cam->view_w * 0.5f);
		*sy = cam->view_oy - (c[1] / c[3]) * (cam->view_h * 0.5f);
		return;
	}
	(void)y;   /* orthographic on the (x, z) plane: the rail's y is not shown */
	*sx = cam->ox + (x - cam->cx) * cam->scale;
	*sy = cam->oy - (z - cam->cz) * cam->scale;
}

void render_project_scale(const RenderCam* cam, float x, float y, float z, float* ux, float* uy)
{
	if (use_game(cam)) {
		/* a unit step along the camera's right axis moves clip.x by |m row 0|
		 * and the screen by that times view_w / 2 / w (camera.md 3.3); the
		 * same on the up axis with row 1 and view_h */
		float c[4], rx, ry;
		if (!cam_in_front(cam, x, y, z)) { *ux = 0.0f; *uy = 0.0f; return; }
		render_cam_transform(cam->m, x, y, z, c);
		rx = sqrtf(cam->m[0] * cam->m[0] + cam->m[1] * cam->m[1] + cam->m[2] * cam->m[2]);
		ry = sqrtf(cam->m[4] * cam->m[4] + cam->m[5] * cam->m[5] + cam->m[6] * cam->m[6]);
		*ux = rx * (cam->view_w * 0.5f) / c[3];
		*uy = ry * (cam->view_h * 0.5f) / c[3];
		return;
	}
	(void)x; (void)y; (void)z;
	*ux = cam->scale;
	*uy = cam->scale;
}

bool render_project_segment(const RenderCam* cam, const float a[3], const float b[3], float out[4])
{
	float da, db, pa[3], pb[3];
	bool fa, fb;
	if (!use_game(cam)) {
		render_project(cam, a[0], a[1], a[2], &out[0], &out[1]);
		render_project(cam, b[0], b[1], b[2], &out[2], &out[3]);
		return true;
	}
	da = cam_depth(cam, a[0], a[1], a[2]);
	db = cam_depth(cam, b[0], b[1], b[2]);
	fa = da >= RENDER_CAM_NEAR;
	fb = db >= RENDER_CAM_NEAR;
	if (!fa && !fb) return false;                 /* wholly nearer than the near plane (or NaN) */
	v3_copy(pa, a);
	v3_copy(pb, b);
	if (!fa || !fb) {
		/* the depth is affine in the world point, so the crossing is a
		 * linear split; the cut lands a hair (0.1 % of a unit) in front of
		 * the plane so its own depth test passes after the lerp's rounding;
		 * f clamped so the cut never leaves the segment */
		float f = (RENDER_CAM_NEAR * 1.001f - da) / (db - da);
		float cut[3];
		if (!(f >= 0.0f)) f = 0.0f;
		if (f > 1.0f) f = 1.0f;
		v3_lerp(cut, a, b, f);
		if (!fa) v3_copy(pa, cut);
		else v3_copy(pb, cut);
	}
	render_project(cam, pa[0], pa[1], pa[2], &out[0], &out[1]);
	render_project(cam, pb[0], pb[1], pb[2], &out[2], &out[3]);
	return out[0] == out[0] && out[2] == out[2];
}

float render_scale_for_fit(float arc_len, float fit_units)
{
	if (!(arc_len > 0.0f)) return 0.0f;      /* also catches NaN */
	return fit_units / arc_len;
}

bool render_point_visible(float sx, float sy, float margin)
{
	return sx >= -margin && sx <= PROJ_FIELD_W + margin &&
	       sy >= -margin && sy <= PROJ_FIELD_H + margin;
}

/* ---- rail table --------------------------------------------------------- */

u32 render_rail_seg_at(const WchRail* rail, u32 count, s32 t_ms)
{
	u32 lo, hi;
	if (count < 2) return 0;
	if (t_ms < (s32)rail[0].time_ms) return 0;
	if (t_ms >= (s32)rail[count - 1].time_ms) return count - 2;
	/* invariant: rail[lo].t <= t < rail[hi].t */
	lo = 0;
	hi = count - 1;
	while (hi - lo > 1) {
		u32 mid = lo + (hi - lo) / 2;
		if ((s32)rail[mid].time_ms <= t_ms) lo = mid;
		else hi = mid;
	}
	return lo;
}

float render_rail_cum_len_at(const WchRail* rail, u32 count, u32 seg, s32 t_ms)
{
	float t0, t1, frac;
	if (count < 2) return 0.0f;
	if (seg > count - 2) seg = count - 2;
	t0 = (float)(s32)rail[seg].time_ms;
	t1 = (float)(s32)rail[seg + 1].time_ms;
	if (t1 > t0) {
		frac = ((float)t_ms - t0) / (t1 - t0);
		if (frac < 0.0f) frac = 0.0f;
		if (frac > 1.0f) frac = 1.0f;
	} else {
		frac = (t_ms >= (s32)rail[seg + 1].time_ms) ? 1.0f : 0.0f;
	}
	return rail[seg].cum_len + frac * rail[seg].seg_len;
}

float render_rail_arc_len_between(const WchRail* rail, u32 count, s32 t0_ms, s32 t1_ms)
{
	float a, b;
	if (count < 2) return 0.0f;
	a = render_rail_cum_len_at(rail, count, render_rail_seg_at(rail, count, t0_ms), t0_ms);
	b = render_rail_cum_len_at(rail, count, render_rail_seg_at(rail, count, t1_ms), t1_ms);
	return fabsf(b - a);
}

float render_rail_arc_len_fit(const WchRail* rail, u32 count, s32 now, s32 fit_ms)
{
	s32 t0, t1, r0, r1;
	if (count < 2) return 0.0f;
	r0 = (s32)rail[0].time_ms;
	r1 = (s32)rail[count - 1].time_ms;
	t0 = now - fit_ms / 2;
	t1 = t0 + fit_ms;
	if (t1 > r1) { t0 -= t1 - r1; t1 = r1; }      /* shift back inside the end ... */
	if (t0 < r0) { t1 += r0 - t0; t0 = r0; }      /* ... then forward inside the start (start wins on a short rail) */
	if (t1 > r1) t1 = r1;
	return render_rail_arc_len_between(rail, count, t0, t1);
}

/* ---- visible windows ------------------------------------------------------- */

u32 render_rail_window(const WchRail* rail, u32 count, s32 now, s32 lookback_ms, s32 lookahead_ms,
                       u32 max_segs, u32* first_seg, u32* last, u32* stride)
{
	const s32 t_back = now - lookback_ms;
	const s32 t_ahead = now + lookahead_ms;
	u32 f = *first_seg, l, span, st;
	if (count < 2) { *last = *first_seg; *stride = 1; return 0; }
	if (f > count - 2) f = count - 2;
	if (max_segs < 1) max_segs = 1;
	/* left edge: first segment whose end is still inside the window */
	while (f + 1 < count - 1 && (s32)rail[f + 1].time_ms < t_back) f++;
	while (f > 0 && (s32)rail[f].time_ms > t_back) f--;            /* time went backwards */
	/* right edge: first point past t_ahead, inclusive, capped */
	l = f + 1;
	while (l < count - 1 && (s32)rail[l].time_ms <= t_ahead) l++;
	span = l - f;
	st = (span + max_segs - 1) / max_segs;
	if (st < 1) st = 1;
	*first_seg = f;
	*last = l;
	*stride = st;
	return (span + st - 1) / st;
}

s32 render_note_display_end(const WchNote* n)
{
	return (n->cls & WCH_CLS_SUSTAINED) ? (s32)n->end_ms : (s32)n->time_ms;
}

void render_note_window_front(const WchNote* notes, u32 count, s32 t_back, u32* first)
{
	u32 f = *first;
	if (f > count) f = count;
	while (f < count && render_note_display_end(&notes[f]) < t_back) f++;
	while (f > 0 && render_note_display_end(&notes[f - 1]) >= t_back) f--;   /* time went backwards */
	*first = f;
}

/* ---- slide arrow ---------------------------------------------------------- */

float render_project_arrow_theta(const RenderCamKey* keys, u32 key_count,
                                 const WchRail* rail, u32 rail_count, const WchNote* n)
{
	RenderCamPose pose;
	float m[16], P[3], D[3], A[3], ca[4], cb[4], wa, wb, dx, dy;
	if (!keys || key_count == 0) { keys = &k_default_key; key_count = 1; }
	/* 0x4f874: P = rail(t) at the mark's int time (mark+0xdc); 0x4f898: D =
	 * sub_a3260(&(fB, fC, 0), fA) (mark+0xe8) -- the eye-offset routine, so
	 * fB is the yaw and fC the elevation of the arrow vector of length fA */
	render_cam_rail_at(rail, rail_count, (s32)n->time_ms, P);
	render_cam_polar(n->fA, n->fB_deg, n->fC_deg, D);
	v3_add(A, P, D);
	/* 0x50a84..0x50a98: get_camera(stage, (int)t, interp = 1) at the MARK's
	 * time, straight into 0x83890 (fov scale = the literal 1.0, 0x50a9c) and
	 * the look-at 0xa2a50: no distance multiplier, no play-scene state */
	render_cam_pose_at(keys, key_count, rail, rail_count, (s32)n->time_ms, true, &pose);
	render_cam_mvp(&pose, 1.0f, 1.0f, m);
	/* 0x50ab8..0x50af8: func_4bbc0(s0 = 1.0) hands (P + D, P) to func_6d0e0,
	 * which divides by |w| and maps to the 9:16 screen with y UP (x half_w +
	 * half_w, y half_h + half_h); only the 9 : 16 ratio survives the
	 * difference */
	render_cam_transform(m, A[0], A[1], A[2], ca);
	render_cam_transform(m, P[0], P[1], P[2], cb);
	wa = fabsf(ca[3]);
	wb = fabsf(cb[3]);
	if (!(wa > 1e-12f) || !(wb > 1e-12f)) return 0.0f;      /* at the eye: the game would divide by ~0 too */
	dx = (ca[0] / wa - cb[0] / wb) * 9.0f;
	dy = (ca[1] / wa - cb[1] / wb) * 16.0f;
	/* 0x50afc..0x50b20: d = (dx, dz, dy); sub_a2e30 normalises it (the
	 * scale cancels in atan2) and returns atan2f(d[0], d[2]) = atan2(dx, dy)
	 * in degrees (0x4f6ce8 = 57.29578): 0 = up, 90 = right.  Its d[0] == 0
	 * branch (0xa2ea4 `fcmp s9, #0.0; b.eq 0xa2f04`) never calls atan2f:
	 * 0xa2f04..0xa2f10 gives 180 (0x4f6b74) for d[2] < 0 and 0 (0xa2f3c)
	 * otherwise -- fcmp reads -0.0 as 0, so (-0, -0) is 0, where atan2f
	 * would say -180.  gcplay.py slide_theta_deg has the same branch. */
	if (dx != dx || dy != dy) return 0.0f;
	if (dx == 0.0f) return dy < 0.0f ? 180.0f : 0.0f;
	return atan2f(dx, dy) * 57.29578f;
}

/* The game's screen convention (game-rules.md 8.1: the sector table of
 * sub_2430 reads 0 as up and 90 as right, clockwise; theta is atan2(dx, dy)
 * with y up).  The one place that turns an angle into a screen vector. */
static void arrow_dir_screen(float deg, float* dx, float* dy)
{
	float rad = deg * (float)(M_PI / 180.0);
	/* screen y is down: "up" is (0, -1); rotating clockwise on screen by
	 * theta maps up to (sin theta, -cos theta) */
	*dx = sinf(rad);
	*dy = -cosf(rad);
}

void render_arrow_dir(float deg, float* dx, float* dy)
{
	arrow_dir_screen(deg, dx, dy);
}

void render_arrow_triangle(float cx, float cy, float deg, float len, float half_w, float out[6])
{
	float dx, dy, px, py, bx, by;
	arrow_dir_screen(deg, &dx, &dy);
	/* perpendicular (clockwise of the direction on a y-down screen) */
	px = -dy;
	py = dx;
	out[0] = cx + dx * len;               /* tip */
	out[1] = cy + dy * len;
	bx = cx - dx * (len * 0.5f);          /* base centre, half a length behind */
	by = cy - dy * (len * 0.5f);
	out[2] = bx + px * half_w;
	out[3] = by + py * half_w;
	out[4] = bx - px * half_w;
	out[5] = by - py * half_w;
}

/* ---- M4 sprites ------------------------------------------------------------ */

float render_sprite_angle(float dx, float dy)
{
	/* C2Di_RotatePoint (citro2d base.c): x' = x cos - y sin, y' = x sin + y cos,
	 * so the right-pointing unit vector (1, 0) lands on (cos a, sin a) and the
	 * angle that reaches (dx, dy) is atan2(dy, dx) -- clockwise on a y-down
	 * screen for positive a. */
	return atan2f(dy, dx);
}

float render_arrow_sprite_angle(float deg)
{
	float dx, dy;
	arrow_dir_screen(deg, &dx, &dy);
	return render_sprite_angle(dx, dy);
}

/* ---- the stage track (.wstg) and the way's rules (docs/marks.md 1) ---------- */

void render_stage_default(RenderStage* out)
{
	out->t0 = 0.0f;
	out->t1 = 8.0f;              /* STAT: 575 of 797 base charts */
	out->t2 = 0x00ffffffu;       /* cyan: 740 of 797 */
	out->t3 = 0xffffffffu;       /* white: 790 of 797 */
	out->keys = NULL;
	out->key_count = 0;
}

typedef char render_stagekey_size_check[(sizeof(RenderStageKey) == RENDER_STAGEKEY_SIZE) ? 1 : -1];

bool render_stage_track_load(const char* path, RenderStageKey* keys, u32 max, RenderStage* out)
{
	FILE* f;
	u8 hdr[RENDER_WSTG_HDR_SIZE];
	u32 count, off, got, i, u;
	render_stage_default(out);
	if (!path || !keys || !max) return false;
	f = fopen(path, "rb");
	if (!f) return false;
	if (fread(hdr, 1, sizeof hdr, f) != sizeof hdr || memcmp(hdr, RENDER_WSTG_MAGIC, 4) != 0 ||
	    le_u32(hdr + 4) != RENDER_WSTG_VERSION) {
		fclose(f);
		return false;
	}
	count = le_u32(hdr + 8);
	off = le_u32(hdr + 12);
	u = le_u32(hdr + 16); memcpy(&out->t0, &u, 4);
	u = le_u32(hdr + 20); memcpy(&out->t1, &u, 4);
	out->t2 = le_u32(hdr + 24);
	out->t3 = le_u32(hdr + 28);
	if (!(out->t1 == out->t1) || !(out->t0 == out->t0) ||                 /* NaN scalars: a corrupt file */
	    count > RENDER_WSTG_MAX_KEYS || off < RENDER_WSTG_HDR_SIZE) {
		render_stage_default(out);
		fclose(f);
		return false;
	}
	if (count == 0) { fclose(f); return true; }              /* a chart with no section 1: t0..t3 are the file's, no records */
	if (count > max) count = max;
	if (fseek(f, (long)off, SEEK_SET) != 0) { render_stage_default(out); fclose(f); return false; }
	got = (u32)fread(keys, RENDER_STAGEKEY_SIZE, count, f);
	fclose(f);
	if (got != count) { render_stage_default(out); return false; }
	for (i = 1; i < got; i++) if (keys[i].time_ms < keys[i - 1].time_ms) { render_stage_default(out); return false; }
	for (i = 0; i < got; i++) if (!(keys[i].beats == keys[i].beats)) { render_stage_default(out); return false; }
	out->keys = keys;
	out->key_count = got;
	return true;
}

bool render_stage_track_path(const char* wch_path, char* out, size_t n)
{
	size_t len, base;
	if (!wch_path || !out || n == 0) return false;
	len = strlen(wch_path);
	base = (len >= 4 && strcmp(wch_path + len - 4, ".wch") == 0) ? len - 4 : len;
	if (base + 5 + 1 > n) return false;
	memcpy(out, wch_path, base);
	memcpy(out + base, ".wstg", 6);
	return true;
}

float render_way_beats_at(const RenderStage* st, s32 now_ms)
{
	/* 0x6efb0..0x6effc: 0x51540 = the last record with time <= now (the
	 * same search as the camera's), taken only when now >= its time; the
	 * default is stage+0x8c = t1 */
	float beats = st->t1;
	if (st->keys && st->key_count && now_ms >= st->keys[0].time_ms) {
		u32 lo = 0, hi = st->key_count - 1;
		if (now_ms >= st->keys[hi].time_ms) return st->keys[hi].beats;
		while (hi - lo > 1) {                                /* keys[lo].t <= now < keys[hi].t */
			u32 mid = lo + (hi - lo) / 2;
			if (st->keys[mid].time_ms <= now_ms) lo = mid;
			else hi = mid;
		}
		beats = st->keys[lo].beats;
	}
	return beats;
}

void render_way_window(float beats, float beat_ms, s32 now_ms, s32 song_end_ms, RenderWayWindow* out)
{
	/* 0x6f008..0x6f038: tq = trunc(beat x (now / trunc(beat))) -- now is
	 * divided by the TRUNCATED beat and scaled back by the exact one, so tq
	 * runs ahead of now by now x (beat / trunc(beat) - 1) (+28 ms at 30 s on
	 * Lemon's 689.66).  0x6f024: s4 = N x beat; 0x6f028..0x6f02c: s11 =
	 * max(s4, beat).  The AHEAD end adds the raw product (0x6f044 `fadd s0,
	 * s4, s12`, then min with p0 x 1000 at 0x6f048..0x6f04c); only the
	 * BEHIND end subtracts the max (0x6f1d8 `fsub s1, s12, s11`, then
	 * fmaxnm with 0 at 0x6f1f0).  So N = 0 (55 section-1 records in the
	 * base corpus, e.g. DON'T FIGHT from 84437 ms) draws NO way ahead but
	 * still one beat behind.  A non-finite N (the loader rejects NaN, not
	 * inf) is clamped here rather than cast. */
	float tb = (float)(s32)beat_ms;
	float tq = (tb > 0.0f) ? (float)(s32)(beat_ms * ((float)now_ms / tb)) : (float)now_ms;
	float n_beat = beats * beat_ms;                         /* s4 */
	float span = n_beat;                                    /* s11 */
	float ahead, behind;
	s32 to, from;
	if (span < beat_ms) span = beat_ms;
	if (!(span > 0.0f)) span = 0.0f;                        /* a zero beat: nothing but the avatar */
	ahead = tq + n_beat;
	to = (ahead < (float)song_end_ms) ? (s32)ahead : song_end_ms;   /* 0x6f044..0x6f04c: min(tq + N beat, p0 x 1000); NaN -> p0 */
	behind = tq - span;
	from = (behind > 0.0f) ? (s32)behind : 0;                       /* 0x6f1d8..0x6f1f0: max(tq - max(N beat, beat), 0); NaN -> 0 */
	if (to < now_ms) to = now_ms;                                   /* N <= 0: an empty strip ahead, never a reversed one */
	out->ahead_from = now_ms;
	out->ahead_to = to;
	out->behind_from = from;
	out->behind_to = now_ms;
}

float render_beat_pulse(s32 now_ms, s32 t_bpm_ms, float beat_ms)
{
	/* 0x83dc4..0x83e1c: the beat phase scaled to 0..1999 (0x4f6a44 = 2000),
	 * folded about 1000 (0x4f6a84), over 1000 */
	int ph, folded;
	if (!(beat_ms > 0.0f)) return 1.0f;
	ph = (int)((float)(now_ms - t_bpm_ms) / beat_ms * 2000.0f) % 2000;
	if (ph < 0) ph += 2000;                                  /* the pre-roll (a negative play clock): the periodic extension; the game's own fold there is unread */
	folded = ph - 1000;
	if (folded < 0) folded = -folded;
	return (float)folded / 1000.0f;
}

void render_way_alpha(float pulse, u8* a_now, u8* a_ahead_far, u8* a_behind_far)
{
	/* 0x6f050..0x6f070: A = 0.4 + 0.6 pulse (0x4f6c04, 0x4f6a60); 0x6f0b4 /
	 * 0x6f0d0: trunc(255 A) and trunc(0.5 x 255 A) (0x4f6b0c = 255);
	 * 0x6f0bc..0x6f0f4: a quarter of it, then 0xa97d0 lerps the two colours
	 * per byte by 0.4 -- the passed way's far end */
	float A = 0.4f + 0.6f * pulse;
	u32 now, quarter, half;
	if (A < 0.0f) A = 0.0f;
	if (A > 1.0f) A = 1.0f;
	now = (u32)(255.0f * A);
	half = (u32)(0.5f * 255.0f * A);
	quarter = (u32)(0.25f * 255.0f * A);
	*a_now = (u8)now;
	*a_ahead_far = (u8)half;
	*a_behind_far = (u8)((float)now + ((float)quarter - (float)now) * 0.4f);
}

/* ---- a mark's lifetime and its ring (docs/marks.md 2, 3) ------------------- */

void render_mark_lifetime(const WchNote* n, float beat_ms, s32 window_end_ms, s32* appear_ms, s32* vanish_ms)
{
	/* 0x4fdc0..0x4fdf0: appear = max(0, t - fD x beat) (mark+0xcc);
	 * 0x4fe3c..0x4fe48: vanish = window_end + 4 x beat (mark+0xd4, s13 = 4.0 at 0x4f564) */
	float a = (float)(s32)n->time_ms - n->fD * beat_ms;
	if (!(a > 0.0f)) a = 0.0f;
	*appear_ms = (s32)a;
	*vanish_ms = window_end_ms + (s32)(4.0f * beat_ms);
}

float render_mark_fade_out(s32 now_ms, s32 vanish_ms)
{
	/* 0x73f2c..0x73f6c: s12 = min(1, (vanish - now) / 200) when now > vanish - 200 */
	s32 left = vanish_ms - now_ms;
	if (left <= 0) return 0.0f;
	if (left >= 200) return 1.0f;
	return (float)left / 200.0f;
}

float render_ring_radius_world(s32 now_ms, s32 t_ms, s32 start_ms, s32 end_ms, float size_scale)
{
	/* 0x754cc: while now < the mark's time; 0x754f0..0x7550c: f = min(1,
	 * (end - now) / (2 (end - start))), s8 starting at 1.0; 0x75514: drawn
	 * while f > 0; 0x75580..0x75590: r = S (0.5 f + 0.11) (0x4f6a24) */
	float f = 1.0f, span = (float)(end_ms - start_ms);
	if (now_ms >= t_ms) return 0.0f;
	if (span > 0.0f) {
		f = (float)(end_ms - now_ms) / (2.0f * span);
		if (f > 1.0f) f = 1.0f;
	}
	if (!(f > 0.0f)) return 0.0f;
	return size_scale * (0.5f * f + 0.11f);
}

/* ---- M4 hold ribbon ---------------------------------------------------------- */

u32 render_ribbon_samples(s32 t0_ms, s32 t1_ms, s32 step_ms, u32 max_pts)
{
	s32 span = t1_ms - t0_ms;
	u32 n;
	if (span < 0) span = 0;
	if (step_ms < 1) step_ms = 1;
	n = 2u + (u32)(span / step_ms);
	if (max_pts < 2) max_pts = 2;
	if (n > max_pts) n = max_pts;
	return n;
}

void render_strip_edges(const float* pts, u32 n, float half_w, float off, float* left, float* right)
{
	render_strip_edges_scaled(pts, n, half_w, off, NULL, left, right);
}

void render_strip_edges_scaled(const float* pts, u32 n, float half_w, float off, const float* k,
                               float* left, float* right)
{
	float tx = 0.0f, ty = -1.0f;      /* the last valid tangent; "up" if none */
	u32 i;
	if (n < 2) return;
	for (i = 0; i < n; i++) {
		/* average of the incoming and outgoing segment directions */
		float ax = 0.0f, ay = 0.0f, len;
		if (i > 0) {
			float dx = pts[2*i] - pts[2*(i-1)], dy = pts[2*i+1] - pts[2*(i-1)+1];
			float l = sqrtf(dx*dx + dy*dy);
			if (l > 1e-6f) { ax += dx / l; ay += dy / l; }
		}
		if (i + 1 < n) {
			float dx = pts[2*(i+1)] - pts[2*i], dy = pts[2*(i+1)+1] - pts[2*i+1];
			float l = sqrtf(dx*dx + dy*dy);
			if (l > 1e-6f) { ax += dx / l; ay += dy / l; }
		}
		len = sqrtf(ax*ax + ay*ay);
		if (len > 1e-6f) { tx = ax / len; ty = ay / len; }
		/* normal to the right of the direction on a y-down screen; the
		 * width and the offset scaled by this vertex's factor (perspective) */
		{
			float nx = -ty, ny = tx;
			float kk = k ? k[i] : 1.0f;
			float hw = half_w * kk, of = off * kk;
			left[2*i]     = pts[2*i]   + nx * (of - hw);
			left[2*i+1]   = pts[2*i+1] + ny * (of - hw);
			right[2*i]    = pts[2*i]   + nx * (of + hw);
			right[2*i+1]  = pts[2*i+1] + ny * (of + hw);
		}
	}
}

u32 render_color_lerp(u32 a, u32 b, float f)
{
	u32 out = 0, sh;
	if (f < 0.0f) f = 0.0f;
	if (f > 1.0f) f = 1.0f;
	for (sh = 0; sh < 32; sh += 8) {
		float ca = (float)((a >> sh) & 0xffu), cb = (float)((b >> sh) & 0xffu);
		float c = ca + (cb - ca) * f + 0.5f;
		if (c < 0.0f) c = 0.0f;
		if (c > 255.0f) c = 255.0f;
		out |= ((u32)c & 0xffu) << sh;
	}
	return out;
}

/* ---- M4 popups and HUD ---------------------------------------------------------- */

float render_popup_alpha(s32 age_ms, s32 show_ms, s32 hold_ms)
{
	if (age_ms < 0 || age_ms >= show_ms || show_ms <= 0) return 0.0f;
	if (hold_ms > show_ms) hold_ms = show_ms;
	if (age_ms < hold_ms || show_ms == hold_ms) return 1.0f;
	return 1.0f - (float)(age_ms - hold_ms) / (float)(show_ms - hold_ms);
}

u32 render_score_glyphs(u32 value, u8 out[RENDER_SCORE_GLYPHS])
{
	/* "0,000,000": positions 1 and 5 are the commas; the seven digits come
	 * from the right */
	int pos;
	if (value > RENDER_SCORE_HUD_CAP) value = RENDER_SCORE_HUD_CAP;
	for (pos = RENDER_SCORE_GLYPHS - 1; pos >= 0; pos--) {
		if (pos == 1 || pos == 5) {
			out[pos] = RENDER_GLYPH_COMMA;
		} else {
			out[pos] = RENDER_GLYPH_DIGIT(value % 10u);
			value /= 10u;
		}
	}
	return RENDER_SCORE_GLYPHS;
}
