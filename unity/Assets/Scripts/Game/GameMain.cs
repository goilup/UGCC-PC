// GameMain.cs -- UGCC-PC's one scene, built from code at start-up, in the
// arcade's flow: the game folder, SELECT MUSIC (sorts, folders, search,
// favourites), SELECT MODE (the chart), "Let's GROOVE!", HOW TO PLAY, the
// play (with its pause menu), RESULT; and the options (controls, audio,
// display, gameplay).  The render loop runs uncapped (or at the player's cap
// / VSync) and every frame draws the song at the clock's exact time.
//
// Command line:
//   -game <folder>        the game data folder (else the saved one)
//   -autotest             walk the menus to one chart and play it on autoplay
//                         (muted) with a pause in it, write screenshots of the
//                         screens and of the three screen modes at several
//                         window shapes and a log, then quit.  With it:
//   -song <short> -diff <slot 0..7: style * 4 + difficulty> -seconds <s> -shots <folder>
//   -aspect <square|arcade|free>   the screen mode of the run
//   -shotat <s,s,...>     also a screenshot at each of these song times
//   -synth                UGCC's hit sounds (and write the chart's hit track as synth_track.wav)
//   -skin <name>          put this skin on for the run
//   -exportskin <name>    write the built-in look out as the skin <name>, log its folder, then quit
//   -effects <game|skin|none> [-fxskin <id>]   the hit effects (and the game's effect skin) for the run
//   -item <id> [-itemtoggles <mask>]   the play item (boot/item.dat id) and Wai Wai Party's on / off ones
//   -zoom <-10..10>       the camera zoom for the run
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.InputSystem.LowLevel;
using Ugcc.Core;
using CoreCamera = Ugcc.Core.Camera;

namespace Ugcc
{
	public sealed class GameMain : MonoBehaviour
	{
		enum State { Title, Folder, Select, Mode, Groove, HowTo, Play, Results, Calibrate, Editor }

		[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
		static void Boot()
		{
			if (FindAnyObjectByType<GameMain>() != null) return;
			GameObject go = new GameObject("UGCC");
			DontDestroyOnLoad(go);
			go.AddComponent<GameMain>();
		}

		static readonly string[] DiffNames = { "SIMPLE", "NORMAL", "HARD", "EXTRA" };
		static readonly string[] DiffNamesWwp = { "EASY", "NORMAL", "HARD", "MASTER" };
		static readonly int[] FpsCaps = { 0, 60, 120, 144, 165, 240, 360, 540 };
		const int PlayLayer = 0;
		const float GrooveSeconds = 1.4f;
		const float ResultRevealed = 2.8f;     // RESULT has shown everything by then

		Settings st;
		Records rec;
		State state = State.Folder;
		double stateSince;                     // realtime the state began
		Game game;
		string folderText = "", folderError = "";
		int sel, diff = 1, style;              // the chart: style * 4 + diff (style 1 = Active, Wai Wai Party)
		int Slot { get { return style * 4 + diff; } }
		string playError = "";

		// the menus' screens
		readonly SongSelect select = new SongSelect();
		readonly ModeSelect mode = new ModeSelect();
		readonly HowToPlay howTo = new HowToPlay();
		readonly ResultScreen result = new ResultScreen();
		Song pendingSong;
		int pendingSlot;
		bool quitOpen, nameEdit;
		string nameText = "";
		MenuList quitMenu;
		float lastFrameReal;
		Preview preview;
		Calibration calib;
		StageEditor editor;                    // the stage editor (docs/chart-editor.md)
		bool editorPlay;                       // the play is the editor's playtest: back to it after, no records
		double lastFrom;                       // the play's start in the song (s): a playtest from the cursor

		UnityEngine.Camera bgCam, playCam;
		AudioSource music;
		PlayInput input;
		PlayfieldRenderer field;
		PlaySession play;
		Stage stage;
		StageRenderer stageR;
		string stageNote = "";
		Result lastResult;
		Texture2D startCard;                   // the playing song's title card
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
		readonly HashSet<string> atShot = new HashSet<string>();
		readonly List<double> atShotAt = new List<double>();   // -shotat: song seconds to shoot
		bool atSynth;                                          // -synth: UGCC's hit sounds
		bool atRandom;                                         // -random: SELECT MUSIC's RANDOM instead of -song's pick
		InputSelfTest inputTest;                               // -inputtest: the controls checked on a virtual pad first
		string editorTest, editorTestMusic, editorTestArcade;  // -editortest <folder> -editormusic <wav> [-editorarcade <arcade folder>]: the stage editor's autotest
		bool realExport;                                       // -realexport: the stage editor's exports to Wai Wai Party and the arcade (not yet confirmed on hardware)
		bool atMash;                                           // -mash: no autoplay, a virtual pad tapping both sides through the play
		string atExportSounds;                                 // -exportsounds NAME: write the built-in sounds out as a pack, then quit
		Gamepad mashPad;
		double mashNext;
		int mashStep;
		string atSkin, atExportSkin;                           // -skin, -exportskin
		int atStep, atFrame;
		double atPauseUntil = -1;
		bool atPaused;
		int atPauseStep;
		readonly StringBuilder atLog = new StringBuilder();

		// ---- start-up ---------------------------------------------------------------------

		void Awake()
		{
			Application.runInBackground = true;
			Debug.Log("[ugcc] " + BuildInfo.Full + ", unity " + Application.unityVersion + ", " + SystemInfo.operatingSystem);   // Player.log's first line: which build
			st = Settings.Load();
			Skin.Use(st.skin);                              // the look: the skin's colours, pictures, fonts and sounds
			rec = Records.Load();
			string[] args = Environment.GetCommandLineArgs();
			for (int i = 0; i < args.Length; i++) {
				string a = args[i], next = i + 1 < args.Length ? args[i + 1] : "";
				if (a == "-game") st.gameFolder = next;
				else if (a == "-nodata") st.gameFolder = "";            // no game's data: UGCC's own songs only
				else if (a == "-autotest") { autotest = true; persist = false; }
				else if (a == "-editortest") { editorTest = next; persist = false; }
				else if (a == "-editormusic") editorTestMusic = next;
				else if (a == "-editorarcade") editorTestArcade = next;
				else if (a == "-realexport") realExport = true;
				else if (a == "-song") atSong = next;
				else if (a == "-diff") int.TryParse(next, out atDiff);
				else if (a == "-seconds") double.TryParse(next, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out atSeconds);
				else if (a == "-shots") atShots = next;
				else if (a == "-aspect") atAspect = next.ToLowerInvariant();
				else if (a == "-synth") atSynth = true;
				else if (a == "-random") atRandom = true;
				else if (a == "-inputtest") inputTest = new InputSelfTest();
				else if (a == "-padicons") Prompts.ForcePad = true;
				else if (a == "-hitsounds") int.TryParse(next, out st.hitSounds);
				else if (a == "-seset") int.TryParse(next, out st.seSet);
				else if (a == "-mash") atMash = true;
				else if (a == "-soundpack") { st.hitSounds = 3; st.soundPack = next; }
				else if (a == "-exportsounds") atExportSounds = next;
				else if (a == "-skin") atSkin = next;
				else if (a == "-exportskin") atExportSkin = next;
				else if (a == "-effects") st.hitEffects = next == "skin" ? 1 : next == "none" ? 2 : 0;
				else if (a == "-fxskin") int.TryParse(next, out st.fxSkin);
				else if (a == "-zoom") int.TryParse(next, out st.cameraZoom);
				else if (a == "-item") int.TryParse(next, out st.item);
				else if (a == "-itemtoggles") int.TryParse(next, out st.itemToggles);
				else if (a == "-shotat") {
					foreach (string part in next.Split(',')) {
						double sec;
						if (double.TryParse(part, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out sec)) atShotAt.Add(sec);
					}
				}
			}
			rec.Persist = persist;
			if (atExportSounds != null) {
				Debug.Log("[sounds] wrote the built-in sounds as a pack to " + SoundPack.Export(atExportSounds));
				enabled = false;
				Application.Quit();
				return;
			}
			if (atExportSkin != null) {
				Debug.Log("[skin] exported the built-in look to " + Skin.Export(atExportSkin));
				enabled = false;                                   // nothing else is set up: no frame runs
				Application.Quit();
				return;
			}
			if (atSkin != null) {
				Skin.Use(atSkin);
				Debug.Log("[skin] using " + Skin.Current.Name + (Skin.Current.Folder != null ? " from " + Skin.Current.Folder : ""));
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
			input = new PlayInput(Controls.Load(st.controls));
			// gamepads are polled, not evented: at the Input System's default 60 Hz a press is stamped up to 16 ms
			// late (8 on average), which reads as SLOW; 1000 Hz stamps it within a millisecond
			InputSystem.pollingFrequency = 1000f;
			field = new PlayfieldRenderer(PlayLayer);
			field.SetVisible(false);
			BuildPauseMenu();
			BuildOptions();
			BuildScreens();
			preview = new Preview(gameObject);
			editor = new StageEditor(gameObject, st, input, () => game);
			editor.RealExport = realExport;
			editor.Close = () => { if (editor.SongsChanged) { editor.SongsChanged = false; ReloadSongs(); } SetState(State.Title); };
			editor.Playtest = (song, slot, auto, from) => { editorPlay = true; StartPlay(song, slot, auto, from); if (play == null) { editorPlay = false; SetState(State.Editor); } };
			if (Keyboard.current != null) Keyboard.current.onTextInput += OnNameText;

			string bad = Native.Check();
			if (bad != null) {
				folderError = "The game core does not match this build: " + bad;
				state = State.Folder;
			} else if (!string.IsNullOrEmpty(st.gameFolder)) {
				OpenGame(st.gameFolder);
			} else {
				OpenNoData();                                  // no game folder chosen: UGCC's own songs
			}
			if (string.IsNullOrEmpty(folderText)) folderText = st.gameFolder ?? "";
			st.fullscreen = Screen.fullScreen;
			ApplyFrameRate();
			ApplyVolume();
			fpsStart = Time.realtimeSinceStartupAsDouble;

			if (!autotest) SetState(State.Title);
			if (autotest || editorTest != null) Ui.CheckOverflow = true;         // the autotests note the text that does not fit
			if (autotest) AutotestBegin();
			if (editorTest != null) {
				atShots = editorTest;
				Directory.CreateDirectory(atShots);
				AudioListener.volume = 0f;
				Log(BuildInfo.Full + " stage editor test " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + (game == null ? ", no game" : game.HasData ? ", " + game.KindName + " at " + game.Root : ", no game data"));
				editor.TestArcade = editorTestArcade;
				TestAspect();                                  // (its playtests: framed as the game's autotest is, for shots side by side)
				editor.TestBegin(editorTest, editorTestMusic, Log, Shot, AutotestEnd);
				SetState(State.Editor);
			}
		}

		/// <summary>(An autotest) -aspect: the play's framing for this run (the settings are not saved).</summary>
		void TestAspect()
		{
			if (atAspect == "arcade" || atAspect == "9:16") st.aspect = AspectMode.Arcade;
			else if (atAspect == "free") st.aspect = AspectMode.Free;
			else if (atAspect == "square" || atAspect == "1:1") st.aspect = AspectMode.Square;
		}

		/// <summary>Persist the settings -- not from an autotest run, which must leave the player's alone.</summary>
		void SaveSettings()
		{
			st.controls = Controls.Save(input.Bindings);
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

		/// <summary>Where custom songs are read from (the stage editor's, docs/stage-project.md): a Songs
		/// folder beside the game, and one in the player's data (where ugcc_build puts them).</summary>
		public static string[] SongRoots
		{
			get {
				return new[] {
					Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Songs")),
					Path.Combine(Application.persistentDataPath, "Songs")
				};
			}
		}

		/// <summary>The game's folder read again where the play is (the stage editor installed a custom song).</summary>
		void ReloadSongs()
		{
			if (game == null) return;
			try {
				Game g = game.HasData ? Game.Open(st.gameFolder, SongRoots) : Game.OpenNone(SongRoots);
				game.Dispose();
				game = g;
				sel = Mathf.Clamp(sel, 0, Math.Max(0, game.Songs.Length - 1));
				Jackets.Reset(game.Info.Kind);
			} catch (Exception e) {
				Debug.LogWarning("reading the songs again: " + e.Message);
			}
		}

		/// <summary>Player.log: the game folder read, and what of its song list was left out and why (a modded
		/// list's song whose files are not where the list says).</summary>
		static void LogGame(Game g)
		{
			Debug.Log(string.Format("game: {0}{1}: {2} songs, {3} list entries left out", g.KindName, g.HasData ? " at " + g.Root : "", g.Songs.Length, g.Info.Skipped));
			for (int i = 0; i < g.Notes.Length && i < 300; i++) Debug.Log("game: " + g.Notes[i]);
			if (g.Notes.Length > 300) Debug.Log("game: (and " + (g.Notes.Length - 300) + " more)");
		}

		bool OpenGame(string folder)
		{
			string f = folder.Trim().Trim('"');
			return UseGame(() => Game.Open(f, SongRoots), f);
		}

		/// <summary>No game's data: UGCC's own songs and the player's (SongRoots) only.</summary>
		bool OpenNoData()
		{
			return UseGame(() => Game.OpenNone(SongRoots), "");
		}

		bool UseGame(Func<Game> open, string folder)
		{
			try {
				Game g = open();
				if (game != null) game.Dispose();
				game = g;
				LogGame(g);
				folderError = "";
				st.gameFolder = folder;
				sel = Mathf.Clamp(st.lastSong, 0, Math.Max(0, game.Songs.Length - 1));
				diff = Mathf.Clamp(st.lastDifficulty, 0, 3);
				style = Mathf.Clamp(st.lastStyle, 0, 1);
				FixDifficulty(1);
				Jackets.Reset(game.Info.Kind);
				if (game.Songs.Length > 0) GoSelect();
				else if (!game.HasData) SetState(State.Title);            // nothing to play yet: the stage editor makes songs
				else { state = State.Folder; folderError = "No playable songs in " + game.Root; }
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

		void SetState(State s)
		{
			if (state == State.Select && s != State.Select) select.Close();
			state = s;
			stateSince = Time.realtimeSinceStartupAsDouble;
		}

		float StateTime { get { return (float)(Time.realtimeSinceStartupAsDouble - stateSince); } }

		/// <summary>After a result: the next tune (TUNE n + 1), back on SELECT MUSIC.</summary>
		void NextTune()
		{
			Ui.Tune++;
			GoSelect();
		}

		void GoSelect()
		{
			if (game == null || game.Songs.Length == 0) { SetState(State.Folder); return; }
			select.Style = style;
			select.Open(game, rec, st, sel);
			SetState(State.Select);
		}

		void BuildScreens()
		{
			select.Decide = (song, slot) => {
				sel = song.Index;
				mode.Open(game, rec, st, song, slot, style, diff, ChartName);
				SetState(State.Mode);
			};
			select.Options = () => { MenuSounds.Play(MenuSounds.Se.Open); optionsOpen = true; FillOptions(); };
			select.Back = () => { MenuSounds.Play(MenuSounds.Se.Cancel); SetState(State.Title); };
			mode.Back = GoSelect;
			mode.Options = select.Options;
			mode.Start = slot => {
				style = slot >> 2;
				diff = slot & 3;
				pendingSong = game.Songs[sel];
				pendingSlot = slot;
				MenuSounds.Play(MenuSounds.Se.Groove);
				SetState(State.Groove);
			};
			quitMenu = new MenuList { Title = "QUIT UGCC-PC?", Hint = "[Enter|South] Confirm   [Esc|East] Back" };
			quitMenu.Items.Add(MenuRow.Act("Quit", () => { SaveSettings(); if (!Application.isEditor) Application.Quit(); quitOpen = false; }));
			quitMenu.Items.Add(MenuRow.Act("Back", () => quitOpen = false));
		}

		/// <summary>After "Let's GROOVE!": HOW TO PLAY (if on), else the play.</summary>
		void AfterGroove()
		{
			if (st.howToPlay) {
				try {
					using (Chart c = game.LoadChart(pendingSong, pendingSlot)) howTo.Open(c.Notes(), input.Summary());
					SetState(State.HowTo);
					return;
				} catch (Exception e) {
					playError = e.Message;
				}
			}
			BeginPlay();
		}

		void BeginPlay()
		{
			StartPlay(pendingSong, pendingSlot, st.autoplay || (autotest && !atMash));
			if (play == null) GoSelect();
		}

		void OnNameText(char c)
		{
			if (!nameEdit || char.IsControl(c) || nameText.Length >= 16) return;
			nameText += c;
			options.Overlay = NameOverlay();
		}

		string NameOverlay() { return "Enter your name\n\n" + nameText + "_\n\nEnter: OK    Esc: Cancel"; }

		void NameKeys(Keyboard kb)
		{
			if (kb == null) return;
			if (kb.backspaceKey.wasPressedThisFrame && nameText.Length > 0) { nameText = nameText.Substring(0, nameText.Length - 1); options.Overlay = NameOverlay(); }
			if (kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame) {
				string n = nameText.Trim();
				if (n.Length > 0) { rec.playerName = n; rec.Save(); }
				nameEdit = false;
				options.Overlay = null;
			}
			if (kb.escapeKey.wasPressedThisFrame) { nameEdit = false; options.Overlay = null; }
		}

		void OnDestroy()
		{
			select.Close();
			if (Keyboard.current != null) Keyboard.current.onTextInput -= OnNameText;
			if (preview != null) preview.Dispose();
			if (calib != null) calib.Dispose();
			if (play != null) play.Dispose();
			if (game != null) game.Dispose();
			if (editor != null) editor.Dispose();
			if (input != null) { SaveSettings(); input.Dispose(); }
			if (field != null) field.Dispose();
		}

		// ---- menus ----------------------------------------------------------------------------

		void BuildPauseMenu()
		{
			pauseMenu = new MenuList { Title = "PAUSE", Hint = "[Enter|South] Confirm   [Esc|East] Resume" };
			pauseMenu.Items.Add(MenuRow.Act("Resume", () => { if (play != null) play.Resume(); }));
			pauseMenu.Items.Add(MenuRow.Act("Retry", Retry));
			pauseMenu.Items.Add(MenuRow.Act("Options", () => { MenuSounds.Play(MenuSounds.Se.Open); optionsOpen = true; FillOptions(); }));
			pauseMenu.Items.Add(MenuRow.Act(editorPlay ? "Back to the editor" : "Back to song select", () => StopPlay(false)));
		}

		void BuildOptions()
		{
			options = new MenuList {
				Title = "OPTIONS", Tabs = new[] { "AUDIO", "DISPLAY", "CONTROLS", "GAMEPLAY" },
				Hint = "[↑↓|DPadUD] Select   [←→|DPadLR] Change   [Enter|South] Confirm   [Q E|LB RB] Tabs   [Esc|East] Back"
			};
			options.TabChanged = t => FillOptions();
			controlsPage = new ControlsPage(() => input.Bindings, b => { input.Apply(b); SaveSettings(); });
			FillOptions();
		}

		ControlsPage controlsPage;

		/// <summary>Options -> Hit sounds, a step: the game's own, the skin's, each sound pack, none.</summary>
		void StepHitSounds(int d)
		{
			List<SoundPack> packs = SoundPack.All();
			int n = 3 + packs.Count, at;
			if (st.hitSounds == 3) { int i = packs.FindIndex(p => string.Equals(p.Name, st.soundPack, StringComparison.OrdinalIgnoreCase)); at = i >= 0 ? 2 + i : 1; }
			else at = st.hitSounds == 2 ? n - 1 : st.hitSounds;
			at = ((at + d) % n + n) % n;
			if (at == 0 || at == 1) st.hitSounds = at;
			else if (at == n - 1) st.hitSounds = 2;
			else { st.hitSounds = 3; st.soundPack = packs[at - 2].Name; }
		}

		/// <summary>The options' hit sounds: over the arcade's hit track, the game's own set, the skin's, a pack, none.</summary>
		string HitSoundsLabel()
		{
			if (st.hitSounds == 3) return SoundPack.Find(st.soundPack) != null ? "Pack: " + st.soundPack : "Skin (pack " + st.soundPack + " not found)";
			if (st.hitSounds == 1) return "Skin";
			if (st.hitSounds == 2) return game != null && game.Info.Kind != GameKind.WaiWaiParty ? "Off (hit track only)" : "Off";
			if (game != null && !game.HasData) return "Song default";          // a song's own hit track, else UGCC's
			List<ArcadeSets.Set> sets = ArcadeSets.Of(game);
			if (sets.Count > 0) return sets[Mathf.Clamp(st.seSet, 0, sets.Count - 1)].Name;
			return st.seSet >= 1 && st.seSet <= HitSounds.SetNames.Length ? HitSounds.SetNames[st.seSet - 1] : "Song default";
		}

		static string Ms(int v) { return v == 0 ? "0 ms" : (v > 0 ? "+" : "") + v + " ms" + (v > 0 ? "  (later)" : "  (earlier)"); }

		static string Pct(float v) { return Mathf.RoundToInt(v * 100f) + "%"; }
		static float Step(float v, int d) { return Mathf.Clamp01(Mathf.Round((v + d * 0.05f) * 20f) / 20f); }

		void FillOptions()
		{
			MenuList m = options;
			m.Items.Clear();
			m.Page = m.Tab == 2 ? controlsPage : null;               // CONTROLS: the pictures and the two hands' roles
			switch (m.Tab) {
			case 0:
				m.Items.Add(MenuRow.Choice("Master volume", () => Pct(st.masterVolume), d => { st.masterVolume = Step(st.masterVolume, d); ApplyVolume(); }));
				m.Items.Add(MenuRow.Choice("Music volume", () => Pct(st.musicVolume), d => { st.musicVolume = Step(st.musicVolume, d); ApplyVolume(); }));
				m.Items.Add(MenuRow.Choice("Hit sound volume", () => Pct(st.hitVolume), d => { st.hitVolume = Step(st.hitVolume, d); ApplyVolume(); }));
				m.Items.Add(MenuRow.Choice("Menu sound volume", () => Pct(st.menuVolume), d => { st.menuVolume = Step(st.menuVolume, d); MenuSounds.Volume = st.menuVolume; }));
				m.Items.Add(MenuRow.Choice("Hit sounds", HitSoundsLabel, StepHitSounds));
				m.Items.Add(MenuRow.Act("Make a sound pack from the built-in sounds", () => {
					string name = "My sounds";
					for (int k = 2; SoundPack.Find(name) != null; k++) name = "My sounds " + k;
					try {
						string dir = SoundPack.Export(name);
						options.Hint = "Saved to " + dir + ". Swap in your own sounds and icon.png, then pick it on the Sound Effect tab.";
					} catch (Exception e) {
						options.Hint = "Couldn't save the pack: " + e.Message;
					}
				}));
				m.Items.Add(MenuRow.Act("Open the sound packs folder", () => {
					string d = SoundPack.Roots[0];
					try { Directory.CreateDirectory(d); } catch (Exception) { d = SoundPack.Roots[1]; Directory.CreateDirectory(d); }
					SoundPack.Refresh();
					Application.OpenURL("file:///" + d.Replace('\\', '/'));
				}));
				m.Items.Add(MenuRow.Choice("Audio offset (music)", () => Ms(st.audioOffsetMs),
					d => st.audioOffsetMs = Mathf.Clamp(st.audioOffsetMs + d, -500, 500)));
				m.Items.Add(MenuRow.Choice("Judge offset (buttons)", () => Ms(st.judgeOffsetMs),
					d => st.judgeOffsetMs = Mathf.Clamp(st.judgeOffsetMs + d, -500, 500)));
				m.Items.Add(new MenuRow { Label = "Calibrate the judge offset", Disabled = play != null, Activate = StartCalibration });
				break;
			case 1:
				m.Items.Add(MenuRow.Choice("Screen mode", () => ViewFraming.Name(st.aspect), d => st.aspect = (AspectMode)(((int)st.aspect + d + 3) % 3)));
				m.Items.Add(MenuRow.Choice("Skin", () => Skin.Current.Name, d => {
					List<string> all = Skin.Available();
					int i = Math.Max(0, all.IndexOf(Skin.Current.Name));
					string next = all[(i + d + all.Count) % all.Count];
					st.skin = next == Skin.BuiltInName ? "" : next;
					Skin.Use(st.skin);
					SaveSettings();
				}));
				m.Items.Add(MenuRow.Act("Make a new skin from this one", () => {
					string name = "My skin";
					for (int k = 2; Skin.Available().Contains(name); k++) name = "My skin " + k;
					try {
						string dir = Skin.Export(name);
						options.Hint = "Saved to " + dir + ". Edit it, then pick it under Skin.";
					} catch (Exception e) {
						options.Hint = "Couldn't save the skin: " + e.Message;
					}
				}));
				m.Items.Add(MenuRow.Act("Open the skins folder", () => {
					string d = Skin.Roots[0];
					try { Directory.CreateDirectory(d); } catch (Exception) { d = Skin.Roots[1]; Directory.CreateDirectory(d); }
					Application.OpenURL("file:///" + d.Replace('\\', '/'));
				}));
				m.Items.Add(MenuRow.Toggle("Fullscreen", () => st.fullscreen, v => { st.fullscreen = v; ApplyFullscreen(); }));
				m.Items.Add(MenuRow.Toggle("VSync", () => st.vsync, v => { st.vsync = v; ApplyFrameRate(); }));
				m.Items.Add(MenuRow.Choice("Frame cap", () => st.fpsCap > 0 ? st.fpsCap + " fps" : "Off", d => {
					int i = Math.Max(0, Array.IndexOf(FpsCaps, st.fpsCap));
					st.fpsCap = FpsCaps[(i + d + FpsCaps.Length) % FpsCaps.Length];
					ApplyFrameRate();
				}));
				m.Items.Add(MenuRow.Toggle("3D stage", () => st.showStage, v => st.showStage = v));
				m.Items.Add(MenuRow.Choice("Hit effects", () => st.hitEffects == 0 ? (game != null && !game.HasData ? "Skin" : "Game") : st.hitEffects == 1 ? "Skin" : "Off",
					d => st.hitEffects = (st.hitEffects + d + 3) % 3));
				m.Items.Add(MenuRow.Choice("Effect skin", FxSkinLabel, d => {
					int n = game != null ? Math.Max(1, game.Info.FxSkinCount) : 1;
					st.fxSkin = ((st.fxSkin + d) % n + n) % n;
				}));
				m.Items.Add(MenuRow.Toggle("FAST / SLOW", () => st.showFastSlow, v => st.showFastSlow = v));
				m.Items.Add(MenuRow.Toggle("Timing info (F4)", () => st.showTimingInfo, v => st.showTimingInfo = v));
				m.Items.Add(MenuRow.Choice("Camera zoom", () => ZoomName(st.cameraZoom), d => st.cameraZoom = Mathf.Clamp(st.cameraZoom + d, -ZoomSteps, ZoomSteps)));
				m.Items.Add(new MenuRow { Label = "Zoom out key", Value = () => KeysName(st.zoomOutKeys), Activate = () => ListenZoomKey(-1) });
				m.Items.Add(new MenuRow { Label = "Zoom in key", Value = () => KeysName(st.zoomInKeys), Activate = () => ListenZoomKey(1) });
				break;
			case 2:
				break;
			default:
				m.Items.Add(MenuRow.Toggle("Autoplay", () => st.autoplay, v => st.autoplay = v));
				m.Items.Add(MenuRow.Toggle("HOW TO PLAY screen", () => st.howToPlay, v => st.howToPlay = v));
				// Wai Wai Party's two options that were items (MUSIC PLAYER, NO INFO); the rest are on SELECT MODE's ITEM tab
				m.Items.Add(MenuRow.Toggle("Auto song playback", () => st.autoSongPlayback, v => st.autoSongPlayback = v));
				m.Items.Add(MenuRow.Toggle("Game info (score, gauge, judgements)", () => st.showGameInfo, v => st.showGameInfo = v));
				m.Items.Add(new MenuRow { Label = "Player name", Value = () => rec.playerName, Activate = () => {
					nameEdit = true;
					nameText = rec.playerName == "PLAYER" ? "" : rec.playerName;
					options.Overlay = NameOverlay();
				} });
				m.Items.Add(new MenuRow { Label = "Game folder", Value = () => string.IsNullOrEmpty(st.gameFolder) ? "None (UGCC's songs only)" : st.gameFolder, Activate = () => {
					optionsOpen = false;
					if (play != null) StopPlay(false);
					folderText = st.gameFolder;
					SetState(State.Folder);
				} });
				break;
			}
		}

		void CloseOptions()
		{
			optionsOpen = false;
			options.Overlay = null;
			zoomListen = 0;
			SaveSettings();
		}

		// ---- the camera zoom -----------------------------------------------------------------
		//
		// The play's camera narrowed or widened by the player, -10 .. +10 steps of 6 %: at -10 the
		// view is 1.79 times as wide and tall, so a 16:9 window (Free) sees the arcade's whole 9:16
		// height.  Its keys (F2 / F3 by default) work during a play; the options set it and the keys.

		const int ZoomSteps = 10;
		int zoomListen;                      // -1 / +1: waiting for the zoom out / in key
		float zoomShownAt = -10f;

		static float ZoomScale(int z) { return Mathf.Pow(1.06f, -Mathf.Clamp(z, -ZoomSteps, ZoomSteps)); }

		static string ZoomName(int z) { return z == 0 ? "0 (the game's)" : (z > 0 ? "+" : "") + z; }

		static string[] KeyPaths(string keys)
		{
			return string.IsNullOrEmpty(keys) ? new string[0] : keys.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
		}

		static string KeysName(string keys)
		{
			string[] p = KeyPaths(keys);
			if (p.Length == 0) return "None";
			int fam = Controls.PadFamily(Gamepad.current);
			return string.Join("  ", Array.ConvertAll(p, x => Controls.Name(x.Trim(), fam)));
		}

		/// <summary>Whether one of `keys` ("<Keyboard>/f2,<Gamepad>/leftStickPress") went down this frame.</summary>
		static bool KeysPressed(string keys, Keyboard kb, Gamepad pad)
		{
			foreach (string raw in KeyPaths(keys)) {
				string p = raw.Trim();
				int slash = p.IndexOf('/');
				if (slash < 0) continue;
				string dev = p.Substring(0, slash), c = p.Substring(slash + 1);
				InputDevice d = dev == "<Keyboard>" ? (InputDevice)kb : dev == "<Gamepad>" ? (InputDevice)pad : null;
				if (d == null) continue;
				ButtonControl b = d.TryGetChildControl<ButtonControl>(c);
				if (b != null && b.wasPressedThisFrame) return true;
			}
			return false;
		}

		void ListenZoomKey(int which)
		{
			zoomListen = which;
			zoomListenSince = Time.unscaledTime;
			options.Overlay = "Press a key or button to zoom " + (which < 0 ? "out" : "in") + ".\n\nEsc: Cancel    Delete: No key";
		}

		float zoomListenSince;

		/// <summary>The options waiting for a zoom key: the next key or pad button pressed (not Esc / Menu).</summary>
		void ZoomKeyListen(Keyboard kb, Gamepad pad)
		{
			if (Time.unscaledTime - zoomListenSince < 0.2f) return;      // not the press that began it
			string got = null;
			bool none = false;
			if (kb != null) {
				if (kb.escapeKey.wasPressedThisFrame) { zoomListen = 0; options.Overlay = null; MenuSounds.Play(MenuSounds.Se.Cancel); return; }
				if (kb.deleteKey.wasPressedThisFrame) none = true;
				else
					foreach (KeyControl key in kb.allKeys)
						if (key != null && key.wasPressedThisFrame) { got = "<Keyboard>/" + key.name; break; }
			}
			if (got == null && !none && pad != null) {
				if (pad.startButton.wasPressedThisFrame) { zoomListen = 0; options.Overlay = null; MenuSounds.Play(MenuSounds.Se.Cancel); return; }
				foreach (InputControl c in pad.allControls) {
					ButtonControl b = c as ButtonControl;
					if (b == null || !b.wasPressedThisFrame || b.synthetic) continue;
					string rel = c.path.Length > pad.path.Length + 1 ? c.path.Substring(pad.path.Length + 1) : c.name;
					if (rel.StartsWith("leftStick/") || rel.StartsWith("rightStick/")) continue;
					got = "<Gamepad>/" + rel;
					break;
				}
			}
			if (got == null && !none) return;
			if (zoomListen < 0) st.zoomOutKeys = got ?? ""; else st.zoomInKeys = got ?? "";
			zoomListen = 0;
			options.Overlay = null;
			MenuSounds.Play(MenuSounds.Se.Decide);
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

			if (inputTest != null && autotest) {
				if (inputTest.Frame(input, Log)) inputTest = null;
				return;
			}
			Keyboard kb = Keyboard.current;
			Gamepad pad = Gamepad.current;
			Prompts.Track();                                              // the hints' icons follow the device in use
			if (kb != null && kb.f1Key.wasPressedThisFrame) CycleAspect();
			if (kb != null && kb.f4Key.wasPressedThisFrame) { st.showTimingInfo = !st.showTimingInfo; SaveSettings(); }
			MenuSounds.Use(game);
			MenuSounds.Volume = st.menuVolume;

			Jackets.Pump(4f);
			preview.Slot = Mathf.Clamp(st.lastDifficulty, 0, 3);
			preview.ShotGain = st.musicVolume > 0.01f ? Mathf.Clamp(st.hitVolume / st.musicVolume, 0f, 2f) : 1f;
			preview.Want(state == State.Select ? select.Selected : state == State.Mode ? mode.Song : null);   // it stops at Let's GROOVE
			preview.Update(autotest ? 0f : st.musicVolume * 0.85f);
			if (nameEdit) {
				NameKeys(kb);
			} else if (zoomListen != 0) {
				ZoomKeyListen(kb, pad);
			} else if (optionsOpen) {
				if (options.Input(kb, pad) == MenuResult.Back) CloseOptions();
				if (play != null) play.Update();                         // paused: the clock holds
			} else if (quitOpen) {
				if (quitMenu.Input(kb, pad) == MenuResult.Back) quitOpen = false;
			} else switch (state) {
			case State.Select:
				if (kb != null && kb.tabKey.wasPressedThisFrame) { st.autoplay = !st.autoplay; SaveSettings(); }
				if (pad != null && pad.buttonWest.wasPressedThisFrame) { st.autoplay = !st.autoplay; SaveSettings(); }
				if (kb != null && kb.f2Key.wasPressedThisFrame) { style = 1 - style; select.Style = style; }
				select.Status = st.autoplay ? "AUTOPLAY on [Tab|West]" : "";
				select.Input(kb, pad);
				break;
			case State.Mode:
				mode.Input(kb, pad);
				break;
			case State.Calibrate:
				if (calib != null) CalibrateKeys(kb, pad);
				break;
			case State.Editor:
				editor.Update();
				editor.TestFrame();
				break;
			case State.Groove:
				if (StateTime >= GrooveSeconds) AfterGroove();
				break;
			case State.HowTo:
				bool skip = (kb != null && (kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame || kb.spaceKey.wasPressedThisFrame ||
				                            kb.escapeKey.wasPressedThisFrame || kb.fKey.wasPressedThisFrame || kb.jKey.wasPressedThisFrame)) ||
				            (pad != null && (pad.buttonSouth.wasPressedThisFrame || pad.startButton.wasPressedThisFrame));
				if ((skip && StateTime > 0.3f) || StateTime >= HowToPlay.Seconds) BeginPlay();
				break;
			case State.Play:
				if (play.Paused) {
					if (pauseMenu.Input(kb, pad) == MenuResult.Back) play.Resume();
				} else if ((kb != null && kb.escapeKey.wasPressedThisFrame) || (pad != null && pad.startButton.wasPressedThisFrame)) {
					play.Pause();
					pauseMenu.Sel = 0;
					MenuSounds.Play(MenuSounds.Se.Open);
				} else {
					int z = (KeysPressed(st.zoomInKeys, kb, pad) ? 1 : 0) - (KeysPressed(st.zoomOutKeys, kb, pad) ? 1 : 0);
					if (z != 0) {
						st.cameraZoom = Mathf.Clamp(st.cameraZoom + z, -ZoomSteps, ZoomSteps);
						zoomShownAt = Time.unscaledTime;
						SaveSettings();
					}
				}
				if (play != null) {
					play.Update();
					if (editorPlay && editor.TestShotAt >= 0 && play.NowSeconds >= editor.TestShotAt) { Shot(editor.TestShotName); editor.TestShotAt = -1; editor.TestShotTaken(); }
					if (play.Finished) StopPlay(true);
				}
				break;
			case State.Results:
				bool next = (kb != null && (kb.enterKey.wasPressedThisFrame || kb.escapeKey.wasPressedThisFrame || kb.spaceKey.wasPressedThisFrame ||
				                            kb.fKey.wasPressedThisFrame || kb.jKey.wasPressedThisFrame)) ||
				            (pad != null && (pad.buttonSouth.wasPressedThisFrame || pad.buttonEast.wasPressedThisFrame));
				if (result.Gone) NextTune();
				else if (next && StateTime > 0.3f) {
					if (StateTime < ResultRevealed) stateSince = Time.realtimeSinceStartupAsDouble - ResultRevealed;   // the reveal at its end
					else if (result.Leaving) NextTune();
					else result.Leave();
				}
				break;
			case State.Folder:
				if (game != null && kb != null && kb.escapeKey.wasPressedThisFrame) GoSelect();
				break;
			case State.Title:
				if (StateTime > 0.4f) {
					bool start = titleClicked ||
					    (kb != null && (kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame || kb.spaceKey.wasPressedThisFrame ||
					                    kb.fKey.wasPressedThisFrame || kb.jKey.wasPressedThisFrame)) ||
					    (pad != null && (pad.startButton.wasPressedThisFrame || pad.buttonSouth.wasPressedThisFrame));
					if (kb != null && kb.eKey.wasPressedThisFrame) OpenEditor();
					else if (titleEditor) OpenEditor();
					else if (start) { MenuSounds.Play(MenuSounds.Se.Title); if (game != null && game.Songs.Length > 0) GoSelect(); else SetState(State.Folder); }
					else if ((kb != null && kb.escapeKey.wasPressedThisFrame) || (pad != null && pad.buttonEast.wasPressedThisFrame)) { MenuSounds.Play(MenuSounds.Se.Open); quitOpen = true; quitMenu.Sel = 1; }
				}
				titleClicked = false;
				titleEditor = false;
				break;
			}
			if (autotest) AutotestStep();
		}

		void LateUpdate()
		{
			if (state == State.Editor) editor.LateRender();
			if (state == State.Play && play != null) {
				CoreCamera cc = play.Chart.CameraAt(play.NowMs);
				Matrix4x4 view = ViewFraming.View(cc);
				float th = SetupCamera(playCam, cc, view, st.aspect, Screen.width, Screen.height);
				StageEnv env = default(StageEnv);
				if (stage != null) {
					env = stage.Env(play.NowMs);
					if (stageR != null) stageR.Draw(play.NowMs, env, FxView(env, view), view);
				}
				field.Build(play, play.NowMs, cc, view, th, viewportPx.width, viewportPx.height, stage != null, env);
			}
		}

		/// <summary>The screen effects' view of this frame: the viewport, the time and beat, kind 3's direction.</summary>
		ScreenFx.View FxView(StageEnv env, Matrix4x4 view)
		{
			ScreenFx.View v = new ScreenFx.View { W = viewportPx.width, H = viewportPx.height, TMs = play.NowMs, BeatMs = env.BeatMs, BeatPhase = env.BeatPhase,
			                                      FlipX = play.Mods.Mirror || play.Mods.Reverse ? -1f : 1f, FlipY = play.Mods.Reverse ? -1f : 1f };
			// kind 3: the rail's travel over the last half beat, in view space (x right, y up; no perspective)
			Vector3 a = view.MultiplyPoint3x4(play.RailAt(env.FxRailFromMs)), b = view.MultiplyPoint3x4(play.RailAt(env.FxRailToMs));
			Vector2 d = new Vector2(b.x - a.x, b.y - a.y);
			v.RailDir = d.sqrMagnitude > 1e-12f ? d.normalized : Vector2.zero;
			return v;
		}

		/// <summary>The camera for `mode` in a w x h target; returns the vertical half-extent tangent.</summary>
		float SetupCamera(UnityEngine.Camera cam, CoreCamera cc, Matrix4x4 view, AspectMode mode, float w, float h)
		{
			Rect vp;
			float tw, th;
			ViewFraming.Frame(mode, w, h, cc.FovyDeg, out vp, out tw, out th);
			// the player's zoom: the field of view narrowed (in) or widened (out), the same all through the song
			float zs = ZoomScale(st.cameraZoom);
			tw *= zs;
			th *= zs;
			Matrix4x4 proj = ViewFraming.Projection(cc, tw, th);
			// MIRROR: the picture mirrored left to right; REVERSE: turned upside down (clip x / xy negated, Wai Wai Party 0x842a8)
			if (play != null && (play.Mods.Mirror || play.Mods.Reverse))
				proj = Matrix4x4.Scale(new Vector3(-1f, play.Mods.Reverse ? -1f : 1f, 1f)) * proj;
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

		// ---- the timing calibration --------------------------------------------------------

		State calibFrom;

		void StartCalibration()
		{
			if (play != null) return;
			CloseOptions();
			calibFrom = state == State.Calibrate ? State.Select : state;
			if (calib != null) calib.Dispose();
			calib = new Calibration(gameObject, input, st);
			SetState(State.Calibrate);
		}

		void EndCalibration(bool apply)
		{
			if (calib == null) return;
			if (apply && !double.IsNaN(calib.MeanMs)) {
				st.judgeOffsetMs = Mathf.Clamp(-(int)Math.Round(calib.MeanMs), -500, 500);
				SaveSettings();
			}
			calib.Dispose();
			calib = null;
			if (calibFrom == State.Select || game == null) { if (game != null) GoSelect(); else SetState(State.Folder); }
			else SetState(calibFrom);
		}

		void CalibrateKeys(Keyboard kb, Gamepad pad)
		{
			calib.Update();
			bool esc = (kb != null && kb.escapeKey.wasPressedThisFrame) || (pad != null && pad.buttonEast.wasPressedThisFrame && calib.Done);
			bool ok = calib.Done && ((kb != null && (kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame)) ||
			                         (pad != null && pad.startButton.wasPressedThisFrame));
			bool again = calib.Done && kb != null && kb.rKey.wasPressedThisFrame;
			if (esc) EndCalibration(false);
			else if (ok) EndCalibration(calib.Taps >= 8);
			else if (again) { calib.Dispose(); calib = new Calibration(gameObject, input, st); }
		}

		void CalibrateGUI()
		{
			if (calib == null) return;
			float u = Ui.Unit, W = Screen.width, H = Screen.height;
			Ui.Page(Time.realtimeSinceStartup);
			Ui.Wash(StateTime);
			Ui.Header("CALIBRATION", "TIMING", u, StateTime);
			float frac;
			int b = calib.BeatAt(out frac);
			Vector2 c = new Vector2(W * 0.5f, H * 0.45f);
			float r = 110 * u;
			// the beat: a disc that flashes on the click and shrinks through the beat
			bool live = b >= 0 && b < calib.TotalBeats && !calib.Done;
			float k = live ? Mathf.Clamp01(1f - frac * 2.5f) : 0f;
			Ui.Disc(c, r * (0.55f + 0.45f * k), Theme.A(Theme.HeaderMiddle, 0.25f + 0.6f * k), 48);
			Ui.Ring(c, r, 4f * u, Theme.HeaderLines, 64);
			Ui.Text(new Rect(c.x - r, c.y - r, 2 * r, 2 * r), live ? ((b % 4) + 1).ToString() : "", 70 * u, Theme.HeaderText, TextAnchor.MiddleCenter, true, 2f * u, Theme.TitleRim);
			string line1, line2;
			if (!calib.Done) {
				line1 = b < 4 ? "Listen to the first four clicks..." : "Now tap a button on every click.";
				line2 = "[Esc|East] Cancel";
			} else {
				line1 = calib.Taps >= 8 ? "All done!" : "Not enough taps landed near the clicks.";
				line2 = calib.Taps >= 8 ? "[Enter|Menu] Use the new offset   [R|] Try again   [Esc|East] Keep the old one" : "[R|] Try again   [Esc|East] Back";
			}
			Prompts.Draw(new Rect(0, c.y + r + 30 * u, W, 40 * u), line1, 28 * u, Ui.Ink, TextAnchor.MiddleCenter, true);
			if (line2.Length > 0) Prompts.Draw(new Rect(0, c.y + r + 76 * u, W, 34 * u), line2, 22 * u, Theme.TextDim, TextAnchor.MiddleCenter);
			// the last tap and the running result
			if (!double.IsNaN(calib.LastDeltaMs) && calib.NowSeconds - calib.LastAt < 0.6) {
				double d = calib.LastDeltaMs;
				string s = Math.Abs(d) < 0.5 ? "0 ms" : (d > 0 ? "+" : "") + Math.Round(d) + " ms  " + (d > 0 ? "late" : "early");
				Ui.Text(new Rect(0, c.y - r - 70 * u, W, 50 * u), s, 34 * u, d > 0 ? Hud.CSlow : Hud.CFast, TextAnchor.MiddleCenter, true, 1.5f * u, Theme.TextShadow);
			}
			double mean = calib.MeanMs, spread = calib.SpreadMs;
			string res = calib.Taps == 0 ? "No taps yet." :
				string.Format("{0} taps   average {1:+0;-0;0} ms   spread {2} ms   New judge offset: {3:+0;-0;0} ms  (now {4:+0;-0;0})", calib.Taps, mean,
				              double.IsNaN(spread) ? "-" : Math.Round(spread).ToString(), -Math.Round(mean), st.judgeOffsetMs);
			Ui.HelpBar(res, "", "The judge offset shifts when your presses count. To shift when you hear the music, use Audio offset in Options.", u, StateTime);
		}

		// ---- play ---------------------------------------------------------------------------

		void StartPlay(Song s, int slot, bool auto, double fromSeconds = 0.0)
		{
			playError = "";
			try {
				if (s.Index >= 0) {                                       // a song of the list (not the editor's playtest)
					st.lastSong = s.Index;
					st.lastDifficulty = slot & 3;
					st.lastStyle = slot >> 2;
					SaveSettings();
				}
				BuildPauseMenu();
				if (startCard != null) Destroy(startCard);
				startCard = Jackets.LoadImage(s.StartPath);             // before the clock starts
				// the hit effects' pictures: the game's of the song's effect skin (or the player's pick), or the
				// skin's -- made before the play's clock starts
				Texture2D fxArt = null;
				string fxSource = "";
				double fxT0 = Time.realtimeSinceStartupAsDouble;
				if (st.hitEffects != 2)
					fxArt = FxArt.Build(game, st.fxSkin > 0 && st.fxSkin < game.Info.FxSkinCount ? st.fxSkin : s.Info.FxSkin, st.hitEffects == 0 && game.HasData, out fxSource);
				fxBuildMs = (Time.realtimeSinceStartupAsDouble - fxT0) * 1000.0;
				try {
					play = new PlaySession(game, s, slot, auto, music, input, st, gameObject, fromSeconds);
				} catch (Exception) {
					if (fxArt != null) Destroy(fxArt);
					throw;
				}
				if (fxArt != null) field.Effects = new HitEffects(play, PlayLayer, fxArt, fxSource);
				// the FEVER / TRANCE shell, shown with the hit effects (in the game's pictures when they are)
				if (st.hitEffects != 2) field.Fever = new FeverEffect(game, PlayLayer, st.hitEffects == 0 && game.HasData);
				stageNote = "";
				if (st.showStage) {
					stage = Stage.Load(game, play.Chart);
					if (stage != null) stageR = new StageRenderer(playCam, stage, new Particles(game, stage, play));
					else stageNote = "no stage: " + Native.LastError;
				}
				lastSong = s;
				lastSlot = slot;
				lastAuto = auto;
				lastFrom = fromSeconds;
				field.SetVisible(true);
				playCam.enabled = true;
				SetState(State.Play);
			} catch (Exception e) {
				playError = e.Message;
				if (field.Effects != null) { field.Effects.Dispose(); field.Effects = null; } if (field.Fever != null) { field.Fever.Dispose(); field.Fever = null; }
				if (play != null) { play.Dispose(); play = null; }
			}
		}

		double fxBuildMs;                                      // (the autotest's log) the last hit effect atlas's making

		/// <summary>The effect skin option: each song's own, or one of the game's (BASIC, FLOWER ...).</summary>
		string FxSkinLabel()
		{
			if (st.fxSkin <= 0) return "Song default";
			string n = game != null ? game.FxSkinName(st.fxSkin) : "";
			return n.Length > 0 ? n : "skin " + st.fxSkin;
		}

		void Retry()
		{
			if (play == null) return;
			Song s = lastSong;
			int slot = lastSlot;
			bool auto = lastAuto;
			double from = lastFrom;
			bool ed = editorPlay;
			StopPlay(false, true);
			editorPlay = ed;
			StartPlay(s, slot, auto, from);
			if (play == null && ed) { editorPlay = false; SetState(State.Editor); }
		}

		void StopPlay(bool showResults, bool retrying = false)
		{
			if (play == null) return;
			if (editorPlay) {
				// the editor's playtest: no records, no RESULT; back to the editor with the score
				bool done = play.Finished || showResults;
				if (done && !play.Finished) play.Finish();
				Result r = play.Result;
				if (stageR != null) { stageR.Dispose(); stageR = null; }
				if (stage != null) { stage.Dispose(); stage = null; }
				if (field.Effects != null) { field.Effects.Dispose(); field.Effects = null; } if (field.Fever != null) { field.Fever.Dispose(); field.Fever = null; }
				play.Dispose();
				play = null;
				if (startCard != null) { Destroy(startCard); startCard = null; }
				field.SetVisible(false);
				playCam.enabled = false;
				editorPlay = false;
				if (!retrying) { editor.PlaytestDone(r, done); SetState(State.Editor); }
				return;
			}
			if (autotest) {
				Log(string.Format("stopped at {0:F2} s after {1} frames ({2:F0} fps mean)", play.NowSeconds, play.Frames,
					play.Frames / Math.Max(0.001, play.NowSeconds + PlaySession.LeadSeconds)));
				if (atMash) Log(string.Format("mash: {0} presses, {1} free taps sounded", mashStep / 2, play.Hits.FreeTaps));
				LogDrift();
			}
			if (showResults) {
				if (!play.Finished) play.Finish();
				lastResult = play.Result;
				// the records: not from autoplay, nor from a play stopped before its end
				ChartRecord was = rec.Get(game, lastSong, lastSlot);
				int before = was != null ? was.score : 0;
				bool best = false;
				if (!lastAuto) best = rec.Add(game, lastSong, lastSlot, lastResult);
				result.Open(game, lastSong, lastSlot, ChartName(lastSlot), lastResult, best, before, lastAuto);
			}
			if (stageR != null) { stageR.Dispose(); stageR = null; }
			if (stage != null) { stage.Dispose(); stage = null; }
			if (field.Effects != null) { field.Effects.Dispose(); field.Effects = null; } if (field.Fever != null) { field.Fever.Dispose(); field.Fever = null; }
			play.Dispose();
			play = null;
			if (startCard != null) { Destroy(startCard); startCard = null; }
			field.SetVisible(false);
			playCam.enabled = false;
			if (showResults) SetState(State.Results);
			else GoSelect();
		}

		// ---- IMGUI -------------------------------------------------------------------------

		GUIStyle sTitle, sText, sSmall, sRow, sRowSel, sBig, sHuge, sButton, sCenter;
		float uiScale = -1f;

		void Styles()
		{
			float s = Mathf.Max(0.5f, Screen.height / 1080f);
			Font font = Ui.SansFont;                                          // the skin's, as every other screen's text
			if (Mathf.Approximately(s, uiScale) && sText != null && sText.font == font) return;
			uiScale = s;
			sText = new GUIStyle(GUI.skin.label) { fontSize = (int)(26 * s), richText = true, font = font };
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
			sButton = new GUIStyle(GUI.skin.button) { fontSize = (int)(24 * s), font = font };
		}

		static void Box(Rect r, Color c) { Hud.Box(r, c); }

		void OnGUI()
		{
			Styles();
			float s = uiScale;
			float real = Time.realtimeSinceStartup, dt = Mathf.Clamp(real - lastFrameReal, 0f, 0.1f);
			if (UnityEngine.Event.current.type == EventType.Repaint) lastFrameReal = real;
			else dt = 0f;
			// under the options / pause / quit menus the screen is only drawn: it sees no mouse or key events,
			// so a click on the menu is not taken by a button of the screen behind (IMGUI gives an event to the
			// first control that wants it, and the screen is drawn first)
			EventType et = UnityEngine.Event.current.type;
			bool modal = optionsOpen || quitOpen || nameEdit || (state == State.Play && play != null && play.Paused);
			if (!modal || et == EventType.Repaint || et == EventType.Layout) switch (state) {
			case State.Title: TitleGUI(); break;
			case State.Folder: FolderGUI(s); break;
			case State.Select: select.Draw(real, dt); break;
			case State.Mode: mode.Draw(real, dt); break;
			case State.Groove: GrooveGUI(); break;
			case State.HowTo: howTo.Draw(StateTime); break;
			case State.Play: PlayGUI(s); break;
			case State.Results: result.Draw(StateTime); break;
			case State.Calibrate: CalibrateGUI(); break;
			case State.Editor: editor.Draw(); break;
			}
			if (state != State.Play && state != State.Folder && !string.IsNullOrEmpty(playError))
				Ui.Text(new Rect(20 * s, 20 * s, Screen.width - 40 * s, 30 * s), playError, 22 * s, Theme.Error, TextAnchor.MiddleLeft, true);
			// the options, the pause and quit menus: panels in the menus' look and unit (Ui.Unit)
			float mu = Ui.Unit;
			float mw = Mathf.Min(Screen.width - 60 * mu, 1200 * mu), mh = Mathf.Min(Screen.height - 60 * mu, Mathf.Max(900 * mu, mw * 1.6f));
			Rect area = new Rect((Screen.width - mw) * 0.5f, (Screen.height - mh) * 0.5f, mw, mh);
			if (optionsOpen) options.Draw(area, mu);
			else if (quitOpen) {
				Box(new Rect(0, 0, Screen.width, Screen.height), new Color(0f, 0f, 0f, 0.45f));
				float pw = Mathf.Min(Screen.width - 60 * mu, 640 * mu), ph = 380 * mu;
				quitMenu.Draw(new Rect((Screen.width - pw) * 0.5f, (Screen.height - ph) * 0.5f, pw, ph), mu);
			} else if (state == State.Play && play != null && play.Paused) {
				Box(new Rect(0, 0, Screen.width, Screen.height), new Color(0f, 0f, 0f, 0.55f));
				float pw = Mathf.Min(Screen.width - 60 * mu, 640 * mu), ph = 500 * mu;
				pauseMenu.Draw(new Rect((Screen.width - pw) * 0.5f, (Screen.height - ph) * 0.5f, pw, ph), mu);
			}
		}

		void FolderGUI(float s)
		{
			float u = Ui.Unit, W = Screen.width, H = Screen.height;
			Ui.Page(Time.realtimeSinceStartup);
			Ui.Wash(StateTime);
			float y = Ui.Header("GAME DATA", "UGCC-PC", u, StateTime) + 40 * u;
			float x = 80 * u, w = W - 160 * u;
			Ui.Text(new Rect(x, y, w, 40 * u), "Where is your game data?", 30 * u, Ui.Ink, TextAnchor.MiddleLeft, true);
			y += 50 * u;
			Ui.Fit(new Rect(x, y, w, 34 * u), "•  A GROOVE COASTER arcade install (GC1EX, GC4MAX and so on), or just its data folder", 24 * u, Ui.Ink, TextAnchor.MiddleLeft);
			y += 36 * u;
			Ui.Fit(new Rect(x, y, w, 34 * u), "•  A Groove Coaster: Wai Wai Party!!!! dump: its romfs, or a folder with the game, its update and the DLC", 24 * u, Ui.Ink, TextAnchor.MiddleLeft);
			y += 36 * u;
			Ui.Fit(new Rect(x, y, w, 34 * u), "Your files are read where they are. Nothing gets copied or changed.", 22 * u, Theme.TextDim, TextAnchor.MiddleLeft);
			y += 60 * u;
			GUIStyle field = new GUIStyle(GUI.skin.textField) { fontSize = (int)(24 * u), alignment = TextAnchor.MiddleLeft, padding = new RectOffset((int)(12 * u), (int)(12 * u), 0, 0) };
			field.normal.background = field.focused.background = field.hover.background = Hud.White;
			field.normal.textColor = field.focused.textColor = field.hover.textColor = Theme.CardText;
			Ui.Frame(new Rect(x - 2 * u, y - 2 * u, w - 436 * u, 58 * u), Theme.SearchFrame, 2f * u);
			folderText = GUI.TextField(new Rect(x, y, w - 440 * u, 54 * u), folderText, field);
			bool enter = UnityEngine.Event.current.type == EventType.KeyDown &&
			             (UnityEngine.Event.current.keyCode == KeyCode.Return || UnityEngine.Event.current.keyCode == KeyCode.KeypadEnter);
			if (MenuButton(new Rect(x + w - 420 * u, y, 200 * u, 54 * u), "Browse...", u)) {
				string picked = FolderPicker.Pick("Choose the game data folder", string.IsNullOrEmpty(folderText) ? null : folderText.Trim().Trim('"'));
				if (!string.IsNullOrEmpty(picked)) { folderText = picked; OpenGame(folderText); }
			}
			if (MenuButton(new Rect(x + w - 200 * u, y, 200 * u, 54 * u), "Open", u) || enter) OpenGame(folderText);
			y += 80 * u;
			if (!string.IsNullOrEmpty(folderError))
				Ui.Text(new Rect(x, y, w, 40 * u), folderError, 24 * u, Theme.Error, TextAnchor.MiddleLeft, true);
			y += 70 * u;
			// or none at all: UGCC's own songs and the ones made in the stage editor
			Ui.Fit(new Rect(x, y, w, 34 * u), "No game data? Play UGCC's own songs and the ones you make in the stage editor.", 24 * u, Ui.Ink, TextAnchor.MiddleLeft);
			y += 44 * u;
			if (MenuButton(new Rect(x, y, 420 * u, 54 * u), "Play without game data", u)) OpenNoData();
			if (game != null && game.Songs.Length > 0 && MenuButton(new Rect(x, H - 150 * u, 300 * u, 54 * u), "Back to song select", u)) GoSelect();
		}

		/// <summary>A button in the menus' look (a tab, lit under the mouse); true when clicked.</summary>
		static bool MenuButton(Rect r, string label, float u)
		{
			Ui.Tab(r, label, r.Contains(UnityEngine.Event.current.mousePosition), u);
			return GUI.Button(r, GUIContent.none, GUIStyle.none);
		}

		/// <summary>The title: the name over the menus' page, a rail drawn across it, PRESS START.</summary>
		void TitleGUI()
		{
			float u = Ui.Unit, W = Screen.width, H = Screen.height, t = StateTime;
			Ui.Page(Time.realtimeSinceStartup);
			Ui.Wash(t);
			// a rail sweeping across, the rider on it
			int n = 48;
			Vector2 prev = Vector2.zero;
			for (int i = 0; i <= n; i++) {
				float f = i / (float)n;
				Vector2 p = new Vector2(W * (f * 1.1f - 0.05f), H * (0.62f + 0.08f * Mathf.Sin(f * 6.28f + t * 0.8f)));
				if (i > 0) Ui.Line(prev, p, Theme.TitleRail, 4f * u);
				prev = p;
			}
			float rf = Mathf.Repeat(t * 0.12f, 1f);
			Vector2 rider = new Vector2(W * (rf * 1.1f - 0.05f), H * (0.62f + 0.08f * Mathf.Sin(rf * 6.28f + t * 0.8f)));
			Ui.Sprite(rider, 60 * u, 0f, Art.Glow, Theme.RiderGlow, true);
			Ui.Sprite(rider, 22 * u, 0f, Art.Avatar, Theme.Rider);
			// the name
			float cy = H * 0.34f;
			Texture2D logo = Skin.Current.Image("menu/logo.png");
			if (logo != null) {
				// the skin's name picture, up to 900 x 260 of ours, its shape kept
				float s = Mathf.Min(900 * u / logo.width, 260 * u / logo.height);
				if (UnityEngine.Event.current.type == EventType.Repaint)
					GUI.DrawTexture(new Rect(W * 0.5f - logo.width * s * 0.5f, cy - logo.height * s * 0.5f, logo.width * s, logo.height * s), logo, ScaleMode.StretchToFill, true);
			} else {
				DotFont.Draw(W * 0.5f + 6 * u, cy + 6 * u, 150 * u, "UGCC", Theme.A(Theme.TitleRim, 0.4f), DotFont.Style.Blocks, TextAnchor.MiddleCenter);
				float tt = Time.realtimeSinceStartup;
				DotFont.Draw(W * 0.5f, cy, 150 * u, "UGCC", Color.white, DotFont.Style.Blocks, TextAnchor.MiddleCenter,
				             i => Color.HSVToRGB(Mathf.Repeat(0.93f + i * 0.04f + tt * 0.03f, 1f), 0.65f, 1f));
			}
			Ui.Text(new Rect(0, cy + 90 * u, W, 50 * u), "UNTITLED  GROOVE  COASTER  CLONE", 30 * u, Theme.TitleSubtitle, TextAnchor.MiddleCenter, true);
			float blink = 0.55f + 0.45f * Mathf.Sin(t * 4f);
			Prompts.Draw(new Rect(0, H * 0.78f, W, 60 * u), "PRESS  [Enter|Menu]", 40 * u, Theme.A(Theme.TitlePress, blink), TextAnchor.MiddleCenter, true);
			string data = game == null ? "No game data picked yet" :
			              !game.HasData ? "No game data   ·   " + game.Songs.Length + (game.Songs.Length == 1 ? " song" : " songs") + " of UGCC's and yours" :
			              game.KindName + "   ·   " + game.Songs.Length + " songs   ·   " + game.Root;
			Ui.Text(new Rect(0, H - 80 * u, W, 34 * u), data, 20 * u, Theme.TextDim, TextAnchor.MiddleCenter);
			Ui.Text(new Rect(20 * u, H - 40 * u, W - 40 * u, 30 * u), BuildInfo.Full, 18 * u, Theme.TextDim, TextAnchor.MiddleLeft);   // which build (bug reports)
			// the stage editor: its own way in
			Rect ed = new Rect(W * 0.5f - 170 * u, H * 0.86f, 340 * u, 54 * u);
			bool overEd = ed.Contains(UnityEngine.Event.current.mousePosition);
			if (MenuButton(ed, "STAGE EDITOR   [E]", u)) titleEditor = true;
			if (UnityEngine.Event.current.type == EventType.MouseDown && !overEd) titleClicked = true;
		}

		bool titleClicked, titleEditor;

		void OpenEditor()
		{
			editor.Enter();
			SetState(State.Editor);
		}

		/// <summary>"Let's GROOVE!": a dark band across the page, the words in pink, then NOW LOADING (GC4: the
		/// words pop up glowing, the band closes, the globe swells and the page washes out to white).</summary>
		void GrooveGUI()
		{
			float u = Ui.Unit, W = Screen.width, H = Screen.height, t = StateTime;
			Ui.Page(Time.realtimeSinceStartup);
			if (Ui.Gc4) { GrooveGc4(u, W, H, t); return; }
			float open = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(t / 0.18f)) * Mathf.Clamp01((GrooveSeconds - 0.25f - t) / 0.2f);
			float bh = 340 * u * open;
			if (bh > 1f) {
				Rect band = new Rect(0, H * 0.4f - bh * 0.5f, W, bh);
				Ui.Fill(band, Theme.GrooveBand);
				Ui.Fill(new Rect(0, band.y, W, 3 * u), Theme.GrooveLines);
				Ui.Fill(new Rect(0, band.yMax - 3 * u, W, 3 * u), Theme.GrooveLines);
				Color pink = Theme.A(Theme.GrooveText, open), rim = Theme.A(Theme.GrooveRim, open);
				Ui.Text(new Rect(0, band.center.y - 150 * u, W, 140 * u), "Let's", 124 * u, pink, TextAnchor.MiddleCenter, false, 3f * u, rim);
				Ui.Text(new Rect(0, band.center.y - 20 * u, W, 170 * u), "GROOVE!", 160 * u, pink, TextAnchor.MiddleCenter, false, 3f * u, rim);
			}
			if (t > GrooveSeconds - 0.3f)
				Ui.Text(new Rect(0, H * 0.62f, W, 40 * u), "NOW LOADING...", 22 * u, Theme.TextDim, TextAnchor.MiddleCenter);
		}

		void GrooveGc4(float u, float W, float H, float t)
		{
			float open = Motion.Out(t, 0.05f, 0.16f) * (1f - Motion.InOut(t, GrooveSeconds - 0.5f, 0.18f));
			float bh = 330 * u * open, cy = H * 0.42f;
			if (bh > 1f) {
				Rect band = new Rect(0, cy - bh * 0.5f, W, bh);
				Ui.Fill(band, Theme.GrooveBand);
				Ui.Fill(new Rect(0, band.y, W, 2 * u), Theme.GrooveLines);
				Ui.Fill(new Rect(0, band.yMax - 2 * u, W, 2 * u), Theme.GrooveLines);
			}
			float pop = Motion.Pop(t, 0f, 0.28f), a = Motion.Out(t, 0f, 0.12f) * (1f - Motion.InOut(t, GrooveSeconds - 0.55f, 0.2f));
			float size = Mathf.Min(150 * u, W / 6.2f);
			using (Ui.Pop(a, Mathf.Lerp(0.6f, 1f, pop), new Vector2(W * 0.5f, cy))) {
				for (int g = 2; g >= 1; g--) {
					Color glow = Theme.A(Theme.GrooveRim, 0.35f / g);
					Ui.Text(new Rect(0, cy - size * 1.12f, W, size), "Let's", size * 0.82f, glow, TextAnchor.MiddleCenter, true, 6f * g * u, glow);
					Ui.Text(new Rect(0, cy - size * 0.1f, W, size * 1.1f), "GROOVE!", size, glow, TextAnchor.MiddleCenter, true, 6f * g * u, glow);
				}
				Ui.Text(new Rect(0, cy - size * 1.12f, W, size), "Let's", size * 0.82f, Theme.GrooveText, TextAnchor.MiddleCenter, true, 3f * u, Theme.GrooveRim);
				Ui.Text(new Rect(0, cy - size * 0.1f, W, size * 1.1f), "GROOVE!", size, Theme.GrooveText, TextAnchor.MiddleCenter, true, 3f * u, Theme.GrooveRim);
			}
			// the globe swelling as the page goes white
			float wash = Motion.InOut(t, GrooveSeconds - 0.42f, 0.38f);
			if (wash > 0f) {
				Ui.Globe(new Vector2(W * 0.5f, H * 0.47f), Mathf.Min(W, H) * (0.3f + 0.25f * wash), Time.realtimeSinceStartup, Theme.A(Theme.Globe, 1f - wash * 0.6f), u);
				Ui.WashOut(wash);
			}
			if (t > GrooveSeconds - 0.25f)
				Ui.Text(new Rect(0, H * 0.5f, W, 40 * u), "NOW LOADING...", 24 * u, Theme.A(Theme.GrooveText, 0.8f), TextAnchor.MiddleCenter, true);
		}

		string ChartName(int slot)
		{
			bool wwp = game != null && game.Info.Kind == GameKind.WaiWaiParty;
			return (wwp ? DiffNamesWwp : DiffNames)[slot & 3] + (wwp && (slot >> 2) != 0 ? " (ACTIVE)" : "");
		}

		/// <summary>The arcade's background colour (system.cfg BGColor = (255, 248, 250)), which the play fades in from and out to.</summary>
		static readonly Color BgColor = new Color(1f, 248f / 255f, 250f / 255f);

		/// <summary>How much of the background colour lies over the play (game.decrypted.exe 0x648d10, drawn over everything):
		/// all of it on the play's first frame, gone a quarter second in (the arcade's song start; here the lead-in's, which
		/// the arcade has not got); none until a quarter second before the rail's end, all of it from there.</summary>
		static float PlayFade(PlaySession p)
		{
			float into = (float)(p.NowSeconds - p.StartSeconds), left = p.Chart.Info.RailEndMs / 1000f - (float)p.NowSeconds;
			return Mathf.Clamp01(Mathf.Max(1f - into / 0.25f, 1f - Mathf.Max(0f, left) / 0.25f));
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
			Hud.Play(play, vp, rider, rec.playerName, lastSong.Title, lastSong.Artist, ChartName(lastSlot) + (play.Autoplay ? "  AUTO" : ""),
			         Color.Lerp(Ui.DiffColor(lastSlot), Color.white, 0.35f), st, startCard);
			float fade = PlayFade(play);
			if (fade > 0f) Ui.Fill(vp, new Color(BgColor.r, BgColor.g, BgColor.b, fade));
			float zt = Time.unscaledTime - zoomShownAt;
			if (zt < 1.6f) {
				float za = Mathf.Clamp01((1.6f - zt) / 0.4f);
				Rect zr = new Rect(vp.center.x - 170 * s, vp.y + 24 * s, 340 * s, 44 * s);
				Ui.Fill(zr, new Color(0f, 0f, 0f, 0.55f * za));
				Ui.Fit(zr, "Camera zoom " + ZoomName(st.cameraZoom), 26 * s, new Color(1f, 1f, 1f, za), TextAnchor.MiddleCenter);
			}

			if (st.showTimingInfo) {
				PlayState ps = play.State;
				string d = string.Format("{0:F0} fps   t {1:F3} s   judge {2} ms   clock-audio {3:+0.00;-0.00} ms (drift over the song {4:F2} ms)   latency {5:F1} ms   {6}   GREAT {7} COOL {8} GOOD {9} MISS {10}",
					fps, play.NowSeconds, ps.JudgeMs, double.IsNaN(play.DriftSecMs) ? 0 : play.DriftSecMs,
					play.DriftSeconds > 0 ? play.DriftHiMs - play.DriftLoMs : 0, play.Clock.LatencySeconds * 1000.0,
					ViewFraming.Name(st.aspect), ps.Great, ps.Cool, ps.Good, ps.Miss);
				GUI.Label(new Rect(10 * s, Screen.height - 36 * s, Screen.width, 32 * s), d, sSmall);
			}
		}

		// ---- autotest ------------------------------------------------------------------------

		void AutotestBegin()
		{
			AudioListener.volume = 0f;
			if (string.IsNullOrEmpty(atShots)) atShots = Path.Combine(Application.persistentDataPath, "autotest");
			Directory.CreateDirectory(atShots);
			Log(BuildInfo.Full + " autotest " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  unity " + Application.unityVersion);
			Log(string.Format("audio: {0} Hz, buffer {1}, device latency {2:F1} ms", AudioSettings.outputSampleRate,
				AudioSettings.GetConfiguration().dspBufferSize, SongClock.DeviceLatency() * 1000.0));
			if (game == null) { Log("no game: " + folderError); AutotestEnd(); return; }
			Log(game.HasData ? game.KindName + " at " + game.Root + ": " + game.Songs.Length + " songs" : "no game data: " + game.Songs.Length + " songs of UGCC's and the player's");
			MenuSounds.Use(game);
			Log("menu sounds: " + MenuSounds.Label + "; camera zoom " + ZoomName(st.cameraZoom) + string.Format(" (x{0:F3} the field of view)", ZoomScale(st.cameraZoom)));
			int idx = 0;
			for (int i = 0; i < game.Songs.Length; i++) if (game.Songs[i].Short == atSong) idx = i;
			sel = idx;
			int want = atDiff >= 0 ? atDiff : 3;
			diff = want & 3;
			style = (want >> 2) & 1;
			FixDifficulty(-1);
			st.vsync = false;
			st.fpsCap = 0;
			TestAspect();
			ApplyFrameRate();
			st.autoplay = !atMash;
			if (atSynth) st.hitSounds = 1;
			st.howToPlay = true;
			SetState(State.Title);
			atStep = -1;                         // first the title, the folder screen and the calibration
			atFrame = 0;
		}

		void AutotestStep()
		{
			atFrame++;
			if (atStep == -1) {
				if (atFrame == 25) Shot("000_title.png");
				if (atFrame == 27) SetState(State.Folder);
				if (atFrame == 40) Shot("001_folder.png");
				if (atFrame == 42) StartCalibration();
				if (state == State.Calibrate && StateTime >= 2.3f && !atShot.Contains("calib")) { atShot.Add("calib"); Shot("002_calibrate.png"); }
				if (state == State.Calibrate && StateTime >= 2.5f) {
					EndCalibration(false);
					GoSelect();
					atStep = 0;
					atFrame = 0;
				}
				return;
			}
			if (atStep == 0) {
				// the menus as a player walks them: select music, select mode, Let's GROOVE, how to play
				float at = StateTime;
				if (state == State.Select) {
					AtOnce(at, 0.12f, "sel_intro", () => Shot("00a_intro.png"));
					AtOnce(at, 0.9f, "sel_shot", () => Shot("00_select.png"));
					AtOnce(at, 1.0f, "sel_level", () => select.Set(SongSelect.Sort.Level, ""));
					AtOnce(at, 1.1f, "sel_lvopen", () => select.OpenSongFolder());
					AtOnce(at, 1.6f, "sel_lvshot", () => Shot("00b_level.png"));
					AtOnce(at, 1.7f, "sel_search", () => select.Set(SongSelect.Sort.Title, atSong.Length > 2 ? atSong.Substring(0, 3) : "a"));
					AtOnce(at, 2.2f, "sel_seshot", () => Shot("00c_search.png"));
					AtOnce(at, 2.3f, "sel_genre", () => select.Set(SongSelect.Sort.Genre, ""));
					AtOnce(at, 2.35f, "sel_gnopen", () => select.OpenSongFolder());
					AtOnce(at, 2.9f, "sel_gnshot", () => Shot("00d_genre.png"));
					AtOnce(at, 3.0f, "sel_go", () => {
						if (atRandom) select.PickRandom();                // RANDOM, as the button: the spin, a song drawn and on to SELECT MODE
						else { Song pickS = game.Songs[sel]; int pickSlot = Slot; select.Confirm(() => select.Decide(pickS, pickSlot)); }
					});
					AtOnce(at, atRandom ? 3.5f : 3.18f, "sel_leave", () => Shot(atRandom ? "00e_spin.png" : "00e_leave.png"));
				} else if (state == State.Mode) {
					AtOnce(at, 0.15f, "mode_intro", () => Shot("01a_intro.png"));
					AtOnce(at, 0.9f, "mode_shot", () => Shot("01_mode.png"));
					AtOnce(at, 1.0f, "mode_item", () => mode.ShowTab(1));
					AtOnce(at, 1.45f, "mode_itshot", () => Shot("01b_item.png"));
					AtOnce(at, 1.5f, "mode_sound", () => mode.ShowTab(3));
					AtOnce(at, 1.95f, "mode_soshot", () => Shot("01c_sound.png"));
					AtOnce(at, 2.0f, "mode_skin", () => mode.ShowTab(2));
					AtOnce(at, 2.45f, "mode_skshot", () => Shot("01d_skin.png"));
					AtOnce(at, 2.5f, "mode_diff", () => mode.ShowTab(0));
					AtOnce(at, 2.9f, "mode_go", () => mode.Confirm());
					AtOnce(at, 3.1f, "mode_leave", () => Shot("01e_leave.png"));
				} else if (state == State.Groove) {
					if (StateTime >= 0.6f && !atShot.Contains("groove")) { atShot.Add("groove"); Shot("02_groove.png"); }
				} else if (state == State.HowTo) {
					if (StateTime >= 1.5f && !atShot.Contains("howto")) { atShot.Add("howto"); Shot("03_howto.png"); }
					if (StateTime >= 2.0f) {
						BeginPlay();
						if (state == State.Play) Shot("04_first_frame.png");          // the play's first frame, drawn before its first Update
					}
				} else if (state == State.Play && play != null) {
					Log(string.Format("play {0} ({1}) {2}: {3} notes, end {4} ms; hit sounds: {5}", lastSong.Title, lastSong.Short, ChartName(lastSlot),
						play.Notes.Length, play.Chart.Info.EndMs, play.Hits.Label));
					Log(stage != null ? string.Format("stage: {0} objects, {1} of {2} model slots read", stage.Info.ObjectCount, stage.Info.ModelsLoaded, stage.Info.ModelCount) : "stage: " + stageNote);
					if (stageR != null) Log("stage objects drawn on the play's first frame (before the song): " + stageR.Drawn);
					if (atSynth && play.Hits.TrackClip != null) SaveWav(play.Hits.TrackClip, Path.Combine(atShots, "synth_track.wav"));
					if (stageR != null) Log(string.Format("stage effects: {0} spawner records, {1} particles planned", stage.Spawners().Length, stageR.ParticlesPlanned));
					Log("items: " + PlayItems.Name(play.Mods.Slot) + (play.Mods.Toggles != 0 ? " + toggles 0x" + play.Mods.Toggles.ToString("x") : "") +
					    (play.Mods.Slot != 0 ? (play.ItemIcon != null ? " (icon found)" : " (no icon)") : ""));
					Log("hit effects: " + (field.Effects != null ? string.Format("{0} (effect skin {1} {2}; pictures made in {3:F0} ms)", field.Effects.Source, lastSong.Info.FxSkin, game.FxSkinName(lastSong.Info.FxSkin), fxBuildMs) : "none"));
					Log("fever shell: " + (field.Fever != null ? FeverEffect.PointCount + " streaks" : "none"));
					double len = atSeconds > 0 ? Math.Min(atSeconds, play.Chart.Info.EndMs / 1000.0) : play.Chart.Info.EndMs / 1000.0;
					atMarks.Clear();
					atMarks.Add(Math.Min(8.0, len * 0.3));
					atMarks.Add(len * 0.6);
					atStep = 1;
				} else if (atFrame > 2000) {
					Log("menus: stuck in " + state + (playError.Length > 0 ? ": " + playError : ""));
					AutotestEnd();
				}
				return;
			}
			if (atStep == 1 && play != null) {
				double real = Time.realtimeSinceStartupAsDouble;
				// the HUD's moments: the title, an AD-LIB, FEVER, TRANCE, a hundred, the end
				if (play.NowSeconds >= 0.6 && !atShot.Contains("intro")) { atShot.Add("intro"); Shot("05_intro.png"); }
				if (!double.IsNaN(play.Adlib.Born) && play.NowSeconds - play.Adlib.Born > 0.05 && !atShot.Contains("adlib")) { atShot.Add("adlib"); Shot("06_adlib.png"); }
				if (!double.IsNaN(play.Tier.Born) && play.Tier.Result == 1 && play.NowSeconds - play.Tier.Born > 0.4 && !atShot.Contains("fever")) { atShot.Add("fever"); Shot("07_fever.png"); }
				if (!double.IsNaN(play.Tier.Born) && play.Tier.Result == 2 && play.NowSeconds - play.Tier.Born > 0.4 && !atShot.Contains("trance")) { atShot.Add("trance"); Shot("08_trance.png"); }
				if (!double.IsNaN(play.Hundred.Born) && play.Hundred.Result >= 200 && play.NowSeconds - play.Hundred.Born > 0.12 && !atShot.Contains("hundred")) { atShot.Add("hundred"); Shot("09_hundred.png"); }
				if (!double.IsNaN(play.Done.Born) && play.NowSeconds - play.Done.Born > 0.8 && !atShot.Contains("done")) { atShot.Add("done"); Shot("85_end.png"); }
				for (int k = 0; k < atShotAt.Count; k++)
					if (play.NowSeconds >= atShotAt[k] && !atShot.Contains("at" + k)) { atShot.Add("at" + k); Shot(string.Format("30_at_{0:000.00}s.png", atShotAt[k])); Log(string.Format("  shot at {0:F3} s: screen effect kind {1}, particles {2}, hit effect sprites {3}, fever streaks {6}; last judgement {4} at {5:F3} s", play.NowSeconds, stageR != null ? stageR.FxKind : 0, stageR != null ? stageR.ParticlesDrawn : 0, field.Effects != null ? field.Effects.Drawn : 0, play.Judge.Result, play.Judge.Born, field.Fever != null ? field.Fever.Drawn : 0)); break; }
				// -mash: a virtual pad pressing a side every 120 ms (left, right in turn), each press held 40 ms
				if (atMash && !play.Paused) {
					if (mashPad == null) { mashPad = InputSystem.AddDevice<Gamepad>("UGCC mash pad"); mashNext = real + 0.5; }
					if (real >= mashNext) {
						GamepadState gs = new GamepadState();
						if (mashStep % 2 == 0) gs = gs.WithButton(mashStep % 4 == 0 ? GamepadButton.LeftShoulder : GamepadButton.East, true);
						InputSystem.QueueStateEvent(mashPad, gs);
						mashNext = real + (mashStep % 2 == 0 ? 0.04 : 0.08);
						mashStep++;
					}
				}
				// a pause in the middle: one second, then on
				if (!atPaused && play.NowSeconds >= Math.Min(12.0, (atSeconds > 0 ? atSeconds : 1e9) * 0.5)) {
					atPaused = true;
					Log(string.Format("pause at {0:F3} s", play.NowSeconds));
					play.Pause();
					atPauseUntil = real + 1.6;
				}
				if (play.Paused && atPauseUntil > 0) {
					// the pause menu, then OPTIONS (AUDIO) and its CONTROLS page, then on
					double left = atPauseUntil - real;
					if (atPauseStep == 0 && left <= 1.3) { atPauseStep = 1; Shot("15_pause.png"); }
					else if (atPauseStep == 1 && left <= 1.0) { atPauseStep = 2; optionsOpen = true; options.Tab = 0; FillOptions(); }
					else if (atPauseStep == 2 && left <= 0.8) { atPauseStep = 3; Shot("16_options.png"); }
					else if (atPauseStep == 3 && left <= 0.6) { atPauseStep = 4; options.Tab = 2; FillOptions(); }
					else if (atPauseStep == 4 && left <= 0.4) { atPauseStep = 5; Shot("17_controls.png"); }
					else if (atPauseStep == 5 && left <= 0.2) { atPauseStep = 6; CloseOptions(); }
					if (real >= atPauseUntil) { atPauseUntil = -1; play.Resume(); Log("resumed"); }
					return;
				}
				if (atMarks.Count > 0 && play.NowSeconds >= atMarks[0] && atShotFrame != Time.frameCount) {
					int n = 2 - atMarks.Count + 1;
					Shot(string.Format("{0:00}_window.png", n * 10));
					AutotestShots(n);
					if (stageR != null) Log("  stage objects drawn: " + stageR.Drawn + ", particles " + stageR.ParticlesDrawn + ", screen effect kind " + stageR.FxKind);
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
				AtOnce(StateTime, 1.0f, "res_reveal", () => Shot("90a_reveal.png"));
				if (StateTime >= 2.8f && !atShot.Contains("results")) { atShot.Add("results"); Shot("90_results.png"); }
				AtOnce(StateTime, 3.0f, "res_leave", () => result.Leave());
				AtOnce(StateTime, 3.32f, "res_next", () => Shot("91_next.png"));
				if (StateTime >= 3.6f) AutotestEnd();
			}
		}

		void LogDrift()
		{
			if (play == null) return;
			if (play.DriftSeconds == 0) { Log("clock vs audio: no full second measured"); return; }
			Log(string.Format("clock vs the audio source's position (each second's minimum, {0} s): first {1:+0.00;-0.00} ms, last {2:+0.00;-0.00} ms, range {3:+0.00;-0.00} (at {6:F0} s) .. {4:+0.00;-0.00} (at {7:F0} s) ms -> drift {5:F2} ms",
				play.DriftSeconds, play.DriftFirstMs, play.DriftSecMs, play.DriftLoMs, play.DriftHiMs, play.DriftHiMs - play.DriftLoMs, play.DriftLoAt, play.DriftHiAt));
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
					field.Build(play, play.NowMs, cc, view, th, viewportPx.width, viewportPx.height, stage != null, stage != null ? stage.Env(play.NowMs) : default(StageEnv));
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
			field.Build(play, play.NowMs, cc, view, th0, viewportPx.width, viewportPx.height, stage != null, stage != null ? stage.Env(play.NowMs) : default(StageEnv));
		}

		/// <summary>A clip as a 16-bit WAV (the autotest's look at the synthesized hit track).</summary>
		static void SaveWav(AudioClip c, string path)
		{
			float[] d = new float[c.samples * c.channels];
			c.GetData(d, 0);
			using (BinaryWriter w = new BinaryWriter(File.Create(path))) {
				int bytes = d.Length * 2;
				w.Write(Encoding.ASCII.GetBytes("RIFF")); w.Write(36 + bytes); w.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
				w.Write(16); w.Write((short)1); w.Write((short)c.channels); w.Write(c.frequency); w.Write(c.frequency * c.channels * 2);
				w.Write((short)(c.channels * 2)); w.Write((short)16); w.Write(Encoding.ASCII.GetBytes("data")); w.Write(bytes);
				foreach (float x in d) w.Write((short)Mathf.Clamp(Mathf.RoundToInt(x * 32767f), -32768, 32767));
			}
		}

		int atShotFrame = -1;                                  // one capture a frame: a second one replaces the first

		void Shot(string name) { ScreenCapture.CaptureScreenshot(Path.Combine(atShots, name)); atShotFrame = Time.frameCount; }

		/// <summary>(The autotest) `act` once, when the screen's clock has reached `when`.</summary>
		void AtOnce(float now, float when, string key, Action act)
		{
			if (now < when || atShot.Contains(key)) return;
			atShot.Add(key);
			act();
		}

		void Log(string line)
		{
			atLog.AppendLine(line);
			Debug.Log("[autotest] " + line);
		}

		void AutotestEnd()
		{
			if (play != null) StopPlay(false);
			foreach (string s in Ui.OverflowSeen) Log("text " + s);
			if (Ui.OverflowSeen.Count == 0) Log("text: everything drawn fits its box and the screen");
			File.WriteAllText(Path.Combine(atShots, "autotest.log"), atLog.ToString(), new UTF8Encoding(false));
			autotest = false;
			Application.Quit();
		}
	}
}
