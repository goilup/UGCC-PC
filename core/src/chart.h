/*
 * chart.h -- implements PLAN.md section 8 "chart.h / chart.c" (M2): one .wch
 * loaded whole (one malloc, one read), pointer fix-up, and the lookups the
 * game performs on a chart (chart-format.md 9.1 items 2-8, 10):
 * bpm_at(t), beat_ms_at(t), rail_at(t), hold_end_ms(note), first_note_after(t).
 *
 * Read-only after load; no per-frame allocation (PLAN.md standards).
 * Portable (porttypes.h + <stdio.h>): chart.c compiles on the PC for the
 * score/judge tests against tools/gcrules.py with the same .wch.
 */
#ifndef WWP_CHART_H
#define WWP_CHART_H

#include <stdbool.h>
#include "porttypes.h"
#include "formats.h"

typedef struct Chart {
	/* the whole file, as read: header at blob, tables at hdr->off_* */
	u8*  blob;
	u32  blob_size;
	const WchHeader* hdr;
	const WchBpm*    bpm;      /* hdr->bpm_count entries, time ascending */
	const WchRail*   rail;     /* hdr->rail_count entries, file order (never re-sorted); time ascending
	                              is guaranteed only because RAIL_UNSORTED charts are refused */
	const WchNote*   notes;    /* note_count entries, time_ms strictly increasing (chart-format.md 4.2).
	                              When the chart carried type-6 notes this points at the
	                              loader's expansion (notes_owned), not into the blob. */
	const WchNote*   dual;     /* hdr->dual_count slot-1 SLIDE records; dual[i].dual = index of the main note */
	WchNote*         notes_owned; /* the type-6 expansion (chart_expand_type6), or NULL; freed by chart_free */
	u8*              orig_type;   /* UGCC: after a chart item (items.c) the chart's own type of each note, whose
	                                 judge window the mark keeps; NULL = the notes' types; freed by chart_free */
	u32  note_count;
	u32  dual_count;
	u32  rail_count;
	u32  bpm_count;
	u32  last_note_ms;         /* hdr->last_note_ms */
	u32  rail_end_ms;          /* rail[rail_count-1].time_ms */
} Chart;

/* Load `path` into c: one malloc of the file size, one read, then validate
 * magic 'WCH1', version WCH_VERSION, src_version WCH_SRC_VERSION, that every
 * off_* + count*size lies inside the file, bpm_count >= 1 and rail_count >= 2,
 * and REFUSE a chart with WCH_FLAG_RAIL_UNSORTED (PLAN.md 2.1 converter rules;
 * M2-M5 never load such a chart).  On failure c->blob is NULL and the reason
 * goes to dbg_str("chart", ...) / stderr on the PC.  Returns true on success. */
bool chart_load(const char* path, Chart* c);

/* UGCC: the same checks on a .wch image in memory.  Takes ownership of `blob`
 * (a malloc block): kept on success, freed on failure. */
bool chart_load_blob(u8* blob, u32 size, Chart* c);

/* Free the blob; c is zeroed. */
void chart_free(Chart* c);

/* BPM in force at t_ms: the last BPM entry with time_ms <= t (the first entry
 * if t precedes it) -- game-rules.md 3.2, func_4f4c0 0x4f994. */
u32 chart_bpm_at(const Chart* c, s32 t_ms);

/* Milliseconds per beat at t_ms = 60000 / chart_bpm_at(c, t). */
float chart_beat_ms_at(const Chart* c, s32 t_ms);

/* Beat number at t_ms, integrated over the BPM map (line 9 of the debug page
 * shows it; the value chart_dump.py prints as `beat` for a note is
 * time_ms * bpm / 60000 with a single-entry map).  Extra to section 8. */
float chart_beat_at(const Chart* c, s32 t_ms);

/* Rail position at t_ms by linear interpolation between the two rail points
 * bracketing t (chart-format.md 6.3, an inference, and exactly what the
 * converter stored in WchNote.rail_xyz); clamped to the first/last point
 * outside [rail[0].time_ms, rail_end_ms].  Full binary search. */
void chart_rail_at(const Chart* c, s32 t_ms, float xyz[3]);

/* Same lookup starting from a segment hint (a note's rail_seg, or the
 * segment the caller found last frame): the search walks forward/back from
 * `seg_hint` and returns the segment used, so a monotonic caller (render's
 * first_visible_seg, the avatar) pays O(1) per frame. */
u32 chart_rail_at_seg(const Chart* c, u32 seg_hint, s32 t_ms, float xyz[3]);

/* The rail segment i with rail[i].time_ms <= t < rail[i+1].time_ms
 * (0 before the rail, rail_count-2 after it).  Binary search. */
u32 chart_rail_seg_at(const Chart* c, s32 t_ms);

/* Index of the first note with time_ms > t_ms (binary search on the strictly
 * increasing time_ms); note_count if none.  For "next HOLD in ..." and the
 * render window's left edge. */
u32 chart_first_note_after(const Chart* c, s32 t_ms);

/* Index of the first note with time_ms >= t_ms; note_count if none. */
u32 chart_first_note_at_or_after(const Chart* c, s32 t_ms);

/* The end of a sustained mark as the converter integrated it
 * (WchNote.end_ms; game-rules.md 3.2 "hold end = t + length_beats * beat");
 * for a non-sustained note returns its time_ms. */
s32 chart_hold_end_ms(const Chart* c, const WchNote* n);

/* The slot-1 partner of a DUAL SLIDE main note, or NULL (chart-format.md 4.4). */
const WchNote* chart_dual_partner(const Chart* c, const WchNote* n);

/* Note predicates (chart-format.md 5.1, game-rules.md 3.8). */
static inline bool chart_note_is_adlib(const WchNote* n)     { return n->flags != 0; }
static inline bool chart_note_is_sustained(const WchNote* n) { return (n->cls & WCH_CLS_SUSTAINED) != 0; }
static inline bool chart_note_is_direction(const WchNote* n) { return (n->cls & WCH_CLS_DIRECTION) != 0; }
static inline bool chart_note_is_press(const WchNote* n)     { return n->cls == WCH_CLS_PRESS; }
/* scoring type: 16 = AD-LIB, else the mark type (game-rules.md 4.1 table index) */
static inline u32  chart_note_score_type(const WchNote* n)   { return n->flags ? WCH_TYPE_ADLIB : n->type; }

/* Marker name for the debug page / result, chart-format.md 5.1 names
 * ("HIT", "SLIDE", "HOLD", "SCRATCH", "BEAT", "CRITICAL", "SLIDE HOLD",
 * "DUAL HOLD", "AD-LIB", "?" ). Static strings. */
const char* chart_type_name(u8 type, u8 flags);

#endif /* WWP_CHART_H */
