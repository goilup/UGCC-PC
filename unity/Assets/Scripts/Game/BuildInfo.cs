// BuildInfo.cs -- which build this is, for bug reports (docs/releasing.md):
// the version (VERSION at the repository's root), the commit it was built from
// and the day, as Assets/Editor/BuildTools.cs stamps them into the player's
// StreamingAssets/build.txt ("key=value" lines).  The title screen shows it
// all, every screen's header the version, and Player.log starts with it.
// In the editor (no stamp) it reads VERSION and says so.
using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace Ugcc
{
	public static class BuildInfo
	{
		/// <summary>"0.1.0" ("?" when unknown).</summary>
		public static readonly string Version = "?";
		/// <summary>The commit's short hash ("" when unknown).</summary>
		public static readonly string Commit = "";
		/// <summary>Built from a working tree with changes not yet committed.</summary>
		public static readonly bool Dirty;
		/// <summary>The day it was built ("2026-10-02"; "" in the editor).</summary>
		public static readonly string Built = "";

		public const string FileName = "build.txt";

		static BuildInfo()
		{
			Dictionary<string, string> kv = new Dictionary<string, string>();
			try {
				string p = Path.Combine(Application.streamingAssetsPath, FileName);
				if (File.Exists(p))
					foreach (string line in File.ReadAllLines(p)) {
						int eq = line.IndexOf('=');
						if (eq > 0) kv[line.Substring(0, eq).Trim()] = line.Substring(eq + 1).Trim();
					}
				else if (Application.isEditor) {
					string v = Path.Combine(Application.dataPath, "..", "..", "VERSION");
					if (File.Exists(v)) kv["version"] = File.ReadAllText(v).Trim();
				}
			} catch (Exception e) {
				Debug.LogWarning("build info: " + e.Message);
			}
			string s;
			if (kv.TryGetValue("version", out s) && s.Length > 0) Version = s;
			if (kv.TryGetValue("commit", out s)) Commit = s;
			if (kv.TryGetValue("dirty", out s)) Dirty = s == "1";
			if (kv.TryGetValue("built", out s)) Built = s;
		}

		/// <summary>"v0.1.0" (the headers).</summary>
		public static string Short { get { return "v" + Version; } }

		/// <summary>"UGCC-PC v0.1.0 (80a1a7d, 2026-10-02)" -- what a bug report quotes.</summary>
		public static string Full
		{
			get {
				if (Commit.Length == 0) return "UGCC-PC v" + Version + (Application.isEditor ? " (editor)" : "");
				return "UGCC-PC v" + Version + " (" + Commit + (Dirty ? " + changes" : "") + (Built.Length > 0 ? ", " + Built : "") + ")";
			}
		}
	}
}
