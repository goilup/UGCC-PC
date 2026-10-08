/*
 * src_chart.c -- implements src_chart.h.
 *
 * The chart (chart-format.md of wwp3ds; D:/WWP/tools gcchart.py and
 * fmt_chart_sections.py): big-endian, a header of section offsets, then
 *   section 0  stage parameters: f32 p[3]; s16 n; n x {u32 time_ms, u32 bpm}; ...
 *   section 2  the rail: u32 n; n x {u32 time_ms; f32 x, y, z}
 *   section 3  notes: u32 nstr; nstr x {u8 len + text; u32}; u32 n; n x 99-byte records
 *   section 4  camera keys: u32 n; n x 59-byte records
 * and the _ext sidecar: {u8 tag; u32 size; body} repeated, tag 2 = the DUAL
 * SLIDE partners (u8 slot; 4 x {s16 m; m x 12 bytes}; the note array again).
 */
#include <math.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#include "formats.h"
#include "gz.h"
#include "src_chart.h"
#include "ufile.h"

#define SRC_MAX_FILE   (64u << 20)
#define SRC_NOTE_SIZE  99u
#define SRC_CAM_SIZE   59u
#define SRC_HDR_LEGACY 44u
#define SRC_HDR_RETAIL 52u

static u32 be32(const u8* p) { return ((u32)p[0] << 24) | ((u32)p[1] << 16) | ((u32)p[2] << 8) | p[3]; }
static s16 be16s(const u8* p) { return (s16)(((u32)p[0] << 8) | p[1]); }
static float bef(const u8* p)
{
	u32 u = be32(p);
	float f;
	memcpy(&f, &u, 4);
	return f;
}

/* ---- the input bytes ----------------------------------------------------- */

/* The file, gunzipped when it is gzip.  NULL (+ why) on failure. */
static u8* load_bytes(const char* path, size_t* n, const char** why)
{
	u8 *raw = u_read_all(path, n, SRC_MAX_FILE), *out = NULL;
	size_t out_n = 0;
	const char* e;
	if (!raw) { *why = "cannot read the file"; return NULL; }
	if (!gz_is_gzip(raw, *n)) return raw;
	e = gz_gunzip(raw, *n, &out, &out_n, SRC_MAX_FILE);
	free(raw);
	if (e) { *why = e; return NULL; }
	*n = out_n;
	return out;
}

/* ---- the converter rules (wwp3ds tools/wchfmt.py, chart2wch.py) ---------- */

static bool type_legal(u32 t) { return (t >= 1 && t <= 10) || t == 15; }
static bool type_direction(u32 t) { return t == 2 || t == 10; }
static bool type_sustained(u32 t) { return t == 3 || t == 4 || t == 5 || t == 10 || t == 15; }

typedef struct {
	u32   time_ms;
	float x, y, z;
} SrcPoint;

/* bisect.bisect_right(times, t) - 1 clamped to [0, n-2] -- on the times in
 * FILE order (a few charts are not monotonic; the result must still be the
 * converter's) */
static u32 rail_seg_at(const SrcPoint* p, u32 n, s64 t)
{
	u32 lo = 0, hi = n;
	s64 i;
	if (n < 2) return 0;
	while (lo < hi) {
		u32 mid = (lo + hi) / 2;
		if (t < (s64)p[mid].time_ms) hi = mid;
		else lo = mid + 1;
	}
	i = (s64)lo - 1;
	if (i > (s64)n - 2) i = (s64)n - 2;
	if (i < 0) i = 0;
	return (u32)i;
}

/* linear interpolation by time, clamped (chart_dump.PathLookup.at), in double */
static void rail_at(const SrcPoint* p, u32 n, s64 t, float out[3])
{
	u32 i;
	double u;
	s64 t0, t1;
	if (n == 0) { out[0] = out[1] = out[2] = 0.0f; return; }
	if (n == 1) { out[0] = p[0].x; out[1] = p[0].y; out[2] = p[0].z; return; }
	i = rail_seg_at(p, n, t);
	t0 = p[i].time_ms;
	t1 = p[i + 1].time_ms;
	u = t1 > t0 ? (double)(t - t0) / (double)(t1 - t0) : 0.0;
	if (u < 0.0) u = 0.0;
	if (u > 1.0) u = 1.0;
	out[0] = (float)((double)p[i].x + ((double)p[i + 1].x - (double)p[i].x) * u);
	out[1] = (float)((double)p[i].y + ((double)p[i + 1].y - (double)p[i].y) * u);
	out[2] = (float)((double)p[i].z + ((double)p[i + 1].z - (double)p[i].z) * u);
}

/* t + `beats` at the tempo where the sustain starts, int() truncated: the game's mark+0xb0 = t + length_beats x
 * 60000 / bpm(t) (wwp3ds game-rules.md 3.6, from its code), NOT integrated over a tempo change inside the sustain.
 * The charts agree: a sustain crossing a tempo change (GC4MAX 93, GC1EX 18, Wai Wai Party 207) never has a note
 * starting inside it read this way, while integrated 25 would.  (wwp3ds tools/chart2wch.py integrates, "as a
 * precaution": its .wch differs from this image in those end times; tools/test_native_reader.py checks just that.) */
static s64 end_ms(const WchBpm* bpm, u32 nb, s64 t, float beats)
{
	u32 k, b = nb ? bpm[0].bpm : 0;
	double beat_ms;
	for (k = 1; k < nb && (s64)bpm[k].time_ms <= t; k++) b = bpm[k].bpm;
	if (!b) return t;
	beat_ms = 60000.0 / (double)b;                          /* (the same operations as before: an end within one tempo is unchanged) */
	return (s64)((double)t + (double)beats * beat_ms);
}

typedef struct {
	const WchBpm*   bpm;
	u32             nb;
	const SrcPoint* rail;
	u32             nr;
	u32             type6;
} Ctx;

/* One 99-byte record -> the WchNote (chart2wch.convert_note). */
static const char* convert_note(const Ctx* c, const u8* raw, WchNote* n)
{
	u32 ftype = raw[4], flags = raw[5], typ, k;
	s16 s[9];
	float fA, pos[3];
	memset(n, 0, sizeof *n);
	n->time_ms = be32(raw);
	typ = flags != 0 ? 1u : ftype;                      /* rewrite 1 */
	if (!type_legal(typ)) return "a note type outside {1..10, 15}";
	if (typ == WCH_TYPE_6) ((Ctx*)c)->type6++;
	for (k = 0; k < 9; k++) s[k] = be16s(raw + 6 + 2 * k);
	fA = bef(raw + 0x19);
	if (type_direction(typ) && fA <= 0.0f) fA = 1.0f;   /* rewrite 2 */
	n->type = (u8)typ;
	n->flags = (u8)flags;
	n->cls = (u8)((type_direction(typ) ? WCH_CLS_DIRECTION : 0u) | (type_sustained(typ) ? WCH_CLS_SUSTAINED : 0u));
	n->flag_18 = raw[0x18];
	n->gfx = s[0]; n->s16_1 = s[1]; n->s16_2 = s[2]; n->s16_3 = s[3]; n->s16_4 = s[4];
	n->s16_5 = s[5]; n->s16_6 = s[6]; n->kind = s[7]; n->s16_8 = s[8];
	n->flag_25 = raw[0x25];
	n->flag_26 = raw[0x26];
	n->fA = fA;
	n->fB_deg = bef(raw + 0x1d);
	n->fC_deg = bef(raw + 0x21);
	n->fD = bef(raw + 0x27);
	n->fE = bef(raw + 0x2b);
	n->fF = bef(raw + 0x2f);
	n->length_beats = bef(raw + 0x33);
	n->color = be32(raw + 0x37);
	n->color2 = be32(raw + 0x3b);
	n->small = be32(raw + 0x3f);
	n->g43 = bef(raw + 0x43);
	n->g47 = be32(raw + 0x47);
	n->g4b = bef(raw + 0x4b);
	n->g4f = bef(raw + 0x4f);
	n->g53 = bef(raw + 0x53);
	n->g57 = bef(raw + 0x57);
	n->g5b = bef(raw + 0x5b);
	n->chain = be32(raw + 0x5f);
	if (n->cls & WCH_CLS_SUSTAINED) {
		s64 e = end_ms(c->bpm, c->nb, n->time_ms, n->length_beats);
		if (e < 0 || e > 0xffffffffLL) return "a sustained note ends outside the time range";
		n->end_ms = (u32)e;
	}
	n->dual = WCH_DUAL_NONE;
	n->rail_seg = (u16)rail_seg_at(c->rail, c->nr, n->time_ms);
	rail_at(c->rail, c->nr, n->time_ms, pos);
	n->rail_x = pos[0];
	n->rail_y = pos[1];
	n->rail_z = pos[2];
	return NULL;
}

/* ---- the _ext sidecar -------------------------------------------------------- */

static void ext_path_of(const char* path, char* out, size_t n)
{
	size_t l = strlen(path);
	out[0] = '\0';
	if (l >= 7 && !strcmp(path + l - 7, ".dat.gz") && l + 5 <= n) {
		memcpy(out, path, l - 7);
		strcpy(out + l - 7, "_ext.dat.gz");
	} else if (l >= 4 && (!strcmp(path + l - 4, ".dat") || !strcmp(path + l - 4, ".DAT")) && l + 5 <= n) {
		memcpy(out, path, l - 4);
		strcpy(out + l - 4, path[l - 3] == 'D' ? "_ext.DAT" : "_ext.dat");
	} else if (l + 5 <= n) {
		memcpy(out, path, l);
		strcpy(out + l, "_ext");
	}
}

/* The tag-2 body's note array: *at = its first record, *count.  False if the
 * file is absent or has no tag 2 (no duals); `why` set on a malformed one.
 * (Its four timing lists are the partner lane's; the main lane's are in
 * section 0.) */
static bool ext_notes(const u8* d, size_t n, size_t* at, u32* count, const char** why)
{
	size_t o = 0;
	while (o + 5 <= n) {
		u8 tag = d[o];
		size_t sz = be32(d + o + 1), p, end;
		size_t body = o + 5;
		u32 k, nstr, cnt;
		o += 5 + sz;
		if (tag != 2) continue;
		end = body + sz;
		if (end > n) { *why = "_ext: the tag-2 block runs past the end"; return false; }
		p = body + 1;                                     /* u8 slot */
		for (k = 0; k < 4; k++) {
			s16 m;
			if (p + 2 > end) { *why = "_ext: truncated"; return false; }
			m = be16s(d + p);
			if (m < 0) { *why = "_ext: a negative table size"; return false; }
			p += 2 + 12u * (u32)m;
		}
		if (p + 4 > end) { *why = "_ext: truncated"; return false; }
		nstr = be32(d + p);
		p += 4;
		for (k = 0; k < nstr; k++) {
			if (p >= end) { *why = "_ext: truncated"; return false; }
			p += 1u + d[p] + 4u;
		}
		if (p + 4 > end) { *why = "_ext: truncated"; return false; }
		cnt = be32(d + p);
		p += 4;
		if ((u64)p + (u64)cnt * SRC_NOTE_SIZE > end) { *why = "_ext: the note array runs past the block"; return false; }
		*at = p;
		*count = cnt;
		return true;
	}
	return false;
}

/* ---- the chart ---------------------------------------------------------------- */

bool src_chart_is_source_name(const char* path)
{
	size_t l = strlen(path);
	return (l >= 4 && (!strcmp(path + l - 4, ".dat") || !strcmp(path + l - 4, ".DAT"))) ||
	       (l >= 7 && !strcmp(path + l - 7, ".dat.gz"));
}

void src_chart_free(SrcChart* c)
{
	if (!c) return;
	free(c->blob);
	free(c->keys);
	memset(c, 0, sizeof *c);
}

static const char* fail_fmt(char* err, size_t err_n, const char* what, long a, long b)
{
	if (!err || !err_n) return what;
	snprintf(err, err_n, what, a, b);
	return err;
}

const char* src_chart_read(const char* path, const char* stem, SrcChart* out, char* err, size_t err_n)
{
	const char* why = NULL;
	size_t n = 0, p;
	u8* d;
	u32 offs[10], version, i, nb, nr, nstr, note_n, key_n, dual_n = 0;
	size_t notes_at, ext_at = 0;
	float p3[3];
	WchBpm* bpm = NULL;
	SrcPoint* rail = NULL;
	WchNote *notes = NULL, *duals = NULL;
	u8* ext = NULL;
	size_t ext_n = 0;
	char name[WCH_STEM_LEN + 1], extp[1024];
	Ctx ctx;
	bool unsorted = false;

	memset(out, 0, sizeof *out);
	if (err && err_n) err[0] = '\0';
	d = load_bytes(path, &n, &why);
	if (!d) return why;

#define FAIL(msg) do { why = (msg); goto done; } while (0)
	if (n < SRC_HDR_LEGACY) FAIL("shorter than a chart header");
	for (i = 0; i < 10; i++) offs[i] = be32(d + 4 * i);
	if (offs[0] == SRC_HDR_LEGACY) {
		version = WCH_SRC_VERSION_ARCADE;                /* the arcade's legacy header */
	} else if (offs[0] == SRC_HDR_RETAIL && n >= SRC_HDR_RETAIL) {
		/* 10705 is Wai Wai Party's (every one of its charts).  The arcade
		 * also ships this header with its older versions (10201 .. 10501 in
		 * GC1EX), whose sections read like its legacy-header charts: those
		 * are marked 10702 as the importer marked them (no extension blocks) */
		version = be32(d + 48);
		if (version != WCH_SRC_VERSION) {
			if (version < 10000u || version > WCH_SRC_VERSION)
				FAIL(fail_fmt(err, err_n, "chart version %ld not known", (long)version, 0));
			version = WCH_SRC_VERSION_ARCADE;
		}
	} else {
		FAIL("not a chart (unknown header size)");
	}
	for (i = 0; i < 10; i++) if (offs[i] > n) FAIL("a section offset lies past the end");

	/* section 0: p[3], the BPM map */
	p = offs[0];
	if (p + 14 > n) FAIL("section 0 truncated");
	p3[0] = bef(d + p); p3[1] = bef(d + p + 4); p3[2] = bef(d + p + 8);
	{
		s16 m = be16s(d + p + 12);
		if (m <= 0) FAIL("empty BPM map");
		nb = (u32)m;
	}
	p += 14;
	if (p + 8u * nb > n) FAIL("the BPM map runs past the end");
	bpm = (WchBpm*)malloc(nb * sizeof *bpm);
	if (!bpm) FAIL("out of memory");
	for (i = 0; i < nb; i++) {
		bpm[i].time_ms = be32(d + p + 8 * i);
		bpm[i].bpm = be32(d + p + 8 * i + 4);
		if (bpm[i].bpm == 0) FAIL("a BPM of 0");
	}
	/* UGCC: after the BPM map, the main lane's four timing lists (Miss, Unmute, Limit, Mute: s16 m;
	 * m x {u32 time, u32 kind, f32 value}; game-rules.md 2) -- the judge's windows where the game sets
	 * no override (rules.h).  Kept only when all four read inside the file. */
	{
		size_t q = p + 8u * nb;
		u32 k;
		TimingList tl[TL_COUNT];
		bool ok = true;
		memset(tl, 0, sizeof tl);
		for (k = 0; k < TL_COUNT && ok; k++) {
			s16 m;
			if (q + 2 > n) { ok = false; break; }
			m = be16s(d + q);
			if (m < 0 || q + 2 + 12u * (u32)m > n) { ok = false; break; }
			for (i = 0; i < (u32)m && tl[k].n < RULES_LIST_MAX; i++) {
				const u8* e = d + q + 2 + 12u * i;
				TimingEntry* te = &tl[k].e[tl[k].n++];
				te->time_ms = be32(e);
				te->kind = be32(e + 4);
				te->value = bef(e + 8);
			}
			q += 2 + 12u * (u32)m;
		}
		if (ok) memcpy(out->lists, tl, sizeof tl);
	}

	/* section 2: the rail, file order */
	p = offs[2];
	if (p + 4 > n) FAIL("section 2 truncated");
	nr = be32(d + p);
	p += 4;
	if ((u64)p + (u64)nr * 16u > n) FAIL("the rail runs past the end");
	rail = (SrcPoint*)malloc((nr ? nr : 1) * sizeof *rail);
	if (!rail) FAIL("out of memory");
	for (i = 0; i < nr; i++) {
		const u8* q = d + p + 16 * i;
		rail[i].time_ms = be32(q);
		rail[i].x = bef(q + 4);
		rail[i].y = bef(q + 8);
		rail[i].z = bef(q + 12);
		if (i && rail[i].time_ms < rail[i - 1].time_ms) unsorted = true;
	}

	/* section 3: the notes */
	p = offs[3];
	if (p + 4 > n) FAIL("section 3 truncated");
	nstr = be32(d + p);
	p += 4;
	for (i = 0; i < nstr; i++) {
		if (p >= n) FAIL("section 3 truncated");
		p += 1u + d[p] + 4u;
	}
	if (p + 4 > n) FAIL("section 3 truncated");
	note_n = be32(d + p);
	notes_at = p + 4;
	if ((u64)notes_at + (u64)note_n * SRC_NOTE_SIZE > n) FAIL("the notes run past the end");

	/* section 4: the camera keys */
	p = offs[4];
	if (p + 4 > n) FAIL("section 4 truncated");
	key_n = be32(d + p);
	p += 4;
	if ((u64)p + (u64)key_n * SRC_CAM_SIZE > n) FAIL("the camera keys run past the end");
	if (key_n) {
		out->keys = (RenderCamKey*)calloc(key_n, sizeof *out->keys);
		if (!out->keys) FAIL("out of memory");
		for (i = 0; i < key_n; i++) render_cam_key_from_s4(d + p + SRC_CAM_SIZE * i, &out->keys[i]);
		out->key_count = key_n;
	}

	/* the notes, converted */
	ctx.bpm = bpm;
	ctx.nb = nb;
	ctx.rail = rail;
	ctx.nr = nr;
	ctx.type6 = 0;
	notes = (WchNote*)calloc(note_n ? note_n : 1, sizeof *notes);
	if (!notes) FAIL("out of memory");
	for (i = 0; i < note_n; i++) {
		const char* e = convert_note(&ctx, d + notes_at + SRC_NOTE_SIZE * i, &notes[i]);
		if (e) {
			if (err && err_n) {
				snprintf(err, err_n, "note %u: %s", (unsigned)i, e);
				FAIL(err);
			}
			FAIL(e);
		}
	}
	for (i = 1; i < note_n; i++)
		if (notes[i].time_ms <= notes[i - 1].time_ms)
			FAIL(fail_fmt(err, err_n, "note times not strictly increasing at index %ld", (long)i, 0));

	/* the DUAL SLIDE partners: paired by exact time with a SLIDE main note */
	ext_path_of(path, extp, sizeof extp);
	if (extp[0] && u_is_file(extp)) {
		const char* e = NULL;
		ext = load_bytes(extp, &ext_n, &e);
		if (!ext) FAIL(e ? e : "cannot read the _ext file");
		e = NULL;
		if (!ext_notes(ext, ext_n, &ext_at, &dual_n, &e)) {
			if (e) FAIL(e);
			dual_n = 0;
		}
	}
	if (dual_n) {
		duals = (WchNote*)calloc(dual_n, sizeof *duals);
		if (!duals) FAIL("out of memory");
		for (i = 0; i < dual_n; i++) {
			WchNote* dn = &duals[i];
			u32 lo = 0, hi = note_n;
			const char* e = convert_note(&ctx, ext + ext_at + SRC_NOTE_SIZE * i, dn);
			if (e) FAIL(e);
			while (lo < hi) {                             /* the main note at exactly this time */
				u32 mid = (lo + hi) / 2;
				if (notes[mid].time_ms < dn->time_ms) lo = mid + 1;
				else hi = mid;
			}
			if (lo >= note_n || notes[lo].time_ms != dn->time_ms)
				FAIL(fail_fmt(err, err_n, "a slot-1 note at %ld ms has no main note at that time", (long)dn->time_ms, 0));
			if (notes[lo].type != WCH_TYPE_SLIDE)
				FAIL(fail_fmt(err, err_n, "the slot-1 note at %ld ms pairs with a type-%ld main note", (long)dn->time_ms, (long)notes[lo].type));
			if (notes[lo].dual != WCH_DUAL_NONE)
				FAIL(fail_fmt(err, err_n, "two slot-1 notes at %ld ms", (long)dn->time_ms, 0));
			notes[lo].dual = (u16)i;
			dn->dual = (u16)lo;
		}
	}

	/* the stem */
	if (stem) {
		if (strlen(stem) > WCH_STEM_LEN) FAIL("the chart name is longer than 32 bytes");
		strcpy(name, stem);
	} else {
		const char* b = u_basename(path);
		size_t l = strlen(b);
		if (l >= 7 && !strcmp(b + l - 7, ".dat.gz")) l -= 7;
		else if (l >= 4 && (!strcmp(b + l - 4, ".dat") || !strcmp(b + l - 4, ".DAT"))) l -= 4;
		if (l > WCH_STEM_LEN) FAIL("the chart name is longer than 32 bytes");
		memcpy(name, b, l);
		name[l] = '\0';
	}

	/* the image (wchfmt.write_wch) */
	{
		u32 off_bpm = (u32)sizeof(WchHeader);
		u32 off_rail = off_bpm + nb * (u32)sizeof(WchBpm);
		u32 off_notes = off_rail + nr * (u32)sizeof(WchRail);
		u32 off_dual = off_notes + note_n * (u32)sizeof(WchNote);
		u32 total = off_dual + dual_n * (u32)sizeof(WchNote);
		size_t sl = strlen(name);
		WchHeader* h;
		WchRail* rw;
		double cum = 0.0;
		u8* blob = (u8*)calloc(1, total);
		if (!blob) FAIL("out of memory");
		h = (WchHeader*)blob;
		memcpy(h->magic, WCH_MAGIC, 4);
		h->version = WCH_VERSION;
		h->flags = (unsorted ? WCH_FLAG_RAIL_UNSORTED : 0u) | (dual_n ? WCH_FLAG_HAS_DUAL : 0u) |
		           (sl >= 2 && !strcmp(name + sl - 2, "_2") ? WCH_FLAG_VARIANT_2 : 0u);
		h->src_version = version;
		h->note_count = note_n;
		h->dual_count = dual_n;
		h->rail_count = nr;
		h->bpm_count = nb;
		h->off_bpm = off_bpm;
		h->off_rail = off_rail;
		h->off_notes = off_notes;
		h->off_dual = off_dual;
		h->p0_s = p3[0];
		h->p1_s = p3[1];
		h->p2_s = p3[2];
		h->last_note_ms = note_n ? notes[note_n - 1].time_ms : 0;
		h->max_chain_ref = 0;
		h->reserved0 = 0;
		memcpy(h->stem, name, sl);                         /* NUL-padded by calloc */
		memcpy(blob + off_bpm, bpm, nb * sizeof(WchBpm));
		rw = (WchRail*)(blob + off_rail);
		for (i = 0; i < nr; i++) {
			/* the loader's |p[i+1] - p[i]| in double, stored as f32; the
			 * running sum of the stored values (chart2wch) */
			float seg = 0.0f;
			if (i + 1 < nr) {
				double dx = (double)rail[i + 1].x - (double)rail[i].x;
				double dy = (double)rail[i + 1].y - (double)rail[i].y;
				double dz = (double)rail[i + 1].z - (double)rail[i].z;
				seg = (float)sqrt(dx * dx + dy * dy + dz * dz);
			}
			rw[i].time_ms = rail[i].time_ms;
			rw[i].x = rail[i].x;
			rw[i].y = rail[i].y;
			rw[i].z = rail[i].z;
			rw[i].seg_len = seg;
			rw[i].cum_len = (float)cum;
			cum += (double)seg;
		}
		memcpy(blob + off_notes, notes, note_n * sizeof(WchNote));
		if (dual_n) memcpy(blob + off_dual, duals, dual_n * sizeof(WchNote));
		out->blob = blob;
		out->size = total;
		out->src_version = version;
		out->type6_count = ctx.type6;
	}
#undef FAIL

done:
	free(d);
	free(ext);
	free(bpm);
	free(rail);
	free(notes);
	free(duals);
	if (why) {
		free(out->keys);
		free(out->blob);
		memset(out, 0, sizeof *out);
	}
	return why;
}
