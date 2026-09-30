// PlayfieldRenderer.cs -- the play field, rebuilt every frame at the frame's
// exact song time (nothing advances per frame): the rail (cyan ahead, white
// behind the rider), the sustained marks' bands, the marks in NoteArt's art
// with their approach rings, slide chevrons and scratch rings, the rider, and
// the hit effects.  One dynamic mesh in world space (the engine's coordinates,
// unchanged) with two submeshes: premultiplied-alpha sprites, then additive
// light.  Sizes follow the 3DS port's measurements (wwp3ds render.c): a mark
// is ~1.6 world units across, a hold band ~0.35 wide, the way a thin line of
// constant width on screen.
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
		const float RailHalfPx = 1.6f, RailGlowHalfPx = 5f;      // pixels at a 1080-px-tall view
		const float BandHalf = 0.17f, DualBandHalf = 0.225f, DualBandOff = 0.525f;
		const float MarkR = 0.8f, BigMarkR = 1.1f, AvatarR = 0.62f;
		const int RingLeadMs = 800;

		// the games' mark colours (the tints of their white marks)
		public static readonly Color32 CHit = new Color32(255, 255, 255, 255);
		public static readonly Color32 CSlide = new Color32(255, 38, 242, 255);
		public static readonly Color32 CHold = new Color32(255, 255, 0, 255);
		public static readonly Color32 CScratch = new Color32(147, 255, 123, 255);
		public static readonly Color32 CBeat = new Color32(150, 255, 235, 255);
		public static readonly Color32 CCritical = new Color32(70, 160, 255, 255);
		public static readonly Color32 CSlideHold = new Color32(180, 80, 255, 255);
		public static readonly Color32 CDualHold = new Color32(255, 150, 32, 255);
		static readonly Color32 CRailAhead = new Color32(46, 216, 230, 255);
		static readonly Color32 CRailBehind = new Color32(225, 230, 235, 200);

		readonly GameObject go;
		readonly Mesh mesh;
		readonly Material matAlpha, matAdd;
		readonly List<Vector3> pos = new List<Vector3>(8192);
		readonly List<Color32> col = new List<Color32>(8192);
		readonly List<Vector2> uv = new List<Vector2>(8192);
		readonly List<int> triA = new List<int>(16384), triB = new List<int>(4096);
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
			Shader sh = Resources.Load<Shader>("UgccSprite");
			matAlpha = new Material(sh) { mainTexture = NoteArt.Atlas, renderQueue = 3000 };
			matAlpha.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.One);
			matAlpha.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
			matAdd = new Material(sh) { mainTexture = NoteArt.Atlas, renderQueue = 3001 };
			matAdd.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.One);
			matAdd.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.One);
			mr.sharedMaterials = new[] { matAlpha, matAdd };
			mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
			mr.receiveShadows = false;
			mr.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
			mr.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
		}

		public void SetVisible(bool v) { go.SetActive(v); }

		// ---- mark kinds ---------------------------------------------------------------------------

		public static Color32 TypeColor(int type)
		{
			switch (type) {
			case NoteType.Slide: return CSlide;
			case NoteType.Hold: return CHold;
			case NoteType.Scratch: return CScratch;
			case NoteType.Beat: return CBeat;
			case NoteType.Critical: return CCritical;
			case NoteType.SlideHold: return CSlideHold;
			case NoteType.DualHold: return CDualHold;
			default: return CHit;
			}
		}

		static Art TypeArt(int type)
		{
			switch (type) {
			case NoteType.Slide: return Art.Slide;
			case NoteType.Hold: return Art.Hold;
			case NoteType.Scratch: return Art.Scratch;
			case NoteType.Beat: return Art.Beat;
			case NoteType.Critical: return Art.Critical;
			case NoteType.SlideHold: return Art.SlideHold;
			case NoteType.DualHold: return Art.DualHold;
			case NoteType.Multi: return Art.Multi;
			default: return Art.Hit;
			}
		}

		static bool Sustained(int type)
		{
			return type == NoteType.Hold || type == NoteType.Scratch || type == NoteType.Beat ||
			       type == NoteType.SlideHold || type == NoteType.DualHold;
		}

		static bool Directional(int type) { return type == NoteType.Slide || type == NoteType.SlideHold; }

		static float MarkRadius(int type) { return type == NoteType.Critical || type == NoteType.DualHold ? BigMarkR : MarkR; }

		// ---- the frame ------------------------------------------------------------------------------

		/// <summary>Rebuild the mesh for song time `nowMs` seen from `cam`; tanH and the
		/// viewport height give the size of a pixel (the way is drawn in pixels).</summary>
		/// `env` (haveEnv): the stage's way window, colours and beat pulse; without one the way is
		/// drawn over a fixed window in cyan and white.
		public void Build(PlaySession s, int nowMs, CoreCamera cam, Matrix4x4 viewMatrix, float tanH, float viewHeightPx, bool haveEnv, StageEnv env)
		{
			pos.Clear(); col.Clear(); uv.Clear(); triA.Clear(); triB.Clear();
			view = viewMatrix;
			worldPerPixel = 2f * tanH / Mathf.Max(1f, viewHeightPx);
			pixelScale = viewHeightPx / 1080f;
			perspective = cam.Persp >= 0.5f;
			eye = new Vector3(cam.EyeX, cam.EyeY, cam.EyeZ);
			orthoDist = Vector3.Distance(eye, new Vector3(cam.TargetX, cam.TargetY, cam.TargetZ));
			right = new Vector3(view.m00, view.m01, view.m02);
			up = new Vector3(view.m10, view.m11, view.m12);

			int t0 = nowMs - BehindMs, t1 = nowMs + AheadMs;

			// the way: white behind the rider, cyan ahead
			if (haveEnv) {
				// the game's way (wwp3ds marks.md 1): its own window in beats, its two colours, and an
				// alpha that pulses on the beat, strongest at the rider and fading to the far ends
				Color32 behind = new Color32((byte)(env.BehindR * 255), (byte)(env.BehindG * 255), (byte)(env.BehindB * 255), (byte)(env.BehindA * 255));
				Color32 ahead = new Color32((byte)(env.AheadR * 255), (byte)(env.AheadG * 255), (byte)(env.AheadB * 255), (byte)(env.AheadA * 255));
				Way(s, env.WayBehindFrom, nowMs, behind, env.AlphaBehindFar, env.AlphaNow, false);
				Way(s, nowMs, env.WayAheadTo, ahead, env.AlphaNow, env.AlphaAheadFar, true);
				t1 = Math.Max(t1, env.WayAheadTo);
			} else {
				RailSegment(s, t0, nowMs, CRailBehind, false, t1);
				RailSegment(s, nowMs, t1, CRailAhead, true, t1);
			}

			// the marks in view (and a little behind: a held mark, a late one)
			int first = s.NoteIndexAfter(nowMs - 1500), last = s.NoteIndexAfter(nowMs + 16000);
			int count = Math.Min(last - first, 4096);
			if (count > 0) {
				if (marks.Length < count) marks = new MarkState[Math.Max(count, marks.Length * 2)];
				count = Native.ugcc_play_marks(first, count, marks);
			}

			// sustained bands first (under every mark)
			for (int i = 0; i < count; i++) {
				Note n = s.Notes[first + i];
				if (!Sustained(n.Type) || n.EndMs <= n.TimeMs || n.EndMs < nowMs) continue;
				MarkState m = marks[i];
				if (m.Judged && m.Held == 0 && m.Open == 0) continue;
				int a = Math.Max(n.TimeMs, nowMs), b = Math.Min(n.EndMs, t1);
				if (b <= a) continue;
				Color32 c = TypeColor(n.Type);
				byte alpha = (byte)(m.Held != 0 ? 235 : 190);
				if (n.Type == NoteType.DualHold) {
					Band(s, a, b, c, alpha, DualBandHalf, -DualBandOff);
					Band(s, a, b, c, alpha, DualBandHalf, DualBandOff);
				} else {
					Band(s, a, b, c, alpha, BandHalf, 0f);
				}
			}

			// the marks, far to near (nearest drawn last)
			float spin = nowMs * 0.36f;
			for (int i = count - 1; i >= 0; i--) {
				Note n = s.Notes[first + i];
				MarkState m = marks[i];
				if (n.IsAdlib) continue;                                   // AD-LIB marks are hidden
				bool holding = Sustained(n.Type) && m.Held != 0 && nowMs < n.EndMs;
				if (m.Judged && !holding) continue;
				if (nowMs < n.AppearMs) continue;                          // not on screen yet (its approach length)
				Vector3 p = holding ? s.RailAt(nowMs) : new Vector3(n.X, n.Y, n.Z);
				Color32 c = TypeColor(n.Type);
				float r = MarkRadius(n.Type);
				int dt = n.TimeMs - nowMs;
				// fade in at the far end of the window
				byte fade = (byte)(255 * Mathf.Clamp01((nowMs - n.AppearMs) / 150f));   // a short fade in as it appears

				if (Directional(n.Type)) {
					float th = float.IsNaN(n.ThetaDeg) ? n.DirDeg : n.ThetaDeg;
					Chevrons(p, r, th, nowMs, n.Type == NoteType.SlideHold ? CSlideHold : CSlide, fade);
					if (n.Dual >= 0 && n.Dual < s.Duals.Length) {
						Note d = s.Duals[n.Dual];
						Chevrons(p, r, float.IsNaN(d.ThetaDeg) ? d.DirDeg : d.ThetaDeg, nowMs, CSlide, fade);
					}
				}
				if (n.Type == NoteType.Scratch) Quad(p, r * 1.75f, Art.ChevronRing, Tint(CScratch, (byte)(fade * 0.85f)), spin, false);
				if (dt > 0 && dt < RingLeadMs) {
					float f = dt / (float)RingLeadMs;
					Quad(p, r * (1.05f + 1.4f * f), Art.RingThin, new Color32(255, 255, 255, (byte)(150 * Mathf.Clamp01(3f * (1f - f)) * fade / 255f)), 0f, false);
				}
				Quad(p, r * 1.5f, Art.Glow, Tint(c, (byte)(70 * fade / 255)), 0f, true);
				Quad(p, r, TypeArt(n.Type), Tint(c, fade), n.Type == NoteType.Beat ? spin * 0.25f : 0f, false);
			}

			// hit effects: a burst of rings and a flash where a mark was taken
			for (int i = 0; i < s.Popups.Count; i++) {
				PlaySession.Popup pp = s.Popups[i];
				float age = (float)(s.NowSeconds - pp.Born);
				if (age < 0f || age > 0.35f || pp.Result == Judgement.Miss) continue;
				float f = age / 0.35f;
				bool crit = pp.Type == NoteType.Critical || pp.Type == NoteType.DualHold;
				Color32 burst = pp.Adlib ? new Color32(255, 110, 60, 255)
				              : pp.Result == Judgement.Great ? (crit ? new Color32(90, 230, 255, 255) : new Color32(255, 190, 70, 255))
				              : pp.Result == Judgement.Cool ? new Color32(255, 90, 230, 255) : new Color32(80, 200, 255, 255);
				float rr = (crit ? BigMarkR : MarkR) * (1.1f + 1.9f * Mathf.Sqrt(f));
				Quad(pp.World, rr, Art.Burst, Tint(burst, (byte)(255 * (1f - f))), 0f, true);
				if (age < 0.18f) {
					float g = age / 0.18f;
					Quad(pp.World, MarkR * (1.8f + 0.8f * g), Art.Flash, Tint(new Color32(255, 250, 150, 255), (byte)(255 * (1f - g))), 45f * g, true);
				}
			}

			// the rider
			Vector3 av = s.RailAt(nowMs);
			Quad(av, AvatarR * 3.0f, Art.Glow, new Color32(120, 220, 255, 150), 0f, true);
			Quad(av, AvatarR, Art.Avatar, new Color32(255, 255, 255, 255), 0f, false);

			mesh.Clear();
			mesh.subMeshCount = 2;
			mesh.SetVertices(pos);
			mesh.SetColors(col);
			mesh.SetUVs(0, uv);
			mesh.SetTriangles(triA, 0, false);
			mesh.SetTriangles(triB, 1, false);
			mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 1.0e6f);
		}

		static Color32 Tint(Color32 c, byte a) { c.a = a; return c; }

		// ---- the way and the bands ------------------------------------------------------------------

		/// <summary>A strip of the way from a to b, its alpha going from alphaA to alphaB by time.</summary>
		void Way(PlaySession s, int a, int b, Color32 c, float alphaA, float alphaB, bool glow)
		{
			if (b <= a) return;
			strip.Clear();
			stripAlpha.Clear();
			strip.Add(s.RailAt(a));
			stripAlpha.Add((byte)(255 * Mathf.Clamp01(alphaA)));
			for (int k = s.RailIndexAfter(a); k < s.Rail.Length && s.Rail[k].TimeMs < b; k++) {
				RailPoint r = s.Rail[k];
				strip.Add(new Vector3(r.X, r.Y, r.Z));
				stripAlpha.Add((byte)(255 * Mathf.Clamp01(Mathf.Lerp(alphaA, alphaB, (r.TimeMs - a) / (float)(b - a)))));
			}
			strip.Add(s.RailAt(b));
			stripAlpha.Add((byte)(255 * Mathf.Clamp01(alphaB)));
			if (glow) AddStrip(RailGlowHalfPx, new Color32(c.r, c.g, c.b, 60), true, 0f, true);
			AddStrip(RailHalfPx, c, true, 0f, false);
		}

		void RailSegment(PlaySession s, int a, int b, Color32 c, bool ahead, int t1)
		{
			if (b <= a) return;
			strip.Clear();
			stripAlpha.Clear();
			strip.Add(s.RailAt(a));
			stripAlpha.Add(ahead ? (byte)255 : (byte)120);
			for (int k = s.RailIndexAfter(a); k < s.Rail.Length && s.Rail[k].TimeMs < b; k++) {
				RailPoint r = s.Rail[k];
				strip.Add(new Vector3(r.X, r.Y, r.Z));
				stripAlpha.Add(ahead ? (byte)(255 * Mathf.Clamp01((t1 - r.TimeMs) / (0.35f * AheadMs))) : (byte)(120 + 135 * (r.TimeMs - a) / Math.Max(1, b - a)));
			}
			strip.Add(s.RailAt(b));
			stripAlpha.Add(ahead ? (byte)0 : (byte)255);
			if (ahead) AddStrip(RailGlowHalfPx, new Color32(c.r, c.g, c.b, 60), true, 0f, true);
			AddStrip(RailHalfPx, c, true, 0f, false);
		}

		void Band(PlaySession s, int a, int b, Color32 c, byte alpha, float half, float offset)
		{
			strip.Clear();
			stripAlpha.Clear();
			strip.Add(s.RailAt(a));
			stripAlpha.Add(alpha);
			for (int r = s.RailIndexAfter(a); r < s.Rail.Length && s.Rail[r].TimeMs < b; r++) {
				strip.Add(new Vector3(s.Rail[r].X, s.Rail[r].Y, s.Rail[r].Z));
				stripAlpha.Add(alpha);
			}
			strip.Add(s.RailAt(b));
			stripAlpha.Add(alpha);
			AddStrip(half, c, false, offset, false);
		}

		/// <summary>A camera-facing ribbon through `strip`: `half` in world units, or (inPixels)
		/// in pixels of a 1080-px-tall view; `offset` shifts it sideways (world units).</summary>
		void AddStrip(float half, Color32 color, bool inPixels, float offset, bool additive)
		{
			int n = strip.Count;
			if (n < 2) return;
			Rect line = NoteArt.Uv(Art.Line);
			float u = line.center.x;
			int baseIndex = pos.Count;
			List<int> tri = additive ? triB : triA;
			for (int i = 0; i < n; i++) {
				Vector3 p = strip[i];
				Vector3 t = strip[Math.Min(i + 1, n - 1)] - strip[Math.Max(i - 1, 0)];
				Vector3 side = Vector3.Cross(t, eye - p);
				float len = side.magnitude;
				Vector3 dir = len > 1e-6f ? side / len : right;
				float hw = half;
				if (inPixels) {
					float depth = perspective ? Mathf.Max(1f, -view.MultiplyPoint3x4(p).z) : orthoDist;
					hw = half * pixelScale * depth * worldPerPixel;
				}
				Vector3 c = p + dir * offset;
				Color32 k = color;
				k.a = (byte)(color.a * stripAlpha[i] / 255);
				pos.Add(c - dir * hw); col.Add(k); uv.Add(new Vector2(u, line.yMin));
				pos.Add(c + dir * hw); col.Add(k); uv.Add(new Vector2(u, line.yMax));
				if (i > 0) {
					int a = baseIndex + 2 * (i - 1);
					tri.Add(a); tri.Add(a + 1); tri.Add(a + 2);
					tri.Add(a + 1); tri.Add(a + 3); tri.Add(a + 2);
				}
			}
		}

		// ---- sprites --------------------------------------------------------------------------------

		/// <summary>A camera-facing sprite of half-size r, turned `deg` (clockwise on screen).</summary>
		void Quad(Vector3 c, float r, Art art, Color32 color, float deg, bool additive)
		{
			float a = deg * Mathf.Deg2Rad, ca = Mathf.Cos(a), sa = Mathf.Sin(a);
			Vector3 rx = (right * ca - up * sa) * r, ry = (up * ca + right * sa) * r;
			QuadAxes(c, rx, ry, art, color, additive);
		}

		void QuadAxes(Vector3 c, Vector3 rx, Vector3 ry, Art art, Color32 color, bool additive)
		{
			Rect t = NoteArt.Uv(art);
			int b = pos.Count;
			pos.Add(c - rx - ry); pos.Add(c + rx - ry); pos.Add(c + rx + ry); pos.Add(c - rx + ry);
			for (int i = 0; i < 4; i++) col.Add(color);
			uv.Add(new Vector2(t.xMin, t.yMin)); uv.Add(new Vector2(t.xMax, t.yMin));
			uv.Add(new Vector2(t.xMax, t.yMax)); uv.Add(new Vector2(t.xMin, t.yMax));
			List<int> tri = additive ? triB : triA;
			tri.Add(b); tri.Add(b + 1); tri.Add(b + 2);
			tri.Add(b); tri.Add(b + 2); tri.Add(b + 3);
		}

		/// <summary>A slide's arrow: a trail of chevrons from the mark toward screen angle
		/// `deg` (0 = up, clockwise), scrolling outward.</summary>
		void Chevrons(Vector3 c, float r, float deg, int nowMs, Color32 color, byte fade)
		{
			float a = deg * Mathf.Deg2Rad;
			Vector3 d = right * Mathf.Sin(a) + up * Mathf.Cos(a);
			Vector3 side = right * Mathf.Cos(a) - up * Mathf.Sin(a);
			const int N = 7;
			float step = r * 0.62f, size = r * 0.34f, phase = (nowMs % 420) / 420f;
			for (int k = 0; k < N; k++) {
				float along = r * 1.05f + (k + phase) * step;
				float f = (k + phase) / N;
				byte alpha = (byte)(fade * Mathf.Clamp01(1f - f * f) * Mathf.Clamp01((k + phase) * 1.5f));
				// the Chevron sprite points +x: its x axis along d, its y axis across
				QuadAxes(c + d * along, d * size, side * size * 1.25f, Art.Chevron, Tint(Lighten(color), alpha), false);
			}
		}

		static Color32 Lighten(Color32 c) { return new Color32((byte)((c.r + 255) / 2), (byte)((c.g + 160) / 2), (byte)((c.b + 255) / 2), c.a); }

		public void Dispose()
		{
			UnityEngine.Object.Destroy(go);
			UnityEngine.Object.Destroy(mesh);
			UnityEngine.Object.Destroy(matAlpha);
			UnityEngine.Object.Destroy(matAdd);
		}
	}
}
