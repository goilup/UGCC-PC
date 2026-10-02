// Particles.cs -- the stage's spawner track (chart section 5): the sparkles,
// dots and stars that drift through a stage.  The rules are the game's
// (Wai Wai Party 2.12's emitter 0x4a890 and draw 0x4b1d0, read from the code;
// docs/screen-effects.md):
//   * a record spawns from its time on, every f3 beats, until the next record;
//     mode 1 at a random point of the 720 x 1280 frame, mode 2 on a centred
//     grid of pitch d, mode 3 at six points on a circle of radius d; 64 slots;
//   * a particle lives f4 beats; its point is unprojected, with the chart's
//     camera at the middle of its life (a fov-75 perspective, no distance
//     multiplier), onto the plane of the camera's target, and it moves along
//     the world axes at (f0, f1, f2) x the rail's speed there, passing that
//     point at mid-life;
//   * it is a camera-facing sprite, 0.025 world units per texel, added, no
//     depth: effect.dat entry c = 34..38, a 4-frame flipbook of the skin
//     sheet (skin/common/common, uv.dat lists 23..27), faded in over its first
//     beat and out over its last; every live particle shows the CURRENT
//     record's sprite (the game's pools are per record).
// Here the spawns are worked out once, in time order, from the records (a
// hash in place of rand()), so the particles are the same at any frame rate
// and after a pause.
using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;
using Ugcc.Core;

namespace Ugcc
{
	public sealed class Particles : IDisposable
	{
		const int Slots = 64;
		const float FrameW = 720f, FrameH = 1280f, TexelWorld = 0.025f, FrameMs = 1000f / 60f;
		const float Brightness = 0.92f;             // the stage target's dimming (StageRenderer)

		struct Spawn
		{
			public float T, Life;                   // ms
			public float Sx, Sy;                    // the frame point (720 x 1280, y down)
			public int Record;
			public Color Rgba;
			public bool Ready;                      // anchor / velocity worked out
			public Vector3 Anchor, Vel;             // world; per ms
		}

		// the sprites: uv.dat lists 23..27 (the same in every skin), 1x texels on the 512 x 512 sheet
		static readonly int[][] RectX = { new[] { 8, 40, 72, 104 }, new[] { 136, 168, 200, 232 }, new[] { 260, 292, 324, 356 }, new[] { 392, 424, 456, 488 }, new[] { 4, 36, 68, 100 } };
		static readonly int[] RectY = { 328, 328, 324, 320, 356 }, RectW = { 16, 16, 24, 16, 24 }, RectH = { 16, 16, 24, 32, 24 };

		readonly Spawner[] rec;
		readonly Spawn[] spawns;
		readonly float maxLife;
		readonly PlaySession play;
		readonly float distScale;
		readonly Texture2D sheet;
		readonly Material mat;
		readonly Mesh mesh;
		readonly List<Vector3> pos = new List<Vector3>(1024);
		readonly List<Color> col = new List<Color>(1024);
		readonly List<Vector2> uv = new List<Vector2>(1024);
		readonly List<int> tri = new List<int>(1536);
		public int Drawn;

		public int Count { get { return spawns.Length; } }

		public Particles(Game game, Stage stage, PlaySession p)
		{
			play = p;
			rec = stage.Spawners();
			distScale = p.Chart.Info.CamDistScale > 0f ? p.Chart.Info.CamDistScale : 1f;
			spawns = Plan(out maxLife);
			if (spawns.Length == 0) return;
			sheet = LoadSheet(game);
			if (sheet == null) return;
			mat = new Material(Resources.Load<Shader>("UgccParticle")) { mainTexture = sheet };
			mesh = new Mesh { name = "stage particles", indexFormat = IndexFormat.UInt32 };
			mesh.MarkDynamic();
		}

		/// <summary>A beat's length at t (60000 / the BPM, as the game computes mspb).</summary>
		float BeatMsAt(float t)
		{
			float bpm = play.Chart.BpmAt((int)t);
			return bpm > 0f ? 60000f / bpm : 500f;
		}

		static Texture2D LoadSheet(Game game)
		{
			string[] names = { "skin/common/common_big.png", "skin/common/common_big.bntx", "skin/common/common.png", "skin/common/common.bntx" };
			foreach (string n in names) {
				string path = game.Find(n);
				if (string.IsNullOrEmpty(path)) continue;
				try {
					if (path.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) {
						Texture2D t = new Texture2D(2, 2, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear };
						if (t.LoadImage(File.ReadAllBytes(path), false)) return t;
						UnityEngine.Object.Destroy(t);
					} else {
						Texture2D t = Jackets.LoadImage(path);
						if (t != null) return t;
					}
				} catch (Exception e) {
					Debug.LogWarning("particles: " + path + ": " + e.Message);
				}
			}
			return OwnSheet();                                     // no game's sheet (no game data): UGCC's
		}

		/// <summary>UGCC's own sprites where the game's sheet has its lists (the same places, so the same
		/// uv): a soft dot, a four-point star, a ring, a streak, an eight-point sparkle; white, each of the
		/// four frames a little smaller.</summary>
		static Texture2D OwnSheet()
		{
			const int S = 512;
			Color32[] px = new Color32[S * S];
			for (int res = 0; res < RectX.Length; res++)
				for (int f = 0; f < 4; f++) {
					int w = RectW[res], h = RectH[res];
					float size = 1f - 0.12f * f;
					for (int y = 0; y < h; y++)
						for (int x = 0; x < w; x++) {
							float dx = ((x + 0.5f) / w * 2f - 1f) / size, dy = ((y + 0.5f) / h * 2f - 1f) / size;
							byte a = (byte)(Mathf.Clamp01(OwnShape(res, dx, dy)) * 255f);
							px[(S - 1 - (RectY[res] + y)) * S + RectX[res][f] + x] = new Color32(255, 255, 255, a);
						}
				}
			Texture2D t = new Texture2D(S, S, TextureFormat.RGBA32, true) { name = "UGCC particles", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear };
			t.SetPixels32(px);
			t.Apply(true, true);
			return t;
		}

		/// <summary>0 below e0, 1 above e1, smooth between (GLSL's smoothstep).</summary>
		static float Edge(float e0, float e1, float x) { float t = Mathf.Clamp01((x - e0) / (e1 - e0)); return t * t * (3f - 2f * t); }

		/// <summary>A sprite's opacity at (x, y) in -1..1.</summary>
		static float OwnShape(int res, float x, float y)
		{
			float r = Mathf.Sqrt(x * x + y * y);
			switch (res) {
			case 0: return 1f - Edge(0.2f, 1f, r);
			case 1: {
				float arms = 1f - Edge(0f, 1f, Mathf.Min(Mathf.Abs(x), Mathf.Abs(y)) * 6f);
				return arms * (1f - Edge(0.5f, 1f, r)) + 1f - Edge(0f, 0.35f, r);
			}
			case 2: return 1f - Edge(0f, 0.25f, Mathf.Abs(r - 0.65f));
			case 3: return (1f - Edge(0.15f, 0.6f, Mathf.Abs(x))) * (1f - Edge(0.5f, 1f, Mathf.Abs(y)));
			default: {
				float spike = Mathf.Pow(Mathf.Abs(Mathf.Cos(Mathf.Atan2(y, x) * 4f)), 8f);
				return 1f - Edge(0f, 1f, r / (0.35f + 0.65f * spike));
			}
			}
		}

		// ---- the spawns, in time order ----------------------------------------------------------

		static uint Hash(uint a, uint b, uint c)
		{
			unchecked {
				uint h = a * 0x9E3779B1u ^ b * 0x85EBCA77u ^ c * 0xC2B2AE3Du;
				h ^= h >> 15; h *= 0x2C1B3C6Du; h ^= h >> 12; h *= 0x297A2D39u; h ^= h >> 15;
				return h;
			}
		}

		Spawn[] Plan(out float longest)
		{
			List<Spawn> list = new List<Spawn>();
			float[] slotEnd = new float[Slots];
			for (int k = 0; k < Slots; k++) slotEnd[k] = float.NegativeInfinity;
			longest = 0f;
			for (int r = 0; r < rec.Length; r++) {
				Spawner s = rec[r];
				if (s.Mode < 1 || s.Mode > 3 || !(s.EveryBeats > 0f) || !(s.LifeBeats > 0f)) continue;
				float end = r + 1 < rec.Length ? rec[r + 1].TimeMs : play.Chart.Info.EndMs + 1000f;
				float period = s.EveryBeats * BeatMsAt(s.TimeMs);
				if (period < 1f) period = 1f;
				for (int k = 0; ; k++) {
					float t = s.TimeMs + k * period;
					if (t >= end || k > 200000) break;
					float life = s.LifeBeats * BeatMsAt(t);
					longest = Mathf.Max(longest, life);
					foreach (Vector2 pt in Points(s, r, k)) {
						int slot = -1;
						for (int q = 0; q < Slots; q++) if (slotEnd[q] <= t) { slot = q; break; }
						if (slot < 0) break;                   // the slots are full: the rest of this spawn is dropped
						slotEnd[slot] = t + life;
						list.Add(new Spawn { T = t, Life = life, Sx = pt.x, Sy = pt.y, Record = r, Rgba = new Color(s.R, s.G, s.B, s.Alpha) });
					}
				}
			}
			list.Sort((a, b) => a.T.CompareTo(b.T));
			return list.ToArray();
		}

		/// <summary>The frame points of one spawn (720 x 1280, y down).</summary>
		static IEnumerable<Vector2> Points(Spawner s, int r, int k)
		{
			float cx = FrameW * 0.5f, cy = FrameH * 0.5f, d = s.Arc;
			if (s.Mode == 1) {
				yield return new Vector2(Hash((uint)r, (uint)k, 1u) % 720u, Hash((uint)r, (uint)k, 2u) % 1280u);
			} else if (s.Mode == 3) {
				for (int i = 0; i < 6; i++) {
					float a = i * 60f * Mathf.Deg2Rad;
					yield return new Vector2(cx + d * Mathf.Cos(a), cy + d * Mathf.Sin(a));
				}
			} else if (s.Mode == 2 && d > 0f) {
				int nx = (int)Mathf.Floor(cx / d) + 1, ny = (int)Mathf.Floor(cy / d) + 1;
				for (int m = -ny; m <= ny; m++)
					for (int j = -nx; j <= nx; j++) yield return new Vector2(cx + j * d, cy + m * d);
			}
		}

		// ---- per frame -----------------------------------------------------------------------------

		/// <summary>The live particles at tMs, drawn camera-facing with `view`.</summary>
		public void Record(CommandBuffer cb, int tMs, Matrix4x4 view)
		{
			Drawn = 0;
			if (mesh == null || spawns.Length == 0) return;
			int cur = -1;
			for (int r = 0; r < rec.Length; r++) if (rec[r].TimeMs <= tMs) cur = r; else break;
			if (cur < 0) return;
			int res = rec[cur].Res - 34;
			if (res < 0 || res > 4) return;
			float mspb = BeatMsAt(tMs);
			Vector3 right = new Vector3(view.m00, view.m01, view.m02), up = new Vector3(view.m10, view.m11, view.m12);
			float hw = RectW[res] * TexelWorld * 0.5f, hh = RectH[res] * TexelWorld * 0.5f;
			pos.Clear(); col.Clear(); uv.Clear(); tri.Clear();
			// the first spawn that can still be alive
			int lo = 0, hi = spawns.Length;
			while (lo < hi) { int mid = (lo + hi) >> 1; if (spawns[mid].T < tMs - maxLife) lo = mid + 1; else hi = mid; }
			for (int i = lo; i < spawns.Length && spawns[i].T <= tMs; i++) {
				float age = tMs - spawns[i].T, left = spawns[i].Life - age;
				if (left < 0f) continue;
				if (!spawns[i].Ready) Prepare(ref spawns[i]);
				Spawn s = spawns[i];
				Vector3 c = s.Anchor + s.Vel * (tMs - (s.T + s.Life * 0.5f));
				int f = (int)(age / FrameMs), te = res == 4 ? f : f % 8, frame = Mathf.Min(te / 2, 3);
				float a = s.Rgba.a * (left < mspb ? left / mspb : age <= mspb ? age / mspb : 1f);
				Color k = new Color(s.Rgba.r * Brightness, s.Rgba.g * Brightness, s.Rgba.b * Brightness, a);
				float u0 = RectX[res][frame] / 512f, u1 = (RectX[res][frame] + RectW[res]) / 512f;
				float vTop = 1f - RectY[res] / 512f, vBot = 1f - (RectY[res] + RectH[res]) / 512f;
				int b = pos.Count;
				pos.Add(c - right * hw + up * hh); uv.Add(new Vector2(u0, vTop));
				pos.Add(c + right * hw + up * hh); uv.Add(new Vector2(u1, vTop));
				pos.Add(c + right * hw - up * hh); uv.Add(new Vector2(u1, vBot));
				pos.Add(c - right * hw - up * hh); uv.Add(new Vector2(u0, vBot));
				for (int q = 0; q < 4; q++) col.Add(k);
				tri.Add(b); tri.Add(b + 1); tri.Add(b + 2);
				tri.Add(b); tri.Add(b + 2); tri.Add(b + 3);
				Drawn++;
			}
			if (Drawn == 0) return;
			mesh.Clear();
			mesh.SetVertices(pos);
			mesh.SetColors(col);
			mesh.SetUVs(0, uv);
			mesh.SetTriangles(tri, 0, false);
			mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 1.0e6f);
			cb.DrawMesh(mesh, Matrix4x4.identity, mat, 0, 0);
		}

		/// <summary>A particle's anchor (its frame point on the camera target's plane at mid-life) and velocity.</summary>
		void Prepare(ref Spawn s)
		{
			float tm = s.T + s.Life * 0.5f;
			Ugcc.Core.Camera cc = play.Chart.CameraAt((int)tm);
			Vector3 target = new Vector3(cc.TargetX, cc.TargetY, cc.TargetZ);
			Vector3 eye = target + (new Vector3(cc.EyeX, cc.EyeY, cc.EyeZ) - target) / distScale;   // without the song's multiplier
			Vector3 f = (target - eye);
			float dist = f.magnitude;
			if (dist < 1e-4f) { s.Anchor = target; s.Ready = true; return; }
			f /= dist;
			Vector3 r = Vector3.Cross(f, new Vector3(cc.UpX, cc.UpY, cc.UpZ)).normalized, u = Vector3.Cross(r, f);
			float tanH = Mathf.Tan(37.5f * Mathf.Deg2Rad), tanW = tanH * FrameW / FrameH;
			float nx = s.Sx / (FrameW * 0.5f) - 1f, ny = 1f - s.Sy / (FrameH * 0.5f);
			s.Anchor = eye + f * dist + r * (nx * dist * tanW) + u * (ny * dist * tanH);
			float t0 = Mathf.Max(tm - FrameMs, 0f);
			float speed = (play.RailAt((int)(t0 + FrameMs)) - play.RailAt((int)t0)).magnitude / FrameMs;   // units per ms
			Spawner src = rec[s.Record];
			s.Vel = new Vector3(src.DriftX, src.DriftY, src.DriftZ) * speed;
			s.Ready = true;
		}

		public void Dispose()
		{
			if (mesh != null) UnityEngine.Object.Destroy(mesh);
			if (mat != null) UnityEngine.Object.Destroy(mat);
			if (sheet != null) UnityEngine.Object.Destroy(sheet);
		}
	}
}
