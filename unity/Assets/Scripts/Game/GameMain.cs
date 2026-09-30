// GameMain.cs -- UGCC-PC's one scene, built from code at start-up: the game
// folder, the song select, the play (with its pause menu), the results, and
// the options (controls, audio, display, gameplay); the render loop runs
// uncapped (or at the player's cap / VSync) and every frame draws the song
// at the clock's exact time.
//
// Command line:
//   -game <folder>        the game data folder (else the saved one)
//   -autotest             play one chart on autoplay (muted) with a pause in
//                         it, write screenshots of the three screen modes at
//                         several window shapes and a log, then quit.  With it:
//   -song <short> -diff <slot 0..7: style * 4 + difficulty> -seconds <s> -shots <folder>
//   -aspect <square|arcade|free>   the screen mode of the run
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.InputSystem;
using Ugcc.Core;
using CoreCamera = Ugcc.Core.Camera;

namespace Ugcc
{
	public sealed class GameMain : MonoBehaviour
	{
		enum State { Folder, Select, Play, Results }

		[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
		static void Boot()
		{
			if (FindAnyObjectByType<GameMain>() != null) return;
			GameObject go = new GameObject("UGCC");
			DontDestroyOnLoad(go);
			go.AddComponent<GameMain>();
		}

		static readonly string[] DiffNames = { "EASY", "NORMAL", "HARD", "EXTRA" };
		static readonly string[] DiffNamesWwp = { "EASY", "NORMAL", "HARD", "MASTER" };
		static readonly int[] FpsCaps = { 0, 60, 120, 144, 165, 240, 360, 540 };
		const int PlayLayer = 0;

		Settings st;
		State state = State.Folder;
		Game game;
		string folderText = "", folderError = "";
		int sel, diff = 1, style;              // the chart: style * 4 + diff (style 1 = Active, Wai Wai Party)
		int Slot { get { return style * 4 + diff; } }
		Vector2 listScroll;
		Texture2D jacket;
		int jacketFor = -1;
		string playError = "";

		UnityEngine.Camera bgCam, playCam;
		AudioSource music;
		PlayInput input;
		PlayfieldRenderer field;
		PlaySession play;
		Stage stage;
		StageRenderer stageR;
		string stageNote = "";
		Result lastResult;
		Song lastSong;
		int lastSlot;
		bool lastAuto;

		// menus
		MenuList pauseMenu, options;
		bool optionsOpen;

		// the frame's camera, for projecting the rider
		Matrix4x4 viewProj;
		Rect viewportPx;

		// frame rate
		int fpsFrames;
		double fpsStart;
		float fps;

		// autotest
		bool autotest, persist = true;
		string atSong = "", atShots = "", atAspect = "";
		int atDiff = -1;
		double atSeconds = 0;
		readonly List<double> atMarks = new List<double>();
		int atStep, atFrame;
		double atPauseUntil = -1;
		bool atPaused;
		readonly StringBuilder atLog = new StringBuilder();

		// ---- start-up ---------------------------------------------------------------------

		void Awake()
		{
			Application.runInBackground = true;
			st = Settings.Load();
			string[] args = Environment.GetCommandLineArgs();
			for (int i = 0; i < args.Length; i++) {
				string a = args[i], next = i + 1 < args.Length ? args[i + 1] : "";
				if (a == "-game") st.gameFolder = next;
				else if (a == "-autotest") { autotest = true; persist = false; }
				else if (a == "-song") atSong = next;
				else if (a == "-diff") int.TryParse(next, out atDiff);
				else if (a == "-seconds") double.TryParse(next, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out atSeconds);
				else if (a == "-shots") atShots = next;
				else if (a == "-aspect") atAspect = next.ToLowerInvariant();
			}

			// a short audio buffer (the default is sized for throughput, not latency)
			AudioConfiguration ac = AudioSettings.GetConfiguration();
			if (ac.dspBufferSize == 0 || ac.dspBufferSize > 256) {
				AudioConfiguration want = ac;
				want.dspBufferSize = 256;
				if (!AudioSettings.Reset(want)) AudioSettings.Reset(ac);
			}

			// anything the scene brought along stays out of the way
			foreach (UnityEngine.Camera c in FindObjectsByType<UnityEngine.Camera>(FindObjectsSortMode.None)) c.enabled = false;
			foreach (AudioListener l in FindObjectsByType<AudioListener>(FindObjectsSortMode.None)) l.enabled = false;

			bgCam = new GameObject("Background camera").AddComponent<UnityEngine.Camera>();
			bgCam.transform.SetParent(transform);
			bgCam.clearFlags = CameraClearFlags.SolidColor;
			bgCam.backgroundColor = Color.black;
			bgCam.cullingMask = 0;
			bgCam.depth = -10;
			playCam = new GameObject("Play camera").AddComponent<UnityEngine.Camera>();
			playCam.transform.SetParent(transform);
			playCam.clearFlags = CameraClearFlags.SolidColor;
			playCam.backgroundColor = Color.black;
			playCam.cullingMask = 1 << PlayLayer;
			playCam.depth = 0;
			playCam.enabled = false;
			gameObject.AddComponent<AudioListener>();
			music = gameObject.AddComponent<AudioSource>();
			music.playOnAwake = false;
			input = new PlayInput();
			input.LoadOverrides(st.bindings);
			field = new PlayfieldRenderer(PlayLayer);
			field.SetVisible(false);
			BuildPauseMenu();
			BuildOptions();

			string bad = Native.Check();
			if (bad != null) {
				folderError = "The game core does not match this build: " + bad;
				state = State.Folder;
			} else if (!string.IsNullOrEmpty(st.gameFolder)) {
				OpenGame(st.gameFolder);
			}
			if (string.IsNullOrEmpty(folderText)) folderText = st.gameFolder ?? "";
			st.fullscreen = Screen.fullScreen;
			ApplyFrameRate();
			ApplyVolume();
			fpsStart = Time.realtimeSinceStartupAsDouble;

			if (autotest) AutotestBegin();
		}

		/// <summary>Persist the settings -- not from an autotest run, which must leave the player's alone.</summary>
		void SaveSettings()
		{
			st.bindings = input.SaveOverrides();
			if (persist) st.Save();
		}

		void ApplyFrameRate()
		{
			QualitySettings.vSyncCount = st.vsync ? 1 : 0;
			Application.targetFrameRate = st.fpsCap > 0 ? st.fpsCap : -1;
		}

		void ApplyVolume()
		{
			AudioListener.volume = autotest ? 0f : st.masterVolume;
			if (play != null) play.SetVolumes(st);
		}

		void ApplyFullscreen()
		{
			if (st.fullscreen) Screen.SetResolution(Display.main.systemWidth, Display.main.systemHeight, FullScreenMode.FullScreenWindow);
			else Screen.SetResolution(Mathf.Max(960, Display.main.systemWidth * 2 / 3), Mathf.Max(540, Display.main.systemHeight * 2 / 3), FullScreenMode.Windowed);
		}

		bool OpenGame(string folder)
		{
			try {
				Game g = Game.Open(folder.Trim().Trim('"'));
				if (game != null) game.Dispose();
				game = g;
				folderError = "";
				st.gameFolder = folder.Trim().Trim('"');
				sel = Mathf.Clamp(st.lastSong, 0, Math.Max(0, game.Songs.Length - 1));
				diff = Mathf.Clamp(st.lastDifficulty, 0, 3);
				style = Mathf.Clamp(st.lastStyle, 0, 1);
				FixDifficulty(1);
				jacketFor = -1;
				state = game.Songs.Length > 0 ? State.Select : State.Folder;
				if (game.Songs.Length == 0) folderError = "No playable songs in " + game.Root;
				SaveSettings();
				return true;
			} catch (Exception e) {
				folderError = e.Message;
				state = State.Folder;
				return false;
			}
		}

		void FixDifficulty(int step)
		{
			if (game == null || game.Songs.Length == 0) return;
			Song s = game.Songs[sel];
			if (!s.Info.HasStyle(style)) style = s.Info.HasStyle(0) ? 0 : 1;
			for (int k = 0; k < 4 && !s.Info.HasChart(Slot); k++) diff = (diff + step + 4) % 4;
		}

		void OnDestroy()
		{
			if (play != null) play.Dispose();
			if (game != null) game.Dispose();
			if (input != null) { SaveSettings(); input.Dispose(); }
			if (field != null) field.Dispose();
		}

		// ---- menus ----------------------------------------------------------------------------

		void BuildPauseMenu()
		{
			pauseMenu = new MenuList { Title = "PAUSE", Hint = "Enter select    Esc resume" };
			pauseMenu.Items.Add(MenuRow.Act("Resume", () => { if (play != null) play.Resume(); }));
			pauseMenu.Items.Add(MenuRow.Act("Retry", Retry));
			pauseMenu.Items.Add(MenuRow.Act("Options", () => { optionsOpen = true; FillOptions(); }));
			pauseMenu.Items.Add(MenuRow.Act("Quit to song select", () => StopPlay(false)));
		}

		void BuildOptions()
		{
			options = new MenuList {
				Title = "OPTIONS", Tabs = new[] { "AUDIO", "DISPLAY", "CONTROLS", "GAMEPLAY" },
				Hint = "↑↓ choose    ←→ change    Enter select    Q / E tab    Esc back"
			};
			options.TabChanged = t => FillOptions();
			FillOptions();
		}

		static string Pct(float v) { return Mathf.RoundToInt(v * 100f) + "%"; }
		static float Step(float v, int d) { return Mathf.Clamp01(Mathf.Round((v + d * 0.05f) * 20f) / 20f); }

		void FillOptions()
		{
			MenuList m = options;
			m.Items.Clear();
			switch (m.Tab) {
			case 0:
				m.Items.Add(MenuRow.Choice("Master volume", () => Pct(st.masterVolume), d => { st.masterVolume = Step(st.masterVolume, d); ApplyVolume(); }));
				m.Items.Add(MenuRow.Choice("Music volume", () => Pct(st.musicVolume), d => { st.musicVolume = Step(st.musicVolume, d); ApplyVolume(); }));
				m.Items.Add(MenuRow.Choice("Hit sound volume", () => Pct(st.hitVolume), d => { st.hitVolume = Step(st.hitVolume, d); ApplyVolume(); }));
				m.Items.Add(MenuRow.Choice("Audio offset", () => st.audioOffsetMs + " ms  (+ = the music is heard later)",
					d => st.audioOffsetMs = Mathf.Clamp(st.audioOffsetMs + d, -500, 500)));
				m.Items.Add(MenuRow.Choice("Judge offset", () => st.judgeOffsetMs + " ms  (+ = presses judged later)",
					d => st.judgeOffsetMs = Mathf.Clamp(st.judgeOffsetMs + d, -500, 500)));
				break;
			case 1:
				m.Items.Add(MenuRow.Choice("Screen mode", () => ViewFraming.Name(st.aspect), d => st.aspect = (AspectMode)(((int)st.aspect + d + 3) % 3)));
				m.Items.Add(MenuRow.Toggle("Fullscreen", () => st.fullscreen, v => { st.fullscreen = v; ApplyFullscreen(); }));
				m.Items.Add(MenuRow.Toggle("VSync", () => st.vsync, v => { st.vsync = v; ApplyFrameRate(); }));
				m.Items.Add(MenuRow.Choice("Frame cap", () => st.fpsCap > 0 ? st.fpsCap + " fps" : "none (uncapped)", d => {
					int i = Math.Max(0, Array.IndexOf(FpsCaps, st.fpsCap));
					st.fpsCap = FpsCaps[(i + d + FpsCaps.Length) % FpsCaps.Length];
					ApplyFrameRate();
				}));
				m.Items.Add(MenuRow.Toggle("Show the 3D stage", () => st.showStage, v => st.showStage = v));
				m.Items.Add(MenuRow.Toggle("Show FAST / SLOW", () => st.showFastSlow, v => st.showFastSlow = v));
				m.Items.Add(MenuRow.Toggle("Show timing info (F3)", () => st.showTimingInfo, v => st.showTimingInfo = v));
				break;
			case 2:
				foreach (PlayInput.Binding b in input.Bindings) {
					PlayInput.Binding bind = b;
					m.Items.Add(new MenuRow {
						Label = bind.Label, Value = () => { string s = input.Describe(bind); return string.IsNullOrEmpty(s) ? "-" : s; },
						Activate = () => {
							options.Overlay = "Press a " + (bind.Gamepad ? "gamepad button" : "key") + " for\n" + bind.Label + "\n\n(Esc cancels)";
							input.Rebind(bind, ok => { options.Overlay = null; SaveSettings(); });
						}
					});
				}
				m.Items.Add(MenuRow.Act("Reset controls to the defaults", () => { input.ResetOverrides(); SaveSettings(); }));
				break;
			default:
				m.Items.Add(MenuRow.Toggle("Autoplay", () => st.autoplay, v => st.autoplay = v));
				m.Items.Add(new MenuRow { Label = "Game folder", Value = () => st.gameFolder, Activate = () => {
					optionsOpen = false;
					if (play != null) StopPlay(false);
					folderText = st.gameFolder;
					state = State.Folder;
				} });
				break;
			}
		}

		void CloseOptions()
		{
			optionsOpen = false;
			input.CancelRebind();
			options.Overlay = null;
			SaveSettings();
		}

		// ---- the loop ------------------------------------------------------------------------

		void Update()
		{
			fpsFrames++;
			double now = Time.realtimeSinceStartupAsDouble;
			if (now - fpsStart >= 0.5) {
				fps = (float)(fpsFrames / (now - fpsStart));
				fpsFrames = 0;
				fpsStart = now;
			}

			Keyboard kb = Keyboard.current;
			Gamepad pad = Gamepad.current;
			if (kb != null && kb.f1Key.wasPressedThisFrame) CycleAspect();
			if (kb != null && kb.f3Key.wasPressedThisFrame) { st.showTimingInfo = !st.showTimingInfo; SaveSettings(); }

			if (optionsOpen) {
				if (!input.Rebinding && options.Input(kb, pad) == MenuResult.Back) CloseOptions();
				if (play != null) play.Update();                         // paused: the clock holds
			} else switch (state) {
			case State.Select:
				SelectKeys(kb, pad);
				break;
			case State.Play:
				if (play.Paused) {
					if (pauseMenu.Input(kb, pad) == MenuResult.Back) play.Resume();
				} else if ((kb != null && kb.escapeKey.wasPressedThisFrame) || (pad != null && pad.startButton.wasPressedThisFrame)) {
					play.Pause();
					pauseMenu.Sel = 0;
				}
				if (play != null) {
					play.Update();
					if (play.Finished) StopPlay(true);
				}
				break;
			case State.Results:
				if ((kb != null && (kb.enterKey.wasPressedThisFrame || kb.escapeKey.wasPressedThisFrame || kb.spaceKey.wasPressedThisFrame)) ||
				    (pad != null && (pad.buttonSouth.wasPressedThisFrame || pad.buttonEast.wasPressedThisFrame)))
					state = State.Select;
				break;
			}
			if (autotest) AutotestStep();
		}

		void LateUpdate()
		{
			if (state == State.Play && play != null) {
				CoreCamera cc = play.Chart.CameraAt(play.NowMs);
				Matrix4x4 view = ViewFraming.View(cc);
				float th = SetupCamera(playCam, cc, view, st.aspect, Screen.width, Screen.height);
				StageEnv env = default(StageEnv);
				if (stage != null) {
					env = stage.Env(play.NowMs);
					if (stageR != null) stageR.Draw(play.NowMs, env);
				}
				field.Build(play, play.NowMs, cc, view, th, viewportPx.height, stage != null, env);
			}
		}

		/// <summary>The camera for `mode` in a w x h target; returns the vertical half-extent tangent.</summary>
		float SetupCamera(UnityEngine.Camera cam, CoreCamera cc, Matrix4x4 view, AspectMode mode, float w, float h)
		{
			Rect vp;
			float tw, th;
			ViewFraming.Frame(mode, w, h, cc.FovyDeg, out vp, out tw, out th);
			Matrix4x4 proj = ViewFraming.Projection(cc, tw, th);
			cam.rect = new Rect(vp.x / w, vp.y / h, vp.width / w, vp.height / h);
			cam.worldToCameraMatrix = view;
			cam.projectionMatrix = proj;
			viewProj = proj * view;
			viewportPx = vp;
			return th;
		}

		void CycleAspect()
		{
			st.aspect = (AspectMode)(((int)st.aspect + 1) % 3);
			SaveSettings();
		}

		void SelectKeys(Keyboard kb, Gamepad pad)
		{
			if (game == null || game.Songs.Length == 0) return;
			int n = game.Songs.Length, move = 0, dmove = 0;
			bool go = false;
			if (kb != null) {
				if (kb.upArrowKey.wasPressedThisFrame) move = -1;
				if (kb.downArrowKey.wasPressedThisFrame) move = 1;
				if (kb.pageUpKey.wasPressedThisFrame) move = -10;
				if (kb.pageDownKey.wasPressedThisFrame) move = 10;
				if (kb.homeKey.wasPressedThisFrame) move = -n;
				if (kb.endKey.wasPressedThisFrame) move = n;
				if (kb.leftArrowKey.wasPressedThisFrame) dmove = -1;
				if (kb.rightArrowKey.wasPressedThisFrame) dmove = 1;
				if (kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame) go = true;
				if (kb.tabKey.wasPressedThisFrame) { st.autoplay = !st.autoplay; SaveSettings(); }
				if (kb.f2Key.wasPressedThisFrame && game.Songs[sel].Info.HasStyle(1 - style)) { style = 1 - style; FixDifficulty(1); }
				if (kb.oKey.wasPressedThisFrame) { optionsOpen = true; FillOptions(); }
				if (kb.escapeKey.wasPressedThisFrame && !Application.isEditor) Application.Quit();
			}
			if (pad != null) {
				if (pad.dpad.up.wasPressedThisFrame) move = -1;
				if (pad.dpad.down.wasPressedThisFrame) move = 1;
				if (pad.dpad.left.wasPressedThisFrame || pad.leftShoulder.wasPressedThisFrame) dmove = -1;
				if (pad.dpad.right.wasPressedThisFrame || pad.rightShoulder.wasPressedThisFrame) dmove = 1;
				if (pad.buttonSouth.wasPressedThisFrame || pad.startButton.wasPressedThisFrame) go = true;
				if (pad.buttonNorth.wasPressedThisFrame) { st.autoplay = !st.autoplay; SaveSettings(); }
				if (pad.selectButton.wasPressedThisFrame) { optionsOpen = true; FillOptions(); }
			}
			if (move != 0) {
				sel = Mathf.Clamp(sel + move, 0, n - 1);
				FixDifficulty(1);
				ScrollToSelection();
			}
			if (dmove != 0) {
				int d = diff;
				do d = (d + dmove + 4) % 4; while (!game.Songs[sel].Info.HasChart(style * 4 + d) && d != diff);
				diff = d;
			}
			if (go) StartPlay(game.Songs[sel], Slot, st.autoplay);
		}

		// ---- play ---------------------------------------------------------------------------

		void StartPlay(Song s, int slot, bool auto)
		{
			playError = "";
			try {
				st.lastSong = s.Index;
				st.lastDifficulty = slot & 3;
				st.lastStyle = slot >> 2;
				SaveSettings();
				play = new PlaySession(game, s, slot, auto, music, input, st, gameObject);
				stageNote = "";
				if (st.showStage) {
					stage = Stage.Load(game, play.Chart);
					if (stage != null) stageR = new StageRenderer(playCam, stage);
					else stageNote = "no stage: " + Native.LastError;
				}
				lastSong = s;
				lastSlot = slot;
				lastAuto = auto;
				field.SetVisible(true);
				playCam.enabled = true;
				state = State.Play;
			} catch (Exception e) {
				playError = e.Message;
				if (play != null) { play.Dispose(); play = null; }
			}
		}

		void Retry()
		{
			if (play == null) return;
			Song s = lastSong;
			int slot = lastSlot;
			bool auto = lastAuto;
			StopPlay(false);
			StartPlay(s, slot, auto);
		}

		void StopPlay(bool showResults)
		{
			if (play == null) return;
			if (autotest) {
				Log(string.Format("stopped at {0:F2} s after {1} frames ({2:F0} fps mean)", play.NowSeconds, play.Frames,
					play.Frames / Math.Max(0.001, play.NowSeconds + PlaySession.LeadSeconds)));
				LogDrift();
			}
			if (showResults) {
				if (!play.Finished) play.Finish();
				lastResult = play.Result;
			}
			if (stageR != null) { stageR.Dispose(); stageR = null; }
			if (stage != null) { stage.Dispose(); stage = null; }
			play.Dispose();
			play = null;
			field.SetVisible(false);
			playCam.enabled = false;
			state = showResults ? State.Results : State.Select;
		}

		// ---- IMGUI -------------------------------------------------------------------------

		GUIStyle sTitle, sText, sSmall, sRow, sRowSel, sBig, sHuge, sButton, sCenter;
		float uiScale = -1f;

		void Styles()
		{
			float s = Mathf.Max(0.5f, Screen.height / 1080f);
			if (Mathf.Approximately(s, uiScale) && sText != null) return;
			uiScale = s;
			sText = new GUIStyle(GUI.skin.label) { fontSize = (int)(26 * s), richText = true };
			sText.normal.textColor = new Color(0.9f, 0.93f, 1f);
			sSmall = new GUIStyle(sText) { fontSize = (int)(20 * s) };
			sSmall.normal.textColor = new Color(0.65f, 0.7f, 0.8f);
			sTitle = new GUIStyle(sText) { fontSize = (int)(40 * s), fontStyle = FontStyle.Bold };
			sBig = new GUIStyle(sText) { fontSize = (int)(54 * s), fontStyle = FontStyle.Bold };
			sHuge = new GUIStyle(sText) { fontSize = (int)(110 * s), fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
			sCenter = new GUIStyle(sText) { alignment = TextAnchor.MiddleCenter };
			sRow = new GUIStyle(sText) { alignment = TextAnchor.MiddleLeft, clipping = TextClipping.Clip, padding = new RectOffset((int)(16 * s), 0, 0, 0) };
			sRowSel = new GUIStyle(sRow);
			sRowSel.normal.textColor = Color.white;
			sButton = new GUIStyle(GUI.skin.button) { fontSize = (int)(24 * s) };
		}

		static void Box(Rect r, Color c) { Hud.Box(r, c); }

		void OnGUI()
		{
			Styles();
			float s = uiScale;
			switch (state) {
			case State.Folder: FolderGUI(s); break;
			case State.Select: SelectGUI(s); break;
			case State.Play: PlayGUI(s); break;
			case State.Results: ResultsGUI(s); break;
			}
			float mw = Mathf.Min(Screen.width - 80 * s, 1100 * s), mh = Mathf.Min(Screen.height - 80 * s, 900 * s);
			Rect area = new Rect((Screen.width - mw) * 0.5f, (Screen.height - mh) * 0.5f, mw, mh);
			if (optionsOpen) options.Draw(area, s);
			else if (state == State.Play && play != null && play.Paused) {
				Box(new Rect(0, 0, Screen.width, Screen.height), new Color(0f, 0f, 0f, 0.55f));
				float pw = Mathf.Min(Screen.width - 80 * s, 640 * s), ph = 480 * s;
				pauseMenu.Draw(new Rect((Screen.width - pw) * 0.5f, (Screen.height - ph) * 0.5f, pw, ph), s);
			}
		}

		void FolderGUI(float s)
		{
			Box(new Rect(0, 0, Screen.width, Screen.height), new Color(0.03f, 0.035f, 0.07f));
			float x = 80 * s, y = 80 * s, w = Screen.width - 160 * s;
			GUI.Label(new Rect(x, y, w, 60 * s), "UGCC-PC", sTitle);
			y += 80 * s;
			GUI.Label(new Rect(x, y, w, 120 * s),
				"Choose the game data to play: the folder of a GROOVE COASTER arcade install (GC1EX, or its <b>data</b> folder), " +
				"or a Wai Wai Party dump (a romfs, or the folder holding the base game, its update and DLC).  The files are read as they are; nothing is copied.", sText);
			y += 130 * s;
			folderText = GUI.TextField(new Rect(x, y, w - 220 * s, 50 * s), folderText, sButton);
			bool enter = UnityEngine.Event.current.type == EventType.KeyDown &&
			             (UnityEngine.Event.current.keyCode == KeyCode.Return || UnityEngine.Event.current.keyCode == KeyCode.KeypadEnter);
			if (GUI.Button(new Rect(x + w - 200 * s, y, 200 * s, 50 * s), "Open", sButton) || enter) OpenGame(folderText);
			y += 70 * s;
			if (!string.IsNullOrEmpty(folderError)) GUI.Label(new Rect(x, y, w, 200 * s), "<color=#ff8080>" + folderError + "</color>", sText);
			if (game != null && GUI.Button(new Rect(x, Screen.height - 110 * s, 260 * s, 50 * s), "Back to the songs", sButton)) state = State.Select;
		}

		void ScrollToSelection()
		{
			float rowH = 64 * uiScale, viewH = Screen.height - 230 * uiScale;
			float top = sel * rowH;
			if (top < listScroll.y) listScroll.y = top;
			if (top + rowH > listScroll.y + viewH) listScroll.y = top + rowH - viewH;
		}

		void SelectGUI(float s)
		{
			Box(new Rect(0, 0, Screen.width, Screen.height), new Color(0.03f, 0.035f, 0.07f));
			string[] dn = game.Info.Kind == GameKind.WaiWaiParty ? DiffNamesWwp : DiffNames;
			float W = Screen.width, H = Screen.height;

			// header
			GUI.Label(new Rect(40 * s, 20 * s, 600 * s, 60 * s), "UGCC-PC", sTitle);
			GUI.Label(new Rect(300 * s, 34 * s, W - 820 * s, 40 * s), game.KindName + "  ·  " + game.Songs.Length + " songs  ·  " + game.Root +
				(game.Layers.Length > 1 ? "  (" + game.Layers.Length + " data folders)" : ""), sSmall);
			if (GUI.Button(new Rect(W - 500 * s, 24 * s, 220 * s, 48 * s), "Options (O)", sButton)) { optionsOpen = true; FillOptions(); }
			if (GUI.Button(new Rect(W - 260 * s, 24 * s, 220 * s, 48 * s), "Game folder…", sButton)) { folderText = st.gameFolder; state = State.Folder; }

			// the song list
			float listX = 40 * s, listY = 100 * s, listW = W * 0.52f, listH = H - 230 * s, rowH = 64 * s;
			Box(new Rect(listX, listY, listW, listH), new Color(1, 1, 1, 0.03f));
			listScroll = GUI.BeginScrollView(new Rect(listX, listY, listW, listH), listScroll,
				new Rect(0, 0, listW - 24 * s, rowH * game.Songs.Length));
			int firstRow = Mathf.Max(0, (int)(listScroll.y / rowH) - 1), lastRow = Mathf.Min(game.Songs.Length, firstRow + (int)(listH / rowH) + 3);
			for (int i = firstRow; i < lastRow; i++) {
				Song so = game.Songs[i];
				Rect r = new Rect(0, i * rowH, listW - 24 * s, rowH - 4 * s);
				if (i == sel) Box(r, new Color(0.25f, 0.55f, 1f, 0.35f));
				if (GUI.Button(r, GUIContent.none, GUIStyle.none)) {
					if (i == sel) StartPlay(so, Slot, st.autoplay);
					else { sel = i; FixDifficulty(1); }
				}
				GUI.Label(new Rect(r.x, r.y, r.width - 260 * s, r.height), so.Title + "  <size=" + (int)(18 * s) + "><color=#8890a8>" + so.Artist + "</color></size>", i == sel ? sRowSel : sRow);
				for (int d = 0; d < 4; d++) {
					int lv = so.Info.Level(style * 4 + d);
					if (!so.Info.HasChart(style * 4 + d)) continue;
					Rect lr = new Rect(r.xMax - (4 - d) * 60 * s, r.y + 10 * s, 52 * s, r.height - 20 * s);
					Box(lr, DiffColor(d, i == sel && d == diff ? 0.95f : 0.35f));
					GUI.Label(lr, lv.ToString(), sCenter);
				}
			}
			GUI.EndScrollView();

			// the selected song: jacket, and beside it the title
			Song cur = game.Songs[sel];
			float px = listX + listW + 40 * s, pw = W - px - 40 * s, py = listY;
			LoadJacket(cur);
			float js = Mathf.Min(pw * 0.45f, 300 * s);
			if (jacket != null) GUI.DrawTextureWithTexCoords(new Rect(px, py, js, js), jacket, JacketRect());
			else Box(new Rect(px, py, js, js), new Color(1, 1, 1, 0.08f));
			float tx = px + js + 24 * s, tw = pw - js - 24 * s;
			GUIStyle wrapTitle = new GUIStyle(sTitle) { wordWrap = true, fontSize = (int)(34 * s) };
			GUIStyle wrapText = new GUIStyle(sText) { wordWrap = true };
			GUI.Label(new Rect(tx, py, tw, 130 * s), cur.Title, wrapTitle);
			GUI.Label(new Rect(tx, py + 136 * s, tw, 80 * s), cur.Artist, wrapText);
			GUI.Label(new Rect(tx, py + 224 * s, tw, 32 * s), "BPM " + cur.Bpm + "   ·   " + cur.Duration, sSmall);
			py += js + 20 * s;
			if (cur.Info.HasStyle(1)) {
				// Wai Wai Party's two chart sets
				for (int k = 0; k < 2; k++) {
					Rect sr = new Rect(px + k * (pw * 0.5f + 5 * s), py, pw * 0.5f - 5 * s, 44 * s);
					bool has = cur.Info.HasStyle(k);
					Box(sr, new Color(1f, 1f, 1f, !has ? 0.04f : k == style ? 0.3f : 0.1f));
					if (has && GUI.Button(sr, GUIContent.none, GUIStyle.none)) { style = k; FixDifficulty(1); }
					GUI.Label(sr, (k == 0 ? "STANDARD" : "ACTIVE") + (k == style ? "  (F2)" : ""), sCenter);
				}
				py += 52 * s;
			}
			float bw = (pw - 30 * s) / 4f;
			for (int d = 0; d < 4; d++) {
				Rect br = new Rect(px + d * (bw + 10 * s), py, bw, 64 * s);
				bool has = cur.Info.HasChart(style * 4 + d);
				Box(br, DiffColor(d, !has ? 0.08f : d == diff ? 0.95f : 0.3f));
				if (has && GUI.Button(br, GUIContent.none, GUIStyle.none)) diff = d;
				GUI.Label(br, dn[d] + "\n" + (has ? cur.Info.Level(style * 4 + d).ToString() : "–"), sCenter);
			}
			py += 76 * s;
			st.autoplay = GUI.Toggle(new Rect(px, py, pw * 0.5f - 10 * s, 56 * s), st.autoplay, "  Autoplay (Tab)", sButton);
			if (GUI.Button(new Rect(px + pw * 0.5f, py, pw * 0.5f, 56 * s), "PLAY  (Enter)", sButton)) StartPlay(cur, Slot, st.autoplay);
			py += 64 * s;
			if (!string.IsNullOrEmpty(playError)) GUI.Label(new Rect(px, py, pw, 60 * s), "<color=#ff8080>" + playError + "</color>", sSmall);
			GUI.Label(new Rect(px, H - 200 * s, pw, 40 * s), "Screen  <b>" + ViewFraming.Name(st.aspect) + "</b>  (F1)", sText);

			// footer
			GUI.Label(new Rect(40 * s, H - 100 * s, W - 80 * s, 36 * s),
				"↑↓ song   ←→ difficulty   F2 style   Enter play   Tab autoplay   O options   F1 screen mode   Esc quit      " +
				"Play: F / Space + W A S D (left),  J / Enter + arrows (right),  or a gamepad   ·   Esc pauses", sSmall);
			GUI.Label(new Rect(40 * s, H - 60 * s, W - 80 * s, 36 * s), string.Format("{0:F0} fps", fps), sSmall);
		}

		/// <summary>"HARD", "MASTER (Active)" ...</summary>
		string ChartName(int slot)
		{
			bool wwp = game != null && game.Info.Kind == GameKind.WaiWaiParty;
			return (wwp ? DiffNamesWwp : DiffNames)[slot & 3] + (wwp && (slot >> 2) != 0 ? " (ACTIVE)" : "");
		}

		/// <summary>The jacket square inside the game's menu atlas (UV, bottom-up): the arcade's
		/// 512 x 256 DDS has it at (0, 0) 160 x 160, Wai Wai Party's 512 x 512 BNTX at (2, 0) 336 x 336.</summary>
		Rect JacketRect()
		{
			float x = 0f, size = 160f;
			if (game != null && game.Info.Kind == GameKind.WaiWaiParty) { x = 2f; size = 336f; }
			size = Mathf.Min(size, Mathf.Min(jacket.width - x, jacket.height));
			return new Rect(x / jacket.width, (jacket.height - size) / jacket.height, size / jacket.width, size / jacket.height);
		}

		static Color DiffColor(int d, float a)
		{
			Color c = d == 0 ? new Color(0.3f, 0.75f, 1f) : d == 1 ? new Color(0.35f, 0.9f, 0.4f) : d == 2 ? new Color(1f, 0.7f, 0.2f) : new Color(1f, 0.3f, 0.45f);
			c.a = a;
			return c;
		}

		void LoadJacket(Song s)
		{
			if (jacketFor == s.Index) return;
			jacketFor = s.Index;
			if (jacket != null) { Destroy(jacket); jacket = null; }
			if (string.IsNullOrEmpty(s.JacketPath)) return;
			int w, h;
			byte[] px = ImageDecoder.Load(s.JacketPath, true, out w, out h);
			if (px == null) return;
			jacket = new Texture2D(w, h, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
			jacket.LoadRawTextureData(px);
			jacket.Apply(false, true);
		}

		void PlayGUI(float s)
		{
			if (play == null) return;
			Rect vp = new Rect(viewportPx.x, Screen.height - viewportPx.yMax, viewportPx.width, viewportPx.height);   // GUI space
			Vector2 rider = new Vector2(float.NaN, float.NaN);
			Vector3 av = play.RailAt(play.NowMs);
			Vector4 c = viewProj * new Vector4(av.x, av.y, av.z, 1f);
			if (c.w > 0.01f)
				rider = new Vector2(viewportPx.x + (c.x / c.w * 0.5f + 0.5f) * viewportPx.width,
				                    Screen.height - (viewportPx.y + (c.y / c.w * 0.5f + 0.5f) * viewportPx.height));
			Hud.Play(play, vp, rider, lastSong.Title, ChartName(lastSlot) + (play.Autoplay ? "  AUTO" : ""), DiffColor(lastSlot & 3, 1f), st);

			if (st.showTimingInfo) {
				PlayState ps = play.State;
				string d = string.Format("{0:F0} fps   t {1:F3} s   judge {2} ms   clock-audio {3:+0.00;-0.00} ms (drift over the song {4:F2} ms)   latency {5:F1} ms   {6}   GREAT {7} COOL {8} GOOD {9} MISS {10}",
					fps, play.NowSeconds, ps.JudgeMs, double.IsNaN(play.DriftSecMs) ? 0 : play.DriftSecMs,
					play.DriftSeconds > 0 ? play.DriftHiMs - play.DriftLoMs : 0, play.Clock.LatencySeconds * 1000.0,
					ViewFraming.Name(st.aspect), ps.Great, ps.Cool, ps.Good, ps.Miss);
				GUI.Label(new Rect(10 * s, Screen.height - 36 * s, Screen.width, 32 * s), d, sSmall);
			}
		}

		void ResultsGUI(float s)
		{
			Box(new Rect(0, 0, Screen.width, Screen.height), new Color(0.03f, 0.035f, 0.07f));
			Result r = lastResult;
			string[] ranks = { "S", "A", "B", "C", "D", "E" };
			string rank = r.RankSS == 2 ? "SSS" : r.RankSS == 1 ? "SS" : ranks[Mathf.Clamp(r.RankIdx, 0, 5)];
			float cx = Screen.width * 0.5f, y = 90 * s;
			GUI.Label(new Rect(0, y, Screen.width, 50 * s), lastSong.Title + "  ·  " + ChartName(lastSlot), new GUIStyle(sTitle) { alignment = TextAnchor.MiddleCenter });
			y += 90 * s;
			GUI.Label(new Rect(0, y, Screen.width, 140 * s), ((int)r.Total).ToString("0000000"), sHuge);
			y += 150 * s;
			string flags = r.Perfect != 0 ? "PERFECT" : r.FullChain != 0 ? "FULL CHAIN" : r.NoMiss != 0 ? "NO MISS" : r.Cleared != 0 ? "CLEAR" : "FAILED";
			GUI.Label(new Rect(0, y, Screen.width, 80 * s), rank + "      " + flags, new GUIStyle(sBig) { alignment = TextAnchor.MiddleCenter });
			y += 110 * s;
			string lines = string.Format("GREAT {0}     COOL {1}     GOOD {2}     MISS {3}\nMAX CHAIN {4} / {5} ({6}%)     AD-LIB {7} / {8}     gauge {9:F0}%",
				r.Great, r.Cool, r.Good, r.Miss, r.MaxChain, r.TheoMaxChain, r.MaxChainPct, r.AdlibHit, r.AdlibTotal, r.Gauge);
			GUI.Label(new Rect(cx - 700 * s, y, 1400 * s, 110 * s), lines, sCenter);
			y += 150 * s;
			if (GUI.Button(new Rect(cx - 160 * s, y, 320 * s, 60 * s), "Back  (Enter)", sButton)) state = State.Select;
		}

		// ---- autotest ------------------------------------------------------------------------

		void AutotestBegin()
		{
			AudioListener.volume = 0f;
			if (string.IsNullOrEmpty(atShots)) atShots = Path.Combine(Application.persistentDataPath, "autotest");
			Directory.CreateDirectory(atShots);
			Log("UGCC-PC autotest " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  unity " + Application.unityVersion);
			Log(string.Format("audio: {0} Hz, buffer {1}, device latency {2:F1} ms", AudioSettings.outputSampleRate,
				AudioSettings.GetConfiguration().dspBufferSize, SongClock.DeviceLatency() * 1000.0));
			if (game == null) { Log("no game: " + folderError); AutotestEnd(); return; }
			Log(game.KindName + " at " + game.Root + ": " + game.Songs.Length + " songs");
			int idx = 0;
			for (int i = 0; i < game.Songs.Length; i++) if (game.Songs[i].Short == atSong) idx = i;
			sel = idx;
			int want = atDiff >= 0 ? atDiff : 3;
			diff = want & 3;
			style = (want >> 2) & 1;
			FixDifficulty(-1);
			st.vsync = false;
			st.fpsCap = 0;
			if (atAspect == "arcade" || atAspect == "9:16") st.aspect = AspectMode.Arcade;
			else if (atAspect == "free") st.aspect = AspectMode.Free;
			else if (atAspect == "square" || atAspect == "1:1") st.aspect = AspectMode.Square;
			ApplyFrameRate();
			atStep = 0;
		}

		void AutotestStep()
		{
			atFrame++;
			if (atStep == 0) {
				if (atFrame == 20) ScreenCapture.CaptureScreenshot(Path.Combine(atShots, "00_select.png"));
				if (atFrame == 40) {
					StartPlay(game.Songs[sel], Slot, true);
					if (play == null) { Log("play: " + playError); AutotestEnd(); return; }
					Log(string.Format("play {0} ({1}) {2}: {3} notes, end {4} ms; hit sounds: {5}", lastSong.Title, lastSong.Short, ChartName(lastSlot),
						play.Notes.Length, play.Chart.Info.EndMs, play.Hits.HasTrack ? "the hit track" : play.Hits.HasSet ? "sound set " + lastSong.Info.SeSet : "none"));
					Log(stage != null ? string.Format("stage: {0} objects, {1} of {2} model slots read", stage.Info.ObjectCount, stage.Info.ModelsLoaded, stage.Info.ModelCount) : "stage: " + stageNote);
					double len = atSeconds > 0 ? Math.Min(atSeconds, play.Chart.Info.EndMs / 1000.0) : play.Chart.Info.EndMs / 1000.0;
					atMarks.Clear();
					atMarks.Add(Math.Min(8.0, len * 0.3));
					atMarks.Add(len * 0.6);
					atStep = 1;
				}
				return;
			}
			if (atStep == 1 && play != null) {
				double real = Time.realtimeSinceStartupAsDouble;
				// a pause in the middle: one second, then on
				if (!atPaused && play.NowSeconds >= Math.Min(12.0, (atSeconds > 0 ? atSeconds : 1e9) * 0.5)) {
					atPaused = true;
					Log(string.Format("pause at {0:F3} s", play.NowSeconds));
					play.Pause();
					atPauseUntil = real + 1.0;
				}
				if (play.Paused && atPauseUntil > 0) {
					if (real >= atPauseUntil - 0.5 && real < atPauseUntil - 0.45) ScreenCapture.CaptureScreenshot(Path.Combine(atShots, "15_pause.png"));
					if (real >= atPauseUntil) { atPauseUntil = -1; play.Resume(); Log("resumed"); }
					return;
				}
				if (atMarks.Count > 0 && play.NowSeconds >= atMarks[0]) {
					int n = 2 - atMarks.Count + 1;
					ScreenCapture.CaptureScreenshot(Path.Combine(atShots, string.Format("{0:00}_window.png", n * 10)));
					AutotestShots(n);
					if (stageR != null) Log("  stage objects drawn: " + stageR.Drawn);
					Log(string.Format("t {0:F2} s: {1:F0} fps, clock-audio {2:+0.00;-0.00} ms (last second's minimum), dsp stale {3:F2} ms, score {4:F0}, chain {5}",
						play.NowSeconds, fps, play.DriftSecMs, play.Clock.StaleMs, play.State.Score, play.State.Chain));
					atMarks.RemoveAt(0);
				}
				bool timeUp = atSeconds > 0 && play.NowSeconds >= atSeconds;
				if (timeUp) StopPlay(true);
				return;
			}
			if (atStep == 1 && state == State.Results) {
				Log(string.Format("result: total {0:F1}  GREAT {1} COOL {2} GOOD {3} MISS {4}  max chain {5}/{6}{7}",
					lastResult.Total, lastResult.Great, lastResult.Cool, lastResult.Good, lastResult.Miss, lastResult.MaxChain,
					lastResult.TheoMaxChain, lastResult.Perfect != 0 ? "  PERFECT" : ""));
				atStep = 2;
				atFrame = 0;
				return;
			}
			if (atStep == 2) {
				if (atFrame == 10) ScreenCapture.CaptureScreenshot(Path.Combine(atShots, "90_results.png"));
				if (atFrame == 30) AutotestEnd();
			}
		}

		void LogDrift()
		{
			if (play == null) return;
			if (play.DriftSeconds == 0) { Log("clock vs audio: no full second measured"); return; }
			Log(string.Format("clock vs the audio source's position (each second's minimum, {0} s): first {1:+0.00;-0.00} ms, last {2:+0.00;-0.00} ms, range {3:+0.00;-0.00} .. {4:+0.00;-0.00} ms -> drift {5:F2} ms",
				play.DriftSeconds, play.DriftFirstMs, play.DriftSecMs, play.DriftLoMs, play.DriftHiMs, play.DriftHiMs - play.DriftLoMs));
		}

		/// <summary>The play field at several window shapes and all three modes, off screen.</summary>
		void AutotestShots(int n)
		{
			int[,] sizes = { { 1920, 1080 }, { 2560, 1080 }, { 1080, 1920 }, { 1280, 1024 } };
			CoreCamera cc = play.Chart.CameraAt(play.NowMs);
			Matrix4x4 view = ViewFraming.View(cc);
			for (int k = 0; k < sizes.GetLength(0); k++) {
				int w = sizes[k, 0], h = sizes[k, 1];
				for (int m = 0; m < 3; m++) {
					AspectMode mode = (AspectMode)m;
					RenderTexture rt = RenderTexture.GetTemporary(w, h, 24);
					bgCam.targetTexture = rt;
					playCam.targetTexture = rt;
					float th = SetupCamera(playCam, cc, view, mode, w, h);
					field.Build(play, play.NowMs, cc, view, th, viewportPx.height, stage != null, stage != null ? stage.Env(play.NowMs) : default(StageEnv));
					bgCam.Render();
					playCam.Render();
					RenderTexture.active = rt;
					Texture2D tex = new Texture2D(w, h, TextureFormat.RGB24, false);
					tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
					tex.Apply();
					RenderTexture.active = null;
					File.WriteAllBytes(Path.Combine(atShots, string.Format("{0:00}_{1}x{2}_{3}.png", n * 10, w, h, mode)), tex.EncodeToPNG());
					Destroy(tex);
					bgCam.targetTexture = null;
					playCam.targetTexture = null;
					RenderTexture.ReleaseTemporary(rt);
				}
			}
			float th0 = SetupCamera(playCam, cc, view, st.aspect, Screen.width, Screen.height);
			field.Build(play, play.NowMs, cc, view, th0, viewportPx.height, stage != null, stage != null ? stage.Env(play.NowMs) : default(StageEnv));
		}

		void Log(string line)
		{
			atLog.AppendLine(line);
			Debug.Log("[autotest] " + line);
		}

		void AutotestEnd()
		{
			if (play != null) StopPlay(false);
			File.WriteAllText(Path.Combine(atShots, "autotest.log"), atLog.ToString());
			autotest = false;
			Application.Quit();
		}
	}
}
