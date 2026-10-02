// StageEditorHelp.cs -- the CHART tab's help (step E6): the level the games
// would list for each chart (the core's difficulty model, fitted on their own
// charts), a starting chart from the music, an easier chart derived from a
// harder one (ChartHelp).  All of it lands as an ordinary edit: Ctrl+Z takes
// it back.
using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using Ugcc.Core;

namespace Ugcc
{
	public sealed partial class StageEditor
	{
		readonly float[][] rating = new float[4][];       // per difficulty: Chart.Rate of its build, null when none
		int autoSeed;
		Game scaleFor;
		int scaleOf;

		/// <summary>After a background build: every chart rated.</summary>
		void RateCharts()
		{
			for (int d = 0; d < 4; d++) {
				rating[d] = null;
				if (report == null || string.IsNullOrEmpty(report.Folder) || p.Charts[d] == null || p.Charts[d].Count == 0) continue;
				string path = Path.Combine(report.Folder, StageProject.DiffFiles[d] + ".dat");
				if (File.Exists(path)) rating[d] = Chart.Rate(path, d);
			}
		}

		/// <summary>Whose levels the suggestion speaks in: the open game's (an arcade list past level 10 is GC4MAX's;
		/// no game's data: GC4MAX's, the latest arcade's).</summary>
		int SuggestScale()
		{
			Game g = game();
			if (g == null || g.Info.Kind == GameKind.WaiWaiParty) return 0;
			if (!g.HasData) return 2;
			if (scaleFor != g) {
				scaleFor = g;
				scaleOf = 1;
				foreach (Song s in g.Songs)
					for (int k = 0; k < 4; k++) if (s.Info.Level(k) > 10) scaleOf = 2;
			}
			return scaleOf;
		}

		static readonly string[] ScaleNames = { "Wai Wai Party", "GC1EX", "GC4MAX" };

		/// <summary>The level suggested for difficulty d in the open game's terms (0: none yet).</summary>
		int Suggested(int d)
		{
			float[] r = rating[d];
			return r == null ? 0 : (int)Math.Round(r[SuggestScale()]);
		}

		string SuggestLine(int d)
		{
			float[] r = rating[d];
			if (r == null) return "";
			int sc = SuggestScale();
			string others = "";
			for (int k = 0; k < 3; k++) if (k != sc) others += (others.Length > 0 ? ", " : "") + ScaleNames[k] + " " + Math.Round(r[k]);
			return string.Format("Suggested level {0} ({1}; {2})   {3:0.0} notes a second, {4:0.0} at the busiest", Math.Round(r[sc]), ScaleNames[sc], others, r[3], r[4]);
		}

		/// <summary>The nearest harder chart with notes, -1 none.</summary>
		int HarderSource(int d)
		{
			for (int k = d + 1; k < 4; k++) if (p.Charts[k] != null && p.Charts[k].Exists(n => !n.Adlib)) return k;
			return -1;
		}

		/// <summary>The music's own chart for difficulty d (replacing its notes); `again` another one.</summary>
		void AutoChart(int d, bool again)
		{
			if (audio.Clip == null) { Say("No music to listen to: pick it on the SONG tab.", true); return; }
			if (again) autoSeed++;
			if (p.Sections.Count == 0) p.Sections = MusicShape.FindSections(p, audio.Peaks, EditorAudio.PeakRate);
			int rate;
			float[] mono = audio.Mono(out rate);
			List<EdNote> made = ChartHelp.FromMusic(mono, rate, p, d, p.Sections, MusicEndBeat, autoSeed);
			if (made.Count == 0) { Say("The music gave nothing to put notes on.", true); return; }
			Changing();
			p.Charts[d] = made;
			if (p.Level[d] <= 0) p.Level[d] = new[] { 2, 5, 8, 11 }[d];
			sel.Clear();
			Changed();
			Say(string.Format("{0}: {1} notes from the music (a starting point: play it, then change what you like; Ctrl+Z takes it back).", DiffName(d), made.Count));
		}

		/// <summary>Difficulty d made from the nearest harder chart (replacing its notes).</summary>
		void DeriveChart(int d)
		{
			int from = HarderSource(d);
			if (from < 0) { Say("There is no harder chart to make it from.", true); return; }
			List<EdNote> made = ChartHelp.Derive(p.Charts[from], d);
			Changing();
			p.Charts[d] = made;
			if (p.Level[d] <= 0) p.Level[d] = new[] { 2, 5, 8, 11 }[d];
			sel.Clear();
			Changed();
			Say(string.Format("{0}: {1} of {2}'s {3} notes, made simpler (Ctrl+Z takes it back).", DiffName(d), made.Count, DiffName(from), p.Charts[from].Count));
		}

		/// <summary>The help's lines in the CHART tab's inspector (nothing selected); returns the height used.</summary>
		float HelpBlock(float x, float y, float w)
		{
			float y0 = y;
			string line = SuggestLine(diff);
			if (line.Length > 0) {
				int sug = Suggested(diff);
				Ui.Fit(new Rect(x, y, w - 170 * u, 32 * u), line, 17 * u, Theme.PanelText, TextAnchor.MiddleLeft);
				if (sug > 0 && Button(new Rect(x + w - 160 * u, y, 160 * u, 32 * u), "Use " + sug, false, sug != p.Level[diff])) { Changing(); p.Level[diff] = sug; Changed(); }
				y += 40 * u;
			}
			int from = HarderSource(diff);
			float bw = (w - 12 * u) / 3;
			if (Button(new Rect(x, y, bw, 38 * u), "From the music", false, audio.Clip != null)) AutoChart(diff, false);
			if (Button(new Rect(x + bw + 6 * u, y, bw, 38 * u), "Another", false, audio.Clip != null)) AutoChart(diff, true);
			if (Button(new Rect(x + 2 * (bw + 6 * u), y, bw, 38 * u), from >= 0 ? "From " + DiffName(from) : "From a harder one", false, from >= 0)) DeriveChart(diff);
			y += 46 * u;
			return y - y0;
		}
	}
}
