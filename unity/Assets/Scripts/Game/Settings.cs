// Settings.cs -- the player's settings, kept as JSON in the persistent data
// folder (%USERPROFILE%/AppData/LocalLow/UGCC/UGCC-PC/settings.json).
using System;
using System.IO;
using UnityEngine;

namespace Ugcc
{
	public enum AspectMode { Square = 0, Arcade = 1, Free = 2 }

	[Serializable]
	public sealed class Settings
	{
		public string gameFolder = "";
		public AspectMode aspect = AspectMode.Square;
		public bool vsync = false;
		public int fpsCap = 0;                 // 0 = uncapped
		public int audioOffsetMs = 0;          // + = the music is heard later than the device reports
		public int judgeOffsetMs = 0;          // + = presses are judged later
		public float masterVolume = 1f;
		public float musicVolume = 0.8f;
		public float hitVolume = 0.8f;         // the hit sounds (the arcade's hit track, Wai Wai Party's sound set)
		public float menuVolume = 0.8f;        // the menus' sounds (the game's own: MenuSounds)
		public bool showFastSlow = true;       // FAST / SLOW at the rider for a hit that was not GREAT
		public bool showTimingInfo = false;    // the clock / frame-rate line (F4)
		public int cameraZoom = 0;             // the play camera's zoom, -10 (out: sees more) .. +10 (in); 0 the game's own framing
		public string zoomOutKeys = "<Keyboard>/f2";   // the zoom's keys / buttons in a play (Input System paths, comma-separated)
		public string zoomInKeys = "<Keyboard>/f3";
		public bool fullscreen = false;
		public bool showStage = true;          // the 3D stage behind the play field
		public string controls = "";           // the play's controls (Controls.Save; empty: the defaults)
		public int lastSong = 0;
		public int lastDifficulty = 1;
		public int lastStyle = 0;              // 0 Standard, 1 Active (Wai Wai Party)
		public bool autoplay = false;
		public int sortMode = 1;               // SELECT MUSIC's sort (SongSelect.Sort: genre)
		public bool howToPlay = true;          // the HOW TO PLAY page before a play
		public int hitSounds = 0;              // over the arcade's hit track (which always plays): 0 the game's own (the arcade's tap set, Wai Wai Party's set), 1 UGCC's synthesized ones, 2 none, 3 a sound pack (soundPack)
		public string skin = "";               // the skin (a folder under Skins; "" = the built-in look)
		public int hitEffects = 0;             // 0 the game's pictures (the song's effect skin), 1 the skin's (UGCC's drawn ones or its effects/*.png), 2 none
		public string soundPack = "";          // hitSounds 3: the sound pack (SoundPacks.cs) by name
		public int seSet = 0;                  // the game's set: Wai Wai Party 0 each song's own, 1..8 GAME ... DARIUS; the arcade the tap set (boot/se.dat order, 0 = its first)
		public int item = 0;                   // the play item: the arcade's one, Wai Wai Party's slot item (boot/item.dat ids; 0 none)
		public int itemToggles = 0;            // Wai Wai Party's on / off items, a bit per id (MIRROR, NO WAY, REVERSE, HIDDEN, SUDDEN, JUST, STEALTH)
		public bool autoSongPlayback = false;  // the marks' sounds at their times, however the player plays (Wai Wai Party's option; the MUSIC PLAYER item)
		public bool showGameInfo = true;       // the score, gauge and judgements on the play (off: the NO INFO item)
		public int fxSkin = 0;                 // which of the game's effect skins: 0 each song's own, else a boot/skin.dat id (1 BASIC ...)
		public string editorProject = "";      // the stage editor's last project (its .ugcproj folder)
		public int editorSnap = 4;             // the editor's grid: divisions of a beat
		public bool editorMetronome = true;    // the editor's metronome and note ticks while it plays
		public bool editorTicks = true;
		public bool editorAuto = false;       // the editor's playtests on autoplay (AUTO: to record footage)
		public bool editorGameModels = false; // installs and exports carry the game's models the stage uses (the author accepted they are the game's files)
		public string exportWwpGame = "";      // the stage editor's export: Wai Wai Party's game folder (when the open game is not it)
		public string exportArcadeGame = "";   // ... an arcade version's
		public int exportWwpSong = -1;         // the song each export replaces (its id)
		public int exportArcadeSong = -1;
		public string exportDir = "";          // where exports go ("": the editor's data folder, Exports)

		static string FilePath { get { return Path.Combine(Application.persistentDataPath, "settings.json"); } }

		public static Settings Load()
		{
			try {
				if (File.Exists(FilePath)) {
					Settings s = JsonUtility.FromJson<Settings>(File.ReadAllText(FilePath));
					if (s != null) return s;
				}
			} catch (Exception e) {
				Debug.LogWarning("settings: " + e.Message);
			}
			return new Settings();
		}

		public void Save()
		{
			try {
				File.WriteAllText(FilePath, JsonUtility.ToJson(this, true));
			} catch (Exception e) {
				Debug.LogWarning("settings: " + e.Message);
			}
		}
	}
}
