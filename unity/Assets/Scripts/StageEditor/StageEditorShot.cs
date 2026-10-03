// StageEditorShot.cs -- a chart's hit track, the arcade's SHOT.wav: the sound of
// every note in one track that plays with the music and is muted by a miss
// until the next hit.  A chart has none (the player's own hit sounds play), one
// made from its notes (rendered after every build with the skin's sounds or a
// sound pack's), or an audio file of the author's (copied into the project's
// audio folder).  project.json "shot" / "shot_sounds" (docs/stage-project.md);
// the core copies the author's file into the built song (song.ini ShotHard =
// ...), a made one is rendered here into the built song.
using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using Ugcc.Core;

namespace Ugcc
{
	public sealed partial class StageEditor
	{
		/// <summary>The CHART tab's lines for the current chart's hit track; the next y.</summary>
		float ShotPanel(float x, float y, float w)
		{
			string sh = p.Shot(diff);
			bool file = sh.Length > 0 && sh != "make";
			Ui.Fit(new Rect(x, y, w, 30 * u), "Hit track (arcade SHOT.wav)", 19 * u, Theme.PanelText, TextAnchor.MiddleLeft, true);
			y += 34 * u;
			if (Button(new Rect(x, y, 150 * u, 38 * u), "None", sh.Length == 0) && sh.Length > 0) { Changing(); p.SetShot(diff, ""); Changed(); }
			if (Button(new Rect(x + 160 * u, y, 230 * u, 38 * u), "Generate", sh == "make") && sh != "make") { Changing(); p.SetShot(diff, "make"); Changed(); }
			if (Button(new Rect(x + 400 * u, y, 230 * u, 38 * u), file ? "Custom file" : "Use a file...", file)) PickShot();
			y += 46 * u;
			if (sh == "make") {
				string pack = p.ShotSounds;
				if (Button(new Rect(x, y, 300 * u, 36 * u), "Sounds: " + (pack.Length > 0 ? pack : "skin default"))) NextShotSounds();
				Ui.Fit(new Rect(x + 310 * u, y, w - 310 * u, 36 * u), "Made from the notes each time the stage is built.", 15 * u, Theme.PanelLabel, TextAnchor.MiddleLeft);
			} else if (file) {
				bool there = File.Exists(p.ShotPath(diff));
				Ui.Fit(new Rect(x, y, w, 36 * u), sh + (there ? "" : "   (file missing)"), 16 * u, there ? Theme.PanelText : Theme.Error, TextAnchor.MiddleLeft);
			} else {
				Ui.Fit(new Rect(x, y, w, 36 * u), "None. Players hear their own hit sounds.", 16 * u, Theme.PanelLabel, TextAnchor.MiddleLeft);
			}
			y += 40 * u;
			Ui.Fit(new Rect(x, y, w, 26 * u), "It plays with the music. A miss mutes it until the next hit, as in the arcade.", 15 * u, Theme.PanelLabel, TextAnchor.MiddleLeft);
			return y + 34 * u;
		}

		void PickShot()
		{
			string f = FolderPicker.PickFile("Choose the " + DiffName(diff) + " hit track", null, "Audio (WAV)", "*.wav;*.opus");
			if (string.IsNullOrEmpty(f)) return;
			UseShotFile(f);
		}

		/// <summary>(Also the autotest's way in.) An audio file as the current chart's hit track: copied into audio/.</summary>
		bool UseShotFile(string f)
		{
			try {
				string ext = f.EndsWith(".wav.opus", StringComparison.OrdinalIgnoreCase) ? ".wav.opus" : Path.GetExtension(f).ToLowerInvariant();
				string name = StageProject.DiffFiles[diff] + "_shot" + ext, to = Path.Combine(p.Folder, "audio", name);
				Directory.CreateDirectory(Path.GetDirectoryName(to));
				if (!SamePath(f, to)) File.Copy(f, to, true);
				Changing();
				p.SetShot(diff, "audio/" + name);
				Changed();
				Say(DiffName(diff) + " hit track set to " + Path.GetFileName(f) + " (copied into the project's audio folder).");
				return true;
			} catch (Exception e) {
				Say("Could not use it: " + e.Message, true);
				return false;
			}
		}

		void NextShotSounds()
		{
			List<string> names = new List<string> { "" };
			foreach (SoundPack pk in SoundPack.All()) names.Add(pk.Name);
			int i = names.FindIndex(n => string.Equals(n, p.ShotSounds, StringComparison.OrdinalIgnoreCase));
			Changing();
			p.ShotSounds = names[(i + 1) % names.Count];
			Changed();
		}

		/// <summary>After a build into `folder`: each "made" hit track rendered from the built chart into
		/// &lt;diff&gt;_shot.wav and named in song.ini.  Returns the hit track of `onlyDiff` (made, or the
		/// author's file where it is), "" when it has none.</summary>
		string MakeHitTracks(string folder, int onlyDiff = -1)
		{
			string ini = Path.Combine(folder, "song.ini"), got = "";
			for (int d = 0; d < 4; d++) {
				if (onlyDiff >= 0 && d != onlyDiff) continue;
				string sh = p.Shot(d);
				if (sh.Length == 0 || p.Charts[d] == null) continue;
				if (sh != "make") { if (d == onlyDiff) got = p.ShotPath(d); continue; }   // the core copied or linked it
				string chart = Path.Combine(folder, StageProject.DiffFiles[d] + ".dat");
				string name = StageProject.DiffFiles[d] + "_shot.wav";
				if (!File.Exists(chart) || !RenderShot(chart, Path.Combine(folder, name), SoundPack.Find(p.ShotSounds))) continue;
				string key = "Shot" + char.ToUpperInvariant(StageProject.DiffFiles[d][0]) + StageProject.DiffFiles[d].Substring(1);
				if (File.Exists(ini)) File.AppendAllText(ini, key + " = " + name + "\n");
				if (d == onlyDiff) got = Path.Combine(folder, name);
			}
			return got;
		}

		/// <summary>A chart's hit track: the sound of each note (SynthHits, with `pack`'s sounds or the skin's),
		/// at 44.1 kHz stereo as the arcade's.</summary>
		static bool RenderShot(string chartPath, string wavPath, SoundPack pack)
		{
			using (Chart ch = Chart.Load(chartPath)) {
				Note[] notes = ch.Notes(), duals = ch.Duals();
				int endMs = Math.Max(ch.Info.EndMs, ch.Info.LastNoteMs + 1000);
				const int rate = 44100;
				AudioClip clip = SynthHits.RenderTrack(notes, duals, endMs, rate, ch.BpmAt, pack);
				float[] mono = new float[clip.samples];
				clip.GetData(mono, 0);
				UnityEngine.Object.Destroy(clip);
				float[] st2 = new float[mono.Length * 2];
				for (int i = 0; i < mono.Length; i++) st2[i * 2] = st2[i * 2 + 1] = mono[i];
				return ExportReport.WriteWav(wavPath, st2, 2, rate);
			}
		}
	}
}
