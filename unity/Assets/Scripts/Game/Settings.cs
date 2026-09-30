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
		public bool showFastSlow = true;       // FAST / SLOW at the rider for a hit that was not GREAT
		public bool showTimingInfo = false;    // the clock / frame-rate line (F3)
		public bool fullscreen = false;
		public bool showStage = true;          // the 3D stage behind the play field
		public string bindings = "";           // the control overrides (Input System JSON)
		public int lastSong = 0;
		public int lastDifficulty = 1;
		public int lastStyle = 0;              // 0 Standard, 1 Active (Wai Wai Party)
		public bool autoplay = false;
		public int sortMode = 1;               // SELECT MUSIC's sort (SongSelect.Sort: genre)
		public bool howToPlay = true;          // the HOW TO PLAY page before a play
		public int hitSounds = 0;              // 0 the game's own (the arcade's hit track, Wai Wai Party's set), 1 UGCC's synthesized ones
		public string skin = "";               // the skin (a folder under Skins; "" = the built-in look)
		public int hitEffects = 0;             // 0 the game's pictures (the song's effect skin), 1 the skin's (UGCC's drawn ones or its effects/*.png), 2 none
		public int fxSkin = 0;                 // which of the game's effect skins: 0 each song's own, else a boot/skin.dat id (1 BASIC ...)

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
