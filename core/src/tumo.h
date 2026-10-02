/*
 * tumo.h -- the games' stage model (.tumo), whole and lossless: read into a
 * model that keeps every field, and written back byte for byte (wwp3ds
 * docs/tumo.md 2; tests/tumo_roundtrip.c proves it on every shipped model).
 * The base of the stage editor's own models: an imported mesh (mesh.h) is
 * written as a .tumo the games read the way they read theirs.
 *
 *   s32 object_count, then per object:
 *     s32 texture_count + texture names (u8 length + bytes, CP932)
 *     s32 vertex_count + f32 xyz each
 *     f32 bbox_max[3], |bbox_max|; f32 bbox_min[3], |bbox_min|
 *     s32 layer_count x { s32 mode (0 polygons, 1 lines), s32 texture_no,
 *                         s32 index_count, s32 face_count x
 *                         { s32 corners x { s32 vertex, f32 u, v } } }
 *     s32 edge_count x { s32 a, b }   (the unique undirected edges of every face)
 *     s32 node_count x node            (a skeleton: kept as bytes)
 * Big-endian; floats keep their bits.
 */
#ifndef UGCC_TUMO_H
#define UGCC_TUMO_H

#include "porttypes.h"

typedef struct { s32 v; u32 u, w; } TmCorner;            /* the vertex, the uv's bits */

typedef struct {
	s32       mode;               /* 0 polygons (3 or 4 corners a face), 1 lines (2) */
	s32       texture_no;         /* -1 untextured */
	s32       index_count;        /* what the game's expander emits: 3 a triangle, 6 a quad, 2 a segment */
	u32       nfaces;
	u32*      corners;            /* per face */
	u32       ncorners;
	TmCorner* c;
} TmLayer;

typedef struct {
	u32      ntex;
	u8**     tex;                 /* each: u8 length, then the bytes */
	u32      nv;
	u32*     v;                   /* xyz bits */
	u32      box[8];              /* bbox_max xyz + length, bbox_min xyz + length (bits) */
	u32      nlayers;
	TmLayer* layers;
	u32      nedges;
	s32*     edges;               /* pairs */
	u32      nnodes;
	u8*      nodes;               /* their bytes as read */
	u32      nodes_n;
} TmObject;

typedef struct {
	u32       nobj;
	TmObject* obj;
} TumoFile;

/* Read `n` bytes into *out.  NULL on success, else a short reason (*out is then empty). */
const char* tumo_read(const u8* d, size_t n, TumoFile* out);
/* The file's bytes in a new malloc block, *n its size; NULL if out of memory. */
u8*  tumo_write(const TumoFile* t, size_t* n);
void tumo_free(TumoFile* t);

/* A one-object, untextured model from triangles and line segments (indices into the
 * xyz positions), laid out as the shipped models are: a polygon layer, then a line
 * layer, each only when it has faces; the bounding box and the unique edge list
 * computed.  False if out of memory. */
bool tumo_from_mesh(const float* xyz, u32 nv, const u32* tris, u32 ntris, const u32* lines, u32 nlines, TumoFile* out);

/* What a model asks of the games: its vertices (the largest object's: indices are
 * 16-bit there), all of them, triangles (a quad counts two), line segments, edges,
 * textures and skeleton nodes. */
typedef struct {
	u32 objects, max_object_vertices, vertices, triangles, segments, edges, textures, nodes;
} TumoStats;

void tumo_stats(const TumoFile* t, TumoStats* s);

#endif /* UGCC_TUMO_H */
