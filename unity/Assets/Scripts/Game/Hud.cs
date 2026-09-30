// Hud.cs -- the play screen's overlay in the arcade's layout (a 720 x 1280
// portrait frame): the song and chart across the top, SCORE right-aligned
// over the GROOVE gauge, the judgement word at a fixed place on the right a
// third of the way down with the CHAIN under it, and FAST / SLOW at the rider
// for a hit that was not GREAT (an option).  In the 1:1 and free modes the
// same layout sits in the play area's centre, at most as wide as it is tall.
// Every size is in frame units (u = the box's width / 720), so nothing clips
// whatever the window.
using System;
using UnityEngine;
using Ugcc.Core;

namespace Ugcc
{
	public static class Hud
	{
		static GUIStyle text;
		static Texture2D white;

		static readonly Color CGreat = new Color(1f, 0.9f, 0.25f), CCool = new Color(1f, 0.35f, 0.9f);
		static readonly Color CGood = new Color(0.3f, 0.82f, 1f), CMiss = new Color(0.45f, 0.5f, 1f);
		static readonly Color CAdlib = new Color(1f, 0.45f, 0.25f), CFast = new Color(0.3f, 0.9f, 1f), CSlow = new Color(1f, 0.35f, 0.75f);

		static void Init()
		{
			if (text != null) return;
			text = new GUIStyle(GUI.skin.label) { richText = false, clipping = TextClipping.Overflow, wordWrap = false };
			white = new Texture2D(1, 1);
			white.SetPixel(0, 0, Color.white);
			white.Apply();
		}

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

		static string Score(float v)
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

		/// <summary>The overlay of one frame of play.  vp: the play area in GUI space;
		/// rider: the rider's GUI position (NaN when off screen).</summary>
		public static void Play(PlaySession play, Rect vp, Vector2 rider, string title, string chart, Color chartColor, Settings st)
		{
			Rect b = Frame(vp);
			float u = b.width / 720f;
			PlayState ps = play.State;

			// the top band
			Text(new Rect(b.x, b.y + 10 * u, b.width, 34 * u), title, (int)(26 * u), Color.white, TextAnchor.MiddleCenter);
			Text(new Rect(b.x, b.y + 10 * u, b.width - 20 * u, 34 * u), chart, (int)(24 * u), chartColor, TextAnchor.MiddleRight, FontStyle.BoldAndItalic);
			Text(new Rect(b.x, b.y + 46 * u, b.width - 20 * u, 40 * u), "SCORE : " + Score(ps.Score), (int)(30 * u), Color.white, TextAnchor.MiddleRight, FontStyle.BoldAndItalic);
			Text(new Rect(b.x + 18 * u, b.y + 88 * u, 120 * u, 26 * u), "GROOVE", (int)(20 * u), Color.white, TextAnchor.MiddleLeft, FontStyle.BoldAndItalic);
			Rect g = new Rect(b.x + 120 * u, b.y + 95 * u, b.width - 140 * u, 12 * u);
			Box(new Rect(g.x - u, g.y - u, g.width + 2 * u, g.height + 2 * u), new Color(0f, 0f, 0f, 0.6f));
			Box(g, new Color(1f, 1f, 1f, 0.15f));
			float gauge = Mathf.Clamp01(ps.Gauge / 100f);
			bool clear = ps.Gauge >= 70f;
			Box(new Rect(g.x, g.y, g.width * gauge, g.height), clear ? Color.HSVToRGB((float)(play.NowSeconds * 0.4 % 1.0), 0.55f, 1f) : new Color(0.45f, 0.85f, 1f));
			Box(new Rect(g.x + g.width * 0.7f - u, g.y - 3 * u, 2 * u, g.height + 6 * u), new Color(1f, 1f, 1f, 0.8f));

			// the judgement: fixed, right of centre, a third of the way down
			double t = play.NowSeconds;
			if (!double.IsNaN(play.Judge.Born) && t - play.Judge.Born < 0.8) {
				float age = (float)(t - play.Judge.Born);
				float pop = 1f + 0.22f * Mathf.Clamp01(1f - age / 0.08f);
				float alpha = Mathf.Clamp01((0.8f - age) / 0.2f);
				string word; Color c;
				if (play.Judge.Adlib) { word = "AD-LIB"; c = CAdlib; }
				else switch (play.Judge.Result) {
					case Judgement.Great: word = "GREAT"; c = CGreat; break;
					case Judgement.Cool: word = "COOL"; c = CCool; break;
					case Judgement.Good: word = "GOOD"; c = CGood; break;
					default: word = "MISS"; c = CMiss; break;
				}
				c.a = alpha;
				float h = 80 * u * pop;
				Text(new Rect(b.x + b.width * 0.45f, b.y + b.height * 0.29f - h * 0.5f, b.width * 0.53f, h), word, (int)(70 * u * pop), c,
				     TextAnchor.MiddleRight, FontStyle.BoldAndItalic, 3f * u);
			}
			if (ps.Chain > 0) {
				float y = b.y + b.height * 0.29f + 40 * u;
				string n = ps.Chain.ToString();
				Text(new Rect(b.x + b.width * 0.3f, y, b.width * 0.68f - 118 * u, 56 * u), n, (int)(48 * u), Color.white, TextAnchor.MiddleRight, FontStyle.BoldAndItalic, 2.5f * u);
				Text(new Rect(b.xMax - 114 * u, y + 12 * u, 110 * u, 40 * u), "CHAIN", (int)(24 * u), Color.white, TextAnchor.MiddleLeft, FontStyle.BoldAndItalic, 2f * u);
			}

			// FAST / SLOW at the rider
			if (st.showFastSlow && !float.IsNaN(rider.x) && !double.IsNaN(play.Timing.Born) && t - play.Timing.Born < 0.45) {
				float age = (float)(t - play.Timing.Born);
				Color c = play.Timing.Fast ? CFast : CSlow;
				c.a = Mathf.Clamp01((0.45f - age) / 0.15f);
				Text(new Rect(rider.x - 100 * u, rider.y - 92 * u - age * 30 * u, 200 * u, 40 * u), play.Timing.Fast ? "FAST" : "SLOW",
				     (int)(28 * u), c, TextAnchor.MiddleCenter, FontStyle.BoldAndItalic, 2f * u);
			}
		}
	}
}
