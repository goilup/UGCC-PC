// StageEditorExport.cs -- the stage editor's EXPORT tab (step E5): the stage
// put where a game plays it.
//
//   UGCC-PC        a custom song (Songs/<name>), listed under CUSTOM
//   Wai Wai Party  in place of one of the game's songs: a LayeredFS folder for
//                  Atmosphere (the charts, the music as Nintendo Opus, the
//                  jacket as BNTX) to copy to the Switch's SD card
//   the arcade     in place of one of its songs: files for the data folder (the
//                  charts in that version's header, the music and the hit track
//                  as WAV, the jacket atlas as DDS)
//
// The two real games are off unless UGCC-PC runs with -realexport: their exports
// are not yet confirmed on a Switch or a cabinet (docs/chart-editor.md, E5).
//
// The export itself is the core's (export.h).  This tab picks the game and
// the song, renders the arcade's hit track (SynthHits, the track UGCC plays
// for its own sounds), shows what the checks said and what was written, and
// plays the exported files in UGCC itself.
using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using Ugcc.Core;

namespace Ugcc
{
	public sealed partial class StageEditor
	{
		enum ExTarget { Ugcc = 0, Wwp = 1, Arcade = 2 }
		static readonly string[] ExTargetNames = { "UGCC-PC", "Wai Wai Party (Switch)", "Arcade (GC1EX, GC4MAX ...)" };
		ExTarget exTarget = ExTarget.Ugcc;
		/// <summary>(-realexport) the exports to Wai Wai Party and the arcade, not yet confirmed on the real hardware.</summary>
		public bool RealExport;
		readonly Game[] exOwn = new Game[3];             // a target's game opened here (not the one UGCC plays)
		readonly string[] exOwnFolder = new string[3];
		readonly string[] exGameErr = { "", "", "" };
		readonly List<Song>[] exCand = new List<Song>[3];
		readonly Game[] exCandOf = new Game[3];
		string exFilter = "";
		Vector2 exSongScroll, exReportScroll;
		ExportReport exReport;
		BuildReport exInstall;
		ExTarget exReportFor;
		Song exSong;                                     // the replaced song of the last export
		readonly bool[] exJacket = { true, true, false };
		/// <summary>Set when a custom song was installed: the game lists its songs again when the editor closes.</summary>
		public bool SongsChanged;

		/// <summary>Where Install puts the custom song: UGCC-PC's Songs folder (an autotest's own).</summary>
		string InstallRoot { get { return Testing ? Path.Combine(DataDir, "Songs") : GameMain.SongRoots[1]; } }

		string ExportBase { get { return string.IsNullOrEmpty(st.exportDir) ? Path.Combine(DataDir, "Exports") : st.exportDir; } }

		string ExportDir(ExTarget t)
		{
			return Path.Combine(ExportBase, p.Name, t == ExTarget.Wwp ? "Wai Wai Party" : "Arcade");
		}

		int ExKind(ExTarget t) { return t == ExTarget.Wwp ? GameKind.WaiWaiParty : GameKind.Arcade; }

		string ExFolderSetting(ExTarget t) { return t == ExTarget.Wwp ? st.exportWwpGame : st.exportArcadeGame; }

		/// <summary>The game a target exports into: the one UGCC plays when it is of that kind, else the folder chosen
		/// for it (opened here).  Null when there is none yet.</summary>
		Game ExGame(ExTarget t)
		{
			Game open = game();
			int i = (int)t;
			string folder = ExFolderSetting(t);
			if (string.IsNullOrEmpty(folder) && open != null && open.Info.Kind == ExKind(t)) return open;
			if (string.IsNullOrEmpty(folder)) return null;
			if (open != null && open.Info.Kind == ExKind(t) && SamePath(open.Root, folder)) return open;
			if (exOwn[i] != null && exOwnFolder[i] == folder) return exOwn[i];
			if (exOwnFolder[i] == folder && exGameErr[i].Length > 0) return null;     // tried: it did not open
			if (exOwn[i] != null) { exOwn[i].Dispose(); exOwn[i] = null; }
			exOwnFolder[i] = folder;
			exGameErr[i] = "";
			try {
				Game g = Game.Open(folder);
				if (g.Info.Kind != ExKind(t)) { exGameErr[i] = "That folder is " + g.KindName + "'s."; g.Dispose(); return null; }
				exOwn[i] = g;
				return g;
			} catch (Exception e) {
				exGameErr[i] = e.Message;
				return null;
			}
		}

		static bool SamePath(string a, string b)
		{
			try { return string.Equals(Path.GetFullPath(a).TrimEnd('\\', '/'), Path.GetFullPath(b).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase); }
			catch (Exception) { return false; }
		}

		/// <summary>The songs of the target's game that can be replaced.</summary>
		List<Song> ExCandidates(ExTarget t, Game g)
		{
			int i = (int)t;
			if (exCand[i] != null && exCandOf[i] == g) return exCand[i];
			List<Song> list = new List<Song>();
			foreach (Song s in g.Songs) {
				string why;
				if (g.Replaceable(s, out why)) list.Add(s);
			}
			list.Sort((a, b) => string.Compare(a.Title, b.Title, StringComparison.OrdinalIgnoreCase));
			exCand[i] = list;
			exCandOf[i] = g;
			return list;
		}

		int ExSongId(ExTarget t) { return t == ExTarget.Wwp ? st.exportWwpSong : st.exportArcadeSong; }

		void SetExSongId(ExTarget t, int id)
		{
			if (t == ExTarget.Wwp) st.exportWwpSong = id; else st.exportArcadeSong = id;
			SaveSt();
		}

		// ---- the tab ---------------------------------------------------------------------------------

		void ExportTab(Rect area)
		{
			float leftW = Mathf.Min(980 * u, area.width * 0.56f);
			Rect left = new Rect(area.x, area.y, leftW, area.height);
			Rect right = new Rect(left.xMax + 18 * u, area.y, area.width - leftW - 18 * u, area.height);
			Panel(left);
			float x = left.x + 22 * u, w = left.width - 44 * u, y = left.y + 18 * u;
			if (RealExport) {
				float tw = (w - 2 * 8 * u) / 3;
				for (int i = 0; i < 3; i++)
					if (Button(new Rect(x + i * (tw + 8 * u), y, tw, 50 * u), ExTargetNames[i], (int)exTarget == i)) { exTarget = (ExTarget)i; exSongScroll = Vector2.zero; GUIUtility.keyboardControl = 0; }
				y += 70 * u;
			} else exTarget = ExTarget.Ugcc;
			if (exTarget == ExTarget.Ugcc) UgccCard(new Rect(x, y, w, left.yMax - y - 18 * u));
			else GameCard(exTarget, new Rect(x, y, w, left.yMax - y - 18 * u));
			ExportResultPanel(right);
		}

		void UgccCard(Rect r)
		{
			float y = r.y;
			Ui.Text(new Rect(r.x, y, r.width, 36 * u), "Install in UGCC-PC", 26 * u, Theme.PanelText, TextAnchor.MiddleLeft, true);
			y += 46 * u;
			Ui.Para(new Rect(r.x, y, r.width, 120 * u),
			        "Adds the stage to UGCC-PC's song list under CUSTOM, with every difficulty the project has. " +
			        "It's saved in " + InstallRoot + Path.DirectorySeparatorChar + p.Name + ", with copies of the music and the jacket.",
			        18 * u, Theme.PanelLabel, TextAnchor.UpperLeft);
			y += 130 * u;
			if (Button(new Rect(r.x, y, 320 * u, 58 * u), "Install in UGCC-PC", true)) InstallUgcc();
			GameModelsRow(new Rect(r.x + 340 * u, y, r.width - 340 * u, 58 * u));
			if (!RealExport)
				Ui.Para(new Rect(r.x, y + 80 * u, r.width, 90 * u), "Exporting to Wai Wai Party and the arcade will return once it's been tested on a Switch and an arcade cabinet.", 17 * u, Theme.PanelLabel, TextAnchor.UpperLeft);
		}

		/// <summary>The opt-in to carry the game's own models in installs and exports: the files are the game's, and
		/// sharing them is the author's to decide.</summary>
		void GameModelsRow(Rect r)
		{
			if (Toggle(new Rect(r.x, r.y + 8 * u, 300 * u, 42 * u), "Include the game's models", st.editorGameModels)) {
				st.editorGameModels = !st.editorGameModels;
				SaveSt();
				Say(st.editorGameModels ? "Installs and exports now include the game's models the stage uses. They are the game's files: sharing them is up to you."
				                         : "Installs and exports no longer include the game's models.");
			}
			Ui.Para(new Rect(r.x + 312 * u, r.y, r.width - 312 * u, r.height), "I accept these are the game's own files, copied from my game data, and that sharing them is my responsibility.",
			        15 * u, Theme.PanelLabel, TextAnchor.MiddleLeft);
		}

		void InstallUgcc()
		{
			try {
				p.WriteWorkingCopy(WorkDir, false);
				BuildOptions o = new BuildOptions { OnlyDiff = -1, FromBeat = double.NaN, GameModels = st.editorGameModels ? 1 : 0 };
				exInstall = BuildReport.Run(WorkDir, InstallRoot, o, st.editorGameModels ? game() : null);
				exReport = null;
				exReportFor = ExTarget.Ugcc;
				if (exInstall.Ok) {
					MakeHitTracks(exInstall.Folder);                  // the charts' made hit tracks, beside them
					SongsChanged = true;
					Say("Installed: it appears under CUSTOM in the song list when you leave the editor.");
				} else Say("Not installed: " + exInstall.Errors + " error" + (exInstall.Errors == 1 ? "" : "s") + " (listed on the right).", true);
			} catch (Exception e) {
				Say("Couldn't install it: " + e.Message, true);
			}
		}

		void GameCard(ExTarget t, Rect r)
		{
			int ti = (int)t;
			float y = r.y, lw = 150 * u;
			Game g = ExGame(t);
			Game open = game();
			Label(new Rect(r.x, y, lw, 40 * u), "Game", true);
			string gname = g != null ? g.KindName + "   " + g.Root : exGameErr[ti].Length > 0 ? exGameErr[ti] : "Choose the game folder (a Switch romfs dump, or the arcade install).";
			Ui.Fit(new Rect(r.x + lw, y, r.width - lw - 330 * u, 40 * u), gname, 17 * u, g != null ? Theme.PanelText : exGameErr[ti].Length > 0 ? Theme.Error : Theme.PanelLabel, TextAnchor.MiddleLeft);
			if (Button(new Rect(r.xMax - 320 * u, y, 150 * u, 40 * u), "Choose...")) {
				string f = FolderPicker.Pick(t == ExTarget.Wwp ? "Wai Wai Party game data (a romfs, or a folder with the base game, update and DLC)" : "Arcade game folder (the one containing data/)", ExFolderSetting(t));
				if (!string.IsNullOrEmpty(f)) {
					if (t == ExTarget.Wwp) st.exportWwpGame = f; else st.exportArcadeGame = f;
					exGameErr[ti] = "";
					exOwnFolder[ti] = null;
					SaveSt();
				}
			}
			bool canOpen = open != null && open.Info.Kind == ExKind(t) && !string.IsNullOrEmpty(ExFolderSetting(t));
			if (Button(new Rect(r.xMax - 164 * u, y, 164 * u, 40 * u), "Use the loaded game", false, canOpen)) {
				if (t == ExTarget.Wwp) st.exportWwpGame = ""; else st.exportArcadeGame = "";
				SaveSt();
			}
			y += 52 * u;
			if (g == null) return;

			// the song to replace
			List<Song> cand = ExCandidates(t, g);
			Song chosen = cand.Find(s => s.Info.Id == ExSongId(t));
			Label(new Rect(r.x, y, lw, 40 * u), "Replaces", true);
			Ui.Fit(new Rect(r.x + lw, y, r.width - lw - 330 * u, 40 * u), chosen != null ? chosen.Title + "  -  " + chosen.Artist : "Choose a song below. Its title, levels and preview stay the same in the song select.", 18 * u, chosen != null ? Theme.PanelText : Theme.PanelLabel, TextAnchor.MiddleLeft, chosen != null);
			exFilter = Field(new Rect(r.xMax - 320 * u, y, 320 * u, 40 * u), exFilter, "exfilter");
			if (exFilter.Length == 0 && GUI.GetNameOfFocusedControl() != "exfilter") Ui.Fit(new Rect(r.xMax - 310 * u, y, 300 * u, 40 * u), "Search titles", 17 * u, Theme.A(Theme.CardText, 0.45f), TextAnchor.MiddleLeft);
			y += 50 * u;
			float listH = Mathf.Max(120 * u, r.yMax - y - 210 * u), rh = 34 * u;
			Rect view = new Rect(r.x, y, r.width, listH);
			Ui.Fill(view, Theme.A(Color.black, 0.15f));
			List<Song> shown = new List<Song>();
			string f0 = exFilter.Trim();
			foreach (Song s in cand)
				if (f0.Length == 0 || s.Title.IndexOf(f0, StringComparison.OrdinalIgnoreCase) >= 0 || s.Artist.IndexOf(f0, StringComparison.OrdinalIgnoreCase) >= 0) shown.Add(s);
			float scale = (float)p.Info.Num("camera_scale", 1.0);
			exSongScroll = GUI.BeginScrollView(view, exSongScroll, new Rect(0, 0, view.width - 20 * u, shown.Count * (rh + 3 * u)), GUIStyle.none, GUI.skin.verticalScrollbar);
			for (int i = 0; i < shown.Count; i++) {
				float ry = i * (rh + 3 * u);
				if (ry + rh < exSongScroll.y || ry > exSongScroll.y + view.height) continue;
				Song s = shown[i];
				string extra = t == ExTarget.Wwp && Math.Abs(s.Info.CamDistScale - scale) > 0.001f ? "   (camera x" + s.Info.CamDistScale.ToString("0.0#", System.Globalization.CultureInfo.InvariantCulture) + ")" : "";
				if (RowButton(new Rect(0, ry, view.width - 24 * u, rh), s.Title + "   -   " + s.Artist + extra, chosen == s)) SetExSongId(t, s.Info.Id);
			}
			GUI.EndScrollView();
			y += listH + 12 * u;

			// the jacket, the folder, the button
			bool hasJacket = File.Exists(p.JacketPath);
			if (Toggle(new Rect(r.x, y, 300 * u, 40 * u), exJacket[ti] && hasJacket ? "Jacket: yours" : "Jacket: original", exJacket[ti] && hasJacket) && hasJacket) exJacket[ti] = !exJacket[ti];
			string jnote = !hasJacket ? "The project has no jacket (see the SONG tab), so the song keeps its own."
			             : t == ExTarget.Arcade ? "The arcade's jacket file also holds the title and artist images; replacing it leaves them blank."
			             : "Written as 512 x 512 BC7 into the song's own jacket file.";
			Ui.Fit(new Rect(r.x + 312 * u, y, r.width - 312 * u, 40 * u), jnote, 16 * u, Theme.PanelLabel, TextAnchor.MiddleLeft);
			y += 50 * u;
			Label(new Rect(r.x, y, lw, 40 * u), "Into", true);
			Ui.Fit(new Rect(r.x + lw, y, r.width - lw - 170 * u, 40 * u), ExportDir(t), 16 * u, Theme.PanelText, TextAnchor.MiddleLeft);
			if (Button(new Rect(r.xMax - 160 * u, y, 160 * u, 40 * u), "Change...")) {
				string f = FolderPicker.Pick("Where exports are saved (one folder per project and game)", ExportBase);
				if (!string.IsNullOrEmpty(f)) { st.exportDir = f; SaveSt(); }
			}
			y += 58 * u;
			if (Button(new Rect(r.x, y, 320 * u, 58 * u), "Export", true, chosen != null && p.Charts[diff] != null)) RunExport(t, g, chosen);
			Ui.Fit(new Rect(r.x + 336 * u, y, r.width - 336 * u, 58 * u),
			       t == ExTarget.Wwp ? "Then copy its atmosphere folder to the root of the SD card." : "Then copy its data folder over the game's (back up the files it replaces).",
			       16 * u, Theme.PanelLabel, TextAnchor.MiddleLeft);
		}

		/// <summary>The project's jacket as RGBA8, top row first (null: none, or it does not load).</summary>
		byte[] JacketPixels(out int w, out int h)
		{
			w = h = 0;
			if (!File.Exists(p.JacketPath)) return null;
			Texture2D tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
			try {
				if (!tex.LoadImage(File.ReadAllBytes(p.JacketPath))) return null;
				w = tex.width;
				h = tex.height;
				Color32[] px = tex.GetPixels32();               // bottom row first
				byte[] b = new byte[w * h * 4];
				for (int y = 0; y < h; y++)
					for (int x = 0; x < w; x++) {
						Color32 c = px[(h - 1 - y) * w + x];
						int o = (y * w + x) * 4;
						b[o] = c.r; b[o + 1] = c.g; b[o + 2] = c.b; b[o + 3] = c.a;
					}
				return b;
			} finally {
				UnityEngine.Object.Destroy(tex);
			}
		}

		/// <summary>Export over `s` of `g`: checked first (nothing written on an error), the folder's last export
		/// cleared, the files written, the arcade's hit tracks rendered.</summary>
		void RunExport(ExTarget t, Game g, Song s)
		{
			exReportFor = t;
			exInstall = null;
			exSong = s;
			try {
				p.WriteWorkingCopy(WorkDir, false);
				int jw = 0, jh = 0;
				byte[] jacket = exJacket[(int)t] ? JacketPixels(out jw, out jh) : null;
				string dir = ExportDir(t);
				Game modelsFrom = st.editorGameModels ? game() : null;
				exReport = ExportReport.Run(WorkDir, g, s.Info.Id, dir, true, jacket, jw, jh, modelsFrom);
				if (!exReport.Ok) { Say("Not exported: " + exReport.Errors + " error" + (exReport.Errors == 1 ? "" : "s") + " (listed on the right).", true); return; }
				// an earlier export in that folder (perhaps over another song) goes first
				string sub = Path.Combine(dir, t == ExTarget.Wwp ? "atmosphere" : "data");
				if (Directory.Exists(sub) && File.Exists(Path.Combine(dir, "UGCC export.txt"))) Directory.Delete(sub, true);
				exReport = ExportReport.Run(WorkDir, g, s.Info.Id, dir, false, jacket, jw, jh, modelsFrom);
				int rendered = 0;
				foreach (ExportedFile f in exReport.Files)
					if (f.Kind == ExportReport.KindHitTrack && RenderHitTrack(f)) rendered++;
				for (int i = 0; i < exReport.Files.Count; i++) {
					ExportedFile f = exReport.Files[i];
					if (f.Kind == ExportReport.KindHitTrack && File.Exists(f.Path)) { f.Written = true; exReport.Files[i] = f; }
				}
				if (exReport.Ok) Say(string.Format("Exported in place of \"{0}\": {1} files in {2}.", s.Title, exReport.Files.Count, dir));
				else Say("The export stopped: " + exReport.Errors + " error" + (exReport.Errors == 1 ? "" : "s") + " (listed on the right).", true);
			} catch (Exception e) {
				Say("Couldn't export: " + e.Message, true);
			}
		}

		/// <summary>The arcade's hit track for one file: the hit sounds of the chart written for its slot, at 44.1 kHz
		/// stereo, as UGCC renders its own (SynthHits; the project's "shot_sounds" pack when it names one).  An
		/// author's own hit track file is not used here yet: the export makes it from the chart.</summary>
		bool RenderHitTrack(ExportedFile f)
		{
			ExportedFile? chart = null;
			foreach (ExportedFile c in exReport.Files) if (c.Kind == ExportReport.KindChart && c.Slot == f.Slot) { chart = c; break; }
			if (chart == null) return false;
			return RenderShot(chart.Value.Path, f.Path, SoundPack.Find(p.ShotSounds));
		}

		/// <summary>The exported files played in UGCC: the replaced song's slot of the current difficulty, as the
		/// game would (its camera distance, its hit track).</summary>
		void TryExport(bool auto)
		{
			if (exReport == null || !exReport.Ok || exSong == null) return;
			Song s = ExportedSong(exReport, exSong);
			int slot = -1;
			for (int k = 0; k < 4; k++) if (!string.IsNullOrEmpty(s.ChartPath[k]) && (slot < 0 || k == diff)) slot = k;
			if (slot < 0) { Say("The export has no chart to play.", true); return; }
			playtestFrom = double.NaN;
			if (Playtest != null) Playtest(s, slot, auto, 0.0);
		}

		/// <summary>A song of the exported files (not in any list).</summary>
		static Song ExportedSong(ExportReport rep, Song target)
		{
			Song s = new Song {
				Index = -1, Title = target.Title, Artist = target.Artist, Sort = target.Sort, Short = "export/" + target.Short,
				Bpm = target.Bpm, Duration = target.Duration, MusicPath = "", JacketPath = "", StartPath = "", CustomDir = ""
			};
			s.Info = target.Info;
			for (int k = 0; k < SongInfo.Slots; k++) { s.ChartPath[k] = ""; s.ChartStem[k] = target.ChartStem[k]; s.HitTrack[k] = ""; s.Info.SetChart(k, target.Info.Level(k), false); }
			foreach (ExportedFile f in rep.Files) {
				if (f.Kind == ExportReport.KindMusic) s.MusicPath = f.Path;
				else if (f.Kind == ExportReport.KindJacket && s.JacketPath.Length == 0) s.JacketPath = f.Path;
				else if (f.Kind == ExportReport.KindChart && f.Slot >= 0 && f.Slot < 4) { s.ChartPath[f.Slot] = f.Path; s.Info.SetChart(f.Slot, Math.Max(1, target.Info.Level(f.Slot)), true); }
				else if (f.Kind == ExportReport.KindHitTrack && f.Written)
					for (int k = 0; k < 4; k++) if (target.HitTrack[k].Length > 0 && SamePath(target.HitTrack[k], target.HitTrack[f.Slot])) s.HitTrack[k] = f.Path;
			}
			return s;
		}

		// ---- the result -------------------------------------------------------------------------------

		void ExportResultPanel(Rect r)
		{
			Panel(r);
			float x = r.x + 20 * u, w = r.width - 40 * u, y = r.y + 16 * u;
			bool ugcc = exReportFor == ExTarget.Ugcc;
			List<BuildIssue> issues = ugcc ? (exInstall != null ? exInstall.Issues : null) : (exReport != null ? exReport.Issues : null);
			if (issues == null) {
				Ui.Text(new Rect(x, y, w, 36 * u), "Not exported yet", 24 * u, Theme.PanelText, TextAnchor.MiddleLeft, true);
				y += 48 * u;
				if (!RealExport) {
					Ui.Para(new Rect(x, y, w, r.yMax - y - 20 * u),
					        "Install adds the stage to UGCC-PC's song list, with every difficulty the project has, plus its music and jacket. Installing again replaces it.",
					        18 * u, Theme.PanelLabel, TextAnchor.UpperLeft);
					return;
				}
				Ui.Para(new Rect(x, y, w, r.yMax - y - 20 * u),
				        "An export replaces one of the game's songs with this stage. The song select keeps that song's title, artist, levels and preview, " +
				        "but plays this stage and music (and this jacket, if you choose).\n\n" +
				        "Wai Wai Party: a folder for Atmosphere's LayeredFS. Delete it from the SD card to restore the song.\n\n" +
				        "Arcade: files to copy over its data folder. Back up the ones they replace.\n\n" +
				        "Nothing is copied from the game; every file is made from the project.",
				        18 * u, Theme.PanelLabel, TextAnchor.UpperLeft);
				return;
			}
			bool ok = ugcc ? exInstall.Ok : exReport.Ok;
			string head = ugcc ? (ok ? "Installed in UGCC-PC" : "Not installed") : (ok ? "Exported in place of \"" + (exSong != null ? exSong.Title : "") + "\"" : "Not exported");
			Ui.Fit(new Rect(x, y, w, 36 * u), head, 24 * u, ok ? Theme.PanelText : Theme.Error, TextAnchor.MiddleLeft, true);
			y += 46 * u;
			string folder = ugcc ? exInstall.Folder : (exReport.Ok ? ExportDir(exReportFor) : "");
			if (folder.Length > 0) {
				Ui.Fit(new Rect(x, y, w, 26 * u), folder, 15 * u, Theme.PanelLabel, TextAnchor.MiddleLeft);
				y += 32 * u;
				float bx = x;
				if (Button(new Rect(bx, y, 220 * u, 44 * u), "Open the folder")) Application.OpenURL("file:///" + folder.Replace('\\', '/'));
				bx += 230 * u;
				if (!ugcc && ok) {
					if (Button(new Rect(bx, y, 230 * u, 44 * u), "Play it in UGCC", false, game() != null)) TryExport(false);
					bx += 240 * u;
					if (Button(new Rect(bx, y, 200 * u, 44 * u), "Autoplay", false, game() != null)) TryExport(true);
				}
				y += 58 * u;
			}
			int files = ugcc ? 0 : exReport.Files.Count;
			float rh = 26 * u;
			Rect view = new Rect(r.x + 8 * u, y, r.width - 16 * u, r.yMax - y - 12 * u);
			float ly = 0, lx = 12 * u, lw = view.width - 40 * u;
			// each check wrapped to its whole text
			string[] lines = new string[issues.Count];
			float[] lh = new float[issues.Count];
			float contentH = (files + 2) * rh;
			for (int i = 0; i < issues.Count; i++) {
				BuildIssue x0 = issues[i];
				string sev = x0.Severity == 2 ? "ERROR  " : x0.Severity == 1 ? "warning  " : "";
				string where = x0.HasBeat ? "beat " + StageProject.Fmt(x0.Beat) + ": " : "";
				lines[i] = sev + where + x0.Text;
				lh[i] = Mathf.Max(rh, Ui.ParaHeight(lines[i], 15 * u, lw) + 4 * u);
				contentH += lh[i];
			}
			exReportScroll = GUI.BeginScrollView(view, exReportScroll, new Rect(0, 0, view.width - 20 * u, contentH), GUIStyle.none, GUI.skin.verticalScrollbar);
			for (int i = 0; i < issues.Count; i++) {
				BuildIssue x0 = issues[i];
				Ui.Para(new Rect(lx, ly + 2 * u, lw, lh[i]), lines[i], 15 * u, x0.Severity == 2 ? Theme.Error : x0.Severity == 1 ? Theme.Accent : Theme.PanelLabel);
				ly += lh[i];
			}
			if (files > 0) {
				ly += rh * 0.5f;
				Ui.Fit(new Rect(lx, ly, lw, rh), "Files (under " + exReport.Root + ")", 15 * u, Theme.PanelText, TextAnchor.MiddleLeft, true);
				ly += rh;
				foreach (ExportedFile f in exReport.Files) {
					string what = f.Kind == ExportReport.KindChart ? "chart" : f.Kind == ExportReport.KindSidecar ? "sidecar" : f.Kind == ExportReport.KindClip ? "visibility (empty)"
					            : f.Kind == ExportReport.KindMusic ? "music" : f.Kind == ExportReport.KindJacket ? "jacket" : "hit track";
					Ui.Fit(new Rect(lx, ly, lw, rh), (f.Written ? "" : "NOT WRITTEN  ") + f.Rel + "   (" + what + (f.Diff >= 0 ? ", from " + StageProject.DiffFiles[f.Diff] : "") + ")", 14 * u,
					       f.Written ? Theme.PanelLabel : Theme.Error, TextAnchor.MiddleLeft);
					ly += rh;
				}
			}
			GUI.EndScrollView();
		}

		void DisposeExport()
		{
			for (int i = 0; i < exOwn.Length; i++) if (exOwn[i] != null) { exOwn[i].Dispose(); exOwn[i] = null; }
		}
	}
}
