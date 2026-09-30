// NoteArt.cs -- UGCC's own note art: every mark, arrow and effect is drawn here
// at start-up from exact shape functions (signed distances, analytically
// anti-aliased) into one atlas, in the visual language of GROOVE COASTER's
// marks -- target rings, nested diamonds, gears, stars, chevron trails -- but
// none of the games' images.  The sprites are white (tinted per mark type by
// the vertex colour) over an optional dark underlay (the gaps inside a mark),
// stored premultiplied so mip-mapping and additive effects stay clean.
using System;
using UnityEngine;

namespace Ugcc
{
	public enum Art
	{
		Hit, Critical, Slide, SlideHold, Hold, Scratch, Beat, DualHold, Multi,
		Chevron, Glow, RingThin, Flash, Burst, Disc, Avatar, ChevronRing, Crosshair, Line,
		Count
	}

	public static class NoteArt
	{
		const int Cell = 128, Cols = 8, Size = Cell * Cols;
		static Texture2D atlas;
		static readonly Rect[] uv = new Rect[(int)Art.Count];

		public static Texture2D Atlas { get { if (atlas == null) Build(); return atlas; } }

		/// <summary>The sprite's UV rectangle in the atlas.</summary>
		public static Rect Uv(Art s) { if (atlas == null) Build(); return uv[(int)s]; }

		// ---- the shapes: white coverage and dark coverage at p in [-1, 1]^2 --------------------

		delegate void Shape(float x, float y, float px, out float white, out float dark);

		static float Cov(float d, float px) { return Mathf.Clamp01(0.5f - d / px); }
		static float Len(float x, float y) { return Mathf.Sqrt(x * x + y * y); }
		static float RingD(float r, float c, float hw) { return Mathf.Abs(r - c) - hw; }
		static float Union(float a, float b) { return 1f - (1f - a) * (1f - b); }

		/// <summary>Signed distance to a closed polygon (negative inside).</summary>
		static float PolyD(float x, float y, Vector2[] v)
		{
			float d = float.MaxValue;
			bool inside = false;
			for (int i = 0, j = v.Length - 1; i < v.Length; j = i++) {
				Vector2 a = v[j], b = v[i];
				float ex = b.x - a.x, ey = b.y - a.y, wx = x - a.x, wy = y - a.y;
				float t = Mathf.Clamp01((wx * ex + wy * ey) / (ex * ex + ey * ey));
				float dx = wx - ex * t, dy = wy - ey * t;
				d = Mathf.Min(d, dx * dx + dy * dy);
				if ((a.y > y) != (b.y > y) && x < a.x + (y - a.y) * ex / ey) inside = !inside;
			}
			d = Mathf.Sqrt(d);
			return inside ? -d : d;
		}

		/// <summary>A star of `points` points, outer radius R, inner r, first point at angle a0 (rad).</summary>
		static Vector2[] Star(int points, float R, float r, float a0)
		{
			Vector2[] v = new Vector2[points * 2];
			for (int i = 0; i < v.Length; i++) {
				float a = a0 + i * Mathf.PI / points, rad = (i & 1) == 0 ? R : r;
				v[i] = new Vector2(Mathf.Cos(a) * rad, Mathf.Sin(a) * rad);
			}
			return v;
		}

		static readonly Vector2[] Gear8 = Star(8, 0.95f, 0.78f, Mathf.PI / 2);
		static readonly Vector2[] Gear8Deep = Star(8, 0.95f, 0.70f, Mathf.PI / 2);
		static readonly Vector2[] Star4 = Star(4, 0.95f, 0.36f, Mathf.PI / 4 + Mathf.PI / 4);
		static readonly Vector2[] Star4Thin = Star(4, 0.80f, 0.20f, Mathf.PI / 2);
		static readonly Vector2[] Sparkle = Star(4, 0.98f, 0.10f, Mathf.PI / 2);
		// ">" pointing +x
		static readonly Vector2[] Chevron = {
			new Vector2(-0.62f, 0.92f), new Vector2(-0.18f, 0.92f), new Vector2(0.58f, 0f),
			new Vector2(-0.18f, -0.92f), new Vector2(-0.62f, -0.92f), new Vector2(0.14f, 0f)
		};

		static void Build()
		{
			Color32[] px = new Color32[Size * Size];
			Draw(px, Art.Hit, HitShape);
			Draw(px, Art.Critical, CriticalShape);
			Draw(px, Art.Slide, SlideShape);
			Draw(px, Art.SlideHold, SlideHoldShape);
			Draw(px, Art.Hold, HoldShape);
			Draw(px, Art.Scratch, ScratchShape);
			Draw(px, Art.Beat, BeatShape);
			Draw(px, Art.DualHold, DualHoldShape);
			Draw(px, Art.Multi, MultiShape);
			Draw(px, Art.Chevron, (float x, float y, float p, out float w, out float d) => { w = Cov(PolyD(x, y, Chevron), p); d = 0f; });
			Draw(px, Art.Glow, (float x, float y, float p, out float w, out float d) => { float r = Mathf.Clamp01(1f - Len(x, y)); w = r * r * r; d = 0f; });
			Draw(px, Art.RingThin, (float x, float y, float p, out float w, out float d) => { w = Cov(RingD(Len(x, y), 0.92f, 0.035f), p); d = 0f; });
			Draw(px, Art.Flash, (float x, float y, float p, out float w, out float d) => {
				float r = Len(x, y), g = Mathf.Clamp01(1f - r);
				w = Union(Cov(PolyD(x, y, Sparkle), p * 2f), g * g * 0.8f);
				d = 0f;
			});
			Draw(px, Art.Burst, (float x, float y, float p, out float w, out float d) => {
				float r = Len(x, y);
				w = Union(Union(Cov(RingD(r, 0.92f, 0.035f), p), Cov(RingD(r, 0.74f, 0.03f), p) * 0.8f), Cov(RingD(r, 0.56f, 0.025f), p) * 0.6f);
				d = 0f;
			});
			Draw(px, Art.Disc, (float x, float y, float p, out float w, out float d) => { w = Cov(Len(x, y) - 0.95f, p); d = 0f; });
			Draw(px, Art.Avatar, AvatarShape);
			Draw(px, Art.ChevronRing, ChevronRingShape);
			Draw(px, Art.Crosshair, (float x, float y, float p, out float w, out float d) => {
				float r = Len(x, y);
				float cross = (Mathf.Abs(x) < 0.04f || Mathf.Abs(y) < 0.04f) && r < 0.95f ? 1f : 0f;
				w = Union(Cov(RingD(r, 0.55f, 0.05f), p), cross * Mathf.Clamp01(1f - r));
				d = 0f;
			});
			// a line across the cell: a soft-edged band for ribbons (u along, v across)
			Draw(px, Art.Line, (float x, float y, float p, out float w, out float d) => { w = Cov(Mathf.Abs(y) - 0.55f, 0.4f); d = 0f; });

			basePx = px;
			Compose();
		}

		// ---- skins: a skin's notes/<name>.png in place of a cell; the built-in cells as a template --------

		static Color32[] basePx;                    // the built-in cells (premultiplied)

		/// <summary>The file name of each sprite in a skin (notes/<name>.png); null: not skinnable.</summary>
		public static readonly string[] FileNames = {
			"hit", "critical", "slide", "slide_hold", "hold", "scratch", "beat", "dual_hold", "multi",
			"chevron", "glow", "ring", null, null, "disc", "rider", "scratch_ring", "crosshair", null     // (flash, burst: unused since the hit effects are the chart's)
		};

		/// <summary>The atlas: the built-in cells with the current skin's pictures laid over them.</summary>
		static void Compose()
		{
			Color32[] px = (Color32[])basePx.Clone();
			for (int i = 0; i < (int)Art.Count; i++) {
				if (FileNames[i] == null) continue;
				Texture2D t = Skin.Current.Image("notes/" + FileNames[i] + ".png");
				if (t == null) continue;
				int cx = (i % Cols) * Cell, cy = (i / Cols) * Cell;
				for (int y = 0; y < Cell; y++)
					for (int x = 0; x < Cell; x++) {
						Color c = t.GetPixelBilinear((x + 0.5f) / Cell, (y + 0.5f) / Cell);
						px[(cy + y) * Size + cx + x] = new Color32((byte)(c.r * c.a * 255f + 0.5f), (byte)(c.g * c.a * 255f + 0.5f), (byte)(c.b * c.a * 255f + 0.5f), (byte)(c.a * 255f + 0.5f));
					}
			}
			if (atlas == null)
				atlas = new Texture2D(Size, Size, TextureFormat.RGBA32, true, true) {
					name = "UGCC note art", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear, anisoLevel = 2
				};
			atlas.SetPixels32(px);
			atlas.Apply(true, false);                 // kept readable: a skin change writes it again (the materials keep it)
		}

		/// <summary>After a skin change: the same texture, its pixels from the new skin.</summary>
		public static void Refresh() { if (atlas != null) Compose(); }

		/// <summary>The built-in sprites as PNGs (straight alpha), a skin's starting point.</summary>
		public static void Export(string dir)
		{
			if (atlas == null) Build();
			System.IO.Directory.CreateDirectory(dir);
			for (int i = 0; i < (int)Art.Count; i++) {
				if (FileNames[i] == null) continue;
				int cx = (i % Cols) * Cell, cy = (i / Cols) * Cell;
				Color32[] cell = new Color32[Cell * Cell];
				for (int y = 0; y < Cell; y++)
					for (int x = 0; x < Cell; x++) {
						Color32 p = basePx[(cy + y) * Size + cx + x];
						float a = p.a / 255f;
						cell[y * Cell + x] = a > 0f ? new Color32((byte)Mathf.Min(255f, p.r / a), (byte)Mathf.Min(255f, p.g / a), (byte)Mathf.Min(255f, p.b / a), p.a) : new Color32(0, 0, 0, 0);
					}
				Texture2D t = new Texture2D(Cell, Cell, TextureFormat.RGBA32, false);
				t.SetPixels32(cell);
				t.Apply();
				System.IO.File.WriteAllBytes(System.IO.Path.Combine(dir, FileNames[i] + ".png"), t.EncodeToPNG());
				UnityEngine.Object.Destroy(t);
			}
		}

		static void Draw(Color32[] px, Art s, Shape f)
		{
			int i = (int)s, cx = (i % Cols) * Cell, cy = (i / Cols) * Cell;
			float step = 2f / Cell;
			for (int y = 0; y < Cell; y++)
				for (int x = 0; x < Cell; x++) {
					float nx = (x + 0.5f) * step - 1f, ny = (y + 0.5f) * step - 1f, w, d;
					f(nx, ny, step, out w, out d);
					w = Mathf.Clamp01(w);
					d = Mathf.Clamp01(d);
					float a = w + d * (1f - w);                     // white over the dark underlay
					byte c = (byte)Mathf.RoundToInt(w * 255f);       // premultiplied: the dark part adds no colour
					px[(cy + y) * Size + cx + x] = new Color32(c, c, c, (byte)Mathf.RoundToInt(a * 255f));
				}
			// half a texel in, so bilinear sampling never reaches the neighbour cell
			float h = 0.5f / Size;
			uv[i] = new Rect((float)cx / Size + h, (float)cy / Size + h, (float)Cell / Size - 2 * h, (float)Cell / Size - 2 * h);
		}

		// ---- the marks --------------------------------------------------------------------------

		const float Underlay = 0.6f;

		static void HitShape(float x, float y, float p, out float w, out float d)
		{
			// a target: a thick outer ring, a dark gap, an inner ring around a dark centre
			float r = Len(x, y);
			w = Union(Cov(RingD(r, 0.81f, 0.13f), p), Cov(RingD(r, 0.36f, 0.12f), p));
			d = Cov(r - 0.94f, p) * Underlay;
		}

		static void CriticalShape(float x, float y, float p, out float w, out float d)
		{
			// an eight-point gear, a dark ring inside it, a bright centre
			float r = Len(x, y), gear = Cov(PolyD(x, y, Gear8), p), ring = Cov(RingD(r, 0.48f, 0.08f), p);
			w = Union(gear * (1f - ring), Cov(r - 0.22f, p));
			d = gear * ring;
		}

		static float L1(float x, float y) { return (Mathf.Abs(x) + Mathf.Abs(y)) * 0.7071f; }   // diamond "radius" as a distance

		static void SlideShape(float x, float y, float p, out float w, out float d)
		{
			// nested diamonds: a thick outer frame, an inner frame, a centre point
			float q = L1(x, y);
			w = Union(Union(Cov(Mathf.Abs(q - 0.58f) - 0.09f, p), Cov(Mathf.Abs(q - 0.32f) - 0.06f, p)), Cov(q - 0.11f, p));
			d = Cov(q - 0.67f, p) * Underlay;
		}

		static void SlideHoldShape(float x, float y, float p, out float w, out float d)
		{
			// a diamond frame around a solid diamond
			float q = L1(x, y);
			w = Union(Cov(Mathf.Abs(q - 0.58f) - 0.09f, p), Cov(q - 0.33f, p));
			d = Cov(q - 0.67f, p) * Underlay;
		}

		static void HoldShape(float x, float y, float p, out float w, out float d)
		{
			// two thin rings around a solid disc
			float r = Len(x, y);
			w = Union(Union(Cov(RingD(r, 0.88f, 0.06f), p), Cov(RingD(r, 0.66f, 0.05f), p)), Cov(r - 0.47f, p));
			d = Cov(r - 0.94f, p) * Underlay;
		}

		static void ScratchShape(float x, float y, float p, out float w, out float d)
		{
			// the hold's rings and disc, crossed by a crosshair
			float r = Len(x, y), hw, hd;
			HoldShape(x, y, p, out hw, out hd);
			float cross = Mathf.Min(Mathf.Abs(x), Mathf.Abs(y)) - 0.045f;
			w = Union(hw, Cov(cross, p) * (r < 0.95f ? 1f : 0f));
			d = hd;
		}

		static void BeatShape(float x, float y, float p, out float w, out float d)
		{
			// a solid four-point star
			w = Cov(PolyD(x, y, Star4), p);
			d = 0f;
		}

		static void DualHoldShape(float x, float y, float p, out float w, out float d)
		{
			// a deep-toothed gear, a dark ring, a solid centre
			float r = Len(x, y), gear = Cov(PolyD(x, y, Gear8Deep), p), ring = Cov(RingD(r, 0.44f, 0.08f), p);
			w = Union(gear * (1f - ring), Cov(r - 0.28f, p));
			d = gear * ring;
		}

		static void MultiShape(float x, float y, float p, out float w, out float d)
		{
			// a four-point star inside a ring
			float r = Len(x, y);
			w = Union(Cov(RingD(r, 0.87f, 0.07f), p), Cov(PolyD(x, y, Star4Thin), p));
			d = Cov(r - 0.94f, p) * Underlay;
		}

		static void AvatarShape(float x, float y, float p, out float w, out float d)
		{
			// the rider: a bright core in a ring
			float r = Len(x, y);
			w = Union(Cov(r - 0.42f, p), Cov(RingD(r, 0.72f, 0.07f), p));
			d = Cov(r - 0.8f, p) * 0.5f;
		}

		static void ChevronRingShape(float x, float y, float p, out float w, out float d)
		{
			// eight chevrons around a circle, pointing clockwise (the scratch's turning cue)
			float best = float.MaxValue;
			for (int k = 0; k < 8; k++) {
				float a = k * Mathf.PI / 4f, ca = Mathf.Cos(a), sa = Mathf.Sin(a);
				float cx = ca * 0.8f, cy = sa * 0.8f;
				// into the chevron's frame: +x along the clockwise tangent, 0.16 in size
				float lx = (x - cx), ly = (y - cy);
				float tx = lx * sa - ly * ca, ty = lx * ca + ly * sa;
				best = Mathf.Min(best, PolyD(tx / 0.16f, ty / 0.16f, Chevron) * 0.16f);
			}
			w = Cov(best, p);
			d = 0f;
		}
	}
}
