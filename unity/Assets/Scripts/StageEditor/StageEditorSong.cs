// StageEditorSong.cs -- the stage editor's SONG tab: the song's name and
// files, the charts and their levels, the song list's preview, and the beat
// grid (the tempo, the first beat, the tempo changes) checked by ear against
// the metronome, found from the music or tapped.
using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using Ugcc.Core;
using Ev = UnityEngine.Event;

namespace Ugcc
{
	public sealed partial class StageEditor
	{
		Texture2D jacketTex;
		string jacketTexPath;
		readonly List<double> taps = new List<double>();
		double songCursorBeat { get { return cursorBeat; } }

		void SongTab(Rect area)
		{
			float colW = Mathf.Min(720 * u, area.width * 0.42f);
			Rect left = new Rect(area.x, area.y, colW, area.height);
			Rect right = new Rect(left.xMax + 20 * u, area.y, area.width - colW - 20 * u, area.height);
			SongDetails(left);
			Tempo(right);
		}

		void SongDetails(Rect r)
		{
			Panel(r);
			float x = r.x + 24 * u, w = r.width - 48 * u, y = r.y + 18 * u, lw = 130 * u, rh = 46 * u;
			Ui.Text(new Rect(x, y, w, 36 * u), "The song", 26 * u, Theme.PanelText, TextAnchor.MiddleLeft, true);
			y += 48 * u;
			string v;
			Label(new Rect(x, y, lw, rh), "Title", true);
			v = Field(new Rect(x + lw, y, w - lw, rh), p.Title, "title");
			if (v != p.Title) { Changing(); p.Title = v; Changed(); }
			y += rh + 12 * u;
			Label(new Rect(x, y, lw, rh), "Artist", true);
			v = Field(new Rect(x + lw, y, w - lw, rh), p.Artist, "artist");
			if (v != p.Artist) { Changing(); p.Artist = v; Changed(); }
			y += rh + 12 * u;
			Label(new Rect(x, y, lw, rh), "Sorted as", true);
			v = Field(new Rect(x + lw, y, w - lw, rh), p.Sort, "sort");
			if (v != p.Sort) { Changing(); p.Sort = v; Changed(); }
			y += rh + 22 * u;

			// the music
			Label(new Rect(x, y, lw, rh), "Music", true);
			string mus = audio.Clip != null ? string.Format("{0}   {1}:{2:00}", p.Music, (int)(audio.Length / 60), (int)(audio.Length % 60)) : p.Music + "   (can't be played)";
			Ui.Fit(new Rect(x + lw, y, w - lw - 170 * u, rh), mus, 19 * u, audio.Clip != null ? Theme.PanelText : Theme.Error, TextAnchor.MiddleLeft);
			if (Button(new Rect(x + w - 160 * u, y, 160 * u, rh), "Change...")) ChangeMusic();
			y += rh + 12 * u;

			// the jacket
			Label(new Rect(x, y, lw, rh), "Jacket", true);
			float js = 120 * u;
			Rect jr = new Rect(x + lw, y, js, js);
			if (jacketTexPath != p.JacketPath) {
				if (jacketTex != null) UnityEngine.Object.Destroy(jacketTex);
				jacketTex = File.Exists(p.JacketPath) ? Jackets.LoadImage(p.JacketPath) : null;
				jacketTexPath = p.JacketPath;
			}
			if (jacketTex != null) Ui.Picture(jr, jacketTex, ScaleMode.ScaleAndCrop);
			else { Ui.Fill(jr, Theme.JacketBack); Ui.Fit(jr, "none", 18 * u, Theme.PanelLabel, TextAnchor.MiddleCenter); }
			Ui.Frame(jr, Theme.JacketFrame, 1.5f * u);
			if (Button(new Rect(x + w - 160 * u, y, 160 * u, rh), "Choose...")) {
				string f = FolderPicker.PickFile("Choose a jacket picture", null, "Pictures (PNG, JPEG)", "*.png;*.jpg;*.jpeg");
				if (!string.IsNullOrEmpty(f)) {
					try { Changing(); p.SetJacket(f); Changed(); } catch (Exception e) { Say("Couldn't use that file: " + e.Message, true); }
				}
			}
			y += js + 22 * u;

			// the charts and their levels
			Ui.Text(new Rect(x, y, w, 34 * u), "Charts and levels", 22 * u, Theme.PanelText, TextAnchor.MiddleLeft, true);
			y += 42 * u;
			for (int d = 0; d < 4; d++) {
				Rect row = new Rect(x, y, w, rh);
				Ui.Fill(new Rect(row.x, row.y + 6 * u, 8 * u, rh - 12 * u), Ui.DiffColor(d));
				Label(new Rect(x + 18 * u, y, 150 * u, rh), DiffName(d));
				if (p.Charts[d] != null) {
					double lv;
					if (Number(new Rect(x + 170 * u, y, 200 * u, rh), "lv" + d, p.Level[d], 1, 1, 99, "0", out lv)) { Changing(); p.Level[d] = (int)lv; Changed(); }
					Label(new Rect(x + 390 * u, y, 120 * u, rh), p.Charts[d].Count + " notes", true);
					if (Button(new Rect(x + w - 120 * u, y, 120 * u, rh), "Remove")) {
						Changing();
						p.Charts[d] = null;
						p.ChartExtra[d] = null;
						Changed();
						Say(DiffName(d) + " removed. Ctrl+Z brings it back; saving keeps the old file as .json.removed.");
					}
				} else if (Button(new Rect(x + w - 120 * u, y, 120 * u, rh), "Add")) {
					Changing();
					p.Charts[d] = new List<EdNote>();
					if (p.Level[d] <= 0) p.Level[d] = new[] { 2, 5, 8, 11 }[d];
					Changed();
				}
				y += rh + 8 * u;
			}
			y += 14 * u;

			// the preview
			Ui.Text(new Rect(x, y, w, 34 * u), "Preview in the song list", 22 * u, Theme.PanelText, TextAnchor.MiddleLeft, true);
			y += 42 * u;
			double pf = double.IsNaN(p.PreviewFrom) ? 0 : p.PreviewFrom, pt = double.IsNaN(p.PreviewTo) ? 0 : p.PreviewTo, nv;
			Label(new Rect(x, y, 80 * u, rh), "beats", true);
			if (Number(new Rect(x + 80 * u, y, 180 * u, rh), "pvfrom", pf, 4, -1000, 100000, "0.##", out nv)) { Changing(); p.PreviewFrom = nv; if (double.IsNaN(p.PreviewTo) || p.PreviewTo <= nv) p.PreviewTo = nv + 32; Changed(); }
			Label(new Rect(x + 268 * u, y, 36 * u, rh), "to", true);
			if (Number(new Rect(x + 304 * u, y, 180 * u, rh), "pvto", pt, 4, -1000, 100000, "0.##", out nv)) { Changing(); p.PreviewTo = nv; if (double.IsNaN(p.PreviewFrom)) p.PreviewFrom = Math.Max(0, nv - 32); Changed(); }
			if (Button(new Rect(x + w - 150 * u, y, 150 * u, rh), "From the cursor")) { Changing(); p.PreviewFrom = Math.Floor(cursorBeat); p.PreviewTo = p.PreviewFrom + 32; Changed(); }
			y += rh + 22 * u;

			// what it is made for: the real games' limits hold, or UGCC only
			Ui.Text(new Rect(x, y, w, 34 * u), "Made for", 22 * u, Theme.PanelText, TextAnchor.MiddleLeft, true);
			y += 42 * u;
			if (Button(new Rect(x, y, 220 * u, rh), "Real games too", !p.UgccOnly) && p.UgccOnly) { Changing(); p.UgccOnly = false; Changed(); }
			if (Button(new Rect(x + 230 * u, y, 220 * u, rh), "UGCC only", p.UgccOnly) && !p.UgccOnly) { Changing(); p.UgccOnly = true; Changed(); }
			y += rh + 8 * u;
			string verdict = report == null ? "" : p.UgccOnly
				? (report.GameLimits > 0 ? "Goes past the real games' limits (see Checks), so it only plays in UGCC." : "Bigger models and scenes are allowed. Right now it would still fit the real games.")
				: (report.GameLimits > 0 ? "Goes past the real games' limits. Fix the errors or switch to UGCC only." : "Within the real games' limits (Wai Wai Party and the arcade).");
			Ui.Fit(new Rect(x, y, w, 30 * u), verdict, 17 * u, report != null && report.GameLimits > 0 && !p.UgccOnly ? Theme.Error : Theme.PanelLabel, TextAnchor.MiddleLeft);
		}

		static string DiffName(int d) { return new[] { "EASY", "NORMAL", "HARD", "EXTRA" }[d]; }

		void ChangeMusic()
		{
			string f = FolderPicker.PickFile("Choose the music", Path.GetDirectoryName(p.MusicPath), "Music (WAV)", "*.wav;*.opus");
			if (string.IsNullOrEmpty(f)) return;
			try {
				string ext = f.EndsWith(".wav.opus", StringComparison.OrdinalIgnoreCase) ? ".wav.opus" : Path.GetExtension(f).ToLowerInvariant();
				Directory.CreateDirectory(Path.Combine(p.Folder, "audio"));
				string to = Path.Combine(p.Folder, "audio", "song" + ext);
				audio.Stop();
				if (!string.Equals(Path.GetFullPath(f), Path.GetFullPath(to), StringComparison.OrdinalIgnoreCase)) File.Copy(f, to, true);
				Changing();
				p.Music = "audio/song" + ext;
				LoadMusic();
				Changed();
				Say("Music changed to " + Path.GetFileName(f) + ". Press Space to check the tempo against the metronome.");
			} catch (Exception e) {
				Say("Couldn't use that file: " + e.Message, true);
			}
		}

		// ---- the tempo ---------------------------------------------------------------------------

		void Tempo(Rect r)
		{
			Panel(r);
			float x = r.x + 24 * u, w = r.width - 48 * u, y = r.y + 18 * u, rh = 46 * u;
			Ui.Text(new Rect(x, y, w, 36 * u), "Tempo", 26 * u, Theme.PanelText, TextAnchor.MiddleLeft, true);
			Ui.Fit(new Rect(x + 160 * u, y, w - 160 * u, 36 * u), "Press Space and listen. The metronome should click on the music's beats.", 18 * u, Theme.PanelLabel, TextAnchor.MiddleRight);
			y += 52 * u;
			double nv;
			Label(new Rect(x, y, 90 * u, rh), "BPM", true);
			if (Number(new Rect(x + 90 * u, y, 210 * u, rh), "bpm", p.TempoBpm[0], 1, 1, 999, "0", out nv)) { Changing(); p.TempoBpm[0] = (int)Math.Round(nv); Changed(); }
			Label(new Rect(x + 330 * u, y, 260 * u, rh), "First beat at (ms)", true);
			if (Number(new Rect(x + 520 * u, y, 230 * u, rh), "offset", p.Offset, 1, -60000, 600000, "0.#", out nv)) { Changing(); p.Offset = nv; Changed(); }
			y += rh + 10 * u;
			double beatMs = 60000.0 / p.TempoBpm[0];
			float bx = x + 520 * u;
			if (Button(new Rect(bx, y, 110 * u, rh), "−1 beat")) { Changing(); p.Offset -= beatMs; Changed(); }
			if (Button(new Rect(bx + 120 * u, y, 110 * u, rh), "+1 beat")) { Changing(); p.Offset += beatMs; Changed(); }
			if (Button(new Rect(bx - 520 * u + 0, y, 250 * u, rh), "Detect from the music", false, audio.Clip != null)) FindTempo();
			if (Button(new Rect(bx - 260 * u, y, 240 * u, rh), st.editorMetronome ? "Metronome: on" : "Metronome: off", st.editorMetronome)) { st.editorMetronome = !st.editorMetronome; SaveSt(); }
			y += rh + 18 * u;

			// tapping
			Ui.Fit(new Rect(x, y, w, 30 * u), "Or tap along: press T on every beat while the music plays (at least 8 taps), then click Use the taps.", 19 * u, Theme.PanelText, TextAnchor.MiddleLeft);
			y += 38 * u;
			int tb;
			double toff;
			bool haveTaps = TapResult(out tb, out toff);
			Ui.Fit(new Rect(x, y, w - 460 * u, rh), taps.Count == 0 ? "No taps yet." : haveTaps ? string.Format("{0} taps: {1} BPM, first beat at {2:0} ms", taps.Count, tb, toff) : taps.Count + " taps...", 20 * u, Theme.PanelLabel, TextAnchor.MiddleLeft);
			if (Button(new Rect(x + w - 450 * u, y, 260 * u, rh), "Use the taps", false, haveTaps)) {
				Changing();
				p.TempoBpm[0] = tb;
				p.Offset = Math.Round(toff, 1);
				Changed();
				taps.Clear();
				Say("Tempo set to " + tb + " BPM, first beat at " + StageProject.Fmt(p.Offset) + " ms.");
			}
			if (Button(new Rect(x + w - 180 * u, y, 180 * u, rh), "Clear taps", false, taps.Count > 0)) taps.Clear();
			y += rh + 22 * u;

			// tempo changes
			Ui.Text(new Rect(x, y, w, 32 * u), "Tempo changes", 22 * u, Theme.PanelText, TextAnchor.MiddleLeft, true);
			if (Button(new Rect(x + w - 300 * u, y - 4 * u, 300 * u, 40 * u), "Add one at the cursor", false, cursorBeat > 0.001)) {
				double b = Math.Round(cursorBeat * 4) / 4;
				int k = 1;
				while (k < p.TempoBeat.Count && p.TempoBeat[k] < b) k++;
				if (k < p.TempoBeat.Count && Math.Abs(p.TempoBeat[k] - b) < 1e-6) Say("There's already a tempo change at that beat.", true);
				else { Changing(); p.TempoBeat.Insert(k, b); p.TempoBpm.Insert(k, p.BpmAt(b)); Changed(); }
			}
			y += 44 * u;
			if (p.TempoBeat.Count <= 1) { Ui.Fit(new Rect(x, y, w, 30 * u), "None. The whole song uses one tempo.", 18 * u, Theme.PanelLabel, TextAnchor.MiddleLeft); y += 36 * u; }
			for (int i = 1; i < p.TempoBeat.Count && y < r.yMax - 300 * u; i++) {
				Label(new Rect(x, y, 140 * u, 40 * u), "from beat " + StageProject.Fmt(p.TempoBeat[i]), true);
				if (Number(new Rect(x + 230 * u, y, 210 * u, 40 * u), "tc" + i, p.TempoBpm[i], 1, 1, 999, "0", out nv)) { Changing(); p.TempoBpm[i] = (int)Math.Round(nv); Changed(); }
				Label(new Rect(x + 450 * u, y, 60 * u, 40 * u), "BPM", true);
				if (Button(new Rect(x + w - 120 * u, y, 120 * u, 40 * u), "Remove")) { Changing(); p.TempoBeat.RemoveAt(i); p.TempoBpm.RemoveAt(i); Changed(); break; }
				y += 48 * u;
			}

			// the waveform with the grid, around the cursor
			Rect wave = new Rect(x, r.yMax - 250 * u, w, 230 * u);
			double center = audio.Playing ? playBeat : cursorBeat;
			double span = 16;
			Timeline(wave, center - span * 0.3, span, false);
		}

		void FindTempo()
		{
			int rate;
			float[] mono = audio.Mono(out rate);
			BeatDetect.Result res = BeatDetect.Find(mono, rate);
			Changing();
			p.SetSingleTempo(res.Bpm);
			p.Offset = Math.Round(res.OffsetMs, 1);
			Changed();
			Say(string.Format("Detected {0} BPM with the first beat at {1:0} ms{2}. Play it to check; use −1 / +1 beat if the bars start in the wrong place.",
			                  res.Bpm, res.OffsetMs, res.Confidence < 1.05f ? " (not certain, try tapping along)" : ""), res.Confidence < 1.05f);
		}

		void Tap()
		{
			double t = audio.Playing ? audio.Now() : Time.realtimeSinceStartupAsDouble;
			if (taps.Count > 0 && (t - taps[taps.Count - 1] > 2.0 || t < taps[taps.Count - 1])) taps.Clear();   // a pause starts again
			taps.Add(t);
			if (!audio.Playing) Say("Start the music with Space first, then tap along.", true);
		}

		/// <summary>The taps' tempo (whole BPM) and the first beat in the music (ms).</summary>
		bool TapResult(out int bpm, out double offsetMs)
		{
			bpm = 0;
			offsetMs = 0;
			if (taps.Count < 8 || !audio.Playing && taps.Count < 8) return false;
			List<double> iv = new List<double>();
			for (int i = 1; i < taps.Count; i++) iv.Add(taps[i] - taps[i - 1]);
			iv.Sort();
			double per = iv[iv.Count / 2];
			if (per <= 0.1) return false;
			bpm = (int)Math.Round(60.0 / per);
			per = 60.0 / bpm;
			// the phase: each tap against the grid from the first, averaged on the circle
			double sx = 0, sy = 0;
			foreach (double t in taps) {
				double ph = (t - taps[0]) / per * 2 * Math.PI;
				sx += Math.Cos(ph);
				sy += Math.Sin(ph);
			}
			double phase = Math.Atan2(sy, sx) / (2 * Math.PI) * per;
			double first = taps[0] + phase;
			first -= Math.Floor(first / per) * per;               // the earliest beat at or after the music's start
			offsetMs = first * 1000.0;
			return true;
		}

		void SongKeys(Ev e)
		{
			if (e.keyCode == KeyCode.T) { Tap(); e.Use(); }
			else if (e.keyCode == KeyCode.LeftArrow) { cursorBeat = Math.Floor(cursorBeat - 1e-6) - (e.control ? 3 : 0); e.Use(); }
			else if (e.keyCode == KeyCode.RightArrow) { cursorBeat = Math.Floor(cursorBeat + 1e-6) + (e.control ? 4 : 1); e.Use(); }
			else if (e.keyCode == KeyCode.Home) { cursorBeat = Math.Ceiling(p.BeatAt(0)); e.Use(); }
		}
	}
}
