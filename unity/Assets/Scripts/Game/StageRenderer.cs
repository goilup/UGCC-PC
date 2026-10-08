// StageRenderer.cs -- the chart's 3D stage behind the play field: the
// section-8 background, the section-6 screen effect (ScreenFx), then every stage object in the game's order (the
// core evaluates the scene per frame: ugcc_stage_eval), each a .tumo model in
// its flat colour with depth and the stage's fog (Resources/UgccStage.shader).
// One mesh per model: submesh 0 its triangles, 1 its line layers, 2 its edge
// list (a wireframe object draws that instead).  Everything is recorded into
// a command buffer on the play camera before its opaque pass, so it draws
// first, in exactly this order, under the marks (which do not test depth).
// The colours are the chart's as they are: the arcade does not dim its stage
// (game.decrypted.exe draws it straight to the frame; Wai Wai Party's 0.92 is
// its own), and its lines are one pixel of its 720 x 1280 frame.
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using Ugcc.Core;
using UCamera = UnityEngine.Camera;

namespace Ugcc
{
	public sealed class StageRenderer : IDisposable
	{
		readonly Stage stage;
		readonly UCamera cam;
		readonly Mesh[] meshes;
		readonly Mesh[] lineMeshes, edgeMeshes;               // the line layers and edge lists, widened on screen
		readonly bool[] hasTri, hasLine, hasEdge;
		readonly Material objMat, bgMat, lineMat;
		readonly Mesh bgQuad;
		readonly CommandBuffer cb;
		readonly MaterialPropertyBlock mpb = new MaterialPropertyBlock();
		readonly StageItem[] items;
		readonly ScreenFx fx = new ScreenFx();
		readonly Particles particles;                            // section 5 (null: none)
		readonly Color[] bgColors = new Color[9];                // the 3 x 3 grid's points, row by row from the top left
		// the four corners, split from the top right to the bottom left (0x5796f0); the grid's four quarters, each
		// split from the centre to its corner (0x57a9b0 at 0x642693..0x642975)
		static readonly int[] QuadTris = { 0, 2, 6, 6, 2, 8 };
		static readonly int[] GridTris = { 0, 1, 4, 0, 4, 3, 1, 2, 4, 2, 5, 4, 3, 4, 6, 4, 7, 6, 4, 5, 8, 4, 8, 7 };
		bool bgGrid;
		static readonly int ColorId = Shader.PropertyToID("_Color");
		static readonly int FogColorId = Shader.PropertyToID("_UgccFogColor");
		static readonly int FogDensityId = Shader.PropertyToID("_UgccFogDensity");
		static readonly int LineWidthId = Shader.PropertyToID("_UgccLineWidth");
		static readonly int ViewportId = Shader.PropertyToID("_UgccViewportPx");
		public int Drawn;
		public int ParticlesPlanned { get { return particles != null ? particles.Count : 0; } }
		public int ParticlesDrawn { get { return particles != null ? particles.Drawn : 0; } }
		public int FxKind { get { return fx.LastKind; } }

		public StageRenderer(UCamera camera, Stage s, Particles p)
		{
			particles = p;
			stage = s;
			cam = camera;
			int n = Math.Max(0, s.Info.ModelCount);
			meshes = new Mesh[n];
			lineMeshes = new Mesh[n];
			edgeMeshes = new Mesh[n];
			hasTri = new bool[n];
			hasLine = new bool[n];
			hasEdge = new bool[n];
			for (int i = 0; i < n; i++) {
				ModelInfo mi;
				if (!s.Model(i, out mi) || mi.Ok == 0 || mi.VertexCount == 0) continue;
				float[] v = new float[mi.VertexCount * 3];
				int[] tri = new int[mi.TriIndexCount], line = new int[mi.LineIndexCount], edge = new int[mi.EdgeIndexCount];
				if (!s.ModelData(i, v, tri, line, edge)) continue;
				Vector3[] pos = new Vector3[mi.VertexCount];
				for (int k = 0; k < pos.Length; k++) pos[k] = new Vector3(v[k * 3], v[k * 3 + 1], v[k * 3 + 2]);
				Mesh m = new Mesh { name = "stage model " + i, indexFormat = IndexFormat.UInt32 };
				m.vertices = pos;
				m.subMeshCount = 3;
				m.SetIndices(tri, MeshTopology.Triangles, 0, false);
				m.SetIndices(line, MeshTopology.Lines, 1, false);
				m.SetIndices(edge, MeshTopology.Lines, 2, false);
				m.bounds = new Bounds(Vector3.zero, Vector3.one * 1.0e6f);
				meshes[i] = m;
				lineMeshes[i] = ThickLines(pos, line, "stage lines " + i);
				edgeMeshes[i] = ThickLines(pos, edge, "stage edges " + i);
				hasTri[i] = tri.Length > 0;
				hasLine[i] = line.Length > 0;
				hasEdge[i] = edge.Length > 0;
			}
			objMat = new Material(Resources.Load<Shader>("UgccStage"));
			lineMat = new Material(Resources.Load<Shader>("UgccStageLine"));
			bgMat = new Material(Resources.Load<Shader>("UgccStageBg"));
			bgQuad = new Mesh { name = "stage background" };
			bgQuad.vertices = new[] { new Vector3(-1, 1, 0), new Vector3(0, 1, 0), new Vector3(1, 1, 0), new Vector3(-1, 0, 0), new Vector3(0, 0, 0),
			                          new Vector3(1, 0, 0), new Vector3(-1, -1, 0), new Vector3(0, -1, 0), new Vector3(1, -1, 0) };
			bgQuad.colors = bgColors;
			bgQuad.triangles = QuadTris;
			bgQuad.bounds = new Bounds(Vector3.zero, Vector3.one * 1.0e6f);
			bgQuad.MarkDynamic();
			items = new StageItem[Math.Max(1, s.Info.ObjectCount)];
			cb = new CommandBuffer { name = "UGCC stage" };
			cam.AddCommandBuffer(CameraEvent.BeforeForwardOpaque, cb);
		}

		/// <summary>A line list as screen-widened quads (UgccStageLine.shader): four vertices per
		/// segment, each carrying the segment's other end and its side.</summary>
		static Mesh ThickLines(Vector3[] pos, int[] idx, string name)
		{
			int segs = idx.Length / 2;
			if (segs == 0) return null;
			Vector3[] v = new Vector3[segs * 4], other = new Vector3[segs * 4];
			Vector2[] side = new Vector2[segs * 4];
			int[] tri = new int[segs * 6];
			for (int s = 0; s < segs; s++) {
				Vector3 p = pos[idx[2 * s]], q = pos[idx[2 * s + 1]];
				int b = s * 4;
				// at q the screen direction runs the other way, so its sides are swapped
				v[b] = p; other[b] = q; side[b] = new Vector2(-1f, 0f);
				v[b + 1] = p; other[b + 1] = q; side[b + 1] = new Vector2(1f, 0f);
				v[b + 2] = q; other[b + 2] = p; side[b + 2] = new Vector2(-1f, 0f);
				v[b + 3] = q; other[b + 3] = p; side[b + 3] = new Vector2(1f, 0f);
				tri[s * 6] = b; tri[s * 6 + 1] = b + 1; tri[s * 6 + 2] = b + 2;
				tri[s * 6 + 3] = b; tri[s * 6 + 4] = b + 2; tri[s * 6 + 5] = b + 3;
			}
			Mesh m = new Mesh { name = name, indexFormat = IndexFormat.UInt32 };
			m.vertices = v;
			m.SetUVs(0, new List<Vector2>(side));
			m.SetUVs(1, new List<Vector3>(other));
			m.triangles = tri;
			m.bounds = new Bounds(Vector3.zero, Vector3.one * 1.0e6f);
			return m;
		}

		/// <summary>Record the stage at tMs (the env from the same instant).</summary>
		public void Draw(int tMs, StageEnv env, ScreenFx.View view, Matrix4x4 viewMatrix)
		{
			cb.Clear();
			if (env.HasBg != 0) {
				bool grid = env.BgGrid != 0;
				bgColors[0] = new Color(env.Bg00, env.Bg01, env.Bg02, 1f);
				bgColors[2] = new Color(env.Bg10, env.Bg11, env.Bg12, 1f);
				bgColors[6] = new Color(env.Bg20, env.Bg21, env.Bg22, 1f);
				bgColors[8] = new Color(env.Bg30, env.Bg31, env.Bg32, 1f);
				bgColors[1] = new Color(env.BgT0, env.BgT1, env.BgT2, 1f);
				bgColors[3] = new Color(env.BgL0, env.BgL1, env.BgL2, 1f);
				bgColors[4] = new Color(env.BgC0, env.BgC1, env.BgC2, 1f);
				bgColors[5] = new Color(env.BgR0, env.BgR1, env.BgR2, 1f);
				bgColors[7] = new Color(env.BgB0, env.BgB1, env.BgB2, 1f);
				bgQuad.colors = bgColors;
				if (grid != bgGrid) { bgGrid = grid; bgQuad.triangles = grid ? GridTris : QuadTris; }
				cb.DrawMesh(bgQuad, Matrix4x4.identity, bgMat, 0, 0);
			}
			fx.Record(cb, env, view);                                // section 6, after the background (0x6d4d0)
			cb.SetGlobalFloat(FogDensityId, env.FogOn != 0 ? env.FogDensity : 0f);
			// lines one frame pixel wide (the arcade's D3D lines in its 720 x 1280 frame), never under one of ours
			cb.SetGlobalFloat(LineWidthId, FramePixel(view));
			cb.SetGlobalVector(ViewportId, new Vector4(view.W, view.H, 0f, 0f));
			cb.SetGlobalColor(FogColorId, new Color(env.FogR, env.FogG, env.FogB, 1f));
			int n = stage.Eval(tMs, items);
			Drawn = n;
			for (int i = 0; i < n; i++) {
				StageItem it = items[i];
				if (it.Model < 0 || it.Model >= meshes.Length || meshes[it.Model] == null) continue;
				Matrix4x4 m = new Matrix4x4();
				m.m00 = it.M00; m.m01 = it.M01; m.m02 = it.M02; m.m03 = it.M03;
				m.m10 = it.M10; m.m11 = it.M11; m.m12 = it.M12; m.m13 = it.M13;
				m.m20 = it.M20; m.m21 = it.M21; m.m22 = it.M22; m.m23 = it.M23;
				m.m30 = it.M30; m.m31 = it.M31; m.m32 = it.M32; m.m33 = it.M33;
				mpb.SetColor(ColorId, new Color(it.R, it.G, it.B, it.A));
				Mesh mesh = meshes[it.Model];
				if (it.Wire != 0) {
					if (edgeMeshes[it.Model] != null) cb.DrawMesh(edgeMeshes[it.Model], m, lineMat, 0, 0, mpb);
				} else {
					if (hasTri[it.Model]) cb.DrawMesh(mesh, m, objMat, 0, 0, mpb);
					if (lineMeshes[it.Model] != null) cb.DrawMesh(lineMeshes[it.Model], m, lineMat, 0, 0, mpb);
				}
			}
			if (particles != null) particles.Record(cb, tMs, viewMatrix);        // section 5, after the scene objects (0x6e404)
		}

		public void Clear() { cb.Clear(); }

		/// <summary>One pixel of the arcade's 720 x 1280 frame in ours (the frame's width spans the view's
		/// shorter side), never under one.</summary>
		public static float FramePixel(ScreenFx.View view) { return Mathf.Max(1f, Mathf.Min(view.W, view.H) / 720f); }

		public void Dispose()
		{
			if (cam != null) cam.RemoveCommandBuffer(CameraEvent.BeforeForwardOpaque, cb);
			cb.Release();
			foreach (Mesh m in meshes) if (m != null) UnityEngine.Object.Destroy(m);
			foreach (Mesh m in lineMeshes) if (m != null) UnityEngine.Object.Destroy(m);
			foreach (Mesh m in edgeMeshes) if (m != null) UnityEngine.Object.Destroy(m);
			UnityEngine.Object.Destroy(lineMat);
			UnityEngine.Object.Destroy(bgQuad);
			UnityEngine.Object.Destroy(objMat);
			UnityEngine.Object.Destroy(bgMat);
			fx.Dispose();
			if (particles != null) particles.Dispose();
		}
	}
}
