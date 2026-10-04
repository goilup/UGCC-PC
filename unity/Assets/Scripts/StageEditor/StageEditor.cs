// StageEditor.cs -- the stage editor (docs/chart-editor.md, step E2): a
// screen of UGCC-PC, reached from the title.  It edits a stage project
// (StageProject, docs/stage-project.md) and plays it in the game itself.
//
//   the start page   the projects in the Projects folders; a new one from a
//                    music file; any project folder
//   SONG             title, artist, music, jacket, levels, the preview; the
//                    tempo and the first beat: found from the music, tapped,
//                    typed, checked against a metronome
//   CHART            the timeline (waveform, beat grid), the notes painted
//                    with the mouse or keys or recorded by playing them with
//                    the game's controls; a preview of the stage at the cursor
//                    through the chart's own camera; the checks
//   COURSE & CAMERA  the course from segments, the camera from shots (StageEditorCourse.cs)
//   STAGE            the scenery from the game's models, the environment cues (StageEditorStage.cs)
//   EXPORT           a custom song of UGCC-PC, or in place of a song of Wai Wai
//                    Party or the arcade (StageEditorExport.cs)
//
// Every change is built in the background (the core's build, into a working
// copy: the same files ugcc_build makes), so the preview and the checks are
// always the game's own; Playtest plays that build in the game from the
// cursor.  This file: the shell (pages, project, undo, build, playtest,
// widgets); StageEditorSong.cs, StageEditorChart.cs and the others: the tabs.
using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using Ugcc.Core;
using Ev = UnityEngine.Event;

namespace Ugcc
{
	public sealed partial class StageEditor : IDisposable
	{
		enum Page { Start, Song, Chart, Course, Stage, Export }

		/// <summary>Back to the title.</summary>
		public Action Close;
		/// <summary>Play a build in the game: the song (not in the game's list), the slot, autoplay, the song
		/// time (s) to start from.</summary>
		public Action<Song, int, bool, double> Playtest;

		readonly Settings st;
		readonly PlayInput input;
		readonly Func<Game> game;
		readonly EditorAudio audio;
		Page page = Page.Start;
		StageProject p;
		bool dirty;                           // unsaved changes
		int saves;                            // saves so far (an undo past a save writes what it brings back)
		string status = "";
		double statusAt = -10;
		bool statusBad;

		// the background build
		bool needBuild;
		double changedAt;
		BuildReport report;
		Chart pvChart;                        // the current chart as built: its course and camera
		RailPoint[] pvRail = new RailPoint[0];
		int pvDiff = -1;
		string buildError = "";

		public StageEditor(GameObject host, Settings settings, PlayInput inp, Func<Game> g)
		{
			st = settings;
			input = inp;
			game = g;
			audio = new EditorAudio(host);
			Setup3D(host);
		}

		/// <summary>False in an autotest: the player's settings are left alone.</summary>
		public bool Persist = true;
		void SaveSt() { if (Persist) st.Save(); }

		/// <summary>Where the background builds go (an autotest gives its own).</summary>
		public string DataRoot;
		string DataDir { get { return DataRoot ?? Path.Combine(Application.persistentDataPath, "StageEditor"); } }

		/// <summary>Where projects are listed from: a Projects folder beside the game and one in the player's data
		/// (where new ones are made).</summary>
		public static string[] ProjectRoots
		{
			get {
				return new[] {
					Path.Combine(Application.persistentDataPath, "Projects"),
					Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Projects"))
				};
			}
		}

		public bool HasProject { get { return p != null; } }
		public string ProjectName { get { return p != null ? p.Name : ""; } }

		// ---- opening and closing --------------------------------------------------------------

		/// <summary>Into the editor: the start page (a project left open is saved and closed; the last one is first
		/// on the list, to continue it).</summary>
		public void Enter()
		{
			if (p != null) { if (dirty && Persist) Save(); CloseProject(); }
			page = Page.Start;
			impOpen = false;
			ScanProjects();
		}

		public void OpenProject(string folder)
		{
			StageProject np;
			try {
				np = StageProject.Load(folder);
			} catch (Exception e) {
				Say("Couldn't open " + folder + ": " + e.Message, true);
				page = Page.Start;
				return;
			}
			p = np;
			dirty = false;
			undo.Clear();
			redo.Clear();
			sel.Clear();
			st.editorProject = folder;
			SaveSt();
			diff = 2;
			for (int d = 0; d < 4 && p.Charts[diff] == null; d++) diff = d;
			if (p.Charts[diff] == null) diff = 2;
			cursorBeat = 0;
			viewStart = -2;
			LoadMusic();
			page = p.Charts[diff] != null && p.Charts[diff].Count > 0 ? Page.Chart : Page.Song;
			RequestBuild();
			Say(p.LoadNotes.Count > 0 ? p.LoadNotes[0] + (p.LoadNotes.Count > 1 ? " (and " + (p.LoadNotes.Count - 1) + " more)" : "") : "Opened " + p.Name + ".", p.LoadNotes.Count > 0);
		}

		void LoadMusic()
		{
			try {
				if (p != null && File.Exists(p.MusicPath)) audio.Load(p.MusicPath);
				else if (p != null) Say("Can't find the music \"" + p.Music + "\". Choose it again on the SONG tab.", true);
			} catch (Exception e) {
				Say("Can't play the music: " + e.Message + " (only WAV is supported for now).", true);
			}
		}

		void CloseProject()
		{
			audio.Stop();
			StopRecording();
			Free3D();
			if (pvChart != null) { pvChart.Dispose(); pvChart = null; }
			pvRail = new RailPoint[0];
			pvKeys = new CameraKey[0];
			liveRail = null;
			FreeOfficial();
			FreeTrack();
			loopFrom = loopTo = double.NaN;
			loopOn = false;
			compareOn = false;
			selKey = selPoint = -1;
			fly = Fly.None;
			dirDrag = DirDrag.None;
			pointDrag = PointDrag.None;
			p = null;
			report = null;
			page = Page.Start;
			ScanProjects();
		}

		void Leave()
		{
			audio.Stop();
			StopRecording();
			if (dirty) Save();                       // nothing is lost by leaving
			if (Close != null) Close();
		}

		void Say(string s, bool bad = false)
		{
			status = s;
			statusAt = Time.realtimeSinceStartupAsDouble;
			statusBad = bad;
		}

		bool Save()
		{
			if (p == null) return false;
			try {
				p.Save();
				saves++;
				dirty = false;
				Say("Saved " + p.Name + ".");
				return true;
			} catch (Exception e) {
				Say("Couldn't save: " + e.Message, true);
				return false;
			}
		}

		// ---- undo -------------------------------------------------------------------------------

		sealed class UndoState
		{
			public List<EdNote>[] Charts = new List<EdNote>[4];
			public List<double> TempoBeat;
			public List<int> TempoBpm;
			public double Offset, PreviewFrom, PreviewTo, End;
			public int[] Level;
			public string Title, Artist, Sort, Music, Jacket;
			public CourseModel Course;
			public CameraModel Camera;
			public StageData Stage;
			public bool CourseEdited, CameraEdited, StageEdited, UgccOnly;
			public List<Section> Sections;
			public string[] Shot = new string[4];
			public string ShotSounds;
			public int Diff;                      // the difficulty shown: the course, camera and stage above are its
			public int Saves;
			public JObj[] ChartExtra;
		}

		readonly List<UndoState> undo = new List<UndoState>(), redo = new List<UndoState>();

		UndoState Take()
		{
			UndoState s = new UndoState();
			for (int d = 0; d < 4; d++) {
				if (p.Charts[d] == null) continue;
				s.Charts[d] = new List<EdNote>(p.Charts[d].Count);
				foreach (EdNote n in p.Charts[d]) s.Charts[d].Add(n.Clone());
			}
			s.TempoBeat = new List<double>(p.TempoBeat);
			s.TempoBpm = new List<int>(p.TempoBpm);
			s.Offset = p.Offset; s.PreviewFrom = p.PreviewFrom; s.PreviewTo = p.PreviewTo; s.End = p.End;
			s.Level = (int[])p.Level.Clone();
			s.Title = p.Title; s.Artist = p.Artist; s.Sort = p.Sort; s.Music = p.Music; s.Jacket = p.Jacket;
			s.Course = p.Course != null ? p.Course.Clone() : null;
			s.Camera = p.Camera != null ? p.Camera.Clone() : null;
			s.CourseEdited = p.CourseEdited;
			s.CameraEdited = p.CameraEdited;
			s.Stage = p.Stage != null ? p.Stage.Clone() : null;
			s.StageEdited = p.StageEdited;
			s.Sections = p.Sections.ConvertAll(x => x.Clone());
			s.UgccOnly = p.UgccOnly;
			for (int d = 0; d < 4; d++) s.Shot[d] = p.Shot(d);
			s.ShotSounds = p.ShotSounds;
			s.Diff = diff;
			s.Saves = saves;
			s.ChartExtra = (JObj[])p.ChartExtra.Clone();
			return s;
		}

		void Put(UndoState s)
		{
			if (diff != s.Diff) { diff = s.Diff; sel.Clear(); }   // back to the difficulty the change was made on (its course, camera, stage)
			for (int d = 0; d < 4; d++) p.Charts[d] = s.Charts[d];
			Array.Copy(s.ChartExtra, p.ChartExtra, 4);
			p.TempoBeat.Clear(); p.TempoBeat.AddRange(s.TempoBeat);
			p.TempoBpm.Clear(); p.TempoBpm.AddRange(s.TempoBpm);
			p.Offset = s.Offset; p.PreviewFrom = s.PreviewFrom; p.PreviewTo = s.PreviewTo; p.End = s.End;
			Array.Copy(s.Level, p.Level, 4);
			bool music = p.Music != s.Music;
			p.Title = s.Title; p.Artist = s.Artist; p.Sort = s.Sort; p.Music = s.Music; p.Jacket = s.Jacket;
			p.Course = s.Course;
			p.Camera = s.Camera;
			bool saved = s.Saves != saves;           // the files are as saved since: what comes back is written again
			p.CourseEdited = s.CourseEdited || (saved && s.Course != null);
			p.CameraEdited = s.CameraEdited || (saved && s.Camera != null);
			p.Stage = s.Stage;
			p.StageEdited = s.StageEdited || (saved && s.Stage != null);
			p.Sections = s.Sections;
			p.UgccOnly = s.UgccOnly;
			for (int d = 0; d < 4; d++) p.SetShot(d, s.Shot[d]);
			p.ShotSounds = s.ShotSounds;
			selObj = -1;
			selSeg = -1;
			selShot = -1;
			if (music) LoadMusic();
			sel.Clear();
		}

		/// <summary>Before a change: the state as it was, for Ctrl+Z.</summary>
		void Changing()
		{
			if (p == null) return;
			undo.Add(Take());
			if (undo.Count > 300) undo.RemoveAt(0);
			redo.Clear();
		}

		/// <summary>After a change: unsaved, and built again shortly.</summary>
		void Changed()
		{
			dirty = true;
			editStamp++;
			if (liveRail != null) liveRail = PointsCourse ? RailOfPoints() : null;       // (an undo: the course it brings back, at once)
			RequestBuild();
		}

		void Undo()
		{
			if (undo.Count == 0) { Say("Nothing to undo."); return; }
			redo.Add(Take());
			Put(undo[undo.Count - 1]);
			undo.RemoveAt(undo.Count - 1);
			Changed();
			Say("Undone.");
		}

		void Redo()
		{
			if (redo.Count == 0) { Say("Nothing to redo."); return; }
			undo.Add(Take());
			Put(redo[redo.Count - 1]);
			redo.RemoveAt(redo.Count - 1);
			Changed();
			Say("Redone.");
		}

		// ---- the background build ---------------------------------------------------------------

		void RequestBuild()
		{
			needBuild = true;
			changedAt = Time.realtimeSinceStartupAsDouble;
		}

		string WorkDir { get { return Path.Combine(DataDir, "work", p.Name + ".ugcproj"); } }
		string BuildSongs { get { return Path.Combine(DataDir, "build"); } }

		/// <summary>The project as it is now, built (every chart, the media where they are) and checked; the
		/// current chart loaded for the preview.</summary>
		void Build()
		{
			needBuild = false;
			if (p == null) return;
			try {
				p.WriteWorkingCopy(WorkDir, true);
				// what the course and camera were as built (making them points or keys takes the build's)
				for (int d = 0; d < 4; d++) {
					ProjectPart<CourseModel> cp = p.CourseParts[d] ?? p.CourseParts[4];
					ProjectPart<CameraModel> mp = p.CameraParts[d] ?? p.CameraParts[4];
					builtCourse[d] = cp != null && cp.Model != null ? cp.Model.ToJson() : null;
					builtCamera[d] = mp != null && mp.Model != null ? mp.Model.ToJson() : null;
				}
				BuildOptions o = new BuildOptions { LinkMedia = 1, OnlyDiff = -1, FromBeat = double.NaN };
				report = BuildReport.Run(WorkDir, BuildSongs, o);
				buildError = "";
				RateCharts();
				LoadPreview();
				Load3D();
			} catch (Exception e) {
				buildError = e.Message;
			}
		}

		void LoadPreview()
		{
			// the 3D stage keeps the chart it was loaded with; that one goes with the stage (Free3D)
			if (pvChart != null && pvChart != pvStageChart) pvChart.Dispose();
			pvChart = null;
			pvRail = new RailPoint[0];
			pvDiff = -1;
			pvKeys = new CameraKey[0];
			liveRail = null;
			editStamp++;
			if (report == null || string.IsNullOrEmpty(report.Folder) || p.Charts[diff] == null) return;
			string path = Path.Combine(report.Folder, StageProject.DiffFiles[diff] + ".dat");
			if (!File.Exists(path)) return;
			try {
				pvChart = Chart.Load(path);
				pvRail = pvChart.Rail();
				float scale;
				pvKeys = pvChart.CameraKeys(out scale);
				PrepareTrack();                                  // (a made hit track ready before Space is pressed)
				pvDiff = diff;
			} catch (Exception e) {
				buildError = e.Message;
			}
		}

		/// <summary>Play the chart in the game from `fromBeat` (NaN: the start).</summary>
		void StartPlaytest(double fromBeat, bool auto)
		{
			if (p == null || p.Charts[diff] == null) return;
			if (game() == null) { Say("To playtest, choose a game folder (or play without game data) on the title screen first.", true); return; }
			audio.Stop();
			StopRecording();
			try {
				p.WriteWorkingCopy(WorkDir, false);
				BuildOptions o = new BuildOptions { LinkMedia = 1, OnlyDiff = diff, FromBeat = fromBeat };
				BuildReport r = BuildReport.Run(WorkDir, Path.Combine(DataDir, "playtest"), o);
				if (!r.Ok) {
					report = r;
					foreach (BuildIssue x in r.Issues) if (x.Severity == 2) { Say("Can't playtest yet: " + x.Text + (x.HasBeat ? " (beat " + StageProject.Fmt(x.Beat) + ")" : ""), true); break; }
					return;
				}
				Song s = new Song {
					Index = -1, Title = p.Title.Length > 0 ? p.Title : p.Name, Artist = p.Artist, Sort = p.Sort, Short = "editor/" + p.Name,
					Bpm = p.TempoBpm.Count > 0 ? p.TempoBpm[0].ToString() : "", Duration = "", MusicPath = p.MusicPath, JacketPath = p.JacketPath,
					StartPath = "", CustomDir = r.Folder
				};
				s.Info.Genre = SongText.GenreCustom;
				s.Info.CamDistScale = (float)p.Info.Num("camera_scale", 1.0);
				s.Info.SeSet = (int)p.Info.Num("se_set", 1);
				s.Info.FxSkin = (int)p.Info.Num("fx_skin", 0);
				string shot = MakeHitTracks(r.Folder, diff);              // the chart's hit track (made, or the author's), as the game plays it
				for (int d = 0; d < 4; d++) {
					bool has = d == diff;
					s.Info.SetChart(d, Math.Max(1, p.Level[d]), has);
					s.ChartPath[d] = has ? Path.Combine(r.Folder, StageProject.DiffFiles[d] + ".dat") : "";
					s.ChartStem[d] = StageProject.DiffFiles[d];
					s.HitTrack[d] = has ? shot : "";
				}
				double from = double.IsNaN(fromBeat) ? 0.0 : Math.Max(0.0, p.MsAt(fromBeat) / 1000.0);
				playtestFrom = fromBeat;
				playtestAuto = auto;
				if (Playtest != null) Playtest(s, diff, auto, from);
			} catch (Exception e) {
				Say("Couldn't start the playtest: " + e.Message, true);
			}
		}

		double playtestFrom = double.NaN;
		bool playtestAuto;

		/// <summary>Whether a playtest plays itself: AUTO (top right, kept in the settings), Shift+F5 the other way.</summary>
		bool PlaytestAuto(bool shift) { return st.editorAuto != shift; }

		void ToggleAuto()
		{
			st.editorAuto = !st.editorAuto;
			SaveSt();
			Say(st.editorAuto ? "AUTO is on: playtests play themselves, to record footage. Click AUTO again to play them yourself."
			                  : "AUTO is off: you play the playtests yourself.");
		}

		/// <summary>Back from a playtest: what it scored.</summary>
		public void PlaytestDone(Result r, bool finished)
		{
			tPlayDone = true;
			string where = (double.IsNaN(playtestFrom) ? "" : " from beat " + StageProject.Fmt(playtestFrom)) + (playtestAuto ? " on AUTO" : "");
			if (finished) Say(string.Format("Playtest{0}: {1:N0}   GREAT {2}  COOL {3}  GOOD {4}  MISS {5}   max chain {6}", where, r.Total, r.Great, r.Cool, r.Good, r.Miss, r.MaxChain));
			else Say("Playtest" + where + " stopped.");
		}

		// ---- per frame -------------------------------------------------------------------------

		public void Update()
		{
			if (p == null) return;
			double now = Time.realtimeSinceStartupAsDouble;
			if (needBuild && now - changedAt > 0.35) Build();
			if (pvDiff != diff && report != null) { LoadPreview(); Load3D(); }
			if (audio.Playing) {
				double t = audio.Now();
				playBeat = p.BeatAt(t * 1000.0);
				if (recording) RecordFrame();
				audio.Schedule(Ticks);
				if (audio.Clip != null && t > audio.Length + 0.5) StopPlayback(true);
				FollowPlayhead();
				LoopUpdate();
			}
			if (page == Page.Course) CourseUpdate();
		}

		double playBeat;

		/// <summary>The metronome and the note ticks between two song times (s).</summary>
		IEnumerable<KeyValuePair<double, EditorAudio.Tick>> Ticks(double from, double to)
		{
			List<KeyValuePair<double, EditorAudio.Tick>> list = new List<KeyValuePair<double, EditorAudio.Tick>>();
			double b0 = Math.Ceiling(p.BeatAt(from * 1000.0) - 1e-9), b1 = p.BeatAt(to * 1000.0);
			if (st.editorMetronome && (page == Page.Song || !recording))
				for (double b = b0; b <= b1; b++)
					list.Add(new KeyValuePair<double, EditorAudio.Tick>(p.MsAt(b) / 1000.0, Mod(b, 4) == 0 ? EditorAudio.Tick.Bar : EditorAudio.Tick.Beat));
			List<EdNote> notes = page == Page.Chart ? p.Charts[diff] : null;
			if (st.editorTicks && notes != null && !recording && audio.Track == null) {     // (a hit track plays the notes itself)
				double fb = p.BeatAt(from * 1000.0);
				foreach (EdNote n in notes) {
					if (n.Beat >= fb - 1e-9 && n.Beat <= b1 && !n.Adlib && !n.Fake) list.Add(new KeyValuePair<double, EditorAudio.Tick>(p.MsAt(n.Beat) / 1000.0, EditorAudio.Tick.Note));
					if (n.Sustained && n.EndBeat >= fb && n.EndBeat <= b1) list.Add(new KeyValuePair<double, EditorAudio.Tick>(p.MsAt(n.EndBeat) / 1000.0, EditorAudio.Tick.Hold));
				}
			}
			return list;
		}

		static double Mod(double a, double m) { double r = a % m; return r < 0 ? r + m : r; }

		double Latency { get { return SongClock.DeviceLatency() + st.audioOffsetMs / 1000.0; } }

		void StartPlayback(double fromBeat)
		{
			if (p == null || audio.Clip == null) { Say("There's no music yet. Choose it on the SONG tab.", true); return; }
			audio.MusicVolume = st.musicVolume;
			audio.TickVolume = Mathf.Clamp01(st.hitVolume);
			audio.Track = PlaybackTrack();                         // the chart's hit track, as the game plays it
			audio.TrackVolume = Mathf.Clamp01(st.hitVolume);
			playStartBeat = fromBeat;
			audio.Play(p.MsAt(fromBeat) / 1000.0, Latency);
			playBeat = fromBeat;
		}

		double playStartBeat;

		/// <summary>Playback stopped: paused where it got to (Space goes on from there), or (`back`) back to the marker. The
		/// marker (the yellow line) stays where it was put either way.</summary>
		void StopPlayback(bool back)
		{
			if (!audio.Playing) return;
			double at = playBeat;
			audio.Stop();
			if (recording) StopRecording();
			if (back) playPos = double.NaN;
			else { playPos = at; pausedMarker = cursorBeat; }
		}

		// ---- drawing -------------------------------------------------------------------------------

		float u, W, H;

		public void Draw()
		{
			u = Ui.Unit;
			// a click anywhere lets go of a text field (it takes its focus back if the click is on it): Space and the other
			// keys work again after a field was used
			if (Ev.current.type == EventType.MouseDown) GUIUtility.keyboardControl = 0;
			W = Screen.width;
			H = Screen.height;
			Ui.Page(Time.realtimeSinceStartup);
			if (p == null) page = Page.Start;
			float top = TopBar();
			Rect area = new Rect(16 * u, top + 12 * u, W - 32 * u, H - top - 12 * u - 52 * u);
			switch (page) {
			case Page.Start: StartPage(area); break;
			case Page.Song: SongTab(area); break;
			case Page.Chart: ChartTab(area); break;
			case Page.Course: CourseTab(area); break;
			case Page.Stage: StageTab(area); break;
			default: ExportTab(area); break;
			}
			StatusBar();
			if (page != Page.Start) Keys(Ev.current);
		}

		static readonly string[] TabNames = { "", "SONG", "CHART", "COURSE & CAMERA", "STAGE", "EXPORT" };

		float TopBar()
		{
			float h = 64 * u;
			Ui.VGrad(new Rect(0, 0, W, h), Theme.TopBarTop, Theme.TopBarBottom);
			Ui.Fill(new Rect(0, h - 2 * u, W, 2 * u), Theme.TopBarLines);
			Ui.Text(new Rect(20 * u, 0, 400 * u, h), "STAGE EDITOR", 30 * u, Theme.TopBarText, TextAnchor.MiddleLeft, true);
			Ui.Text(new Rect(20 * u, h - 20 * u, 240 * u, 18 * u), BuildInfo.Short, 13 * u, Theme.A(Theme.TopBarText, 0.6f), TextAnchor.MiddleLeft);   // which build (bug reports)
			float x = 260 * u;
			if (p != null) {
				Ui.Fit(new Rect(x, 0, 300 * u, h), p.Name + (dirty ? "  *" : ""), 22 * u, Theme.TopBarText, TextAnchor.MiddleLeft);
				x += 310 * u;
				for (int i = 1; i < TabNames.Length; i++) {
					float tw = (i == 3 ? 210 : 120) * u;
					if (Tab(new Rect(x, 10 * u, tw, h - 20 * u), TabNames[i], (int)page == i)) { page = (Page)i; GUIUtility.keyboardControl = 0; }
					x += tw + 6 * u;
				}
			}
			float bx = W - 20 * u;
			bx -= 130 * u;
			if (Button(new Rect(bx, 10 * u, 130 * u, h - 20 * u), p != null ? "Close" : "Back")) {
				if (p != null) { if (dirty) Save(); CloseProject(); }
				else if (impOpen) impOpen = false;
				else Leave();
			}
			if (p != null) {
				bx -= 136 * u;
				if (Button(new Rect(bx, 10 * u, 130 * u, h - 20 * u), "Save", dirty)) Save();
				bx -= 186 * u;
				if (Button(new Rect(bx, 10 * u, 180 * u, h - 20 * u), "Playtest  F5", false, p.Charts[diff] != null)) StartPlaytest(page == Page.Chart ? Math.Max(0, Math.Floor(cursorBeat)) : double.NaN, PlaytestAuto(false));
				bx -= 106 * u;
				if (Button(new Rect(bx, 10 * u, 100 * u, h - 20 * u), "AUTO", st.editorAuto)) ToggleAuto();
			}
			return h;
		}

		void StatusBar()
		{
			float h = 44 * u;
			Rect r = new Rect(0, H - h, W, h);
			Ui.VGrad(r, Theme.HelpTop, Theme.HelpBottom);
			Ui.Fill(new Rect(0, r.y, W, 1.5f * u), Theme.HelpFrame);
			double age = Time.realtimeSinceStartupAsDouble - statusAt;
			string legend = page == Page.Chart ? ChartLegend() : page == Page.Song ? "Space: play / pause     T: tap the beat     Ctrl+S: save     Ctrl+Z: undo"
			              : page == Page.Course ? CourseLegend()
			              : page == Page.Stage ? "Add scenery with + Object or a kit     Click a cue on the timeline to edit it, right-click to delete it     Space: play / pause     F5: playtest"
			              : page == Page.Export ? "Choose the game and the song to replace, then Export. Nothing is written if the checks find an error." : "";
			if (age < 12 && status.Length > 0) Ui.Fit(new Rect(16 * u, r.y, W * 0.62f, h), status, 19 * u, statusBad ? Theme.Error : Theme.HelpText, TextAnchor.MiddleLeft, true);
			else Ui.Fit(new Rect(16 * u, r.y, W * 0.62f, h), legend, 17 * u, Theme.HelpTextDim, TextAnchor.MiddleLeft);
			if (p != null && report != null) {
				string s = report.Errors > 0 ? report.Errors + " error" + (report.Errors == 1 ? "" : "s") : report.Warnings > 0 ? report.Warnings + " warning" + (report.Warnings == 1 ? "" : "s") : "no problems found";
				string made = p.UgccOnly ? "   ·   UGCC only" : report.GameLimits == 0 ? "   ·   fits the real games" : "";
				Ui.Fit(new Rect(W * 0.64f, r.y, W * 0.36f - 16 * u, h), "Checks: " + s + made + (buildError.Length > 0 ? "   (" + buildError + ")" : ""), 17 * u,
				       report.Errors > 0 ? Theme.Error : Theme.HelpTextDim, TextAnchor.MiddleRight);
			}
		}

		// ---- the start page ------------------------------------------------------------------------

		readonly List<string> projects = new List<string>();
		string newName = "";

		void ScanProjects()
		{
			projects.Clear();
			foreach (string root in ProjectRoots) {
				if (!Directory.Exists(root)) continue;
				foreach (string d in Directory.GetDirectories(root))
					if (File.Exists(Path.Combine(d, "project.json")) && !projects.Contains(d)) projects.Add(d);
			}
			// the last opened first, then the most recently changed
			Dictionary<string, DateTime> when = new Dictionary<string, DateTime>();
			foreach (string d in projects) {
				DateTime t;
				try { t = Directory.GetLastWriteTimeUtc(d); DateTime pj = File.GetLastWriteTimeUtc(Path.Combine(d, "project.json")); if (pj > t) t = pj; } catch (IOException) { t = DateTime.MinValue; }
				when[d] = t;
			}
			string last = st.editorProject ?? "";
			projects.Sort((a, b) => {
				bool la = SameFolder(a, last), lb = SameFolder(b, last);
				if (la != lb) return la ? -1 : 1;
				int c = when[b].CompareTo(when[a]);
				return c != 0 ? c : string.Compare(Path.GetFileName(a), Path.GetFileName(b), StringComparison.OrdinalIgnoreCase);
			});
		}

		void StartPage(Rect area)
		{
			if (impOpen) { ImportPage(area); return; }
			float colW = Mathf.Min(760 * u, area.width * 0.5f - 12 * u);
			Rect left = new Rect(area.x, area.y, colW, area.height);
			Rect right = new Rect(area.x + colW + 24 * u, area.y, area.width - colW - 24 * u, area.height);
			Panel(left);
			float y = left.y + 20 * u, x = left.x + 24 * u, w = left.width - 48 * u;
			Ui.Text(new Rect(x, y, w, 40 * u), "A new stage", 30 * u, Theme.PanelText, TextAnchor.MiddleLeft, true);
			y += 52 * u;
			Ui.Fit(new Rect(x, y, w, 30 * u), "Name your stage, then choose its music (WAV). The editor detects the tempo.", 20 * u, Theme.PanelLabel, TextAnchor.MiddleLeft);
			y += 46 * u;
			newName = Field(new Rect(x, y, w, 50 * u), newName, "newname");
			y += 66 * u;
			if (Button(new Rect(x, y, 300 * u, 54 * u), "Choose the music...", false, newName.Trim().Length > 0)) NewProject();
			y += 90 * u;
			Ui.Text(new Rect(x, y, w, 40 * u), "Open a project", 30 * u, Theme.PanelText, TextAnchor.MiddleLeft, true);
			y += 56 * u;
			if (Button(new Rect(x, y, 300 * u, 54 * u), "Open a folder...")) {
				string f = FolderPicker.Pick("Open a stage project (its .ugcproj folder)", ProjectRoots[0]);
				if (!string.IsNullOrEmpty(f)) OpenProject(f);
			}
			if (Button(new Rect(x + 316 * u, y, 340 * u, 54 * u), "Import from game...", false, CanImport)) { impOpen = true; impHad.Clear(); GUIUtility.keyboardControl = 0; }
			y += 64 * u;
			Ui.Fit(new Rect(x + 316 * u, y, w - 316 * u, 26 * u), CanImport ? "Turn an official song into a project to study or edit." : "Needs a game folder (choose it on the title screen).", 15 * u, Theme.PanelLabel, TextAnchor.UpperLeft);
			y += 40 * u;
			Ui.Para(new Rect(x, y, w, 80 * u), "New projects are saved in " + ProjectRoots[0] + ". Each project is a folder of plain files (see docs/stage-project.md).", 17 * u, Theme.PanelLabel, TextAnchor.UpperLeft);

			Panel(right);
			float ry = right.y + 20 * u;
			Ui.Text(new Rect(right.x + 24 * u, ry, right.width - 48 * u, 40 * u), "Projects", 30 * u, Theme.PanelText, TextAnchor.MiddleLeft, true);
			ry += 56 * u;
			if (projects.Count == 0) Ui.Fit(new Rect(right.x + 24 * u, ry, right.width - 48 * u, 34 * u), "No projects yet.", 20 * u, Theme.PanelLabel, TextAnchor.MiddleLeft);
			// every project (scrolls), the last one opened first, to continue it
			Rect listR = new Rect(right.x + 20 * u, ry, right.width - 40 * u, right.yMax - ry - 16 * u);
			float rowH = 64 * u;
			projScroll = GUI.BeginScrollView(listR, projScroll, new Rect(0, 0, listR.width - 24 * u, projects.Count * rowH), GUIStyle.none, GUI.skin.verticalScrollbar);
			string pick = null;
			for (int i = 0; i < projects.Count; i++) {
				float yy = i * rowH;
				if (yy + rowH < projScroll.y || yy > projScroll.y + listR.height) continue;
				string d = projects[i], name = Path.GetFileName(d);
				if (name.EndsWith(".ugcproj", StringComparison.OrdinalIgnoreCase)) name = name.Substring(0, name.Length - 8);
				bool last = i == 0 && SameFolder(d, st.editorProject);
				// (a row drawn as GUI textures: the scroll view moves them, as it does not the UI's own shapes)
				if (ListButton(new Rect(0, yy, listR.width - 28 * u, 56 * u), last ? "Continue: " + name : name, last)) pick = d;
			}
			GUI.EndScrollView();
			if (pick != null) OpenProject(pick);
		}

		Vector2 projScroll;

		/// <summary>A button as the editor's others look, made of GUI textures and text: in a list that scrolls, the scroll
		/// view moves it (it does not move the UI's own shapes).</summary>
		bool ListButton(Rect r, string label, bool on)
		{
			bool hover = r.Contains(Ev.current.mousePosition);
			if (Ev.current.type == EventType.Repaint) {
				Color top = on ? Theme.TabOnTop : Theme.TabOffTop;
				if (hover) top = Color.Lerp(top, Color.white, 0.18f);
				GUI.DrawTexture(r, Hud.White, ScaleMode.StretchToFill, true, 0, top, 0, 6 * u);
				GUI.DrawTexture(r, Hud.White, ScaleMode.StretchToFill, true, 0, Theme.TabFrame, 1.5f * u, 6 * u);
			}
			Ui.Fit(new Rect(r.x + 14 * u, r.y, r.width - 28 * u, r.height), label, Mathf.Min(22 * u, r.height * 0.42f), on ? Theme.TabOnText : Theme.TabOffText, TextAnchor.MiddleLeft, true);
			return GUI.Button(r, GUIContent.none, GUIStyle.none);
		}

		static bool SameFolder(string a, string b)
		{
			if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b)) return false;
			try { return string.Equals(Path.GetFullPath(a).TrimEnd('\\', '/'), Path.GetFullPath(b).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase); }
			catch (Exception) { return false; }
		}

		void NewProject()
		{
			string name = newName.Trim();
			foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
			if (name.Length == 0) return;
			string music = FolderPicker.PickFile("Music for " + name, null, "Music (WAV)", "*.wav;*.opus");
			if (string.IsNullOrEmpty(music)) return;
			string folder = Path.Combine(ProjectRoots[0], name + ".ugcproj");
			try {
				Say("Detecting the tempo...");
				EditorAudio probe = audio;
				probe.Load(music);
				int rate;
				BeatDetect.Result r = BeatDetect.Find(probe.Mono(out rate), rate);
				StageProject np = StageProject.Create(folder, newName.Trim(), music, r.Bpm, Math.Round(r.OffsetMs, 1));
				OpenProject(np.Folder);
				page = Page.Song;
				Say(string.Format("Created {0}. Detected {1} BPM with the first beat at {2:0} ms. Press Space to check it against the metronome.", np.Name, r.Bpm, r.OffsetMs));
			} catch (Exception e) {
				Say("Couldn't create the project: " + e.Message, true);
			}
		}

		// ---- widgets -------------------------------------------------------------------------------

		void Panel(Rect r)
		{
			Ui.RoundRect(r, 10 * u, Theme.PanelTop, Theme.PanelBottom);
			Ui.RoundFrame(r, 10 * u, Theme.PanelFrame, 1.5f * u);
		}

		bool Tab(Rect r, string label, bool on)
		{
			Ui.Tab(r, label, on || r.Contains(Ev.current.mousePosition), u);
			return GUI.Button(r, GUIContent.none, GUIStyle.none);
		}

		/// <summary>A button: `on` lit, `enabled` false greyed and dead.</summary>
		bool Button(Rect r, string label, bool on = false, bool enabled = true)
		{
			bool hover = enabled && r.Contains(Ev.current.mousePosition);
			Color top = on ? Theme.TabOnTop : Theme.TabOffTop, bottom = on ? Theme.TabOnBottom : Theme.TabOffBottom;
			if (hover) { top = Color.Lerp(top, Color.white, 0.18f); bottom = Color.Lerp(bottom, Color.white, 0.1f); }
			float a = enabled ? 1f : 0.4f;
			Ui.RoundRect(r, 6 * u, Theme.A(top, a * top.a), Theme.A(bottom, a * bottom.a));
			Ui.RoundFrame(r, 6 * u, Theme.A(Theme.TabFrame, a), 1.5f * u);
			Ui.Fit(new Rect(r.x + 6 * u, r.y, r.width - 12 * u, r.height), label, Mathf.Min(22 * u, r.height * 0.48f), Theme.A(on ? Theme.TabOnText : Theme.TabOffText, a), TextAnchor.MiddleCenter, true);
			return enabled && GUI.Button(r, GUIContent.none, GUIStyle.none);
		}

		GUIStyle fieldStyle;

		GUIStyle FieldStyle(float size)
		{
			if (fieldStyle == null || fieldStyle.fontSize != (int)size || fieldStyle.font != Ui.SansFont) {
				fieldStyle = new GUIStyle(GUI.skin.textField) { fontSize = (int)size, alignment = TextAnchor.MiddleLeft, font = Ui.SansFont,
				                                                padding = new RectOffset((int)(10 * u), (int)(10 * u), 0, 0) };
				fieldStyle.normal.background = fieldStyle.focused.background = fieldStyle.hover.background = Hud.White;
				fieldStyle.normal.textColor = fieldStyle.focused.textColor = fieldStyle.hover.textColor = Theme.CardText;
			}
			return fieldStyle;
		}

		/// <summary>A text field.</summary>
		string Field(Rect r, string value, string id)
		{
			Ui.Frame(new Rect(r.x - 2 * u, r.y - 2 * u, r.width + 4 * u, r.height + 4 * u), Theme.SearchFrame, 2f * u);
			GUI.SetNextControlName(id);
			return GUI.TextField(r, value ?? "", FieldStyle(Mathf.Min(24 * u, r.height * 0.5f)));
		}

		readonly Dictionary<string, string> numText = new Dictionary<string, string>();

		/// <summary>A number field with − and + buttons; returns true and the new value when it changes.</summary>
		bool Number(Rect r, string id, double value, double step, double min, double max, string fmt, out double result)
		{
			result = value;
			float bw = r.height;
			bool focused = GUI.GetNameOfFocusedControl() == id;
			string shown;
			if (!focused || !numText.TryGetValue(id, out shown)) shown = value.ToString(fmt, System.Globalization.CultureInfo.InvariantCulture);
			string typed = Field(new Rect(r.x, r.y, r.width - 2 * bw - 8 * u, r.height), shown, id);
			bool changed = false;
			if (GUI.GetNameOfFocusedControl() == id) {
				numText[id] = typed;
				double v;
				if (typed != shown && double.TryParse(typed, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v) && v >= min && v <= max && v != value) {
					result = v;
					changed = true;
				}
			} else numText.Remove(id);
			if (Button(new Rect(r.xMax - 2 * bw - 4 * u, r.y, bw, r.height), "−")) { result = Math.Max(min, value - step); changed = true; GUIUtility.keyboardControl = 0; }
			if (Button(new Rect(r.xMax - bw, r.y, bw, r.height), "+")) { result = Math.Min(max, value + step); changed = true; GUIUtility.keyboardControl = 0; }
			return changed;
		}

		void Label(Rect r, string s, bool dim = false)
		{
			Ui.Fit(r, s, Mathf.Min(20 * u, r.height * 0.7f), dim ? Theme.PanelLabel : Theme.PanelText, TextAnchor.MiddleLeft);
		}

		/// <summary>True while a text field has the keyboard (the shortcuts keep quiet).</summary>
		static bool Typing { get { return GUIUtility.keyboardControl != 0; } }

		// ---- keys common to the tabs ----------------------------------------------------------------

		bool spaceHeld;
		double spaceAt;

		void Keys(Ev e)
		{
			if (e.type == EventType.KeyUp && e.keyCode == KeyCode.Space) spaceHeld = false;
			if (e.type != EventType.KeyDown) return;
			bool ctrl = e.control || e.command;
			if (recording) {
				if (e.keyCode == KeyCode.Escape) { StopPlayback(false); e.Use(); }
				return;
			}
			if (e.keyCode == KeyCode.Escape && Typing) { GUIUtility.keyboardControl = 0; e.Use(); return; }
			if (Typing) return;
			if (ctrl && e.keyCode == KeyCode.S) { Save(); e.Use(); return; }
			if (ctrl && e.keyCode == KeyCode.Z) { if (e.shift) Redo(); else Undo(); e.Use(); return; }
			if (ctrl && e.keyCode == KeyCode.Y) { Redo(); e.Use(); return; }
			if (e.keyCode == KeyCode.F5) {
				StartPlaytest(ctrl ? double.NaN : Math.Max(0, Math.Floor(cursorBeat)), PlaytestAuto(e.shift));
				e.Use();
				return;
			}
			if (e.keyCode == KeyCode.Space) {
				// Space held down repeats: one press is one play or stop (a lost key-up lets go after a moment)
				double now = Time.realtimeSinceStartupAsDouble;
				bool repeat = spaceHeld && now - spaceAt < 0.6;
				spaceHeld = true;
				spaceAt = now;
				if (repeat) { e.Use(); return; }
			}
			if (TransportKeys(e)) return;                         // Space, Home, the loop (StageEditorTransport.cs)
			if (page == Page.Song) SongKeys(e);
			else if (page == Page.Chart) ChartKeys(e, ctrl);
			else if (page == Page.Course) CourseKeys(e);
			else if (page == Page.Stage) StageKeys(e);
		}

		public void Dispose()
		{
			if (dirty && p != null && Persist) Save();               // the game closed with the editor open: nothing is lost
			StopRecording();
			audio.Dispose();
			Dispose3D();
			DisposeExport();
			FreeOfficial();
			FreeTrack();
			if (pvChart != null) pvChart.Dispose();
		}
	}
}
