// PlayfieldRenderer.cs -- the play field, rebuilt every frame at the frame's
// exact song time (nothing advances per frame): the rail (cyan ahead, white
// behind the rider), the sustained marks' bands, the marks in NoteArt's art
// with their approach rings, slide chevrons and scratch rings, a hit SLIDE's
// head flying off, and the rider; the hit effects (HitEffects) are drawn
// with it when a play has them.  One dynamic mesh in world space (the
// engine's coordinates, unchanged) with two submeshes: premultiplied-alpha
// sprites, then additive light.  Sizes are the arcade's, measured on its
// recording at the games' 0.025 units a texel (docs/hit-effects.md 5): a HIT
// or SLIDE ~0.6 units across, a CRITICAL ~0.82, the approach ring 0.61 in
// radius, a hold band ~0.3 wide; the way a thin line of constant width on
// screen.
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
		// a HOLD's band (0.25 + 0.1 q) wide, a DUAL HOLD's two 0.3 wide at +-0.35 (the games at S = 1, note-looks.md)
		const float BandHalf = 0.15f, DualBandHalf = 0.15f, DualBandOff = 0.35f;
		// the rider: the arcade's is ~0.3 across (15 px at 52 px a unit); its glow
		static float AvatarR { get { return 0.19f * Theme.NoteScale; } }
		static float OutlineScale { get { return Theme.OutlineSize; } }      // a mark's dark rim: its silhouette this much larger, under it
		const float EdgeHalf = 0.018f, RimHalf = 0.03f;        // a band's bright edge lines and dark outer lines (half-widths, world)
		static Color32 COutline { get { return Theme.OutlineColor; } }
		const float RingThinAt = 0.92f;                   // where NoteArt's RingThin ring sits in its sprite

		// the games' mark colours (the tints of their white marks)
		// (the skin's: Theme [Notes])
		public static Color32 CHit { get { return Theme.Hit; } }
		public static Color32 CSlide { get { return Theme.Slide; } }
		public static Color32 CHold { get { return Theme.Hold; } }
		public static Color32 CScratch { get { return Theme.Scratch; } }
		public static Color32 CBeat { get { return Theme.Beat; } }
		public static Color32 CCritical { get { return Theme.Critical; } }
		public static Color32 CSlideHold { get { return Theme.SlideHold; } }
		public static Color32 CDualHold { get { return Theme.DualHold; } }
		static Color32 CRailAhead { get { return Theme.RailAhead; } }
		static Color32 CRailBehind { get { return Theme.RailBehind; } }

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

		/// <summary>The play's hit effects (null: none), built with the field every frame.</summary>
		public HitEffects Effects;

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

		/// <summary>A mark's sprite half-size: the arcade's visible size (a 32-texel head -- HIT, SLIDE, HOLD,
		/// SCRATCH, BEAT, SLIDE HOLD -- is ~0.62 units across on the recording: a SLIDE's diamond 32 px at 52 px
		/// a unit; a 64-texel one -- CRITICAL, DUAL HOLD -- ~0.82: 44 px) over the 0.95 of its sprite UGCC's
		/// shapes reach, times the skin's NoteScale (1 = the arcade's).</summary>
		static float MarkRadius(int type)
		{
			float visible = type == NoteType.Critical || type == NoteType.DualHold ? 0.82f : 0.62f;
			return 0.5f * visible / 0.95f * Theme.NoteScale;              // (every shape reaches 0.95 of its sprite)
		}

		/// <summary>The approach ring's radius (the games, S = 1): 0.5 f + 0.11 units, f = min(1, (end - now) /
		/// 2 (end - start)) over the mark's judgement window -- 0.61 until about 0.36 s before the mark, then
		/// shrinking to ~0.24 at it (0x754f0..0x755a0, marks.md 3).</summary>
		static float RingRadius(Note n, int nowMs)
		{
			int start = n.TimeMs - 120, end = n.TimeMs + (n.Type == NoteType.Slide ? 154 : 120);
			float f = Mathf.Min(1f, (end - nowMs) / (2f * (end - start)));
			return (0.5f * f + 0.11f) * Theme.NoteScale;
		}

		/// <summary>The mark's colour: the chart's own where the chart recoloured it (some HITs cyan, some
		/// SLIDEs blue), else the skin's colour of its kind.</summary>
		static Color32 MarkColor(Note n)
		{
			uint rgb = n.Rgba >> 8;
			if (rgb != 0 && rgb != GameDefault(n.Type)) return new Color32((byte)(n.Rgba >> 24), (byte)(n.Rgba >> 16), (byte)(n.Rgba >> 8), 255);
			return TypeColor(n.Type);
		}

		/// <summary>The games' usual colour of a kind (0xRRGGBB), which the skin's colours stand for.</summary>
		static uint GameDefault(int type)
		{
			switch (type) {
			case NoteType.Slide: return 0xff26f2;
			case NoteType.Hold: return 0xffff00;
			case NoteType.Scratch: return 0x93ff7b;
			case NoteType.Beat: return 0x96ffeb;
			case NoteType.Critical: return 0x46a0ff;
			case NoteType.SlideHold: return 0xb450ff;
			case NoteType.DualHold: return 0xff9620;
			default: return 0xffffff;
			}
		}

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
			PlayItems.Mods md = s.Mods;

			// the way: white behind the rider, cyan ahead (none under NO WAY / NOTHING)
			if (md.NoWay) {
			} else if (haveEnv) {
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
				// the items: SUDDEN shows the band to 0.5 s ahead, HIDDEN from 0.2 s ahead, STEALTH none (0x74490..)
				if (md.HideAll) continue;
				if (md.Sudden) b = Math.Min(b, nowMs + 500);
				else if (md.Hidden) a = Math.Max(a, nowMs + 200);
				if (b <= a) continue;
				Color32 c = TypeColor(n.Type);
				byte alpha = (byte)(m.Held != 0 ? 235 : 190);
				if (n.Type == NoteType.DualHold) {
					OutlinedBand(s, a, b, c, alpha, DualBandHalf, -DualBandOff);
					OutlinedBand(s, a, b, c, alpha, DualBandHalf, DualBandOff);
				} else {
					OutlinedBand(s, a, b, c, alpha, BandHalf, 0f);
				}
			}

			// the marks, far to near (nearest drawn last)
			float spin = nowMs * 0.36f;
			for (int i = count - 1; i >= 0; i--) {
				Note n = s.Notes[first + i];
				MarkState m = marks[i];
				if (n.IsAdlib) {                                           // AD-LIB marks are hidden
					// VISIBLE: an AD-LIB shows the approach ring, whatever else hides the marks (0x75490..0x75604)
					if (md.Visible && !m.Judged && nowMs < n.TimeMs && nowMs >= n.AppearMs)
						Quad(new Vector3(n.X, n.Y, n.Z), RingRadius(n, nowMs) / RingThinAt, Art.RingThin, Theme.ApproachRing, 0f, false);
					continue;
				}
				// the items: SUDDEN shows a mark from 0.5 s before it, HIDDEN hides it from 0.2 s before, STEALTH always (0x770c4..)
				bool shown = !(md.HideAll || (md.Sudden && nowMs + 500 < n.TimeMs) || (md.Hidden && nowMs + 200 > n.TimeMs));
				bool holding = Sustained(n.Type) && m.Held != 0 && nowMs < n.EndMs;
				if (m.Judged && !holding) {
					if (shown && m.Result != Judgement.Miss && Directional(n.Type)) HeadShot(s, first + i, n, m, nowMs);
					continue;
				}
				if (!shown) continue;
				if (nowMs < n.AppearMs) continue;                          // not on screen yet (its approach length)
				Vector3 p = holding ? s.RailAt(nowMs) : new Vector3(n.X, n.Y, n.Z);
				Color32 c = MarkColor(n);
				float r = MarkRadius(n.Type);
				int dt = n.TimeMs - nowMs;
				// fade in at the far end of the window
				byte fade = (byte)(255 * Mathf.Clamp01((nowMs - n.AppearMs) / 150f));   // a short fade in as it appears

				if (Directional(n.Type)) {
					float th = float.IsNaN(n.ThetaDeg) ? n.DirDeg : n.ThetaDeg;
					Chevrons(p, th, nowMs, c, fade);
					if (n.Dual >= 0 && n.Dual < s.Duals.Length) {
						Note d = s.Duals[n.Dual];
						Chevrons(p, float.IsNaN(d.ThetaDeg) ? d.DirDeg : d.ThetaDeg, nowMs, MarkColor(d), fade);
					}
				}
				if (n.Type == NoteType.Scratch) Quad(p, r * 1.75f, Art.ChevronRing, Tint(CScratch, (byte)(fade * 0.85f)), spin, false);
				// the approach ring: on every mark from when it appears, until its time (the games: white, half alpha)
				if (dt > 0) Quad(p, RingRadius(n, nowMs) / RingThinAt, Art.RingThin, Tint(Theme.ApproachRing, (byte)(((Color32)Theme.ApproachRing).a * fade / 255)), 0f, false);
				Quad(p, r * 1.5f, Art.Glow, Tint(c, (byte)(70 * fade / 255)), 0f, true);
				if (Theme.Outline) Quad(p, r * OutlineScale, TypeArt(n.Type), Tint(COutline, (byte)(COutline.a * fade / 255)), n.Type == NoteType.Beat ? spin * 0.25f : 0f, false);   // the rim
				Quad(p, r, TypeArt(n.Type), Tint(c, fade), n.Type == NoteType.Beat ? spin * 0.25f : 0f, false);
			}

			// the hit effects: the chart's own, under the marks (their own mesh)
			if (Effects != null) Effects.Build(s, nowMs, right, up);

			// the rider
			Vector3 av = s.RailAt(nowMs);
			// its glow pulses with the beat: largest on it, half the size before the next (the games' clip 28)
			float q = 1f - Mathf.Repeat(s.Chart.BeatAt(nowMs), 1f);
			Quad(av, AvatarR * 2.4f * (0.5f + 0.5f * q) * 1.4f, Art.Glow, Theme.RiderGlow, 0f, true);
			Quad(av, AvatarR, Art.Avatar, Theme.Rider, 0f, false);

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

		/// <summary>A hit SLIDE's (SLIDE HOLD's, at its end) head flying 128 texels along its arrow over
		/// the 50 ms after its judgement; its effect then plays where it stopped (HitEffects).</summary>
		void HeadShot(PlaySession s, int index, Note n, MarkState m, int nowMs)
		{
			int h = Effects != null ? Effects.JudgedAt(index) : int.MinValue;
			if (h == int.MinValue) h = m.TimeMs - s.JudgeOffsetMs;
			float p = (nowMs - h) / 50f;
			if (p < 0f || p >= 1f || n.IsAdlib) return;
			Vector3 at = n.Type == NoteType.SlideHold ? s.RailAt(n.EndMs) : new Vector3(n.X, n.Y, n.Z);
			float th = (float.IsNaN(n.ThetaDeg) ? n.DirDeg : n.ThetaDeg) * Mathf.Deg2Rad;
			at += (right * Mathf.Sin(th) + up * Mathf.Cos(th)) * (128f * HitEffects.TexelWorld * p);
			float r = MarkRadius(n.Type);
			Color32 c = MarkColor(n);
			if (Theme.Outline) Quad(at, r * OutlineScale, TypeArt(n.Type), COutline, 0f, false);
			Quad(at, r, TypeArt(n.Type), c, 0f, false);
		}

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

		/// <summary>A sustained mark's band with its outline: a thin dark line outside each edge and a thin
		/// bright one on it (UGCC's own addition, for telling a band from the stage), then the band.</summary>
		void OutlinedBand(PlaySession s, int a, int b, Color32 c, byte alpha, float half, float offset)
		{
			if (!Theme.BandEdges) { Band(s, a, b, c, alpha, half, offset); return; }
			Color32 edge = new Color32((byte)((c.r + 255 * 2) / 3), (byte)((c.g + 255 * 2) / 3), (byte)((c.b + 255 * 2) / 3), 255);
			for (int side = -1; side <= 1; side += 2) {
				Band(s, a, b, COutline, COutline.a, RimHalf, offset + side * (half + EdgeHalf * 2f + RimHalf));
				Band(s, a, b, edge, alpha, EdgeHalf, offset + side * (half + EdgeHalf));
			}
			Band(s, a, b, c, alpha, half, offset);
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

		/// <summary>A slide's arrow toward screen angle `deg` (0 = up, clockwise), the arcade's: the games'
		/// 128 x 32-texel strip (3.2 x 0.8 units) from the head -- nine chevrons ~0.28 apart, each ~0.2 x 0.3,
		/// dim by the head and brighter outward, scrolling out, and a large arrowhead at the far end (the
		/// recording, 5.5 s).</summary>
		void Chevrons(Vector3 c, float deg, int nowMs, Color32 color, byte fade)
		{
			float a = deg * Mathf.Deg2Rad;
			Vector3 d = right * Mathf.Sin(a) + up * Mathf.Cos(a);
			Vector3 side = right * Mathf.Cos(a) - up * Mathf.Sin(a);
			const int N = 9;
			float k0 = Theme.NoteScale, step = 0.28f * k0, size = 0.17f * k0, phase = (nowMs % 420) / 420f;
			Color32 lit = Lighten(color);
			for (int k = 0; k < N; k++) {
				float along = 0.42f * k0 + (k + phase) * step;
				float f = (k + phase) / N;
				byte alpha = (byte)(fade * (0.5f + 0.5f * Mathf.Clamp01(f * 2.2f)) * Mathf.Clamp01((k + phase) * 1.5f) * Mathf.Clamp01((1f - f) / 0.12f));
				Chevron(c + d * along, d * size, side * size * 0.95f, lit, alpha);
			}
			Chevron(c + d * (3.0f * k0), d * size * 1.15f, side * size * 2.3f, lit, fade);   // the arrowhead
		}

		/// <summary>One chevron (the sprite points +x: its x axis along d, its y axis across), over its rim.</summary>
		void Chevron(Vector3 at, Vector3 ax, Vector3 ay, Color32 color, byte alpha)
		{
			if (Theme.Outline) QuadAxes(at, ax * 1.25f, ay * 1.21f, Art.Chevron, Tint(COutline, (byte)(COutline.a * alpha / 255)), false);   // the rim
			QuadAxes(at, ax, ay, Art.Chevron, Tint(color, alpha), false);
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
