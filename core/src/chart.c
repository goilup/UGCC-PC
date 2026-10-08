/*
 * chart.c -- implements PLAN.md section 8 "chart.h / chart.c" (M2): one .wch
 * (PLAN.md 2.1) loaded whole with ONE malloc and ONE read, validated,
 * pointer fix-up, and the lookups of chart-format.md 9.1 items 2-8, 10:
 *
 *   chart_bpm_at        last BPM entry with time_ms <= t          [game-rules.md 3.2, func_4f4c0 0x4f994]
 *   chart_beat_ms_at    60000 / bpm                                [game-rules.md 3.2]
 *   chart_beat_at       beat number integrated over the BPM map    [chart-format.md 3.0, 6.1]
 *   chart_rail_seg_at   segment i with rail[i].t <= t < rail[i+1].t (binary search)
 *   chart_rail_at       linear interpolation, clamped at both ends [chart-format.md 6.3 (inference);
 *                       the formula of chart_dump.py PathLookup.at, which the converter used for rail_xyz]
 *   chart_rail_at_seg   the same from a segment hint, O(1) for a monotonic caller
 *   chart_first_note_after / _at_or_after   binary search on the strictly increasing
 *                       time_ms                                    [chart-format.md 4.2]
 *   chart_hold_end_ms   WchNote.end_ms: t + length at the start tempo [game-rules.md 3.2, 3.6]
 *   chart_dual_partner  slot-1 SLIDE record of a DUAL SLIDE main note [chart-format.md 4.4]
 *
 * Read-only after load; no allocation after chart_load (PLAN.md standards:
 * no per-frame heap allocation in the PLAY path).  Portable: compiles with
 * the PC clang for tools/chart_test.c and the judge/score tests.  File I/O
 * is open()/read() so that on the 3DS the whole file is ONE FSFILE_Read
 * (3ds-platform.md 4.2: newlib's fread would go through a 1 KiB buffer).
 * Failure reasons go to dbg_str(DBG_K_CHART, ...) on the 3DS, stderr on the PC.
 */
#ifdef _WIN32
#ifndef _CRT_SECURE_NO_WARNINGS
#define _CRT_SECURE_NO_WARNINGS
#endif
#ifndef _CRT_NONSTDC_NO_WARNINGS
#define _CRT_NONSTDC_NO_WARNINGS
#endif
#include <io.h>
#else
#include <unistd.h>
#endif
#include <fcntl.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#include "chart.h"
#ifdef __3DS__
#include "dbg.h"
#endif

#ifndef O_BINARY
#define O_BINARY 0
#endif

/* Every load-time refusal ends here with a short static reason.  UGCC: the
 * reason is also kept for ugcc_last_error (a plugin's stderr goes nowhere). */
const char* chart_last_reason = "";

static void chart_report(const char* reason)
{
	chart_last_reason = reason;
#ifdef __3DS__
	dbg_str(DBG_K_CHART, reason);
#else
	fprintf(stderr, "chart: %s\n", reason);
#endif
}

/* One malloc, one read (looped only if the OS returns a short read, which
 * the 3DS devoptab does not do below EOF).  Returns NULL on any failure. */
static u8* chart_read_whole(const char* path, u32* size_out, const char** why)
{
	int fd = open(path, O_RDONLY | O_BINARY);
	if (fd < 0) { *why = "open failed"; return NULL; }

	long end = (long)lseek(fd, 0, SEEK_END);
	if (end <= 0 || (long)lseek(fd, 0, SEEK_SET) != 0) { close(fd); *why = "size failed"; return NULL; }
	if ((unsigned long)end > 8u * 1024u * 1024u) { close(fd); *why = "file too large"; return NULL; }

	u32 size = (u32)end;
	u8* blob = (u8*)malloc(size);
	if (!blob) { close(fd); *why = "malloc failed"; return NULL; }

	u32 got = 0;
	int tries = 0;
	while (got < size && tries < 16) {
		int r = (int)read(fd, blob + got, (unsigned)(size - got));
		if (r <= 0) break;
		got += (u32)r;
		tries++;
	}
	close(fd);
	if (got != size) { free(blob); *why = "short read"; return NULL; }
	*size_out = size;
	return blob;
}

/* off + count*rec_size must lie inside [0, size) and be 4-byte aligned;
 * overflow-safe in u64. */
static bool chart_table_ok(u32 size, u32 off, u32 count, u32 rec_size)
{
	u64 end = (u64)off + (u64)count * (u64)rec_size;
	return (off & 3u) == 0 && off <= size && end <= (u64)size;
}

/* Type 6 (multi-hit) expansion; defined with chart_free below. */
static void chart_expand_type6(Chart* c);

bool chart_load(const char* path, Chart* c)
{
	const char* why = "?";
	memset(c, 0, sizeof(*c));
	u32 size = 0;
	u8* blob = chart_read_whole(path, &size, &why);
	if (!blob) { chart_report(why); return false; }
	return chart_load_blob(blob, size, c);
}

/* UGCC: the validation and fix-up of chart_load on a .wch image already in
 * memory (the native readers build one from the game's own chart files). */
bool chart_load_blob(u8* blob, u32 size, Chart* c)
{
	memset(c, 0, sizeof(*c));
	if (!blob) { chart_report("no image"); return false; }
	if (size < sizeof(WchHeader)) { free(blob); chart_report("shorter than the header"); return false; }
	const WchHeader* h = (const WchHeader*)blob;

	if (memcmp(h->magic, WCH_MAGIC, 4) != 0)   { free(blob); chart_report("bad magic (not WCH1)"); return false; }
	if (h->version != WCH_VERSION)             { free(blob); chart_report("unsupported .wch version"); return false; }
	/* UGCC: the arcade charts (GC1EX) are version 10702 -- the same records,
	 * without the 10703 extension blocks (docs/PLAN.md 4) */
	if (h->src_version != WCH_SRC_VERSION && h->src_version != WCH_SRC_VERSION_ARCADE)
	                                           { free(blob); chart_report("src_version not 10705 / 10702"); return false; }
	if (h->bpm_count < 1)                      { free(blob); chart_report("bpm_count < 1"); return false; }
	if (h->rail_count < 2)                     { free(blob); chart_report("rail_count < 2"); return false; }
	if (!chart_table_ok(size, h->off_bpm,   h->bpm_count,  sizeof(WchBpm)))  { free(blob); chart_report("bpm table outside the file"); return false; }
	if (!chart_table_ok(size, h->off_rail,  h->rail_count, sizeof(WchRail))) { free(blob); chart_report("rail table outside the file"); return false; }
	if (!chart_table_ok(size, h->off_notes, h->note_count, sizeof(WchNote))) { free(blob); chart_report("note table outside the file"); return false; }
	if (!chart_table_ok(size, h->off_dual,  h->dual_count, sizeof(WchNote))) { free(blob); chart_report("dual table outside the file"); return false; }
	if ((h->flags & WCH_FLAG_HAS_DUAL) ? h->dual_count == 0 : h->dual_count != 0) {
		free(blob); chart_report("HAS_DUAL flag disagrees with dual_count"); return false;
	}

	const WchBpm*  bpm   = (const WchBpm*)(blob + h->off_bpm);
	const WchRail* rail  = (const WchRail*)(blob + h->off_rail);
	const WchNote* notes = (const WchNote*)(blob + h->off_notes);
	const WchNote* dual  = (const WchNote*)(blob + h->off_dual);

	/* The invariants every binary search below rests on, checked once here
	 * rather than trusted: BPM time non-decreasing, rail time non-decreasing,
	 * note time strictly increasing (chart-format.md 4.2: 0 collisions /
	 * 1,548,409), every dual link inside its table and every BPM > 0. */
	for (u32 i = 0; i < h->bpm_count; i++) {
		if (bpm[i].bpm == 0) { free(blob); chart_report("bpm entry is 0"); return false; }
		if (i && bpm[i].time_ms < bpm[i - 1].time_ms) { free(blob); chart_report("bpm map not sorted"); return false; }
	}
	/* The rail is a time-keyed polyline the game keys by a binary search, so
	 * it must be non-decreasing -- but 14 source charts are NOT (chart-format.md
	 * 3.2: "a loader must not assume monotonic time"; sw_sorairo x7, sw_rubyl
	 * x7), and the device used to REFUSE them (the user's Sky Blue Days
	 * report).  Repair the times in place (clamp to non-decreasing) so the
	 * lookups stay well-defined; the geometry and the loader's |p[i+1]-p[i]|
	 * arc lengths keep the file order the game's own loader uses.  A collapsed
	 * pair (equal times) is handled by chart_rail_interp's t1 > t0 guard. */
	{
		WchRail* rw = (WchRail*)(blob + h->off_rail);
		for (u32 i = 1; i < h->rail_count; i++)
			if (rw[i].time_ms < rw[i - 1].time_ms) rw[i].time_ms = rw[i - 1].time_ms;
	}
	for (u32 i = 0; i < h->note_count; i++) {
		const WchNote* n = &notes[i];
		if (i && n->time_ms <= notes[i - 1].time_ms) { free(blob); chart_report("note time_ms not strictly increasing"); return false; }
		if (n->dual != WCH_DUAL_NONE && n->dual >= h->dual_count) { free(blob); chart_report("note.dual out of range"); return false; }
	}
	for (u32 i = 0; i < h->dual_count; i++)
		if (dual[i].dual >= h->note_count) { free(blob); chart_report("dual.dual (main note index) out of range"); return false; }

	c->blob       = blob;
	c->blob_size  = size;
	c->hdr        = h;
	c->bpm        = bpm;
	c->rail       = rail;
	c->notes      = notes;
	c->dual       = dual;
	c->note_count = h->note_count;
	c->dual_count = h->dual_count;
	c->rail_count = h->rail_count;
	c->bpm_count  = h->bpm_count;
	c->last_note_ms = h->last_note_ms;
	c->rail_end_ms  = rail[h->rail_count - 1].time_ms;
	chart_expand_type6(c);                       /* type-6 -> HIT (+ g47 sub-hits), 2026-09-21 */
	return true;
}

/* ------------------------------------------------------------------------ */
/* Type 6 (multi-hit): the UNKNOWN rule resolved, 2026-09-21                 */
/* ------------------------------------------------------------------------ */

/* A type-6 mark is a press mark carrying g47 sub-hits g4b beats apart
 * (chart-sections.md 584: end_ms = t + g47 x g4b x mspb); the press handler
 * runs once per sub-hit with that sub-hit's time offset (game-rules.md 3.4),
 * and the weight sum counts weight[6] x g47 (4.1).  weight[6] == weight[1] ==
 * 1.0 and incr[6] == incr[1] == 1, so a sub-hit IS a plain HIT: rewrite every
 * type-6 note to HIT and expand the rare g47 > 1 ones into g47 HIT notes.
 * In the staged set g47 is 1 for 115 of the 120 type-6 notes (a no-op
 * rewrite); 5 notes in 2 DLC charts carry g47 = 2 or 9.
 *
 * Sub-hit k sits at t + k x g4b x mspb and its fD is raised by k x g4b so its
 * appear time (t_k - fD_k x mspb) equals the ORIGINAL mark's appear time: the
 * game draws all g47 heads from the mark's own appear (note-looks.md 10), not
 * staggered.  The expansion is a separate allocation (Chart.notes_owned); the
 * dual table's main-note indices are remapped in place (the blob is ours).
 * Every sub-hit run in the staged charts ends before the next note, so
 * note time_ms stays strictly increasing. */
static void chart_expand_type6(Chart* c)
{
	u32 i, k, extra = 0, new_count, w = 0;
	bool any = false;
	WchNote* ex;
	u32* map;

	for (i = 0; i < c->note_count; i++) {
		const WchNote* n = &c->notes[i];
		if (n->type != WCH_TYPE_6) continue;
		any = true;
		if (n->g47 > 1) extra += n->g47 - 1;
	}
	if (!any) return;
	new_count = c->note_count + extra;
	ex  = (WchNote*)malloc((size_t)new_count * sizeof(WchNote));
	map = (u32*)malloc((size_t)c->note_count * sizeof(u32));
	if (!ex || !map) { free(ex); free(map); return; }   /* keep type 6: score.c refuses it, as before */

	for (i = 0; i < c->note_count; i++) {
		const WchNote* n = &c->notes[i];
		map[i] = w;
		if (n->type == WCH_TYPE_6 && n->g47 > 1) {
			const float mspb = chart_beat_ms_at(c, (s32)n->time_ms);
			const float step = n->g4b > 0.0f ? n->g4b : 0.0f;
			for (k = 0; k < n->g47; k++) {
				WchNote* d = &ex[w++];
				float xyz[3];
				*d = *n;
				d->type    = WCH_TYPE_HIT;
				d->time_ms = n->time_ms + (u32)((float)k * step * mspb + 0.5f);
				d->fD      = n->fD + (float)k * step;
				d->end_ms  = d->time_ms;                       /* a press mark */
				d->rail_seg = (u16)chart_rail_seg_at(c, (s32)d->time_ms);
				chart_rail_at(c, (s32)d->time_ms, xyz);
				d->rail_x = xyz[0]; d->rail_y = xyz[1]; d->rail_z = xyz[2];
			}
		} else {
			WchNote* d = &ex[w++];
			*d = *n;
			if (d->type == WCH_TYPE_6) d->type = WCH_TYPE_HIT;  /* g47 <= 1: one press */
		}
	}

	if (c->dual_count) {
		WchNote* dual = (WchNote*)c->dual;                     /* the blob is ours */
		for (i = 0; i < c->dual_count; i++)
			if (dual[i].dual < c->note_count) dual[i].dual = (u16)map[dual[i].dual];
	}
	c->notes_owned = ex;
	c->notes = ex;
	c->note_count = new_count;
	for (i = 0; i < new_count; i++)
		if (ex[i].time_ms > c->last_note_ms) c->last_note_ms = ex[i].time_ms;
}

void chart_free(Chart* c)
{
	if (c->blob) free(c->blob);
	free(c->notes_owned);
	free(c->orig_type);
	memset(c, 0, sizeof(*c));
}

/* ------------------------------------------------------------------------ */
/* BPM map                                                                  */
/* ------------------------------------------------------------------------ */

/* Index of the BPM entry in force at t: the last with time_ms <= t, 0 if t
 * precedes the map (chart_dump.py value_at; game-rules.md 3.2 binary search). */
static u32 chart_bpm_index(const Chart* c, s32 t_ms)
{
	if (t_ms < 0 || c->bpm_count == 0) return 0;
	u32 t = (u32)t_ms;
	u32 lo = 0, hi = c->bpm_count;          /* first entry with time > t is in [lo, hi] */
	while (lo < hi) {
		u32 mid = lo + (hi - lo) / 2;
		if (c->bpm[mid].time_ms <= t) lo = mid + 1;
		else hi = mid;
	}
	return lo ? lo - 1 : 0;
}

u32 chart_bpm_at(const Chart* c, s32 t_ms)
{
	if (c->bpm_count == 0) return 0;
	return c->bpm[chart_bpm_index(c, t_ms)].bpm;
}

float chart_beat_ms_at(const Chart* c, s32 t_ms)
{
	u32 bpm = chart_bpm_at(c, t_ms);
	return bpm ? 60000.0f / (float)bpm : 0.0f;
}

float chart_beat_at(const Chart* c, s32 t_ms)
{
	if (c->bpm_count == 0) return 0.0f;
	/* beat 0 is t = 0 (chart-format.md 6.1: t = 0 is the start of the rail
	 * and the BGM); the first entry's tempo runs from t = 0 (every shipped
	 * map starts at 0, chart-format.md 3.0), each later entry from its own
	 * time.  Single-entry map: t * bpm / 60000 exactly, the value
	 * chart_dump.py prints as `beat`; negative in the pre-roll. */
	double beats = 0.0, from = 0.0;
	u32 k = chart_bpm_index(c, t_ms);
	for (u32 i = 0; i < k; i++) {
		double to = (double)c->bpm[i + 1].time_ms;
		beats += (to - from) * (double)c->bpm[i].bpm / 60000.0;
		from = to;
	}
	beats += ((double)t_ms - from) * (double)c->bpm[k].bpm / 60000.0;
	return (float)beats;
}

/* ------------------------------------------------------------------------ */
/* Rail                                                                     */
/* ------------------------------------------------------------------------ */

u32 chart_rail_seg_at(const Chart* c, s32 t_ms)
{
	u32 last_seg = c->rail_count - 2;       /* rail_count >= 2 by chart_load */
	if (t_ms < 0) return 0;
	u32 t = (u32)t_ms;
	/* bisect_right(times, t) - 1, clamped to [0, rail_count - 2] (PathLookup.at) */
	u32 lo = 0, hi = c->rail_count;
	while (lo < hi) {
		u32 mid = lo + (hi - lo) / 2;
		if (c->rail[mid].time_ms <= t) lo = mid + 1;
		else hi = mid;
	}
	u32 seg = lo ? lo - 1 : 0;
	return seg > last_seg ? last_seg : seg;
}

/* PathLookup.at's arithmetic, in double as the converter (Python) did it, so
 * the result rounds to the same float32 the converter stored in rail_xyz. */
static void chart_rail_interp(const Chart* c, u32 seg, s32 t_ms, float xyz[3])
{
	const WchRail* p0 = &c->rail[seg];
	const WchRail* p1 = &c->rail[seg + 1];
	double t0 = (double)p0->time_ms, t1 = (double)p1->time_ms;
	double u = (t1 > t0) ? ((double)t_ms - t0) / (t1 - t0) : 0.0;
	if (u < 0.0) u = 0.0;
	if (u > 1.0) u = 1.0;
	xyz[0] = (float)((double)p0->x + ((double)p1->x - (double)p0->x) * u);
	xyz[1] = (float)((double)p0->y + ((double)p1->y - (double)p0->y) * u);
	xyz[2] = (float)((double)p0->z + ((double)p1->z - (double)p0->z) * u);
}

void chart_rail_at(const Chart* c, s32 t_ms, float xyz[3])
{
	chart_rail_interp(c, chart_rail_seg_at(c, t_ms), t_ms, xyz);
}

u32 chart_rail_at_seg(const Chart* c, u32 seg_hint, s32 t_ms, float xyz[3])
{
	u32 last_seg = c->rail_count - 2;
	u32 seg = seg_hint > last_seg ? last_seg : seg_hint;
	if (t_ms < 0) {
		seg = 0;
	} else {
		u32 t = (u32)t_ms;
		/* forward: while the next segment also starts at or before t
		 * (equal times collapse onto the last of them, as bisect_right does) */
		while (seg < last_seg && c->rail[seg + 1].time_ms <= t) seg++;
		/* back: while this segment starts after t */
		while (seg > 0 && c->rail[seg].time_ms > t) seg--;
	}
	chart_rail_interp(c, seg, t_ms, xyz);
	return seg;
}

/* ------------------------------------------------------------------------ */
/* Notes                                                                    */
/* ------------------------------------------------------------------------ */

u32 chart_first_note_after(const Chart* c, s32 t_ms)
{
	if (t_ms < 0) return 0;
	u32 t = (u32)t_ms;
	u32 lo = 0, hi = c->note_count;         /* upper_bound */
	while (lo < hi) {
		u32 mid = lo + (hi - lo) / 2;
		if (c->notes[mid].time_ms <= t) lo = mid + 1;
		else hi = mid;
	}
	return lo;
}

u32 chart_first_note_at_or_after(const Chart* c, s32 t_ms)
{
	if (t_ms < 0) return 0;
	u32 t = (u32)t_ms;
	u32 lo = 0, hi = c->note_count;         /* lower_bound */
	while (lo < hi) {
		u32 mid = lo + (hi - lo) / 2;
		if (c->notes[mid].time_ms < t) lo = mid + 1;
		else hi = mid;
	}
	return lo;
}

s32 chart_hold_end_ms(const Chart* c, const WchNote* n)
{
	(void)c;
	if (chart_note_is_sustained(n) && n->end_ms >= n->time_ms) return (s32)n->end_ms;
	return (s32)n->time_ms;
}

const WchNote* chart_dual_partner(const Chart* c, const WchNote* n)
{
	if (!n || n->dual == WCH_DUAL_NONE) return NULL;
	/* a slot-1 record links back to its main note; a main note links forward */
	if (c->dual_count && n >= c->dual && n < c->dual + c->dual_count)
		return n->dual < c->note_count ? &c->notes[n->dual] : NULL;
	return n->dual < c->dual_count ? &c->dual[n->dual] : NULL;
}

const char* chart_type_name(u8 type, u8 flags)
{
	if (flags) return "AD-LIB";                       /* game-rules.md 3.8: any non-zero flags byte */
	switch (type) {
	case WCH_TYPE_HIT:        return "HIT";
	case WCH_TYPE_SLIDE:      return "SLIDE";
	case WCH_TYPE_HOLD:       return "HOLD";
	case WCH_TYPE_SCRATCH:    return "SCRATCH";
	case WCH_TYPE_BEAT:       return "BEAT";
	case WCH_TYPE_CRITICAL:   return "CRITICAL";
	case WCH_TYPE_SLIDE_HOLD: return "SLIDE HOLD";
	case WCH_TYPE_DUAL_HOLD:  return "DUAL HOLD";
	default:                  return "?";
	}
}
