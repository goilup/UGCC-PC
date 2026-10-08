// FeverEffect.cs -- the arcade's FEVER / TRANCE shell (game.decrypted.exe 0x6450f0, read from the code;
// docs/screen-effects.md 4): from the moment the chain reaches 10 (FEVER) or 100 (TRANCE) until it breaks,
// 21 coloured streaks wheel round a shell that grows out of the rider over a second and a half and drifts to
// 10 units in front of the camera over three:
//   * t = the games' 60 Hz frames since the tier began (0x5cfa17), nothing on its first frame; here t is
//     fractional, so the shell turns smoothly at any frame rate;
//   * the centre C = rail(now) (1 - k) + (eye + 10 x the view's direction) k, k = min(t / 180, 1);
//   * the points: a fixed generator (seed 555, r = r x 1103515245 + 12345, a value (r >> 23) - 256) gives 160
//     candidates in the 512 cube; those with 50176 <= |p|^2 < 65536 are kept (21), each coloured by three
//     more draws (r >> 24);
//   * M(t) = a scale of s(t) = (32400 - (180 - min(t, 90))^2) / 512000, then a turn of 4t degrees about
//     normalize(0, 0.02t, 1); a streak runs from M(t - 2) p (its tail) to M(t) p (its head), in the camera's
//     axes (x right, y up, z towards the viewer) about C, reaching w past either end and w to either side
//     (w 0.3, TRANCE 0.6);
//   * the pictures: common's comet (texels 128..192 x 480..512 of the 512 sheet), TRANCE common2's three
//     sparkles (256..320 x 96..128), the head at the streak's head; the vertex colour the point's at alpha
//     160, added, no depth, no fog, over every effect of the marks.
// UGCC draws its own comet and sparkles in their place without the game's pictures.
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using Ugcc.Core;
using CoreCamera = Ugcc.Core.Camera;

namespace Ugcc
{
	public sealed class FeverEffect : IDisposable
	{
		const float FrameMs = 1000f / 60f;
		const byte Alpha = 160;

		static readonly Vector3[] points;
		static readonly Color32[] colors;

		/// <summary>The shell's points (21) and their colours, as the game makes them every frame.</summary>
		static FeverEffect()
		{
			List<Vector3> p = new List<Vector3>();
			List<Color32> c = new List<Color32>();
			uint r = 555;
			Func<int> next = () => { r = unchecked(r * 1103515245u + 12345u); return (int)(r >> 23) - 256; };
			for (int i = 0; i < 160; i++) {
				int x = next(), y = next(), z = next(), d = x * x + y * y + z * z;
				if (d < 50176 || d >= 65536) continue;
				next(); byte cr = (byte)(r >> 24);
				next(); byte cg = (byte)(r >> 24);
				next(); byte cb = (byte)(r >> 24);
				p.Add(new Vector3(x, y, z));
				c.Add(new Color32(cr, cg, cb, Alpha));
			}
			points = p.ToArray();
			colors = c.ToArray();
		}

		public static int PointCount { get { return points.Length; } }

		readonly GameObject go;
		readonly Mesh mesh;
		readonly Material matFever, matTrance;
		readonly Texture2D sheetFever, sheetTrance;
		readonly Rect uvFever, uvTrance;                     // the pictures' rects in uv (0 at the bottom)
		readonly List<Vector3> pos = new List<Vector3>(256);
		readonly List<Color32> col = new List<Color32>(256);
		readonly List<Vector2> uv = new List<Vector2>(256);
		readonly List<int> triF = new List<int>(256), triT = new List<int>(256);
		public int Drawn;

		/// <summary>The shell over the play (`layer`): the game's pictures when `gamePictures` and the game has its
		/// sheets, else UGCC's own.</summary>
		public FeverEffect(Game game, int layer, bool gamePictures)
		{
			Texture2D f = gamePictures ? Particles.LoadSheet(game, "common") : null;
			Texture2D t = gamePictures ? Particles.LoadSheet(game, "common2") : null;
			if (f != null) { sheetFever = f; uvFever = Rect.MinMaxRect(0.25f, 0f, 0.375f, 0.0625f); }
			else { sheetFever = OwnPicture(false); uvFever = new Rect(0f, 0f, 1f, 1f); }
			if (t != null) { sheetTrance = t; uvTrance = Rect.MinMaxRect(0.5f, 0.75f, 0.625f, 0.8125f); }
			else { sheetTrance = OwnPicture(true); uvTrance = new Rect(0f, 0f, 1f, 1f); }
			Shader sh = Resources.Load<Shader>("UgccParticle");
			// over the marks and every effect of theirs (the playfield's 2997..3002), under the HUD
			matFever = new Material(sh) { mainTexture = sheetFever, renderQueue = 3003 };
			matTrance = new Material(sh) { mainTexture = sheetTrance, renderQueue = 3003 };
			go = new GameObject("Fever");
			go.layer = layer;
			mesh = new Mesh { name = "fever", indexFormat = IndexFormat.UInt32 };
			mesh.MarkDynamic();
			go.AddComponent<MeshFilter>().sharedMesh = mesh;
			MeshRenderer mr = go.AddComponent<MeshRenderer>();
			mr.sharedMaterials = new[] { matFever, matTrance };
			mr.shadowCastingMode = ShadowCastingMode.Off;
			mr.receiveShadows = false;
			mr.lightProbeUsage = LightProbeUsage.Off;
			mr.reflectionProbeUsage = ReflectionProbeUsage.Off;
		}

		/// <summary>UGCC's pictures (64 x 32, white): a comet, its head at the right; or three sparkles growing to the right.</summary>
		static Texture2D OwnPicture(bool sparkles)
		{
			const int W = 64, H = 32;
			Color32[] px = new Color32[W * H];
			for (int y = 0; y < H; y++)
				for (int x = 0; x < W; x++) {
					float fx = x + 0.5f, fy = y + 0.5f - H * 0.5f, a;
					if (sparkles) {
						a = 0f;
						float[] cx = { 12f, 31f, 51f }, rr = { 6f, 8.5f, 11f };
						for (int k = 0; k < 3; k++) {
							float dx = Mathf.Abs(fx - cx[k]) / rr[k], dy = Mathf.Abs(fy) / rr[k];
							float star = 1f - Mathf.Clamp01(Mathf.Min(dx + dy * 6f, dy + dx * 6f));       // four thin points
							float core = 1f - Mathf.Clamp01(Mathf.Sqrt(dx * dx + dy * dy) * 2.2f);
							a = Mathf.Max(a, Mathf.Max(star, core));
						}
					} else {
						const float headX = 50f, headR = 8f;
						float dHead = Mathf.Sqrt((fx - headX) * (fx - headX) + fy * fy) / headR;
						float head = 1f - Mathf.Clamp01((dHead - 0.55f) / 0.45f);
						float along = Mathf.Clamp01(fx / headX), half = 1f + 6f * along;     // the tail: thin and faint at the left
						float tail = fx < headX ? along * along * (1f - Mathf.Clamp01((Mathf.Abs(fy) - half * 0.5f) / (half * 0.5f))) : 0f;
						a = Mathf.Max(head, tail);
					}
					px[y * W + x] = new Color32(255, 255, 255, (byte)(Mathf.Clamp01(a) * 255f));
				}
			Texture2D t = new Texture2D(W, H, TextureFormat.RGBA32, true) { name = sparkles ? "UGCC trance" : "UGCC fever", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear };
			t.SetPixels32(px);
			t.Apply(true, true);
			return t;
		}

		/// <summary>s(t): the shell's scale, 0 at its start and 0.0475 from a second and a half on.</summary>
		static float Scale(float t) { float m = 180f - Mathf.Min(t, 90f); return (32400f - m * m) / 512000f; }

		/// <summary>M(t) p: scaled, then turned 4t degrees about normalize(0, 0.02t, 1) (the right-hand rule).</summary>
		static Vector3 Shell(Vector3 p, float t)
		{
			Vector3 v = p * Scale(t);
			Vector3 axis = new Vector3(0f, 0.02f * t, 1f).normalized;
			float a = 4f * t * Mathf.Deg2Rad, c = Mathf.Cos(a), s = Mathf.Sin(a);
			return v * c + Vector3.Cross(axis, v) * s + axis * (Vector3.Dot(axis, v) * (1f - c));
		}

		/// <summary>Rebuild the shell for the play's frame, seen with `cam` / `view` (the play camera's).</summary>
		public void Build(PlaySession s, CoreCamera cam, Matrix4x4 view)
		{
			Drawn = 0;
			pos.Clear(); col.Clear(); uv.Clear(); triF.Clear(); triT.Clear();
			int tier = s.TierNow;
			float t = tier > 0 && !double.IsNaN(s.Tier.Born) ? (float)((s.NowSeconds - s.Tier.Born) * 1000.0 / FrameMs) : 0f;
			if (t >= 1f) {
				bool trance = tier >= 2;
				float w = trance ? 0.6f : 0.3f;
				Rect r = trance ? uvTrance : uvFever;
				List<int> tri = trance ? triT : triF;
				Vector3 eye = new Vector3(cam.EyeX, cam.EyeY, cam.EyeZ), dir = new Vector3(cam.TargetX, cam.TargetY, cam.TargetZ) - eye;
				dir = dir.sqrMagnitude > 1e-12f ? dir.normalized : Vector3.forward;
				float k = Mathf.Min(t / 180f, 1f);
				Vector3 centre = s.RailAt(s.NowMs) * (1f - k) + (eye + dir * 10f) * k;
				Vector3 right = new Vector3(view.m00, view.m01, view.m02), up = new Vector3(view.m10, view.m11, view.m12), back = new Vector3(view.m20, view.m21, view.m22);
				for (int i = 0; i < points.Length; i++) {
					Vector3 a = Shell(points[i], t), b = Shell(points[i], t - 2f);
					Vector2 d = new Vector2(a.x - b.x, a.y - b.y);
					d = d.sqrMagnitude > 1e-12f ? d.normalized * w : new Vector2(w, 0f);
					Vector3 c0 = new Vector3(b.x - d.x + d.y, b.y - d.y - d.x, b.z), c1 = new Vector3(a.x + d.x + d.y, a.y + d.y - d.x, a.z);
					Vector3 c2 = new Vector3(a.x + d.x - d.y, a.y + d.y + d.x, a.z), c3 = new Vector3(b.x - d.x - d.y, b.y - d.y + d.x, b.z);
					int v = pos.Count;
					pos.Add(centre + right * c0.x + up * c0.y + back * c0.z);
					pos.Add(centre + right * c1.x + up * c1.y + back * c1.z);
					pos.Add(centre + right * c2.x + up * c2.y + back * c2.z);
					pos.Add(centre + right * c3.x + up * c3.y + back * c3.z);
					// the game's v runs down the sheet, ours up: its v0 is our yMax
					uv.Add(new Vector2(r.xMin, r.yMax)); uv.Add(new Vector2(r.xMax, r.yMax));
					uv.Add(new Vector2(r.xMax, r.yMin)); uv.Add(new Vector2(r.xMin, r.yMin));
					for (int q = 0; q < 4; q++) col.Add(colors[i]);
					tri.Add(v); tri.Add(v + 1); tri.Add(v + 2);
					tri.Add(v + 2); tri.Add(v + 3); tri.Add(v);
					Drawn++;
				}
			}
			mesh.Clear();
			mesh.subMeshCount = 2;
			mesh.SetVertices(pos);
			mesh.SetColors(col);
			mesh.SetUVs(0, uv);
			mesh.SetTriangles(triF, 0, false);
			mesh.SetTriangles(triT, 1, false);
			mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 1.0e6f);
		}

		public void Dispose()
		{
			UnityEngine.Object.Destroy(go);
			UnityEngine.Object.Destroy(mesh);
			UnityEngine.Object.Destroy(matFever);
			UnityEngine.Object.Destroy(matTrance);
			UnityEngine.Object.Destroy(sheetFever);
			UnityEngine.Object.Destroy(sheetTrance);
		}
	}
}
