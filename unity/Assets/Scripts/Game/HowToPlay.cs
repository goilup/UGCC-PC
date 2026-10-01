// HowToPlay.cs -- the HOW TO PLAY page before a play, after the arcade's: the
// page (GC4 purple with a light down its middle, GC3 cream edged in pink), the
// banner, one dark tile per kind of mark the chart holds (its name, the mark
// on a blue rail with its ring, the arcade's line saying what to do), and a
// box with the controls.  Enter / a press skips.
using System.Collections.Generic;
using UnityEngine;
using Ugcc.Core;

namespace Ugcc
{
	public sealed class HowToPlay
	{
		public const float Seconds = 5f;

		enum Kind { Hit, Critical, Slide, DualSlide, Hold, DualHold, SlideHold, Scratch, Beat, Adlib }

		static readonly string[] Names = { "HIT", "CRITICAL", "SLIDE", "DUAL SLIDE", "HOLD", "DUAL HOLD", "SLIDE HOLD", "SCRATCH", "BEAT", "AD-LIB" };
		static readonly string[] Captions = {
			"Tap a button",
			"Tap both buttons",
			"Slide in direction of arrows",
			"Slide in both directions",
			"Hold button down",
			"Hold down both buttons",
			"Keep sliding",
			"Keep moving left and right",
			"Tap button repeatedly",
			"Find the hidden notes",
		};

		readonly List<Kind> kinds = new List<Kind>();
		string controls = "";

		public void Open(Note[] notes, string controlsLine)
		{
			controls = controlsLine ?? "";
			kinds.Clear();
			bool[] has = new bool[10];
			foreach (Note n in notes) {
				if (n.IsAdlib) { has[(int)Kind.Adlib] = true; continue; }
				switch (n.Type) {
				case NoteType.Hit: has[(int)Kind.Hit] = true; break;
				case NoteType.Multi: has[(int)Kind.Hit] = true; break;
				case NoteType.Critical: has[(int)Kind.Critical] = true; break;
				case NoteType.Slide: has[n.Dual >= 0 ? (int)Kind.DualSlide : (int)Kind.Slide] = true; break;
				case NoteType.Hold: has[(int)Kind.Hold] = true; break;
				case NoteType.DualHold: has[(int)Kind.DualHold] = true; break;
				case NoteType.SlideHold: has[(int)Kind.SlideHold] = true; break;
				case NoteType.Scratch: has[(int)Kind.Scratch] = true; break;
				case NoteType.Beat: has[(int)Kind.Beat] = true; break;
				}
			}
			for (int k = 0; k < has.Length; k++) if (has[k]) kinds.Add((Kind)k);
		}

		/// <summary>The page at `t` seconds after it opened (it slides in and out).</summary>
		public void Draw(float t)
		{
			float u = Ui.Unit, W = Screen.width, H = Screen.height;
			// the page: cream, its edges pink
			Ui.Fill(new Rect(0, 0, W, H), Theme.HowToPage);
			if (Ui.Gc4) {
				// the light down the middle
				float lw = W * 0.24f;
				Ui.HGrad(new Rect(W * 0.5f - lw, 0, lw, H), Theme.A(Theme.Wash, 0f), Theme.A(Theme.Wash, 0.45f));
				Ui.HGrad(new Rect(W * 0.5f, 0, lw, H), Theme.A(Theme.Wash, 0.45f), Theme.A(Theme.Wash, 0f));
			}
			float edge = Mathf.Min(W * 0.18f, 260 * u);
			Ui.HGrad(new Rect(0, 0, edge, H), Theme.HowToEdge, Theme.A(Theme.HowToPage, 0f));
			Ui.HGrad(new Rect(W - edge, 0, edge, H), Theme.A(Theme.HowToPage, 0f), Theme.HowToEdge);
			for (int k = 0; k < 2; k++) {
				Ui.Fill(new Rect((14 + k * 14) * u, 0, 2 * u, H), Theme.A(Theme.HowToBanner, 0.6f));
				Ui.Fill(new Rect(W - (16 + k * 14) * u, 0, 2 * u, H), Theme.A(Theme.HowToBanner, 0.6f));
			}
			Ui.Wash(t);
			float a = Mathf.Clamp01(t / 0.25f) * Mathf.Clamp01((Seconds - t) / 0.3f);

			int n = Mathf.Max(1, kinds.Count), cols = Mathf.Min(n, W > H ? 5 : 3), rows = (n + cols - 1) / cols;
			float tile = Mathf.Min(230 * u, (H - 520 * u) / Mathf.Max(1, rows) - 70 * u, (W - 2 * edge) / cols - 40 * u);
			tile = Mathf.Max(120 * u, tile);
			float gapX = 50 * u, rowH = tile + 80 * u;
			float blockH = 110 * u + rows * rowH + 150 * u;
			float y = Mathf.Max(40 * u, (H - blockH) * 0.5f) - (1f - a) * 30 * u;

			// the banner
			float bw = Mathf.Min(W * 0.62f, 760 * u), bh = 84 * u;
			Rect br = new Rect((W - bw) * 0.5f, y, bw, bh);
			Ui.HGrad(new Rect(br.x, br.y, br.width * 0.5f, br.height), Theme.A(Theme.HowToBanner, 0f), Theme.A(Theme.HowToBanner, a));
			Ui.HGrad(new Rect(br.center.x, br.y, br.width * 0.5f, br.height), Theme.A(Theme.HowToBanner, a), Theme.A(Theme.HowToBanner, 0f));
			Ui.Fill(new Rect(br.x, br.y + 6 * u, br.width, 1.5f * u), Theme.A(Theme.HowToPage, a));
			Ui.Fill(new Rect(br.x, br.yMax - 7 * u, br.width, 1.5f * u), Theme.A(Theme.HowToPage, a));
			Ui.Text(br, "HOW TO PLAY", 54 * u, Theme.A(Theme.HowToTitle, a), TextAnchor.MiddleCenter, false, 2f * u, Theme.TitleRim);
			y += bh + 36 * u;

			// the tiles
			for (int i = 0; i < kinds.Count; i++) {
				int row = i / cols, col = i % cols, inRow = Mathf.Min(cols, kinds.Count - row * cols);
				float rowW = inRow * tile + (inRow - 1) * gapX;
				Rect r = new Rect((W - rowW) * 0.5f + col * (tile + gapX), y + row * rowH, tile, tile);
				Tile(r, kinds[i], u, t, a);
			}
			y += rows * rowH + 10 * u;

			// the controls banner
			float cw = Mathf.Min(W - 2 * edge + 80 * u, 1100 * u);
			Rect cr = new Rect((W - cw) * 0.5f, y, cw, 96 * u);
			Ui.HGrad(cr, Theme.A(Theme.HowToTipLeft, a), Theme.A(Theme.HowToTipRight, a));
			Ui.Frame(cr, Theme.A(Theme.HowToTileFrame, a), 2f * u);
			Ui.Fit(new Rect(cr.x + 24 * u, cr.y + 8 * u, cr.width - 48 * u, 42 * u), controls, 26 * u, Theme.A(Theme.HowToTipText, a), TextAnchor.MiddleCenter, true);
			Ui.Fit(new Rect(cr.x + 24 * u, cr.y + 50 * u, cr.width - 48 * u, 36 * u), "Either hand can hit a single note. Slides need the stick or the arrow keys.",
			       20 * u, Theme.A(Theme.HowToTipText, 0.75f * a), TextAnchor.MiddleCenter);

			// skip
			Rect sk = new Rect((W - 300 * u) * 0.5f, H - 90 * u, 300 * u, 56 * u);
			Ui.VGrad(sk, Theme.A(Theme.HelpTop, a), Theme.A(Theme.HelpBottom, a));
			Ui.Frame(sk, Theme.A(Theme.HelpFrame, a), 2f * u);
			Prompts.Draw(sk, "[Enter|South] Skip", 24 * u, Theme.A(Theme.HelpText, a), TextAnchor.MiddleCenter, true);
			float left = Mathf.Clamp01(1f - t / Seconds);
			Ui.Fill(new Rect(sk.x + 6 * u, sk.yMax - 6 * u, (sk.width - 12 * u) * left, 3 * u), Theme.A(Theme.HowToBanner, a));
		}

		void Tile(Rect r, Kind k, float u, float t, float a)
		{
			Ui.VGrad(r, Theme.A(Theme.HowToTileTop, a), Theme.A(Theme.HowToTileBottom, a));
			Ui.Frame(r, Theme.A(Theme.HowToTileFrame, a), 2.5f * u);
			float s = r.width;
			DotFont.Draw(r.center.x, r.y + s * 0.13f, s * 0.085f, Names[(int)k], Theme.A(Theme.PanelText, a), DotFont.Style.Dots, TextAnchor.MiddleCenter);
			Vector2 c = new Vector2(r.center.x, r.y + s * 0.6f);
			float m = s * 0.13f;                                   // the mark's half-size
			// the rail through the mark
			Ui.Fill(new Rect(c.x - 1.5f * u, r.y + s * 0.26f, 3 * u, s * 0.66f), Theme.A(Theme.HowToRail, a));
			Ui.Sprite(c, m * 2.1f, 0f, Art.RingThin, Theme.A(Theme.ApproachRing, 0.9f * a));
			float pulse = 1f + 0.06f * Mathf.Sin(t * 6f);
			Color hit = PlayfieldRenderer.CHit, slide = PlayfieldRenderer.CSlide;
			switch (k) {
			case Kind.Hit:
				Ui.Sprite(c, m * pulse, 0f, Art.Hit, Tint(hit, a));
				break;
			case Kind.Critical:
				Ui.Sprite(c, m * 1.9f, 0f, Art.Glow, Tint(PlayfieldRenderer.CCritical, 0.5f * a), true);
				Ui.Sprite(c, m * 1.35f * pulse, 0f, Art.Critical, Tint(PlayfieldRenderer.CCritical, a));
				break;
			case Kind.Slide:
				Chevrons(c, m, 270f, t, slide, a);
				Ui.Sprite(c, m * pulse, 0f, Art.Slide, Tint(slide, a));
				break;
			case Kind.DualSlide:
				Chevrons(c, m, 315f, t, slide, a);
				Chevrons(c, m, 45f, t, slide, a);
				Ui.Sprite(c, m * pulse, 0f, Art.Slide, Tint(slide, a));
				break;
			case Kind.Hold:
				Band(c, m, r, PlayfieldRenderer.CHold, a, 0f);
				Ui.Sprite(c, m * pulse, 0f, Art.Hold, Tint(PlayfieldRenderer.CHold, a));
				break;
			case Kind.DualHold:
				Band(c, m, r, PlayfieldRenderer.CDualHold, a, -m * 0.55f);
				Band(c, m, r, PlayfieldRenderer.CDualHold, a, m * 0.55f);
				Ui.Sprite(c, m * 1.3f * pulse, 0f, Art.DualHold, Tint(PlayfieldRenderer.CDualHold, a));
				break;
			case Kind.SlideHold:
				Band(c, m, r, PlayfieldRenderer.CSlideHold, a, 0f);
				Chevrons(c, m, 90f, t, PlayfieldRenderer.CSlideHold, a);
				Ui.Sprite(c, m * pulse, 0f, Art.SlideHold, Tint(PlayfieldRenderer.CSlideHold, a));
				break;
			case Kind.Scratch:
				Band(c, m, r, PlayfieldRenderer.CScratch, a, 0f);
				Ui.Sprite(c, m * pulse, Mathf.Sin(t * 14f) * 18f, Art.Scratch, Tint(PlayfieldRenderer.CScratch, a));
				break;
			case Kind.Beat:
				Band(c, m, r, PlayfieldRenderer.CBeat, a, 0f);
				for (int i = 1; i <= 3; i++) Ui.Sprite(new Vector2(c.x, c.y - i * m * 0.9f), m * 0.35f, 0f, Art.RingThin, Tint(PlayfieldRenderer.CBeat, 0.8f * a));
				Ui.Sprite(c, m * (1f + 0.12f * Mathf.Abs(Mathf.Sin(t * 12f))), 0f, Art.Beat, Tint(PlayfieldRenderer.CBeat, a));
				break;
			case Kind.Adlib:
				Ui.Sprite(c, m * 1.2f, 0f, Art.RingThin, Theme.A(Theme.Adlib, a * (0.35f + 0.35f * Mathf.Abs(Mathf.Sin(t * 3f)))));
				Ui.Text(new Rect(c.x - m, c.y - m, 2 * m, 2 * m), "?", m * 1.3f, Theme.A(Theme.Adlib, a), TextAnchor.MiddleCenter, true);
				break;
			}
			Ui.Fit(new Rect(r.x - 20 * u, r.yMax + 8 * u, r.width + 40 * u, 60 * u), Captions[(int)k], 21 * u, Theme.A(Theme.Text, a), TextAnchor.UpperCenter);
		}

		static Color Tint(Color32 c, float a) { Color k = c; k.a = a; return k; }

		/// <summary>The hold's band: along the rail from the mark up to its end, with the end's ring.</summary>
		static void Band(Vector2 c, float m, Rect r, Color32 col, float a, float dx)
		{
			float top = r.y + r.width * 0.3f;
			Ui.Fill(new Rect(c.x + dx - m * 0.28f, top, m * 0.56f, c.y - top), Tint(col, 0.75f * a));
			Ui.Sprite(new Vector2(c.x + dx, top), m * 0.45f, 0f, Art.RingThin, Tint(col, a));
		}

		/// <summary>A slide's chevrons toward screen angle `deg` (0 = up, clockwise), scrolling outward.</summary>
		static void Chevrons(Vector2 c, float m, float deg, float t, Color32 col, float a)
		{
			float r = deg * Mathf.Deg2Rad;
			Vector2 d = new Vector2(Mathf.Sin(r), -Mathf.Cos(r)), side = new Vector2(-d.y, d.x);
			Color32 light = new Color32((byte)((col.r + 255) / 2), (byte)((col.g + 160) / 2), (byte)((col.b + 255) / 2), 255);
			const int N = 5;
			float step = m * 0.62f, size = m * 0.34f, phase = (t % 0.42f) / 0.42f;
			for (int k = 0; k < N; k++) {
				float along = m * 1.1f + (k + phase) * step;
				float f = (k + phase) / N;
				float al = a * Mathf.Clamp01(1f - f * f) * Mathf.Clamp01((k + phase) * 1.5f);
				Ui.SpriteAxes(c + d * along, d * size, side * size * 1.25f, Art.Chevron, Tint(light, al));
			}
		}
	}
}
