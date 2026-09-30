// ResultScreen.cs -- RESULT, after the arcade's: the song's band and chart,
// the stamp (PERFECT / FULL CHAIN / NO MISS / CLEAR / FAILED) dropping in,
// the judgement counts in their colours with AD-LIB and MAX CHAIN and their
// badges, the score's parts (play, chain, clear bonus), and the total with
// its rate -- counting up, then NEW RECORD when it is the chart's best.
using UnityEngine;
using Ugcc.Core;

namespace Ugcc
{
	public sealed class ResultScreen
	{
		Game game;
		Song song;
		int slot;
		Result r;
		bool best, auto;
		int before;
		string chartName = "";

		public void Open(Game g, Song s, int chartSlot, string name, Result res, bool newBest, int previous, bool autoplay)
		{
			game = g;
			song = s;
			slot = chartSlot;
			chartName = name;
			r = res;
			best = newBest;
			before = previous;
			auto = autoplay;
		}

		static string OneLine(string s) { return s == null ? "" : s.Replace("\r", "").Replace('\n', ' '); }

		public void Draw(float t)
		{
			float u = Ui.Unit, W = Screen.width, H = Screen.height;
			Ui.Page(t);
			float y = Ui.Header("RESULT", game.KindName.ToUpperInvariant(), u);

			// the song's band
			float bh = 130 * u, by = y + 14 * u;
			Ui.HGrad(new Rect(0, by + 12 * u, W * 0.75f, 70 * u), new Color(0.93f, 0.2f, 0.36f), new Color(0.98f, 0.75f, 0.8f, 0.15f));
			Rect jr = new Rect(Mathf.Max(30 * u, W * 0.1f), by, bh - 10 * u, bh - 10 * u);
			Ui.Fill(new Rect(jr.x - 4 * u, jr.y - 4 * u, jr.width + 8 * u, jr.height + 8 * u), new Color(0.35f, 0.4f, 0.5f));
			Jackets.Draw(jr, song, true);
			float tx = jr.xMax + 20 * u;
			Ui.Fit(new Rect(tx, by + 12 * u, W - tx - 40 * u, 70 * u), OneLine(song.Title), 40 * u, Color.white, TextAnchor.MiddleLeft, true, 2f * u, new Color(0.55f, 0.1f, 0.2f, 0.9f));
			Ui.Fit(new Rect(tx, by + 84 * u, W * 0.5f, 34 * u), OneLine(song.Artist), 24 * u, Ui.Ink, TextAnchor.MiddleLeft);
			Rect dp = new Rect(W - 380 * u, by + 86 * u, 330 * u, 36 * u);
			Ui.Hex(dp, 14 * u, Color.Lerp(Ui.DiffColor(slot), Color.white, 0.35f), Ui.DiffColor(slot));
			Ui.Text(dp, chartName + "   LEVEL " + song.Info.Level(slot), 22 * u, Ui.Ink, TextAnchor.MiddleCenter, true);
			y = by + bh + 10 * u;

			// the stamp
			Clear c = Records.ClearOf(r);
			string stamp = c == Clear.Perfect ? "PERFECT" : c == Clear.FullChain ? "FULL CHAIN" : c == Clear.NoMiss ? "NO MISS" : c == Clear.Cleared ? "CLEAR" : "FAILED";
			float st = Mathf.Clamp01((t - 0.3f) / 0.35f);
			float scale = 1f + 1.2f * (1f - Mathf.SmoothStep(0f, 1f, st));
			float sh = 110 * u * scale;
			if (st > 0f) {
				float sw = DotFont.Width(stamp, sh);
				float x0 = (W - sw) * 0.5f;
				bool rainbow = c >= Clear.FullChain;
				Color baseC = c == Clear.Failed ? new Color(0.5f, 0.5f, 0.6f, st) : c == Clear.NoMiss ? new Color(1f, 0.65f, 0.25f, st) : c == Clear.Cleared ? new Color(0.35f, 0.65f, 1f, st) : new Color(1f, 1f, 1f, st);
				float tt = t;
				DotFont.Draw(x0, y + 70 * u, sh, stamp, baseC, DotFont.Style.Dots, TextAnchor.MiddleLeft,
				             rainbow ? (System.Func<int, Color>)(i => Color.HSVToRGB(Mathf.Repeat(i * 0.12f + tt * 0.15f, 1f), 0.45f, 1f)) : null, 0.25f);
			}
			y += 150 * u;

			// the panels: counts on the left, the score on the right (stacked on a tall screen)
			bool tall = H > W * 1.1f;
			float pw = tall ? Mathf.Min(W - 80 * u, 760 * u) : Mathf.Min((W - 120 * u) * 0.5f, 720 * u);
			Rect left = tall ? new Rect((W - pw) * 0.5f, y, pw, 330 * u) : new Rect(W * 0.5f - pw - 20 * u, y, pw, 360 * u);
			Rect right = tall ? new Rect(left.x, left.yMax + 20 * u, pw, 330 * u) : new Rect(W * 0.5f + 20 * u, y, pw, 360 * u);
			Counts(left, u, t);
			Scores(right, u, t);

			string foot = auto ? "AUTOPLAY: this play is not recorded." :
			              best ? "NEW RECORD!   (" + Ui.Grouped(before) + " before)" : "Best " + Ui.Grouped(before);
			Ui.HelpBar("This play's result.   " + foot, "Enter / F / J / Esc: back to the songs     F1 screen", u);
		}

		void Counts(Rect p, float u, float t)
		{
			Ui.VGrad(p, new Color(0.32f, 0.3f, 0.33f, 0.94f), new Color(0.22f, 0.2f, 0.23f, 0.94f));
			Ui.Frame(p, new Color(0.9f, 0.3f, 0.45f, 0.8f), 2f * u);
			string[] names = { "GREAT", "COOL", "GOOD", "MISS" };
			int[] vals = { r.Great, r.Cool, r.Good, r.Miss };
			Color[] cols = { Hud.CGreat, Hud.CCool, Hud.CGood, Hud.CMiss };
			float lh = (p.height - 40 * u) / 6f, x = p.x + 40 * u, vx = p.xMax - 60 * u;
			float k = Mathf.Clamp01((t - 0.6f) / 0.6f);
			for (int i = 0; i < 4; i++) {
				float yy = p.y + 20 * u + i * lh;
				DotFont.Draw(x, yy + lh * 0.5f, lh * 0.55f, names[i], cols[i], DotFont.Style.Dots, TextAnchor.MiddleLeft);
				DotFont.Draw(vx, yy + lh * 0.5f, lh * 0.55f, Mathf.RoundToInt(vals[i] * k).ToString(), Color.white, DotFont.Style.Blocks, TextAnchor.MiddleRight);
			}
			float y5 = p.y + 20 * u + 4 * lh;
			DotFont.Draw(x, y5 + lh * 0.5f, lh * 0.55f, "AD-LIB", Hud.CAdlib, DotFont.Style.Dots, TextAnchor.MiddleLeft);
			string ad = r.AdlibTotal > 0 ? r.AdlibPct + "%" : "-";
			DotFont.Draw(vx, y5 + lh * 0.5f, lh * 0.55f, ad, Color.white, DotFont.Style.Blocks, TextAnchor.MiddleRight);
			if (r.AdlibTotal > 0) Ui.Text(new Rect(x + 200 * u, y5, 200 * u, lh), r.AdlibHit + " / " + r.AdlibTotal, lh * 0.4f, new Color(0.8f, 0.8f, 0.85f), TextAnchor.MiddleLeft);
			float y6 = y5 + lh;
			DotFont.Draw(x, y6 + lh * 0.5f, lh * 0.5f, "MAX CHAIN", Color.white, DotFont.Style.Dots, TextAnchor.MiddleLeft);
			DotFont.Draw(vx, y6 + lh * 0.5f, lh * 0.55f, Ui.Grouped(Mathf.RoundToInt(r.MaxChain * k)), Color.white, DotFont.Style.Blocks, TextAnchor.MiddleRight);
			// the badges between the names and the numbers
			float bw = Mathf.Min(170 * u, p.width * 0.26f), bx = p.center.x - bw * 0.35f;
			if (r.NoMiss != 0) Ui.ClearBadge(new Rect(bx, p.y + 20 * u + 3 * lh + lh * 0.2f, bw, lh * 0.6f), Clear.NoMiss, u);
			if (r.FullChain != 0) Ui.ClearBadge(new Rect(bx, y6 + lh * 0.2f, bw, lh * 0.6f), Clear.FullChain, u);
		}

		void Scores(Rect p, float u, float t)
		{
			Rect top = new Rect(p.x, p.y, p.width, p.height * 0.52f);
			Ui.VGrad(top, new Color(0.32f, 0.3f, 0.33f, 0.94f), new Color(0.22f, 0.2f, 0.23f, 0.94f));
			Ui.Frame(top, new Color(0.9f, 0.3f, 0.45f, 0.8f), 2f * u);
			string[] names = { "PLAY SCORE", "CHAIN SCORE", "CLEAR BONUS" };
			float[] vals = { r.Base, r.ChainScore, r.ClearBonus };
			float lh = (top.height - 30 * u) / 3f, k = Mathf.Clamp01((t - 0.9f) / 0.8f);
			for (int i = 0; i < 3; i++) {
				float yy = top.y + 15 * u + i * lh;
				Ui.Text(new Rect(top.x + 40 * u, yy, top.width * 0.5f, lh), names[i], lh * 0.42f, new Color(0.9f, 0.9f, 0.95f), TextAnchor.MiddleLeft);
				DotFont.Draw(top.xMax - 50 * u, yy + lh * 0.5f, lh * 0.5f, Ui.Grouped(Mathf.RoundToInt(vals[i] * k)), Color.white, DotFont.Style.Blocks, TextAnchor.MiddleRight);
			}
			// the total with its rate
			Rect tot = new Rect(p.x + p.width * 0.06f, top.yMax + 18 * u, p.width * 0.94f, p.height - top.height - 18 * u);
			Ui.Slant(tot, -24 * u, new Color(0.3f, 0.28f, 0.31f, 0.96f), new Color(0.18f, 0.17f, 0.19f, 0.96f));
			Ui.HGrad(new Rect(tot.x, tot.y, tot.width * 0.6f, 30 * u), new Color(0.93f, 0.2f, 0.36f), new Color(0.93f, 0.2f, 0.36f, 0f));
			Ui.Text(new Rect(tot.x + 20 * u, tot.y, 300 * u, 30 * u), "Total Score", 20 * u, Color.white, TextAnchor.MiddleLeft, true);
			int total = Mathf.RoundToInt(r.Total * Mathf.Clamp01((t - 1.2f) / 0.9f));
			float rs = tot.height - 40 * u;
			Rect rb = new Rect(tot.xMax - rs - 24 * u, tot.y + 30 * u, rs, rs);
			string digits = Ui.Grouped(total);
			float right = rb.x - 24 * u, room = right - tot.x - 40 * u;
			float dh = Mathf.Min((tot.height - 30 * u) * 0.55f, room / Mathf.Max(1f, DotFont.Width("1,000,000", 1f)));
			DotFont.Draw(right, tot.y + 30 * u + (tot.height - 30 * u) * 0.5f, dh, digits, Color.white, DotFont.Style.Blocks, TextAnchor.MiddleRight);
			Ui.Text(new Rect(rb.x - 90 * u, tot.y, rs + 90 * u, 30 * u), "Rate", 20 * u, Color.white, TextAnchor.MiddleRight, true);
			if (t > 2.1f) Ui.RankBadge(rb, Records.Rank(Mathf.RoundToInt(r.Total)), u);
			else Ui.RankBadge(rb, "", u);
			if (best && !auto && t > 2.3f) {
				float blink = 0.6f + 0.4f * Mathf.Sin(t * 6f);
				DotFont.Draw(tot.center.x, tot.yMax + 26 * u, 30 * u, "NEW RECORD", new Color(1f, 0.85f, 0.2f, blink), DotFont.Style.Dots, TextAnchor.MiddleCenter, null, 0.3f);
			}
		}
	}
}
