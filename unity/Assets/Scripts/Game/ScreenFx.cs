// ScreenFx.cs -- the chart's screen effects (section 6, chart-sections.md 7):
// the core says which effect shows now and in what colour (its one-beat
// fades applied); this draws it, recorded into the stage's command buffer
// right after the background, where the game draws it (0x6d440: after the
// section-8 gradient, before the stage models, the way and the marks).
//
// The drawers are transcriptions of the game's (Wai Wai Party 2.12's
// dispatcher 0x7cd80 and its handlers, read from the code; the specs are in
// docs/screen-effects.md).  They draw in the arcade's 720 x 1280 portrait
// frame, y down, centred on (360, 640); here that frame is laid over the
// play viewport at its centre, one frame pixel = min(viewport w, h) / 720
// of ours (every screen mode keeps the frame's width).  Each is a pure
// function of the time, the beat and the colour: no state between frames.
// The game draws them alpha-blended (its default blend state 3).
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using Ugcc.Core;

namespace Ugcc
{
	public sealed class ScreenFx : IDisposable
	{
		/// <summary>What a drawer needs of the frame.</summary>
		public struct View
		{
			public float W, H;             // the play viewport, pixels
			public float FlipX, FlipY;     // -1: mirrored (MIRROR, REVERSE: the play field's 2D layer too); 0 is taken as 1
			public Vector2 RailDir;        // kind 3: the rail's travel over the last half beat, view space (x right, y up), unit; zero = none
			public float TMs;              // the song time, whole ms
			public float BeatMs;           // a beat's length
			public float BeatPhase;        // where t is in its beat, 0..1
		}

		readonly Mesh mesh;
		readonly Material mat, addMat;
		readonly List<Vector3> pos = new List<Vector3>(4096);
		readonly List<Color> col = new List<Color>(4096);
		readonly List<int> tri = new List<int>(8192), triAdd = new List<int>(2048);
		bool additive;                      // the next triangles go to the additive layer (kind 6)
		View v;
		float scale;                        // our pixels per frame pixel
		public int LastKind;

		public ScreenFx()
		{
			mesh = new Mesh { name = "screen fx", indexFormat = IndexFormat.UInt32 };
			mesh.MarkDynamic();
			mat = new Material(Resources.Load<Shader>("UgccScreenFx"));
			mat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
			mat.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
			addMat = new Material(Resources.Load<Shader>("UgccScreenFx"));
			addMat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
			addMat.SetFloat("_DstBlend", (float)BlendMode.One);
		}

		/// <summary>Build and record the effect of `env` (nothing when none shows).</summary>
		public void Record(CommandBuffer cb, StageEnv env, View view)
		{
			LastKind = env.FxKind;
			if (env.FxKind <= 0 || view.W < 1f || view.H < 1f) return;
			v = view;
			scale = Mathf.Min(v.W, v.H) / 720f;
			pos.Clear(); col.Clear(); tri.Clear(); triAdd.Clear();
			additive = false;
			Color c = new Color(env.FxR, env.FxG, env.FxB, 1f);
			int a255 = Mathf.Clamp((int)(env.FxA * 255f + 0.5f), 0, 255);
			switch (env.FxKind) {
			case 1: Spokes(c, a255); break;
			case 2: Bands(c, a255); break;
			case 3: Spectrum(c, a255); break;
			case 4: Rings(c, a255); break;
			case 5: Rays(c, a255); break;
			case 6: Wheel(env, a255); break;
			case 7: Arcs(c, a255); break;
			default: return;
			}
			if (pos.Count == 0) return;
			mesh.Clear();
			mesh.subMeshCount = 2;
			mesh.SetVertices(pos);
			mesh.SetColors(col);
			mesh.SetTriangles(tri, 0, false);
			mesh.SetTriangles(triAdd, 1, false);
			mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 10f);
			if (tri.Count > 0) cb.DrawMesh(mesh, Matrix4x4.identity, mat, 0, 0);
			if (triAdd.Count > 0) cb.DrawMesh(mesh, Matrix4x4.identity, addMat, 1, 0);
		}

		// ---- building: points in frame pixels relative to the centre (x right, y DOWN) ------------

		Vector3 Clip(Vector2 g)
		{
			// frame offset -> viewport pixels (y up) -> clip space
			float x = g.x * scale, y = -g.y * scale;
			if (v.FlipX < 0f) x = -x;
			if (v.FlipY < 0f) y = -y;
			return new Vector3(x / v.W * 2f, y / v.H * 2f, 0f);
		}

		void Tri(Vector2 a, Vector2 b, Vector2 c, Color ca, Color cb2, Color cc)
		{
			int i = pos.Count;
			pos.Add(Clip(a)); pos.Add(Clip(b)); pos.Add(Clip(c));
			col.Add(ca); col.Add(cb2); col.Add(cc);
			List<int> t = additive ? triAdd : tri;
			t.Add(i); t.Add(i + 1); t.Add(i + 2);
		}

		static Color A(Color c, float alpha) { c.a = alpha; return c; }

		/// <summary>The game's LCG, L(x) = x * 1103515245 + 12345 (mod 2^32).</summary>
		static uint L(uint x) { unchecked { return x * 1103515245u + 12345u; } }

		/// <summary>The kinds' seeded value: n itself when n % 8 == 0, else L applied n % 8 times to n rounded down to 8.</summary>
		static uint Seed(uint n)
		{
			uint x = n & ~7u;
			for (uint k = n & 7u; k > 0; k--) x = L(x);
			return x;
		}

		int Frame60 { get { return (int)(v.TMs * 60f / 1000f); } }

		// ---- kind 1 (0x80870): radial spokes --------------------------------------------------------
		// 16 rings of bars, one generation born at the centre every 4 frames (66.7 ms) and moving
		// out 12.5 px a frame; a generation's bar count from the beat's sine and a hash; each bar
		// 10 x 50 px, clear at its inner end, the event alpha at its outer end, mirrored.

		void Spokes(Color c, int a255)
		{
			const float S = 12.5f;
			int f = Frame60, q = f >> 2, ph = f & 3;
			Color cOut = A(c, a255 / 255f), cIn = A(c, 0f);
			for (int i = 0; i < 16; i++) {
				int n = q - i;
				uint x = Seed((uint)n);
				int k = (int)(Mathf.Sin(n * 418.87894f / v.BeatMs) * (x >> 27));
				float r0 = 4 * i + ph, r1 = r0 + 4;
				for (int j = Math.Max(1 - k, -4); j < Math.Min(k, 4); j++) {
					float ang = (0.5f * n + (j & 15)) * 6.283184f * 0.0625f;
					for (int m = 0; m < 2; m++) {
						float th = ang + m * 3.141592f, sn = Mathf.Sin(th), cs = Mathf.Cos(th);
						Vector2 pa = new Vector2(r0 * cs + 0.4f * sn, r0 * sn - 0.4f * cs) * S;
						Vector2 pb = new Vector2(r0 * cs - 0.4f * sn, r0 * sn + 0.4f * cs) * S;
						Vector2 pc = new Vector2(r1 * cs - 0.4f * sn, r1 * sn + 0.4f * cs) * S;
						Vector2 pd = new Vector2(r1 * cs + 0.4f * sn, r1 * sn - 0.4f * cs) * S;
						Tri(pa, pb, pc, cIn, cIn, cOut);
						Tri(pc, pd, pa, cOut, cOut, cIn);
					}
				}
			}
		}

		// ---- kind 2 (0x80cb0): expanding bands -----------------------------------------------------
		// 8 bands between 16-gons 100 px apart, expanding 25 px a frame; each ring's 16 sector alphas
		// from the LCG, scaled by its generation's place in the beat; the innermost ring clear.

		void Bands(Color c, int a255)
		{
			const float S = 25f;
			int f = Frame60, q = f >> 2, ph = f & 3;
			Vector2[,] P = new Vector2[9, 17];
			for (int k = 0; k <= 16; k++) {
				float th = (k & 15) * 6.283184f * 0.0625f, cs = Mathf.Cos(th), sn = Mathf.Sin(th);
				for (int j = 0; j <= 8; j++) {
					float r = j < 8 ? ph + 4 * j : ph + 32;
					P[j, k] = new Vector2(cs * r, sn * r) * S;
				}
			}
			float[,] al = new float[9, 17];
			for (int m = 0; m <= 8; m++) {
				uint g = (uint)(q - m);
				int amp = (int)((Mathf.Sin((float)g * 418.87894f / v.BeatMs) * 0.5f + 0.5f) * a255);
				uint x = g;
				for (int k = 0; k < 16; k++) {
					x = L(x);
					al[m, k] = (m == 0 ? 0 : (((int)(x >> 24) * amp) >> 8)) / 255f;
				}
				al[m, 16] = al[m, 0];
			}
			for (int j = 0; j < 8; j++)
				for (int k = 0; k < 16; k++) {
					Tri(P[j, k], P[j, k + 1], P[j + 1, k + 1], A(c, al[j, k]), A(c, al[j, k + 1]), A(c, al[j + 1, k + 1]));
					Tri(P[j + 1, k + 1], P[j + 1, k], P[j, k], A(c, al[j + 1, k + 1]), A(c, al[j + 1, k]), A(c, al[j, k]));
				}
		}

		// ---- kind 3 (0x81490): the spectrum along the rail --------------------------------------------
		// 32 bars, 50 px each, a 1600 px band through the frame's centre along the rail's on-screen
		// travel; bar i's half-width from generation n = frame - i: the beat's sine x a hash x the
		// beat's decay; alpha from the centre line out to clear at the tips.  (Here the band is
		// continued past 32 bars when the view is wider than the frame's diagonal reach.)

		void Spectrum(Color c, int a255)
		{
			Vector2 d = v.RailDir;
			if (d.sqrMagnitude < 1e-12f) return;
			d.Normalize();
			Vector2 ax = new Vector2(-d.x, d.y), cr = new Vector2(d.y, d.x);   // frame pixels, y down
			float omf = 1f - v.BeatPhase;
			int n0 = Frame60;
			float reach = 0.5f * Mathf.Sqrt(v.W * v.W + v.H * v.H) / scale;
			int iLo = Math.Min(0, (int)Math.Floor((800f - reach) / 50f) - 1), iHi = Math.Max(31, (int)Math.Ceiling((800f + reach) / 50f));
			Color mid = A(c, a255 / 255f), tip = A(c, 0f);
			for (int i = iLo; i <= iHi; i++) {
				int n = n0 - i;
				float h = (Mathf.Sin(n * 104.71973f / v.BeatMs) + 1f) * ((Seed((uint)n) >> 24) + 128) * omf;
				float w = 0.75f * h;
				if (w < 0.5f) continue;
				float s0 = 50f * i - 800f, s1 = s0 + 50f;
				Vector2 a0 = ax * s0, a1 = ax * s1;
				Tri(a0 - cr * w, a0, a1, tip, mid, mid);
				Tri(a1, a1 - cr * w, a0 - cr * w, mid, tip, tip);
				Tri(a0, a0 + cr * w, a1 + cr * w, mid, tip, tip);
				Tri(a1 + cr * w, a1, a0, tip, mid, mid);
			}
		}

		// ---- kind 4 (0x816f0): rings on the beat ---------------------------------------------------
		// three 14 px rings 56 px apart expanding 224 px over the beat (hard outside, soft inside)
		// over a fixed 256 px glow, all fading with a quarter cosine through the beat.

		void Rings(Color c, int a255)
		{
			float fb = v.BeatPhase;
			float alpha = (int)(a255 * Mathf.Sin((1f - fb) * Mathf.PI * 0.5f)) / 255f;
			if (alpha <= 0f) return;
			float b = 224f * fb;
			Annulus(b, b + 14f, alpha, c);
			Annulus(b + 56f, b + 70f, alpha, c);
			Annulus(b + 112f, b + 126f, alpha, c);
			Annulus(256f, 0f, alpha, c);                 // the glow: clear at 256 px, the alpha at the centre
		}

		void Annulus(float rIn, float rOut, float alpha, Color c)
		{
			Color ci = A(c, 0f), co = A(c, alpha);
			for (int k = 0; k < 32; k++) {
				float t0 = k * 2f * Mathf.PI / 32f, t1 = (k + 1) * 2f * Mathf.PI / 32f;
				Vector2 u0 = new Vector2(Mathf.Cos(t0), Mathf.Sin(t0)), u1 = new Vector2(Mathf.Cos(t1), Mathf.Sin(t1));
				Tri(u0 * rIn, u1 * rIn, u1 * rOut, ci, ci, co);
				Tri(u1 * rOut, u0 * rOut, u0 * rIn, co, co, ci);
			}
		}

		// ---- kind 5 (0x81c50): 32 tapered rays -----------------------------------------------------
		// a ring of spokes turning 10 deg/s; each spoke fades in from 60 to 120 px, holds to
		// 120 + 0.9375 L, fades out 60 px further; L re-drawn from the LCG every frame, longest on
		// the beat.  Alpha-blended.

		static Vector2 Rot(Vector2 p, float cs, float sn) { return new Vector2(p.x * cs - p.y * sn, p.x * sn + p.y * cs); }

		void Rays(Color c, int a255)
		{
			float bp = 1f - v.BeatPhase;
			float rot = v.TMs * 0.01f * Mathf.Deg2Rad, rc = Mathf.Cos(rot), rs = Mathf.Sin(rot);
			Color cc = A(c, a255 / 255f), c0 = A(c, 0f);
			uint seed = (uint)(int)(v.TMs * 60f / 1000f);
			for (int i = 0; i < 32; i++) {
				seed = L(seed);
				int len = (int)((seed >> 24) * bp) & ~15;
				float r1 = 0.625f * len + 80f, r2 = 0.625f * len + 120f, w1 = 0.046875f * len + 9f, w2 = 0.046875f * len + 13.5f;
				float ang = i * 2f * Mathf.PI / 32f, s = Mathf.Sin(ang), k = Mathf.Cos(ang);
				Vector2 q40 = Rot(Q(40f, 4.5f, k, s), rc, rs), p40 = Rot(P(40f, 4.5f, k, s), rc, rs);
				Vector2 p80 = Rot(P(80f, 9f, k, s), rc, rs), q80 = Rot(Q(80f, 9f, k, s), rc, rs);
				Vector2 pr1 = Rot(P(r1, w1, k, s), rc, rs), qr1 = Rot(Q(r1, w1, k, s), rc, rs);
				Vector2 pr2 = Rot(P(r2, w2, k, s), rc, rs), qr2 = Rot(Q(r2, w2, k, s), rc, rs);
				Tri(q40, p40, p80, c0, c0, cc); Tri(p80, q80, q40, cc, cc, c0);
				Tri(q80, p80, pr1, cc, cc, cc); Tri(pr1, qr1, q80, cc, cc, cc);
				Tri(qr1, pr1, pr2, cc, cc, c0); Tri(pr2, qr2, qr1, c0, c0, cc);
			}
		}

		static Vector2 P(float r, float w, float c, float s) { return new Vector2(1.5f * r * c - w * s, 1.5f * r * s + w * c); }
		static Vector2 Q(float r, float w, float c, float s) { return new Vector2(1.5f * r * c + w * s, 1.5f * r * s - w * c); }

		// ---- kind 6 (0x82060): the colour wheel and the white glow ---------------------------------
		// additive: 32 sectors out to 800 px whose colours are a 1D fractal noise (midpoint
		// displacement over the LCG, keyed every 64 frames and blended between keys) tinted toward
		// the event colour and scaled by its alpha; an octagonal white glow halving every 30 px.

		static int TDiv(int a, int b) { return a / b; }          // C division, toward zero (as C#)

		void Wheel(StageEnv env, int a)
		{
			additive = true;
			int F = (int)(v.TMs * 60f / 1000f), F0 = F & ~63, w = (F & 63) * 4;
			uint sA = (uint)F0, sB = (uint)(F0 + 64);
			int[,] n = new int[33, 3];
			Func<int> draw = () => { sA = L(sA); sB = L(sB); return (int)(sA >> 24) * (256 - w) + (int)(sB >> 24) * w; };
			for (int s = 0; s < 32; s += 8) for (int ch = 0; ch < 3; ch++) n[s, ch] = (draw() >> 8) - 64;
			for (int ch = 0; ch < 3; ch++) n[32, ch] = n[0, ch];
			for (int s = 4; s < 32; s += 8) for (int ch = 0; ch < 3; ch++)
				n[s, ch] = ((n[s - 4, ch] + n[s + 4, ch]) >> 1) + TDiv(((draw() >> 5) & 0x1ff8) - 1024, 4);
			for (int s = 2; s < 32; s += 4) for (int ch = 0; ch < 3; ch++)
				n[s, ch] = ((n[s - 2, ch] + n[s + 2, ch]) >> 1) + (draw() >> 8) - 128;
			for (int s = 1; s < 32; s += 2) for (int ch = 0; ch < 3; ch++)
				n[s, ch] = ((n[s - 1, ch] + n[s + 1, ch]) >> 1) + TDiv(((draw() >> 7) & 0x7fe) - 256, 4);
			int R = (int)(env.FxR * 255f + 0.5f), G = (int)(env.FxG * 255f + 0.5f), B = (int)(env.FxB * 255f + 0.5f);
			int[] K = { R, G, B };
			Color[] cw = new Color[33];
			for (int s = 0; s <= 32; s++) {
				int avg = TDiv(n[s, 0] + n[s, 1] + n[s, 2], 3);
				float[] o = new float[3];
				for (int ch = 0; ch < 3; ch++) {
					int x1 = TDiv(avg * K[ch], 256) + TDiv(n[s, ch], 4);
					o[ch] = Mathf.Clamp((x1 * a) >> 8, 0, 255) / 255f;
				}
				cw[s] = new Color(o[0], o[1], o[2], 1f);
			}
			Vector2[] p1 = new Vector2[33], p2 = new Vector2[33];
			for (int i = 0; i <= 32; i++) {
				float ang = (i & 31) * 6.2831841f * 0.03125f;
				Vector2 u = new Vector2(Mathf.Cos(ang), Mathf.Sin(ang));
				p1[i] = u * 200f;
				p2[i] = u * 800f;
			}
			for (int k = 0; k < 32; k++) {
				Tri(Vector2.zero, p1[k + 1], p1[k], cw[k], cw[k + 1], cw[k]);        // the inner fan (centre, col[k])
				Tri(p1[k], p1[k + 1], p2[k + 1], cw[k], cw[k + 1], cw[k + 1]);
				Tri(p2[k + 1], p2[k], p1[k], cw[k + 1], cw[k], cw[k]);
			}
			// the glow: 8 rings x 8 segments, white, alpha a >> j
			for (int j = 0; j < 8; j++) {
				float ra = 30f * j, rb = 30f * (j + 1);
				Color ca = new Color(1f, 1f, 1f, (a >> j) / 255f), cb2 = new Color(1f, 1f, 1f, (j + 1 < 8 ? (a >> (j + 1)) : 0) / 255f);
				for (int k = 0; k < 8; k++) {
					float t0 = k * 6.2831841f * 0.125f, t1 = ((k + 1) & 7) * 6.2831841f * 0.125f;
					Vector2 u0 = new Vector2(Mathf.Cos(t0), Mathf.Sin(t0)), u1 = new Vector2(Mathf.Cos(t1), Mathf.Sin(t1));
					if (j > 0) Tri(u0 * ra, u1 * ra, u1 * rb, ca, ca, cb2);
					Tri(u1 * rb, u0 * rb, u0 * ra, cb2, cb2, ca);
				}
			}
			additive = false;
		}

		// ---- kind 7 (0x82f30): spinning arcs and rings --------------------------------------------
		// four arcs (radius 50 / 90 / 160 / 200, 25 px wide) turning 60 deg/s, two with a faster
		// second arc; three thin rings and a fourth shrinking from 220 px to 0 over each beat.  The
		// game's arc helper builds 2(n + 1) strip vertices and draws only the first n + 1, so an arc
		// shows under half of its span with its alpha ramping to about half: kept as drawn.

		void Arcs(Color c, int a255)
		{
			float bp = 1f - v.BeatPhase;
			int a1 = (int)((bp * 0.5f + 0.5f) * a255), a2 = (int)(a1 * 0.5f);
			float frames = v.TMs / 1000f * 60f;
			float[] PHASE = { 100f, 225f, 305f, 445f }, RADIUS = { 50f, 90f, 160f, 200f }, SPEED = { 1.45f, 1.55f, 1.5f, 1.35f };
			for (int i = 0; i < 4; i++) {
				Arc(c, a1, (frames + PHASE[i]) * Mathf.Deg2Rad, RADIUS[i], Mathf.PI);
				if (i == 1 || i == 3) Arc(c, a1, (PHASE[i] + 90f + frames * SPEED[i]) * Mathf.Deg2Rad, RADIUS[i], Mathf.PI * 0.5f);
			}
			Color cr = A(c, a2 / 255f);
			Ring(70f, 3f, cr);
			Ring(140f, 3f, cr);
			Ring(220f, 3f, cr);
			Ring(220f * bp, 3f, cr);
		}

		/// <summary>The game's BoldCircleArc (0x12b90) with n = 20, width 25, fade on, as drawn: the first 21 strip vertices.</summary>
		void Arc(Color c, int a1, float rot, float r, float span)
		{
			const int n = 20;
			float rc = Mathf.Cos(rot), rs = Mathf.Sin(rot), step = span / n, rout = r + 12.5f, rin = r - 12.5f;
			Vector2[] sv = new Vector2[n + 1];
			Color[] sc = new Color[n + 1];
			float ang = 0f;
			for (int k = 1, m = 0; m <= n; k++) {
				Color ck = A(c, (int)(a1 * k / (float)(n + 1)) / 255f);
				Vector2 u = new Vector2(Mathf.Cos(ang), Mathf.Sin(ang));
				sv[m] = Rot(u * rout, rc, rs); sc[m] = ck; m++;
				if (m <= n) { sv[m] = Rot(u * rin, rc, rs); sc[m] = ck; m++; }
				ang += step;
			}
			for (int m = 0; m + 2 <= n; m++) Tri(sv[m], sv[m + 1], sv[m + 2], sc[m], sc[m + 1], sc[m + 2]);
		}

		/// <summary>The game's BoldCircle (0x12a30) with n = 40: a full ring r +- width / 2.</summary>
		void Ring(float r, float width, Color c)
		{
			const int n = 40;
			float rin = r - width * 0.5f, rout = r + width * 0.5f;
			for (int k = 0; k < n; k++) {
				float t0 = -k * 2f * Mathf.PI / n, t1 = -(k + 1) * 2f * Mathf.PI / n;
				Vector2 u0 = new Vector2(Mathf.Cos(t0), Mathf.Sin(t0)), u1 = new Vector2(Mathf.Cos(t1), Mathf.Sin(t1));
				Tri(u0 * rin, u0 * rout, u1 * rin, c, c, c);
				Tri(u0 * rout, u1 * rout, u1 * rin, c, c, c);
			}
		}

		public void Dispose()
		{
			UnityEngine.Object.Destroy(mesh);
			UnityEngine.Object.Destroy(mat);
			UnityEngine.Object.Destroy(addMat);
		}
	}
}
