// StageRenderer.cs -- the chart's 3D stage behind the play field: the
// section-8 background, the section-6 screen effect (ScreenFx), then every stage object in the game's order (the
// core evaluates the scene per frame: ugcc_stage_eval), each a .tumo model in
// its flat colour with depth and the stage's fog (Resources/UgccStage.shader).
// One mesh per model: submesh 0 its triangles, 1 its line layers, 2 its edge
// list (a wireframe object draws that instead).  Everything is recorded into
// a command buffer on the play camera before its opaque pass, so it draws
// first, in exactly this order, under the marks (which do not test depth).
// The game dims its stage target by 0.92 before the play layer: the colours
// are scaled by that here.
using System;
using UnityEngine;
using UnityEngine.Rendering;
using Ugcc.Core;
using UCamera = UnityEngine.Camera;

namespace Ugcc
{
	public sealed class StageRenderer : IDisposable
	{
		const float Brightness = 0.92f;

		readonly Stage stage;
		readonly UCamera cam;
		readonly Mesh[] meshes;
		readonly bool[] hasTri, hasLine, hasEdge;
		readonly Material objMat, bgMat;
		readonly Mesh bgQuad;
		readonly CommandBuffer cb;
		readonly MaterialPropertyBlock mpb = new MaterialPropertyBlock();
		readonly StageItem[] items;
		readonly ScreenFx fx = new ScreenFx();
		readonly Particles particles;                            // section 5 (null: none)
		readonly Color[] bgColors = new Color[4];
		static readonly int ColorId = Shader.PropertyToID("_Color");
		static readonly int FogColorId = Shader.PropertyToID("_UgccFogColor");
		static readonly int FogDensityId = Shader.PropertyToID("_UgccFogDensity");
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
				hasTri[i] = tri.Length > 0;
				hasLine[i] = line.Length > 0;
				hasEdge[i] = edge.Length > 0;
			}
			objMat = new Material(Resources.Load<Shader>("UgccStage"));
			bgMat = new Material(Resources.Load<Shader>("UgccStageBg"));
			bgQuad = new Mesh { name = "stage background" };
			bgQuad.vertices = new[] { new Vector3(-1, 1, 0), new Vector3(1, 1, 0), new Vector3(-1, -1, 0), new Vector3(1, -1, 0) };
			bgQuad.triangles = new[] { 0, 1, 2, 2, 1, 3 };
			bgQuad.colors = bgColors;
			bgQuad.bounds = new Bounds(Vector3.zero, Vector3.one * 1.0e6f);
			bgQuad.MarkDynamic();
			items = new StageItem[Math.Max(1, s.Info.ObjectCount)];
			cb = new CommandBuffer { name = "UGCC stage" };
			cam.AddCommandBuffer(CameraEvent.BeforeForwardOpaque, cb);
		}

		/// <summary>Record the stage at tMs (the env from the same instant).</summary>
		public void Draw(int tMs, StageEnv env, ScreenFx.View view, Matrix4x4 viewMatrix)
		{
			cb.Clear();
			if (env.HasBg != 0) {
				bgColors[0] = new Color(env.Bg00, env.Bg01, env.Bg02, 1f) * Brightness;
				bgColors[1] = new Color(env.Bg10, env.Bg11, env.Bg12, 1f) * Brightness;
				bgColors[2] = new Color(env.Bg20, env.Bg21, env.Bg22, 1f) * Brightness;
				bgColors[3] = new Color(env.Bg30, env.Bg31, env.Bg32, 1f) * Brightness;
				bgQuad.colors = bgColors;
				cb.DrawMesh(bgQuad, Matrix4x4.identity, bgMat, 0, 0);
			}
			fx.Record(cb, env, view);                                // section 6, after the background (0x6d4d0)
			cb.SetGlobalFloat(FogDensityId, env.FogOn != 0 ? env.FogDensity : 0f);
			cb.SetGlobalColor(FogColorId, new Color(env.FogR * Brightness, env.FogG * Brightness, env.FogB * Brightness, 1f));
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
				mpb.SetColor(ColorId, new Color(it.R * Brightness, it.G * Brightness, it.B * Brightness, it.A));
				Mesh mesh = meshes[it.Model];
				if (it.Wire != 0) {
					if (hasEdge[it.Model]) cb.DrawMesh(mesh, m, objMat, 2, 0, mpb);
				} else {
					if (hasTri[it.Model]) cb.DrawMesh(mesh, m, objMat, 0, 0, mpb);
					if (hasLine[it.Model]) cb.DrawMesh(mesh, m, objMat, 1, 0, mpb);
				}
			}
			if (particles != null) particles.Record(cb, tMs, viewMatrix);        // section 5, after the scene objects (0x6e404)
		}

		public void Clear() { cb.Clear(); }

		public void Dispose()
		{
			if (cam != null) cam.RemoveCommandBuffer(CameraEvent.BeforeForwardOpaque, cb);
			cb.Release();
			foreach (Mesh m in meshes) if (m != null) UnityEngine.Object.Destroy(m);
			UnityEngine.Object.Destroy(bgQuad);
			UnityEngine.Object.Destroy(objMat);
			UnityEngine.Object.Destroy(bgMat);
			fx.Dispose();
			if (particles != null) particles.Dispose();
		}
	}
}
