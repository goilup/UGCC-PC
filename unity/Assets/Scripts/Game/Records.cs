// Records.cs -- the player's records, kept as JSON beside the settings
// (records.json): per chart the best score, the best max chain, the best
// clear kind and the play count, and per song whether it is a favourite.
// Keys name the game kind and the song's short name ("arcade/merrily#3"),
// so the records stay with a song however the game folder is laid out.
using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using Ugcc.Core;

namespace Ugcc
{
	/// <summary>The best clear a chart has had: the arcade's badges, lowest to highest.</summary>
	public enum Clear { None = 0, Failed = 1, Cleared = 2, NoMiss = 3, FullChain = 4, Perfect = 5 }

	[Serializable]
	public sealed class ChartRecord
	{
		public string key;
		public int score;           // the best total
		public int maxChain;        // the best max chain
		public int clear;           // the best Clear
		public int plays;
		public long lastPlayed;     // unix seconds
	}

	[Serializable]
	public sealed class Records
	{
		public List<ChartRecord> charts = new List<ChartRecord>();
		public List<string> favorites = new List<string>();
		public string playerName = "PLAYER";

		[NonSerialized] Dictionary<string, ChartRecord> byKey;
		[NonSerialized] HashSet<string> favSet;
		[NonSerialized] public bool Persist = true;

		static string FilePath { get { return Path.Combine(Application.persistentDataPath, "records.json"); } }

		public static Records Load()
		{
			Records r = null;
			try {
				if (File.Exists(FilePath)) r = JsonUtility.FromJson<Records>(File.ReadAllText(FilePath));
			} catch (Exception e) {
				Debug.LogWarning("records: " + e.Message);
			}
			if (r == null) r = new Records();
			r.Index();
			return r;
		}

		void Index()
		{
			byKey = new Dictionary<string, ChartRecord>();
			foreach (ChartRecord c in charts) if (c != null && !string.IsNullOrEmpty(c.key)) byKey[c.key] = c;
			favSet = new HashSet<string>(favorites);
			if (string.IsNullOrEmpty(playerName)) playerName = "PLAYER";
		}

		public void Save()
		{
			if (!Persist) return;
			try {
				favorites = new List<string>(favSet);
				File.WriteAllText(FilePath, JsonUtility.ToJson(this, false));
			} catch (Exception e) {
				Debug.LogWarning("records: " + e.Message);
			}
		}

		public static string SongKey(Game g, Song s)
		{
			if (s.IsCustom) return "custom/" + s.Short;               // the same song whichever game it is played with
			return (g.Info.Kind == GameKind.WaiWaiParty ? "wwp/" : "arcade/") + s.Short;
		}

		public static string ChartKey(Game g, Song s, int slot) { return SongKey(g, s) + "#" + slot; }

		/// <summary>The chart's record, or null if it was never played.</summary>
		public ChartRecord Get(Game g, Song s, int slot)
		{
			ChartRecord c;
			return byKey.TryGetValue(ChartKey(g, s, slot), out c) ? c : null;
		}

		/// <summary>The song's plays over all its charts.</summary>
		public int Plays(Game g, Song s)
		{
			int n = 0;
			for (int slot = 0; slot < Ugcc.Core.SongInfo.Slots; slot++) {
				ChartRecord c = Get(g, s, slot);
				if (c != null) n += c.plays;
			}
			return n;
		}

		/// <summary>The mean best score over the song's charts (unplayed charts count 0).</summary>
		public float MeanScore(Game g, Song s)
		{
			int n = 0;
			float sum = 0f;
			for (int slot = 0; slot < Ugcc.Core.SongInfo.Slots; slot++) {
				if (!s.Info.HasChart(slot)) continue;
				ChartRecord c = Get(g, s, slot);
				sum += c != null ? c.score : 0;
				n++;
			}
			return n > 0 ? sum / n : 0f;
		}

		public long LastPlayed(Game g, Song s)
		{
			long t = 0;
			for (int slot = 0; slot < Ugcc.Core.SongInfo.Slots; slot++) {
				ChartRecord c = Get(g, s, slot);
				if (c != null && c.lastPlayed > t) t = c.lastPlayed;
			}
			return t;
		}

		public bool IsFavorite(Game g, Song s) { return favSet.Contains(SongKey(g, s)); }

		public void ToggleFavorite(Game g, Song s)
		{
			string k = SongKey(g, s);
			if (!favSet.Remove(k)) favSet.Add(k);
			Save();
		}

		public static Clear ClearOf(Result r)
		{
			return r.Perfect != 0 ? Clear.Perfect : r.FullChain != 0 ? Clear.FullChain : r.NoMiss != 0 ? Clear.NoMiss : r.Cleared != 0 ? Clear.Cleared : Clear.Failed;
		}

		/// <summary>Enter a finished play; returns true when its score is a new best.</summary>
		public bool Add(Game g, Song s, int slot, Result r)
		{
			string k = ChartKey(g, s, slot);
			ChartRecord c;
			if (!byKey.TryGetValue(k, out c)) {
				c = new ChartRecord { key = k };
				byKey[k] = c;
				charts.Add(c);
			}
			int total = Mathf.RoundToInt(r.Total);
			bool best = total > c.score || c.plays == 0;
			c.score = Math.Max(c.score, total);
			c.maxChain = Math.Max(c.maxChain, r.MaxChain);
			c.clear = Math.Max(c.clear, (int)ClearOf(r));
			c.plays++;
			c.lastPlayed = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
			Save();
			return best;
		}

		/// <summary>The rank of a score: the core's thresholds (score.h), the arcade's letters.</summary>
		public static string Rank(int score)
		{
			if (score >= 990000) return "S++";
			if (score >= 950000) return "S+";
			if (score >= 900000) return "S";
			if (score >= 800000) return "A";
			if (score >= 700000) return "B";
			if (score >= 500000) return "C";
			if (score >= 300000) return "D";
			return "E";
		}

		public static string ClearName(Clear c)
		{
			switch (c) {
			case Clear.Perfect: return "PERFECT";
			case Clear.FullChain: return "FULL CHAIN";
			case Clear.NoMiss: return "NO MISS";
			case Clear.Cleared: return "CLEAR";
			case Clear.Failed: return "FAILED";
			default: return "";
			}
		}
	}
}
