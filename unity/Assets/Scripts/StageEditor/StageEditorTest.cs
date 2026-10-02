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
				tLog("editor test done");
				tLog = null;
				tDone();
				break;
			}
		}
	}
}
