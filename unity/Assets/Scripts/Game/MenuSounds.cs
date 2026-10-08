// MenuSounds.cs -- the menus' sounds: the game's own (sound/SE_*.wav on the
// arcade, sound/se_*.wav.opus on Wai Wai Party; both list them in
// sound/SEList.csv with a volume each).  They are read from the player's game
// folder like everything else of the game's; with no game's data the menus are
// quiet.  Which sound goes with which action is UGCC's choice by the files'
// names (SE_MOVE a cursor step, SE_SELECT_MOVE the song list, SE_KETTEI
// "decide", SE_CANCEL, SE_TAB, SE_FOLDER, SE_WIN_OPEN / CLOSE a menu opening
// and closing, SE_TITLE leaving the title, SE_LETSGRV "Let's GROOVE!").
// A sound played again cuts itself off and starts over (a held key repeating
// through the song list is a run of ticks, not a pile of them).
using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using Ugcc.Core;

namespace Ugcc
{
	public static class MenuSounds
	{
		public enum Se { Move, Song, Decide, Cancel, Tab, Folder, Open, Close, Title, Groove, Count }
		static readonly string[] Files = { "se_move", "se_select_move", "se_kettei", "se_cancel", "se_tab", "se_folder",
		                                   "se_win_open", "se_win_close", "se_title", "se_letsgrv" };

		static GameObject host;
		static AudioSource[] src;
		static readonly float[] vols = new float[(int)Se.Count];
		static Game loaded;
		static bool any;
		/// <summary>The player's menu sound volume (0..1).</summary>
		public static float Volume = 0.8f;
		/// <summary>(The log) what was found: "10 of 10 from the game", "none".</summary>
		public static string Label = "none";

		/// <summary>Load `game`'s sounds (once per game; null or no data: none).</summary>
		public static void Use(Game game)
		{
			if (src != null && ReferenceEquals(game, loaded)) return;
			loaded = game;
			if (host == null) {
				host = new GameObject("UGCC menu sounds");
				UnityEngine.Object.DontDestroyOnLoad(host);
				src = new AudioSource[(int)Se.Count];
				for (int i = 0; i < src.Length; i++) { src[i] = host.AddComponent<AudioSource>(); src[i].playOnAwake = false; src[i].loop = false; }
			}
			int found = 0;
			Dictionary<string, float> v = game != null && game.HasData ? Volumes(game.Find("sound/SEList.csv")) : new Dictionary<string, float>();
			for (int i = 0; i < src.Length; i++) {
				AudioClip old = src[i].clip;
				src[i].Stop();
				src[i].clip = null;
				if (old != null) UnityEngine.Object.Destroy(old);
				if (game == null || !game.HasData) continue;
				string p = game.Find("sound/" + Files[i] + ".wav");
				if (string.IsNullOrEmpty(p)) p = game.Find("sound/" + Files[i] + ".wav.opus");
				if (string.IsNullOrEmpty(p)) continue;
				try { src[i].clip = AudioLoad.Clip(p, Files[i]); found++; } catch (Exception e) { Debug.LogWarning("menu sound " + Files[i] + ": " + e.Message); }
				float f;
				vols[i] = v.TryGetValue(Files[i], out f) ? f : 0.7f;
			}
			any = found > 0;
			Label = found > 0 ? found + " of " + src.Length + " from the game" : "none";
		}

		public static void Play(Se s)
		{
			if (!any || Volume <= 0f) return;
			AudioSource a = src[(int)s];
			if (a.clip == null) return;
			a.volume = Volume * vols[(int)s];
			a.Stop();
			a.Play();
		}

		/// <summary>SEList.csv: "SE_MOVE.wav, 68, 0, 1,//SE_MOVE" -> se_move: 0.68.</summary>
		static Dictionary<string, float> Volumes(string path)
		{
			Dictionary<string, float> d = new Dictionary<string, float>();
			if (string.IsNullOrEmpty(path) || !File.Exists(path)) return d;
			foreach (string line in File.ReadAllLines(path)) {
				string[] f = line.Split(',');
				int n;
				if (f.Length < 2 || !f[0].Trim().EndsWith(".wav", StringComparison.OrdinalIgnoreCase)) continue;
				if (!int.TryParse(f[1].Trim(), out n)) continue;
				string name = f[0].Trim();
				d[name.Substring(0, name.Length - 4).ToLowerInvariant()] = n / 100f;
			}
			return d;
		}
	}
}
