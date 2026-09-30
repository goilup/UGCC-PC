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
		public float musicVolume = 0.8f;
		public int lastSong = 0;
		public int lastDifficulty = 1;
		public int lastStyle = 0;              // 0 Standard, 1 Active (Wai Wai Party)
		public bool autoplay = false;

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
