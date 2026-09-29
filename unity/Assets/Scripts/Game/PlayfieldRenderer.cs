// PlayfieldRenderer.cs -- the play field of M2: the rail, the marks with their
// approach rings, hold tails, and the player's avatar, rebuilt every frame at
// the frame's exact song time (nothing advances per frame).  One dynamic mesh
// in world space (the engine's coordinates, unchanged), drawn in submission
// order by one material (Resources/UgccShape.shader).  The arcade's own
// sprites and effects replace these shapes in M3.
using System;
using System.Collections.Generic;
using UnityEngine;
using Ugcc.Core;
using CoreCamera = Ugcc.Core.Camera;

namespace Ugcc
{
	public sealed class PlayfieldRenderer : IDisposable
	{
		public const int BehindMs = 600, AheadMs = 3200;
		// sizes: the 3DS port's measurements (wwp3ds render.c): marks ~1.2-1.4 world units across at the
		// reference depth, hold bands ~0.4 wide, the way a thin line of constant width on screen
		const float RailHalfPx = 1.3f, RailGlowHalfPx = 4.5f;   // pixels at a 1080-px-tall view
		const float TailHalfWidth = 0.2f;
		const float MarkRadius = 0.7f, AvatarRadius = 0.45f;
		const int RingLeadMs = 700;

		readonly GameObject go;
		readonly Mesh mesh;
		readonly Material material;
		readonly List<Vector3> pos = new List<Vector3>(4096);
		readonly List<Color32> col = new List<Color32>(4096);
		readonly List<Vector4> uv = new List<Vector4>(4096);
		readonly List<int> tri = new List<int>(8192);
		readonly List<Vector3> strip = new List<Vector3>(512);
		readonly List<byte> stripAlpha = new List<byte>(512);
		MarkState[] marks = new MarkState[512];

		Vector3 eye, right, up;
		Matrix4x4 view;
		float worldPerPixel, pixelScale, orthoDist;
		bool perspective;

		public PlayfieldRenderer(int layer)
		{
			go = new GameObject("Playfield");
			go.layer = layer;
			mesh = new Mesh { name = "playfield", indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
			mesh.MarkDynamic();
			go.AddComponent<MeshFilter>().sharedMesh = mesh;
			MeshRenderer mr = go.AddComponent<MeshRenderer>();
			material = new Material(Resources.Load<Shader>("UgccShape"));
			mr.sharedMaterial = material;
			mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
			mr.receiveShadows = false;
			mr.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
			mr.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
		}

		public void SetVisible(bool v) { go.SetActive(v); }

		// ---- colours ------------------------------------------------------------------

		static Color32 TypeColor(int type)
		{
			switch (type) {
			case NoteType.Slide: return new Color32(255, 150, 40, 255);
			case NoteType.Hold: return new Color32(255, 214, 60, 255);
			case NoteType.Scratch: return new Color32(255, 80, 200, 255);
			case NoteType.Beat: return new Color32(170, 110, 255, 255);
			case NoteType.Critical: return new Color32(255, 70, 70, 255);
			case NoteType.SlideHold: return new Color32(255, 180, 60, 255);
			case NoteType.DualHold: return new Color32(80, 255, 150, 255);
			default: return new Color32(70, 200, 255, 255);
			}
		}

		static bool Sustained(int type)
		{
			return type == NoteType.Hold || type == NoteType.Scratch || type == NoteType.Beat ||
			       type == NoteType.SlideHold || type == NoteType.DualHold;
		}

		static bool Directional(int type) { return type == NoteType.Slide || type == NoteType.SlideHold; }

		// ---- the frame -------------------------------------------------------------------

		/// <summary>Rebuild the mesh for song time `nowMs` seen from `cam`.</summary>
		/// <summary>Rebuild the mesh for song time `nowMs` seen from `cam`; tanH and the
		/// viewport height give the size of a pixel (the way is drawn in pixels).</summary>
		public void Build(PlaySession s, int nowMs, CoreCamera cam, Matrix4x4 viewMatrix, float tanH, float viewHeightPx)
		{
			pos.Clear(); col.Clear(); uv.Clear(); tri.Clear();
			view = viewMatrix;
			worldPerPixel = 2f * tanH / Mathf.Max(1f, viewHeightPx);
			pixelScale = viewHeightPx / 1080f;
			perspective = cam.Persp >= 0.5f;
			orthoDist = Vector3.Distance(new Vector3(cam.EyeX, cam.EyeY, cam.EyeZ), new Vector3(cam.TargetX, cam.TargetY, cam.TargetZ));
			eye = new Vector3(cam.EyeX, cam.EyeY, cam.EyeZ);
			right = new Vector3(view.m00, view.m01, view.m02);
			up = new Vector3(view.m10, view.m11, view.m12);

			// the rail: behind the avatar dim, fading out at the far end
			strip.Clear();
			stripAlpha.Clear();
			int t0 = nowMs - BehindMs, t1 = nowMs + AheadMs;
			AddRailPoint(s, t0, nowMs, t1);
			int k = s.RailIndexAfter(t0);
			for (; k < s.Rail.Length && s.Rail[k].TimeMs < t1; k++) {
				RailPoint r = s.Rail[k];
				strip.Add(new Vector3(r.X, r.Y, r.Z));
				stripAlpha.Add(RailAlpha(r.TimeMs, nowMs, t1));
			}
			AddRailPoint(s, t1, nowMs, t1);
			AddStrip(RailGlowHalfPx, new Color32(90, 200, 255, 70), true);
			AddStrip(RailHalfPx, new Color32(215, 240, 255, 255), true);

			// the marks: tails first, then heads, nearest last (drawn on top)
			int first = s.NoteIndexAfter(nowMs - 1500), last = s.NoteIndexAfter(t1);
			int count = Math.Min(last - first, 4096);
			if (count > 0) {
				if (marks.Length < count) marks = new MarkState[Math.Max(count, marks.Length * 2)];
				count = Native.ugcc_play_marks(first, count, marks);
			}
			for (int i = 0; i < count; i++) {
				Note n = s.Notes[first + i];
				if (!Sustained(n.Type) || n.EndMs <= n.TimeMs || n.EndMs < nowMs) continue;
				if (marks[i].Judged && marks[i].Held == 0 && marks[i].Open == 0) continue;
				int a = Math.Max(n.TimeMs, nowMs), b = Math.Min(n.EndMs, t1);
				if (b <= a) continue;
				strip.Clear();
				stripAlpha.Clear();
				AddRailPoint(s, a, nowMs, t1);
				for (int r = s.RailIndexAfter(a); r < s.Rail.Length && s.Rail[r].TimeMs < b; r++) {
					strip.Add(new Vector3(s.Rail[r].X, s.Rail[r].Y, s.Rail[r].Z));
					stripAlpha.Add(160);
				}
				AddRailPoint(s, b, nowMs, t1);
				Color32 c = TypeColor(n.Type);
				c.a = 150;
				AddStrip(TailHalfWidth, c, false);
			}
			for (int i = count - 1; i >= 0; i--) {
				Note n = s.Notes[first + i];
				MarkState m = marks[i];
				if (n.IsAdlib) continue;                                   // AD-LIB marks are hidden
				bool holding = Sustained(n.Type) && m.Held != 0 && nowMs < n.EndMs;
				if (m.Judged && !holding) continue;
				if (n.TimeMs > t1) continue;
				Vector3 p = holding ? s.RailAt(nowMs) : new Vector3(n.X, n.Y, n.Z);
				Color32 c = TypeColor(n.Type);
				float rad = n.Type == NoteType.Critical ? MarkRadius * 1.3f : MarkRadius;
				int dt = n.TimeMs - nowMs;
				if (dt > 0 && dt < RingLeadMs) {
					float f = dt / (float)RingLeadMs;
					Color32 rc = new Color32(255, 255, 255, (byte)(150 * Mathf.Clamp01(3f * (1f - f))));
					AddQuad(p, rad * (1.05f + 1.3f * f), rc, 4f);
				}
				AddQuad(p, rad * 1.35f, new Color32(c.r, c.g, c.b, 55), 3f);
				AddQuad(p, rad, c, 1f);
				if (Directional(n.Type)) {
					float th = float.IsNaN(n.ThetaDeg) ? n.DirDeg : n.ThetaDeg;
					AddArrow(p, rad * 0.8f, th, new Color32(255, 255, 255, 255));
					if (n.Dual >= 0 && n.Dual < s.Duals.Length) {
						Note d = s.Duals[n.Dual];
						float th2 = float.IsNaN(d.ThetaDeg) ? d.DirDeg : d.ThetaDeg;
						AddArrow(p, rad * 0.8f, th2, new Color32(255, 240, 200, 255));
					}
				} else {
					AddQuad(p, rad * 0.45f, new Color32(255, 255, 255, 230), 1f);
				}
			}

			// hit bursts
			for (int i = 0; i < s.Popups.Count; i++) {
				PlaySession.Popup pp = s.Popups[i];
				float age = (float)(s.NowSeconds - pp.Born);
				if (age < 0f || age > 0.18f || pp.Result == Judgement.Miss) continue;
				float f = age / 0.18f;
				Color32 c = pp.Result == Judgement.Great ? new Color32(255, 240, 120, 255) : new Color32(140, 220, 255, 255);
				c.a = (byte)(255 * (1f - f));
				AddQuad(pp.World, MarkRadius * (1.1f + 1.4f * f), c, 2f);
			}

			// the avatar
			Vector3 av = s.RailAt(nowMs);
			AddQuad(av, AvatarRadius * 2.6f, new Color32(150, 220, 255, 80), 3f);
			AddQuad(av, AvatarRadius, new Color32(255, 255, 255, 255), 1f);

			mesh.Clear();
			mesh.SetVertices(pos);
			mesh.SetColors(col);
			mesh.SetUVs(0, uv);
			mesh.SetTriangles(tri, 0, false);
			mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 1.0e6f);
		}

		static byte RailAlpha(int t, int now, int t1)
		{
			if (t < now) return 90;
			float fade = Mathf.Clamp01((t1 - t) / (0.35f * AheadMs));
			return (byte)(255 * fade);
		}

		void AddRailPoint(PlaySession s, int t, int now, int t1)
		{
			strip.Add(s.RailAt(t));
			stripAlpha.Add(RailAlpha(t, now, t1));
		}

		/// <summary>A camera-facing ribbon through `strip`, `halfWidth` in world units or
		/// (inPixels) in pixels of a 1080-px-tall view.</summary>
		void AddStrip(float halfWidth, Color32 color, bool inPixels)
		{
			int n = strip.Count;
			if (n < 2) return;
			int baseIndex = pos.Count;
			for (int i = 0; i < n; i++) {
				Vector3 p = strip[i];
				Vector3 t = strip[Math.Min(i + 1, n - 1)] - strip[Math.Max(i - 1, 0)];
				Vector3 side = Vector3.Cross(t, eye - p);
				float len = side.magnitude;
				float hw = halfWidth;
				if (inPixels) {
					float depth = perspective ? Mathf.Max(1f, -view.MultiplyPoint3x4(p).z) : orthoDist;
					hw = halfWidth * pixelScale * depth * worldPerPixel;
				}
				side = len > 1e-6f ? side * (hw / len) : right * hw;
				Color32 c = color;
				c.a = (byte)(color.a * stripAlpha[i] / 255);
				pos.Add(p - side); col.Add(c); uv.Add(new Vector4(0f, -1f, 0f, 0f));
				pos.Add(p + side); col.Add(c); uv.Add(new Vector4(0f, 1f, 0f, 0f));
				if (i > 0) {
					int a = baseIndex + 2 * (i - 1);
					tri.Add(a); tri.Add(a + 1); tri.Add(a + 2);
					tri.Add(a + 1); tri.Add(a + 3); tri.Add(a + 2);
				}
			}
		}

		/// <summary>A billboard quad of half-size `r`; `shape` goes to the shader (0 solid, 1 disc, 2 ring, 3 glow).</summary>
		void AddQuad(Vector3 c, float r, Color32 color, float shape)
		{
			int b = pos.Count;
			Vector3 rx = right * r, ry = up * r;
			pos.Add(c - rx - ry); pos.Add(c + rx - ry); pos.Add(c + rx + ry); pos.Add(c - rx + ry);
			for (int i = 0; i < 4; i++) col.Add(color);
			uv.Add(new Vector4(-1f, -1f, shape, 0f)); uv.Add(new Vector4(1f, -1f, shape, 0f));
			uv.Add(new Vector4(1f, 1f, shape, 0f)); uv.Add(new Vector4(-1f, 1f, shape, 0f));
			tri.Add(b); tri.Add(b + 1); tri.Add(b + 2);
			tri.Add(b); tri.Add(b + 2); tri.Add(b + 3);
		}

		/// <summary>An arrow head pointing at screen angle `deg` (0 = up, clockwise).</summary>
		void AddArrow(Vector3 c, float r, float deg, Color32 color)
		{
			float a = deg * Mathf.Deg2Rad;
			Vector3 d = right * Mathf.Sin(a) + up * Mathf.Cos(a);
			Vector3 s = right * Mathf.Cos(a) - up * Mathf.Sin(a);
			int b = pos.Count;
			pos.Add(c + d * r);
			pos.Add(c - d * (r * 0.45f) + s * (r * 0.8f));
			pos.Add(c - d * (r * 0.1f));
			pos.Add(c - d * (r * 0.45f) - s * (r * 0.8f));
			for (int i = 0; i < 4; i++) { col.Add(color); uv.Add(Vector4.zero); }
			tri.Add(b); tri.Add(b + 1); tri.Add(b + 2);
			tri.Add(b); tri.Add(b + 2); tri.Add(b + 3);
		}

		public void Dispose()
		{
			UnityEngine.Object.Destroy(go);
			UnityEngine.Object.Destroy(mesh);
			UnityEngine.Object.Destroy(material);
		}
	}
}
