// DotFont.cs -- the LED lettering of the play screen (GREAT, CHAIN, FEVER,
// TRANCE, SCORE, AD-LIB ...), in the style of the arcade's dot-matrix words:
// a 5 x 7 pixel font of UGCC's own, drawn at start-up into an atlas in two
// styles -- Dots (every pixel a 2 x 2 group of round dots) and Blocks (every
// pixel a solid square, for digits) -- and drawn with IMGUI, one quad per
// character, optionally with a glow and a colour per character.
using System.Collections.Generic;
using UnityEngine;

namespace Ugcc
{
	public static class DotFont
	{
		public enum Style { Dots, Blocks }

		const int Cols = 16, CellW = 72, CellH = 84;
		static Texture2D atlas;
		static readonly Dictionary<char, int> index = new Dictionary<char, int>();

		// 5 x 7, top row first
		static readonly string[] Glyphs = {
			"A", ".###.|#...#|#...#|#####|#...#|#...#|#...#",
			"B", "####.|#...#|#...#|####.|#...#|#...#|####.",
			"C", ".###.|#...#|#....|#....|#....|#...#|.###.",
			"D", "####.|#...#|#...#|#...#|#...#|#...#|####.",
			"E", "#####|#....|#....|####.|#....|#....|#####",
			"F", "#####|#....|#....|####.|#....|#....|#....",
			"G", ".###.|#...#|#....|#.###|#...#|#...#|.####",
			"H", "#...#|#...#|#...#|#####|#...#|#...#|#...#",
			"I", ".###.|..#..|..#..|..#..|..#..|..#..|.###.",
			"J", "..###|...#.|...#.|...#.|...#.|#..#.|.##..",
			"K", "#...#|#..#.|#.#..|##...|#.#..|#..#.|#...#",
			"L", "#....|#....|#....|#....|#....|#....|#####",
			"M", "#...#|##.##|#.#.#|#.#.#|#...#|#...#|#...#",
			"N", "#...#|#...#|##..#|#.#.#|#..##|#...#|#...#",
			"O", ".###.|#...#|#...#|#...#|#...#|#...#|.###.",
			"P", "####.|#...#|#...#|####.|#....|#....|#....",
			"Q", ".###.|#...#|#...#|#...#|#.#.#|#..#.|.##.#",
			"R", "####.|#...#|#...#|####.|#.#..|#..#.|#...#",
			"S", ".####|#....|#....|.###.|....#|....#|####.",
			"T", "#####|..#..|..#..|..#..|..#..|..#..|..#..",
			"U", "#...#|#...#|#...#|#...#|#...#|#...#|.###.",
			"V", "#...#|#...#|#...#|#...#|#...#|.#.#.|..#..",
			"W", "#...#|#...#|#...#|#.#.#|#.#.#|#.#.#|.#.#.",
			"X", "#...#|#...#|.#.#.|..#..|.#.#.|#...#|#...#",
			"Y", "#...#|#...#|.#.#.|..#..|..#..|..#..|..#..",
			"Z", "#####|....#|...#.|..#..|.#...|#....|#####",
			"0", ".###.|#...#|#..##|#.#.#|##..#|#...#|.###.",
			"1", "..#..|.##..|..#..|..#..|..#..|..#..|.###.",
			"2", ".###.|#...#|....#|...#.|..#..|.#...|#####",
			"3", "#####|...#.|..#..|...#.|....#|#...#|.###.",
			"4", "...#.|..##.|.#.#.|#..#.|#####|...#.|...#.",
			"5", "#####|#....|####.|....#|....#|#...#|.###.",
			"6", "..##.|.#...|#....|####.|#...#|#...#|.###.",
			"7", "#####|....#|...#.|..#..|.#...|.#...|.#...",
			"8", ".###.|#...#|#...#|.###.|#...#|#...#|.###.",
			"9", ".###.|#...#|#...#|.####|....#|...#.|.##..",
			"-", ".....|.....|.....|#####|.....|.....|.....",
			":", ".....|..#..|..#..|.....|..#..|..#..|.....",
			",", ".....|.....|.....|.....|.....|..#..|.#...",
			".", ".....|.....|.....|.....|.....|.##..|.##..",
			"/", "....#|...#.|...#.|..#..|.#...|.#...|#....",
			"!", "..#..|..#..|..#..|..#..|..#..|.....|..#..",
			"?", ".###.|#...#|....#|...#.|..#..|.....|..#..",
			"%", "##..#|##..#|...#.|..#..|.#...|#..##|#..##",
			"+", ".....|..#..|..#..|#####|..#..|..#..|.....",
			"(", "...#.|..#..|.#...|.#...|.#...|..#..|...#.",
			")", ".#...|..#..|...#.|...#.|...#.|..#..|.#...",
			"'", "..#..|..#..|.#...|.....|.....|.....|.....",
			"x", ".....|.....|#...#|.#.#.|..#..|.#.#.|#...#",
			" ", ".....|.....|.....|.....|.....|.....|.....",
		};

		static void Build()
		{
			int n = Glyphs.Length / 2;
			int rows = (n + Cols - 1) / Cols;
			int w = Cols * CellW, h = rows * CellH * 2;          // the Dots rows, then the Blocks rows
			Color32[] px = new Color32[w * h];
			for (int i = 0; i < px.Length; i++) px[i] = new Color32(255, 255, 255, 0);
			for (int g = 0; g < n; g++) {
				index[Glyphs[g * 2][0]] = g;
				string[] rowsOf = Glyphs[g * 2 + 1].Split('|');
				for (int style = 0; style < 2; style++) {
					int ox = (g % Cols) * CellW, oy = (style * rows + g / Cols) * CellH;
					for (int y = 0; y < 7; y++)
						for (int x = 0; x < 5; x++) {
							if (rowsOf[y][x] != '#') continue;
							if (style == 0) {
								// four dots per pixel: centres on a 6-px pitch, radius 2.4
								for (int dy = 0; dy < 2; dy++)
									for (int dx = 0; dx < 2; dx++)
										Dot(px, w, ox + (x * 2 + dx) * 6 + 3, oy + (y * 2 + dy) * 6 + 3, 2.4f);
							} else {
								// a solid 11 x 11 block on a 12-px pitch
								Block(px, w, ox + x * 12, oy + y * 12, 11);
							}
						}
				}
			}
			atlas = new Texture2D(w, h, TextureFormat.RGBA32, true) { name = "UGCC dot font", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear };
			// texture rows run bottom-up: flip once
			Color32[] flip = new Color32[px.Length];
			for (int y = 0; y < h; y++) System.Array.Copy(px, y * w, flip, (h - 1 - y) * w, w);
			atlas.SetPixels32(flip);
			atlas.Apply(true, true);
		}

		static void Dot(Color32[] px, int w, float cx, float cy, float r)
		{
			for (int y = (int)(cy - r - 1); y <= (int)(cy + r + 1); y++)
				for (int x = (int)(cx - r - 1); x <= (int)(cx + r + 1); x++) {
					float d = Mathf.Sqrt((x + 0.5f - cx) * (x + 0.5f - cx) + (y + 0.5f - cy) * (y + 0.5f - cy));
					float a = Mathf.Clamp01(r + 0.5f - d);
					if (a <= 0f) continue;
					int i = y * w + x;
					if (i >= 0 && i < px.Length) px[i].a = (byte)Mathf.Max(px[i].a, a * 255f);
				}
		}

		static void Block(Color32[] px, int w, int x0, int y0, int s)
		{
			for (int y = y0; y < y0 + s; y++)
				for (int x = x0; x < x0 + s; x++) px[y * w + x].a = 255;
		}

		/// <summary>The width of `s` drawn `height` pixels tall (one cell = 6 x 7 pixels of the font).</summary>
		public static float Width(string s, float height) { return s.Length * height * CellW / (float)CellH; }

		/// <summary>Draw `s` at (x, y) anchored by `anchor` in a box `height` tall; `colorOf(i)` (optional)
		/// colours each character; glow > 0 adds a soft halo of that alpha.</summary>
		public static void Draw(float x, float y, float height, string s, Color color, Style style, TextAnchor anchor,
		                        System.Func<int, Color> colorOf = null, float glow = 0f)
		{
			if (atlas == null) Build();
			if (string.IsNullOrEmpty(s)) return;
			float cw = height * CellW / (float)CellH, total = cw * s.Length;
			int ax = (int)anchor % 3, ay = (int)anchor / 3;           // 0 left / upper, 1 centre, 2 right / lower
			float left = x - total * (ax * 0.5f), top = y - height * (ay * 0.5f);
			int n = Glyphs.Length / 2, rows = (n + Cols - 1) / Cols;
			float uw = CellW / (float)atlas.width, vh = CellH / (float)atlas.height;
			Color o = GUI.color;
			for (int pass = glow > 0f ? 0 : 1; pass < 2; pass++) {
				for (int i = 0; i < s.Length; i++) {
					char ch = char.ToUpperInvariant(s[i]);
					if (s[i] == 'x') ch = 'x';
					int g;
					if (!index.TryGetValue(ch, out g) || ch == ' ') continue;
					int row = (style == Style.Blocks ? rows : 0) + g / Cols;
					Rect uv = new Rect((g % Cols) * uw, 1f - (row + 1) * vh, uw, vh);
					Color c = colorOf != null ? colorOf(i) : color;
					c.a *= color.a * Ui.Alpha;
					Rect r = new Rect(left + i * cw, top, cw, height);
					if (pass == 0) {
						// the halo: the glyph a little larger and faint, twice
						c.a *= glow;
						GUI.color = c;
						float g1 = height * 0.08f;
						GUI.DrawTextureWithTexCoords(new Rect(r.x - g1, r.y - g1, r.width + 2 * g1, r.height + 2 * g1), atlas, uv);
						GUI.DrawTextureWithTexCoords(new Rect(r.x - g1 * 2, r.y - g1 * 2, r.width + 4 * g1, r.height + 4 * g1), atlas, uv);
					} else {
						GUI.color = c;
						GUI.DrawTextureWithTexCoords(r, atlas, uv);
					}
				}
			}
			GUI.color = o;
		}
	}
}
