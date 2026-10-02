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
		int tStep;
		double tAt;
		string tDir, tMusic;
		bool tPlayDone;
		Gamepad tPad;
		readonly List<KeyValuePair<double, GamepadState>> tEvents = new List<KeyValuePair<double, GamepadState>>();
		/// <summary>(The autotest) the song time a playtest is to be shot at (GameMain), -1 none.</summary>
		public double TestShotAt = -1;
		public string TestShotName = "";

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

		void TestStep()
		{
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
				tShot("e02_song_playing.png");
				tLog(string.Format("playing with the metronome: beat {0:0.00} after 1.6 s (expect about {1:0.00})", playBeat, p.BeatAt(p.MsAt(0) + 1600 - 60)));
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
				TestPlace(EdType.SlideHold, 34, 90f, 2);
				TestPlace(EdType.Beat, 37, 0, 2);
				TestPlace(EdType.DualHold, 40, 0, 1.5);
				for (int k = 0; k < 8; k++) TestPlace(EdType.Hit, 42 + k * 0.5);
				EdNote fly = TestPlace(EdType.Hit, 47);
				fly.FlyIn = true;
				TestPlace(EdType.Critical, 48);
				tLog(string.Format("painted {0} notes; the dual slide's arrows {1} and {2}", Notes.Count, dual.Dir, dual.Dir2));
				sel.Clear();
				cursorBeat = 18;
				viewStart = 12;
				Next(1.5);
				break;
			}
			case 4:
				if (needBuild || report == null) { tAt += 0.2; break; }
				tShot("e03_chart.png");
				tLog(string.Format("built: ok {0}, {1} errors, {2} warnings, preview chart {3}", report.Ok, report.Errors, report.Warnings, pvChart != null ? pvChart.Info.NoteCount + " notes" : "none"));
				foreach (Ugcc.Core.BuildIssue x in report.Issues) tLog("  check: " + x.Severity + " " + x.File + (x.HasBeat ? " beat " + x.Beat : "") + ": " + x.Text);
				sel.Clear();
				sel.Add(Notes.Find(x => Math.Abs(x.Beat - 32) < 1e-6));
				cursorBeat = 32;
				Next(0.8);
				break;
			case 5: {
				tShot("e04_inspector.png");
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
				tShot("e15_stage_overview.png");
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
				// the small one on the course, both sides, spinning
				Changing();
				StageD.Objects.Add(new StageObject { Name = "tori", Model = a, At = 8, Every = 4, Until = 60, Offset = new double[] { 7, 2, 0 }, Mirror = true, Spin = 45, Color = "#ff80ffff" });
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
				// installed as a custom song of UGCC-PC (into the test's own Songs folder)
				exTarget = ExTarget.Ugcc;
				InstallUgcc();
				string ini = exInstall != null && exInstall.Ok ? Path.Combine(exInstall.Folder, "song.ini") : "";
				tLog(string.Format("installed in UGCC-PC: ok {0}, {1} errors, {2} warnings, {3}", exInstall != null && exInstall.Ok, exInstall != null ? exInstall.Errors : -1,
				                   exInstall != null ? exInstall.Warnings : -1, File.Exists(ini) ? Path.GetFileName(exInstall.Folder) + "/song.ini written, " + Directory.GetFiles(exInstall.Folder).Length + " files" : "NO song.ini"));
				Game g = game();
				if (g != null && File.Exists(ini)) {
					using (Game again = g.HasData ? Game.Open(g.Root, Path.GetDirectoryName(exInstall.Folder)) : Game.OpenNone(Path.GetDirectoryName(exInstall.Folder))) {
						Song c = Array.Find(again.Songs, x => x.IsCustom && x.CustomDir.TrimEnd('/', '\\').EndsWith(p.Name, StringComparison.OrdinalIgnoreCase));
						tLog("the game lists it: " + (c != null ? "\"" + c.Title + "\" under CUSTOM, " + (c.Info.HasChart(2) ? "HARD " + c.Info.Level(2) : "no HARD") : "NO"));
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
		string tOwnSmall, tOwnBig;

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
