/*
 * stagebuild.c -- implements stagebuild.h.
 *
 * The values the author never types are the shipped charts' own, counted
 * over Wai Wai Party's 403 base charts and GC1EX's (docs/stage-project.md
 * "What the build fills in"): each type's sprite and effect ids and colour,
 * the tail constants, section 0's way and fog, the timing lists the arcade's
 * judge reads, one black background key, an empty scene.
 */
#include <math.h>
#include <stdarg.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <ctype.h>

#include "media.h"
#include "src_chart.h"
#include "stagebuild.h"
#include "mesh.h"
#include "picture.h"
#include "png.h"
#include "ufile.h"

#define D2R (3.14159265358979323846 / 180.0)
#define R2D (180.0 / 3.14159265358979323846)
#define SB_MAX_COPY (1024u << 20)
#define SB_WAY_POINTS 4096u           /* the game draws at most this many points of the way */

/* ---- what each type looks like (the corpus mode of every field, by type) ------------------ */

typedef struct { u8 type; s16 s[9]; u32 color; } NoteLook;

static const NoteLook k_looks[] = {
	{ PJ_HIT,        { 1, 14, 4, -1, -1, -1, -1, 0, -1 },   0xffffffffu },   /* white ring */
	{ PJ_SLIDE,      { 10, 14, 4, 22, -1, 19, 17, 0, -1 },  0xff26f2ffu },   /* magenta */
	{ PJ_HOLD,       { 9, 21, 4, 25, -1, 18, 16, 2, -1 },   0xffff00ffu },   /* yellow */
	{ PJ_SCRATCH,    { 11, 20, 4, 24, -1, 20, 18, 0, -1 },  0x93ff7bffu },   /* green */
	{ PJ_BEAT,       { 12, 21, 10, 22, -1, 21, 19, 1, -1 }, 0x96ffebffu },   /* cyan */
	{ PJ_MULTI,      { 1, 17, 19, -1, -1, -1, -1, 0, -1 },  0xffffffffu },   /* GC1EX's */
	{ PJ_CRITICAL,   { 32, 15, 4, -1, -1, -1, -1, 0, -1 },  0x46a0ffffu },   /* blue */
	{ PJ_SLIDE_HOLD, { 35, 21, 4, 26, -1, 18, 16, 2, -1 },  0xb450ffffu },   /* purple */
	{ PJ_DUAL_HOLD,  { 37, 21, 10, 24, -1, 18, 16, 2, -1 }, 0xff9620ffu },   /* orange */
};
static const s16 k_fly_hit_s[9] = { 3, 16, 4, 26, -1, -1, -1, 1, -1 };      /* the HIT that flies in: cyan star */
#define FLY_HIT_COLOR 0x5eecffffu

/* the arcade's timing lists by difficulty (GC1EX's mode): Miss, Unmute, Limit in beats, Mute the gap
 * to the next note -- its judge's windows (rules.h); Wai Wai Party judges by its own fixed times */
static const float k_unmute[PJ_DIFFS] = { 0.4f, 0.35f, 0.3f, 0.3f };

static bool sustained(u8 t) { return t == PJ_HOLD || t == PJ_SCRATCH || t == PJ_BEAT || t == PJ_SLIDE_HOLD || t == PJ_DUAL_HOLD; }
static bool slide_type(u8 t) { return t == PJ_SLIDE || t == PJ_SLIDE_HOLD; }

static const char* type_name(const PjNote* n)
{
	if (n->adlib) return "AD-LIB";
	switch (n->type) {
	case PJ_HIT: return "HIT";
	case PJ_SLIDE: return n->dual ? "DUAL SLIDE" : "SLIDE";
	case PJ_HOLD: return "HOLD";
	case PJ_SCRATCH: return "SCRATCH";
	case PJ_BEAT: return "BEAT";
	case PJ_MULTI: return "MULTI";
	case PJ_CRITICAL: return "CRITICAL";
	case PJ_SLIDE_HOLD: return "SLIDE HOLD";
	case PJ_DUAL_HOLD: return "DUAL HOLD";
	default: return "?";
	}
}

static const NoteLook* look_of(u8 type)
{
	u32 i;
	for (i = 0; i < sizeof k_looks / sizeof k_looks[0]; i++) if (k_looks[i].type == type) return &k_looks[i];
	return &k_looks[0];
}

/* ---- time ------------------------------------------------------------------------------------ */

static s64 ms_of(const Project* p, double beat)
{
	return (s64)floor(pj_ms_at(p, beat) + 0.5);
}

static float beat_ms(const Project* p, double beat)
{
	return 60000.0f / (float)pj_bpm_at(p, beat);
}

/* ---- the rail -------------------------------------------------------------------------------- */

typedef struct { DatRailPt* v; u32 n, cap; bool oom; } Rail;

static void rail_add(Rail* r, s64 t, const double pos[3])
{
	if (t < 0) t = 0;
	if (r->n && (u32)t <= r->v[r->n - 1].time) return;        /* the same ms: the first point stands */
	if (r->n == r->cap) {
		u32 cap = r->cap ? r->cap * 2 : 1024;
		DatRailPt* nv = (DatRailPt*)realloc(r->v, cap * sizeof *nv);
		if (!nv) { r->oom = true; return; }
		r->v = nv;
		r->cap = cap;
	}
	r->v[r->n].time = (u32)t;
	r->v[r->n].x = (float)pos[0];
	r->v[r->n].y = (float)pos[1];
	r->v[r->n].z = (float)pos[2];
	r->n++;
}

static void heading_dir(double yaw_deg, double pitch_deg, double d[3])
{
	d[0] = cos(pitch_deg * D2R) * sin(yaw_deg * D2R);
	d[1] = sin(pitch_deg * D2R);
	d[2] = cos(pitch_deg * D2R) * cos(yaw_deg * D2R);
}

/* The course from the music's start (time 0) to end_ms: segments sampled every
 * beat and every 3 degrees of turn or climb (the shipped polylines turn under 5
 * degrees a point), each step along the direction at its middle; then straight
 * on to the end.  Or the points as given, held at the first before it and
 * carried straight on past the last. */
static bool build_rail(const Project* p, u32 end_ms, Rail* r, PjIssues* is)
{
	const PjCourse* c = &p->course;
	double pos[3], dir[3];
	double b, yaw = c->heading, pitch = c->pitch;
	u32 i, k;
	memset(r, 0, sizeof *r);
	if (c->npts >= 2) {
		double last[3], prev[3], db;
		if (!c->extend && (r->v = (DatRailPt*)malloc((c->npts + 1) * sizeof *r->v)) != NULL) r->cap = c->npts + 1;
		for (i = 0; i < c->npts; i++) {
			pos[0] = c->pts[i].x; pos[1] = c->pts[i].y; pos[2] = c->pts[i].z;
			if (i == 0 && c->extend && ms_of(p, c->pts[0].beat) > 0) rail_add(r, 0, pos);
			if (!c->extend && r->n && r->n < r->cap) {
				/* as they are (an import's): a point at the same millisecond as the one before kept too */
				s64 t = ms_of(p, c->pts[i].beat);
				r->v[r->n].time = t < 0 ? 0 : (u32)t;
				r->v[r->n].x = (float)pos[0]; r->v[r->n].y = (float)pos[1]; r->v[r->n].z = (float)pos[2];
				r->n++;
				continue;
			}
			rail_add(r, ms_of(p, c->pts[i].beat), pos);
		}
		if (c->extend && r->n >= 2 && r->v[r->n - 1].time < end_ms) {
			/* on past the last point, as it was going */
			const DatRailPt *a = &r->v[r->n - 2], *z = &r->v[r->n - 1];
			double dt = (double)z->time - (double)a->time;
			prev[0] = a->x; prev[1] = a->y; prev[2] = a->z;
			last[0] = z->x; last[1] = z->y; last[2] = z->z;
			db = dt > 0.0 ? ((double)end_ms - (double)z->time) / dt : 0.0;
			for (k = 0; k < 3; k++) pos[k] = last[k] + (last[k] - prev[k]) * db;
			rail_add(r, end_ms, pos);
		}
	} else {
		pos[0] = c->start[0]; pos[1] = c->start[1]; pos[2] = c->start[2];
		b = pj_beat_at(p, 0.0);
		rail_add(r, 0, pos);
		for (i = 0; i < c->nseg; i++) {
			const PjSegment* s = &c->seg[i];
			double steps = ceil(s->beats), sp = s->speed > 0.0f ? s->speed : c->speed;
			if (steps < ceil(fabs(s->turn) / 3.0)) steps = ceil(fabs(s->turn) / 3.0);
			if (steps < ceil(fabs(s->climb) / 3.0)) steps = ceil(fabs(s->climb) / 3.0);
			if (steps < 1.0) steps = 1.0;
			for (k = 0; k < (u32)steps; k++) {
				double f = (k + 0.5) / steps, db = s->beats / steps;
				heading_dir(yaw - s->turn * f, pitch + s->climb * f, dir);
				pos[0] += dir[0] * sp * db; pos[1] += dir[1] * sp * db; pos[2] += dir[2] * sp * db;
				b += db;
				rail_add(r, ms_of(p, b), pos);
			}
			yaw -= s->turn;
			pitch += s->climb;
		}
		heading_dir(yaw, pitch, dir);
		while (ms_of(p, b) < (s64)end_ms && !r->oom) {
			b += 1.0;
			pos[0] += dir[0] * c->speed; pos[1] += dir[1] * c->speed; pos[2] += dir[2] * c->speed;
			rail_add(r, ms_of(p, b), pos);
		}
	}
	if (r->oom) { pj_issue(is, PJ_ERROR, "course.json", NAN, "out of memory"); return false; }
	if (r->n < 2) { pj_issue(is, PJ_ERROR, "course.json", NAN, "the course has fewer than two points"); return false; }
	return true;
}

/* ---- the camera -------------------------------------------------------------------------------- */

static void cam_key(const Project* p, const PjCamKey* k, DatCamKey* o)
{
	s64 t = ms_of(p, k->beat);
	memset(o, 0, sizeof *o);
	o->time_ms = t < 0 ? 0 : (u32)t;
	o->place = k->place;
	o->interp = k->blend;
	o->dist = k->dist;
	o->yaw = k->yaw;
	o->elev = k->elev;
	memcpy(o->off, k->off, sizeof o->off);
	o->persp = k->ortho ? 0 : 1;
	o->e[0] = k->target[0]; o->e[1] = k->target[1]; o->e[2] = k->target[2];
	o->e[3] = k->eye[0]; o->e[4] = k->eye[1]; o->e[5] = k->eye[2];
	o->e[6] = k->roll;
}

static void to_render_keys(const DatCamKey* s4, u32 n, RenderCamKey* out);
static void to_wch_rail(const DatRailPt* r, u32 n, WchRail* out);

/* The course's heading (degrees about +Y; 0 along +z) at time t: the rail's direction there,
 * turned by whole turns to lie within half a turn of `near` (a spiral's heading keeps on turning). */
static double rail_heading(const DatRailPt* v, u32 n, double t, double near)
{
	u32 lo = 0, hi = n, i, k;
	double yaw = near;
	while (lo < hi) { u32 mid = (lo + hi) / 2; if ((double)v[mid].time <= t) lo = mid + 1; else hi = mid; }
	i = lo > 0 ? lo - 1 : 0;
	if (i + 1 >= n) i = n >= 2 ? n - 2 : 0;
	for (k = 0; k < n; k++) {
		/* the segment there, else the nearest one that goes somewhere across the ground */
		u32 j = (k & 1) ? i + (k + 1) / 2 : i - k / 2;
		double dx, dz;
		if ((k & 1) ? j + 1 >= n : i < k / 2) continue;
		dx = (double)v[j + 1].x - v[j].x;
		dz = (double)v[j + 1].z - v[j].z;
		if (dx * dx + dz * dz < 1e-8) continue;
		yaw = atan2(dx, dz) * R2D;
		break;
	}
	while (yaw - near > 180.0) yaw -= 360.0;
	while (yaw - near < -180.0) yaw += 360.0;
	return yaw;
}

typedef struct { DatCamKey* v; u32 n, cap; bool oom; } KeyList;

static void key_push(KeyList* k, const DatCamKey* x)
{
	if (k->n == k->cap) {
		u32 cap = k->cap ? k->cap * 2 : 64;
		DatCamKey* nv = (DatCamKey*)realloc(k->v, cap * sizeof *nv);
		if (!nv) { k->oom = true; return; }
		k->v = nv;
		k->cap = cap;
	}
	k->v[k->n++] = *x;
}

static u32 ms_u(const Project* p, double beat)
{
	s64 t = (s64)floor(pj_ms_at(p, beat) + 0.5);
	return t < 0 ? 0 : (u32)t;
}

/* The camera as shots: from each shot's beat to the next's.  A shot that follows the course gets a
 * key every beat whose yaw and target offset turn with the course's heading there, each blending its
 * numbers into the next (interp 2), so the camera stays where the shot puts it as the course turns;
 * the others are one key.  A shot's blend is the previous shot's last key that many beats before it,
 * blending into it; with none, the previous holds to the beat (a cut).  A spin's roll is carried on by
 * the shots after it, so nothing unwinds. */
static DatCamKey* build_shots(const Project* p, const DatRailPt* rail, u32 nr, u32* n)
{
	KeyList k;
	double head = p->course.heading, rollBase = 0.0, endBeat = pj_beat_at(p, rail[nr - 1].time);
	u32 i;
	memset(&k, 0, sizeof k);
	for (i = 0; i < p->nshots && !k.oom; i++) {
		const PjShot* s = &p->shots[i];
		double b0 = i == 0 ? fmin(s->beat, pj_beat_at(p, 0.0)) : s->beat;
		double b1 = i + 1 < p->nshots ? p->shots[i + 1].beat : fmax(endBeat, b0) + 1.0;
		double nb = i + 1 < p->nshots ? p->shots[i + 1].blend : 0.0, last = b1 - nb, b;
		/* a key a beat only for the shots that follow the rider (place 0): a fixed or tripod shot anchors
		 * at its key's own time, so one key a beat would move it every beat (a camera stop that stutters) */
		bool track = s->course && s->place == 0;
		DatCamKey key;
		memset(&key, 0, sizeof key);
		key.place = s->place;
		key.dist = s->dist;
		key.elev = s->elev;
		key.persp = s->ortho ? 0 : 1;
		memcpy(&key.e[0], s->target, sizeof s->target);
		memcpy(&key.e[3], s->eye, sizeof s->eye);
		if (last < b0) last = b0;
		if (!track) {
			/* one key; turning into the next shot, a free key of the pose it shows when the blend starts */
			double h = rail_heading(rail, nr, ms_u(p, b0), head);
			head = h;
			key.time_ms = ms_u(p, b0);
			key.yaw = (float)(s->course ? h + s->yaw : s->yaw);
			memcpy(key.off, s->off, sizeof key.off);
			if (s->course) {
				/* turned with the course's heading where the shot starts, as a following shot's first key is */
				double c = cos(h * D2R), sn = sin(h * D2R);
				key.off[0] = (float)(s->off[0] * c + s->off[2] * sn);
				key.off[2] = (float)(-s->off[0] * sn + s->off[2] * c);
			}
			key.e[6] = (float)(rollBase + s->roll);
			key.interp = 0;
			key_push(&k, &key);
			if (nb > 0.0 && last > b0 && !k.oom) {
				RenderCamKey* rk = (RenderCamKey*)calloc(k.n, sizeof *rk);
				WchRail* wr = (WchRail*)calloc(nr, sizeof *wr);
				if (rk && wr) {
					RenderCamPose pose;
					to_render_keys(k.v, k.n, rk);
					to_wch_rail(rail, nr, wr);
					render_cam_pose_at(rk, k.n, wr, nr, (s32)ms_u(p, last), true, &pose);
					key.time_ms = ms_u(p, last);
					key.place = 4;
					memcpy(&key.e[0], pose.target, sizeof pose.target);
					memcpy(&key.e[3], pose.eye, sizeof pose.eye);
					key.interp = 1;
					key_push(&k, &key);
				} else k.oom = true;
				free(rk);
				free(wr);
			}
			rollBase += s->spin;
			continue;
		}
		for (b = b0;; b += 1.0) {
			bool fin = b >= last - 1e-9;
			double at = fin ? last : b, h, c, sn;
			u32 t = ms_u(p, at);
			if (fin && i + 1 < p->nshots && nb <= 0.0 && t > 0) t--;    /* a cut: held to the millisecond before */
			h = rail_heading(rail, nr, t, head);
			head = h;
			c = cos(h * D2R);
			sn = sin(h * D2R);
			key.time_ms = t;
			key.yaw = (float)(h + s->yaw);
			key.off[0] = (float)(s->off[0] * c + s->off[2] * sn);
			key.off[1] = s->off[1];
			key.off[2] = (float)(-s->off[0] * sn + s->off[2] * c);
			key.e[6] = (float)(rollBase + s->roll + (last > b0 ? s->spin * (at - b0) / (last - b0) : 0.0));
			/* into the next shot: its numbers if it follows the rider too, else the two cameras' poses (a
			 * numbers blend keeps this key's place to the end and jumps where the next one's starts) */
			key.interp = fin ? (nb > 0.0 ? (p->shots[i + 1].course && p->shots[i + 1].place == 0 ? 2 : 1) : 0) : 2;
			key_push(&k, &key);
			if (fin) break;
		}
		rollBase += s->spin;
	}
	if (k.oom) { free(k.v); return NULL; }
	*n = k.n;
	return k.v;
}

/* section 4: the project's shots or keys, or one follow shot; always one at t = 0 (every shipped chart has it) */
static DatCamKey* build_camera(const Project* p, const DatRailPt* rail, u32 nr, u32* n)
{
	DatCamKey* v;
	u32 i, k = 0;
	if (p->nshots) return build_shots(p, rail, nr, n);
	if (!p->ncam) {
		/* no camera.json: the follow camera, turning with the course */
		Project q = *p;
		PjShot follow;
		memset(&follow, 0, sizeof follow);
		snprintf(follow.kind, sizeof follow.kind, "follow");
		follow.dist = 20.0f;
		follow.elev = 120.0f;
		follow.off[2] = 4.0f;
		follow.course = true;
		q.shots = &follow;
		q.nshots = 1;
		return build_shots(&q, rail, nr, n);
	}
	v = (DatCamKey*)calloc(p->ncam + 1, sizeof *v);
	if (!v) return NULL;
	cam_key(p, &p->cam[0], &v[0]);
	if (v[0].time_ms > 0) { v[1] = v[0]; v[0].time_ms = 0; v[0].interp = 0; k = 1; }
	for (i = 0; i < p->ncam; i++) cam_key(p, &p->cam[i], &v[k++]);
	*n = k;
	return v;
}

static void to_render_keys(const DatCamKey* s4, u32 n, RenderCamKey* out)
{
	u32 i;
	for (i = 0; i < n; i++) {
		memset(&out[i], 0, sizeof out[i]);
		out[i].time_ms = (s32)s4[i].time_ms;
		out[i].place = s4[i].place;
		out[i].interp = s4[i].interp;
		out[i].persp = s4[i].persp;
		out[i].dist = s4[i].dist;
		out[i].yaw_deg = s4[i].yaw;
		out[i].elev_deg = s4[i].elev;
		memcpy(out[i].off, s4[i].off, sizeof out[i].off);
		memcpy(out[i].e, s4[i].e, sizeof out[i].e);
	}
}

static void to_wch_rail(const DatRailPt* r, u32 n, WchRail* out)
{
	u32 i;
	float cum = 0.0f;
	for (i = 0; i < n; i++) {
		float dx = 0, dy = 0, dz = 0;
		out[i].time_ms = r[i].time;
		out[i].x = r[i].x; out[i].y = r[i].y; out[i].z = r[i].z;
		if (i + 1 < n) { dx = r[i + 1].x - r[i].x; dy = r[i + 1].y - r[i].y; dz = r[i + 1].z - r[i].z; }
		out[i].seg_len = sqrtf(dx * dx + dy * dy + dz * dz);
		out[i].cum_len = cum;
		cum += out[i].seg_len;
	}
}

void sb_render_keys(const DatCamKey* s4, u32 n, RenderCamKey* out) { to_render_keys(s4, n, out); }
void sb_wch_rail(const DatRailPt* r, u32 n, WchRail* out) { to_wch_rail(r, n, out); }

/* ---- the slide arrow ---------------------------------------------------------------------------- */

float sb_arrow_theta(const RenderCamKey* keys, u32 nkeys, const WchRail* rail, u32 nrail, u32 t_ms, float fA, float fB, float fC)
{
	WchNote n;
	memset(&n, 0, sizeof n);
	n.time_ms = t_ms;
	n.type = WCH_TYPE_SLIDE;
	n.fA = fA;
	n.fB_deg = fB;
	n.fC_deg = fC;
	return render_project_arrow_theta(keys, nkeys, rail, nrail, &n);
}

static float wrap180(float a)
{
	while (a > 180.0f) a -= 360.0f;
	while (a <= -180.0f) a += 360.0f;
	return a;
}

/* the note's (fB, fC) for the vector fA (right sin a + up cos a) */
static void arrow_vec(const float r[3], const float u[3], float fA, float a_deg, float* fB, float* fC)
{
	double s = sin(a_deg * D2R), c = cos(a_deg * D2R), d[3], y;
	int k;
	for (k = 0; k < 3; k++) d[k] = (double)fA * (r[k] * s + u[k] * c);
	y = d[1] / (double)fA;
	if (y > 1.0) y = 1.0;
	if (y < -1.0) y = -1.0;
	*fB = (float)(atan2(d[0], d[2]) * R2D);
	*fC = (float)(asin(y) * R2D);
}

bool sb_solve_arrow(const RenderCamKey* keys, u32 nkeys, const WchRail* rail, u32 nrail, u32 t_ms,
                    float theta_deg, float fA, float* fB, float* fC, float* err_deg);

/* A slide's arrow (dn's fA, fB, fC): an import's own while it still points `dir` on screen (within 0.01 degrees -- the
 * import keeps the direction to a thousandth), its 3D way and length kept for the fly-in and the guide line; else
 * (fB, fC) solved from the camera.  A fly-in's length is its distance (dn's already).  The games read a length of
 * none or less as one (src_chart.c's rewrite 2): the direction is found with that. */
static bool slide_arrow(const RenderCamKey* rk, u32 nk, const WchRail* wr, u32 nr, float dir, bool has, const float own[3], bool flyin,
                        DatNote* dn, float* err)
{
	if (has) {
		float fa = flyin ? dn->fA : own[0];
		float th = sb_arrow_theta(rk, nk, wr, nr, dn->time_ms, fa > 0.0f ? fa : 1.0f, own[1], own[2]);
		dn->fA = fa;
		if (fabsf(wrap180(th - dir)) <= 0.01f) { dn->fB = own[1]; dn->fC = own[2]; *err = 0.0f; return true; }
	}
	return sb_solve_arrow(rk, nk, wr, nr, dn->time_ms, dir, dn->fA > 0.0f ? dn->fA : 1.0f, &dn->fB, &dn->fC, err);
}

/* A DUAL SLIDE's second arrow's own values (an import's), over the note's copy */
static void partner_values(const PjNote* pn, DatNote* q)
{
	u32 m = pn->part_mask;
	if (m & PJ_PART_LOOK) memcpy(q->s, pn->part_s, sizeof q->s);
	if (m & PJ_PART_FLAG18) q->flag_18 = pn->part_flag_18;
	if (m & PJ_PART_FLY) q->flag_25 = pn->part_flag_25;
	if (m & PJ_PART_GUIDE) q->flag_26 = pn->part_flag_26;
	if (m & PJ_PART_APPEAR) q->fD = pn->part_fD;
	if (m & PJ_PART_FLY_FROM) q->fE = pn->part_fE;
	if (m & PJ_PART_FLY_END) q->fF = pn->part_fF;
	if (m & PJ_PART_LENGTH) q->length = pn->part_length;
	if (m & PJ_PART_COLOR) q->color = pn->part_color;
	if (m & PJ_PART_COLOR2) q->color2 = pn->part_color2;
	if (m & PJ_PART_SMALL) q->small = pn->part_small;
	if (m & PJ_PART_G43) q->g43 = pn->part_g43;
}

bool sb_solve_arrow(const RenderCamKey* keys, u32 nkeys, const WchRail* rail, u32 nrail, u32 t_ms,
                    float theta_deg, float fA, float* fB, float* fC, float* err_deg)
{
	RenderCamPose pose;
	WchNote n;
	float f[3], r[3], u[3], len, a = theta_deg, best = 1e9f, best_b = 0, best_c = 0;
	int k, it;
	render_cam_pose_at(keys, nkeys, rail, nrail, (s32)t_ms, true, &pose);
	/* the look-at's basis (render_project.c mat_look_at): right = forward x up, up' = right x forward */
	for (k = 0; k < 3; k++) f[k] = pose.target[k] - pose.eye[k];
	len = sqrtf(f[0] * f[0] + f[1] * f[1] + f[2] * f[2]);
	if (!(len > 1e-6f)) return false;
	for (k = 0; k < 3; k++) f[k] /= len;
	r[0] = f[1] * pose.up[2] - f[2] * pose.up[1];
	r[1] = f[2] * pose.up[0] - f[0] * pose.up[2];
	r[2] = f[0] * pose.up[1] - f[1] * pose.up[0];
	len = sqrtf(r[0] * r[0] + r[1] * r[1] + r[2] * r[2]);
	if (!(len > 1e-6f)) return false;
	for (k = 0; k < 3; k++) r[k] /= len;
	u[0] = r[1] * f[2] - r[2] * f[1];
	u[1] = r[2] * f[0] - r[0] * f[2];
	u[2] = r[0] * f[1] - r[1] * f[0];
	memset(&n, 0, sizeof n);
	n.time_ms = t_ms;
	n.type = WCH_TYPE_SLIDE;
	n.fA = fA;
	/* a vector in the image plane projects along its own angle; the game's float
	 * arithmetic (and a blended projection) is corrected by iterating on its result */
	for (it = 0; it < 16; it++) {
		float got, e, b, c;
		arrow_vec(r, u, fA, a, &b, &c);
		n.fB_deg = b;                                           /* (WchNote is packed: no pointers into it) */
		n.fC_deg = c;
		got = render_project_arrow_theta(keys, nkeys, rail, nrail, &n);
		e = wrap180(theta_deg - got);
		if (fabsf(e) < best) { best = fabsf(e); best_b = n.fB_deg; best_c = n.fC_deg; }
		if (fabsf(e) < 0.001f) break;
		a += e;
	}
	*fB = best_b;
	*fC = best_c;
	if (err_deg) *err_deg = best;
	return best < 0.5f;
}

/* ---- the notes ---------------------------------------------------------------------------------- */

void sb_note_look(u8 type, bool adlib, bool flyin, s16 s[9], u32* color)
{
	const NoteLook* L = look_of(type);
	memcpy(s, L->s, 9 * sizeof *s);
	*color = L->color;
	if (adlib) {
		/* the AD-LIB's ids, the type's sparks */
		s[0] = 1; s[1] = 17; s[2] = 4; s[3] = 25; s[4] = -1; s[7] = 1; s[8] = -1;
		*color = 0xffffffffu;
	} else if (flyin && type == PJ_HIT) {
		memcpy(s, k_fly_hit_s, 9 * sizeof *s);
		*color = FLY_HIT_COLOR;
	}
}

static void make_note(const Project* p, const PjNote* pn, u32 t, DatNote* n)
{
	memset(n, 0, sizeof *n);
	n->time_ms = t;
	n->type = pn->type;
	n->flags = pn->flags ? pn->flags : pn->adlib ? 2 : 0;
	sb_note_look(pn->type, pn->adlib, pn->flyin, n->s, &n->color);
	n->color2 = 0xffffffffu;
	n->fD = !isnan(pn->appear) ? pn->appear : p->way_beats;     /* on screen as the way reaches it */
	n->length = sustained(pn->type) ? (float)pn->length : 0.0f;  /* (across a tempo change: game_length) */
	n->g43 = pn->bounce_at;                                     /* (1.4, the games' default, unless a bounce says) */
	n->small = pn->bounces;                                     /* the bounce: whole hops (game.decrypted.exe 0x5e8f40) */
	n->g47 = 4;
	n->g4b = 1.0f;
	n->g4f = 45.0f;
	n->g57 = 1.0f;
	if (slide_type(pn->type)) n->fA = 1.0f;                     /* fB / fC: solved from the camera */
	if (pn->type == PJ_MULTI) {
		n->fA = 2.1f; n->fB = 270.0f; n->flag_26 = 1;
		n->g47 = pn->hits;
		n->g4b = pn->spacing;
		n->g4f = 112.5f;
	}
	if (pn->flyin && !slide_type(pn->type)) {
		n->flag_25 = 1;
		n->fA = pn->fly_dist;
		n->fB = pn->fly_yaw;
		n->fC = pn->fly_elev;
		n->fE = pn->fly_from;
		n->fF = pn->fly_end;
		n->flag_26 = pn->fly_line ? 1 : 0;
	} else if (pn->flyin) {
		/* a slide flies in along its own arrow (its direction solved from the camera): the distance is the arrow's length */
		n->flag_25 = 1;
		n->fA = pn->fly_dist;
		n->fE = pn->fly_from;
		n->fF = pn->fly_end;
	}
	if (pn->guide >= 0) n->flag_26 = (u8)pn->guide;
	/* an import's own arrow on a note that does not fly in (a guide line's, a MULTI's; a slide's is chosen below,
	 * with its direction) */
	if (pn->has_arrow && !pn->flyin && !slide_type(pn->type)) { n->fA = pn->arrow[0]; n->fB = pn->arrow[1]; n->fC = pn->arrow[2]; }
	n->flag_18 = pn->flag_18;
	if (pn->type == PJ_MULTI && pn->has_spin) n->g4f = pn->spin;
	if (pn->has_color) n->color = pn->color;
	if (pn->has_look) memcpy(n->s, pn->look, sizeof n->s);
	if (pn->has_fx_color) n->color2 = pn->fx_color;
}

/* The chart's BPM records (section 0) as the game reads them: an import's own ("tempo_ms"), else the song's tempo
 * map, its first record at the first beat at or after the music's start (so the game's beat pulse, counted from a
 * record's time, falls on the beat).  Made before the notes: a sustain's length is counted on them (game_length). */
static bool game_tempo(const Project* p, const PjChart* ch, DatS0* s0)
{
	u32 i;
	s0->bpm = (DatBpm*)calloc(ch->ntempo_ms ? ch->ntempo_ms : p->ntempo ? p->ntempo : 1, sizeof *s0->bpm);
	s0->bpm_n = 0;
	if (!s0->bpm) return false;
	if (ch->ntempo_ms) {
		for (i = 0; i < ch->ntempo_ms; i++) { s0->bpm[i].time_ms = ch->tempo_ms[2 * i]; s0->bpm[i].bpm = ch->tempo_ms[2 * i + 1]; }
		s0->bpm_n = ch->ntempo_ms;
	} else {
		double b0 = ceil(pj_beat_at(p, 0.0) - 1e-6);
		for (i = 0; i < p->ntempo; i++) {
			s64 t = i ? ms_of(p, p->tempo_beat[i]) : ms_of(p, b0);
			if (t < 0) t = 0;
			if (s0->bpm_n && (u32)t <= s0->bpm[s0->bpm_n - 1].time_ms) {
				s0->bpm[s0->bpm_n - 1].bpm = p->tempo_bpm[i];
				continue;
			}
			s0->bpm[s0->bpm_n].time_ms = (u32)t;
			s0->bpm[s0->bpm_n].bpm = p->tempo_bpm[i];
			s0->bpm_n++;
		}
	}
	return true;
}

/* A sustain's length as the game counts it: at the tempo where it starts (src_chart.c end_ms: t + length x 60000 /
 * bpm(t) on the chart's records), while the project counts it along the tempo map.  The same number unless the
 * tempo changes inside it (either map, strictly before its end) or the chart's tempo there is not the
 * song's: then the game's length that ends where the project's does.  importer.c length_text is the other way. */
static void game_length(const Project* p, const DatS0* s0, const PjNote* pn, DatNote* n)
{
	u32 k, bpm;
	double end;
	bool cross = false;
	if (!sustained(pn->type) || !(pn->length > 0.0) || !s0->bpm_n) return;
	bpm = s0->bpm[0].bpm;
	for (k = 1; k < s0->bpm_n && s0->bpm[k].time_ms <= n->time_ms; k++) bpm = s0->bpm[k].bpm;
	if (!bpm) return;
	end = pj_ms_at(p, pn->beat + pn->length);
	if (bpm != pj_bpm_at(p, pn->beat)) cross = true;
	for (k = 1; k < p->ntempo && !cross; k++) {
		double tc = pj_ms_at(p, p->tempo_beat[k]);
		if (tc > (double)n->time_ms + 0.5 && tc < end) cross = true;          /* (one at the note's own ms is not inside) */
	}
	for (k = 1; k < s0->bpm_n && !cross; k++) if (s0->bpm[k].time_ms > n->time_ms && s0->bpm[k].time_ms < end) cross = true;
	if (cross) n->length = (float)((end - (double)n->time_ms) * (double)bpm / 60000.0);
}

typedef struct { const PjNote* n; u32 idx; } Ord;

static int cmp_ord(const void* a, const void* b)
{
	const Ord *x = (const Ord*)a, *y = (const Ord*)b;
	if (x->n->beat < y->n->beat) return -1;
	if (x->n->beat > y->n->beat) return 1;
	return x->idx < y->idx ? -1 : x->idx > y->idx ? 1 : 0;
}

/* ---- checks ------------------------------------------------------------------------------------- */

static bool two_hand(const PjNote* n) { return !n->adlib && (n->type == PJ_CRITICAL || n->type == PJ_DUAL_HOLD || (n->type == PJ_SLIDE && n->dual)); }

static void check_notes(const Project* p, const Ord* ord, u32 n, const char* F, PjIssues* is)
{
	u32 i, adlibs = 0;
	const PjNote *hold = NULL, *one_hand = NULL, *last = NULL;     /* the sustains in force; the one that ended last */
	for (i = 0; i < n; i++) {
		const PjNote* a = ord[i].n;
		if (a->adlib) adlibs++;
		if (hold && a->beat < hold->beat + hold->length - 1e-6)
			pj_issue(is, PJ_WARN, F, a->beat, "%s starts inside the %s at beat %g (no shipped chart does this)", type_name(a), type_name(hold), hold->beat);
		else if (one_hand && two_hand(a) && a->beat < one_hand->beat + one_hand->length - 1e-6)
			pj_issue(is, PJ_WARN, F, a->beat, "%s needs both hands during the %s at beat %g: a sure MISS", type_name(a), type_name(one_hand), one_hand->beat);
		else if (last && !a->adlib && a->beat < last->beat + last->length + 0.125 - 1e-6 && a->beat >= last->beat + last->length - 1e-6)
			/* none of the 403 base charts has a note less than 1/8 beat after a sustain ends:
			 * the hand is still on the button */
			pj_issue(is, PJ_WARN, F, a->beat, "%s comes less than 1/8 beat after the %s at beat %g ends: the hand is still holding (no shipped chart does this)",
			         type_name(a), type_name(last), last->beat);
		if (sustained(a->type) && !a->adlib) {
			if (!last || a->beat + a->length > last->beat + last->length) last = a;
			if (a->type == PJ_HOLD || a->type == PJ_DUAL_HOLD || a->type == PJ_BEAT || a->type == PJ_SLIDE_HOLD) {
				if (!hold || a->beat + a->length > hold->beat + hold->length) hold = a;
			}
			if (a->type == PJ_HOLD || a->type == PJ_SLIDE_HOLD || a->type == PJ_SCRATCH) {
				if (!one_hand || a->beat + a->length > one_hand->beat + one_hand->length) one_hand = a;
			}
		}
	}
	if (n && !adlibs) pj_issue(is, PJ_NOTE, F, NAN, "no AD-LIB: the game awards FULL CHAIN only with at least one AD-LIB hit");
}

/* the way: at most SB_WAY_POINTS points within its window (ahead and behind) at the slowest tempo */
static void check_way(const Project* p, const DatRailPt* r, u32 n, PjIssues* is)
{
	u32 i, j = 0, minbpm = 0xffffffffu, worst = 0, at = 0;
	double win;
	float most = p->way_beats;
	for (i = 0; i < p->nway_keys; i++) if (p->way_keys[i].beats > most) most = p->way_keys[i].beats;
	for (i = 0; i < p->ntempo; i++) if (p->tempo_bpm[i] < minbpm) minbpm = p->tempo_bpm[i];
	win = 2.0 * most * 60000.0 / (double)minbpm;
	for (i = 0; i < n; i++) {
		while (j < n && (double)r[j].time - (double)r[i].time <= win) j++;
		if (j - i > worst) { worst = j - i; at = r[i].time; }
	}
	if (worst > SB_WAY_POINTS)
		pj_game_limit(is, p->ugcc_only, PJ_ERROR, "course.json", pj_beat_at(p, at), "%u course points in the way's window: the games draw at most %u", worst, SB_WAY_POINTS);
}

int sb_note_view(const RenderCamKey* keys, u32 nk, const WchRail* rail, u32 nr, u32 t_ms, s32 at_ms, float dist_scale)
{
	RenderCamPose pose;
	float P[3], m[16], c[4], fw[3], d, len;
	int k;
	render_cam_rail_at(rail, nr, (s32)t_ms, P);
	render_cam_pose_at(keys, nk, rail, nr, at_ms, true, &pose);
	for (k = 0; k < 3; k++) pose.eye[k] = pose.target[k] + (pose.eye[k] - pose.target[k]) * dist_scale;
	for (k = 0; k < 3; k++) fw[k] = pose.target[k] - pose.eye[k];
	len = sqrtf(fw[0] * fw[0] + fw[1] * fw[1] + fw[2] * fw[2]);
	if (!(len > 1e-6f)) return 0;
	d = ((P[0] - pose.eye[0]) * fw[0] + (P[1] - pose.eye[1]) * fw[1] + (P[2] - pose.eye[2]) * fw[2]) / len;
	if (d < RENDER_CAM_NEAR) return 2;
	render_cam_mvp(&pose, 1.0f, dist_scale, m);
	render_cam_transform(m, P[0], P[1], P[2], c);
	if (!(fabsf(c[3]) > 1e-9f)) return 0;
	if (fabsf(c[0] / c[3]) > 1.0f || fabsf(c[1] / c[3]) > 1.0f) return 3;
	return fabsf(c[1] / c[3]) > 9.0f / 16.0f ? 1 : 0;
}

/* Notes off screen at their own time -- runs of them as one warning.  The
 * shipped charts keep 99.95 % (Wai Wai Party) and 99.45 % (GC1EX) of their
 * notes inside the 1:1 view at that moment, while over the 0.75 s before it a
 * sixth of them are outside it (the camera turns onto them): only the moment
 * of the hit is held to the view.  beats[i] is notes[i]'s beat as written. */
static void check_view(const Project* p, const DatNote* notes, const double* beats, u32 n, const RenderCamKey* keys, u32 nk,
                       const WchRail* rail, u32 nr, const char* F, PjIssues* is)
{
	static const char* const why_text[4] = { "", "outside the 1:1 view", "behind the camera", "off the screen" };
	u32 i, run = 0;
	double run_from = 0, run_to = 0;
	int why = 0;
	for (i = 0; i <= n; i++) {
		int bad = (i < n && !notes[i].flags) ? sb_note_view(keys, nk, rail, nr, notes[i].time_ms, (s32)notes[i].time_ms, p->cam_scale) : 0;
		if (bad && run && why == bad) { run++; run_to = beats[i]; continue; }
		if (run) {
			if (run == 1) pj_issue(is, PJ_WARN, F, run_from, "a note is %s when it is to be hit", why_text[why]);
			else pj_issue(is, PJ_WARN, F, run_from, "%u notes (to beat %g) are %s when they are to be hit", run, run_to, why_text[why]);
			run = 0;
		}
		if (bad) { run = 1; why = bad; run_from = run_to = beats[i]; }
	}
}

/* A camera blending its elevation through straight above or below the rider (90 + 180 k
 * degrees): the view's up turns over there, and the picture flips. */
static void check_camera(const Project* p, const DatCamKey* k, u32 n, PjIssues* is)
{
	u32 i;
	for (i = 0; i + 1 < n; i++) {
		double a = k[i].elev, b = k[i + 1].elev, lo = a < b ? a : b, hi = a < b ? b : a, m;
		if (k[i].interp != 2 || k[i].place == 4 || k[i + 1].place == 4) continue;
		m = ceil((lo - 90.0) / 180.0) * 180.0 + 90.0;           /* the first 90 + 180 k at or above lo */
		if (m > lo + 1e-3 && m < hi - 1e-3) {
			pj_issue(is, PJ_WARN, "camera.json", pj_beat_at(p, k[i].time_ms), "the camera's elevation passes %g degrees (straight %s the rider) on the way to beat %.2f: the picture turns over there",
			         m, fmod(fabs(m), 360.0) == 90.0 ? "over" : "under", pj_beat_at(p, k[i + 1].time_ms));
			return;
		}
	}
}

/* ---- the scene (section 9), the particles (5), the screen effects (6) ------------------------------- */

static void set_bytes(DatBytes* b, const char* s);

static void rail_pos(const DatRailPt* v, u32 n, double t, double out[3])
{
	u32 lo = 0, hi = n, i;
	double f;
	while (lo < hi) { u32 mid = (lo + hi) / 2; if ((double)v[mid].time <= t) lo = mid + 1; else hi = mid; }
	if (lo == 0) { out[0] = v[0].x; out[1] = v[0].y; out[2] = v[0].z; return; }
	i = lo - 1;
	if (i + 1 >= n) { out[0] = v[n - 1].x; out[1] = v[n - 1].y; out[2] = v[n - 1].z; return; }
	f = v[i + 1].time > v[i].time ? (t - v[i].time) / (double)(v[i + 1].time - v[i].time) : 0.0;
	out[0] = v[i].x + (v[i + 1].x - v[i].x) * f;
	out[1] = v[i].y + (v[i + 1].y - v[i].y) * f;
	out[2] = v[i].z + (v[i + 1].z - v[i].z) * f;
}

static DatKeyVec* vec_keys(u32 n)
{
	return (DatKeyVec*)calloc(n ? n : 1, sizeof(DatKeyVec));
}

/* One object of the scene: the model, where it is, how it looks, and its behaviours as key
 * channels (stage.c's evaluation: a run of loop-flagged keys repeats; visibility fades over
 * 250 ms into a changing key; ch1 translates, ch2 scales, ch3 rotates after the static ones). */
static void make_object(const Project* p, const PjObject* o, u32 model, const double pos[3], float yaw, double beat,
                        s32 loop_t0, double beat_ms, u32 color, DatObject* d)
{
	u32 k;
	memset(d, 0, sizeof *d);
	d->idA = model;
	d->idB = 0xffffffffu;
	d->wire = o->wire;
	d->pulse = o->hue;
	d->nofade = o->nofade;
	for (k = 0; k < 3; k++) { d->f[k] = (float)pos[k]; d->f[3 + k] = o->scale[k]; }
	d->f[6] = yaw;                                 /* about +Y (stage.c rotation_matrix: the first angle) */
	d->f[7] = -o->rot[0];                          /* about X, negated */
	d->f[8] = o->rot[2];                           /* about Z */
	d->f[9] = (float)((color >> 24) & 0xffu) / 255.0f;
	d->f[10] = (float)((color >> 16) & 0xffu) / 255.0f;
	d->f[11] = (float)((color >> 8) & 0xffu) / 255.0f;
	d->f[12] = (float)(color & 0xffu) / 255.0f;
	/* visibility: a window, faded in and out */
	if (o->has_show || o->has_near) {
		double a = o->has_show ? o->show[0] : beat - o->near_[0], b = o->has_show ? o->show[1] : beat + o->near_[1];
		d->vis = (DatKeyVis*)calloc(3, sizeof *d->vis);
		if (d->vis) {
			d->nvis = 3;
			d->vis[0].time = 0;
			d->vis[0].vis = 0;
			d->vis[1].time = ms_u(p, a);
			d->vis[1].vis = 1;
			d->vis[1].interp = 1;
			d->vis[2].time = ms_u(p, b) > d->vis[1].time ? ms_u(p, b) : d->vis[1].time + 1;
			d->vis[2].vis = 0;
			d->vis[2].interp = 1;
		}
	}
	/* bob: up and down, a cycle every two beats (a loop) */
	if (o->bob != 0.0f && (d->vec[0] = vec_keys(3)) != NULL) {
		d->nvec[0] = 3;
		for (k = 0; k < 3; k++) {
			d->vec[0][k].time = (u32)(loop_t0 + k * beat_ms);
			d->vec[0][k].loop = 1;
			d->vec[0][k].interp = 1;
			d->vec[0][k].v[1] = k == 1 ? o->bob : 0.0f;
		}
	}
	/* pulse: bigger on the beat, back by the half beat, held to the next (a loop) */
	if (o->pulse != 0.0f && (d->vec[1] = vec_keys(3)) != NULL) {
		d->nvec[1] = 3;
		for (k = 0; k < 3; k++) {
			float sc = k == 1 ? 1.0f : 1.0f + o->pulse;
			d->vec[1][k].time = (u32)(loop_t0 + (k == 1 ? 0.5 : k) * beat_ms);
			d->vec[1][k].loop = 1;
			d->vec[1][k].interp = k == 0 ? 1 : 0;
			d->vec[1][k].v[0] = d->vec[1][k].v[1] = d->vec[1][k].v[2] = sc;
		}
	}
	/* spin: a whole turn about the object's own up in 360 / spin beats (a loop) */
	if (o->spin != 0.0f && (d->vec[2] = vec_keys(2)) != NULL) {
		double period = 360.0 / fabs(o->spin) * beat_ms;
		d->nvec[2] = 2;
		d->vec[2][0].time = (u32)loop_t0;
		d->vec[2][1].time = (u32)(loop_t0 + period);
		d->vec[2][0].loop = d->vec[2][1].loop = 1;
		d->vec[2][0].interp = d->vec[2][1].interp = 1;
		d->vec[2][1].v[0] = o->spin > 0.0f ? 360.0f : -360.0f;
	}
	/* fade: the colour to clear over a stretch */
	if (o->has_fade && (d->col = (DatKeyCol*)calloc(3, sizeof *d->col)) != NULL) {
		d->ncol = 3;
		d->col[0].time = 0;
		d->col[0].rgba = color;
		d->col[1].time = ms_u(p, o->fade[0]);
		d->col[1].rgba = color;
		d->col[1].interp = 1;
		d->col[2].time = ms_u(p, o->fade[1]) > d->col[1].time ? ms_u(p, o->fade[1]) : d->col[1].time + 1;
		d->col[2].rgba = color & 0xffffff00u;
	}
}

/* ---- fake notes: a note marked "fake" is not judged; it is drawn as stage objects that look like it ----
 *
 * The head, a model of the note's shape in its colour, stands where the note would be (the rail at its
 * time) and turns to face the camera every moment, as the games' marks do (they are camera-facing quads of
 * a set size in world units: 0.62 across, 0.82 for a CRITICAL or DUAL HOLD -- PlayfieldRenderer.cs); the
 * approach ring shrinks onto it over its last 0.36 s (0.61 to 0.235 units, render_ring_radius_world).
 * Both show from the note's appearance to its time.  The models are UGCC's own (sb_fake_models). */

const char* const sb_fake_names[SB_FAKE_MODELS] = { "ugcc_fake_ring", "ugcc_fake_slide", "ugcc_fake_gear", "ugcc_fake_approach" };

typedef struct { float* v; u32 nv, cap; u32* t; u32 nt, tcap; } Geo;

static void geo_v(Geo* g, float x, float y)
{
	if (g->nv == g->cap) { g->cap = g->cap ? g->cap * 2 : 256; g->v = (float*)realloc(g->v, (size_t)g->cap * 12); }
	g->v[g->nv * 3] = x; g->v[g->nv * 3 + 1] = y; g->v[g->nv * 3 + 2] = 0.0f;
	g->nv++;
}

static void geo_t(Geo* g, u32 a, u32 b, u32 c)
{
	if (g->nt + 3 > g->tcap) { g->tcap = g->tcap ? g->tcap * 2 : 768; g->t = (u32*)realloc(g->t, (size_t)g->tcap * 4); }
	g->t[g->nt++] = a; g->t[g->nt++] = b; g->t[g->nt++] = c;
}

/* a band between two outlines of n points each (closed), facing +z */
static void geo_band(Geo* g, const float* in, const float* out, u32 n)
{
	u32 base = g->nv, i;
	for (i = 0; i < n; i++) { geo_v(g, in[i * 2], in[i * 2 + 1]); geo_v(g, out[i * 2], out[i * 2 + 1]); }
	for (i = 0; i < n; i++) {
		u32 a = base + i * 2, b = base + ((i + 1) % n) * 2;
		geo_t(g, a, a + 1, b + 1);
		geo_t(g, a, b + 1, b);
	}
}

static void geo_ring(Geo* g, float r0, float r1, u32 n)
{
	float* a = (float*)malloc((size_t)n * 16);
	u32 i;
	for (i = 0; i < n; i++) {
		float t = 6.2831853f * i / n;
		a[i * 2] = r0 * sinf(t); a[i * 2 + 1] = r0 * cosf(t);
		a[n * 2 + i * 2] = r1 * sinf(t); a[n * 2 + i * 2 + 1] = r1 * cosf(t);
	}
	geo_band(g, a, a + n * 2, n);
	free(a);
}

bool sb_fake_models(SbModel out[SB_FAKE_MODELS])
{
	int k;
	memset(out, 0, sizeof(SbModel) * SB_FAKE_MODELS);
	for (k = 0; k < SB_FAKE_MODELS; k++) {
		Geo g = { 0 };
		TumoFile t;
		u32 i;
		switch (k) {
		case 0: geo_ring(&g, 0.72f, 1.0f, 40); break;                       /* HIT, HOLD ...: a ring */
		case 1: {                                                           /* SLIDE: a diamond and its arrow, up */
			u32 b = g.nv;
			geo_v(&g, 0, 1); geo_v(&g, 1, 0); geo_v(&g, 0, -1); geo_v(&g, -1, 0);
			geo_t(&g, b, b + 1, b + 2);
			geo_t(&g, b, b + 2, b + 3);
			b = g.nv;
			geo_v(&g, -0.55f, 1.15f); geo_v(&g, 0.55f, 1.15f); geo_v(&g, 0.0f, 1.75f);
			geo_t(&g, b, b + 1, b + 2);
			break;
		}
		case 2: {                                                           /* CRITICAL, DUAL HOLD: a gear */
			geo_ring(&g, 0.55f, 0.8f, 40);
			for (i = 0; i < 8; i++) {
				float a0 = 6.2831853f * (i + 0.3f) / 8, a1 = 6.2831853f * (i + 0.7f) / 8;
				u32 b = g.nv;
				geo_v(&g, 0.78f * sinf(a0), 0.78f * cosf(a0)); geo_v(&g, 0.78f * sinf(a1), 0.78f * cosf(a1));
				geo_v(&g, 1.0f * sinf(a1), 1.0f * cosf(a1)); geo_v(&g, 1.0f * sinf(a0), 1.0f * cosf(a0));
				geo_t(&g, b, b + 2, b + 1); geo_t(&g, b, b + 3, b + 2);
			}
			break;
		}
		default: geo_ring(&g, 0.92f, 1.0f, 64); break;                      /* the approach ring */
		}
		if (!g.v || !g.t || !tumo_from_mesh(g.v, g.nv, g.t, g.nt / 3, NULL, 0, &t)) { free(g.v); free(g.t); return false; }
		tumo_stats(&t, &out[k].st);
		out[k].bytes = tumo_write(&t, &out[k].n);
		for (i = 0; i < 3; i++) { out[k].mn[i] = i < 2 ? -1.0f : 0.0f; out[k].mx[i] = i < 2 ? 1.0f : 0.0f; }
		tumo_free(&t);
		free(g.v);
		free(g.t);
		if (!out[k].bytes) return false;
	}
	return true;
}

bool sb_uses_fakes(const Project* p)
{
	int d;
	u32 i;
	for (d = 0; d < PJ_DIFFS; d++)
		for (i = 0; i < p->charts[d].n; i++) if (p->charts[d].notes[i].fake && !p->charts[d].notes[i].adlib) return true;
	return false;
}

/* the scene's angles (stage.c rotation_matrix: R = Ry(a0) Rx(-a1) Rz(a2), degrees) of a rotation whose columns
 * are the basis x, y, z */
static void euler_of(const double x[3], const double y[3], const double z[3], float out[3])
{
	/* R[r][c]: column c is x / y / z */
	double r02 = z[0], r12 = z[1], r22 = z[2], r10 = x[1], r11 = y[1], b;
	if (r12 > 1.0) r12 = 1.0;
	if (r12 < -1.0) r12 = -1.0;
	b = asin(-r12);
	out[0] = (float)(atan2(r02, r22) / D2R);
	out[1] = (float)(-b / D2R);
	out[2] = (float)(atan2(r10, r11) / D2R);
}

static double unwrap(double a, double prev) { while (a - prev > 180.0) a -= 360.0; while (a - prev < -180.0) a += 360.0; return a; }

static u32 fake_model_slot(DatS9* s9, int kind)
{
	u32 m;
	const char* name = sb_fake_names[kind];
	for (m = 0; m < s9->nA && !(s9->A[m].n == strlen(name) && !memcmp(s9->A[m].b, name, s9->A[m].n)); m++) {}
	if (m == s9->nA) set_bytes(&s9->A[s9->nA++], name);
	return m;
}

/* one fake note's head (and, `ring`, its approach ring) facing the camera from t0 to t; theta the screen angle of
 * its arrow (a slide) */
static void make_fake(const Project* p, DatS9* s9, u32 model, const double pos[3], u32 rgba, float size, u32 t0, u32 t, float theta,
                      bool ring, const RenderCamKey* rk, u32 nk, const WchRail* wr, u32 nr, double step_ms)
{
	DatObject* d = &s9->obj[s9->nobj++];
	u32 nkeys = (u32)ceil((t - t0) / step_ms) + 1, i, k;
	float prev[3] = { 0, 0, 0 };
	memset(d, 0, sizeof *d);
	d->idA = model;
	d->idB = 0xffffffffu;
	d->nofade = 1;
	for (k = 0; k < 3; k++) { d->f[k] = (float)pos[k]; d->f[3 + k] = ring ? 1.0f : size; }
	d->f[9] = ((rgba >> 24) & 0xffu) / 255.0f;
	d->f[10] = ((rgba >> 16) & 0xffu) / 255.0f;
	d->f[11] = ((rgba >> 8) & 0xffu) / 255.0f;
	d->f[12] = (rgba & 0xffu) / 255.0f;
	if ((d->vis = (DatKeyVis*)calloc(3, sizeof *d->vis)) != NULL) {
		d->nvis = 3;
		d->vis[1].time = t0;
		d->vis[1].vis = 1;
		d->vis[2].time = t > t0 ? t : t0 + 1;
	}
	/* turned to the camera: the head's x along the screen's right, y its up, z to the eye; a slide's arrow
	 * turned clockwise on the screen by its angle */
	if ((d->vec[2] = vec_keys(nkeys)) != NULL) {
		d->nvec[2] = nkeys;
		for (i = 0; i < nkeys; i++) {
			u32 at = i + 1 == nkeys ? t : t0 + (u32)(i * step_ms);
			RenderCamPose ps;
			double f[3], up[3], x[3], y[3], z[3], len, c0 = cos(-theta * D2R), s0 = sin(-theta * D2R), rx[3], ry[3];
			float e[3];
			render_cam_pose_at(rk, nk, wr, nr, (s32)at, true, &ps);
			for (k = 0; k < 3; k++) { f[k] = ps.target[k] - ps.eye[k]; up[k] = ps.up[k]; }
			len = sqrt(f[0] * f[0] + f[1] * f[1] + f[2] * f[2]);
			if (len < 1e-9) len = 1.0;
			for (k = 0; k < 3; k++) { f[k] /= len; z[k] = -f[k]; }
			x[0] = f[1] * up[2] - f[2] * up[1]; x[1] = f[2] * up[0] - f[0] * up[2]; x[2] = f[0] * up[1] - f[1] * up[0];
			len = sqrt(x[0] * x[0] + x[1] * x[1] + x[2] * x[2]);
			if (len < 1e-9) { x[0] = 1; x[1] = 0; x[2] = 0; len = 1.0; }
			for (k = 0; k < 3; k++) x[k] /= len;
			y[0] = x[1] * f[2] - x[2] * f[1]; y[1] = x[2] * f[0] - x[0] * f[2]; y[2] = x[0] * f[1] - x[1] * f[0];
			/* the roll on the screen: about z by -theta */
			for (k = 0; k < 3; k++) { rx[k] = c0 * x[k] + s0 * y[k]; ry[k] = -s0 * x[k] + c0 * y[k]; }
			euler_of(rx, ry, z, e);
			for (k = 0; k < 3; k++) { if (i) e[k] = (float)unwrap(e[k], prev[k]); prev[k] = e[k]; }
			d->vec[2][i].time = at;
			d->vec[2][i].interp = 1;
			memcpy(d->vec[2][i].v, e, sizeof e);
		}
	}
	/* the approach ring: 0.61 units until 0.36 s before the note, then shrinking to 0.235 at it */
	if (ring && (d->vec[1] = vec_keys(2)) != NULL) {
		u32 a = t > t0 + 360u ? t - 360u : t0;
		d->nvec[1] = 2;
		d->vec[1][0].time = a;
		d->vec[1][0].interp = 1;
		d->vec[1][1].time = t > a ? t : a + 1;
		for (k = 0; k < 3; k++) { d->vec[1][0].v[k] = 0.61f; d->vec[1][1].v[k] = 0.235f; }
	}
	(void)p;
}

/* the chart's fake notes into the scene (s9 has room: 3 objects each) */
static void add_fakes(const Project* p, const PjChart* ch, DatChart* c, const RenderCamKey* rk, const WchRail* wr)
{
	u32 i;
	for (i = 0; i < ch->n; i++) {
		const PjNote* pn = &ch->notes[i];
		DatNote dn;
		double pos[3], at = pj_ms_at(p, pn->beat), appear = pn->appear > 0.0f ? pn->appear : 8.0f, step;
		s64 t = ms_of(p, pn->beat), t0 = ms_of(p, pn->beat - appear);
		int kind = pn->type == PJ_SLIDE || pn->type == PJ_SLIDE_HOLD ? 1 : pn->type == PJ_CRITICAL || pn->type == PJ_DUAL_HOLD ? 2 : 0;
		float size = kind == 2 ? 0.41f : 0.31f;
		if (!pn->fake || pn->adlib || t < 0) continue;
		if (t0 < 0) t0 = 0;
		make_note(p, pn, (u32)t, &dn);                              /* its colour, as a real one */
		rail_pos(c->s2, c->n2, at, pos);
		step = beat_ms(p, pn->beat) / 4.0;
		if (step < 50.0) step = 50.0;
		make_fake(p, &c->s9, fake_model_slot(&c->s9, kind), pos, dn.color, size, (u32)t0, (u32)t, kind == 1 ? pn->dir : 0.0f, false, rk, c->n4, wr, c->n2, step);
		if (kind == 1 && pn->dual)
			make_fake(p, &c->s9, fake_model_slot(&c->s9, kind), pos, dn.color, size, (u32)t0, (u32)t, pn->dir2, false, rk, c->n4, wr, c->n2, step);
		make_fake(p, &c->s9, fake_model_slot(&c->s9, 3), pos, 0xffffff80u, 1.0f, (u32)t0, (u32)t, 0.0f, true, rk, c->n4, wr, c->n2, step);
	}
}

/* Section 9 from the project's objects (each repeat and mirror its own object) and the chart's fake notes,
 * table A the models used, table B the one empty name every shipped chart has; the budget checks. */
/* a model's slot in table A, added when it is not there yet */
static u32 model_slot(DatS9* s9, const char* name)
{
	u32 m, n = (u32)strlen(name);
	for (m = 0; m < s9->nA && !(s9->A[m].n == n && !memcmp(s9->A[m].b, name, n)); m++) {}
	if (m == s9->nA) set_bytes(&s9->A[s9->nA++], name);
	return m;
}

/* two RRGGBBAA colours multiplied (a picture's colour by its object's) */
static u32 rgba_mul(u32 a, u32 b)
{
	u32 r = 0, k;
	for (k = 0; k < 32; k += 8) r |= ((((a >> k) & 255u) * ((b >> k) & 255u) + 127u) / 255u) << k;
	return r;
}

static bool build_scene(const Project* p, const PjChart* ch, DatChart* c, const RenderCamKey* rk, const WchRail* wr, PjIssues* is)
{
	DatS9* s9 = &c->s9;
	u32 i, k, total = 0, keys = 0, nfake = 0;
	u32 nlayers = 0;
	SbModel* pics = NULL;
	double b0 = ceil(pj_beat_at(p, 0.0) - 1e-9), beat_ms = 60000.0 / (double)pj_bpm_at(p, b0);
	s32 t0 = (s32)ms_u(p, b0);
	const char* F = "stage.json";
	memset(s9, 0, sizeof *s9);
	/* table B: a game's own as an import keeps it, else the one empty name every shipped chart has */
	s9->nB = p->ntable_b ? p->ntable_b : 1;
	s9->B = (DatBytes*)calloc(s9->nB, sizeof *s9->B);
	if (!s9->B) return false;
	if (p->ntable_b) for (i = 0; i < p->ntable_b; i++) set_bytes(&s9->B[i], p->table_b[i]);
	else s9->B[0].b = (u8*)calloc(1, 1);
	for (i = 0; i < ch->n; i++) if (ch->notes[i].fake && !ch->notes[i].adlib) nfake += ch->notes[i].dual ? 3 : 2;
	if (!p->nobjs && !nfake && !p->nscene) return true;
	/* the pictures' colours: a model and an object each (sb_picture_from_file; none when it did not make -- the
	 * models' build says why) */
	pics = (SbModel*)calloc(p->nmodels ? p->nmodels : 1, sizeof *pics);
	if (!pics) return false;
	for (i = 0; i < p->nmodels; i++) {
		char path[1400], why[200];
		bool used = false;
		if (!p->models[i].picture) continue;
		for (k = 0; k < p->nobjs && !used; k++) used = p->objs[k].custom == (s32)i;
		if (used && u_resolve(path, sizeof path, p->folder, p->models[i].file) && u_is_file(path)) sb_picture_from_file(path, &p->models[i], &pics[i], why, sizeof why);
		nlayers += pics[i].nlayers;
	}
	for (i = 0; i < p->nobjs; i++) {
		const PjObject* o = &p->objs[i];
		u32 copies = 1, per = o->custom >= 0 && p->models[o->custom].picture ? pics[o->custom].nlayers : 1;
		if (o->on_course && o->every > 0.0 && o->until > o->at) copies = (u32)floor((o->until - o->at) / o->every + 1e-9) + 1;
		if (!o->on_course && o->scatter) copies = o->scatter;
		total += copies * (o->mirror ? 2 : 1) * per;
	}
	if (total > (p->ugcc_only ? 200000u : 20000u)) {
		pj_issue(is, PJ_ERROR, F, NAN, "%u objects: far past %s (check \"every\" and \"until\")", total, p->ugcc_only ? "what UGCC draws smoothly" : "the games' 1,700");
		for (i = 0; i < p->nmodels; i++) sb_model_free(&pics[i]);
		free(pics);
		return false;
	}
	s9->A = (DatBytes*)calloc(p->nobjs + p->nscene + SB_FAKE_MODELS + nlayers, sizeof *s9->A);
	s9->obj = (DatObject*)calloc(total + nfake + p->nscene + 1, sizeof *s9->obj);
	if (!s9->A || !s9->obj) { for (i = 0; i < p->nmodels; i++) sb_model_free(&pics[i]); free(pics); return false; }
	/* a game's own scene first (an import's: its parents are indices into it), its keys' beats made ms */
	for (i = 0; i < p->nscene; i++) {
		const PjSceneObj* so = &p->scene[i];
		const char* mname = so->custom >= 0 ? p->models[so->custom].game_name : so->model;
		DatObject* d = &s9->obj[s9->nobj++];
		u32 model = 0xffffffffu, ch2;
		if (mname[0]) {
			for (model = 0; model < s9->nA && !(s9->A[model].n == strlen(mname) && !memcmp(s9->A[model].b, mname, s9->A[model].n)); model++) {}
			if (model == s9->nA) set_bytes(&s9->A[s9->nA++], mname);
		}
		d->idA = model;
		d->idB = so->b >= 0 ? (u32)so->b : 0xffffffffu;
		d->wire = so->wire;
		d->pulse = so->pulse;
		d->nofade = so->nofade;
		memcpy(d->f, so->f, sizeof d->f);
		if (so->nk[0] && (d->vis = (DatKeyVis*)calloc(so->nk[0], sizeof *d->vis)) != NULL) {
			d->nvis = so->nk[0];
			for (k = 0; k < so->nk[0]; k++) {
				d->vis[k].time = ms_u(p, so->k[0][k].beat);
				d->vis[k].loop = so->k[0][k].loop;
				d->vis[k].interp = so->k[0][k].interp;
				d->vis[k].vis = (u8)so->k[0][k].v[0];
			}
		}
		/* hidden in the editor: one key, never visible (the object stays: its children move with it) */
		if (so->hidden) {
			free(d->vis);
			d->vis = (DatKeyVis*)calloc(1, sizeof *d->vis);
			d->nvis = d->vis ? 1 : 0;
		}
		for (ch2 = 0; ch2 < 3; ch2++) {
			const PjSceneKey* src = so->k[1 + ch2];
			if (!so->nk[1 + ch2] || (d->vec[ch2] = vec_keys(so->nk[1 + ch2])) == NULL) continue;
			d->nvec[ch2] = so->nk[1 + ch2];
			for (k = 0; k < d->nvec[ch2]; k++) {
				d->vec[ch2][k].time = ms_u(p, src[k].beat);
				d->vec[ch2][k].loop = src[k].loop;
				d->vec[ch2][k].interp = src[k].interp;
				memcpy(d->vec[ch2][k].v, src[k].v, sizeof d->vec[ch2][k].v);
			}
		}
		if (so->nk[4] && (d->col = (DatKeyCol*)calloc(so->nk[4], sizeof *d->col)) != NULL) {
			d->ncol = so->nk[4];
			for (k = 0; k < so->nk[4]; k++) {
				d->col[k].time = ms_u(p, so->k[4][k].beat);
				d->col[k].loop = so->k[4][k].loop;
				d->col[k].interp = so->k[4][k].interp;
				d->col[k].rgba = so->k[4][k].rgba;
			}
		}
	}
	for (i = 0; i < p->nobjs; i++) {
		const PjObject* o = &p->objs[i];
		const char* mname = o->custom >= 0 ? p->models[o->custom].game_name : o->model;
		u32 model[32], color[32], nm = 1, m;
		double b;
		if (o->custom >= 0 && p->models[o->custom].picture) {
			/* a picture: an object per colour, its colour that colour times the object's */
			const SbModel* pc = &pics[o->custom];
			nm = pc->nlayers;
			for (m = 0; m < nm; m++) {
				char ln[48];
				snprintf(ln, sizeof ln, "%s_%u", mname, (unsigned)m + 1);
				model[m] = model_slot(s9, ln);
				color[m] = rgba_mul(pc->layer_rgba[m], o->color);
			}
		} else {
			model[0] = model_slot(s9, mname);
			color[0] = o->color;
		}
		if (!nm) continue;
		for (b = o->at;; b += o->every) {
			int side;
			for (side = 0; side < (o->mirror ? 2 : 1); side++) {
				double pos[3], h = 0.0;
				float yaw = o->rot[1];
				if (o->on_course) {
					double P[3], t = pj_ms_at(p, b), ox = side ? -o->off[0] : o->off[0], c0, s0;
					rail_pos(c->s2, c->n2, t, P);
					h = rail_heading(c->s2, c->n2, t, p->course.heading);
					c0 = cos(h * D2R);
					s0 = sin(h * D2R);
					/* right (-cos h, 0, sin h), up, ahead (sin h, 0, cos h) */
					pos[0] = P[0] - ox * c0 + o->off[2] * s0;
					pos[1] = P[1] + o->off[1];
					pos[2] = P[2] + ox * s0 + o->off[2] * c0;
					if (o->face) yaw += (float)h;
					if (side) yaw = -yaw + (o->face ? 2.0f * (float)h : 0.0f);
				} else {
					memcpy(pos, (double[3]){ o->pos[0] * (side ? -1.0 : 1.0), o->pos[1], o->pos[2] }, sizeof pos);
				}
				if (!o->on_course && o->scatter) {
					/* scattered round pos: a hash of the seed and the copy, the same every build */
					u32 j;
					for (j = 0; j < o->scatter; j++) {
						double q[3];
						u32 h = o->seed * 2654435761u + j * 40503u + 1u, a;
						for (a = 0; a < 3; a++) {
							h ^= h >> 15; h *= 2246822519u; h ^= h >> 13; h *= 3266489917u; h ^= h >> 16;
							q[a] = pos[a] + ((a == 1 ? 0.0 : -0.5) + (h & 0xffffu) / 65536.0) * o->spread[a];
						}
						for (m = 0; m < nm; m++) make_object(p, o, model[m], q, yaw + (float)((h >> 16) % 360u), b, t0, beat_ms, color[m], &s9->obj[s9->nobj++]);
					}
					continue;
				}
				for (m = 0; m < nm; m++) make_object(p, o, model[m], pos, yaw, b, t0, beat_ms, color[m], &s9->obj[s9->nobj++]);
			}
			if (!(o->on_course && o->every > 0.0) || b + o->every > o->until + 1e-9) break;
		}
	}
	for (i = 0; i < p->nmodels; i++) sb_model_free(&pics[i]);
	free(pics);
	if (nfake) add_fakes(p, ch, c, rk, wr);
	for (i = 0; i < s9->nobj; i++) {
		keys += s9->obj[i].nvis + s9->obj[i].ncol;
		for (k = 0; k < 3; k++) keys += s9->obj[i].nvec[k];
	}
	/* the budgets the shipped stages keep (docs/chart-editor.md 5) */
	/* errors past the biggest shipped stage of any game (53 models; GC4 MAX's 2,955 objects and 110,135 keys), warnings past
	 * Wai Wai Party's biggest (2,904 objects, 47,137 keys) and past the safe numbers */
	if (s9->nA > 53) pj_game_limit(is, p->ugcc_only, PJ_ERROR, F, NAN, "%u models: the shipped stages use 53 at the most; keep to 32", (unsigned)s9->nA);
	else if (s9->nA > 32) pj_game_limit(is, p->ugcc_only, PJ_WARN, F, NAN, "%u models: over the 32 that keep a stage safe everywhere (48 in all but one shipped stage)", (unsigned)s9->nA);
	if (s9->nobj > 2955) pj_game_limit(is, p->ugcc_only, PJ_ERROR, F, NAN, "%u objects: over the 2,955 of the biggest shipped stage", (unsigned)s9->nobj);
	else if (s9->nobj > 2904) pj_game_limit(is, p->ugcc_only, PJ_WARN, F, NAN, "%u objects: over the 2,904 of Wai Wai Party's biggest stage (only the arcade's have more)", (unsigned)s9->nobj);
	else if (s9->nobj > 1700) pj_game_limit(is, p->ugcc_only, PJ_WARN, F, NAN, "%u objects: over the 1,700 the shipped stages stay under (99 in 100)", (unsigned)s9->nobj);
	else if (s9->nobj > 700) pj_game_limit(is, p->ugcc_only, PJ_WARN, F, NAN, "%u objects: over the 700 that keep a stage safe everywhere", (unsigned)s9->nobj);
	if (keys > 110135) pj_game_limit(is, p->ugcc_only, PJ_ERROR, F, NAN, "%u keys: over the most any shipped stage has (110,135)", keys);
	else if (keys > 47137) pj_game_limit(is, p->ugcc_only, PJ_WARN, F, NAN, "%u keys: over the 47,137 of Wai Wai Party's biggest stage (only the arcade's have more)", keys);
	else if (keys > 20000) pj_game_limit(is, p->ugcc_only, PJ_WARN, F, NAN, "%u keys: over the 20,000 that keep a stage safe everywhere", keys);
	if (p->ntempo > 1) {
		for (i = 0; i < p->nobjs; i++)
			if (p->objs[i].pulse != 0.0f || p->objs[i].spin != 0.0f || p->objs[i].bob != 0.0f) {
				pj_issue(is, PJ_NOTE, F, NAN, "pulse, spin and bob keep the first tempo's beat: after a tempo change they drift off the beat");
				break;
			}
	}
	return true;
}

static void build_fx(const Project* p, DatChart* c)
{
	u32 i;
	if (p->nfx && (c->s6 = (DatS6*)calloc(p->nfx, sizeof *c->s6)) != NULL) {
		c->n6 = p->nfx;
		for (i = 0; i < p->nfx; i++) { c->s6[i].time = ms_u(p, p->fx[i].beat); c->s6[i].kind = p->fx[i].kind; c->s6[i].rgba = p->fx[i].rgba; }
	}
	if (p->nparts && (c->s5 = (DatS5*)calloc(p->nparts, sizeof *c->s5)) != NULL) {
		c->n5 = p->nparts;
		for (i = 0; i < p->nparts; i++) {
			const PjParticles* q = &p->parts[i];
			DatS5* r = &c->s5[i];
			r->time = ms_u(p, q->beat);
			r->a = q->a;                                   /* 1, the corpus' most common, unless a game's own is kept */
			r->mode = q->mode;
			r->res = q->res >= 0 ? (u32)q->res : 33 + q->sprite;   /* the effect list's 34..38 */
			r->rgba = q->rgba;
			r->f[0] = q->drift[0]; r->f[1] = q->drift[1]; r->f[2] = q->drift[2];
			r->f[3] = q->every;
			r->f[4] = q->life;
			r->d = q->size;
		}
	}
}

/* ---- one chart ------------------------------------------------------------------------------------ */

static void set_bytes(DatBytes* b, const char* s)
{
	b->n = (u32)strlen(s);
	b->b = (u8*)malloc(b->n ? b->n : 1);
	if (b->b) memcpy(b->b, s, b->n);
	else b->n = 0;
}

static void timing_lists(DatTimingList lists[4], int diff);

/* the chart's own timing lists as an import kept them, else the build's */
static void chart_timing(DatTimingList lists[4], const PjChart* ch, int diff)
{
	int k;
	u32 i;
	if (!ch->has_timing) { timing_lists(lists, diff); return; }
	for (k = 0; k < 4; k++) {
		lists[k].n = ch->ntiming[k];
		lists[k].e = (DatTiming*)calloc(ch->ntiming[k] ? ch->ntiming[k] : 1, sizeof *lists[k].e);
		if (!lists[k].e) { lists[k].n = 0; continue; }
		for (i = 0; i < ch->ntiming[k]; i++) {
			lists[k].e[i].time = ch->timing[k][i].time;
			lists[k].e[i].kind = ch->timing[k][i].kind;
			lists[k].e[i].value = ch->timing[k][i].value;
		}
	}
}

static void timing_lists(DatTimingList lists[4], int diff)
{
	static const u32 kind[4] = { 0, 0, 0, 3 };
	float v[4];
	int k;
	v[0] = 0.5f; v[1] = k_unmute[diff]; v[2] = k_unmute[diff]; v[3] = 1.5f;
	for (k = 0; k < 4; k++) {
		lists[k].n = 1;
		lists[k].e = (DatTiming*)calloc(1, sizeof *lists[k].e);
		if (!lists[k].e) { lists[k].n = 0; continue; }
		lists[k].e[0].kind = kind[k];
		lists[k].e[0].value = v[k];
	}
}

/* the song's name as the chart names it (section 0): ASCII, at most 31 bytes */
static void ascii_name(const Project* p, char out[32])
{
	const char* b = u_basename(p->folder);
	size_t i, k = 0;
	for (i = 0; b[i] && k < 31; i++) {
		unsigned char c = (unsigned char)b[i];
		if (b[i] == '.' && !strcmp(b + i, ".ugcproj")) break;
		out[k++] = (c > ' ' && c < 0x7f) ? (char)c : '_';
	}
	out[k] = '\0';
}

bool sb_build_chart(const Project* p, int diff, u32 music_ms, double from_beat, DatChart* c, DatSidecar* s, PjIssues* is)
{
	const PjChart* ch;
	char F[48], name[32];
	Ord* ord = NULL;
	double* nbeats = NULL;
	Rail rail;
	RenderCamKey* rk = NULL;
	WchRail* wr = NULL;
	u32 i, k, end_ms, last_end = 0, npart = 0, nord = 0, errors0 = is ? is->errors : 0;
	DatSideBlock* blk;
	memset(c, 0, sizeof *c);
	memset(s, 0, sizeof *s);
	if (diff < 0 || diff >= PJ_DIFFS || !p->charts[diff].present) return false;
	ch = &p->charts[diff];
	snprintf(F, sizeof F, "charts/%s.json", pj_diff_names[diff]);
	ascii_name(p, name);
	if (!ch->n) { pj_issue(is, PJ_ERROR, F, NAN, "no notes"); return false; }

	/* the notes in time order; their ms */
	ord = (Ord*)malloc(ch->n * sizeof *ord);
	nbeats = (double*)malloc(ch->n * sizeof *nbeats);
	c->notes = (DatNote*)calloc(ch->n, sizeof *c->notes);
	if (!ord || !nbeats || !c->notes || !game_tempo(p, ch, &c->s0)) { free(ord); free(nbeats); pj_issue(is, PJ_ERROR, F, NAN, "out of memory"); return false; }
	for (i = 0; i < ch->n; i++) if (!ch->notes[i].fake) { ord[nord].n = &ch->notes[i]; ord[nord].idx = i; nord++; }      /* a fake note is scenery */
	if (!nord) { free(ord); free(nbeats); pj_issue(is, PJ_ERROR, F, NAN, "no notes to play (fake notes are only scenery)"); return false; }
	qsort(ord, nord, sizeof *ord, cmp_ord);
	for (i = 0; i < nord; i++) {
		const PjNote* pn = ord[i].n;
		s64 t = ms_of(p, pn->beat), e = t;
		if (!isnan(from_beat) && pn->beat < from_beat - 1e-9) continue;   /* a playtest from later on */
		if (t < 0) { pj_issue(is, PJ_ERROR, F, pn->beat, "%s before the music starts (%lld ms)", type_name(pn), (long long)t); continue; }
		if (c->nnotes && (u32)t <= c->notes[c->nnotes - 1].time_ms) {
			pj_issue(is, PJ_ERROR, F, pn->beat, "%s at the same millisecond as the note before it (%lld ms): the games take one note per time; a chord is a CRITICAL, DUAL HOLD or a slide's dir2",
			         type_name(pn), (long long)t);
			continue;
		}
		make_note(p, pn, (u32)t, &c->notes[c->nnotes]);
		game_length(p, &c->s0, pn, &c->notes[c->nnotes]);
		c->notes[c->nnotes].chain = c->nnotes + 1;              /* the running number of chainable notes */
		nbeats[c->nnotes] = pn->beat;
		c->nnotes++;
		if (pn->dual) npart++;
		if (sustained(pn->type)) e = ms_of(p, pn->beat + pn->length);
		if (pn->type == PJ_MULTI) e = ms_of(p, pn->beat + pn->hits * (double)pn->spacing);
		if ((u32)e > last_end) last_end = (u32)e;
	}
	check_notes(p, ord, nord, F, is);
	if (!c->nnotes && !isnan(from_beat)) pj_issue(is, PJ_ERROR, F, from_beat, "no notes from here on to play");

	/* where the stage ends: the project's end, else the music's, never before the last note is done */
	if (!isnan(p->end_beat)) end_ms = (u32)(ms_of(p, p->end_beat) > 0 ? ms_of(p, p->end_beat) : 0);
	else if (music_ms) end_ms = music_ms;
	else end_ms = last_end + (u32)(8.0f * beat_ms(p, pj_beat_at(p, last_end)));
	if (end_ms < last_end + 500) {
		if (!isnan(p->end_beat)) pj_issue(is, PJ_ERROR, "project.json", p->end_beat, "\"end\" is before the last note is done (beat %.2f)", pj_beat_at(p, last_end));
		else pj_issue(is, PJ_WARN, "project.json", NAN, "the music ends before the last note is done: the stage runs on past it, silent");
		end_ms = last_end + (u32)(4.0f * beat_ms(p, pj_beat_at(p, last_end)));
	}

	/* the course and the camera */
	if (!build_rail(p, end_ms, &rail, is)) { free(ord); free(nbeats); free(rail.v); return false; }
	c->s2 = rail.v;
	c->n2 = rail.n;
	check_way(p, c->s2, c->n2, is);
	c->s4 = build_camera(p, c->s2, c->n2, &c->n4);
	rk = (RenderCamKey*)calloc(c->n4 ? c->n4 : 1, sizeof *rk);
	wr = (WchRail*)calloc(c->n2, sizeof *wr);
	if (!c->s4 || !rk || !wr) { free(ord); free(nbeats); free(rk); free(wr); pj_issue(is, PJ_ERROR, F, NAN, "out of memory"); return false; }
	check_camera(p, c->s4, c->n4, is);
	to_render_keys(c->s4, c->n4, rk);
	to_wch_rail(c->s2, c->n2, wr);
	if (!build_scene(p, ch, c, rk, wr, is)) pj_issue(is, PJ_ERROR, "stage.json", NAN, "the scene could not be built");
	build_fx(p, c);

	/* every slide's arrow from the camera at its time; the DUAL SLIDE partners */
	s->n = 2;
	s->b = (DatSideBlock*)calloc(2, sizeof *s->b);
	if (!s->b) { s->n = 0; free(ord); free(nbeats); free(rk); free(wr); pj_issue(is, PJ_ERROR, F, NAN, "out of memory"); return false; }
	blk = &s->b[0];
	blk->tag = 2;
	blk->parsed = true;
	blk->lane.slot = 1;
	chart_timing(blk->lane.lists, ch, diff);
	blk->lane.notes = (DatNote*)calloc(npart ? npart : 1, sizeof *blk->lane.notes);
	for (i = 0, k = 0; i < nord && blk->lane.notes; i++) {
		const PjNote* pn = ord[i].n;
		DatNote* dn = NULL;
		float err = 0;
		u32 j;
		if (!slide_type(pn->type)) continue;
		for (j = 0; j < c->nnotes; j++) if (c->notes[j].time_ms == (u32)ms_of(p, pn->beat)) { dn = &c->notes[j]; break; }
		if (!dn) continue;                                      /* dropped above */
		if (!slide_arrow(rk, c->n4, wr, c->n2, pn->dir, pn->has_arrow, pn->arrow, pn->flyin, dn, &err))
			pj_issue(is, PJ_WARN, F, pn->beat, "the camera looks along the course here: this slide's arrow has no clear direction");
		if (pn->dual) {
			DatNote* q = &blk->lane.notes[k];
			*q = *dn;
			q->chain = k + 1;
			partner_values(pn, q);
			if (!slide_arrow(rk, c->n4, wr, c->n2, pn->dir2, (pn->part_mask & PJ_PART_ARROW) != 0, pn->part_arrow, false, q, &err))
				pj_issue(is, PJ_WARN, F, pn->beat, "the camera looks along the course here: this slide's second arrow has no clear direction");
			if (fabsf(wrap180(pn->dir2 - pn->dir)) < 45.0f)
				pj_issue(is, PJ_WARN, F, pn->beat, "a DUAL SLIDE's two arrows are within 45 degrees: the judge cannot tell the hands apart");
			k++;
		}
	}
	blk->lane.nnotes = k;
	blk = &s->b[1];
	blk->tag = 3;                                              /* a byte per scene object (0 in every shipped one) */
	blk->parsed = true;
	blk->n3 = c->s9.nobj;
	blk->b3 = (u8*)calloc(blk->n3 ? blk->n3 : 1, 1);
	if (!blk->b3) blk->n3 = 0;
	for (i = 0; i < p->nscene && i < blk->n3; i++) blk->b3[i] = p->scene[i].tag3;   /* a game's own, as an import kept them */
	blk->size_kept = true;
	blk->size = 4 * blk->n3 + 1;                               /* every shipped tag 3 states 4 n + 1 */
	s->tail.n = 1;                                             /* and every sidecar ends with a 0 */
	s->tail.b = (u8*)calloc(1, 1);
	if (!s->tail.b) s->tail.n = 0;
	check_view(p, c->notes, nbeats, c->nnotes, rk, c->n4, wr, c->n2, F, is);
	free(rk);
	free(wr);
	free(ord);
	free(nbeats);

	/* section 0 */
	c->header = 52;
	c->ver_ptr = 48;
	c->version = 10705;
	c->s0.p0 = c->s0.p1 = c->s0.p2 = (float)end_ms / 1000.0f;   /* (its BPM records: game_tempo, before the notes) */
	/* an import's own ends: the song's, then the rail's and the course's (the stage's end fade, the way's last strip) */
	if (ch->ends[0] > 0.0f) c->s0.p0 = c->s0.p1 = c->s0.p2 = ch->ends[0];
	if (ch->ends[1] > 0.0f) c->s0.p1 = ch->ends[1];
	if (ch->ends[2] > 0.0f) c->s0.p2 = ch->ends[2];
	c->s0.nlists = 4;
	chart_timing(c->s0.lists, ch, diff);
	c->s0.nnames = 4;
	for (k = 0; k < 4; k++) set_bytes(&c->s0.names[k], name);
	c->s0.has_t = true;
	c->s0.t0 = p->particle_spread;
	c->s0.t1 = p->way_beats;
	c->s0.t2 = p->way_ahead;
	c->s0.t3 = p->way_passed;
	c->s0.t4 = p->fog ? 1 : 0;
	c->s0.t5 = p->fog_density;
	c->s0.t6 = p->fog_color;

	/* section 7: never read, 8 zero bytes in every chart */
	c->s7.n = 8;
	c->s7.b = (u8*)calloc(8, 1);
	if (!c->s7.b) c->s7.n = 0;

	/* section 8: the background */
	c->n8 = p->nback ? p->nback : 1;
	c->s8 = (DatS8*)calloc(c->n8, sizeof *c->s8);
	if (c->s8) {
		if (!p->nback) for (k = 0; k < 4; k++) c->s8[0].c[k] = 0x000000ffu;
		for (i = 0; i < p->nback; i++) {
			s64 t = ms_of(p, p->back[i].beat);
			c->s8[i].time = t < 0 ? 0 : (u32)t;
			memcpy(c->s8[i].c, p->back[i].c, sizeof c->s8[i].c);
			c->s8[i].lerp = p->back[i].lerp ? 1 : 0;
			c->s8[i].pulse = p->back[i].pulse ? 1 : 0;
		}
	} else c->n8 = 0;

	/* section 1 and the extension blocks 0 and 3: the way's lookahead and the fog over the song, a record
	 * wherever either changes, each record carrying both and the rider's tint (white: none), as the 729
	 * Wai Wai Party charts with a way track do (their blocks 0 and 3 always one entry per record) */
	if (p->nway_keys || p->nfog_keys) {
		u32 cap = 1 + p->nway_keys + p->nfog_keys, nt = 0, j;
		u32* times = (u32*)malloc(cap * sizeof *times);
		c->s1 = (DatS1*)calloc(cap, sizeof *c->s1);
		c->ext.x0 = (DatX0*)calloc(cap, sizeof *c->ext.x0);
		c->ext.x3 = (DatX3*)calloc(cap, sizeof *c->ext.x3);
		if (times && c->s1 && c->ext.x0 && c->ext.x3) {
			if (p->track_start) times[nt++] = 0;             /* the start: unless an import's records are kept as they are */
			for (k = 0; k < p->nway_keys; k++) times[nt++] = ms_u(p, p->way_keys[k].beat);
			for (k = 0; k < p->nfog_keys; k++) times[nt++] = ms_u(p, p->fog_keys[k].beat);
			for (i = 1; i < nt; i++)                                    /* sorted, each time once */
				for (j = i; j > 0 && times[j] < times[j - 1]; j--) { u32 q = times[j]; times[j] = times[j - 1]; times[j - 1] = q; }
			for (i = 0; i < nt; i++) {
				u32 T = times[i];
				float way = p->way_beats, dens = p->fog_density;
				bool on = p->fog, blend = false;
				u32 col = p->fog_color, tint = 0xffffffffu;
				u8 tint_b = 0;
				if (c->n1 && c->s1[c->n1 - 1].time == T) continue;
				for (k = 0; k < p->nway_keys; k++)
					if (ms_u(p, p->way_keys[k].beat) <= T) { way = p->way_keys[k].beats; tint = p->way_keys[k].tint; tint_b = p->way_keys[k].tint_b; }
				for (k = 0; k < p->nfog_keys; k++)
					if (ms_u(p, p->fog_keys[k].beat) <= T) { on = p->fog_keys[k].on; dens = p->fog_keys[k].density; col = p->fog_keys[k].color; blend = p->fog_keys[k].blend; }
				c->s1[c->n1].time = T;
				c->s1[c->n1].value = way;
				c->ext.x0[c->n1].x = tint;                 /* the rider's tint: white (none) unless a way key gives one */
				c->ext.x0[c->n1].b = tint_b;
				c->ext.x3[c->n1].b = on ? 1 : 0;
				c->ext.x3[c->n1].x = col;
				c->ext.x3[c->n1].y = dens;
				c->ext.x3[c->n1].c = blend ? 1 : 0;
				c->ext.x3[c->n1].d = blend ? 1 : 0;
				c->n1++;
			}
			c->ext.n0 = c->ext.n3 = c->n1;
		} else c->n1 = 0;
		free(times);
	}

	/* the extension area, Wai Wai Party's four blocks: the section-1 records' tint and fog (above), the
	 * 3x3 background off for each section-8 key, no parents */
	c->ext.present = true;
	c->ext.blocks = true;
	c->ext.nrel = 5;
	c->ext.n1 = c->n8;
	c->ext.x1 = (DatX1*)calloc(c->n8 ? c->n8 : 1, sizeof *c->ext.x1);
	if (!c->ext.x1) c->ext.n1 = 0;
	for (i = 0; c->ext.x1 && i < p->nback && i < c->n8; i++)
		if (p->back[i].has_grid) { c->ext.x1[i].b = p->back[i].grid_b; memcpy(c->ext.x1[i].c, p->back[i].grid, sizeof c->ext.x1[i].c); }
	c->ext.n2 = c->s9.nobj;                                    /* no parents but a game's own scene's */
	c->ext.x2 = (s16*)malloc((c->s9.nobj ? c->s9.nobj : 1) * sizeof *c->ext.x2);
	if (c->ext.x2) for (i = 0; i < c->s9.nobj; i++) c->ext.x2[i] = i < p->nscene ? p->scene[i].parent : -1;
	else c->ext.n2 = 0;

	return is ? is->errors == errors0 : true;
}

/* ---- the author's own models ------------------------------------------------------------------------- */

/* a few made models kept by the file's bytes and the options: the editor builds every few edits */
#define SB_MODEL_CACHE 16
static struct { u64 hash; size_t n; float scale; bool z_up, mirror; SbModel m; bool used; } g_models[SB_MODEL_CACHE];
static u32 g_model_next;

static u64 fnv64(const u8* p, size_t n)
{
	u64 h = 1469598103934665603ull;
	size_t i;
	for (i = 0; i < n; i++) { h ^= p[i]; h *= 1099511628211ull; }
	return h;
}

static bool model_copy(const SbModel* a, SbModel* b)
{
	u32 k;
	*b = *a;
	b->layer = NULL;
	b->bytes = (u8*)malloc(a->n ? a->n : 1);
	if (!b->bytes) return false;
	memcpy(b->bytes, a->bytes, a->n);
	if (a->nlayers) {
		b->layer = (SbModel*)calloc(a->nlayers, sizeof *b->layer);
		if (!b->layer) { b->nlayers = 0; return false; }
		for (k = 0; k < a->nlayers; k++) if (!model_copy(&a->layer[k], &b->layer[k])) return false;
	}
	return true;
}

bool sb_model_from_file(const char* path, float scale, bool z_up, bool mirror, SbModel* out, char* why, size_t why_n)
{
	Mesh m;
	TumoFile t;
	const char* e;
	size_t n = 0;
	u8* raw = u_read_all(path, &n, 256u << 20);
	u64 h;
	u32 i;
	memset(out, 0, sizeof *out);
	if (!raw) { snprintf(why, why_n, "the file does not read"); return false; }
	h = fnv64(raw, n);
	free(raw);
	for (i = 0; i < SB_MODEL_CACHE; i++)
		if (g_models[i].used && g_models[i].hash == h && g_models[i].n == n && g_models[i].scale == scale && g_models[i].z_up == z_up && g_models[i].mirror == mirror)
			return model_copy(&g_models[i].m, out) || (snprintf(why, why_n, "out of memory"), false);
	e = mesh_load(path, &m);
	if (e) { snprintf(why, why_n, "%s", e); return false; }
	mesh_transform(&m, scale, z_up, mirror);
	mesh_bounds(&m, out->mn, out->mx);
	out->had_textures = m.had_textures;
	out->had_colors = m.had_colors;
	out->had_points = m.had_points;
	out->dropped = m.dropped;
	if (!tumo_from_mesh(m.v, m.nv, m.tri, m.ntri, m.line, m.nline, &t)) { mesh_free(&m); snprintf(why, why_n, "out of memory"); return false; }
	mesh_free(&m);
	tumo_stats(&t, &out->st);
	out->bytes = tumo_write(&t, &out->n);
	tumo_free(&t);
	if (!out->bytes) { snprintf(why, why_n, "out of memory"); return false; }
	i = g_model_next++ % SB_MODEL_CACHE;
	if (g_models[i].used) sb_model_free(&g_models[i].m);
	g_models[i].used = model_copy(out, &g_models[i].m);
	g_models[i].hash = h;
	g_models[i].n = n;
	g_models[i].scale = scale;
	g_models[i].z_up = z_up;
	g_models[i].mirror = mirror;
	return true;
}

void sb_model_free(SbModel* m)
{
	u32 k;
	for (k = 0; k < m->nlayers && m->layer; k++) sb_model_free(&m->layer[k]);
	free(m->layer);
	free(m->bytes);
	memset(m, 0, sizeof *m);
}

/* a few pictures made, kept by the file's bytes and the options */
#define SB_PIC_CACHE 8
static struct { u64 hash; size_t n; float scale; u32 colors, tris, pixels; bool one_side, used; SbModel m; } g_pics[SB_PIC_CACHE];
static u32 g_pic_next;

bool sb_picture_from_file(const char* path, const PjModel* pm, SbModel* out, char* why, size_t why_n)
{
	size_t n = 0;
	u8* raw = u_read_all(path, &n, 64u << 20);
	u8* img = NULL;
	u32 w, h, i, k;
	u64 hash;
	const char* e;
	PicOptions o;
	PicResult r;
	memset(out, 0, sizeof *out);
	if (!raw) { snprintf(why, why_n, "the file does not read"); return false; }
	hash = fnv64(raw, n);
	for (i = 0; i < SB_PIC_CACHE; i++)
		if (g_pics[i].used && g_pics[i].hash == hash && g_pics[i].n == n && g_pics[i].scale == pm->scale && g_pics[i].colors == pm->pic_colors &&
		    g_pics[i].tris == pm->pic_triangles && g_pics[i].pixels == pm->pic_pixels && g_pics[i].one_side == pm->pic_one_side) {
			free(raw);
			return model_copy(&g_pics[i].m, out) || (snprintf(why, why_n, "out of memory"), false);
		}
	e = png_decode(raw, n, &img, &w, &h);
	free(raw);
	if (e) { snprintf(why, why_n, "%s", e); return false; }
	o.colors = pm->pic_colors;
	o.triangles = pm->pic_triangles;
	o.pixels = pm->pic_pixels;
	o.both_sides = !pm->pic_one_side;
	o.width = 10.0f * pm->scale;                                 /* (the longer side: 10 units at scale 1) */
	e = pic_make(img, w, h, &o, &r);
	free(img);
	if (e) { snprintf(why, why_n, "%s", e); return false; }
	out->layer = (SbModel*)calloc(r.nlayers ? r.nlayers : 1, sizeof *out->layer);
	if (!out->layer) { pic_free(&r); snprintf(why, why_n, "out of memory"); return false; }
	out->nlayers = r.nlayers;
	out->pic_w = r.w;
	out->pic_h = r.h;
	out->pic_triangles = r.triangles;
	out->pic_fits = r.fits;
	out->bytes = (u8*)malloc(1);                                /* (the picture itself is no model: its layers are) */
	for (k = 0; k < r.nlayers; k++) {
		const PicLayer* L = &r.layers[k];
		SbModel* m = &out->layer[k];
		TumoFile t;
		u32 j;
		out->layer_rgba[k] = L->rgba;
		m->mn[0] = m->mn[1] = m->mn[2] = 1e30f;
		m->mx[0] = m->mx[1] = m->mx[2] = -1e30f;
		for (j = 0; j < L->nv; j++) {
			int c;
			for (c = 0; c < 3; c++) {
				if (L->v[3 * j + c] < m->mn[c]) m->mn[c] = L->v[3 * j + c];
				if (L->v[3 * j + c] > m->mx[c]) m->mx[c] = L->v[3 * j + c];
			}
		}
		if (!tumo_from_mesh(L->v, L->nv, L->tri, L->ntri, NULL, 0, &t)) { pic_free(&r); sb_model_free(out); snprintf(why, why_n, "out of memory"); return false; }
		tumo_stats(&t, &m->st);
		m->bytes = tumo_write(&t, &m->n);
		tumo_free(&t);
		if (!m->bytes) { pic_free(&r); sb_model_free(out); snprintf(why, why_n, "out of memory"); return false; }
	}
	pic_free(&r);
	i = g_pic_next++ % SB_PIC_CACHE;
	if (g_pics[i].used) sb_model_free(&g_pics[i].m);
	g_pics[i].used = model_copy(out, &g_pics[i].m);
	g_pics[i].hash = hash;
	g_pics[i].n = n;
	g_pics[i].scale = pm->scale;
	g_pics[i].colors = pm->pic_colors;
	g_pics[i].tris = pm->pic_triangles;
	g_pics[i].pixels = pm->pic_pixels;
	g_pics[i].one_side = pm->pic_one_side;
	return true;
}

void sb_model_check(const SbModel* m, const char* name, bool ugcc_only, PjIssues* is)
{
	const char* F = "stage.json";
	float ext = 0.0f;
	int k;
	for (k = 0; k < 3; k++) if (m->mx[k] - m->mn[k] > ext) ext = m->mx[k] - m->mn[k];
	if (m->st.max_object_vertices > 65535u)
		pj_game_limit(is, ugcc_only, PJ_ERROR, F, NAN, "the model \"%s\" has %u vertices: the games number a model's vertices in 16 bits (65,535 at most)", name, m->st.max_object_vertices);
	else if (m->st.max_object_vertices > 30449u)
		pj_game_limit(is, ugcc_only, PJ_WARN, F, NAN, "the model \"%s\" has %u vertices, more than any shipped model (30,449): not proven on the games", name, m->st.max_object_vertices);
	else if (m->st.max_object_vertices > 5000u)
		pj_issue(is, PJ_NOTE, F, NAN, "the model \"%s\" has %u vertices, over the 5,000 that keep a model safe everywhere", name, m->st.max_object_vertices);
	if (ext > 2000.0f)
		pj_issue(is, PJ_WARN, F, NAN, "the model \"%s\" is %.0f units across: the games draw nothing more than 1,000 from the camera", name, ext);
	if (m->had_textures || m->had_colors)
		pj_issue(is, PJ_NOTE, F, NAN, "the model \"%s\": its %s left out -- a stage model is one colour, its object's", name, m->had_textures ? "textures are" : "colours are");
	if (m->had_points) pj_issue(is, PJ_NOTE, F, NAN, "the model \"%s\": its points are left out (the games draw faces and lines)", name);
	if (m->dropped) pj_issue(is, PJ_NOTE, F, NAN, "the model \"%s\": %u faces with no area left out", name, m->dropped);
}

/* every model of the project's own that an object uses, made (out[i] for model i; unused ones empty); the
 * checks, and the games' budget for new model bytes per song (1 MB, 2 MB at most) */
bool sb_build_models(const Project* p, SbModel* out, PjIssues* is)
{
	u32 i, k;
	size_t total = 0;
	bool ok = true;
	for (i = 0; i < p->nmodels; i++) {
		const PjModel* m = &p->models[i];
		char path[1400], why[200];
		bool used = false;
		memset(&out[i], 0, sizeof out[i]);
		for (k = 0; k < p->nobjs && !used; k++) used = p->objs[k].custom == (s32)i;
		if (!used) continue;
		if (!u_resolve(path, sizeof path, p->folder, m->file) || !u_is_file(path)) {
			pj_issue(is, PJ_ERROR, "stage.json", NAN, "the model \"%s\": \"%s\" is not in the project folder", m->name, m->file);
			ok = false;
			continue;
		}
		if (m->picture) {
			/* a picture: a model per colour, each checked as a model and counted in the song's new model bytes */
			if (!sb_picture_from_file(path, m, &out[i], why, sizeof why)) {
				pj_issue(is, PJ_ERROR, "stage.json", NAN, "the picture \"%s\" (%s): %s", m->name, m->file, why);
				ok = false;
				continue;
			}
			for (k = 0; k < out[i].nlayers; k++) { sb_model_check(&out[i].layer[k], m->name, p->ugcc_only, is); total += out[i].layer[k].n; }
			if (!out[i].pic_fits)
				pj_issue(is, PJ_WARN, "stage.json", NAN, "the picture \"%s\" takes %u triangles even at its smallest, over the %u it may have", m->name, out[i].pic_triangles, m->pic_triangles);
			continue;
		}
		if (!sb_model_from_file(path, m->scale, m->z_up, m->mirror, &out[i], why, sizeof why)) {
			pj_issue(is, PJ_ERROR, "stage.json", NAN, "the model \"%s\" (%s): %s", m->name, m->file, why);
			ok = false;
			continue;
		}
		sb_model_check(&out[i], m->name, p->ugcc_only, is);
		total += out[i].n;
	}
	if (total > (2u << 20))
		pj_game_limit(is, p->ugcc_only, PJ_ERROR, "stage.json", NAN, "the stage's own models are %.1f MB: the games load at most 2 MB of new models a song", total / 1048576.0);
	else if (total > (1u << 20))
		pj_game_limit(is, p->ugcc_only, PJ_WARN, "stage.json", NAN, "the stage's own models are %.1f MB, over the 1 MB that keeps a song safe everywhere", total / 1048576.0);
	return ok;
}

/* ---- the song folder --------------------------------------------------------------------------------- */

static bool copy_file(const char* from, const char* to)
{
	size_t n = 0;
	u8* b = u_read_all(from, &n, SB_MAX_COPY);
	bool ok;
	if (!b) return false;
	ok = u_write_all(to, b, n);
	free(b);
	return ok;
}

/* ".wav" of "audio/song.WAV", lowercased ("" when none) */
static void ext_of(const char* path, char out[16])
{
	const char* b = u_basename(path);
	const char* d = strrchr(b, '.');
	size_t i;
	out[0] = '\0';
	if (!d || strlen(d) >= 16) return;
	for (i = 0; d[i]; i++) out[i] = (char)tolower((unsigned char)d[i]);
	out[i] = '\0';
}

typedef struct { char* b; size_t n, cap; } Txt;

static void txt(Txt* t, const char* fmt, ...)
{
	char line[1200];
	va_list ap;
	size_t l;
	va_start(ap, fmt);
	vsnprintf(line, sizeof line, fmt, ap);
	va_end(ap);
	l = strlen(line);
	if (t->n + l + 1 > t->cap) {
		size_t cap = (t->cap + l + 1) * 2;
		char* nb = (char*)realloc(t->b, cap);
		if (!nb) return;
		t->b = nb;
		t->cap = cap;
	}
	memcpy(t->b + t->n, line, l + 1);
	t->n += l;
}

/* one line of the ini: no line breaks inside a value */
static void ini_value(const char* s, char* out, size_t n)
{
	size_t k = 0;
	for (; s && *s && k + 1 < n; s++) out[k++] = (*s == '\r' || *s == '\n') ? ' ' : *s;
	out[k] = '\0';
}

/* The game's models a built chart names (its section 9 name table), less the author's own (and a picture's colours,
 * <name>_<n>) and the fake notes': added to *list (each once) */
static void game_models_used(const Project* p, const DatChart* c, char (**list)[256], u32* n)
{
	u32 i, k, m;
	for (i = 0; i < c->s9.nA; i++) {
		char name[256];
		bool own = false;
		if (!c->s9.A[i].n || c->s9.A[i].n >= sizeof name) continue;
		memcpy(name, c->s9.A[i].b, c->s9.A[i].n);
		name[c->s9.A[i].n] = '\0';
		for (m = 0; m < p->nmodels && !own; m++) {
			size_t gl = strlen(p->models[m].game_name);
			if (!strcmp(p->models[m].game_name, name)) own = true;
			else if (p->models[m].picture && !strncmp(name, p->models[m].game_name, gl) && name[gl] == '_' && name[gl + 1] >= '1' && name[gl + 1] <= '9') own = true;
		}
		for (m = 0; m < SB_FAKE_MODELS && !own; m++) if (!strcmp(sb_fake_names[m], name)) own = true;
		if (own) continue;
		for (k = 0; k < *n && strcmp((*list)[k], name); k++) {}
		if (k < *n) continue;
		{
			char (*grown)[256] = (char (*)[256])realloc(*list, (*n + 1) * sizeof **list);
			if (!grown) return;
			*list = grown;
			snprintf((*list)[(*n)++], 256, "%s", name);
		}
	}
}

bool sb_write_song(const Project* p, const char* songs_dir, const SbOptions* opt, char* out, size_t out_n, PjIssues* is)
{
	static const SbOptions k_defaults = { false, false, -1, NAN };
	char dir[1100], path[1400], src[1400], name[256], ext[16], v[1024];
	const char* base;
	MediaAudio a;
	u32 music_ms = 0, d, errors0 = is ? is->errors : 0;
	u8* files[PJ_DIFFS][2];
	size_t sizes[PJ_DIFFS][2];
	bool ok = true;
	Txt ini = { 0 };
	SbModel* models = NULL;
	char (*gm)[256] = NULL;                                   /* the game's models the charts name (opt->models_from) */
	u32 ngm = 0;
	if (!opt) opt = &k_defaults;
	memset(files, 0, sizeof files);
	if (out && out_n) out[0] = '\0';

	/* the name: the project folder's, without .ugcproj */
	base = u_basename(p->folder);
	snprintf(name, sizeof name, "%s", base);
	if (strlen(name) > 8 && !strcmp(name + strlen(name) - 8, ".ugcproj")) name[strlen(name) - 8] = '\0';
	if (!name[0]) { pj_issue(is, PJ_ERROR, "", NAN, "the project folder has no name"); return false; }

	/* the music: UGCC must be able to play it */
	if (!p->music || !p->music[0] || !u_resolve(src, sizeof src, p->folder, p->music) || !u_is_file(src)) {
		pj_issue(is, PJ_ERROR, "project.json", NAN, "the music \"%s\" is not in the project folder", p->music ? p->music : "");
		ok = false;
	} else {
		const char* e = media_audio_open(src, &a);
		if (e) {
			pj_issue(is, PJ_ERROR, "project.json", NAN, "the music \"%s\" cannot be played: %s (UGCC plays WAV and Wai Wai Party's .wav.opus)", p->music, e);
			ok = false;
		} else {
			music_ms = a.rate ? (u32)(a.frames * 1000u / a.rate) : 0;
			media_audio_close(&a);
		}
	}
	if (p->jacket && p->jacket[0] && !(u_resolve(src, sizeof src, p->folder, p->jacket) && u_is_file(src)))
		pj_issue(is, PJ_WARN, "project.json", NAN, "the jacket \"%s\" is not in the project folder", p->jacket);

	/* every chart, built and written to bytes before anything is put on disk */
	for (d = 0; d < PJ_DIFFS; d++) {
		DatChart c;
		DatSidecar s;
		Project own;
		const Project* q = p;
		bool own_loaded = false;
		if (!p->charts[d].present || (opt->only_diff >= 0 && (u32)opt->only_diff != d)) continue;
		/* a difficulty with a course, camera or stage of its own (course.<diff>.json ...): the project read again with them */
		if (p->own_stage[d] && p->diff_files != (int)d) {
			/* only what its own files say is news: the rest was reported with the shared ones */
			PjIssues tmp;
			char mark[24];
			u32 j;
			memset(&tmp, 0, sizeof tmp);
			own_loaded = pj_load_diff(p->folder, (int)d, &own, &tmp);
			snprintf(mark, sizeof mark, ".%s.json", pj_diff_names[d]);
			for (j = 0; j < tmp.n; j++)
				if (strstr(tmp.v[j].file, mark)) pj_issue(is, tmp.v[j].severity, tmp.v[j].file, tmp.v[j].beat, "%s", tmp.v[j].text);
			pj_issues_free(&tmp);
			if (own_loaded) q = &own;
		}
		if (sb_build_chart(q, (int)d, music_ms, opt->from_beat, &c, &s, is)) {
			if (opt->models_from) game_models_used(p, &c, &gm, &ngm);
			if (!opt->check_only) {
				files[d][0] = dat_chart_write(&c, &sizes[d][0]);
				files[d][1] = dat_sidecar_write(&s, &sizes[d][1]);
				if (!files[d][0] || !files[d][1]) { pj_issue(is, PJ_ERROR, "", NAN, "out of memory"); ok = false; }
			}
		} else ok = false;
		if (own_loaded) pj_free(&own);
		dat_chart_free(&c);
		dat_sidecar_free(&s);
	}
	models = (SbModel*)calloc(p->nmodels + 1, sizeof *models);
	if (!models || !sb_build_models(p, models, is)) ok = false;
	if (is && is->errors != errors0) ok = false;
	if (opt->check_only) {
		free(gm);
		for (d = 0; d < PJ_DIFFS; d++) { free(files[d][0]); free(files[d][1]); }
		for (d = 0; models && d < p->nmodels; d++) sb_model_free(&models[d]);
		free(models);
		return ok;
	}

	if (ok) {
		if (!u_join(dir, sizeof dir, songs_dir, name) || !u_mkdirs(dir)) {
			pj_issue(is, PJ_ERROR, "", NAN, "cannot make the folder %s", dir);
			ok = false;
		}
	}
	for (d = 0; ok && d < PJ_DIFFS; d++) {
		char rel[32];
		SrcChart sc;
		char why[256];
		const char* e;
		if (!files[d][0]) continue;
		snprintf(rel, sizeof rel, "%s.dat", pj_diff_names[d]);
		if (!u_join(path, sizeof path, dir, rel) || !u_write_all(path, files[d][0], sizes[d][0])) { pj_issue(is, PJ_ERROR, "", NAN, "cannot write %s", path); ok = false; break; }
		snprintf(rel, sizeof rel, "%s_ext.dat", pj_diff_names[d]);
		if (!u_join(path, sizeof path, dir, rel) || !u_write_all(path, files[d][1], sizes[d][1])) { pj_issue(is, PJ_ERROR, "", NAN, "cannot write %s", path); ok = false; break; }
		/* read back the way UGCC plays it */
		snprintf(rel, sizeof rel, "%s.dat", pj_diff_names[d]);
		u_join(path, sizeof path, dir, rel);
		e = src_chart_read(path, NULL, &sc, why, sizeof why);
		if (e) { pj_issue(is, PJ_ERROR, "", NAN, "UGCC cannot read the %s chart it was given: %s", pj_diff_names[d], why[0] ? why : e); ok = false; }
		else src_chart_free(&sc);
	}
	for (d = 0; d < PJ_DIFFS; d++) { free(files[d][0]); free(files[d][1]); }

	/* the author's own models, where the stage loader looks first (<song>/model/) */
	for (d = 0; ok && models && d < p->nmodels; d++) {
		char rel[64];
		u32 L;
		if (!models[d].bytes) continue;
		/* a picture: its colours, <name>_1 ... (the picture itself is no model) */
		for (L = 0; L < (models[d].nlayers ? models[d].nlayers : 1) && ok; L++) {
			const SbModel* m = models[d].nlayers ? &models[d].layer[L] : &models[d];
			if (models[d].nlayers) snprintf(rel, sizeof rel, "model/%s_%u.tumo", p->models[d].game_name, (unsigned)L + 1);
			else snprintf(rel, sizeof rel, "model/%s.tumo", p->models[d].game_name);
			if (!u_join(path, sizeof path, dir, "model") || !u_mkdirs(path) || !u_join(path, sizeof path, dir, rel) || !u_write_all(path, m->bytes, m->n)) {
				pj_issue(is, PJ_ERROR, "", NAN, "cannot write %s", path);
				ok = false;
			}
		}
	}
	for (d = 0; models && d < p->nmodels; d++) sb_model_free(&models[d]);
	free(models);
	/* the fake notes' models */
	if (ok && sb_uses_fakes(p)) {
		SbModel fk[SB_FAKE_MODELS];
		if (!sb_fake_models(fk)) { pj_issue(is, PJ_ERROR, "", NAN, "out of memory"); ok = false; }
		for (d = 0; d < SB_FAKE_MODELS; d++) {
			char rel[64];
			snprintf(rel, sizeof rel, "model/%s.tumo", sb_fake_names[d]);
			if (ok && fk[d].bytes && (!u_join(path, sizeof path, dir, "model") || !u_mkdirs(path) || !u_join(path, sizeof path, dir, rel) || !u_write_all(path, fk[d].bytes, fk[d].n))) {
				pj_issue(is, PJ_ERROR, "", NAN, "cannot write %s", path);
				ok = false;
			}
			sb_model_free(&fk[d]);
		}
	}
	/* the game's models the stage uses, copied in beside the author's (the author accepted that they are the game's
	 * files, theirs to share or not): the song then shows them without that game's data */
	if (ok && opt->models_from && ngm) {
		u32 copied = 0, missing = 0;
		for (d = 0; d < ngm && ok; d++) {
			char rel[300];
			snprintf(rel, sizeof rel, "model/%s.tumo", gm[d]);
			if (!gamedir_find(opt->models_from, rel, src, sizeof src)) { missing++; continue; }
			if (!u_join(path, sizeof path, dir, "model") || !u_mkdirs(path) || !u_join(path, sizeof path, dir, rel) || !copy_file(src, path)) {
				pj_issue(is, PJ_ERROR, "", NAN, "cannot copy the game's model %s to %s", gm[d], path);
				ok = false;
			} else copied++;
		}
		if (copied) pj_issue(is, PJ_NOTE, "stage.json", NAN, "%u of the game's models copied into the song: they are the game's files", (unsigned)copied);
		if (missing) pj_issue(is, PJ_WARN, "stage.json", NAN, "%u models the stage names are not in the game's files: left out", (unsigned)missing);
	}
	free(gm);

	if (ok) {
		/* the music and jacket: copied in beside the charts, or (link_media, the editor's
		 * builds) named where they are -- a song's own copy would be rewritten every build */
		char music[1400] = "", jacket[1400] = "";
		u32 lo = 0xffffffffu, hi = 0, i;
		u_resolve(src, sizeof src, p->folder, p->music);
		ext_of(p->music, ext);
		if (opt->link_media) snprintf(music, sizeof music, "%s", src);
		else {
			snprintf(music, sizeof music, "music%s", ext);
			if (!u_join(path, sizeof path, dir, music) || !copy_file(src, path)) { pj_issue(is, PJ_ERROR, "", NAN, "cannot copy the music to %s", path); ok = false; }
		}
		if (ok && p->jacket && p->jacket[0] && u_resolve(src, sizeof src, p->folder, p->jacket) && u_is_file(src)) {
			ext_of(p->jacket, ext);
			if (opt->link_media) snprintf(jacket, sizeof jacket, "%s", src);
			else {
				snprintf(jacket, sizeof jacket, "jacket%s", ext);
				if (!u_join(path, sizeof path, dir, jacket) || !copy_file(src, path)) { pj_issue(is, PJ_WARN, "", NAN, "cannot copy the jacket to %s", path); jacket[0] = '\0'; }
			}
		}
		/* the hit tracks of the author's own (project.json "shot"): copied in as <diff>_shot.<ext>, or
		 * linked; a "make" one is rendered from the chart by the stage editor after the build */
		char shots[PJ_DIFFS][1400];
		for (d = 0; d < PJ_DIFFS; d++) {
			shots[d][0] = '\0';
			if (!ok || !p->charts[d].present || !p->shot[d] || !strcmp(p->shot[d], "make")) continue;
			if (!u_resolve(src, sizeof src, p->folder, p->shot[d]) || !u_is_file(src)) continue;
			ext_of(p->shot[d], ext);
			if (opt->link_media) snprintf(shots[d], sizeof shots[d], "%s", src);
			else {
				snprintf(shots[d], sizeof shots[d], "%s_shot%s", pj_diff_names[d], ext);
				if (!u_join(path, sizeof path, dir, shots[d]) || !copy_file(src, path)) {
					pj_issue(is, PJ_WARN, "", NAN, "cannot copy the %s hit track to %s", pj_diff_names[d], path);
					shots[d][0] = '\0';
				}
			}
		}
		for (i = 0; i < p->ntempo; i++) { if (p->tempo_bpm[i] < lo) lo = p->tempo_bpm[i]; if (p->tempo_bpm[i] > hi) hi = p->tempo_bpm[i]; }

		txt(&ini, "; A UGCC-PC custom song, built by ugcc_build from %s\n", base);
		txt(&ini, "; (docs/stage-project.md).  Rebuilding the project replaces this folder's files.\n\n[Song]\n");
		ini_value(p->title, v, sizeof v);  txt(&ini, "Title = %s\n", v);
		ini_value(p->artist, v, sizeof v); txt(&ini, "Artist = %s\n", v);
		ini_value(p->sort && p->sort[0] ? p->sort : p->title, v, sizeof v); txt(&ini, "Sort = %s\n", v);
		txt(&ini, "Genre = %u\n", (unsigned)p->genre);
		if (lo == hi) txt(&ini, "Bpm = %u\n", (unsigned)lo);
		else txt(&ini, "Bpm = %u-%u\n", (unsigned)lo, (unsigned)hi);
		txt(&ini, "Duration = %u:%02u\n", (unsigned)(music_ms / 60000), (unsigned)(music_ms / 1000 % 60));
		txt(&ini, "Music = %s\n", music);
		if (jacket[0]) txt(&ini, "Jacket = %s\n", jacket);
		if (p->has_preview) {
			s64 a0 = ms_of(p, p->preview[0]), a1 = ms_of(p, p->preview[1]);
			txt(&ini, "PreviewStart = %lld\nPreviewEnd = %lld\n", (long long)(a0 < 0 ? 0 : a0), (long long)(a1 < 0 ? 0 : a1));
		}
		{
			unsigned milli = (unsigned)lroundf(p->cam_scale * 1000.0f);      /* no locale's decimal comma */
			txt(&ini, "CameraScale = %u.%03u\n", milli / 1000, milli % 1000);
		}
		txt(&ini, "SeSet = %u\nFxSkin = %u\n", (unsigned)p->se_set, (unsigned)p->fx_skin);
		for (d = 0; d < PJ_DIFFS; d++)
			if (p->charts[d].present) txt(&ini, "%c%s = %u\n", toupper((unsigned char)pj_diff_names[d][0]), pj_diff_names[d] + 1, (unsigned)p->charts[d].level);
		for (d = 0; d < PJ_DIFFS; d++)
			if (shots[d][0]) txt(&ini, "Shot%c%s = %s\n", toupper((unsigned char)pj_diff_names[d][0]), pj_diff_names[d] + 1, shots[d]);
		if (ok && (!ini.b || !u_join(path, sizeof path, dir, "song.ini") || !u_write_all(path, ini.b, ini.n))) {
			pj_issue(is, PJ_ERROR, "", NAN, "cannot write %s", path);
			ok = false;
		}
		free(ini.b);
	}
	if (ok && out && out_n) snprintf(out, out_n, "%s", dir);
	return ok;
}
