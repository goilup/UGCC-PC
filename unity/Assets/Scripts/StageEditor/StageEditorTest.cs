// StageEditorTest.cs -- the stage editor's autotest (UGCC-PC -editortest
// <folder> -editormusic <wav>): a project made from a music file, its tempo
// found, a chart painted through the same code as the keys (every kind of
// note), undo and redo, saved and read back, then played in the game from
// the start and from the middle on autoplay; screenshots and a log in the
// folder.  Nothing of the player's is touched: the project, the builds and
// the log all go in the folder given.
using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using Ugcc.Core;

namespace Ugcc
{
	public sealed partial class StageEditor
	{
		Action<string> tLog, tShot;
		Action tDone;

		/// <summary>A slide's arrow on screen (the bound angle, else the chart's).</summary>
		static float SlideOnScreen(Note n) { return float.IsNaN(n.ThetaDeg) ? n.DirDeg : n.ThetaDeg; }
		int tStep;
		double tAt;
		string tDir, tMusic;
		bool tPlayDone;
		Gamepad tPad;
		readonly List<KeyValuePair<double, GamepadState>> tEvents = new List<KeyValuePair<double, GamepadState>>();
		/// <summary>(The autotest) the song time a playtest is to be shot at (GameMain), -1 none.</summary>
		public double TestShotAt = -1;
		public string TestShotName = "";
		readonly Queue<KeyValuePair<double, string>> tShots = new Queue<KeyValuePair<double, string>>();

		/// <summary>(GameMain, a playtest's shot taken) the next one queued, if any.</summary>
		public void TestShotTaken()
		{
			if (tShots.Count == 0) return;
			KeyValuePair<double, string> k = tShots.Dequeue();
			TestShotAt = k.Key;
			TestShotName = k.Value;
		}

		public bool Testing { get { return tLog != null; } }

		public void TestBegin(string dir, string music, Action<string> log, Action<string> shot, Action done)
		{
			tDir = dir;
			tMusic = music;
			tLog = log;
			tShot = shot;
			tDone = done;
			tStep = 0;
			tAt = Time.realtimeSinceStartupAsDouble;
			Persist = false;
			DataRoot = Path.Combine(dir, "data");
		}

		void Next(double wait = 0.0)
		{
			tStep++;
			tShotDone = false;
			tAt = Time.realtimeSinceStartupAsDouble + wait;
		}

		/// <summary>(The autotest) a note of `t` at `beat` through the Enter key's code.</summary>
		EdNote TestPlace(int t, double beat, float dir = 90f, double len = 1.0)
		{
			tool = t;
			toolDir = dir;
			cursorBeat = beat;
			PlaceAtCursor();
			EdNote n = Notes.Find(x => Math.Abs(x.Beat - beat) < 1e-6);
			if (n != null && n.Sustained) n.Length = len;
			return n;
		}

		static readonly double[] ViewBeats = { 8, 20, 36, 44, 52, 62, 70 };

		/// <summary>(-editormusic names a project folder) the project opened, its chart tab shot at a few beats.</summary>
		void ViewStep()
		{
			if (tStep == 0) {
				OpenProject(tMusic);
				page = Page.Chart;
				diff = 2;
				Next(0.5);
				return;
			}
			if (needBuild || report == null) { tAt += 0.2; return; }
			int k = (tStep - 1) / 2;
			if (k >= ViewBeats.Length) { tLog("view test done"); tLog = null; tDone(); return; }
			if ((tStep - 1) % 2 == 0) {
				cursorBeat = ViewBeats[k];
				ShowCursor();
				Next(0.4);
			} else {
				tShot(string.Format("v{0:00}_beat_{1}.png", k, ViewBeats[k]));
				tLog(string.Format("shot at beat {0}: {1} errors, {2} warnings", ViewBeats[k], report.Errors, report.Warnings));
				Next(0.2);
			}
		}

		void TestKey(KeyCode k, bool ctrl = false, bool shift = false)
		{
			Keys(new UnityEngine.Event { type = EventType.KeyDown, keyCode = k, control = ctrl, shift = shift });
		}

		void TestMouse(EventType t, Vector2 m, int button = 0, bool shift = false)
		{
			TimelineMouse(new UnityEngine.Event { type = t, mousePosition = m, button = button, shift = shift }, tlRect, tlRuler, true);
		}

		/// <summary>The notes between two beats, as the log writes them.</summary>
		string Got(double from, double to)
		{
			string got = "";
			foreach (EdNote x in Notes)
				if (x.Beat >= from && x.Beat < to)
					got += string.Format(" {0}@{1}{2}{3}", x.Label, StageProject.Fmt(x.Beat), x.Sustained ? " len " + StageProject.Fmt(x.Length) : "",
					                     EdType.IsSlide(x.Type) ? " dir " + x.Dir + (x.Dual ? "/" + x.Dir2 : "") : "");
			return got;
		}

		/// <summary>Once a frame while the editor is up.</summary>
		public void TestFrame()
		{
			if (tLog == null || Time.realtimeSinceStartupAsDouble < tAt) return;
			try {
				TestStep();
			} catch (Exception e) {
				tLog("FAILED at step " + tStep + ": " + e);
				tLog = null;
				tDone();
			}
		}

		int tImpView, tImpOwn = -1;
		bool tImpReady;
		static readonly double[] ImportShotSeconds = { 15, 40, 65, 90 };

		/// <summary>The import's own scene edited as the STAGE tab does it: one of the game's objects hidden (written, and undone),
		/// recoloured, one that nothing hangs from deleted (the parents after it renumbered), built; then installed with the
		/// game's models it uses copied into the song (the opt-in, set for the test only).</summary>
		void ImportSceneEdits()
		{
			diff = 2;
			if (StageD.SceneCount == 0) { tLog("the game's scene: none in this stage"); return; }
			string file = Path.Combine(p.Folder, StageProject.PartFile("stage", p.OwnFiles(diff).Contains("stage") ? diff : 4));
			int n0 = StageD.SceneCount, leaf = -1;
			for (int i = n0 - 1; i >= 0 && leaf < 0; i--) if (!SceneHasChildren(i)) leaf = i;
			Changing();
			StageD.SceneEdit(0)["hidden"] = true;
			StageChanged();
			Save();
			bool written = File.ReadAllText(file).Contains("\"hidden\": true");
			Undo();
			bool undone = SceneAt(0) != null && !SceneAt(0).Bool("hidden", false);
			Changing();
			StageD.SceneEdit(0)["rgba"] = new List<object> { 1.0, 0.0, 0.0, 1.0 };
			StageChanged();
			bool recoloured = SceneHex(SceneAt(0)) == "#ff0000ff";
			selScene.Clear();
			if (leaf >= 0) selScene.Add(leaf);
			DeleteScene();
			bool parentsOk = true;
			for (int i = 0; i < StageD.SceneCount; i++) { int pa = (int)SceneAt(i).Num("parent", -1); if (pa >= StageD.SceneCount || pa == i) parentsOk = false; }
			Save();
			tLog(string.Format("the game's scene ({0} objects) edited: hidden written {1}, undone {2}; recoloured {3}; object #{4} deleted: {5} left ({6}), parents in range {7}",
			                   n0, written ? "yes" : "NO", undone ? "yes" : "NO", recoloured ? "yes" : "NO", leaf + 1, StageD.SceneCount, StageD.SceneCount == n0 - 1 ? "yes" : "NO",
			                   parentsOk ? "yes" : "NO"));
			// installed with the game's models copied in (the setting is the player's: set for this install only, not saved)
			bool keep = st.editorGameModels;
			st.editorGameModels = true;
			InstallUgcc();
			st.editorGameModels = keep;
			string models = exInstall != null && exInstall.Ok ? Path.Combine(exInstall.Folder, "model") : null;
			int copied = models != null && Directory.Exists(models) ? Directory.GetFiles(models, "*.tumo").Length : 0;
			int ni = exInstall != null ? exInstall.Issues.FindIndex(x => x.Text != null && x.Text.Contains("of the game's models copied")) : -1;
			tLog(string.Format("installed with the game's models: ok {0}, {1} model files in the song{2}", exInstall != null && exInstall.Ok, copied, ni >= 0 ? " (" + exInstall.Issues[ni].Text + ")" : ""));
			Undo();                                                                    // (the scene as the import had it)
			Undo();
			Save();
		}

		/// <summary>(-editormusic import:short[:style]) a song of the game imported, each difficulty's chart, course and
		/// stage shot, an edit to a difficulty's own stage saved and undone from another, then the hardest chart played
		/// on autoplay with shots at ImportShotSeconds (to set beside the game's own: -autotest -song short -shotat ...).</summary>
		void ImportStep()
		{
			string[] a = tMusic.Substring(7).Split(':');
			int style = a.Length > 1 ? int.Parse(a[1]) : 0;
			switch (tStep) {
			case 0:
				// the start page, then its song list searched for the song (a shot is taken as its frame is drawn)
				if (p != null) { CloseProject(); tAt += 0.5; break; }
				if (tImpView == 0) { Enter(); tShot("i_start.png"); tImpView = 1; tAt += 0.3; break; }   // (the start page as a player opens it: the projects listed)
				impOpen = true;
				impFilter = a[0];
				impStyle = style;
				if (tImpView == 1) { tImpView = 2; tAt += 1.5; break; }   // (its jackets decode)
				tShot("i_pick.png");
				tImpView = 0;
				Next(0.2);
				break;
			case 1: {
				Game g = game();
				Song s = g == null ? null : Array.Find(g.Songs, x => !x.IsCustom && x.Short == a[0] && x.Info.HasStyle(style));
				if (s == null) { tLog("FAILED: no song \"" + a[0] + "\" with style " + style + " in " + (g != null ? g.KindName : "no game")); tLog = null; tDone(); return; }
				double t0 = Time.realtimeSinceStartupAsDouble;
				ImportSong(s, style, true, Path.Combine(tDir, "Projects"));
				if (p == null) { tLog("FAILED: " + status); tLog = null; tDone(); return; }
				tLog(string.Format("imported {0} ({1}, style {2}) in {3:0} ms: {4}", s.Title, s.Short, style, (Time.realtimeSinceStartupAsDouble - t0) * 1000.0, status));
				for (int d = 0; d < 4; d++)
					tLog("  " + DiffName(d) + ": " + (p.Charts[d] != null ? p.Charts[d].Count + " notes, level " + p.Level[d] : "no chart") +
					     (p.OwnFiles(d).Length > 0 ? "; its own " + p.OwnFiles(d) : ""));
				tLog("  load notes: " + p.LoadNotes.Count + (p.LoadNotes.Count > 0 ? " (" + p.LoadNotes[0] + ")" : "") + "; jacket: " +
				     (p.Jacket.Length > 0 && File.Exists(p.JacketPath) ? p.Jacket + ", " + new FileInfo(p.JacketPath).Length + " bytes" : "none"));
				Next(0.5);
				break;
			}
			case 2:
				if (needBuild || report == null) { tAt += 0.2; break; }
				tLog(string.Format("built: {0} errors, {1} warnings{2}", report.Errors, report.Warnings, buildError.Length > 0 ? " (" + buildError + ")" : ""));
				for (int i = 0; i < report.Issues.Count && i < 6; i++)
					tLog("  " + new[] { "note", "warning", "error" }[report.Issues[i].Severity] + " " + report.Issues[i].File + (report.Issues[i].HasBeat ? " beat " + StageProject.Fmt(report.Issues[i].Beat) : "") + ": " + report.Issues[i].Text);
				tImpView = 0;
				tImpReady = false;
				Next(0.1);
				break;
			case 3: {
				// each difficulty's chart (at beat 32), course and stage
				List<int> ds = new List<int>();
				for (int d = 0; d < 4; d++) if (p.Charts[d] != null) ds.Add(d);
				int k = tImpView / 3, v = tImpView % 3;
				if (k >= ds.Count) { Next(0.1); break; }
				if (!tImpReady) {
					diff = ds[k];
					page = v == 0 ? Page.Chart : v == 1 ? Page.Course : Page.Stage;
					cursorBeat = 32;
					if (v == 0) ShowCursor();
					// the stage page with the game's own scene listed and one of its objects picked (its panel on the right)
					listScene = false;
					selScene.Clear();
					if (v == 2 && StageD.SceneCount > 0) { listScene = true; selScene.Add(0); selCue = -1; }
					tImpReady = true;
					tAt += 0.8;
					break;
				}
				tShot(string.Format("i{0:00}_{1}_{2}.png", tImpView, StageProject.DiffFiles[ds[k]], new[] { "chart", "course", "stage" }[v]));
				if (v == 2) tLog("  " + DiffName(ds[k]) + ": stage of " + (StageD.SceneCount > 0 ? StageD.SceneCount + " game objects" : "no game objects") + ", " +
				                 StageD.Background.Count + " background keys, " + StageD.Particles.Count + " particle cues" + (p.OwnFiles(ds[k]).Contains("stage") ? " (its own)" : ""));
				tImpReady = false;
				tImpView++;
				tAt += 0.2;
				break;
			}
			case 4: {
				listScene = false;
				selScene.Clear();
				// a difficulty's own stage changed and saved (the song's stays as it is), then undone from another difficulty
				tImpOwn = -1;
				for (int d = 0; d < 4 && tImpOwn < 0; d++) if (p.OwnFiles(d).Contains("stage")) tImpOwn = d;
				int od = tImpOwn >= 0 ? tImpOwn : 2;
				diff = od;
				page = Page.Stage;
				string own = Path.Combine(p.Folder, StageProject.PartFile("stage", tImpOwn >= 0 ? od : 4)), song = Path.Combine(p.Folder, "stage.json");
				string ownBefore = File.ReadAllText(own), songBefore = File.ReadAllText(song);
				double was = StageD.FogDensity;
				int scene = StageD.SceneCount;
				Changing();
				StageD.FogDensity = Math.Round(was * 2 + 0.001, 6);
				StageChanged();
				Save();
				string ownAfter = File.ReadAllText(own);
				tLog(string.Format("{0}'s {1}: fog density {2} -> {3}; written: {4}; stage.json as it was: {5}; the game's {6} scene objects written back: {7}",
				                   DiffName(od), Path.GetFileName(own), Json.Num(was), Json.Num(StageD.FogDensity), ownAfter != ownBefore ? "yes" : "NO",
				                   tImpOwn < 0 || File.ReadAllText(song) == songBefore ? "yes" : "NO", scene, StageData.Parse(ownAfter).SceneCount == scene ? "yes" : "NO"));
				int other = od == 0 ? 1 : 0;
				diff = other;
				Undo();
				tLog(string.Format("undone on {0}: back on {1} ({2}), fog density {3} ({4})", DiffName(other), DiffName(diff), diff == od ? "right" : "WRONG",
				                   Json.Num(StageD.FogDensity), StageD.FogDensity == was ? "as it was" : "NOT as it was"));
				Save();
				double back = StageData.Parse(File.ReadAllText(own)).FogDensity;
				tLog("saved after the undo: " + Path.GetFileName(own) + " has fog density " + Json.Num(back) + (back == was ? " (as it was)" : " (NOT as it was)"));
				// a note of the game's own look keeps it; made another type, it takes that type's
				EdNote ln = null;
				for (int d = 0; d < 4 && ln == null; d++) if (p.Charts[d] != null) ln = p.Charts[d].Find(x => x.Extra != null && x.Extra.Has("look"));
				if (ln != null) {
					EdNote c = ln.Clone();
					bool kept = StageProject.WriteChart(new List<EdNote> { c }).Contains("\"look\"");
					c.Type = c.Type == EdType.Hold ? EdType.Hit : EdType.Hold;
					c.Length = 1;
					bool dropped = !StageProject.WriteChart(new List<EdNote> { c }).Contains("\"look\"");
					tLog("a note's own look (beat " + StageProject.Fmt(ln.Beat) + "): kept " + (kept ? "yes" : "NO") + ", dropped when its type changes " + (dropped ? "yes" : "NO"));
				} else tLog("no note with a look of its own");
				// an AD-LIB of another type plays as a tap: no length or arrow shown
				EdNote al = null;
				for (int d = 0; d < 4 && al == null; d++) if (p.Charts[d] != null) al = p.Charts[d].Find(x => x.Adlib && (x.Sustained || EdType.IsSlide(x.Type)));
				if (al != null) tLog("an AD-LIB " + EdType.Label(al.Type) + " (beat " + StageProject.Fmt(al.Beat) + ") shown as a tap: " + (!al.PlaysSustained && !al.PlaysSlide ? "yes" : "NO"));
				ImportSceneEdits();
				Next(0.5);
				break;
			}
			case 5: case 6: case 7: case 8: case 9: case 10: case 11:
				ImportCameraStep();
				break;
			case 12: {
				if (needBuild || report == null) { tAt += 0.2; break; }
				// the hardest chart played on autoplay, shot at the times the game's own autotest is shot at
				int hd = 3;
				while (hd > 0 && p.Charts[hd] == null) hd--;
				diff = hd;
				page = Page.Chart;
				tShots.Clear();
				double len = audio.Clip != null ? audio.Length : 1e9;
				foreach (double t in ImportShotSeconds) if (t < len - 2) tShots.Enqueue(new KeyValuePair<double, string>(t, string.Format("i_play_{0}_{1:000}s.png", StageProject.DiffFiles[hd], t)));
				tPlayDone = false;
				TestShotAt = -1;
				TestShotTaken();
				tLog("playtest " + DiffName(hd) + " on autoplay, shots at " + string.Join(", ", Array.ConvertAll(ImportShotSeconds, x => x + " s")));
				StartPlaytest(double.NaN, true);
				Next(0.5);
				break;
			}
			case 13:
				if (!tPlayDone) { tAt += 0.5; break; }
				tLog("back from the playtest: " + status);
				tLog("import test done");
				tLog = null;
				tDone();
				break;
			}
		}

		CamKey tKeyWas;
		List<CoursePoint> tPointsWas;
		int tKeysWas, tConv;
		int tSeek;
		int tStageWas;
		bool tAutoWas;
		EdNote tFly;
		double tSeekWas, tSeekAt;
		CameraKey[] tConvKeys;
		RailPoint[] tConvRail;

		static bool SameCore(CameraKey a, CameraKey b)
		{
			return a.TimeMs == b.TimeMs && a.Place == b.Place && a.Blend == b.Blend && a.Persp == b.Persp && a.Dist == b.Dist && a.YawDeg == b.YawDeg && a.ElevDeg == b.ElevDeg &&
			       a.Off0 == b.Off0 && a.Off1 == b.Off1 && a.Off2 == b.Off2 && a.E0 == b.E0 && a.E1 == b.E1 && a.E2 == b.E2 && a.E3 == b.E3 && a.E4 == b.E4 && a.E5 == b.E5 && a.E6 == b.E6;
		}

		/// <summary>How many of the built keys differ from the keys the preview shows (-1: not as many).</summary>
		int BuiltVsLive()
		{
			CameraKey[] live = ShownKeys();
			if (live.Length != pvKeys.Length) return -1;
			int d = 0;
			for (int i = 0; i < live.Length; i++) if (!SameCore(live[i], pvKeys[i])) d++;
			return d;
		}

		static double Off(double[] a, double[] b) { return CamMath.Length(CamMath.Sub(a, b)); }

		/// <summary>(The import test, steps 5 to 11) the game's camera keys and course points edited: the preview's camera
		/// against the build's, a key made another kind keeping its view, flown and put back, compared with the game's own
		/// and put back from it, a key from the director's view, the course bent with the keys turning with it and undone,
		/// a camera stop, the camera saved and read back.</summary>
		void ImportCameraStep()
		{
			int hd = 3;
			while (hd > 0 && p.Charts[hd] == null) hd--;
			switch (tStep) {
			case 5: {
				if (diff != hd || page != Page.Course) { diff = hd; page = Page.Course; director = false; tAt += 0.5; break; }
				if (needBuild || report == null || pvDiff != diff || pvChart == null) { tAt += 0.2; break; }
				if (!KeysCamera) { tLog("FAILED: the import's camera is not keys"); tStep = 12; break; }
				tLog(string.Format("COURSE & CAMERA on {0}: {1} camera keys; the course {2}", DiffName(diff), KeyList.Count,
				                   PointsCourse ? CourseData.Points.Count + " points" + (CourseData.Extend ? "" : " (as the game has them)") : CourseData.Segments.Count + " segments"));
				// the preview's camera (the keys as edited, evaluated here) against the built chart's own, over the song
				int end = Math.Max(pvChart.Info.EndMs, pvChart.Info.RailEndMs), n = 600, differ = 0;
				int[] times = new int[n];
				for (int i = 0; i < n; i++) times[i] = (int)((long)end * i / (n - 1));
				Ugcc.Core.Camera[] live = Chart.Eval(ShownKeys(), LiveRail, 1f, times);
				for (int i = 0; i < n; i++) {
					Ugcc.Core.Camera b = pvChart.CameraAt(times[i]), a = live[i];
					if (a.EyeX != b.EyeX || a.EyeY != b.EyeY || a.EyeZ != b.EyeZ || a.TargetX != b.TargetX || a.TargetY != b.TargetY || a.TargetZ != b.TargetZ || a.UpY != b.UpY) differ++;
				}
				tLog("the preview's camera against the build's at " + n + " times: " + (differ == 0 ? "the same every time" : differ + " DIFFER") + "; built keys against the preview's: " +
				     (BuiltVsLive() == 0 ? "the same" : "DIFFERENT (" + BuiltVsLive() + ")"));
				selKey = Math.Min(4, KeyList.Count - 1);
				while (selKey > 0 && KeyList[selKey].Place == CamKey.Hold) selKey--;
				cursorBeat = KeyList[selKey].Beat;
				viewStart = cursorBeat - 8;
				viewBeats = 48;
				keyPage = 0;
				CamKey k = KeyList[selKey];
				tLog("key " + (selKey + 1) + " (beat " + StageProject.Fmt(k.Beat) + ", " + CamKey.Places[k.Place] + "): " +
				     CamMath.Sentence(k, selKey + 1 < KeyList.Count ? KeyList[selKey + 1] : null, Geom, KeyMs(k.Beat), 0));
				Next(0.8);
				break;
			}
			case 6: {
				if (!tShotDone) { tShot("c01_key.png"); tShotDone = true; tAt += 0.2; break; }
				CamKey k = KeyList[selKey];
				tKeyWas = k.Clone();
				double[] e0, t0, e1, t1;
				KeyPose(selKey, out e0, out t0);
				SetKind(selKey, CamKey.Tripod);
				KeyPose(selKey, out e1, out t1);
				tLog(string.Format("key {0} made a Tripod: its view kept {1} (off by {2:0.######})", selKey + 1, Off(e0, e1) + Off(t0, t1) < 1e-3 ? "yes" : "NO", Off(e0, e1) + Off(t0, t1)));
				// flown round the rider, then Esc: as it was
				Changing();
				flyWas = KeyList[selKey].Clone();
				flyKey = selKey;
				fly = Fly.Orbit;
				FlyBy(selKey, Fly.Orbit, new Vector2(80, -30), pvRect);
				bool moved = !KeyList[selKey].SameView(flyWas);
				CamKey before = flyWas;
				CancelFly();
				tLog("flown round the rider: moved " + (moved ? "yes" : "NO") + "; Esc put it back " + (KeyList[selKey].SameView(before) ? "yes" : "NO"));
				// flown for real: one undo step
				int undos = undo.Count;
				Changing();
				FlyBy(selKey, Fly.Orbit, new Vector2(80, -30), pvRect);
				FlyBy(selKey, Fly.Orbit, new Vector2(40, 0), pvRect);
				CameraChanged();
				tLog("flown again: " + CamMath.Where(KeyList[selKey], Geom, KeyMs(KeyList[selKey].Beat)) + " (" + (undo.Count - undos) + " undo step)");
				keyPage = 2;
				Next(0.8);
				break;
			}
			case 7:
				if (needBuild || report == null) { tAt += 0.2; break; }
				if (!tShotDone) { tShot("c02_key_numbers.png"); tShotDone = true; tAt += 0.2; break; }
				tLog("built after the edits: " + report.Errors + " errors; the built keys against the preview's: " + (BuiltVsLive() == 0 ? "the same" : "DIFFERENT (" + BuiltVsLive() + ")"));
				ToggleCompare();
				tLog("compare with the game's camera: " + (compareOn && officialCam != null ? "on, " + officialCam.Keys.Count + " keys of the game's; key " + (selKey + 1) + " changed: " + (KeyChanged(KeyList[selKey]) ? "yes" : "NO") : "OFF (" + officialWhy + ")"));
				keyPage = 0;
				Next(0.8);
				break;
			case 8:
				if (!tShotDone) { tShot("c03_game_camera.png"); tShotDone = true; tAt += 0.2; break; }
				if (compareOn && officialCam != null) {
					PutBackKey(selKey);
					tLog("the game's key put back: changed " + (KeyChanged(KeyList[selKey]) ? "STILL" : "no longer") + "; the same as before the edits: " + (KeyList[selKey].SameView(tKeyWas) ? "yes" : "NO"));
				}
				compareOn = false;
				director = true;
				dirDist = 110;
				dirYaw = 200;
				dirPitch = 35;
				Next(0.8);
				break;
			case 9: {
				if (!tShotDone) { tShot("c04_director.png"); tShotDone = true; tAt += 0.2; break; }
				tKeysWas = KeyList.Count;
				cursorBeat = Math.Round(KeyList[selKey].Beat + 6);
				CameraFromHere(CamKey.Fixed);
				CamKey k = KeyList[selKey];
				double[] de, dt, ke, kt;
				DirectorView(KeyMs(k.Beat), out de, out dt);
				KeyPose(selKey, out ke, out kt);
				tLog(string.Format("a Stop key from the director's view at beat {0}: {1} keys now (was {2}); it sees what the director sees: {3}", StageProject.Fmt(k.Beat), KeyList.Count, tKeysWas,
				                   Off(de, ke) + Off(dt, kt) < 1e-3 ? "yes" : "NO"));
				director = false;
				Next(0.8);
				break;
			}
			case 10: {
				if (needBuild || report == null) { tAt += 0.2; break; }
				if (!tShotDone) { tShot("c05_stop_from_director.png"); tShotDone = true; tAt += 0.2; break; }
				if (!PointsCourse) { tLog("the course is segments: no bend"); Next(0.1); break; }
				List<CoursePoint> pts = CourseData.Points;
				tPointsWas = pts.ConvertAll(q => q.Clone());
				int i = pts.Count / 3;
				PickPoint(i);
				int keys = KeyList.FindAll(k => k.Beat >= pts[i].Beat - 1e-9).Count;
				BendFrom(i, 15);
				tLog(string.Format("the course bent left 15 degrees at point {0} of {1} (beat {2}): {3} later points moved, {4} camera keys turned", i + 1, pts.Count, StageProject.Fmt(pts[i].Beat),
				                   pts.Count - i - 1, keys));
				Next(0.8);
				break;
			}
			case 11: {
				if (needBuild || report == null) { tAt += 0.2; break; }
				if (!tShotDone && tPointsWas != null) { tShot("c06_bent.png"); tShotDone = true; tAt += 0.2; break; }
				if (tPointsWas != null) {
					tLog("built bent: " + report.Errors + " errors, " + report.Warnings + " warnings");
					Undo();
					List<CoursePoint> pts = CourseData.Points;
					bool same = pts.Count == tPointsWas.Count;
					for (int i = 0; same && i < pts.Count; i++) same = pts[i].X == tPointsWas[i].X && pts[i].Y == tPointsWas[i].Y && pts[i].Z == tPointsWas[i].Z && pts[i].Beat == tPointsWas[i].Beat;
					tLog("undone: the course as it was " + (same ? "yes" : "NO"));
				}
				// a camera stop of keys
				cursorBeat = Math.Round(KeyList[Math.Min(KeyList.Count - 1, selKey + 2)].Beat + 2);
				int was = KeyList.Count;
				KeyStop(4);
				tLog("a camera stop at beat " + StageProject.Fmt(Math.Round(cursorBeat * 4) / 4) + ": " + was + " -> " + KeyList.Count + " keys (" +
				     string.Join(", ", KeyList.FindAll(k => k.Beat >= cursorBeat - 1e-6 && k.Beat <= cursorBeat + 4.01).ConvertAll(k => CamKey.Places[k.Place] + "@" + StageProject.Fmt(k.Beat)).ToArray()) + ")");
				StepKey(1);
				StepKey(-1);
				tLog(", and . step to key " + (selKey + 1) + " at beat " + StageProject.Fmt(KeyList[selKey].Beat));
				Save();
				string file = Path.Combine(p.Folder, StageProject.PartFile("camera", p.OwnFiles(diff).Contains("camera") ? diff : 4));
				CameraModel back = CameraModel.Parse(File.ReadAllText(file));
				bool same2 = back.IsKeys && back.Keys.Count == KeyList.Count;
				for (int i = 0; same2 && i < back.Keys.Count; i++) same2 = back.Keys[i].SameView(KeyList[i]) && Math.Abs(back.Keys[i].Beat - KeyList[i].Beat) < 1e-9;
				tLog("saved " + Path.GetFileName(file) + " and read back: " + (same2 ? "the same " + back.Keys.Count + " keys" : "NOT the same"));
				Next(0.6);
				break;
			}
			}
		}

		void TestStep()
		{
			if (tMusic != null && tMusic.StartsWith("import:", StringComparison.Ordinal)) { ImportStep(); return; }
			if (Directory.Exists(tMusic)) { ViewStep(); return; }
			switch (tStep) {
			case 0: {
				// a new project from the music, its tempo found
				double t0 = Time.realtimeSinceStartupAsDouble;
				audio.Load(tMusic);
				int rate;
				BeatDetect.Result r = BeatDetect.Find(audio.Mono(out rate), rate);
				tLog(string.Format("tempo found: {0} BPM, first beat at {1:0.0} ms, confidence {2:0.00} ({3:0} ms)", r.Bpm, r.OffsetMs, r.Confidence,
				                   (Time.realtimeSinceStartupAsDouble - t0) * 1000.0));
				string folder = Path.Combine(tDir, "Projects", "Editor Test " + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".ugcproj");
				StageProject np = StageProject.Create(folder, "Editor Test", tMusic, r.Bpm, Math.Round(r.OffsetMs, 1));
				OpenProject(np.Folder);
				page = Page.Song;
				tLog("project made: " + np.Folder);
				Next(1.0);
				break;
			}
			case 1:
				tShot("e01_song.png");
				StartPlayback(0);
				Next(1.6);
				break;
			case 2:
				if (tSeek == 0) {
					tShot("e02_song_playing.png");
					tLog(string.Format("playing with the metronome: beat {0:0.00} after 1.6 s (expect about {1:0.00})", playBeat, p.BeatAt(p.MsAt(0) + 1600 - 60)));
					// played on from a later point, then from an earlier one (the marker moved back): it plays from there at once
					StartPlayback(16);
					tSeek = 1;
					tAt += 0.8;
					break;
				}
				if (tSeek == 1) {
					tSeekWas = playBeat;
					StartPlayback(4);
					tSeekAt = Time.realtimeSinceStartupAsDouble;
					tSeek = 2;
					tAt += 0.5;
					break;
				}
				{
					double heard = (Time.realtimeSinceStartupAsDouble - tSeekAt) * 1000.0, want = p.BeatAt(p.MsAt(4) + heard - 60);
					tLog(string.Format("played from beat 16 (at {0:0.00} after 0.8 s), then from beat 4: at {1:0.00} {2:0} ms later (expect about {3:0.00}){4}", tSeekWas, playBeat, heard, want,
					                   Math.Abs(playBeat - want) < 0.5 ? "" : " -- WRONG: it did not go back"));
				}
				tSeek = 0;
				StopPlayback(false);
				Next(0.2);
				break;
			case 3: {
				// a chart through the editor's own placing
				page = Page.Chart;
				for (int b = 4; b < 16; b++) TestPlace(EdType.Hit, b);
				for (int k = 0; k < 8; k++) TestPlace(EdType.Slide, 16 + k, 45f * k);
				TestPlace(EdType.Hold, 24, 0, 2);
				TestPlace(EdType.Critical, 27);
				TestPlace(EdType.Scratch, 28, 0, 2);
				TestPlace(ToolAdlib, 31);
				EdNote dual = TestPlace(EdType.Slide, 32, 270f);
				SetDirection(90f, true);                                  // Shift+D: its second arrow
				dual.FlyIn = true;                                        // a slide flies in along its arrow
				TestPlace(EdType.SlideHold, 34, 90f, 2);
				TestPlace(EdType.Beat, 37, 0, 2);
				TestPlace(EdType.DualHold, 40, 0, 1.5);
				for (int k = 0; k < 8; k++) TestPlace(EdType.Hit, 42 + k * 0.5);
				EdNote fly = TestPlace(EdType.Hit, 47);
				fly.FlyIn = true;
				EdNote crit = TestPlace(EdType.Critical, 48);
				crit.Appear = 4;                                          // on screen 4 beats before its time
				EdNote multi = TestPlace(EdType.Multi, 49);
				multi.Hits = 3;                                           // the inspector's Hits / Spacing
				multi.Spacing = 0.5f;
				tLog(string.Format("painted {0} notes; the dual slide's arrows {1} and {2}", Notes.Count, dual.Dir, dual.Dir2));
				sel.Clear();
				cursorBeat = 18;
				viewStart = 12;
				Next(1.5);
				break;
			}
			case 4:
				if (needBuild || report == null) { tAt += 0.2; break; }
				// the chart with the MULTI chosen: its Hits / Spacing and the Appears field in the inspector
				if (!tShotDone) { sel.Clear(); sel.Add(Notes.Find(q => q.Type == EdType.Multi)); tShot("e03_chart.png"); tShotDone = true; tAt += 0.3; break; }
				tLog(string.Format("built: ok {0}, {1} errors, {2} warnings, preview chart {3}", report.Ok, report.Errors, report.Warnings, pvChart != null ? pvChart.Info.NoteCount + " notes" : "none"));
				foreach (Ugcc.Core.BuildIssue x in report.Issues) tLog("  check: " + x.Severity + " " + x.File + (x.HasBeat ? " beat " + x.Beat : "") + ": " + x.Text);
				if (pvChart != null) {
					// the fly-in HIT at beat 47: where from, and when it lands (the game draws it on its way)
					int at = (int)Math.Round(p.MsAt(47));
					Note fn = Array.Find(pvChart.Notes(), x => Math.Abs(x.TimeMs - at) <= 1);
					tLog(string.Format("the fly-in at beat 47: {0}", fn.FliesIn ? string.Format("from ({0:0.#}, {1:0.#}, {2:0.#}) off the rail, gliding in {3}..{4} ms (its time {5})",
					                   fn.FlyX, fn.FlyY, fn.FlyZ, fn.FlyFromMs, fn.FlyToMs, fn.TimeMs) : "NOT FLYING"));
					// the CRITICAL at 48 on screen 4 beats ahead; the MULTI at 49: 3 hits half a beat apart
					int at48 = (int)Math.Round(p.MsAt(48)), at49 = (int)Math.Round(p.MsAt(49));
					Note cn = Array.Find(pvChart.Notes(), x => Math.Abs(x.TimeMs - at48) <= 1);
					tLog(string.Format("the critical at 48 appears {0} ms before its time (want {1})", cn.TimeMs - cn.AppearMs, at48 - (int)Math.Round(p.MsAt(44))));
					Note[] mn = Array.FindAll(pvChart.Notes(), x => x.TimeMs >= at49 - 1 && x.TimeMs <= (int)Math.Round(p.MsAt(50.5)) + 1);
					tLog(string.Format("the multi at 49: {0} marks at {1} ms (want 3, at beats 49, 49.5, 50: {2}, {3}, {4})", mn.Length,
					                   string.Join(", ", Array.ConvertAll(mn, x => x.TimeMs.ToString())), at49, (int)Math.Round(p.MsAt(49.5)), (int)Math.Round(p.MsAt(50))));
					// the fly-in DUAL SLIDE at beat 32: both arrows fly in, each still pointing its own way on screen
					int at2 = (int)Math.Round(p.MsAt(32));
					Note sn = Array.Find(pvChart.Notes(), x => Math.Abs(x.TimeMs - at2) <= 1);
					tLog(string.Format("the fly-in dual slide at beat 32: {0}, arrows {1:0.#} and {2:0.#} (opposite, as painted){3}",
					                   sn.FliesIn ? string.Format("from ({0:0.#}, {1:0.#}, {2:0.#}), gliding in {3}..{4} ms", sn.FlyX, sn.FlyY, sn.FlyZ, sn.FlyFromMs, sn.FlyToMs) : "NOT FLYING",
					                   SlideOnScreen(sn), sn.Dual >= 0 ? SlideOnScreen(pvChart.Duals()[sn.Dual]) : float.NaN,
					                   sn.Dual >= 0 && !pvChart.Duals()[sn.Dual].FliesIn ? " -- ITS SECOND ARROW IS NOT FLYING" : ""));
				}
				sel.Clear();
				sel.Add(Notes.Find(x => Math.Abs(x.Beat - 32) < 1e-6));
				cursorBeat = 32;
				Next(0.8);
				break;
			case 5: {
				// the dual slide's inspector, the note coloured from the palette (the Colour row), then undone
				// (AUTO lit in the shot: the playtests play themselves)
				if (!tShotDone) { SetNoteColor(new List<EdNote>(sel), NotePalette[6]); tAutoWas = st.editorAuto; st.editorAuto = true; tShot("e04_inspector.png"); tShotDone = true; tAt += 0.3; break; }
				Undo();
				// AUTO: the button turns it on and off; F5 plays on it, Shift+F5 the other way
				st.editorAuto = false;
				ToggleAuto();
				bool autoOn = st.editorAuto && PlaytestAuto(false) && !PlaytestAuto(true);
				ToggleAuto();
				bool autoOff = !st.editorAuto && !PlaytestAuto(false) && PlaytestAuto(true);
				st.editorAuto = tAutoWas;
				tLog("AUTO: on, the playtests play themselves (Shift+F5 not) " + (autoOn ? "yes" : "NO") + "; off, played by hand (Shift+F5 on autoplay) " + (autoOff ? "yes" : "NO"));
				int n0 = Notes.Count;
				TestPlace(EdType.Hit, 49);
				int n1 = Notes.Count;
				Undo();
				int n2 = Notes.Count;
				Redo();
				int n3 = Notes.Count;
				Undo();
				tLog(string.Format("undo / redo: {0} -> place {1} -> undo {2} -> redo {3} -> undo {4} ({5})", n0, n1, n2, n3, Notes.Count,
				                   n1 == n0 + 1 && n2 == n0 && n3 == n1 && Notes.Count == n0 ? "right" : "WRONG"));
				Next(0.2);
				break;
			}
			case 6: {
				bool saved = Save();
				StageProject back = StageProject.Load(p.Folder);
				bool same = back.Charts[2] != null && back.Charts[2].Count == Notes.Count && back.TempoBpm[0] == p.TempoBpm[0];
				for (int i = 0; same && i < Notes.Count; i++) {
					EdNote a = Notes[i], b = back.Charts[2][i];
					same = Math.Abs(a.Beat - b.Beat) < 1e-6 && a.Type == b.Type && a.Adlib == b.Adlib && Math.Abs(a.Dir - b.Dir) < 1e-3 && a.Dual == b.Dual &&
					       Math.Abs(a.Dir2 - b.Dir2) < 1e-3 && Math.Abs(a.Length - b.Length) < 1e-6 && (a.FlyIn != null) == (b.FlyIn != null);
				}
				tLog("saved " + saved + "; read back the same: " + (same ? "yes" : "NO"));
				// the playtest from the start, on autoplay
				tPlayDone = false;
				TestShotAt = p.MsAt(20) / 1000.0;
				TestShotName = "e05_playtest.png";
				StartPlaytest(double.NaN, true);
				Next(0.5);
				break;
			}
			case 7:
				if (!tPlayDone) { tAt += 0.5; break; }
				tLog("back from the playtest: " + status);
				tShot("e06_back.png");
				// the playtest from beat 32, on autoplay
				tPlayDone = false;
				TestShotAt = p.MsAt(34) / 1000.0;
				TestShotName = "e07_playtest_from_32.png";
				cursorBeat = 32;
				StartPlaytest(32, true);
				Next(0.5);
				break;
			case 8:
				if (!tPlayDone) { tAt += 0.5; break; }
				tLog("back from the playtest from beat 32: " + status);
				tShot("e08_back.png");
				Next(1.0);
				break;
			case 9:
				// RECORD: the song plays and a virtual pad plays notes into the chart
				tPad = InputSystem.AddDevice<Gamepad>("UGCC editor test pad");
				tEvents.Clear();
				tEvents.Add(new KeyValuePair<double, GamepadState>(52.0, new GamepadState().WithButton(GamepadButton.LeftShoulder, true)));       // HIT
				tEvents.Add(new KeyValuePair<double, GamepadState>(52.1, new GamepadState()));
				tEvents.Add(new KeyValuePair<double, GamepadState>(53.0, new GamepadState().WithButton(GamepadButton.LeftShoulder, true).WithButton(GamepadButton.RightShoulder, true)));   // CRITICAL
				tEvents.Add(new KeyValuePair<double, GamepadState>(53.1, new GamepadState()));
				tEvents.Add(new KeyValuePair<double, GamepadState>(54.0, new GamepadState { leftStick = new Vector2(1f, 0f) }));                 // SLIDE right
				tEvents.Add(new KeyValuePair<double, GamepadState>(54.2, new GamepadState()));
				tEvents.Add(new KeyValuePair<double, GamepadState>(55.0, new GamepadState().WithButton(GamepadButton.East, true)));               // a face button: HIT
				tEvents.Add(new KeyValuePair<double, GamepadState>(55.1, new GamepadState()));
				tEvents.Add(new KeyValuePair<double, GamepadState>(56.0, new GamepadState().WithButton(GamepadButton.RightShoulder, true)));      // HOLD 1.5
				tEvents.Add(new KeyValuePair<double, GamepadState>(57.5, new GamepadState()));
				tEvents.Add(new KeyValuePair<double, GamepadState>(58.0, new GamepadState { leftStick = new Vector2(0f, 1f), rightStick = new Vector2(0f, -1f) }));   // DUAL SLIDE
				tEvents.Add(new KeyValuePair<double, GamepadState>(58.2, new GamepadState()));
				cursorBeat = 52;
				Notes.RemoveAll(x => x.Beat >= 50);
				StartRecording();
				tLog("recording from beat " + StageProject.Fmt(playStartBeat));
				Next(0.0);
				break;
			case 10:
				while (tEvents.Count > 0 && playBeat >= tEvents[0].Key) {
					InputSystem.QueueStateEvent(tPad, tEvents[0].Value);
					tEvents.RemoveAt(0);
				}
				if (tEvents.Count == 0 && playBeat >= 59.0) {
					StopPlayback(false);
					InputSystem.RemoveDevice(tPad);
					string got = "";
					foreach (EdNote x in Notes)
						if (x.Beat >= 50) got += string.Format(" {0}@{1}{2}{3}", x.Label, StageProject.Fmt(x.Beat), x.Sustained ? " len " + StageProject.Fmt(x.Length) : "",
						                                       EdType.IsSlide(x.Type) ? " dir " + x.Dir + (x.Dual ? "/" + x.Dir2 : "") : "");
					string want = " HIT@52 CRITICAL@53 SLIDE@54 dir 90 HIT@55 HOLD@56 len 1.5 DUAL SLIDE@58 dir 0/180";
					tLog("recorded:" + got + (got == want ? "  (right)" : "  (WANTED" + want + ")"));
					cursorBeat = 52;
					viewStart = 48;
					Next(1.0);
				}
				break;
			case 11:
				tShot("e09_recorded.png");
				Undo();
				int left = Notes.FindAll(x => x.Beat >= 50).Count;
				tLog("undo after recording: " + left + " notes from beat 50 (" + (left == 0 ? "right" : "WRONG") + ")");
				// recording a loop: from a bar before its start, keeping only what is played inside it
				{
					double was = cursorBeat;
					loopFrom = 60; loopTo = 62; loopOn = true;
					StartRecording();
					bool fromLoop = Math.Abs(playStartBeat - 56) < 1e-9 && recFrom == 60 && recTo == 62;
					bool keeps = !RecInside(58) && RecInside(60) && RecInside(61.9) && !RecInside(62.5);
					StopPlayback(true);
					bool stopped = !recording;
					loopOn = false; loopFrom = loopTo = double.NaN;
					cursorBeat = 52;
					StartRecording();
					bool fromMarker = Math.Abs(playStartBeat - 48) < 1e-9 && recFrom == 52 && double.IsNaN(recTo) && !RecInside(50) && RecInside(52) && RecInside(90);
					StopPlayback(true);
					cursorBeat = was;
					tLog("record from the marker: a bar before it, notes kept from it on " + (fromMarker ? "yes" : "NO") + "; record the loop: a bar before its start " +
					     (fromLoop ? "yes" : "NO") + ", notes kept only inside it " + (keeps ? "yes" : "NO") + ", Esc stops " + (stopped ? "yes" : "NO"));
				}
				Next(0.5);
				break;
			case 12:
				// the mouse and the keys, as events through the editor's own handlers
				viewStart = 60;
				viewBeats = 16;
				sel.Clear();
				Next(0.3);                                                    // a frame drawn: the timeline's place is known
				break;
			case 13: {
				float y = LaneY;
				Func<double, Vector2> at = b => new Vector2(BeatX(b), y);
				TestKey(KeyCode.Alpha1);                                      // HIT
				TestMouse(EventType.MouseDown, at(61));
				TestMouse(EventType.MouseUp, at(61));
				TestKey(KeyCode.Alpha3);                                      // HOLD, dragged out to two beats
				TestMouse(EventType.MouseDown, at(62));
				TestMouse(EventType.MouseDrag, at(63.1));
				TestMouse(EventType.MouseDrag, at(64));
				TestMouse(EventType.MouseUp, at(64));
				TestMouse(EventType.MouseDown, at(61));                       // the HIT dragged half a beat on
				TestMouse(EventType.MouseDrag, at(61.3));
				TestMouse(EventType.MouseDrag, at(61.5));
				TestMouse(EventType.MouseUp, at(61.5));
				string mid = Got(60, 70);
				TestMouse(EventType.MouseDown, at(62), 1);                    // right click: the HOLD gone
				TestMouse(EventType.MouseUp, at(62), 1);
				cursorBeat = 66;
				TestKey(KeyCode.Alpha2);                                      // SLIDE
				TestKey(KeyCode.D);                                           // pointing right
				TestKey(KeyCode.Return);                                      // at the cursor
				TestKey(KeyCode.M);                                           // mirrored: left
				TestKey(KeyCode.C, true);                                     // copied
				cursorBeat = 68;
				TestKey(KeyCode.V, true);                                     // pasted at 68, selected
				TestKey(KeyCode.Delete);                                      // and deleted
				string got = Got(60, 70), want = " HIT@61.5 SLIDE@66 dir 270";
				tLog("mouse: " + mid + "   then keys:" + got + (got == want && mid == " HIT@61.5 HOLD@62 len 2" ? "  (right)" : "  (WANTED HIT@61.5 HOLD@62 len 2, then" + want + ")"));
				Next(0.6);
				break;
			}
			case 14:
				tShot("e10_mouse_keys.png");
				// COURSE & CAMERA: the sections, a course and a camera from the music
				page = Page.Course;
				FindSections();
				tLog("sections: " + string.Join(", ", p.Sections.ConvertAll(x => x.Name + "@" + StageProject.Fmt(x.Beat)).ToArray()));
				shapeStyle = MusicShape.Style.Lively;
				ShapeFromMusic(false);
				AutoCamera();
				tLog(string.Format("shaped: {0} segments ({1}), {2} shots ({3})", p.Course.Segments.Count,
				                   string.Join(" ", p.Course.Segments.ConvertAll(x => StageProject.Fmt(x.Beats) + ":" + SegLabel(x).Replace(" ", "")).ToArray()),
				                   p.Camera.Shots.Count, string.Join(" ", p.Camera.Shots.ConvertAll(x => x.Kind + "@" + StageProject.Fmt(x.Beat)).ToArray())));
				cursorBeat = 20;
				viewStart = 0;
				viewBeats = 64;
				Next(1.5);
				break;
			case 15:
				if (needBuild || report == null) { tAt += 0.2; break; }
				tLog(string.Format("course built: ok {0}, {1} errors, {2} warnings, {3} camera keys", report.Ok, report.Errors, report.Warnings, pvChart != null ? pvChart.Info.CamKeyCount : 0));
				foreach (Ugcc.Core.BuildIssue x in report.Issues) tLog("  check: " + x.Severity + " " + x.File + (x.HasBeat ? " beat " + StageProject.Fmt(x.Beat) : "") + ": " + x.Text);
				tShot("e11_course.png");
				Next(0.5);
				break;
			case 16: {
				// the lanes by mouse: segment 2's end dragged a bar later, the second shot dragged a beat on
				float sy = SegLaneY, hy = ShotLaneY;
				int k = Math.Min(1, p.Course.Segments.Count - 1);
				double endB = SegStart(k + 1), was = p.Course.Segments[k].Beats;
				LaneMouse(new UnityEngine.Event { type = EventType.MouseDown, mousePosition = new Vector2(BeatX(endB), sy), button = 0 });
				LaneMouse(new UnityEngine.Event { type = EventType.MouseDrag, mousePosition = new Vector2(BeatX(endB + 4), sy), button = 0 });
				LaneMouse(new UnityEngine.Event { type = EventType.MouseUp, mousePosition = new Vector2(BeatX(endB + 4), sy), button = 0 });
				double now = p.Course.Segments[k].Beats;
				string shotLog = "no second shot";
				if (p.Camera.Shots.Count > 1) {
					double sb = p.Camera.Shots[1].Beat;
					LaneMouse(new UnityEngine.Event { type = EventType.MouseDown, mousePosition = new Vector2(BeatX(sb), hy), button = 0 });
					LaneMouse(new UnityEngine.Event { type = EventType.MouseDrag, mousePosition = new Vector2(BeatX(sb + 1), hy), button = 0 });
					LaneMouse(new UnityEngine.Event { type = EventType.MouseUp, mousePosition = new Vector2(BeatX(sb + 1), hy), button = 0 });
					shotLog = "shot 2 " + StageProject.Fmt(sb) + " -> " + StageProject.Fmt(p.Camera.Shots[1].Beat);
				}
				tLog(string.Format("lanes: segment {0} {1} -> {2} beats ({3}); {4}; selected segment {5} shot {6}", k + 1, StageProject.Fmt(was), StageProject.Fmt(now),
				                   now == was + 4 ? "right" : "WRONG", shotLog, selSeg, selShot));
				Undo();
				Undo();
				tLog("undone twice: segment " + (k + 1) + " is " + StageProject.Fmt(p.Course.Segments[k].Beats) + " beats again");
				Save();
				tLog("course.json and camera.json written: " + System.IO.File.Exists(System.IO.Path.Combine(p.Folder, "course.json")) + " / " + System.IO.File.Exists(System.IO.Path.Combine(p.Folder, "camera.json")));
				selSeg = 2;
				Next(0.6);
				break;
			}
			case 17:
				// the shots made into keys and the segments into points: the same camera and course built, then undone
				if (tConv != 2 && tConv != 3 && (needBuild || report == null || pvChart == null)) { tAt += 0.2; break; }
				if (tConv == 0) {
					// the transport: Home to the song's very start; a loop marked with I and O, L turning it off
					cursorBeat = 20;
					TestKey(KeyCode.Home);
					bool home = Math.Abs(cursorBeat - p.BeatAt(0)) < 1e-9;
					cursorBeat = 8;
					TestKey(KeyCode.I);
					cursorBeat = 12;
					TestKey(KeyCode.O);
					string lp = HasLoop && loopOn ? BarBeat(loopFrom) + " to " + BarBeat(loopTo) : "NONE";
					TestKey(KeyCode.L);
					tLog("transport: Home to the song's start " + (home ? "yes" : "NO") + "; I and O mark the loop " + lp + "; L turns it off " + (!loopOn ? "yes" : "NO"));
					loopFrom = loopTo = double.NaN;
					// play from the marker, pause (the marker stays), Space goes on from the pause, Esc back to the marker
					cursorBeat = 20;
					PlayFromMarker();
					playBeat = 22;                                   // (as if two beats had played)
					PlayPause();
					bool paused = Paused && Math.Abs(playPos - 22) < 1e-9 && cursorBeat == 20;
					// paused, the previews show the pause; Show: MARKER shows the marker
					bool shownPause = Math.Abs(ShownBeat - 22) < 1e-9;
					pvAtMarker = true;
					bool shownMarker = Math.Abs(ShownBeat - 20) < 1e-9;
					pvAtMarker = false;
					PlayPause();
					bool resumed = audio.Playing && Math.Abs(playStartBeat - 22) < 1e-9;
					PlayPause();
					TestKey(KeyCode.Escape);
					bool back = !audio.Playing && !Paused && cursorBeat == 20;
					PlayFromMarker();
					bool fromMarker = Math.Abs(playStartBeat - 20) < 1e-9;
					StopToMarker();
					tLog("play / pause: paused with the marker where it was " + (paused ? "yes" : "NO") + "; Space goes on from the pause " + (resumed ? "yes" : "NO") +
					     "; Esc back to the marker " + (back ? "yes" : "NO") + "; Play from marker starts there " + (fromMarker ? "yes" : "NO") +
					     "; paused, the previews show the pause " + (shownPause ? "yes" : "NO") + " (the marker with Show: MARKER " + (shownMarker ? "yes" : "NO") + ")");
					cursorBeat = 20;
					tConvKeys = (CameraKey[])pvKeys.Clone();
					tConvRail = (RailPoint[])pvRail.Clone();
					ShotsToKeys();
					SegmentsToPoints();
					tLog("made into keys and points: " + (KeysCamera ? KeyList.Count + " keys" : "NOT keys") + ", " + (PointsCourse ? CourseData.Points.Count + " points" : "NOT points"));
					tConv = 1;
					tAt += 0.6;
					break;
				}
				if (tConv == 1) {
					bool keysSame = pvKeys.Length == tConvKeys.Length, railSame = pvRail.Length == tConvRail.Length;
					for (int i = 0; keysSame && i < pvKeys.Length; i++) keysSame = SameCore(pvKeys[i], tConvKeys[i]);
					for (int i = 0; railSame && i < pvRail.Length; i++) railSame = pvRail[i].TimeMs == tConvRail[i].TimeMs && pvRail[i].X == tConvRail[i].X && pvRail[i].Y == tConvRail[i].Y && pvRail[i].Z == tConvRail[i].Z;
					tLog("built from the keys and points: the camera " + (keysSame ? "the same" : "DIFFERENT") + " (" + pvKeys.Length + " keys), the course " + (railSame ? "the same" : "DIFFERENT") + " (" + pvRail.Length + " points)");
					selKey = Math.Min(3, KeyList.Count - 1);
					cursorBeat = KeyList[selKey].Beat;
					tConv = 2;
					tAt += 0.4;
					break;
				}
				if (tConv == 2) {
					tShot("e12a_keys_and_points.png");
					tConv = 3;
					tAt += 0.2;
					break;
				}
				if (tConv == 3) {
					Undo();
					Undo();
					tLog("undone twice: " + (p.Camera.Shots.Count > 0 && !KeysCamera ? "shots" : "NOT shots") + " and " + (CourseData.Points == null ? "segments" : "NOT segments") + " again");
					selSeg = 2;
					tConv = 4;
					tAt += 0.6;
					break;
				}
				tConv = 0;
				tShot("e12_segment.png");
				tPlayDone = false;
				TestShotAt = p.MsAt(36) / 1000.0;
				TestShotName = "e13_playtest_course.png";
				StartPlaytest(double.NaN, true);
				Next(0.5);
				break;
			case 18:
				if (!tPlayDone) { tAt += 0.5; break; }
				tLog("playtest on the shaped course: " + status);
				Next(0.3);
				break;
			case 19: {
				// STAGE: kits of the game's own models (picked here from what the game folder has), cues
				page = Page.Stage;
				Game g = game();
				if (g == null) { tLog("no game: the stage steps are skipped"); tStep = 24; break; }
				List<string> small = new List<string>();
				if (!g.HasData) {
					// no game data: UGCC's own shapes, taken in as the author's models
					foreach (string s in new[] { "pillar", "ring", "star" }) { string n = AddShape(s); if (n != null) small.Add(n); }
					tLog("no game data: UGCC's shapes for the kits: " + string.Join(", ", small.ToArray()) + "; " + StageD.Models.Count + " models of the project's own");
				} else {
					string[] names = g.ModelNames();
					foreach (string m in names) {
						ModelInfo mi;
						if (small.Count < 3 && g.ModelInfo(m, out mi) && mi.VertexCount >= 8 && mi.VertexCount <= 400 && mi.TriIndexCount > 0) small.Add(m);
						if (small.Count == 3) break;
					}
					tLog(names.Length + " models in the game; " + small.Count + " small ones picked for the kits");
				}
				if (small.Count < 3) { tStep = 24; break; }
				cursorBeat = 0;
				AddKit(0, small[0]);
				cursorBeat = 32;
				AddKit(1, small[1]);
				AddKit(5, small[2]);
				// the kits sized to fit: the model's longest side times its scale is the kit's size (UGCC's shapes as made)
				int[] kitsMade = { 0, 1, 5 };
				string fits = "";
				for (int i = 0; i < 3; i++) {
					StageObject ko = StageD.Objects[StageD.Objects.Count - 3 + i];
					float side = KitModelSide(ko.Model);
					fits += (i > 0 ? "; " : "") + Kits[kitsMade[i]].ToLowerInvariant() + " " +
					        (side > 0 ? StageProject.Fmt(side) + " long at scale " + StageProject.Fmt(ko.Scale[0]) + ": " + StageProject.Fmt(side * ko.Scale[0]) + " across"
					                  : "one of UGCC's shapes, scale " + StageProject.Fmt(ko.Scale[0]));
				}
				tLog("the kits sized to fit: " + fits);
				AddCue(CueLane.Back);
				StageD.Background[0].Colors = new[] { "#200830", "#200830", "#401060", "#401060" };
				AddCue(CueLane.Fx);
				StageD.Effects[0].Effect = "rays";
				AddCue(CueLane.Particles);
				selObj = 0;
				cursorBeat = 36;
				viewStart = 0;
				viewBeats = 64;
				tLog("stage: " + StageD.Objects.Count + " entries (" + string.Join(", ", StageD.Objects.ConvertAll(o => o.Label + " x" + o.Copies).ToArray()) + "), " +
				     StageD.Background.Count + " background, " + StageD.Effects.Count + " effect, " + StageD.Particles.Count + " particles");
				Next(2.0);
				break;
			}
			case 20:
				if (needBuild || report == null || (pvStageR == null && pvChart != null && game() != null && pvStageKey == null)) { tAt += 0.2; break; }
				tLog(string.Format("stage built: ok {0}, {1} errors, {2} warnings; the 3D scene {3}", report.Ok, report.Errors, report.Warnings, pvStage != null ? pvStage.Info.ObjectCount + " objects, " + pvStage.Info.ModelsLoaded + " of " + pvStage.Info.ModelCount + " models read" : "none"));
				foreach (Ugcc.Core.BuildIssue x in report.Issues) tLog("  check: " + x.Severity + " " + x.File + (x.HasBeat ? " beat " + StageProject.Fmt(x.Beat) : "") + ": " + x.Text);
				tLog(string.Format("budget: {0} models, {1} objects, at most {2} drawn at once (bar {3}), {4} triangles, {5} line segments", budget.Models, budget.Objects, budget.MaxDrawn,
				                   Math.Floor(budget.WorstBeat / 4) + 1, budget.MaxTris, budget.MaxSegments));
				tShot("e14_stage.png");
				selObj = -1;
				Next(0.6);
				break;
			case 21:
				if (tPhase == 0) {
					if (!tShotDone) { tShot("e15_stage_overview.png"); tShotDone = true; tAt += 0.3; break; }   // (the stage as it was, then)
					// the stage from the music (shot once built), then undone: the steps after use the stage made above
					tStageWas = StageD.Objects.Count;
					shapeStyle = MusicShape.Style.Wild;
					StageFromMusic(false);
					int autoKits = 0, autoObjects = 0;
					foreach (StageObject o in StageD.Objects) if (o.Name.StartsWith("auto ")) { autoKits++; autoObjects += o.Copies; }
					tLog(string.Format("the stage from the music (wild): {0} background keys, {1} fog keys, {2} effects, {3} particle cues, {4} scenery kits of {5} objects",
					                   StageD.Background.Count, StageD.FogKeys.Count, StageD.Effects.Count, StageD.Particles.Count, autoKits, autoObjects));
					tPhase = 1;
					tAt += 1.0;
					break;
				}
				if (tPhase == 1) {
					if (needBuild || report == null) { tAt += 0.2; break; }
					tLog(string.Format("built: {0} errors, {1} warnings; budget: {2} objects, at most {3} drawn at once", report.Errors, report.Warnings, budget.Objects, budget.MaxDrawn));
					tShot("e15a_stage_from_music.png");
					tPhase = 2;
					tAt += 0.3;
					break;
				}
				tPhase = 0;
				Undo();
				tLog("undone: the stage as it was " + (StageD.Objects.Count == tStageWas && !StageD.Objects.Exists(o => o.Name.StartsWith("auto ")) ? "yes" : "NO"));
				OpenLibrary(m => { });
				libPick = StageD.Objects[0].Model;
				Next(0.8);
				break;
			case 22:
				if (!tShotDone) { tShot("e16_library.png"); tShotDone = true; tAt += 0.2; break; }   // the library shot, then on
				libOpen = false;
				Save();
				tLog("stage.json written: " + System.IO.File.Exists(System.IO.Path.Combine(p.Folder, "stage.json")));
				tPlayDone = false;
				TestShotAt = p.MsAt(36) / 1000.0;
				TestShotName = "e17_playtest_stage.png";
				StartPlaytest(32, true);
				Next(0.5);
				break;
			case 23:
				if (!tPlayDone) { tAt += 0.5; break; }
				tLog("playtest with the scenery from beat 32: " + status);
				Next(0.2);
				break;
			case 24:
				// HELP (E6): EXTRA made from the music
				page = Page.Chart;
				diff = 3;
				if (p.Charts[3] == null) p.Charts[3] = new List<EdNote>();
				AutoChart(3, false);
				tLog("from the music, EXTRA: " + Kinds(p.Charts[3]));
				Next(1.0);
				break;
			case 25:
				if (needBuild) { tAt += 0.2; break; }
				LogChecks(3);
				// NORMAL derived from EXTRA, EASY from the music
				diff = 1;
				if (p.Charts[1] == null) p.Charts[1] = new List<EdNote>();
				DeriveChart(1);
				tLog("NORMAL from " + DiffName(HarderSource(1) >= 0 ? HarderSource(1) : 3) + " (the nearest harder): " + Kinds(p.Charts[1]));
				diff = 0;
				if (p.Charts[0] == null) p.Charts[0] = new List<EdNote>();
				AutoChart(0, false);
				tLog("from the music, EASY: " + Kinds(p.Charts[0]));
				Next(1.0);
				break;
			case 26:
				if (needBuild) { tAt += 0.2; break; }
				LogChecks(0);
				LogChecks(1);
				for (int d = 0; d < 4; d++)
					tLog(DiffName(d) + ": " + (p.Charts[d] != null ? p.Charts[d].Count + " notes; " + (rating[d] != null ? SuggestLine(d) : "not rated") : "none"));
				diff = 3;
				sel.Clear();
				Next(0.6);
				break;
			case 27:
				if (!tShotDone) { tShot("e18_help_extra.png"); tShotDone = true; tAt += 0.2; break; }
				if (game() == null) { tLog("no game: the EXTRA playtest is skipped"); tStep = 29; break; }
				tPlayDone = false;
				TestShotAt = p.MsAt(40) / 1000.0;
				TestShotName = "e19_playtest_extra.png";
				StartPlaytest(double.NaN, true);
				Next(0.5);
				break;
			case 28:
				if (!tPlayDone) { tAt += 0.5; break; }
				tLog("the EXTRA from the music on autoplay: " + status);
				diff = 2;
				Next(0.2);
				break;
			case 29: {
				// OWN MODELS: a small one (a torus with a ring of lines) and one past the games' 16-bit vertex numbers
				page = Page.Stage;
				string torus = Path.Combine(tDir, "torus.obj"), big = Path.Combine(tDir, "bigplane.obj");
				WriteTestTorus(torus);
				WriteTestGrid(big, 262);
				string a = ImportModelFile(torus), b = ImportModelFile(big);
				foreach (string nm in new[] { a, b }) {
					OwnModel m = nm != null ? StageD.Own(nm) : null;
					ModelImport r = m != null ? OwnMade(m) : null;
					tLog(r == null ? "import FAILED: " + status : string.Format("imported {0}: ok {1}, {2:N0} vertices, {3:N0} triangles, {4:N0} lines, {5:N0} bytes as a .tumo; {6}",
					     nm, r.Ok, r.Report.Vertices, r.Report.Triangles, r.Report.Segments, r.Report.Bytes, r.FitsGames ? "fits the games" : "past the games' limits (" + r.Report.GameLimits + ")"));
					if (r != null) foreach (BuildIssue x in r.Issues) tLog("  check: " + x.Severity + ": " + x.Text);
				}
				// a PICTURE: 48 x 32 pixel art in 5 colours with a see-through border, made into a flat model per colour
				string logo = Path.Combine(tDir, "logo.png");
				Color32[] src = WriteTestPicture(logo, 48, 32);
				tPic = ImportModelFile(logo);
				OwnModel pm = tPic != null ? StageD.Own(tPic) : null;
				PictureImport pr = pm != null ? OwnPicture(pm) : null;
				if (pr == null || !pr.Ok) tLog("picture import FAILED: " + (pr != null ? pr.Error : status));
				else {
					// the picture as the games will draw it, against the file's pixels (its opaque part, from the top)
					int x0 = 48, y0 = 32, x1 = -1, y1 = -1, wrong = 0;
					for (int y = 0; y < 32; y++) for (int x = 0; x < 48; x++) if (src[y * 48 + x].a >= 128) { x0 = Math.Min(x0, x); x1 = Math.Max(x1, x); y0 = Math.Min(y0, 31 - y); y1 = Math.Max(y1, 31 - y); }
					bool size = pr.Report.Width == x1 - x0 + 1 && pr.Report.Height == y1 - y0 + 1;
					for (int y = 0; size && y < pr.Report.Height; y++)
						for (int x = 0; x < pr.Report.Width; x++) {
							Color32 c = src[(31 - (y + y0)) * 48 + x + x0];
							int k = 4 * (y * pr.Report.Width + x);
							bool opaque = c.a >= 128;
							if (opaque != (pr.Rgba[k + 3] != 0) || opaque && (pr.Rgba[k] != c.r || pr.Rgba[k + 1] != c.g || pr.Rgba[k + 2] != c.b)) wrong++;
						}
					tLog(string.Format("the picture {0}: {1} x {2} pixels (its opaque part {3}), {4} colours (want 5), {5:N0} triangles, {6:N0} bytes; drawn as the file is: {7}; {8}",
					     tPic, pr.Report.Width, pr.Report.Height, size ? "yes" : "NO", pr.Report.Colors, pr.Report.Triangles, pr.Report.Bytes, size && wrong == 0 ? "yes" : "NO (" + wrong + " pixels)",
					     pr.FitsGames ? "fits the games" : "past the games' limits"));
				}
				// the small one on the course, both sides, spinning; the picture over the course now and then
				Changing();
				StageD.Objects.Add(new StageObject { Name = "tori", Model = a, At = 8, Every = 4, Until = 60, Offset = new double[] { 7, 2, 0 }, Mirror = true, Spin = 45, Color = "#ff80ffff" });
				if (tPic != null) StageD.Objects.Add(new StageObject { Name = "logo", Model = tPic, At = 32, Every = 8, Until = 56, Offset = new double[] { 0, 6, 4 }, Rotate = new double[] { 90, 0, 0 } });     // (laid flat: this camera looks down)
				StageChanged();
				libOpen = true;
				libOwn = true;
				libPick = a;
				tOwnSmall = a;
				tOwnBig = b;
				Next(1.0);
				break;
			}
			case 30:
				if (needBuild) { tAt += 0.2; break; }
				if (!tShotDone) { tShot("e19a_own_models.png"); tShotDone = true; tAt += 0.3; break; }
				// the picture in the library: as the games will draw it
				if (tPhase == 0) { libPick = tPic; tPhase = 1; tAt += 0.3; break; }
				if (tPhase == 1) { tShot("e19a2_picture.png"); tPhase = 2; tAt += 0.3; break; }
				// ... and on the stage at beat 40, its colours drawn as objects
				if (tPhase == 2) { libOpen = false; page = Page.Stage; cursorBeat = 40; selObj = StageD.Objects.FindIndex(o => o.Name == "logo"); ShowCursor(); tPhase = 3; tAt += 0.6; break; }
				if (tPhase == 3) { tShot("e19a3_picture_on_stage.png"); tPhase = 4; tAt += 0.3; break; }
				tPhase = 0;
				libOpen = false;
				tLog(string.Format("built with the torus: ok {0}, {1} errors, {2} warnings, {3} of the games' limits; the 3D scene {4}", report.Ok, report.Errors, report.Warnings, report.GameLimits,
				                   pvStage != null ? pvStage.Info.ObjectCount + " objects, " + pvStage.Info.ModelsLoaded + " of " + pvStage.Info.ModelCount + " models read" : "none"));
				// the big one too: past the games' limits, an error for a stage made for the games ...
				Changing();
				StageD.Objects.Add(new StageObject { Name = "plane", Model = tOwnBig, OnCourse = false, Pos = new double[] { 0, -30, 200 } });
				StageChanged();
				Next(1.0);
				break;
			case 31:
				if (needBuild) { tAt += 0.2; break; }
				tLog(string.Format("with the big plane, made for the games: ok {0}, {1} errors, {2} of the games' limits", report.Ok, report.Errors, report.GameLimits));
				foreach (BuildIssue x in report.Issues) if (x.File == "stage.json") tLog("  check: " + x.Severity + ": " + x.Text);
				// ... and a note for one made for UGCC only
				Changing();
				p.UgccOnly = true;
				Changed();
				Next(1.0);
				break;
			case 32:
				if (needBuild) { tAt += 0.2; break; }
				tLog(string.Format("the same, made for UGCC only: ok {0}, {1} errors, {2} warnings, {3} of the games' limits", report.Ok, report.Errors, report.Warnings, report.GameLimits));
				page = Page.Song;
				Next(0.4);
				break;
			case 33:
				tShot("e19b_made_for_ugcc.png");
				Undo();
				Undo();                                                            // back to the games, without the plane
				// FAKE NOTES and a CAMERA STOP on HARD
				diff = 2;
				page = Page.Chart;
				Changing();
				Notes.Add(new EdNote { Beat = 36.5, Type = EdType.Hit, Fake = true });
				Notes.Add(new EdNote { Beat = 37.5, Type = EdType.Slide, Dir = 90, Fake = true });
				Notes.Add(new EdNote { Beat = 38.5, Type = EdType.Critical, Fake = true });
				StageProject.SortNotes(Notes);
				// the way hidden from beat 36 to 40, a purple fog from 32
				StageD.WayKeys.Add(new WayKey { Beat = 36, Beats = 0 });
				StageD.WayKeys.Add(new WayKey { Beat = 40, Beats = 8 });
				StageD.FogKeys.Add(new FogKey { Beat = 32, Density = 0.05, Color = "#401060" });
				p.StageEdited = true;
				Changed();
				cursorBeat = 40;
				CameraStop(4);
				cursorBeat = 35;
				ShowCursor();
				Next(1.0);
				break;
			case 34:
				if (needBuild) { tAt += 0.2; break; }
				if (!tShotDone) tLog(string.Format("three fake notes, the way hidden from 36 to 40, a fog from 32 and a camera stop at 40: ok {0}, {1} errors, {2} warnings, {3} of the games' limits; HARD {4} notes ({5} judged); the 3D scene {6} objects",
				                   report.Ok, report.Errors, report.Warnings, report.GameLimits, Notes.Count, Notes.FindAll(q => !q.Fake).Count, pvStage != null ? pvStage.Info.ObjectCount : -1));
				if (!tShotDone) {
					foreach (BuildIssue x in report.Issues) tLog("  check: " + x.Severity + " " + x.File + (x.HasBeat ? " beat " + StageProject.Fmt(x.Beat) : "") + ": " + x.Text);
					tShot("e19c_fake_notes.png");
					tShotDone = true;
					tAt += 0.2;
					break;
				}
				tPlayDone = false;
				TestShotAt = p.MsAt(37.0) / 1000.0;
				TestShotName = "e19d_playtest_fakes.png";
				StartPlaytest(32, true);
				Next(0.5);
				break;
			case 35:
				if (!tPlayDone) { tAt += 0.5; break; }
				tLog("playtest with the fake notes and the camera stop, from beat 32: " + status);
				Next(0.2);
				break;
			case 36: {
				// EXPORT: in place of a song of Wai Wai Party (the open game), with a jacket
				if (!RealExport) { tLog("the exports to the real games are off (-realexport turns them on)"); tStep = 42; break; }
				Game g = game();
				if (g == null || g.Info.Kind != GameKind.WaiWaiParty) { tLog("the open game is not Wai Wai Party: its export is skipped"); tStep = 39; break; }
				MakeTestJacket();
				page = Page.Export;
				exTarget = ExTarget.Wwp;
				st.exportWwpGame = "";
				List<Song> cand = ExCandidates(ExTarget.Wwp, g);
				Song s = cand.Find(x => x.Info.Id == 1) ?? cand[0];
				SetExSongId(ExTarget.Wwp, s.Info.Id);
				exJacket[1] = true;
				RunExport(ExTarget.Wwp, g, s);
				LogExport("Wai Wai Party", s);
				CheckExport(48000, 512, 512);
				Next(0.6);
				break;
			}
			case 37:
				if (!tShotDone) { tShot("e20_export_wwp.png"); tShotDone = true; tAt += 0.2; break; }
				if (exReport == null || !exReport.Ok) { tLog("the Wai Wai Party export failed: not played"); tStep = 39; break; }
				tPlayDone = false;
				TestShotAt = p.MsAt(36) / 1000.0;
				TestShotName = "e21_play_wwp_export.png";
				TryExport(true);
				Next(0.5);
				break;
			case 38:
				if (!tPlayDone) { tAt += 0.5; break; }
				tLog("the Wai Wai Party export played in UGCC: " + status);
				Next(0.2);
				break;
			case 39: {
				// in place of a song of the arcade (-editorarcade <folder>), its hit tracks rendered
				if (string.IsNullOrEmpty(TestArcade)) { tLog("no -editorarcade folder: the arcade export is skipped"); tStep = 42; break; }
				MakeTestJacket();
				page = Page.Export;
				exTarget = ExTarget.Arcade;
				st.exportArcadeGame = TestArcade;
				Game g = ExGame(ExTarget.Arcade);
				if (g == null) { tLog("the arcade folder did not open: " + exGameErr[2]); tStep = 42; break; }
				List<Song> cand = ExCandidates(ExTarget.Arcade, g);
				Song s = cand.Find(x => x.Info.Id == 1) ?? cand[0];
				SetExSongId(ExTarget.Arcade, s.Info.Id);
				// the scenery the test made is Wai Wai Party's models: only those the arcade has too (undone after)
				int before = StageD.Objects.Count;
				ModelInfo mi;
				Changing();
				tArcadeUndo = true;
				StageD.Objects.RemoveAll(o => !g.ModelInfo(o.Model, out mi));
				p.StageEdited = true;
				tLog("the arcade has the models of " + StageD.Objects.Count + " of the scenery's " + before + " entries: the rest left out of this export");
				exJacket[2] = true;
				RunExport(ExTarget.Arcade, g, s);
				LogExport(g.KindName + " (" + Path.GetFileName(g.Root.TrimEnd('/', '\\')) + ")", s);
				CheckExport(44100, 512, 256);
				Next(0.6);
				break;
			}
			case 40:
				if (!tShotDone) { tShot("e22_export_arcade.png"); tShotDone = true; tAt += 0.2; break; }
				if (tArcadeUndo) { Undo(); tArcadeUndo = false; }                 // the scenery as it was
				if (exReport == null || !exReport.Ok) { tLog("the arcade export failed: not played"); tStep = 42; break; }
				tPlayDone = false;
				TestShotAt = p.MsAt(36) / 1000.0;
				TestShotName = "e23_play_arcade_export.png";
				TryExport(true);
				Next(0.5);
				break;
			case 41:
				if (!tPlayDone) { tAt += 0.5; break; }
				tLog("the arcade export played in UGCC: " + status);
				Next(0.2);
				break;
			case 42: {
				// the CHART tab's hit track panel (HARD made from the chart) and a fly-in note's settings, shot first
				if (tPhase == 0) {
					tPage = page;
					p.SetShot(2, "make");
					page = Page.Chart;
					diff = 2;
					sel.Clear();
					tPhase = 1;
					tAt += 0.4;
					break;
				}
				if (tPhase == 1) { tShot("e23b_hit_track.png"); tPhase = 2; tAt += 0.2; break; }
				if (tPhase == 2) {
					EdNote fly = Notes.Find(x => x.FlyIn != null);
					if (fly != null) {
						sel.Add(fly);
						cursorBeat = fly.Beat;
						SetFly(fly, "dist", 30);
						// a bounce (GC4MAX's BOUND notes): two hops from half way out (the panel's Bounces / Bounce at)
						Changing();
						fly.Bounces = 2;
						fly.BounceAt = 0.5;
						Changed();
					}
					tFly = fly;
					tPhase = 3;
					tAt += 0.4;
					break;
				}
				if (tPhase == 3) { tShot("e23c_fly_in.png"); tPhase = 4; tAt += 0.2; break; }
				if (tPhase == 4) {
					if (tFly != null && (needBuild || report == null || pvChart == null)) { tAt += 0.2; break; }
					if (tFly != null) {
						int at = (int)Math.Round(p.MsAt(tFly.Beat));
						Note bn = Array.Find(pvChart.Notes(), x => Math.Abs(x.TimeMs - at) <= 1);
						bool written = StageProject.WriteChart(Notes).Contains("\"bounces\": 2, \"bounce_at\": 0.5");
						tLog(string.Format("the fly-in bouncing, 2 hops from 0.5: written {0}; built: bounce point {1:0.###}, phase {2:0.####} (asin 0.5 + 2 pi = 6.8068), lands on its rail point {3}",
						                   written ? "yes" : "NO", bn.BounceA, bn.BouncePh, bn.Bounces && Math.Abs(bn.FlyLeft(bn.FlyToMs)) < 1e-3 ? "yes" : "NO"));
					}
					sel.Clear(); page = tPage; tPhase = 5; tAt += 0.2; break;
				}
				tPhase = 0;
				// the hit tracks (SHOT.wav): HARD made from the chart, EXTRA a file of the author's (a click a beat)
				int was = diff;
				if (p.Charts[3] != null) {
					string click = Path.Combine(tDir, "extra_click.wav");
					int rate = 44100;
					float[] pcm = new float[rate * 4 * 2];
					for (int b = 0; b < 8; b++)
						for (int i = 0; i < 800; i++) { float v = Mathf.Sin(i * 0.3f) * Mathf.Exp(-i / 200f) * 0.8f; int k = (b * rate / 2 + i) * 2; pcm[k] = pcm[k + 1] = v; }
					ExportReport.WriteWav(click, pcm, 2, rate);
					diff = 3;
					UseShotFile(click);
					diff = was;
				}
				{
					// the hit tracks while editing: played with the music as in a playtest (in place of the note ticks)
					Page pg = page;
					int dd = diff;
					page = Page.Chart;
					string made = "not built", mine = "no EXTRA";
					if (pvChart != null && pvDiff == 2) {
						diff = 2;
						FreeTrack();
						double t0 = Time.realtimeSinceStartupAsDouble;
						AudioClip c = PlaybackTrack();
						double made1 = (Time.realtimeSinceStartupAsDouble - t0) * 1000.0;
						t0 = Time.realtimeSinceStartupAsDouble;
						PlaybackTrack();
						double again = (Time.realtimeSinceStartupAsDouble - t0) * 1000.0;
						made = c != null ? c.length.ToString("0.0") + " s (made in " + made1.ToString("0") + " ms; the next Space waits " + again.ToString("0.0") + " ms)" : "NONE";
					}
					if (p.Charts[3] != null) { diff = 3; AudioClip c = PlaybackTrack(); mine = c != null ? c.length.ToString("0.0") + " s" : "NONE"; }
					tLog("the hit tracks while editing: HARD made from the chart " + made + ", EXTRA the author's file " + mine);
					// a note's own colour, from the palette: drawn in it, and written to the chart
					EdNote cn = p.Charts[2] != null ? p.Charts[2].Find(q => !q.Fake && q.Type == EdType.Hit) : null;
					if (cn != null) {
						diff = 2;
						SetNoteColor(new List<EdNote> { cn }, NotePalette[1]);
						bool drawn = NoteColor(cn) != TypeColor(cn.Type, cn.Adlib);
						bool written = StageProject.WriteChart(p.Charts[2]).Contains("\"color\": \"" + NotePalette[1] + "\"");
						tLog("a HIT at beat " + StageProject.Fmt(cn.Beat) + " coloured " + NotePalette[1] + ": drawn so " + (drawn ? "yes" : "NO") + ", in the chart " + (written ? "yes" : "NO"));
					}
					page = pg;
					diff = dd;
				}
				// installed as a custom song of UGCC-PC (into the test's own Songs folder)
				exTarget = ExTarget.Ugcc;
				InstallUgcc();
				if (exInstall != null && exInstall.Ok) {
					string[] shots = Directory.GetFiles(exInstall.Folder, "*_shot.*");
					string iniText = File.ReadAllText(Path.Combine(exInstall.Folder, "song.ini"));
					tLog(string.Format("hit tracks: {0} in the song ({1}); song.ini names {2}", shots.Length, string.Join(", ", Array.ConvertAll(shots, Path.GetFileName)),
					                   string.Join(", ", Array.FindAll(iniText.Split('\n'), l => l.StartsWith("Shot")))));
				}
				string ini = exInstall != null && exInstall.Ok ? Path.Combine(exInstall.Folder, "song.ini") : "";
				tLog(string.Format("installed in UGCC-PC: ok {0}, {1} errors, {2} warnings, {3}", exInstall != null && exInstall.Ok, exInstall != null ? exInstall.Errors : -1,
				                   exInstall != null ? exInstall.Warnings : -1, File.Exists(ini) ? Path.GetFileName(exInstall.Folder) + "/song.ini written, " + Directory.GetFiles(exInstall.Folder).Length + " files" : "NO song.ini"));
				Game g = game();
				if (g != null && File.Exists(ini)) {
					using (Game again = g.HasData ? Game.Open(g.Root, Path.GetDirectoryName(exInstall.Folder)) : Game.OpenNone(Path.GetDirectoryName(exInstall.Folder))) {
						Song c = Array.Find(again.Songs, x => x.IsCustom && x.CustomDir.TrimEnd('/', '\\').EndsWith(p.Name, StringComparison.OrdinalIgnoreCase));
						tLog("the game lists it: " + (c != null ? "\"" + c.Title + "\" under CUSTOM, " + (c.Info.HasChart(2) ? "HARD " + c.Info.Level(2) : "no HARD") +
						     "; hit tracks HARD " + (c.HitTrack[2].Length > 0 ? Path.GetFileName(c.HitTrack[2]) : "none") + ", EXTRA " + (c.HitTrack[3].Length > 0 ? Path.GetFileName(c.HitTrack[3]) : "none") : "NO"));
					}
				}
				tShot("e24_install.png");
				Next(0.3);
				break;
			}
			case 43:
				tLog("editor test done");
				tLog = null;
				tDone();
				break;
			}
		}

		/// <summary>(-editorarcade) the arcade game folder the export test uses.</summary>
		public string TestArcade;
		bool tArcadeUndo, tShotDone;
		int tPhase;                                               // a step done over several frames (its shots taken between)
		Page tPage;
		string tOwnSmall, tOwnBig, tPic;

		/// <summary>A w x h picture as a .png: a disc in 4 bands of colour with a white bar, see-through round it; its pixels
		/// (rows from the bottom, as Unity's).</summary>
		static Color32[] WriteTestPicture(string path, int w, int h)
		{
			Color32[] band = { new Color32(255, 64, 64, 255), new Color32(255, 220, 40, 255), new Color32(64, 220, 96, 255), new Color32(60, 120, 255, 255) };
			Color32[] px = new Color32[w * h];
			for (int y = 0; y < h; y++)
				for (int x = 0; x < w; x++) {
					float d = Mathf.Sqrt((x - w * 0.5f + 0.5f) * (x - w * 0.5f + 0.5f) + (y - h * 0.5f + 0.5f) * (y - h * 0.5f + 0.5f));
					int k = (int)(d / 3.5f);
					px[y * w + x] = Mathf.Abs(y - h / 2) <= 1 && Mathf.Abs(x - w / 2) <= w / 2 - 6 ? new Color32(255, 255, 255, 255) : k < 4 ? band[k] : new Color32(0, 0, 0, 0);
				}
			Texture2D t = new Texture2D(w, h, TextureFormat.RGBA32, false);
			t.SetPixels32(px);
			t.Apply();
			File.WriteAllBytes(path, t.EncodeToPNG());
			UnityEngine.Object.Destroy(t);
			return px;
		}

		/// <summary>(The autotest) a torus (24 x 12, quads) and a ring of line segments around it, as an .obj.</summary>
		static void WriteTestTorus(string path)
		{
			System.Text.StringBuilder b = new System.Text.StringBuilder("# a torus and a ring of lines\n");
			const int U = 24, V = 12;
			for (int i = 0; i < U; i++)
				for (int j = 0; j < V; j++) {
					double a = 2 * Math.PI * i / U, c = 2 * Math.PI * j / V, r = 3 + Math.Cos(c);
					b.AppendFormat(System.Globalization.CultureInfo.InvariantCulture, "v {0:0.####} {1:0.####} {2:0.####}\n", r * Math.Cos(a), Math.Sin(c), r * Math.Sin(a));
				}
			for (int i = 0; i < U; i++)
				for (int j = 0; j < V; j++) {
					int q0 = i * V + j + 1, q1 = ((i + 1) % U) * V + j + 1, q2 = ((i + 1) % U) * V + (j + 1) % V + 1, q3 = i * V + (j + 1) % V + 1;
					b.Append("f ").Append(q0).Append(' ').Append(q1).Append(' ').Append(q2).Append(' ').Append(q3).Append('\n');
				}
			for (int i = 0; i < 32; i++) {
				double a = 2 * Math.PI * i / 32;
				b.AppendFormat(System.Globalization.CultureInfo.InvariantCulture, "v {0:0.####} 0 {1:0.####}\n", 5.5 * Math.Cos(a), 5.5 * Math.Sin(a));
			}
			b.Append("l");
			for (int i = 0; i <= 32; i++) b.Append(' ').Append(U * V + 1 + i % 32);
			File.WriteAllText(path, b.Append('\n').ToString());
		}

		/// <summary>(The autotest) an n x n grid of quads, rippled: n * n vertices (past 65,535 from n = 256).</summary>
		static void WriteTestGrid(string path, int n)
		{
			System.Text.StringBuilder b = new System.Text.StringBuilder("# a big rippled plane\n");
			for (int i = 0; i < n; i++)
				for (int j = 0; j < n; j++)
					b.AppendFormat(System.Globalization.CultureInfo.InvariantCulture, "v {0} {1:0.###} {2}\n", i - n / 2, Math.Sin(i * 0.2) * Math.Cos(j * 0.2) * 3, j - n / 2);
			for (int i = 0; i + 1 < n; i++)
				for (int j = 0; j + 1 < n; j++) {
					int a = i * n + j + 1;
					b.Append("f ").Append(a).Append(' ').Append(a + n).Append(' ').Append(a + n + 1).Append(' ').Append(a + 1).Append('\n');
				}
			File.WriteAllText(path, b.ToString());
		}

		/// <summary>(The autotest) a chart's notes by kind.</summary>
		static string Kinds(List<EdNote> notes)
		{
			if (notes == null) return "none";
			SortedDictionary<string, int> c = new SortedDictionary<string, int>();
			foreach (EdNote n in notes) { int k; c.TryGetValue(n.Label, out k); c[n.Label] = k + 1; }
			string s = notes.Count + " notes:";
			foreach (KeyValuePair<string, int> kv in c) s += " " + kv.Key + " " + kv.Value;
			return s;
		}

		/// <summary>(The autotest) the build's checks of one chart.</summary>
		void LogChecks(int d)
		{
			if (report == null) { tLog("no build"); return; }
			string file = "charts/" + StageProject.DiffFiles[d] + ".json";
			int n = 0;
			foreach (BuildIssue x in report.Issues)
				if (x.File == file) { tLog("  check " + DiffName(d) + ": " + x.Severity + (x.HasBeat ? " beat " + StageProject.Fmt(x.Beat) : "") + ": " + x.Text); n++; }
			tLog("  " + DiffName(d) + " built: ok " + report.Ok + ", " + n + " checks on it");
		}

		/// <summary>(The autotest) a 640 x 400 picture as the project's jacket: four colours and a ring, so a
		/// misplaced or mirrored export shows.</summary>
		void MakeTestJacket()
		{
			if (File.Exists(p.JacketPath) && p.Jacket == "art/test_jacket.png") return;
			const int w = 640, h = 400;
			Texture2D t = new Texture2D(w, h, TextureFormat.RGBA32, false);
			Color32[] px = new Color32[w * h];
			for (int y = 0; y < h; y++)
				for (int x = 0; x < w; x++) {
					float dx = x - w * 0.5f, dy = y - h * 0.5f, d = Mathf.Sqrt(dx * dx + dy * dy);
					bool top = y >= h / 2, leftSide = x < w / 2;              // Unity: row 0 is the bottom
					Color32 c = top ? (leftSide ? new Color32(230, 40, 60, 255) : new Color32(40, 200, 90, 255)) : (leftSide ? new Color32(40, 90, 230, 255) : new Color32(240, 220, 40, 255));
					if (Mathf.Abs(d - 120f) < 14f) c = new Color32(255, 255, 255, 255);
					px[y * w + x] = c;
				}
			t.SetPixels32(px);
			t.Apply();
			Directory.CreateDirectory(Path.Combine(p.Folder, "art"));
			File.WriteAllBytes(Path.Combine(p.Folder, "art", "test_jacket.png"), t.EncodeToPNG());
			UnityEngine.Object.Destroy(t);
			Changing();
			p.Jacket = "art/test_jacket.png";
			Changed();
			Save();
		}

		void LogExport(string what, Song s)
		{
			if (exReport == null) { tLog("export to " + what + ": no report (" + status + ")"); return; }
			tLog(string.Format("export to {0} over \"{1}\" (id {2}): ok {3}, {4} errors, {5} warnings, {6} files", what, s.Title, s.Info.Id, exReport.Ok, exReport.Errors, exReport.Warnings, exReport.Files.Count));
			foreach (BuildIssue x in exReport.Issues) tLog("  check: " + x.Severity + " " + x.File + (x.HasBeat ? " beat " + StageProject.Fmt(x.Beat) : "") + ": " + x.Text);
		}

		/// <summary>(The autotest) every exported file read back by UGCC's own readers: the charts (their notes, the
		/// header's version), the music (its rate and length against the project's), the hit tracks, the jacket (its
		/// size, and its four colours where the test jacket has them).</summary>
		void CheckExport(int rate, int jw, int jh)
		{
			if (exReport == null || !exReport.Ok) return;
			double musicS = audio.Length;
			foreach (ExportedFile f in exReport.Files) {
				string line = "  " + f.Rel + ": ";
				try {
					if (!File.Exists(f.Path)) { tLog(line + "MISSING"); continue; }
					switch (f.Kind) {
					case ExportReport.KindChart:
						using (Chart c = Chart.Load(f.Path)) {
							byte[] head = File.ReadAllBytes(f.Path);
							string ver = f.Path.EndsWith(".gz", StringComparison.OrdinalIgnoreCase) ? "gzipped" : "version " + ((head[48] << 24) | (head[49] << 16) | (head[50] << 8) | head[51]);
							int want = p.Charts[f.Diff] != null ? p.Charts[f.Diff].Count : -1;
							tLog(line + c.Info.NoteCount + " notes (the project's " + StageProject.DiffFiles[f.Diff] + ": " + want + "), " + ver);
						}
						break;
					case ExportReport.KindMusic:
					case ExportReport.KindHitTrack:
						using (AudioDecoder a = new AudioDecoder(f.Path)) {
							float[] buf = new float[4096 * a.Info.Channels];
							double peak = 0;
							int got, total = 0;
							while ((got = a.Read(buf, 4096)) > 0) { total += got; for (int i = 0; i < got * a.Info.Channels; i++) peak = Math.Max(peak, Math.Abs(buf[i])); }
							tLog(line + string.Format("{0} Hz {1} ch, {2:0.00} s (the music {3:0.00} s), peak {4:0.00}{5}", a.Info.Rate, a.Info.Channels, total / (double)a.Info.Rate, musicS, peak,
							                          a.Info.Rate == rate ? "" : "  (WANTED " + rate + " Hz)"));
						}
						break;
					case ExportReport.KindJacket: {
						int w, h;
						byte[] px = ImageDecoder.Load(f.Path, false, out w, out h);
						if (px == null) { tLog(line + "DOES NOT LOAD"); break; }
						// the test jacket's quadrants: red top left, green top right, blue bottom left, yellow bottom right
						int sz = jh == 256 ? 160 : w;
						Func<int, int, string> at = (x, y) => { int o = (y * w + x) * 4; return px[o] + "," + px[o + 1] + "," + px[o + 2]; };
						tLog(line + w + " x " + h + (w == jw && h == jh ? "" : "  (WANTED " + jw + " x " + jh + ")") + "; quadrants " + at(sz / 8, sz / 8) + " | " + at(sz * 7 / 8, sz / 8) + " | " +
						     at(sz / 8, sz * 7 / 8) + " | " + at(sz * 7 / 8, sz * 7 / 8));
						break;
					}
					default:
						tLog(line + new FileInfo(f.Path).Length + " bytes");
						break;
					}
				} catch (Exception e) {
					tLog(line + "FAILED: " + e.Message);
				}
			}
		}
	}
}
