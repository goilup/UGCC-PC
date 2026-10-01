// ResultScreen.cs -- RESULT, after the arcade's: the song's band and chart,
// the big word (PERFECT / FULL CHAIN / NO MISS / CLEAR / FAILED: GC4 spells it
// out letter by letter, GC3 drops it in), then the judgement counts in their
// colours with AD-LIB and MAX CHAIN, the score's parts (play, chain, clear
// bonus) one after another, and the total counting up to its rate -- NEW
// RECORD when it is the chart's best.  Leaving, "Let's play the next tune!"
// slides in across the page.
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
		float leaveAt = -1f;

		public const float LeaveSeconds = 1.1f;
		static float Now { get { return Time.realtimeSinceStartup; } }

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
			leaveAt = -1f;
		}

		/// <summary>The player has asked to go on: the banner, then SELECT MUSIC (Gone).</summary>
		public void Leave() { if (leaveAt < 0f) leaveAt = Now; }
		public bool Leaving { get { return leaveAt >= 0f; } }
		public bool Gone { get { return leaveAt >= 0f && Now - leaveAt >= LeaveSeconds; } }

		static string OneLine(string s) { return s == null ? "" : s.Replace("\r", "").Replace('\n', ' '); }

		public void Draw(float t)
		{
			float u = Ui.Unit, W = Screen.width, H = Screen.height;
			bool gc4 = Ui.Gc4, tall = Ui.Tall;
			Ui.Page(Time.realtimeSinceStartup);
			Ui.Wash(t);
			Ui.Navigator(u, t);
			float y = Ui.Header("RESULT", game.KindName.ToUpperInvariant(), u, t, Ui.Tune);

			// the song's band, and the chart on a ribbon at its right
			float ba = Motion.Card(t);
			using (Ui.Layer(ba, new Vector2((1f - ba) * -50f * u, 0f))) {
				y = Ui.SongBand(song, y + 14 * u, u);
				Rect dp = new Rect(W - 400 * u, y - 18 * u, 370 * u, 40 * u);
				Color dc = Ui.DiffColor(slot);
				Ui.Hex(dp, 14 * u, Color.Lerp(dc, Color.white, 0.35f), dc);
				Ui.Text(dp, chartName + "     LEVEL " + song.Info.Level(slot), 22 * u, Color.white, TextAnchor.MiddleCenter, true, 1.4f * u, Theme.A(Color.Lerp(dc, Color.black, 0.5f), 0.9f));
			}
			y += 16 * u;

			// the big word
			Clear c = Records.ClearOf(r);
			string stamp = c == Clear.Perfect ? "PERFECT" : c == Clear.FullChain ? "FULL CHAIN" : c == Clear.NoMiss ? "NO MISS" : c == Clear.Cleared ? "CLEAR" : "FAILED";
			float sh = (tall ? 120f : 100f) * u;
			if (gc4) Word(stamp, new Rect(0, y, W, sh), sh, c, t, u);
			else Dropped(stamp, y + 16 * u, c, t, u);
			y += sh + 20 * u;

			// the panels: counts and scores (side by side on a wide screen)
			float bottom = Ui.HelpBarTop("[Enter|South] Next", "", u) - 20 * u;
			float pw = tall ? Mathf.Min(W - 80 * u, 880 * u) : Mathf.Min((W - 120 * u) * 0.5f, 760 * u);
			Rect left, right;
			if (tall) {
				float ph = Mathf.Min(330 * u, (bottom - y) * 0.48f);
				left = new Rect((W - pw) * 0.5f, y, pw, ph);
				right = new Rect(left.x, left.yMax + 20 * u, pw, Mathf.Min(360 * u, bottom - left.yMax - 20 * u));
			} else {
				float ph = Mathf.Min(380 * u, bottom - y);
				left = new Rect(W * 0.5f - pw - 20 * u, y, pw, ph);
				right = new Rect(W * 0.5f + 20 * u, y, pw, ph);
			}
			Counts(left, u, t);
			Scores(right, u, t);

			string foot = auto ? "AUTOPLAY: this play won't be saved." :
			              best ? "NEW RECORD!   Your best was " + Ui.Grouped(before) + "." : before > 0 ? "Your best: " + Ui.Grouped(before) + "." : "";
			Ui.HelpBar("Here are your results." + (foot.Length > 0 ? "   " + foot : ""), "[Enter F J|South] Next   [Esc|East] Skip", "", u, t);
			if (leaveAt >= 0f) NextTune(Now - leaveAt, u);
		}

		/// <summary>GC4's word: big cream-gold letters with a pink rim, each popping in after the one before.</summary>
		void Word(string word, Rect area, float size, Clear c, float t, float u)
		{
			float total = Ui.TextWidth(word, size, true);
			if (total > area.width * 0.9f) { size *= area.width * 0.9f / total; total = Ui.TextWidth(word, size, true); }
			float x = area.center.x - total * 0.5f, cy = area.center.y;
			bool failed = c == Clear.Failed, rainbow = c >= Clear.FullChain;
			Color top = failed ? Color.Lerp(Theme.FailedTop, Color.white, 0.5f) : Theme.StampTop, bottom = failed ? Theme.FailedTop : Theme.StampBottom;
			Color rim = failed ? Theme.FailedBottom : Theme.StampRim;
			for (int i = 0; i < word.Length; i++) {
				string ch = word.Substring(i, 1);
				float w = Ui.TextWidth(word.Substring(0, i + 1), size, true) - Ui.TextWidth(word.Substring(0, i), size, true);
				if (ch != " ") {
					float a = Motion.Out(t, 0.4f + 0.065f * i, 0.16f), s = Mathf.Lerp(1.6f, 1f, Motion.Out(t, 0.4f + 0.065f * i, 0.2f));
					Color ri = rainbow ? Color.HSVToRGB(Mathf.Repeat(0.9f + i * 0.08f + t * 0.1f, 1f), 0.65f, 1f) : rim;
					Rect lr = new Rect(x - size * 0.2f, cy - size * 0.75f, w + size * 0.4f, size * 1.5f);
					using (Ui.Pop(a, s, lr.center)) {
						Ui.Text(lr, ch, size, Theme.A(Color.white, 0.85f), TextAnchor.MiddleCenter, true, 6f * u, Theme.A(Color.white, 0.85f));
						Ui.Text(lr, ch, size, bottom, TextAnchor.MiddleCenter, true, 2.5f * u, ri);
						// the upper half lighter: the letter again, clipped to its top
						if (UnityEngine.Event.current.type == EventType.Repaint) {
							Rect clip = new Rect(lr.x, lr.y, lr.width, lr.height * 0.5f);
							GUI.BeginGroup(clip);
							Ui.Text(new Rect(0, 0, lr.width, lr.height), ch, size, top, TextAnchor.MiddleCenter, true);
							GUI.EndGroup();
						}
					}
				}
				x += w;
			}
			// a glint across once all are in
			float g = (t - 0.4f - 0.065f * word.Length - 0.15f) / 0.5f;
			Ui.Flash(new Rect(area.center.x - total * 0.5f - 20 * u, area.y, total + 40 * u, area.height), g);
		}

		/// <summary>GC3's word: dotted letters dropping in from large.</summary>
		void Dropped(string stamp, float y, Clear c, float t, float u)
		{
			float W = Screen.width;
			float st = Mathf.Clamp01((t - 0.3f) / 0.35f);
			float scale = 1f + 1.2f * (1f - Mathf.SmoothStep(0f, 1f, st));
			float sh = 110 * u * scale;
			if (st <= 0f) return;
			float sw = DotFont.Width(stamp, sh);
			float x0 = (W - sw) * 0.5f;
			bool rainbow = c >= Clear.FullChain;
			Color baseC = Theme.A(c == Clear.Failed ? Theme.FailedTop : c == Clear.NoMiss ? Theme.NoMissTop : c == Clear.Cleared ? Theme.ClearBottom : Theme.PanelText, st);
			float tt = t;
			DotFont.Draw(x0, y + 60 * u, sh, stamp, baseC, DotFont.Style.Dots, TextAnchor.MiddleLeft,
			             rainbow ? (System.Func<int, Color>)(i => Color.HSVToRGB(Mathf.Repeat(i * 0.12f + tt * 0.15f, 1f), 0.45f, 1f)) : null, 0.25f);
		}

		/// <summary>A count rising to `v` over 0.35 s from `at`.</summary>
		static int Up(float v, float t, float at) { return Mathf.RoundToInt(v * Motion.Out(t, at, 0.35f)); }

		void Counts(Rect p, float u, float t)
		{
			float pa = Motion.Out(t, 0.25f, 0.25f);
			using (Ui.Fade(pa)) {
				Ui.VGrad(p, Theme.PanelTop, Theme.PanelBottom);
				Ui.Frame(p, Theme.PanelFrame, 2f * u);
			}
			string[] names = { "GREAT", "COOL", "GOOD", "MISS" };
			int[] vals = { r.Great, r.Cool, r.Good, r.Miss };
			Color[] cols = { Hud.CGreat, Hud.CCool, Hud.CGood, Hud.CMiss };
			float lh = (p.height - 40 * u) / 6f, x = p.x + 40 * u, vx = p.xMax - 60 * u;
			for (int i = 0; i < 6; i++) {
				float at = 0.9f + 0.08f * i, a = Motion.Out(t, at, 0.18f);
				float yy = p.y + 20 * u + i * lh;
				using (Ui.Layer(a, new Vector2((1f - a) * -30f * u, 0f))) {
					if (i < 4) {
						DotFont.Draw(x, yy + lh * 0.5f, lh * 0.55f, names[i], cols[i], DotFont.Style.Dots, TextAnchor.MiddleLeft);
						DotFont.Draw(vx, yy + lh * 0.5f, lh * 0.55f, Up(vals[i], t, at).ToString(), Theme.PanelText, DotFont.Style.Blocks, TextAnchor.MiddleRight);
					} else if (i == 4) {
						DotFont.Draw(x, yy + lh * 0.5f, lh * 0.55f, "AD-LIB", Hud.CAdlib, DotFont.Style.Dots, TextAnchor.MiddleLeft);
						string ad = r.AdlibTotal > 0 ? Up(r.AdlibPct, t, at) + "%" : "-";
						DotFont.Draw(vx, yy + lh * 0.5f, lh * 0.55f, ad, Theme.PanelText, DotFont.Style.Blocks, TextAnchor.MiddleRight);
						if (r.AdlibTotal > 0) Ui.Text(new Rect(x + 200 * u, yy, 200 * u, lh), r.AdlibHit + " / " + r.AdlibTotal, lh * 0.4f, Theme.PanelLabel, TextAnchor.MiddleLeft);
					} else {
						Ui.Text(new Rect(x, yy, p.width * 0.5f, lh), "MAX CHAIN", lh * 0.46f, Theme.PanelText, TextAnchor.MiddleLeft);
						DotFont.Draw(vx, yy + lh * 0.5f, lh * 0.55f, Ui.Grouped(Up(r.MaxChain, t, at)), Theme.PanelText, DotFont.Style.Blocks, TextAnchor.MiddleRight);
					}
				}
			}
			// the badges between the names and the numbers
			float bw = Mathf.Min(170 * u, p.width * 0.26f), bx = p.center.x - bw * 0.35f, ba = Motion.Pop(t, 1.5f, 0.25f);
			if (r.NoMiss != 0) { Rect br = new Rect(bx, p.y + 20 * u + 3 * lh + lh * 0.2f, bw, lh * 0.6f); using (Ui.Pop(Mathf.Clamp01(ba), ba, br.center)) Ui.ClearBadge(br, Clear.NoMiss, u); }
			if (r.FullChain != 0) { Rect br = new Rect(bx, p.y + 20 * u + 5 * lh + lh * 0.2f, bw, lh * 0.6f); using (Ui.Pop(Mathf.Clamp01(ba), ba, br.center)) Ui.ClearBadge(br, Clear.FullChain, u); }
		}

		void Scores(Rect p, float u, float t)
		{
			Rect top = new Rect(p.x, p.y, p.width, p.height * 0.5f);
			using (Ui.Fade(Motion.Out(t, 0.3f, 0.25f))) {
				Ui.VGrad(top, Theme.PanelTop, Theme.PanelBottom);
				Ui.Frame(top, Theme.PanelFrame, 2f * u);
			}
			string[] names = { "PLAY SCORE", "CHAIN SCORE", "CLEAR BONUS" };
			float[] vals = { r.Base, r.ChainScore, r.ClearBonus };
			float lh = (top.height - 30 * u) / 3f;
			for (int i = 0; i < 3; i++) {
				float at = 1.45f + 0.14f * i, a = Motion.Out(t, at, 0.18f);
				float yy = top.y + 15 * u + i * lh;
				using (Ui.Layer(a, new Vector2((1f - a) * -30f * u, 0f))) {
					Ui.Text(new Rect(top.x + 40 * u, yy, top.width * 0.5f, lh), names[i], lh * 0.4f, Theme.PanelLabel, TextAnchor.MiddleLeft);
					DotFont.Draw(top.xMax - 50 * u, yy + lh * 0.5f, lh * 0.5f, Ui.Grouped(Up(vals[i], t, at)), Theme.PanelText, DotFont.Style.Blocks, TextAnchor.MiddleRight);
				}
			}
			// the total with its rate
			Rect tot = new Rect(p.x + p.width * 0.06f, top.yMax + 18 * u, p.width * 0.94f, p.height - top.height - 18 * u);
			float ta = Motion.Out(t, 1.9f, 0.22f);
			using (Ui.Layer(ta, new Vector2(0f, (1f - ta) * 20f * u))) {
				Ui.Slant(tot, -24 * u, Theme.PanelTop, Theme.PanelBottom);
				Ui.HGrad(new Rect(tot.x, tot.y, tot.width * 0.6f, 30 * u), Ui.Gc4 ? Theme.PerfectBottom : Theme.HeaderLeft, Theme.A(Ui.Gc4 ? Theme.PerfectBottom : Theme.HeaderLeft, 0f));
				Ui.Text(new Rect(tot.x + 20 * u, tot.y, 300 * u, 30 * u), "Total Score", 20 * u, Color.white, TextAnchor.MiddleLeft, true);
				int total = Up(r.Total * 1f, t, 2.0f);
				float rs = tot.height - 40 * u;
				Rect rb = new Rect(tot.xMax - rs - 24 * u, tot.y + 30 * u, rs, rs);
				string digits = Ui.Grouped(total);
				float right = rb.x - 24 * u, room = right - tot.x - 40 * u;
				float dh = Mathf.Min((tot.height - 30 * u) * 0.55f, room / Mathf.Max(1f, DotFont.Width("1,000,000", 1f)));
				DotFont.Draw(right, tot.y + 30 * u + (tot.height - 30 * u) * 0.5f, dh, digits, Theme.PanelText, DotFont.Style.Blocks, TextAnchor.MiddleRight);
				Ui.Text(new Rect(rb.x - 90 * u, tot.y, rs + 90 * u, 30 * u), "Rate", 20 * u, Theme.PanelLabel, TextAnchor.MiddleRight, true);
				float rp = Motion.Pop(t, 2.45f, 0.3f);
				if (t > 2.45f) using (Ui.Pop(Mathf.Clamp01((t - 2.45f) / 0.12f), Mathf.Lerp(2.2f, 1f, Mathf.Clamp01(rp)), rb.center)) Ui.RankBadge(rb, Records.Rank(Mathf.RoundToInt(r.Total)), u);
				else Ui.RankBadge(rb, "", u);
				if (best && !auto && t > 2.7f) {
					float blink = 0.6f + 0.4f * Mathf.Sin(t * 6f);
					DotFont.Draw(tot.center.x, tot.yMax + 26 * u, 30 * u, "NEW RECORD", Theme.A(Theme.NewRecord, blink), DotFont.Style.Dots, TextAnchor.MiddleCenter, null, 0.3f);
				}
			}
		}

		/// <summary>"Let's play the next tune!": a dark band, its two lines sliding in from opposite sides,
		/// then the page washing out.</summary>
		void NextTune(float e, float u)
		{
			float W = Screen.width, H = Screen.height;
			float open = Motion.Out(e, 0f, 0.18f) * (1f - Motion.InOut(e, LeaveSeconds - 0.3f, 0.25f));
			float bh = 220 * u * open;
			if (bh < 1f) { Ui.WashOut(Motion.InOut(e, LeaveSeconds - 0.3f, 0.3f)); return; }
			Rect band = new Rect(0, H * 0.46f - bh * 0.5f, W, bh);
			Ui.Fill(band, Theme.GrooveBand);
			Ui.Fill(new Rect(0, band.y, W, 3 * u), Theme.GrooveLines);
			Ui.Fill(new Rect(0, band.yMax - 3 * u, W, 3 * u), Theme.GrooveLines);
			float s1 = Motion.Out(e, 0.05f, 0.3f), s2 = Motion.Out(e, 0.12f, 0.3f);
			float size = Mathf.Min(84 * u, W / 9f);
			using (Ui.Layer(s1, new Vector2((1f - s1) * W * 0.6f, 0f)))
				Ui.Text(new Rect(0, band.center.y - size * 1.05f, W, size * 1.1f), "Let's play", size, Theme.GrooveText, TextAnchor.MiddleCenter, true, 3f * u, Theme.GrooveRim);
			using (Ui.Layer(s2, new Vector2(-(1f - s2) * W * 0.6f, 0f)))
				Ui.Text(new Rect(0, band.center.y - size * 0.05f, W, size * 1.1f), "the next tune!", size, Theme.GrooveText, TextAnchor.MiddleCenter, true, 3f * u, Theme.GrooveRim);
			Ui.WashOut(Motion.InOut(e, LeaveSeconds - 0.3f, 0.3f));
		}
	}
}
