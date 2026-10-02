/*
 * mesh.h -- a 3D model of the author's own, read for the stage editor
 * (docs/chart-editor.md 15): positions, triangles and line segments, which is
 * all a stage model is (the games' are unlit and flat-coloured: the colour is
 * the scene object's).  tumo.h writes the result as the games' .tumo.
 *
 *   .obj         v (x y z), f (3 or more corners, fanned), l (polylines);
 *                materials, normals and texture coordinates are left out
 *   .gltf .glb   glTF 2.0: every mesh the default scene's nodes hold, with the
 *                nodes' transforms; triangles, strips, fans, lines, line strips
 *                and loops; buffers in the .glb, beside the .gltf or as data: URIs
 *   .tumo        a model in the games' own format
 *
 * The positions are welded (one vertex per distinct position: the games draw
 * no normals or texture coordinates, and the wireframe needs shared edges) and
 * faces that collapse are dropped.
 */
#ifndef UGCC_MESH_H
#define UGCC_MESH_H

#include "porttypes.h"

typedef struct {
	float* v;          /* xyz */
	u32    nv;
	u32*   tri;        /* 3 indices each */
	u32    ntri;
	u32*   line;       /* 2 each */
	u32    nline;
	bool   had_textures, had_colors, had_points;   /* what the source had that a stage model cannot show */
	u32    dropped;    /* faces that collapsed */
} Mesh;

/* Read `path` (by its extension).  NULL on success, else a reason (*m is then empty). */
const char* mesh_load(const char* path, Mesh* m);
void        mesh_free(Mesh* m);

/* The positions scaled, a Z-up source turned Y-up (`z_up`), mirrored left to right
 * (`mirror`: the triangles keep their facing). */
void mesh_transform(Mesh* m, float scale, bool z_up, bool mirror);

/* The bounds of the positions (false when there are none). */
bool mesh_bounds(const Mesh* m, float mn[3], float mx[3]);

#endif /* UGCC_MESH_H */
