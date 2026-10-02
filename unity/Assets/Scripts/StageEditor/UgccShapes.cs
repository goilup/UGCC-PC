// UgccShapes.cs -- UGCC's own simple models for the STAGE tab, so a stage can be
// made with no game data and no 3D files: each is written as an .obj into the
// project's models folder and taken in like any model of the author's
// (StageEditorModels.cs), so the stage carries it and the build checks it.
// Sizes are in the games' units (a mark is about 0.6 across), centred on 0,
// made for the kits: a ring (3 across) goes round the course at their scale 2,
// a frame makes an arch at 3, a pillar stands 6 high beside the course.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;

namespace Ugcc
{
	public static class UgccShapes
	{
		public static readonly string[] Names = { "cube", "pillar", "ring", "sphere", "star", "pyramid", "frame" };

		/// <summary>The shape as an .obj file's text (null: no such shape).</summary>
		public static string Obj(string name)
		{
			Mesh m = new Mesh();
			switch (name) {
			case "cube": m.Box(0.5f, 0.5f, 0.5f); break;
			case "pillar": m.Box(0.25f, 3f, 0.25f); break;
			case "ring": m.Torus(1.5f, 0.12f, 32, 8); break;
			case "sphere": m.Sphere(0.6f, 16, 10); break;
			case "star": m.Star(1f, 0.42f, 0.08f, 5); break;
			case "pyramid": m.Pyramid(0.6f, 0.6f); break;
			case "frame": m.Frame(1.5f, 1.25f, 0.08f); break;
			default: return null;
			}
			return m.ToObj("UGCC shape: " + name);
		}

		sealed class Mesh
		{
			readonly List<Vector3> v = new List<Vector3>();
			readonly List<int[]> f = new List<int[]>();

			int V(float x, float y, float z) { v.Add(new Vector3(x, y, z)); return v.Count; }   // .obj numbers from 1
			void F(params int[] k) { f.Add(k); }

			/// <summary>A box of half-sizes (hx, hy, hz).</summary>
			public void Box(float hx, float hy, float hz)
			{
				int b = v.Count;
				for (int i = 0; i < 8; i++) V((i & 1) != 0 ? hx : -hx, (i & 2) != 0 ? hy : -hy, (i & 4) != 0 ? hz : -hz);
				int[][] q = { new[] { 0, 1, 3, 2 }, new[] { 4, 6, 7, 5 }, new[] { 0, 4, 5, 1 }, new[] { 2, 3, 7, 6 }, new[] { 0, 2, 6, 4 }, new[] { 1, 5, 7, 3 } };
				foreach (int[] s in q) F(b + s[0] + 1, b + s[1] + 1, b + s[2] + 1, b + s[3] + 1);
			}

			/// <summary>A ring lying flat (radius R, tube r).</summary>
			public void Torus(float R, float r, int nu, int nv)
			{
				int b = v.Count;
				for (int i = 0; i < nu; i++)
					for (int j = 0; j < nv; j++) {
						float a = 2f * Mathf.PI * i / nu, c = 2f * Mathf.PI * j / nv, d = R + r * Mathf.Cos(c);
						V(d * Mathf.Cos(a), r * Mathf.Sin(c), d * Mathf.Sin(a));
					}
				for (int i = 0; i < nu; i++)
					for (int j = 0; j < nv; j++) {
						int i1 = (i + 1) % nu, j1 = (j + 1) % nv;
						F(b + i * nv + j + 1, b + i1 * nv + j + 1, b + i1 * nv + j1 + 1, b + i * nv + j1 + 1);
					}
			}

			public void Sphere(float r, int nu, int nv)
			{
				int top = V(0f, r, 0f), bottom = V(0f, -r, 0f), b = v.Count;
				for (int j = 1; j < nv; j++)
					for (int i = 0; i < nu; i++) {
						float lat = Mathf.PI * j / nv, lon = 2f * Mathf.PI * i / nu;
						V(r * Mathf.Sin(lat) * Mathf.Cos(lon), r * Mathf.Cos(lat), r * Mathf.Sin(lat) * Mathf.Sin(lon));
					}
				Func<int, int, int> at = (j, i) => b + (j - 1) * nu + (i % nu) + 1;
				for (int i = 0; i < nu; i++) {
					F(top, at(1, i), at(1, i + 1));
					F(bottom, at(nv - 1, i + 1), at(nv - 1, i));
					for (int j = 1; j + 1 < nv; j++) F(at(j, i), at(j + 1, i), at(j + 1, i + 1), at(j, i + 1));
				}
			}

			/// <summary>A flat star facing the camera (in the x-y plane), `points` arms, half-thickness t.</summary>
			public void Star(float outer, float inner, float t, int points)
			{
				int n = points * 2, cf = V(0f, 0f, t), cb = V(0f, 0f, -t), b = v.Count;
				for (int i = 0; i < n; i++) {
					float a = Mathf.PI * 0.5f + Mathf.PI * i / points, r = (i & 1) == 0 ? outer : inner;
					V(r * Mathf.Cos(a), r * Mathf.Sin(a), t);
					V(r * Mathf.Cos(a), r * Mathf.Sin(a), -t);
				}
				for (int i = 0; i < n; i++) {
					int k = (i + 1) % n;
					int f0 = b + 2 * i + 1, b0 = f0 + 1, f1 = b + 2 * k + 1, b1 = f1 + 1;
					F(cf, f0, f1);
					F(cb, b1, b0);
					F(f0, b0, b1, f1);
				}
			}

			/// <summary>A square pyramid: base half-size h at -h, apex at +height - h.</summary>
			public void Pyramid(float h, float height)
			{
				int apex = V(0f, height, 0f), b = v.Count;
				V(-h, -h, -h); V(h, -h, -h); V(h, -h, h); V(-h, -h, h);
				for (int i = 0; i < 4; i++) F(apex, b + i + 1, b + (i + 1) % 4 + 1);
				F(b + 1, b + 4, b + 3, b + 2);
			}

			/// <summary>A square frame facing the camera: outer and inner half-sizes, half-thickness t.</summary>
			public void Frame(float outer, float inner, float t)
			{
				int b = v.Count;
				float[] xs = { -1, 1, 1, -1 }, ys = { -1, -1, 1, 1 };
				foreach (float z in new[] { t, -t })
					foreach (float s in new[] { outer, inner })
						for (int i = 0; i < 4; i++) V(xs[i] * s, ys[i] * s, z);
				// 0..3 front outer, 4..7 front inner, 8..11 back outer, 12..15 back inner
				Func<int, int> at = k => b + k + 1;
				for (int i = 0; i < 4; i++) {
					int i1 = (i + 1) % 4;
					F(at(i), at(i1), at(4 + i1), at(4 + i));                  // the front
					F(at(8 + i), at(12 + i), at(12 + i1), at(8 + i1));        // the back
					F(at(i), at(8 + i), at(8 + i1), at(i1));                  // the outer side
					F(at(4 + i), at(4 + i1), at(12 + i1), at(12 + i));        // the inner side
				}
			}

			public string ToObj(string comment)
			{
				StringBuilder s = new StringBuilder("# ").Append(comment).Append('\n');
				foreach (Vector3 p in v)
					s.AppendFormat(CultureInfo.InvariantCulture, "v {0:0.#####} {1:0.#####} {2:0.#####}\n", p.x, p.y, p.z);
				foreach (int[] k in f) {
					s.Append('f');
					foreach (int i in k) s.Append(' ').Append(i);
					s.Append('\n');
				}
				return s.ToString();
			}
		}
	}
}
