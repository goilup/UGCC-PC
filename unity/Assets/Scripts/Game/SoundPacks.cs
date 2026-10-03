// SoundPacks.cs -- hit sound packs: a folder of sounds anyone can make, picked
// on SELECT MODE's SOUND tab (with its icon) like the games' own sets.
//
//   SoundPacks/<folder>/pack.ini     [General] Name = ..., Author = ...  (the folder's
//                                    name when there is no Name)
//                       icon.png     its icon in the list (any size, square; UGCC
//                                    draws a badge when there is none)
//                       hit.wav ...  the marks' sounds, the names of a skin's sounds/
//                                    (SynthHits.FileNames: hit critical slide dual_slide
//                                    adlib beat hold slide_hold dual_hold scratch) --
//                                    rendered into a track that plays with the music
//                                    (and the arcade's hit track), muted by a miss
//                       tap_left.wav, tap_right.wav   a press that hits no mark
//                                    (the games' free taps)
// Any sound left out is UGCC's own.  WAV: 8/16/24/32-bit or float, any rate.
// Packs are looked for in SoundPacks/ beside UGCC-PC.exe and in its data folder.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

namespace Ugcc
{
	public sealed class SoundPack
	{
		public string Name, Author, Folder;
		Texture2D icon;
		bool iconTried;

		/// <summary>Its icon (icon.png), or null.</summary>
		public Texture2D Icon
		{
			get {
				if (iconTried) return icon;
				iconTried = true;
				string p = Path.Combine(Folder, "icon.png");
				if (!File.Exists(p)) return null;
				try {
					icon = new Texture2D(2, 2, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear };
					if (!icon.LoadImage(File.ReadAllBytes(p), true)) { UnityEngine.Object.Destroy(icon); icon = null; }
				} catch (Exception e) {
					Debug.LogWarning("sound pack " + Name + ": icon.png: " + e.Message);
					icon = null;
				}
				return icon;
			}
		}

		/// <summary>One of its sounds as mono samples at `rate`, or null when it has none.</summary>
		public float[] Sound(string file, int rate)
		{
			string p = Path.Combine(Folder, file);
			if (!File.Exists(p)) return null;
			try {
				return Wav.Read(File.ReadAllBytes(p), rate);
			} catch (Exception e) {
				Debug.LogWarning("sound pack " + Name + ": " + file + ": " + e.Message);
				return null;
			}
		}

		// ---- the packs there are ---------------------------------------------------------------------

		public static string[] Roots
		{
			get {
				return new[] {
					Path.GetFullPath(Path.Combine(Application.dataPath, "..", "SoundPacks")),
					Path.Combine(Application.persistentDataPath, "SoundPacks")
				};
			}
		}

		static List<SoundPack> all;

		/// <summary>The packs (read once; Refresh after one is written).</summary>
		public static List<SoundPack> All()
		{
			if (all != null) return all;
			all = new List<SoundPack>();
			HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			foreach (string root in Roots) {
				if (!Directory.Exists(root)) continue;
				string[] dirs;
				try { dirs = Directory.GetDirectories(root); } catch (Exception) { continue; }
				Array.Sort(dirs, StringComparer.OrdinalIgnoreCase);
				foreach (string d in dirs) {
					if (!File.Exists(Path.Combine(d, "pack.ini"))) continue;
					SoundPack p = Read(d);
					if (seen.Add(p.Name)) all.Add(p);
				}
			}
			return all;
		}

		public static void Refresh()
		{
			if (all != null) foreach (SoundPack p in all) if (p.icon != null) UnityEngine.Object.Destroy(p.icon);
			all = null;
		}

		public static SoundPack Find(string name)
		{
			if (string.IsNullOrEmpty(name)) return null;
			foreach (SoundPack p in All()) if (string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)) return p;
			return null;
		}

		static SoundPack Read(string dir)
		{
			SoundPack p = new SoundPack { Folder = dir, Name = Path.GetFileName(dir), Author = "" };
			try {
				foreach (string raw in File.ReadAllLines(Path.Combine(dir, "pack.ini"))) {
					string line = raw.Trim();
					int c = line.IndexOf(" ;", StringComparison.Ordinal);
					if (c >= 0) line = line.Substring(0, c).Trim();
					if (line.Length == 0 || line[0] == ';' || line[0] == '#' || line[0] == '[') continue;
					int eq = line.IndexOf('=');
					if (eq <= 0) continue;
					string k = line.Substring(0, eq).Trim(), v = line.Substring(eq + 1).Trim();
					if (k.Equals("Name", StringComparison.OrdinalIgnoreCase) && v.Length > 0) p.Name = v;
					else if (k.Equals("Author", StringComparison.OrdinalIgnoreCase)) p.Author = v;
				}
			} catch (Exception e) {
				Debug.LogWarning("sound pack " + dir + ": " + e.Message);
			}
			return p;
		}

		// ---- a template ------------------------------------------------------------------------------

		/// <summary>UGCC's own sounds written out as a pack called `name` (beside the game when it can be
		/// written there): pack.ini, icon.png, the sounds and a README.  Returns its folder.</summary>
		public static string Export(string name)
		{
			string dir = Path.Combine(Roots[1], name);
			try {
				Directory.CreateDirectory(Roots[0]);
				dir = Path.Combine(Roots[0], name);
			} catch (Exception) { }
			Directory.CreateDirectory(dir);
			File.WriteAllText(Path.Combine(dir, "pack.ini"), "[General]\nName = " + name + "\nAuthor = you\n", new UTF8Encoding(false));
			SynthHits.Export(dir);                         // the voices and the free taps
			Texture2D t = Icons.RenderSoundIcon();
			File.WriteAllBytes(Path.Combine(dir, "icon.png"), t.EncodeToPNG());
			UnityEngine.Object.Destroy(t);
			File.WriteAllText(Path.Combine(dir, "README.txt"), Readme, new UTF8Encoding(false));
			Refresh();
			return dir;
		}

		const string Readme =
@"UGCC sound pack
===============

A sound pack is this folder.  Put it in the SoundPacks folder beside
UGCC-PC.exe (Options -> Audio -> Open the sound packs folder) and pick it on
SELECT MODE's SOUND tab, or under Options -> Audio -> Hit sounds.

pack.ini     Name = what the list shows (else the folder's name)
             Author = you
icon.png     the pack's icon in the list (square, any size; transparency
             is fine).  Without one UGCC draws a badge.

The sounds (WAV: 8/16/24/32-bit or float, any rate, mono or stereo).  Leave
out any you do not want to change: UGCC's own plays for it.

  hit.wav          a HIT              critical.wav     a CRITICAL
  slide.wav        a SLIDE            dual_slide.wav   a DUAL SLIDE
  adlib.wav        an AD-LIB (only when it is hit)
  beat.wav         each tick of a BEAT run
  hold.wav         a HOLD's run       slide_hold.wav   a SLIDE HOLD's run
  dual_hold.wav    a DUAL HOLD's run  scratch.wav      a SCRATCH's run
  tap_left.wav     a left press that hits no mark (a free tap)
  tap_right.wav    a right press that hits no mark

The marks' sounds are put together into one track with the music, at the
marks' own times (so they are never late), and a miss mutes it until the
next hit -- as the arcade's hit track, which plays with them on the
arcade's data.  The runs' sounds loop for as long as the mark lasts.  The
taps sound when a press hits nothing (not within 200 ms of a judgement,
nor after a MISS until the next hit), as the games' tap sounds.
";
	}
}
