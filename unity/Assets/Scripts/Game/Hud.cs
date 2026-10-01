// Hud.cs -- the play screen's overlay in the arcade's layout (its 720 x 1280
// portrait frame, measured on a GROOVE COASTER arcade capture):
//   the top band   PLAYER and name with the chart (right), then the title
//                  (centre), SCORE right-aligned, the GROOVE gauge across
//   30 % down      the judgement word in LED letters at a fixed place on the
//                  right, the CHAIN under it
//   48 % down      FEVER (CHAIN x2) / TRANCE (CHAIN x4) as the chain's
//                  multiplier steps up (the core's chain tiers: > 9 and > 99)
//   at the rider   AD-LIB beside it for an ad-lib hit; FAST / SLOW above it
//                  for a hit that was not GREAT (an option) -- separate fields
//   the start      the song's title and artist over the first seconds
//   the end        PERFECT / FULL CHAIN / CLEAR / FAILED once every mark is judged
// In the 1:1 and free modes the same layout sits in the play area's centre,
// at most as wide as it is tall.  Sizes are frame units (u = width / 720).
using System;
using UnityEngine;
using Ugcc.Core;

namespace Ugcc
{
	public static class Hud
	{
		static GUIStyle text;
		static Texture2D white;

		// the judgement words' colours: the skin's (Theme [Hud])
		public static Color CGreat { get { return Theme.Great; } }
		public static Color CCool { get { return Theme.Cool; } }
		public static Color CGood { get { return Theme.Good; } }
		public static Color CMiss { get { return Theme.Miss; } }
		public static Color CAdlib { get { return Theme.Adlib; } }
		public static Color CFast { get { return Theme.Fast; } }
		public static Color CSlow { get { return Theme.Slow; } }

		static void Init()
		{
			if (text != null && text.font == Ui.SansFont) return;
			// the skin's font, as the menus' (made again after a skin change)
			text = new GUIStyle(GUI.skin.label) { richText = false, clipping = TextClipping.Overflow, wordWrap = false, font = Ui.SansFont };
			if (white != null) return;
			white = new Texture2D(1, 1);
			white.SetPixel(0, 0, Color.white);
			white.Apply();
		}

		public static Texture2D White { get { Init(); return white; } }

		public static void Box(Rect r, Color c)
		{
			Init();
			Color o = GUI.color;
			GUI.color = c;
			GUI.DrawTexture(r, white);
			GUI.color = o;
		}

		/// <summary>Text with a dark outline, anchored in `r` by `anchor`; `size` in pixels.</summary>
		public static void Text(Rect r, string s, int size, Color c, TextAnchor anchor, FontStyle style = FontStyle.Bold, float outline = 2f)
		{
			Init();
			text.fontSize = Mathf.Max(6, size);
			text.fontStyle = style;
			text.alignment = anchor;
			Color o = GUI.color;
			if (outline > 0f) {
				GUI.color = new Color(0f, 0f, 0f, c.a * 0.85f);
				for (int k = 0; k < 8; k++) {
					float a = k * Mathf.PI / 4f;
					GUI.Label(new Rect(r.x + Mathf.Cos(a) * outline, r.y + Mathf.Sin(a) * outline, r.width, r.height), s, text);
				}
			}
			GUI.color = c;
			GUI.Label(r, s, text);
			GUI.color = o;
		}

		/// <summary>The font size (at most `size`) at which `s` fits in `width`.</summary>
		static int Fit(string s, int size, float width)
		{
			Init();
			text.fontSize = Mathf.Max(6, size);
			text.fontStyle = FontStyle.Normal;
			float w = text.CalcSize(new GUIContent(s)).x;
			return w > width ? Mathf.Max(6, (int)(size * width / w)) : size;
		}

		public static string Score(float v)
		{
			int s = Mathf.Clamp((int)v, 0, 9999999);
			return (s / 1000000) + "," + ((s / 1000) % 1000).ToString("000") + "," + (s % 1000).ToString("000");
		}

		/// <summary>The box the layout lives in: the play area's centre, at most as wide as tall.</summary>
		public static Rect Frame(Rect vp)
		{
			float w = Mathf.Min(vp.width, vp.height);
			return new Rect(vp.x + (vp.width - w) * 0.5f, vp.y, w, vp.height);
		}

		public static Color JudgeColor(int result)
		{
			return result == Judgement.Great ? CGreat : result == Judgement.Cool ? CCool : result == Judgement.Good ? CGood : CMiss;
		}

		public static string JudgeWord(int result)
		{
			return result == Judgement.Great ? "GREAT" : result == Judgement.Cool ? "COOL" : result == Judgement.Good ? "GOOD" : "MISS";
		}

		const double IntroIn = -1.45, IntroOut = 1.7;       // song seconds: the wipe in, the wipe out

		/// <summary>The title in the lead-in, as the arcade shows it: the song's title card (its own
		/// image, white on clear, drawn 1:1 in the 720-wide frame at x 40, centred on the frame's
		/// middle), or the title and artist in text when there is none; the player below.  A white
		/// bar reveals it left to right, and later a white block sweeps over it the same way.</summary>
		static void Intro(Rect b, float u, double t, string player, string title, string artist, Texture2D card)
		{
			float pin = Mathf.Clamp01((float)(t - IntroIn) / 0.4f), pout = Mathf.Clamp01((float)(t - IntroOut) / 0.4f);
			if (pin <= 0f || pout >= 1f) return;
			float x0 = b.x, w = b.width, bar = 70 * u;
			float from = x0 + w * Mathf.SmoothStep(0f, 1f, pout), to = x0 + w * Mathf.SmoothStep(0f, 1f, pin) + (pin < 1f ? 0f : bar);
			Rect clip = new Rect(from, b.y, Mathf.Max(0f, Mathf.Min(to, b.xMax) - from), b.height);
			float cy = b.center.y;                                   // the card's middle (the arcade's 640 of 1280)
			float py = cy + 180 * u;                                 // the player's line (the arcade's 820)
			if (clip.width > 0f) {
				GUI.BeginClip(clip);
				float ox = -clip.x, oy = -clip.y;
				if (card != null) {
					if (UnityEngine.Event.current.type == EventType.Repaint)
						GUI.DrawTexture(new Rect(x0 + 40 * u + ox, cy - card.height * 0.5f * u + oy, card.width * u, card.height * u), card, ScaleMode.StretchToFill, true);
				} else {
					Ui.Text(new Rect(x0 + ox, cy - 90 * u + oy, w, 100 * u), title, 84 * u, Theme.HudText, TextAnchor.MiddleCenter, false, 1.5f * u, new Color(0f, 0f, 0f, 0.6f), true);
					Ui.Text(new Rect(x0 + ox, cy + 4 * u + oy, w - 46 * u, 50 * u), artist, 38 * u, Theme.HudText, TextAnchor.MiddleRight, false, 1.2f * u, new Color(0f, 0f, 0f, 0.6f), true);
				}
				Ui.Text(new Rect(x0 + 34 * u + ox, py - 16 * u + oy, 400 * u, 32 * u), "Player   " + player, 24 * u, Theme.HudText, TextAnchor.MiddleLeft,
				        false, 1f * u, new Color(0f, 0f, 0f, 0.6f));
				GUI.EndClip();
				// the text version's rule under the title, from the left edge (a card has its own)
				float ruleEnd = x0 + w * 0.62f;
				if (card == null && ruleEnd > from)
					Ui.Fill(new Rect(Mathf.Max(from, x0 + 24 * u), cy + 20 * u, Mathf.Min(to, ruleEnd) - Mathf.Max(from, x0 + 24 * u), 2 * u), Theme.HudText);
			}
			// the white bar at the reveal's edge (over the title's rows and the artist's), and the block that sweeps it away
			if (pin < 1f) {
				Ui.Fill(new Rect(to - bar, cy - 100 * u, bar, 130 * u), Theme.HudText);
				Ui.Fill(new Rect(to - bar, cy + 40 * u, bar, 56 * u), Theme.HudText);
			}
			if (pout > 0f) {
				float bx = Mathf.Max(x0, from - 160 * u * (1f - pout));
				Ui.Fill(new Rect(bx, cy - 100 * u, from - bx, 130 * u), Theme.HudText);
				Ui.Fill(new Rect(bx, cy + 40 * u, from - bx, 56 * u), Theme.HudText);
				Ui.Fill(new Rect(x0, py - 12 * u, from - x0, 24 * u), Theme.A(Theme.HudText, 0.9f * (1f - pout)));
			}
		}

		/// <summary>The play's item on the HUD, where Wai Wai Party puts it (layout element 48 at (403, 120) of the
		/// 720 x 1280 frame; the mirrored table's (301, 120), REVERSE's (301, 1136)): its icon, 32 x 32, centred
		/// 19 left of and 10 below it, and for SAFE / SUPER SAFE / BREAK the uses left beside it (docs/items.md 7).</summary>
		static void ItemPanel(PlaySession play, Rect b, float u, bool mx, bool my)
		{
			int id = play.Mods.Slot;
			if (id == PlayItems.None) return;
			float ex = b.x + (mx ? 301f : 403f) * u, ey = my ? b.yMax - (120f + 24f) * u : b.y + 120f * u;
			Rect ir = new Rect(ex - 19f * u - 16f * u, ey + 10f * u - 16f * u, 32f * u, 32f * u);
			if (play.ItemIcon != null) {
				if (UnityEngine.Event.current.type == EventType.Repaint) GUI.DrawTexture(ir, play.ItemIcon, ScaleMode.ScaleToFit, true);
			} else {
				DotFont.Draw(ir.xMax, ir.center.y, 12f * u, PlayItems.Name(id), Theme.HudText, DotFont.Style.Dots, TextAnchor.MiddleRight);
			}
			int left = play.State.ItemLeft;
			if (left >= 0) {
				Color c = left == 0 ? Theme.Miss : Theme.HudText;
				DotFont.Draw(ex + 8f * u, ey + 12f * u, 14f * u, "x", c, DotFont.Style.Dots, TextAnchor.MiddleCenter);
				DotFont.Draw(ex + 21f * u, ey + 12f * u, 20f * u, left.ToString(), c, DotFont.Style.Blocks, TextAnchor.MiddleLeft);
			}
		}

		static Color Rainbow(int i, float t, float sat)
		{
			return Color.HSVToRGB(Mathf.Repeat(i * 0.11f + t * 0.25f, 1f), sat, 1f);
		}

		/// <summary>The overlay of one frame of play.  vp: the play area in GUI space;
		/// rider: the rider's GUI position (NaN when off screen).</summary>
		public static void Play(PlaySession play, Rect vp, Vector2 rider, string player, string title, string artist,
		                        string chart, Color chartColor, Settings st, Texture2D card)
		{
			Rect b = Frame(vp);
			float u = b.width / 720f;
			PlayState ps = play.State;
			double t = play.NowSeconds;
			Color dim = Theme.HudDim, fg = Theme.HudText;
			// the items: MIRROR / REVERSE mirror the layout (Wai Wai Party's mirrored layout tables: each
			// element's box x' = W - x - w, REVERSE y too; the text still reads normally); NO INFO hides the
			// score, the gauge, the item and the judgements (docs/items.md 5)
			PlayItems.Mods md = play.Mods;
			bool mx = md.Mirror || md.Reverse, my = md.Reverse, info = !md.NoInfo;
			Func<float, float> X = x => mx ? b.x + b.xMax - x : x;
			Func<float, float> Y = y => my ? b.y + b.yMax - y : y;
			Func<Rect, Rect> R = r => new Rect(mx ? b.x + b.xMax - r.xMax : r.x, my ? b.y + b.yMax - r.yMax : r.y, r.width, r.height);
			Func<TextAnchor, TextAnchor> A = a => !mx ? a : a == TextAnchor.MiddleLeft ? TextAnchor.MiddleRight : a == TextAnchor.MiddleRight ? TextAnchor.MiddleLeft : a;

			// ---- the top band ----
			DotFont.Draw(X(b.x + 250 * u), Y(b.y + 44 * u), 14 * u, "PLAYER", dim, DotFont.Style.Dots, A(TextAnchor.MiddleLeft));
			Text(R(new Rect(b.x + 262 * u, b.y + 52 * u, 255 * u, 26 * u)), player, (int)(22 * u), fg, A(TextAnchor.MiddleLeft), FontStyle.Normal, 1f);
			// the chart (HARD, AUTO) on the PLAYER row's right, above the title, so a long title has the
			// width (GC1EX's rule under the name, a thing of that version, is left out)
			DotFont.Draw(X(b.xMax - 18 * u), Y(b.y + 60 * u), 20 * u, chart, chartColor, DotFont.Style.Dots, A(TextAnchor.MiddleRight));
			Text(R(new Rect(b.x + 24 * u, b.y + 80 * u, b.width - 48 * u, 34 * u)), title, Fit(title, (int)(28 * u), b.width - 48 * u), fg, TextAnchor.MiddleCenter, FontStyle.Normal, 1.5f);
			if (info) {
				DotFont.Draw(X(b.xMax - 32 * u), Y(b.y + 131 * u), 17 * u, "SCORE:" + Score(ps.Score), fg, DotFont.Style.Dots, A(TextAnchor.MiddleRight));
				DotFont.Draw(X(b.x + 30 * u), Y(b.y + 153 * u), 17 * u, "GROOVE", fg, DotFont.Style.Dots, A(TextAnchor.MiddleLeft));
				Rect g = R(new Rect(b.x + 130 * u, b.y + 145 * u, b.width - 162 * u, 15 * u));
				Box(new Rect(g.x - u, g.y - u, g.width + 2 * u, g.height + 2 * u), new Color(0f, 0f, 0f, 0.5f));
				Box(g, Theme.GaugeBack);
				float gauge = Mathf.Clamp01(ps.Gauge / 100f);
				bool clear = ps.Gauge >= 70f;
				Box(new Rect(g.x, g.y, g.width * gauge, g.height), clear ? Theme.GaugeClear : Theme.Gauge);
				for (int k = 1; k < 5; k++)                                    // the gauge's segments
					Box(new Rect(g.x + g.width * k / 5f - u * 0.5f, g.y, Mathf.Max(1f, u), g.height), new Color(0.15f, 0.16f, 0.2f, 0.7f));
				Box(new Rect(g.x + g.width * 0.7f - u, g.y - 3 * u, 2 * u, g.height + 6 * u), fg);
				ItemPanel(play, b, u, mx, my);
			}

			// ---- the song's title over the lead-in: wiped in and out by a white bar ----
			if (t < IntroOut + 0.45) Intro(b, u, t, player, title, artist, card);

			// ---- the judgement, fixed ----
			if (info && !double.IsNaN(play.Judge.Born) && t - play.Judge.Born < 0.8) {
				float age = (float)(t - play.Judge.Born);
				float pop = 1f + 0.18f * Mathf.Clamp01(1f - age / 0.07f);
				Color c = JudgeColor(play.Judge.Result);
				c.a = Mathf.Clamp01((0.8f - age) / 0.2f);
				DotFont.Draw(X(b.xMax - 8 * u), Y(b.y + b.height * 0.305f), 64 * u * pop, JudgeWord(play.Judge.Result), c, DotFont.Style.Dots,
				             A(TextAnchor.MiddleRight), null, 0.35f);
			}
			if (info && ps.Chain > 0) {
				float y = Y(b.y + b.height * 0.379f);
				DotFont.Draw(X(b.xMax - 128 * u), y, 42 * u, ps.Chain.ToString(), fg, DotFont.Style.Blocks, A(TextAnchor.MiddleRight));
				DotFont.Draw(X(b.xMax - 112 * u), y + 5 * u, 17 * u, "CHAIN", fg, DotFont.Style.Dots, A(TextAnchor.MiddleLeft));
				// every hundred: the number large over it, shrinking away
				if (!double.IsNaN(play.Hundred.Born) && t - play.Hundred.Born < 0.45) {
					float k = 1f - (float)(t - play.Hundred.Born) / 0.45f;
					DotFont.Draw(X(b.xMax - 128 * u + 40 * u * k), y, 42 * u * (1f + 1.8f * k), play.Hundred.Result.ToString(), Theme.A(fg, 0.75f * k),
					             DotFont.Style.Blocks, A(TextAnchor.MiddleRight));
				}
			}

			// ---- FEVER / TRANCE ----
			if (info && !double.IsNaN(play.Tier.Born) && t - play.Tier.Born < 2.4 && play.Tier.Result > 0) {
				float age = (float)(t - play.Tier.Born);
				float a = Mathf.Clamp01(age / 0.15f) * Mathf.Clamp01((2.4f - age) / 0.6f);
				float y = Y(b.y + b.height * 0.48f);
				bool trance = play.Tier.Result >= 2;
				float tt = (float)t;
				Func<int, Color> col = null;
				if (trance) col = i => Rainbow(i, tt, 0.6f);
				DotFont.Draw(b.x + b.width * 0.5f, y, 70 * u, trance ? "TRANCE" : "FEVER", Theme.A(Theme.Fever, a * 0.85f),
				             DotFont.Style.Dots, TextAnchor.MiddleCenter, col, 0.25f);
				DotFont.Draw(b.x + b.width * 0.5f, y + 72 * u, 32 * u, trance ? "CHAIN x4" : "CHAIN x2", Theme.A(Theme.Fever * 0.95f, a * 0.8f),
				             DotFont.Style.Dots, TextAnchor.MiddleCenter);
			}

			// ---- at the rider: AD-LIB beside it, FAST / SLOW above it (mirrored with the picture) ----
			if (info && !float.IsNaN(rider.x)) {
				float sx = mx ? -1f : 1f, sy = my ? -1f : 1f;
				if (!double.IsNaN(play.Adlib.Born) && t - play.Adlib.Born < 0.6) {
					float age = (float)(t - play.Adlib.Born);
					Color c = CAdlib;
					c.a = Mathf.Clamp01((0.6f - age) / 0.2f);
					DotFont.Draw(rider.x + sx * 38 * u, rider.y + sy * 34 * u, 28 * u, "AD-LIB", new Color(0f, 0f, 0f, 0.7f * c.a), DotFont.Style.Dots, A(TextAnchor.MiddleLeft));
					DotFont.Draw(rider.x + sx * 36 * u, rider.y + sy * 32 * u, 28 * u, "AD-LIB", c, DotFont.Style.Dots, A(TextAnchor.MiddleLeft), null, 0.3f);
				}
				if (st.showFastSlow && !double.IsNaN(play.Timing.Born) && t - play.Timing.Born < 0.45) {
					float age = (float)(t - play.Timing.Born);
					Color c = play.Timing.Fast ? CFast : CSlow;
					c.a = Mathf.Clamp01((0.45f - age) / 0.15f);
					DotFont.Draw(rider.x, rider.y - sy * (64 * u + age * 24 * u), 22 * u, play.Timing.Fast ? "FAST" : "SLOW", c, DotFont.Style.Dots,
					             TextAnchor.MiddleCenter, null, 0.3f);
				}
			}

			// ---- the end: once every mark is judged ----
			if (!double.IsNaN(play.Done.Born)) {
				float age = (float)(t - play.Done.Born);
				float a = Mathf.Clamp01(age / 0.3f);
				string word = play.Done.Result == 3 ? "PERFECT" : play.Done.Result == 2 ? "FULL CHAIN" : play.Done.Result == 1 ? "CLEAR" : "FAILED";
				float tt = (float)t;
				Func<int, Color> col = null;
				if (play.Done.Result >= 2) col = i => Rainbow(i, tt, play.Done.Result == 3 ? 0.55f : 0.35f);
				DotFont.Draw(b.x + b.width * 0.5f, b.y + b.height * 0.5f, 62 * u, word,
				             play.Done.Result == 0 ? Theme.A(Theme.EndFailed, a) : Theme.A(fg, a), DotFont.Style.Dots,
				             TextAnchor.MiddleCenter, col, 0.3f);
			}
		}
	}
}
