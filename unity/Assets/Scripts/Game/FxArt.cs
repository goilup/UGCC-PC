// FxArt.cs -- the hit effects' sprites: nine lists of four frames each (the
// games' uv.dat lists 13..21), in one atlas laid out as the games' effect
// sheet (skin/<dir>/img.dat, 512 x 1024: lists 14..21) with a row under it
// for list 13 (the MISS puff, which the games keep on skin/common) and one
// for the four judgement flares at the rider (skin/common list 0 rects 11,
// 8, 9, 10: MISS, GOOD, COOL, GREAT; docs/hit-effects.md 6).
//
// Where the pictures come from (docs/hit-effects.md):
//   * the game's own: the sheet of the song's effect skin (BASIC, FLOWER ...;
//     or the one the player picked) and skin/common, read from the player's
//     game folder as it ships;
//   * UGCC's: drawn here from shape functions, in the manner of the BASIC
//     skin (concentric rings, a gear ring, dotted rings, sparkles) but none
//     of its pictures; a UGCC skin's effects/<name>.png (a strip of 4
//     frames, left to right) replaces a list.
// Anything the game's folder does not have is UGCC's.  Stored premultiplied
// (the UgccSprite shader).
using System;
using System.IO;
using System.Text;
using UnityEngine;
using Ugcc.Core;

namespace Ugcc
{
	public static class FxArt
	{
		public const int W = 512, H = 1184, SheetW = 512, SheetH = 1024, CommonW = 512, CommonH = 512;
		public const int First = 13, Count = 9;                 // lists 13..21

		/// <summary>A skin's effects/<name>.png for each list, 13..21.</summary>
		public static readonly string[] FileNames = { "miss", "rings", "big_rings", "gear", "dots", "hold_spark", "streak", "scratch_spark", "beat_spark" };

		// each list's four frames in the atlas (top-down pixels) and its size in the games' texels
		static readonly int[][] FX = {
			new[] { 0, 64, 128, 192 }, new[] { 0, 128, 256, 384 }, new[] { 0, 256, 0, 256 }, new[] { 0, 128, 256, 384 }, new[] { 0, 128, 256, 384 },
			new[] { 0, 64, 128, 192 }, new[] { 256, 320, 384, 448 }, new[] { 0, 64, 128, 192 }, new[] { 256, 320, 384, 448 }
		};
		static readonly int[][] FY = {
			new[] { 1024, 1024, 1024, 1024 }, new[] { 512, 512, 512, 512 }, new[] { 0, 0, 256, 256 }, new[] { 640, 640, 640, 640 }, new[] { 768, 768, 768, 768 },
			new[] { 896, 896, 896, 896 }, new[] { 896, 896, 896, 896 }, new[] { 960, 960, 960, 960 }, new[] { 960, 960, 960, 960 }
		};
		static readonly int[] Cell = { 64, 128, 256, 128, 128, 64, 64, 64, 64 };
		static readonly int[] TexelSize = { 32, 128, 256, 128, 128, 64, 64, 64, 64 };

		// the judgement flares (0 MISS, 1 GOOD, 2 COOL, 3 GREAT): their cells in the atlas, their size in texels,
		// and where the games keep them on skin/common (list 0 rects 11, 8, 9, 10)
		public static readonly string[] FlareNames = { "flare_miss", "flare_good", "flare_cool", "flare_great" };
		static readonly int[] FlX = { 288, 0, 96, 192 }, FlCell = { 64, 96, 96, 96 }, FlTexels = { 32, 96, 96, 96 };
		const int FlY = 1088;
		static readonly int[] FlSrcX = { 224, 16, 144, 272 }, FlSrcY = { 480, 16, 16, 16 };

		static Color32[] basePx;                                  // UGCC's drawn lists (straight alpha, bottom row first)

		/// <summary>The list's size in the games' texels (its world size is this x the texel's).</summary>
		public static float Texels(int list) { return list >= First && list < First + Count ? TexelSize[list - First] : 64; }

		/// <summary>A judgement flare's size in the games' texels (MISS 32, the others 96).</summary>
		public static float FlareTexels(int k) { return FlTexels[Mathf.Clamp(k, 0, 3)]; }

		/// <summary>A judgement flare (0 MISS, 1 GOOD, 2 COOL, 3 GREAT) in the atlas, as UVs.</summary>
		public static Rect FlareUv(int k)
		{
			k = Mathf.Clamp(k, 0, 3);
			float h = 0.5f, s = FlCell[k];
			return new Rect((FlX[k] + h) / W, 1f - (FlY + s - h) / H, (s - 2 * h) / W, (s - 2 * h) / H);
		}

		/// <summary>Frame k of the list in the atlas, as UVs (half a texel in).</summary>
		public static Rect Uv(int list, int k)
		{
			int i = Mathf.Clamp(list - First, 0, Count - 1);
			k &= 3;
			float h = 0.5f;
			float x = FX[i][k], yTop = FY[i][k], s = Cell[i];
			return new Rect((x + h) / W, 1f - (yTop + s - h) / H, (s - 2 * h) / W, (s - 2 * h) / H);
		}

		// ---- the atlas for a play -------------------------------------------------------------------

		/// <summary>A new atlas (the caller destroys it): the game's pictures of effect skin `skinId`
		/// when gameArt, else UGCC's with the current skin's effects/*.png.  `source` says which.</summary>
		public static Texture2D Build(Game game, int skinId, bool gameArt, out string source)
		{
			if (basePx == null) Draw();
			Color32[] px = (Color32[])basePx.Clone();
			source = "UGCC's";
			if (gameArt && game != null) {
				string sheet = game.FxSkinSheet(skinId), name = game.FxSkinName(skinId);
				int w, h;
				Color32[] src = LoadPixels(sheet, out w, out h);
				if (src != null) {
					for (int i = 1; i < Count; i++) CopyList(px, i, src, w, h, SheetW, SheetH, FX[i], FY[i], Cell[i]);
					source = (name.Length > 0 ? name : "skin " + skinId) + " (the game's)";
				} else if (sheet.Length > 0) {
					source = "UGCC's (the game's " + name + " sheet could not be read)";
				}
				foreach (string n in new[] { "skin/common/common_big.png", "skin/common/common.png", "skin/common/common_big.bntx", "skin/common/common.bntx" }) {
					src = LoadPixels(game.Find(n), out w, out h);
					if (src == null) continue;
					int[] cx = { 0, 32, 64, 96 }, cy = { 480, 480, 480, 480 };
					CopyList(px, 0, src, w, h, CommonW, CommonH, cx, cy, 32);
					for (int k = 0; k < 4; k++) CopyRect(px, FlX[k], FlY, FlCell[k], src, w, h, CommonW, CommonH, FlSrcX[k], FlSrcY[k], FlTexels[k]);
					break;
				}
			} else {
				for (int i = 0; i < Count; i++) {
					Texture2D t = Skin.Current.Image("effects/" + FileNames[i] + ".png");
					if (t == null) continue;
					int s = Cell[i];
					for (int k = 0; k < 4; k++)
						for (int y = 0; y < s; y++)
							for (int x = 0; x < s; x++) {
								Color c = t.GetPixelBilinear((k + (x + 0.5f) / s) / 4f, (y + 0.5f) / s);
								px[Index(FX[i][k] + x, FY[i][k] + s - 1 - y)] = c;
							}
					source = "the skin's (" + Skin.Current.Name + ")";
				}
				for (int k = 0; k < 4; k++) {
					Texture2D t = Skin.Current.Image("effects/" + FlareNames[k] + ".png");
					if (t == null) continue;
					int s = FlCell[k];
					for (int y = 0; y < s; y++)
						for (int x = 0; x < s; x++)
							px[Index(FlX[k] + x, FlY + s - 1 - y)] = t.GetPixelBilinear((x + 0.5f) / s, (y + 0.5f) / s);
				}
			}
			for (int i = 0; i < px.Length; i++) {
				Color32 c = px[i];
				px[i] = new Color32((byte)(c.r * c.a / 255), (byte)(c.g * c.a / 255), (byte)(c.b * c.a / 255), c.a);
			}
			Texture2D tex = new Texture2D(W, H, TextureFormat.RGBA32, true, true) {
				name = "UGCC hit effects", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear, anisoLevel = 2
			};
			tex.SetPixels32(px);
			tex.Apply(true, true);
			return tex;
		}

		/// <summary>The atlas index of top-down pixel (x, yTop).</summary>
		static int Index(int x, int yTop) { return (H - 1 - yTop) * W + x; }

		/// <summary>Copy a list's four frames from a source sheet (bottom row first, w x h pixels,
		/// nominally nw x nh: its rects are in those units) into atlas list i.</summary>
		static void CopyList(Color32[] px, int i, Color32[] src, int w, int h, int nw, int nh, int[] sx, int[] sy, int ss)
		{
			for (int k = 0; k < 4; k++) CopyRect(px, FX[i][k], FY[i][k], Cell[i], src, w, h, nw, nh, sx[k], sy[k], ss);
		}

		/// <summary>Copy a source rect (sx, sy, ss x ss, in the sheet's nominal nw x nh units) into the atlas cell
		/// (dx, dy top-down, s x s).</summary>
		static void CopyRect(Color32[] px, int dx, int dy, int s, Color32[] src, int w, int h, int nw, int nh, int sx, int sy, int ss)
		{
			float fx = (float)w / nw, fy = (float)h / nh;
			for (int y = 0; y < s; y++)
				for (int x = 0; x < s; x++) {
					float u = (sx + (x + 0.5f) * ss / s) * fx - 0.5f, v = (sy + (y + 0.5f) * ss / s) * fy - 0.5f;
					px[Index(dx + x, dy + y)] = Sample(src, w, h, u, v);
				}
		}

		/// <summary>Bilinear sample of a bottom-row-first image at top-down pixel coordinates.</summary>
		static Color32 Sample(Color32[] src, int w, int h, float u, float v)
		{
			u = Mathf.Clamp(u, 0f, w - 1); v = Mathf.Clamp(v, 0f, h - 1);
			int x0 = (int)u, y0 = (int)v, x1 = Math.Min(x0 + 1, w - 1), y1 = Math.Min(y0 + 1, h - 1);
			float a = u - x0, b = v - y0;
			Color32 p00 = src[(h - 1 - y0) * w + x0], p10 = src[(h - 1 - y0) * w + x1], p01 = src[(h - 1 - y1) * w + x0], p11 = src[(h - 1 - y1) * w + x1];
			// weights on premultiplied colour, so transparent texels do not bleed their colour
			float w00 = (1 - a) * (1 - b) * p00.a, w10 = a * (1 - b) * p10.a, w01 = (1 - a) * b * p01.a, w11 = a * b * p11.a, ws = w00 + w10 + w01 + w11;
			float al = (1 - a) * (1 - b) * p00.a + a * (1 - b) * p10.a + (1 - a) * b * p01.a + a * b * p11.a;
			if (ws <= 0f) return new Color32(0, 0, 0, 0);
			return new Color32((byte)((p00.r * w00 + p10.r * w10 + p01.r * w01 + p11.r * w11) / ws), (byte)((p00.g * w00 + p10.g * w10 + p01.g * w01 + p11.g * w11) / ws),
			                   (byte)((p00.b * w00 + p10.b * w10 + p01.b * w01 + p11.b * w11) / ws), (byte)(al + 0.5f));
		}

		/// <summary>A picture's pixels (bottom row first): a PNG, a DDS / BNTX, or a skin's img.dat
		/// holding either; null when there is none.</summary>
		static Color32[] LoadPixels(string path, out int w, out int h)
		{
			w = h = 0;
			if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
			try {
				byte[] png = PngIn(path);
				if (png != null) {
					Texture2D t = new Texture2D(2, 2, TextureFormat.RGBA32, false);
					Color32[] px = null;
					if (t.LoadImage(png, false)) { px = t.GetPixels32(); w = t.width; h = t.height; }
					UnityEngine.Object.Destroy(t);
					return px;
				}
				byte[] b = ImageDecoder.Load(path, true, out w, out h);
				if (b == null) return null;
				Color32[] c = new Color32[w * h];
				for (int i = 0; i < c.Length; i++) c[i] = new Color32(b[4 * i], b[4 * i + 1], b[4 * i + 2], b[4 * i + 3]);
				return c;
			} catch (Exception e) {
				Debug.LogWarning("hit effects: " + path + ": " + e.Message);
				return null;
			}
		}

		/// <summary>The PNG a file is or holds (a skin's img.dat: u32 size, u16 n, n + 1 offsets; the
		/// picture is its last entry), or null.</summary>
		static byte[] PngIn(string path)
		{
			byte[] d = File.ReadAllBytes(path);
			if (d.Length >= 8 && d[0] == 0x89 && d[1] == 'P' && d[2] == 'N' && d[3] == 'G') return d;
			if (d.Length < 10) return null;
			int size = (d[0] << 24) | (d[1] << 16) | (d[2] << 8) | d[3], n = (d[4] << 8) | d[5];
			if (size != d.Length || n < 1 || n > 16 || 6 + 4 * (n + 1) > d.Length) return null;
			int from = 0, to = 0, prev = 6 + 4 * (n + 1);
			for (int i = 0; i <= n; i++) {
				int q = 6 + 4 * i, o = (d[q] << 24) | (d[q + 1] << 16) | (d[q + 2] << 8) | d[q + 3];
				if (o < prev || o > size) return null;
				if (i > 0 && o > prev) { from = prev; to = o; }
				prev = o;
			}
			if (to - from < 8 || d[from] != 0x89 || d[from + 1] != 'P') return null;
			byte[] png = new byte[to - from];
			Buffer.BlockCopy(d, from, png, 0, png.Length);
			return png;
		}

		// ---- UGCC's own lists -------------------------------------------------------------------------

		static float Cov(float d, float px) { return Mathf.Clamp01(0.5f - d / px); }
		static float Ring(float r, float c, float hw, float px) { return Cov(Mathf.Abs(r - c) - hw, px); }
		static float Glow(float r, float s) { return Mathf.Exp(-(r * r) / (s * s)); }

		static Color Over(Color dst, Color c, float a)
		{
			a = Mathf.Clamp01(a) * c.a;
			float oa = a + dst.a * (1f - a);
			if (oa <= 0f) return new Color(0, 0, 0, 0);
			return new Color((c.r * a + dst.r * dst.a * (1f - a)) / oa, (c.g * a + dst.g * dst.a * (1f - a)) / oa, (c.b * a + dst.b * dst.a * (1f - a)) / oa, oa);
		}

		/// <summary>A sparkle: four thin arms tapering from the centre, and a soft core.</summary>
		static float Sparkle(float x, float y, float len, float hw, float px)
		{
			float ax = Mathf.Abs(x), ay = Mathf.Abs(y);
			float h = Cov(ay - hw * Mathf.Max(0f, 1f - ax / len), px) * (ax < len ? 1f : 0f);
			float v = Cov(ax - hw * Mathf.Max(0f, 1f - ay / len), px) * (ay < len ? 1f : 0f);
			return Mathf.Max(h, v);
		}

		static readonly Color White = new Color(1f, 1f, 1f, 1f);

		/// <summary>List `list`'s frame k at (x, y) in [-1, 1]^2 (y up), straight alpha.</summary>
		static Color Paint(int list, int k, float x, float y, float px)
		{
			float r = Mathf.Sqrt(x * x + y * y), ang = Mathf.Atan2(x, y);
			Color o = new Color(0, 0, 0, 0);
			switch (list) {
			case 13: {                                          // the MISS puff: a grey ring round a dot, growing into a disc
				Color grey = new Color(0.62f, 0.63f, 0.68f, 0.9f);
				if (k < 3) {
					o = Over(o, grey, Ring(r, 0.42f + 0.12f * k, 0.07f + 0.05f * k, px));
					o = Over(o, grey, Cov(r - (0.14f + 0.08f * k), px));
				} else {
					o = Over(o, new Color(0.62f, 0.63f, 0.68f, 0.6f), Cov(r - 0.78f, px));
					o = Over(o, grey, Ring(r, 0.72f, 0.06f, px));
				}
				break;
			}
			case 14: {                                          // concentric rings, white inside to orange, spreading
				int n = 2 + Math.Min(k, 2);
				float outer = 0.42f + 0.17f * k, hw = k < 3 ? 0.022f + 0.012f * k : 0.042f;
				for (int j = 0; j < n; j++) {
					float f = n > 1 ? j / (float)(n - 1) : 1f;
					Color c = Color.Lerp(White, k < 3 ? new Color(1f, 0.58f, 0.16f) : new Color(1f, 0.36f, 0.1f), Mathf.Clamp01(f + 0.25f * k));
					o = Over(o, c, Ring(r, outer * (j + 1) / n, hw, px));
				}
				o = Over(o, new Color(1f, 0.8f, 0.5f, 0.35f), Glow(r, 0.2f + 0.1f * k) * (1f - k / 3.5f));
				break;
			}
			case 15: {                                          // the big one: rainbow rings to the cell's edge
				Color[] cs = { new Color(1f, 0.6f, 0.12f), new Color(1f, 0.25f, 0.8f), new Color(0.25f, 0.5f, 1f), new Color(0.35f, 1f, 0.45f) };
				float scale = 0.52f + 0.155f * k;
				for (int j = 0; j < 4; j++) o = Over(o, cs[j], Ring(r, (0.22f + 0.24f * j) * scale, 0.028f + 0.012f * k, px));
				break;
			}
			case 16: {                                          // a cyan gear ring whose blocks fly outward
				Color cyan = new Color(0.3f, 0.95f, 1f);
				float c = 0.34f + 0.12f * k, seg = ang / (2f * Mathf.PI) * 12f;
				float gap = Mathf.Abs(seg - Mathf.Round(seg));          // 0 at a block's middle, 0.5 between
				o = Over(o, cyan, Ring(r, c, 0.07f, px) * Cov(gap - 0.3f, px * 6f / Mathf.Max(0.2f, r)));
				if (k > 0) {
					float c2 = c + 0.14f + 0.1f * k, seg2 = seg + 0.5f, gap2 = Mathf.Abs(seg2 - Mathf.Round(seg2));
					o = Over(o, new Color(cyan.r, cyan.g, cyan.b, 1f - 0.25f * k), Ring(r, c2, 0.04f, px) * Cov(gap2 - 0.18f, px * 6f / Mathf.Max(0.2f, r)));
				}
				break;
			}
			case 17: {                                          // a small magenta ring of dots, spreading
				Color mag = new Color(1f, 0.3f, 0.88f);
				float c = 0.24f + 0.19f * k, dr = 0.075f - 0.008f * k;
				for (int j = 0; j < 12; j++) {
					float a = j * Mathf.PI / 6f, dx = x - Mathf.Sin(a) * c, dy = y - Mathf.Cos(a) * c;
					o = Over(o, mag, Cov(Mathf.Sqrt(dx * dx + dy * dy) - dr, px));
				}
				o = Over(o, new Color(1f, 0.55f, 0.95f, 0.5f), Ring(r, c, 0.012f, px));
				break;
			}
			case 18: {                                          // a white sparkle, twinkling
				float[] len = { 0.55f, 0.95f, 0.8f, 0.5f };
				o = Over(o, new Color(0.7f, 0.85f, 1f, 0.8f), Glow(r, 0.22f * len[k]));
				o = Over(o, White, Sparkle(x, y, len[k], 0.11f, px));
				break;
			}
			case 19: {                                          // an upright streak, yellow to magenta
				float[] len = { 0.5f, 0.9f, 0.95f, 0.7f };
				float hw = 0.1f * Mathf.Max(0f, 1f - (y * y) / (len[k] * len[k]));
				Color c = Color.Lerp(new Color(1f, 0.3f, 0.85f), new Color(1f, 0.95f, 0.3f), (y / len[k] + 1f) * 0.5f);
				o = Over(o, c, Cov(Mathf.Abs(x) - hw, px) * (Mathf.Abs(y) < len[k] ? 1f : 0f));
				break;
			}
			case 20: {                                          // a yellow four-point star flash
				float[] len = { 0.5f, 0.95f, 0.8f, 0.5f };
				o = Over(o, new Color(1f, 0.85f, 0.25f, 0.8f), Glow(r, 0.3f * len[k]));
				o = Over(o, new Color(1f, 0.92f, 0.35f), Sparkle(x, y, len[k], 0.22f, px));
				o = Over(o, White, Cov(r - 0.08f * len[k], px));
				break;
			}
			case 21: {                                          // an orange glow bursting into a white star
				float[] glow = { 0.35f, 0.5f, 0.4f, 0.25f }, len = { 0f, 0.55f, 0.95f, 0.7f };
				o = Over(o, new Color(1f, 0.55f, 0.15f, 0.9f), Glow(r, glow[k]));
				if (len[k] > 0f) o = Over(o, White, Sparkle(x, y, len[k], 0.16f, px) * (k == 3 ? 0.7f : 1f));
				break;
			}
			}
			return o;
		}

		/// <summary>UGCC's judgement flare k (0 MISS, 1 GOOD, 2 COOL, 3 GREAT) at (x, y) in [-1, 1]^2, straight alpha:
		/// a soft white disc; a thin green four-point star; a purple glow with short rays; an orange starburst
		/// (a yellow core, fine rays and a long cross) -- the manner of the games' own.</summary>
		static Color Flare(int k, float x, float y, float px)
		{
			float r = Mathf.Sqrt(x * x + y * y), ang = Mathf.Atan2(y, x);
			Color o = new Color(0, 0, 0, 0);
			switch (k) {
			case 0:
				o = Over(o, White, Mathf.Pow(Mathf.Clamp01(1f - r), 1.5f));
				break;
			case 1:
				o = Over(o, new Color(0f, 1f, 0.67f, 0.5f), Glow(r, 0.25f));
				o = Over(o, new Color(0.3f, 1f, 0.8f, 0.5f), Sparkle(x, y, 0.95f, 0.05f, px));
				break;
			case 2: {
				float rays = Mathf.Pow(Mathf.Abs(Mathf.Cos(ang * 6f)), 12f) * Mathf.Clamp01(1f - r / 0.7f);
				o = Over(o, new Color(0.7f, 0.37f, 0.85f, 0.9f), Glow(r, 0.4f));
				o = Over(o, new Color(0.85f, 0.55f, 1f, 0.8f), rays);
				break;
			}
			default: {
				float fine = Mathf.Pow(Mathf.Abs(Mathf.Cos(ang * 12f + 0.3f * Mathf.Sin(ang * 5f))), 30f) * Mathf.Clamp01(1f - r) * 0.8f;
				o = Over(o, new Color(1f, 0.72f, 0f, 0.8f), Glow(r, 0.3f));
				o = Over(o, new Color(1f, 0.75f, 0.1f, 0.9f), fine);
				o = Over(o, new Color(1f, 0.85f, 0.2f), Sparkle(x, y, 1f, 0.06f, px));
				o = Over(o, new Color(1f, 1f, 0.2f), Glow(r, 0.14f));
				break;
			}
			}
			return o;
		}

		static void Draw()
		{
			Color32[] px = new Color32[W * H];
			for (int k = 0; k < 4; k++) {
				int s = FlCell[k];
				float step = 2f / s;
				for (int y = 0; y < s; y++)
					for (int x = 0; x < s; x++)
						px[Index(FlX[k] + x, FlY + s - 1 - y)] = Flare(k, (x + 0.5f) * step - 1f, (y + 0.5f) * step - 1f, step);
			}
			for (int i = 0; i < Count; i++) {
				int s = Cell[i];
				float step = 2f / s;
				for (int k = 0; k < 4; k++)
					for (int y = 0; y < s; y++)
						for (int x = 0; x < s; x++) {
							// y from the cell's bottom (up), as NoteArt's shapes
							Color c = Paint(First + i, k, (x + 0.5f) * step - 1f, (y + 0.5f) * step - 1f, step);
							px[Index(FX[i][k] + x, FY[i][k] + s - 1 - y)] = c;
						}
			}
			basePx = px;
		}

		/// <summary>UGCC's lists as a skin's effects/*.png (a strip of 4 frames each, straight alpha).</summary>
		public static void Export(string dir)
		{
			if (basePx == null) Draw();
			Directory.CreateDirectory(dir);
			for (int i = 0; i < Count; i++) {
				int s = Cell[i];
				Color32[] strip = new Color32[4 * s * s];
				for (int k = 0; k < 4; k++)
					for (int y = 0; y < s; y++)
						for (int x = 0; x < s; x++)
							strip[y * 4 * s + k * s + x] = basePx[Index(FX[i][k] + x, FY[i][k] + s - 1 - y)];
				Texture2D t = new Texture2D(4 * s, s, TextureFormat.RGBA32, false);
				t.SetPixels32(strip);
				t.Apply();
				File.WriteAllBytes(Path.Combine(dir, FileNames[i] + ".png"), t.EncodeToPNG());
				UnityEngine.Object.Destroy(t);
			}
			for (int k = 0; k < 4; k++) {
				int s = FlCell[k];
				Color32[] cell = new Color32[s * s];
				for (int y = 0; y < s; y++)
					for (int x = 0; x < s; x++)
						cell[y * s + x] = basePx[Index(FlX[k] + x, FlY + s - 1 - y)];
				Texture2D t = new Texture2D(s, s, TextureFormat.RGBA32, false);
				t.SetPixels32(cell);
				t.Apply();
				File.WriteAllBytes(Path.Combine(dir, FlareNames[k] + ".png"), t.EncodeToPNG());
				UnityEngine.Object.Destroy(t);
			}
		}
	}
}
