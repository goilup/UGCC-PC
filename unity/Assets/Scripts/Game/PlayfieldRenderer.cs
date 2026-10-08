// PlayfieldRenderer.cs -- the play field, rebuilt every frame at the frame's
// exact song time (nothing advances per frame): the rail (cyan ahead, white
// behind the rider), the runs as the games draw them (a HOLD's band, a
// SLIDE HOLD's panel, a SCRATCH's double helix, a BEAT's train of marks, each
// run's end), the marks
// in NoteArt's art with their approach rings and slide chevrons, a hit SLIDE's
// head flying off, and the rider; the hit effects (HitEffects) are drawn
// with it when a play has them.  One dynamic mesh in world space (the
// engine's coordinates, unchanged) with three submeshes: the arcade's lines
// (the way and the guide lines, added, under everything else), premultiplied-
// alpha sprites, then additive light.  Sizes are the arcade's, measured on its
// recording at the games' 0.025 units a texel (docs/hit-effects.md 5): a HIT
// or SLIDE ~0.6 units across, a CRITICAL ~0.82, the approach ring 0.61 in
// radius, a hold band ~0.3 wide; the way and the guide lines one pixel of the
// arcade's 720 x 1280 frame, smoothed (its antialiased D3D lines).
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
		const byte GuideAlpha = 0xb0;                     // a guide line's alpha (0x64c3c9)
		// a HOLD's band (0.25 + 0.1 q) wide, a DUAL HOLD's two 0.3 wide at +-0.35 (the games at S = 1, note-looks.md)
		const float BandHalf = 0.15f, DualBandHalf = 0.15f, DualBandOff = 0.35f;
		// the rider: the arcade's is ~0.3 across (15 px at 52 px a unit); its glow
		static float AvatarR { get { return 0.19f * Theme.NoteScale; } }
		static float OutlineScale { get { return Theme.OutlineSize; } }      // a mark's dark rim: its silhouette this much larger, under it
		const float EdgeHalf = 0.018f, RimHalf = 0.03f;        // a band's bright edge lines and dark outer lines (half-widths, world)
		static Color32 COutline { get { return Theme.OutlineColor; } }
		const float RingThinAt = 0.92f;                   // where NoteArt's RingThin ring sits in its sprite
		// the runs (the games, note-looks.md 5..8; the arcade's recording): a BEAT's marks every 0.55 units of
		// rail, a SCRATCH's two strands 0.2 off the rail turning 45 degrees every 0.15 units (a turn per 1.2),
		// 0.075 wide; a HOLD's / SCRATCH's end a disc ~0.34 across (NoteArt's End reaches 0.92 of its sprite)
		const float BeatStep = 0.55f, HelixStep = 0.15f, HelixR = 0.2f, StrandHalf = 0.0375f, EndR = 0.17f / 0.92f;
		const float SheetWidth = 2.75f;                   // a SLIDE HOLD's panel: 2.75 units from the rail, the arrow's way
		// a BEAT mark's size by its frame: the games' four (outlined, solid, smaller, outlined) as a ripple
		static readonly float[] BeatPulse = { 1f, 0.92f, 0.8f, 0.92f };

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
		readonly Material matLine, matAlpha, matAdd;
		readonly List<Vector3> pos = new List<Vector3>(8192);
		readonly List<Color32> col = new List<Color32>(8192);
		readonly List<Vector2> uv = new List<Vector2>(8192);
		readonly List<int> triL = new List<int>(8192), triA = new List<int>(16384), triB = new List<int>(4096);
		readonly List<Vector3> strip = new List<Vector3>(512);
		readonly List<byte> stripAlpha = new List<byte>(512);
		MarkState[] marks = new MarkState[512];

		// a BEAT's or SCRATCH's run: the rail sampled by its length from the mark's time to its end (the games
		// sample at chart load), and a SCRATCH's two strands; per play, made when the mark first shows
		sealed class Run { public Vector3[] P, A, B; public int[] T; }
		readonly Dictionary<int, Run> runs = new Dictionary<int, Run>();
		PlaySession runsOf;

		/// <summary>The play's hit effects (null: none), built with the field every frame.</summary>
		public HitEffects Effects;
		/// <summary>The FEVER / TRANCE shell (null: none), built with the field every frame.</summary>
		public FeverEffect Fever;

		Vector3 eye, right, up;
		Matrix4x4 view;
		float worldPerPixel, pixelScale, orthoDist, framePx;
		bool perspective;
		float fogDensity;                                  // the way's fog (the stage's): 0 none
		Color fogColor;

		public PlayfieldRenderer(int layer)
		{
			go = new GameObject("Playfield");
			go.layer = layer;
			mesh = new Mesh { name = "playfield", indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
			mesh.MarkDynamic();
			go.AddComponent<MeshFilter>().sharedMesh = mesh;
			MeshRenderer mr = go.AddComponent<MeshRenderer>();
			Shader sh = Resources.Load<Shader>("UgccSprite");
			// the lines first, under the hit effects (2998, 2999) and the marks: the arcade draws its ways, then the marks
			// with their guide lines, added (0x64e5c3), with no depth (0x64da60)
			matLine = new Material(sh) { mainTexture = NoteArt.Atlas, renderQueue = 2997 };
			matLine.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.One);
			matLine.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.One);
			matAlpha = new Material(sh) { mainTexture = NoteArt.Atlas, renderQueue = 3000 };
			matAlpha.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.One);
			matAlpha.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
			matAdd = new Material(sh) { mainTexture = NoteArt.Atlas, renderQueue = 3001 };
			matAdd.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.One);
			matAdd.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.One);
			mr.sharedMaterials = new[] { matLine, matAlpha, matAdd };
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

		/// <summary>A run drawn as a band along the rail (HOLD, DUAL HOLD, SLIDE HOLD); a SCRATCH's is a
		/// helix and a BEAT's a train of marks.</summary>
		static bool Banded(int type) { return type == NoteType.Hold || type == NoteType.DualHold || type == NoteType.SlideHold; }

		/// <summary>Whether the items show something of a mark at time t (SUDDEN: from 0.5 s before it,
		/// HIDDEN: until 0.2 s before it, STEALTH: never; 0x770c4..).</summary>
		static bool ItemShows(PlayItems.Mods md, int nowMs, int t)
		{
			return !(md.HideAll || (md.Sudden && nowMs + 500 < t) || (md.Hidden && nowMs + 200 > t));
		}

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
		/// viewport give the size of a pixel (the lines are drawn in pixels).</summary>
		/// `env` (haveEnv): the stage's way window, colours, fog and beat pulse; without one the way is
		/// drawn over a fixed window in cyan and white.
		public void Build(PlaySession s, int nowMs, CoreCamera cam, Matrix4x4 viewMatrix, float tanH, float viewWidthPx, float viewHeightPx, bool haveEnv, StageEnv env)
		{
			pos.Clear(); col.Clear(); uv.Clear(); triL.Clear(); triA.Clear(); triB.Clear();
			view = viewMatrix;
			worldPerPixel = 2f * tanH / Mathf.Max(1f, viewHeightPx);
			pixelScale = viewHeightPx / 1080f;
			framePx = Mathf.Max(1f, Mathf.Min(viewWidthPx, viewHeightPx) / 720f);      // one pixel of the arcade's frame
			fogDensity = haveEnv && env.FogOn != 0 ? env.FogDensity : 0f;
			fogColor = haveEnv ? new Color(env.FogR, env.FogG, env.FogB, 1f) : Color.black;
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
				// the game's way (wwp3ds marks.md 1; game.decrypted.exe 0x64e131..0x64edaa): its own window in beats,
				// its two colours (their alpha bytes unused), and an alpha that pulses on the beat, strongest at the
				// rider and fading to the far ends -- a line strip, added, in the stage's fog
				Color32 behind = new Color32((byte)(env.BehindR * 255), (byte)(env.BehindG * 255), (byte)(env.BehindB * 255), 255);
				Color32 ahead = new Color32((byte)(env.AheadR * 255), (byte)(env.AheadG * 255), (byte)(env.AheadB * 255), 255);
				Way(s, env.WayBehindFrom, nowMs, behind, env.AlphaBehindFar, env.AlphaNow);
				Way(s, nowMs, env.WayAheadTo, ahead, env.AlphaNow, env.AlphaAheadFar);
				t1 = Math.Max(t1, env.WayAheadTo);
			} else {
				RailSegment(s, t0, nowMs, CRailBehind, false, t1);
				RailSegment(s, nowMs, t1, CRailAhead, true, t1);
			}
			// the beat pulse: 1 on the beat, 0 half-way (the guide lines' brightness, 0x64f0b1)
			float pulse = haveEnv ? env.Pulse : Mathf.Abs(2f * Mathf.Repeat(s.Chart.BeatAt(nowMs), 1f) - 1f);

			// the marks in view (and a little behind: a late one; and every run not yet over, however long ago it began)
			int first = s.FirstLiveIndex(nowMs - 1500), last = s.NoteIndexAfter(nowMs + 16000);
			int count = Math.Min(last - first, 4096);
			if (count > 0) {
				if (marks.Length < count) marks = new MarkState[Math.Max(count, marks.Length * 2)];
				count = Native.ugcc_play_marks(first, count, marks);
			}

			// the runs' bands and helices first (under every mark): from the mark's appearance to its end,
			// shortening from the rider as it is played, whether it is held, let go or missed (the games:
			// note-looks.md 5, 11)
			float q = 1f - Mathf.Repeat(s.Chart.BeatAt(nowMs), 1f);      // 1 on each beat, falling to 0 before the next
			for (int i = 0; i < count; i++) {
				Note n = s.Notes[first + i];
				if (!Sustained(n.Type) || n.IsAdlib || n.EndMs <= n.TimeMs || n.EndMs <= nowMs || nowMs < n.AppearMs) continue;
				if (n.Type == NoteType.Beat) continue;                     // its train is drawn with the marks
				MarkState m = marks[i];
				int a = Math.Max(n.TimeMs, nowMs), b = n.EndMs;
				// the items: SUDDEN shows the run to 0.5 s ahead, HIDDEN from 0.2 s ahead, STEALTH none (0x74490..)
				if (md.HideAll) continue;
				if (md.Sudden) b = Math.Min(b, nowMs + 500);
				else if (md.Hidden) a = Math.Max(a, nowMs + 200);
				if (b <= a) continue;
				Color32 c = TypeColor(n.Type);
				byte fade = Fade(n, nowMs);
				if (n.Type == NoteType.Scratch) {
					Helix(s, first + i, n, a, b, MarkColor(n), fade, q);
					continue;
				}
				if (n.Type == NoteType.SlideHold) {
					Sheet(s, n, a, b, MarkColor(n), fade, q);
					continue;
				}
				byte alpha = (byte)((m.Held != 0 ? 235 : 190) * fade / 255);
				if (n.Type == NoteType.DualHold) {
					OutlinedBand(s, a, b, c, alpha, DualBandHalf, -DualBandOff);
					OutlinedBand(s, a, b, c, alpha, DualBandHalf, DualBandOff);
				} else {
					OutlinedBand(s, a, b, c, alpha, BandHalf, 0f);
				}
			}

			// the marks, far to near (nearest drawn last)
			for (int i = count - 1; i >= 0; i--) {
				Note n = s.Notes[first + i];
				MarkState m = marks[i];
				if (n.IsAdlib) {                                           // AD-LIB marks are hidden
					// VISIBLE: an AD-LIB shows the approach ring, whatever else hides the marks (0x75490..0x75604)
					if (md.Visible && !m.Judged && nowMs < n.TimeMs && nowMs >= n.AppearMs)
						Quad(HeadAt(n, nowMs), RingRadius(n, nowMs) / RingThinAt, Art.RingThin, Theme.ApproachRing, 0f, false);
					continue;
				}
				// the items: SUDDEN shows a mark from 0.5 s before it, HIDDEN hides it from 0.2 s before, STEALTH always (0x770c4..)
				bool shown = ItemShows(md, nowMs, n.TimeMs);
				bool running = Sustained(n.Type) && m.Held != 0 && nowMs < n.EndMs;
				// a run's end and a BEAT's train stay to the run's end, whatever became of its head
				if (Sustained(n.Type) && n.EndMs > n.TimeMs && nowMs < n.EndMs && nowMs >= n.AppearMs)
					RunMarks(s, first + i, n, nowMs, md, q);
				// the head goes the moment it is judged or its run starts (the games: note-looks.md 11)
				if (m.Judged || running) {
					if (!running && shown && m.Result != Judgement.Miss && Directional(n.Type)) HeadShot(s, first + i, n, m, nowMs);
					continue;
				}
				if (!shown) continue;
				if (nowMs < n.AppearMs) continue;                          // not on screen yet (its approach length)
				Vector3 p = HeadAt(n, nowMs);                              // on the rail, or flying in onto it
				Color32 c = MarkColor(n);
				if (n.Guide != 0) GuideLine(n, p, c, pulse);
				float r = MarkRadius(n.Type);
				int dt = n.TimeMs - nowMs;
				byte fade = Fade(n, nowMs);

				if (Directional(n.Type)) {
					float th = float.IsNaN(n.ThetaDeg) ? n.DirDeg : n.ThetaDeg;
					Chevrons(p, th, nowMs, c, fade);
					if (n.Dual >= 0 && n.Dual < s.Duals.Length) {
						Note d = s.Duals[n.Dual];
						Chevrons(p, float.IsNaN(d.ThetaDeg) ? d.DirDeg : d.ThetaDeg, nowMs, MarkColor(d), fade);
					}
				}
				// the approach ring: on every mark from when it appears, until its time (the games: white, half alpha)
				if (dt > 0) Quad(p, RingRadius(n, nowMs) / RingThinAt, Art.RingThin, Tint(Theme.ApproachRing, (byte)(((Color32)Theme.ApproachRing).a * fade / 255)), 0f, false);
				Quad(p, r * 1.5f, Art.Glow, Tint(c, (byte)(70 * fade / 255)), 0f, true);
				if (Theme.Outline) Quad(p, r * OutlineScale, TypeArt(n.Type), Tint(COutline, (byte)(COutline.a * fade / 255)), 0f, false);   // the rim
				Quad(p, r, TypeArt(n.Type), Tint(c, fade), 0f, false);
			}

			// the hit effects: the chart's own, under the marks (their own mesh)
			if (Effects != null) Effects.Build(s, nowMs, right, up);
			if (Fever != null) Fever.Build(s, cam, view);

			// the rider
			Vector3 av = s.RailAt(nowMs);
			// its glow pulses with the beat (q): largest on it, half the size before the next (the games' clip 28)
			Quad(av, AvatarR * 2.4f * (0.5f + 0.5f * q) * 1.4f, Art.Glow, Theme.RiderGlow, 0f, true);
			Quad(av, AvatarR, Art.Avatar, Theme.Rider, 0f, false);

			mesh.Clear();
			mesh.subMeshCount = 3;
			mesh.SetVertices(pos);
			mesh.SetColors(col);
			mesh.SetUVs(0, uv);
			mesh.SetTriangles(triL, 0, false);
			mesh.SetTriangles(triA, 1, false);
			mesh.SetTriangles(triB, 2, false);
			mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 1.0e6f);
		}

		static Color32 Tint(Color32 c, byte a) { c.a = a; return c; }

		/// <summary>Where a mark's head is drawn: its rail point, or on its way there from the arrow
		/// vector's head while it flies in (flag_25; wwp3ds note-looks.md 2.2) -- its ring and arrows with it.</summary>
		static Vector3 HeadAt(Note n, int nowMs)
		{
			float k = n.FlyLeft(nowMs);
			return new Vector3(n.X + n.FlyX * k, n.Y + n.FlyY * k, n.Z + n.FlyZ * k);
		}

		/// <summary>A mark's fade in: a short one as it appears.</summary>
		static byte Fade(Note n, int nowMs) { return (byte)(255 * Mathf.Clamp01((nowMs - n.AppearMs) / 150f)); }

		// ---- the runs: a BEAT's train, a SCRATCH's helix, the ends ------------------------------------

		/// <summary>A BEAT's or SCRATCH's run, sampled every `step` units of rail from its time to its end.</summary>
		Run RunOf(PlaySession s, int index, Note n)
		{
			if (runsOf != s) { runs.Clear(); runsOf = s; }
			Run run;
			if (runs.TryGetValue(index, out run)) return run;
			float step = n.Type == NoteType.Beat ? BeatStep : HelixStep;
			List<Vector3> p = new List<Vector3>();
			List<int> t = new List<int>();
			Vector3 prev = s.RailAt(n.TimeMs);
			int tPrev = n.TimeMs;
			p.Add(prev); t.Add(n.TimeMs);
			float carry = 0f;                                          // the length since the last sample
			for (int k = s.RailIndexAfter(n.TimeMs); ; k++) {
				bool end = k >= s.Rail.Length || s.Rail[k].TimeMs >= n.EndMs;
				int tk = end ? n.EndMs : s.Rail[k].TimeMs;
				Vector3 pk = end ? s.RailAt(n.EndMs) : new Vector3(s.Rail[k].X, s.Rail[k].Y, s.Rail[k].Z);
				float seg = Vector3.Distance(prev, pk), along = step - carry;
				for (; along <= seg && seg > 0f; along += step) {
					float f = along / seg;
					p.Add(Vector3.Lerp(prev, pk, f));
					t.Add(Mathf.RoundToInt(Mathf.Lerp(tPrev, tk, f)));
				}
				carry = seg - (along - step);
				prev = pk; tPrev = tk;
				if (end) break;
			}
			run = new Run { P = p.ToArray(), T = t.ToArray() };
			if (n.Type == NoteType.Scratch) {
				// two points 0.2 off the rail, opposite, turning 45 degrees about it per sample (the games'
				// 0x50438..0x50624); the frame carried along the rail so a bend does not twist it
				int c = run.P.Length;
				run.A = new Vector3[c];
				run.B = new Vector3[c];
				Vector3 normal = Vector3.zero;
				for (int i = 0; i < c; i++) {
					Vector3 tan = run.P[Math.Min(i + 1, c - 1)] - run.P[Math.Max(i - 1, 0)];
					tan = tan.sqrMagnitude > 1e-12f ? tan.normalized : Vector3.forward;
					normal -= tan * Vector3.Dot(normal, tan);
					if (normal.sqrMagnitude < 1e-6f) {
						normal = Vector3.Cross(tan, Vector3.up);
						if (normal.sqrMagnitude < 1e-6f) normal = Vector3.Cross(tan, Vector3.right);
					}
					normal.Normalize();
					Vector3 bi = Vector3.Cross(tan, normal);
					float a = i * 45f * Mathf.Deg2Rad, k0 = HelixR * Theme.NoteScale;
					Vector3 off = (normal * Mathf.Cos(a) + bi * Mathf.Sin(a)) * k0;
					run.A[i] = run.P[i] + off;
					run.B[i] = run.P[i] - off;
				}
			}
			runs[index] = run;
			return run;
		}

		/// <summary>A SCRATCH's run between a and b: two thin strands wound round the rail, alpha-blended, the
		/// two trading brightness over the beat (the colour's value x 0.25 + 0.375 q and x 0.25 + 0.375 (1 - q):
		/// note-looks.md 7), each with a pale edge (the arcade's).</summary>
		void Helix(PlaySession s, int index, Note n, int a, int b, Color32 c, byte fade, float q)
		{
			Run run = RunOf(s, index, n);
			Strand(run, run.A, a, b, c, fade, 0.25f + 0.375f * q);
			Strand(run, run.B, a, b, c, fade, 0.25f + 0.375f * (1f - q));
		}

		/// <summary>A SLIDE HOLD's run between a and b: a flat panel from the rail 2.75 units sideways in the
		/// arrow's direction on screen, the way as one edge, its colour's value x 0.25 + 0.375 q (brightest on
		/// the beat), added over the field (the games' 0x746f0..0x74810: note-looks.md 9).  With the skin's band
		/// edges (UGCC's), a thin bright line where it meets the rail.</summary>
		void Sheet(PlaySession s, Note n, int a, int b, Color32 c, byte fade, float q)
		{
			float th = (float.IsNaN(n.ThetaDeg) ? n.DirDeg : n.ThetaDeg) * Mathf.Deg2Rad;
			Vector3 off = (right * Mathf.Sin(th) + up * Mathf.Cos(th)) * (SheetWidth * Theme.NoteScale);
			float k = 0.25f + 0.375f * q;
			Color32 tint = new Color32((byte)(c.r * k), (byte)(c.g * k), (byte)(c.b * k), fade);
			strip.Clear();
			stripAlpha.Clear();
			strip.Add(s.RailAt(a));
			for (int r = s.RailIndexAfter(a); r < s.Rail.Length && s.Rail[r].TimeMs < b; r++)
				strip.Add(new Vector3(s.Rail[r].X, s.Rail[r].Y, s.Rail[r].Z));
			strip.Add(s.RailAt(b));
			Vector2 white = NoteArt.Uv(Art.Line).center;
			int baseIndex = pos.Count;
			for (int i = 0; i < strip.Count; i++) {
				pos.Add(strip[i]); col.Add(tint); uv.Add(white);
				pos.Add(strip[i] + off); col.Add(tint); uv.Add(white);
				if (i > 0) {
					int v = baseIndex + 2 * (i - 1);
					triB.Add(v); triB.Add(v + 1); triB.Add(v + 2);
					triB.Add(v + 1); triB.Add(v + 3); triB.Add(v + 2);
				}
			}
			if (Theme.BandEdges) {
				for (int i = 0; i < strip.Count; i++) stripAlpha.Add(fade);
				AddStrip(EdgeHalf, Lighten(c), false, 0f, false);
			}
		}

		void Strand(Run run, Vector3[] pts, int a, int b, Color32 c, byte fade, float k)
		{
			strip.Clear();
			stripAlpha.Clear();
			for (int i = 0; i < pts.Length; i++) {
				if (run.T[i] < a) continue;
				if (run.T[i] > b) break;
				strip.Add(pts[i]);
				stripAlpha.Add(fade);
			}
			float w = StrandHalf * Theme.NoteScale;
			AddStrip(w * 1.8f, Tint(Lighten(c), 150), false, 0f, false);
			Color32 core = new Color32((byte)(c.r * k), (byte)(c.g * k), (byte)(c.b * k), 255);
			AddStrip(w, core, false, 0f, false);
		}

		/// <summary>The sprites of a run: a BEAT's train of marks from the rider to its end (the games'
		/// 0x7454c..: every sample still ahead, full size, its frame stepping along the train), and the
		/// run's end at rail(end) -- a HOLD's / SCRATCH's disc, a DUAL HOLD's faded gear, a SLIDE HOLD's ring
		/// and arrow (note-looks.md 5..9).</summary>
		void RunMarks(PlaySession s, int index, Note n, int nowMs, PlayItems.Mods md, float q)
		{
			Color32 c = MarkColor(n);
			byte fade = Fade(n, nowMs);
			if (n.Type == NoteType.Beat) {
				Run run = RunOf(s, index, n);
				float r = MarkRadius(NoteType.Beat);
				int key = (int)(15f * q);
				for (int k = run.T.Length - 1; k >= 0 && run.T[k] >= nowMs; k--) {
					if (!ItemShows(md, nowMs, run.T[k])) continue;
					float sz = r * BeatPulse[((2 * k + key) % 15) / 4];
					if (Theme.Outline) Quad(run.P[k], sz * OutlineScale, Art.Beat, Tint(COutline, (byte)(COutline.a * fade / 255)), 0f, false);
					Quad(run.P[k], sz, Art.Beat, Tint(c, fade), 0f, false);
				}
				return;
			}
			if (!ItemShows(md, nowMs, n.EndMs)) return;
			Vector3 e = s.RailAt(n.EndMs);
			switch (n.Type) {
			case NoteType.Hold:
			case NoteType.Scratch: {
				float r = EndR * Theme.NoteScale;
				Quad(e, r * 1.6f, Art.Glow, Tint(c, (byte)(60 * fade / 255)), 0f, true);
				if (Theme.Outline) Quad(e, r * OutlineScale, Art.End, Tint(COutline, (byte)(COutline.a * fade / 255)), 0f, false);
				Quad(e, r, Art.End, Tint(c, fade), 0f, false);
				break;
			}
			case NoteType.DualHold: {
				float r = MarkRadius(NoteType.DualHold) * 0.85f;
				if (Theme.Outline) Quad(e, r * OutlineScale, Art.DualHold, Tint(COutline, (byte)(COutline.a * fade / 510)), 0f, false);
				Quad(e, r, Art.DualHold, Tint(c, (byte)(fade * 0.55f)), 0f, false);
				break;
			}
			case NoteType.SlideHold: {
				float th = float.IsNaN(n.ThetaDeg) ? n.DirDeg : n.ThetaDeg;
				Chevrons(e, th, nowMs, c, fade);
				Quad(e, EndR * Theme.NoteScale, Art.RingThin, Tint(c, fade), 0f, false);
				break;
			}
			}
		}

		/// <summary>A hit SLIDE's (SLIDE HOLD's, at its end) head flying 128 texels along its arrow over
		/// the 50 ms after its judgement; its effect then plays where it stopped (HitEffects).</summary>
		void HeadShot(PlaySession s, int index, Note n, MarkState m, int nowMs)
		{
			int h = Effects != null ? Effects.JudgedAt(index) : int.MinValue;
			if (h == int.MinValue) h = m.TimeMs + s.JudgeToDrawMs;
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

		/// <summary>A strip of the way from a to b, its alpha going from alphaA to alphaB by time: the arcade's
		/// line strip through the rail points, added and fogged (0x647710).</summary>
		void Way(PlaySession s, int a, int b, Color32 c, float alphaA, float alphaB)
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
			Hairline(c, true);
		}

		/// <summary>The way where the chart has no stage: the skin's colours over a fixed window, drawn as the
		/// game's way is.</summary>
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
			Hairline(c, false);
		}

		/// <summary>A mark's guide line (flag_26; game.decrypted.exe 0x64c332, a SLIDE's 0x64c93b; its ends from
		/// 0x5e8f40): from the arrow's head -- hitLen of the way out on a mark that bounces -- to the rail point,
		/// or to the head of a bouncing mark; in the mark's colour at its value x (0.3 + 0.35 x the beat pulse),
		/// alpha 0xb0, added, unfogged, for as long as the mark waits.</summary>
		void GuideLine(Note n, Vector3 head, Color32 c, float pulse)
		{
			Vector3 rail = new Vector3(n.X, n.Y, n.Z);
			Vector3 far = rail + new Vector3(n.ArrowX, n.ArrowY, n.ArrowZ) * n.GuideReach;
			if ((far - rail).sqrMagnitude < 1e-8f) return;
			float k = 0.3f + 0.35f * pulse;
			strip.Clear();
			stripAlpha.Clear();
			strip.Add(far); stripAlpha.Add(GuideAlpha);
			strip.Add(n.Bounces ? head : rail); stripAlpha.Add(GuideAlpha);
			Hairline(new Color32((byte)(c.r * k), (byte)(c.g * k), (byte)(c.b * k), 255), false);
		}

		/// <summary>The arcade's antialiased one-pixel line through `strip` (alphas `stripAlpha`), added: three
		/// vertices across each point, one frame pixel either side of it, the alpha full on the line and none at
		/// the sides -- a line one frame pixel wide in all, smoothed over the pixels it crosses.  `fogged`: the
		/// colour goes towards the stage's fog with the view depth as the stage's does (exp2), before it is added.</summary>
		void Hairline(Color32 color, bool fogged)
		{
			int n = strip.Count;
			if (n < 2) return;
			Vector2 white = NoteArt.Uv(Art.Line).center;
			int baseIndex = pos.Count;
			for (int i = 0; i < n; i++) {
				Vector3 p = strip[i];
				Vector3 t = strip[Math.Min(i + 1, n - 1)] - strip[Math.Max(i - 1, 0)];
				Vector3 side = Vector3.Cross(t, eye - p);
				float len = side.magnitude;
				Vector3 dir = len > 1e-6f ? side / len : right;
				float viewDepth = -view.MultiplyPoint3x4(p).z;
				float depth = perspective ? Mathf.Max(1f, viewDepth) : orthoDist;
				float hw = framePx * depth * worldPerPixel;
				Color32 k = color;
				if (fogged && fogDensity > 0f) {
					float d = fogDensity * Mathf.Max(viewDepth, 0f), f = 1f - Mathf.Exp(-d * d);
					k = Color32.Lerp(k, (Color32)fogColor, f);
				}
				k.a = stripAlpha[i];
				Color32 edge = k;
				edge.a = 0;
				pos.Add(p - dir * hw); col.Add(edge); uv.Add(white);
				pos.Add(p); col.Add(k); uv.Add(white);
				pos.Add(p + dir * hw); col.Add(edge); uv.Add(white);
				if (i > 0) {
					int a = baseIndex + 3 * (i - 1), b = a + 3;
					triL.Add(a); triL.Add(a + 1); triL.Add(b);
					triL.Add(a + 1); triL.Add(b + 1); triL.Add(b);
					triL.Add(a + 1); triL.Add(a + 2); triL.Add(b + 1);
					triL.Add(a + 2); triL.Add(b + 2); triL.Add(b + 1);
				}
			}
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
			UnityEngine.Object.Destroy(matLine);
			UnityEngine.Object.Destroy(matAlpha);
			UnityEngine.Object.Destroy(matAdd);
		}
	}
}
