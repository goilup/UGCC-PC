// HitEffects.cs -- what a judged mark shows, as its chart asks (docs/hit-effects.md;
// the rules are the games', read from Wai Wai Party's code):
//   * a GOOD, COOL or GREAT (all three alike) plays the mark's effect: clip
//     FxClip of the games' effect list over sprite list FxList, tinted FxRgba,
//     from the judgement until the mark vanishes (its window's end, or a
//     sustained mark's end, + 4 beats), fading over the last half beat.  Most
//     marks ask for one burst looping at the mark (clip 4); some ask for
//     copies of the burst on a ring (clips 20..24) or stepping along a line
//     (25, 26: the "cascade"), which the chart gives only where it wants
//     them; a mark whose chart names no effect shows none;
//   * a hit SLIDE's head shoots off along its arrow for 50 ms first (drawn by
//     PlayfieldRenderer) and its effect plays where the head stopped;
//   * a MISS shows a grey puff where the mark was (an AD-LIB let pass shows
//     nothing);
//   * a held HOLD, SLIDE HOLD or DUAL HOLD throws a sparkle back along the
//     rail every 4 frames, a SCRATCH one out to the side every 6, a BEAT two
//     every 5;
//   * every judgement flares at the rider (effect.dat clips 29..32, measured
//     on the arcade recording): an orange starburst for a GREAT, a purple one
//     for a COOL, a green star for a GOOD, a small white dot for a MISS, each
//     spun by a random angle and following the rider for 12 frames (20).
// Everything is worked out from song times (the judgement's, the hold's) on
// the games' 60 Hz frame grid, so it looks the same at any frame rate and
// after a pause.  The effects are camera-facing sprites under the marks,
// never fogged (the games draw them after turning the fog off).
using System;
using System.Collections.Generic;
using UnityEngine;
using Ugcc.Core;

namespace Ugcc
{
	public sealed class HitEffects : IDisposable
	{
		const float FrameMs = 1000f / 60f;
		const int ShotMs = 50;                                   // a hit SLIDE's head flies for 3 frames
		const int Unknown = int.MinValue, Still = int.MaxValue;

		readonly GameObject go;
		readonly Mesh mesh;
		readonly Material matAlpha, matAdd, matMiss;
		readonly Texture2D atlas;
		readonly List<Vector3> pos = new List<Vector3>(4096);
		readonly List<Color32> col = new List<Color32>(4096);
		readonly List<Vector2> uv = new List<Vector2>(4096);
		readonly List<int> triA = new List<int>(4096), triB = new List<int>(4096), triC = new List<int>(1024);
		readonly int[] judgedAt, heldFrom, heldTo, maxVanish;
		readonly Vector3[] dirs;
		MarkState[] marks = new MarkState[512];
		Vector3 right, up;

		/// <summary>Where the pictures came from (the game's skin, UGCC's, the skin's).</summary>
		public readonly string Source;
		public int Drawn;

		/// <summary>The effects of play `s` over `art` (FxArt.Build's atlas, made before the play's clock
		/// starts; destroyed with this).</summary>
		public HitEffects(PlaySession s, int layer, Texture2D art, string source)
		{
			int n = s.Notes.Length;
			judgedAt = new int[n];
			heldFrom = new int[n];
			heldTo = new int[n];
			maxVanish = new int[n];
			dirs = new Vector3[n];
			for (int i = 0; i < n; i++) {
				judgedAt[i] = heldFrom[i] = heldTo[i] = Unknown;
				maxVanish[i] = Math.Max(i > 0 ? maxVanish[i - 1] : int.MinValue, s.Notes[i].VanishMs);
			}
			atlas = art;
			Source = source;

			go = new GameObject("Hit effects");
			go.layer = layer;
			mesh = new Mesh { name = "hit effects", indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
			mesh.MarkDynamic();
			go.AddComponent<MeshFilter>().sharedMesh = mesh;
			MeshRenderer mr = go.AddComponent<MeshRenderer>();
			Shader sh = Resources.Load<Shader>("UgccSprite");
			// under the marks (the playfield's 3000 / 3001), the MISS puff over them, as the games layer them
			matAlpha = Mat(sh, 2998, UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
			matAdd = Mat(sh, 2999, UnityEngine.Rendering.BlendMode.One);
			matMiss = Mat(sh, 3002, UnityEngine.Rendering.BlendMode.One);
			mr.sharedMaterials = new[] { matAlpha, matAdd, matMiss };
			mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
			mr.receiveShadows = false;
			mr.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
			mr.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
		}

		Material Mat(Shader sh, int queue, UnityEngine.Rendering.BlendMode dst)
		{
			Material m = new Material(sh) { mainTexture = atlas, renderQueue = queue };
			m.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.One);
			m.SetFloat("_DstBlend", (float)dst);
			return m;
		}

		/// <summary>World units per texel of the effects: the games' 0.025 x the mark scale S (1 at the
		/// default target size; measured on the arcade recording: a SLIDE's head flies 128 texels = 3.2
		/// units, a CRITICAL's outer ring is 2.7 units) x the skin's EffectScale.  Not tied to UGCC's
		/// marks, which are drawn larger than the games'.</summary>
		public static float TexelWorld { get { return 0.025f * MarkScale * Theme.EffectScale; } }
		const float MarkScale = 1f;

		static bool Sustained(int type)
		{
			return type == NoteType.Hold || type == NoteType.Scratch || type == NoteType.Beat ||
			       type == NoteType.SlideHold || type == NoteType.DualHold;
		}

		/// <summary>The song time a mark was resolved at (its one judgement), or Unknown.</summary>
		public int JudgedAt(int note) { return note >= 0 && note < judgedAt.Length ? judgedAt[note] : Unknown; }

		// ---- the frame --------------------------------------------------------------------------------

		public void Build(PlaySession s, int nowMs, Vector3 viewRight, Vector3 viewUp)
		{
			pos.Clear(); col.Clear(); uv.Clear(); triA.Clear(); triB.Clear(); triC.Clear();
			right = viewRight;
			up = viewUp;
			Drawn = 0;
			float texel = TexelWorld;
			float sparkTexel = 0.025f * Theme.EffectScale;           // the sparks: 0.025 a texel, no mark scale
			// the games clear every effect as the end's banner (PERFECT, CLEAR ...) comes up
			bool ended = !double.IsNaN(s.Done.Born) && s.NowSeconds >= s.Done.Born;

			// the marks whose effects may be alive: from the first that has not vanished to those about to be judged
			int lo = 0, hi = s.NoteIndexAfter(nowMs + 250);
			{
				int a = 0, b = hi;
				while (a < b) { int mid = (a + b) >> 1; if (maxVanish[mid] <= nowMs) a = mid + 1; else b = mid; }
				lo = a;
			}
			int count = Math.Min(hi - lo, 8192);
			if (count > 0) {
				if (marks.Length < count) marks = new MarkState[Math.Max(count, marks.Length * 2)];
				count = Native.ugcc_play_marks(lo, count, marks);
			}

			for (int k = 0; k < count; k++) {
				int i = lo + k;
				Note n = s.Notes[i];
				MarkState m = marks[k];
				if (Sustained(n.Type) && n.SparkClip >= 0 && n.SparkList >= 0) Sparks(s, i, n, m, nowMs, sparkTexel, ended);
				if (!m.Judged || ended) continue;
				if (judgedAt[i] == Unknown) {
					judgedAt[i] = m.TimeMs + s.JudgeToDrawMs;
					dirs[i] = Direction(s, i, n.FxDir, judgedAt[i]);
				}
				int h = judgedAt[i];
				if (nowMs < h || nowMs >= n.VanishMs) continue;
				float beat = 60000f / Mathf.Max(1, s.Chart.BpmAt(n.TimeMs));
				float fade = Mathf.Clamp01((n.VanishMs - nowMs) / (beat * 0.5f));
				// where: the mark's point (it stays there -- the recording shows no jump to the window's end);
				// a sustained mark's, once past its end, where the rail is at its end; a SLIDE HOLD's at its end
				Vector3 p = n.Type == NoteType.SlideHold || (Sustained(n.Type) && nowMs > n.EndMs) ? s.RailAt(n.EndMs) : new Vector3(n.X, n.Y, n.Z);
				float e = nowMs - h - FrameMs;                       // the judging frame itself shows nothing yet

				if (m.Result != Judgement.Miss) {
					bool slide = n.Type == NoteType.Slide || n.Type == NoteType.SlideHold;
					if (slide && nowMs - h < ShotMs) continue;        // the head is still flying
					float t = (n.Type == NoteType.Slide ? Mathf.Max(0f, e - ShotMs) : e) / FrameMs;
					if (t < 0f) continue;
					Judged(n, p, t, fade, dirs[i], texel, slide);
					if (n.Dual >= 0 && n.Dual < s.Duals.Length) {
						Note d = s.Duals[n.Dual];                           // a DUAL SLIDE's other mark: its own effect, off along its own arrow
						Judged(d, p, t, fade, dirs[i], texel, true);
					}
				} else if (!n.IsAdlib && Theme.MissPuff) {
					float t = (n.Type == NoteType.Slide ? e - ShotMs : e) / FrameMs;
					if (t < 0f) continue;
					// clip 2: list 13's four frames every 4, again every 15; white, added; its alpha is
					// multiplied by the fade every frame in the games, so it goes faster than the fade
					int ti = (int)t;
					float a = fade * fade * fade;
					Sprite(p, FxArt.Texels(13) * texel * 0.5f, 13, Math.Min((ti % 15) / 4, 3), Fade(new Color32(255, 255, 255, 255), a), 0f, 2);
				}
			}

			if (Theme.Flare) JudgeFlare(s, nowMs);

			mesh.Clear();
			mesh.subMeshCount = 3;
			mesh.SetVertices(pos);
			mesh.SetColors(col);
			mesh.SetUVs(0, uv);
			mesh.SetTriangles(triA, 0, false);
			mesh.SetTriangles(triB, 1, false);
			mesh.SetTriangles(triC, 2, false);
			mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 1.0e6f);
		}

		/// <summary>A hit mark's effect (slot 2): its clip over its list at t frames.</summary>
		void Judged(Note n, Vector3 p, float t, float fade, Vector3 dir, float texel, bool shot)
		{
			if (n.FxClip < 0 || n.FxList < 0) return;
			if (shot) {
				// where the head stopped: 128 texels along the arrow's screen angle (0 up, clockwise)
				float th = (float.IsNaN(n.ThetaDeg) ? n.DirDeg : n.ThetaDeg) * Mathf.Deg2Rad;
				p += (right * Mathf.Sin(th) + up * Mathf.Cos(th)) * (128f * texel);
			}
			Play(n.FxClip, n.FxList, p, t, Rgba(n.FxRgba), fade, dir, texel);
		}

		// ---- the clips (the games' effect list entries 4..26; docs/hit-effects.md 4) -----------------------

		static readonly float[] LineAt25 = { 0, 2, 4, 6, -2, -4, -6 }, LineStart25 = { 0, 4, 8, 12, 4, 8, 12 };
		static readonly float[] LineAt26 = { 0, 2, 4, 6 }, LineStart26 = { 0, 4, 8, 12 };

		void Play(int clip, int list, Vector3 p, float t, Color32 tint, float fade, Vector3 dir, float texel)
		{
			int ti = (int)t;
			float half = FxArt.Texels(list) * texel * 0.5f;
			Color32 c = Fade(tint, fade);
			int loop = (ti & 7) >> 1, once = Math.Min(ti >> 1, 3);   // the four frames every 2: over and over / once, then the last
			switch (clip) {
			case 4: Sprite(p, half, list, loop, c, 0f, 0); break;
			case 5: Sprite(p, half, list, once, c, 0f, 0); break;
			case 6: case 7: Sprite(p, half, list, loop, c, SpinDown(ti), 0); break;
			case 8: Sprite(p, half, list, once, c, Spin8(ti), 0); break;
			case 9: Sprite(p, half, list, once, c, Spin9(ti), 0); break;
			case 10: Sprite(p, half * Zoom(t), list, loop, c, 0f, 0); break;
			case 11: Sprite(p, half * Zoom(t), list, once, c, 0f, 0); break;
			case 12: Sprite(p, half * Zoom(t), list, loop, c, Spin8(ti), 0); break;
			case 13: Sprite(p, half * Zoom(t), list, loop, c, Spin9(ti), 0); break;
			case 14: Sprite(p, half * Zoom(t), list, once, c, Spin8(ti), 0); break;
			case 15: Sprite(p, half * Zoom(t), list, once, c, Spin9(ti), 0); break;
			case 16: case 18: Drift(p, dir, t, half, list, c); break;
			case 17:
				if (t < 15f) { float f = Mathf.Min(t, 14f) / 14f; Sprite(p, half * (1f - 0.5f * f), list, loop, Fade(c, 1f - f), 0f, 1); }
				break;
			case 19: Pop(p, dir, t, half, list, c, false); break;
			case 20: case 21: case 22: case 23: case 24: {
				// eight copies on a ring 64 texels out, clockwise from the top (21, 23: the other way); each one
				// the list's burst, untinted and unfaded; 20, 21, 24 loop, 22, 23 play once, 24 all at once
				float radius = 64f * texel;
				for (int k = 0; k < 8; k++) {
					float start = clip == 24 ? 0f : 2f * k, ct = t - start;
					if (ct < 0f || ((clip == 22 || clip == 23) && ct >= 8f)) continue;
					float a = (clip == 21 || clip == 23 ? -45f : 45f) * k * Mathf.Deg2Rad;
					Sprite(p + (right * Mathf.Sin(a) + up * Mathf.Cos(a)) * radius, half, list, ((int)ct & 7) >> 1, Fade(new Color32(255, 255, 255, 255), 1f), 0f, 0);
				}
				break;
			}
			case 25: case 26: {
				// the copies stepping 2 world units apart along the mark's direction, 4 frames apart, once each
				float[] at = clip == 25 ? LineAt25 : LineAt26, start = clip == 25 ? LineStart25 : LineStart26;
				for (int k = 0; k < at.Length; k++) {
					float ct = t - start[k];
					if (ct < 0f || ct >= 8f) continue;
					Sprite(p + dir * at[k], half, list, (int)ct >> 1, Fade(new Color32(255, 255, 255, 255), 1f), 0f, 0);
				}
				break;
			}
			default: Sprite(p, half, list, loop, c, 0f, 0); break;   // (no chart asks for another)
			}
		}

		static float Zoom(float t) { return t < 7f ? Mathf.Lerp(0.33f, 1f, t / 7f) : 1f; }
		static float SpinDown(int t) { return t < 8 ? 0f : 360f * (1f - ((t - 8) % 7) / 7f); }
		static float Spin8(int t) { return t < 8 ? 0f : 360f * (15 - (8 + (t - 8) % 7)) / 8f; }
		static float Spin9(int t) { return t < 8 ? 0f : 360f * ((8 + (t - 8) % 7) - 7) / 8f; }

		/// <summary>Clips 16 / 18: the burst drifting by `move` over 29 frames as it fades, added.</summary>
		void Drift(Vector3 p, Vector3 move, float t, float half, int list, Color32 c)
		{
			if (t >= 30f) return;
			float f = Mathf.Min(t, 29f) / 29f;
			Sprite(p + move * f, half, list, ((int)t & 7) >> 1, Fade(c, 1f - f), 0f, 1);
		}

		static readonly float[] PopT = { 0f, 2f, 4f, 6f, 11f }, PopS = { 0.75f, 1.5f, 1f, 1.2f, 0.75f };

		/// <summary>Clip 19: the burst moving one unit along `move` over 11 frames as it pops (0.75, 1.5, 1,
		/// 1.2, 0.75) and dims to a quarter, added; it stays so (a spark: gone at 12 frames).</summary>
		void Pop(Vector3 p, Vector3 move, float t, float half, int list, Color32 c, bool spark)
		{
			if (spark && t >= 12f) return;
			float s = PopS[PopS.Length - 1];
			for (int k = 1; k < PopT.Length; k++)
				if (t < PopT[k]) { s = Mathf.Lerp(PopS[k - 1], PopS[k], (t - PopT[k - 1]) / (PopT[k] - PopT[k - 1])); break; }
			float a = t <= 2f ? 1f : Mathf.Lerp(1f, 0.251f, Mathf.Min(1f, (t - 2f) / 9f));
			Sprite(p + move * (Mathf.Min(t, 11f) / 11f), half * s, list, ((int)t & 7) >> 1, Fade(c, a), 0f, 1);
		}

		// ---- the judgement flare at the rider (docs/hit-effects.md 6) ----------------------------------------

		/// <summary>The last judgement's flare (one at a time; a new judgement restarts it): effect.dat clip 29 +
		/// the result on skin/common list 0, 0.03 units a texel, added, over the marks (Wai Wai Party sub_73260).
		/// GREAT: scale 1 -> 2.25 at frame 2 -> 2.75 at 11, alpha 0.882 -> 0 from frame 2 to 11; COOL / GOOD the
		/// same with 2 -> 2.5 / 2.25; MISS: 0.25 -> 0.5, alpha 0.47 -> 0.78 over 20 frames.</summary>
		void JudgeFlare(PlaySession s, int nowMs)
		{
			if (double.IsNaN(s.Judge.Born)) return;
			int k = Mathf.Clamp(s.Judge.Result, 0, 3);
			float t = (float)((s.NowSeconds - s.Judge.Born) * 60.0) - 1f;   // (the judging frame shows nothing yet: the recording)
			if (t < 0f || t >= (k == 0 ? 20f : 12f)) return;
			float scale, alpha;
			if (k == 0) {
				float f = Mathf.Min(t / 19f, 1f);
				scale = Mathf.Lerp(0.25f, 0.5f, f);
				alpha = Mathf.Lerp(0.471f, 0.784f, f);
			} else {
				float peak = k == 3 ? 2.25f : 2f, last = k == 3 ? 2.75f : k == 2 ? 2.5f : 2.25f;
				float g = Mathf.Clamp01((t - 2f) / 9f);
				scale = t < 2f ? Mathf.Lerp(1f, peak, t / 2f) : Mathf.Lerp(peak, last, g);
				alpha = t < 2f ? (k == 3 ? 0.882f : Mathf.Lerp(1f, 0.882f, t / 2f)) : Mathf.Lerp(0.882f, 0f, g);
			}
			float half = FxArt.FlareTexels(k) * 0.03f * scale * Theme.EffectScale * 0.5f;
			float deg = 360f * Hash((int)(s.Judge.Born * 1000.0), k, 0, 11);
			Sprite(s.RailAt(nowMs), half, FxArt.FlareUv(k), Fade(new Color32(255, 255, 255, 255), alpha), deg, 2);
		}

		// ---- the sparks of a held mark (docs/hit-effects.md 7) ------------------------------------------------

		void Sparks(PlaySession s, int i, Note n, MarkState m, int nowMs, float texel, bool ended)
		{
			if (!Theme.Sparks) return;
			// the hold as seen: from the first frame it is held to its release (or its end)
			bool held = m.Held != 0 && nowMs < n.EndMs;
			if (held) {
				if (heldFrom[i] == Unknown) heldFrom[i] = nowMs;
				heldTo[i] = Still;
			} else if (heldTo[i] == Still) {
				heldTo[i] = Math.Min(nowMs, n.EndMs);
			}
			if (heldFrom[i] == Unknown || ended) return;
			int every = n.Type == NoteType.Scratch ? 6 : n.Type == NoteType.Beat ? 5 : 4;
			float life = n.Type == NoteType.Beat ? 16f : 30f;       // (a BEAT spark: 12 frames at its rate, 0.75 at the slowest)
			int until = heldTo[i] == Still ? nowMs : heldTo[i];
			int fa = Mathf.CeilToInt(heldFrom[i] / FrameMs), fb = Mathf.FloorToInt(until / FrameMs), fNow = Mathf.FloorToInt(nowMs / FrameMs);
			fa = Math.Max(fa, fNow - (int)life - 1);
			fa += (every - (fa % every + every) % every) % every;    // on the games' grid: frame numbers divisible by `every`
			float half = FxArt.Texels(n.SparkList) * texel * 0.5f;
			Color32 c = Rgba(n.FxRgba);
			for (int f = fa; f <= fb; f += every) {
				float ts = f * FrameMs, t = (nowMs - ts) / FrameMs;
				if (t < 0f || t >= life) continue;
				Vector3 at = s.RailAt((int)ts), fwd = RailDir(s, (int)ts);
				if (n.Type == NoteType.Scratch) {
					// flung out to the side at the helix's phase (45 degrees a rail point), and back
					Vector3 side = Side(fwd), outward = Quaternion.AngleAxis(s.RailIndexAfter((int)ts) * 45f, fwd) * side;
					Drift(at, outward * 4f - fwd * 4f, t, half, n.SparkList, c);
				} else if (n.Type == NoteType.Beat) {
					// two a time, each at a random point beside the rail, size and speed
					Vector3 side = Side(fwd);
					for (int j = 0; j < 2; j++) {
						float rate = 0.75f + 0.5f * Hash(i, f, j, 0), x = (0.2f + 0.5f * Hash(i, f, j, 1)) * (j == 0 ? 1f : -1f);
						float z = -0.4f + 0.8f * Hash(i, f, j, 2), size = 0.75f + 0.5f * Hash(i, f, j, 3);
						Vector3 o = side * x + fwd * z;
						Pop(at + o, (o - fwd).normalized, t * rate, half * size, n.SparkList, c, true);
					}
				} else {
					// HOLD, SLIDE HOLD, DUAL HOLD: back along the rail, 4 units over 29 frames
					Drift(at, -fwd * 4f, t, half, n.SparkList, c);
				}
			}
		}

		static Vector3 RailDir(PlaySession s, int t)
		{
			Vector3 d = s.RailAt(t + 17) - s.RailAt(t - 17);
			return d.sqrMagnitude > 1e-8f ? d.normalized : Vector3.forward;
		}

		/// <summary>Across the rail, level (the rail's own frame's x).</summary>
		static Vector3 Side(Vector3 fwd)
		{
			Vector3 s = Vector3.Cross(Vector3.up, fwd);
			return s.sqrMagnitude > 1e-6f ? s.normalized : Vector3.right;
		}

		/// <summary>The mark's direction for clips 25 / 26 (and 16..19), set as it is judged: 1 the rail's
		/// way turned 45..314 degrees about the view axis, at random; 2 across the rail on screen; else none.</summary>
		static Vector3 Direction(PlaySession s, int i, int kind, int h)
		{
			if (kind != 1 && kind != 2) return Vector3.zero;
			Vector3 axis = ViewAxis(s, h);
			Vector3 travel = s.RailAt(h) - s.RailAt(h - 17);
			if (travel.sqrMagnitude < 1e-8f) travel = RailDir(s, h);
			travel.Normalize();
			if (kind == 1) return (Quaternion.AngleAxis(45f + Mathf.Floor(270f * Hash(i, 0, 0, 7)), axis) * travel).normalized;
			Vector3 v = Vector3.Cross(-travel, axis);
			return v.sqrMagnitude > 1e-8f ? v.normalized : Vector3.zero;
		}

		/// <summary>From the camera's target to its eye at t, normalised.</summary>
		static Vector3 ViewAxis(PlaySession s, int t)
		{
			Ugcc.Core.Camera c = s.Chart.CameraAt(t);
			Vector3 axis = new Vector3(c.EyeX - c.TargetX, c.EyeY - c.TargetY, c.EyeZ - c.TargetZ);
			return axis.sqrMagnitude > 1e-8f ? axis.normalized : Vector3.forward;
		}

		/// <summary>A fixed pseudo-random number in [0, 1) for (mark, frame, spark, which).</summary>
		static float Hash(int a, int b, int c, int d)
		{
			uint h = (uint)a * 0x9E3779B1u ^ (uint)b * 0x85EBCA77u ^ (uint)c * 0xC2B2AE3Du ^ (uint)d * 0x27D4EB2Fu;
			h ^= h >> 15; h *= 0x2C1B3C6Du; h ^= h >> 12; h *= 0x297A2D39u; h ^= h >> 15;
			return (h & 0xFFFFFF) / 16777216f;
		}

		// ---- sprites --------------------------------------------------------------------------------------

		static Color32 Rgba(uint v) { return new Color32((byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v); }

		static Color32 Fade(Color32 c, float a)
		{
			c.a = (byte)Mathf.Clamp(c.a * a * Theme.EffectOpacity + 0.5f, 0f, 255f);
			return c;
		}

		/// <summary>A camera-facing sprite: frame k of the list, half-size `half`, turned `deg` clockwise;
		/// pass 0 alpha-blended, 1 added, 2 added over the marks (the MISS puff).</summary>
		void Sprite(Vector3 c, float half, int list, int k, Color32 color, float deg, int pass)
		{
			Sprite(c, half, FxArt.Uv(list, k), color, deg, pass);
		}

		void Sprite(Vector3 c, float half, Rect t, Color32 color, float deg, int pass)
		{
			if (color.a == 0 || half <= 0f) return;
			float a = deg * Mathf.Deg2Rad, ca = Mathf.Cos(a), sa = Mathf.Sin(a);
			Vector3 rx = (right * ca - up * sa) * half, ry = (up * ca + right * sa) * half;
			int b = pos.Count;
			pos.Add(c - rx - ry); pos.Add(c + rx - ry); pos.Add(c + rx + ry); pos.Add(c - rx + ry);
			for (int i = 0; i < 4; i++) col.Add(color);
			uv.Add(new Vector2(t.xMin, t.yMin)); uv.Add(new Vector2(t.xMax, t.yMin));
			uv.Add(new Vector2(t.xMax, t.yMax)); uv.Add(new Vector2(t.xMin, t.yMax));
			List<int> tri = pass == 0 ? triA : pass == 1 ? triB : triC;
			tri.Add(b); tri.Add(b + 1); tri.Add(b + 2);
			tri.Add(b); tri.Add(b + 2); tri.Add(b + 3);
			Drawn++;
		}

		public void Dispose()
		{
			UnityEngine.Object.Destroy(go);
			UnityEngine.Object.Destroy(mesh);
			UnityEngine.Object.Destroy(matAlpha);
			UnityEngine.Object.Destroy(matAdd);
			UnityEngine.Object.Destroy(matMiss);
			UnityEngine.Object.Destroy(atlas);
		}
	}
}
