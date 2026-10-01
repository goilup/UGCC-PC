// Skin.cs -- skins: a folder with a skin.ini (the look's colours, sizes,
// fonts: Theme's keys) and, optionally, pictures and sounds that replace the
// built-in ones by name (notes/hit.png, menu/background.png,
// sounds/hit.wav ...; docs/skins.md).  Anything a skin leaves out keeps the
// built-in look.  Skins are found in the Skins folder beside the game and in
// the player's data folder; the built-in look can be written out as a
// template to start from (Export).
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

namespace Ugcc
{
	public sealed class Skin
	{
		public const string BuiltInName = "UGCC (built-in)";

		public readonly string Name, Folder;              // Folder: null for the built-in look
		readonly Dictionary<string, Dictionary<string, string>> ini = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
		readonly Dictionary<string, Texture2D> images = new Dictionary<string, Texture2D>(StringComparer.OrdinalIgnoreCase);

		public static Skin Current { get; private set; }
		/// <summary>Raised after a skin is put on (the atlas, fonts and sounds already follow it).</summary>
		public static event Action Changed;

		Skin(string name, string folder)
		{
			Name = name;
			Folder = folder;
			if (folder != null) Read(Path.Combine(folder, "skin.ini"));
		}

		static Skin() { Current = new Skin(BuiltInName, null); }

		// ---- skin.ini ----------------------------------------------------------------------------

		void Read(string path)
		{
			if (!File.Exists(path)) return;
			Dictionary<string, string> sec = null;
			foreach (string raw in File.ReadAllLines(path, Encoding.UTF8)) {
				string line = raw.Trim();
				if (line.Length == 0 || line[0] == ';' || line[0] == '#' || line.StartsWith("//")) continue;
				if (line[0] == '[' && line.EndsWith("]")) {
					string n = line.Substring(1, line.Length - 2).Trim();
					if (!ini.TryGetValue(n, out sec)) ini[n] = sec = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
					continue;
				}
				int eq = line.IndexOf('=');
				if (eq <= 0 || sec == null) continue;
				string v = line.Substring(eq + 1);
				int c = v.IndexOf(" ;");                            // a comment after the value
				if (c >= 0) v = v.Substring(0, c);
				sec[line.Substring(0, eq).Trim()] = v.Trim();
			}
		}

		/// <summary>A value of skin.ini, or null.</summary>
		public string Get(string section, string key)
		{
			Dictionary<string, string> s;
			string v;
			return ini.TryGetValue(section, out s) && s.TryGetValue(key, out v) && v.Length > 0 ? v : null;
		}

		// ---- pictures and sounds ------------------------------------------------------------------

		string FileOf(string rel)
		{
			if (Folder == null) return null;
			string p = Path.Combine(Folder, rel.Replace('/', Path.DirectorySeparatorChar));
			return File.Exists(p) ? p : null;
		}

		/// <summary>The skin's picture (PNG or JPG) at `rel`, readable, or null when it has none.</summary>
		public Texture2D Image(string rel)
		{
			Texture2D t;
			if (images.TryGetValue(rel, out t)) return t;
			string p = FileOf(rel);
			t = null;
			if (p != null) {
				try {
					t = new Texture2D(2, 2, TextureFormat.RGBA32, true) { name = "skin " + rel, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear };
					if (!t.LoadImage(File.ReadAllBytes(p), false)) { UnityEngine.Object.Destroy(t); t = null; }
				} catch (Exception e) {
					Debug.LogWarning("skin " + Name + ": " + rel + ": " + e.Message);
					t = null;
				}
			}
			images[rel] = t;
			return t;
		}

		/// <summary>The skin's sound (WAV: 8/16/24/32-bit PCM or 32-bit float, any rate, mono or
		/// stereo) at `rel` as mono samples at `rate`, or null when it has none.</summary>
		public float[] Sound(string rel, int rate)
		{
			string p = FileOf(rel);
			if (p == null) return null;
			try {
				return Wav.Read(File.ReadAllBytes(p), rate);
			} catch (Exception e) {
				Debug.LogWarning("skin " + Name + ": " + rel + ": " + e.Message);
				return null;
			}
		}

		// ---- where skins are, and putting one on -----------------------------------------------------

		/// <summary>The folders skins are looked for in: Skins beside the game, and in the player's data folder.</summary>
		public static string[] Roots
		{
			get {
				return new[] {
					Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Skins")),
					Path.Combine(Application.persistentDataPath, "Skins")
				};
			}
		}

		/// <summary>The skins there are (the built-in look first), by name.</summary>
		public static List<string> Available()
		{
			List<string> names = new List<string> { BuiltInName };
			foreach (string root in Roots) {
				if (!Directory.Exists(root)) continue;
				foreach (string d in Directory.GetDirectories(root))
					if (File.Exists(Path.Combine(d, "skin.ini")) && !names.Contains(Path.GetFileName(d))) names.Add(Path.GetFileName(d));
			}
			return names;
		}

		static string FolderOf(string name)
		{
			foreach (string root in Roots) {
				string d = Path.Combine(root, name);
				if (File.Exists(Path.Combine(d, "skin.ini"))) return d;
			}
			return null;
		}

		/// <summary>Put on the skin called `name` (the built-in look when it is empty or not found).</summary>
		public static void Use(string name)
		{
			string folder = string.IsNullOrEmpty(name) || name == BuiltInName ? null : FolderOf(name);
			if (Current != null) Current.Release();
			Current = folder != null ? new Skin(name, folder) : new Skin(BuiltInName, null);
			Theme.Apply(Current.Folder != null ? Current : null);
			NoteArt.Refresh();
			SynthHits.Reset();
			Ui.Reset();
			if (Changed != null) Changed();
		}

		void Release()
		{
			foreach (Texture2D t in images.Values) if (t != null) UnityEngine.Object.Destroy(t);
			images.Clear();
		}

		/// <summary>Write the built-in look as a skin to start from: skin.ini with every value, the
		/// note pictures, the hit effects' pictures, the hit sounds and a README.  Returns the folder.</summary>
		public static string Export(string name)
		{
			string dir = Path.Combine(Roots[1], name);
			try {
				Directory.CreateDirectory(Roots[0]);
				dir = Path.Combine(Roots[0], name);                    // beside the game when it can be written there
			} catch (Exception) { }
			Directory.CreateDirectory(dir);
			Theme.WriteIni(Path.Combine(dir, "skin.ini"), name, "you");
			NoteArt.Export(Path.Combine(dir, "notes"));
			SynthHits.Export(Path.Combine(dir, "sounds"));
			FxArt.Export(Path.Combine(dir, "effects"));
			Directory.CreateDirectory(Path.Combine(dir, "menu"));
			File.WriteAllText(Path.Combine(dir, "README.txt"), Readme, new UTF8Encoding(false));
			return dir;
		}

		const string Readme =
@"UGCC skin
=========

A skin is this folder: skin.ini and, if you like, pictures and sounds.  Put
it in the Skins folder beside UGCC-PC.exe (Options -> Display -> Open the
skins folder) and choose it in Options -> Display -> Skin.  Anything the
skin does not set keeps UGCC's built-in look: delete what you do not change.
The folder's name is the skin's name.

skin.ini
  Every colour, size and font by name, under [Menu], [Hud], [Notes],
  [Fonts] and [Sounds], each with a comment saying what it colours.
  Colours are RRGGBB or RRGGBBAA in hex (AA is the opacity, FF solid).

Pictures (PNG with transparency; any size, square ones for the marks)
  notes/hit.png          a HIT mark        notes/critical.png     CRITICAL
  notes/slide.png        SLIDE             notes/slide_hold.png   SLIDE HOLD
  notes/hold.png         HOLD              notes/dual_hold.png    DUAL HOLD
  notes/scratch.png      SCRATCH           notes/end.png          a HOLD's / SCRATCH's end
  notes/beat.png         BEAT              notes/multi.png        a multi-hit
  notes/chevron.png      one arrow of a slide (pointing right)
  notes/ring.png         the approach ring and rings
  notes/glow.png         soft glows        notes/rider.png        the rider
  notes/disc.png         discs             notes/crosshair.png    crosshairs
  The marks are coloured by their [Notes] colour: draw them in white and
  greys to have it applied, or set that colour to FFFFFF to keep yours.
  The pictures written here are the built-in ones: edit them or draw anew.

  menu/background.png    the menus' page (in place of the pink page)
  menu/logo.png          the title screen's name (in place of UGCC)

Hit effects (used when Options -> Display -> Hit effects is set to the
skin's; each a strip of 4 frames side by side, left to right, square
frames, drawn in their own colours).  Which effect a mark plays, and
whether it plays one at all, is the chart's choice.
  effects/rings.png      the burst most marks ask for
  effects/big_rings.png  the big burst (mostly CRITICALs)
  effects/gear.png       another burst      effects/dots.png       a small burst
                         (the ""cascades"" of copies use these four)
  effects/hold_spark.png the sparkles a held HOLD throws back
  effects/scratch_spark.png  a SCRATCH's    effects/beat_spark.png a BEAT's
  effects/streak.png     a streak a few charts ask for
  effects/miss.png       the grey puff where a mark was missed
  effects/flare_great.png, flare_cool.png, flare_good.png, flare_miss.png
                         the flare at the rider on each judgement (one picture each)

Sounds (WAV: 8/16/24/32-bit or float, any rate; stereo is mixed to mono)
  sounds/hit.wav         a HIT             sounds/critical.wav    a CRITICAL
  sounds/slide.wav       a SLIDE           sounds/dual_slide.wav  a DUAL SLIDE
  sounds/adlib.wav       an AD-LIB (only when it is hit)
  sounds/beat.wav        each tick of a BEAT run
  sounds/hold.wav        a HOLD's run      sounds/slide_hold.wav  a SLIDE HOLD's
  sounds/dual_hold.wav   a DUAL HOLD's     sounds/scratch.wav     a SCRATCH's
  (the runs' sounds are looped for as long as the mark is held)
  They are used when Options -> Audio -> Hit sounds is set to the skin's.
";
	}

	/// <summary>A minimal WAV reader: PCM 8/16/24/32-bit and float 32, to mono at a given rate.</summary>
	public static class Wav
	{
		public static float[] Read(byte[] b, int rate)
		{
			if (b.Length < 44 || Encoding.ASCII.GetString(b, 0, 4) != "RIFF" || Encoding.ASCII.GetString(b, 8, 4) != "WAVE") throw new Exception("not a WAV file");
			int fmt = 0, ch = 0, src = 0, bits = 0, p = 12;
			while (p + 8 <= b.Length) {
				string id = Encoding.ASCII.GetString(b, p, 4);
				int size = BitConverter.ToInt32(b, p + 4);
				int body = p + 8;
				if (id == "fmt ") {
					fmt = BitConverter.ToUInt16(b, body);
					ch = BitConverter.ToUInt16(b, body + 2);
					src = BitConverter.ToInt32(b, body + 4);
					bits = BitConverter.ToUInt16(b, body + 14);
					if (fmt == 0xFFFE && size >= 26) fmt = BitConverter.ToUInt16(b, body + 24);   // WAVE_FORMAT_EXTENSIBLE: the sub-format
				} else if (id == "data") {
					if (ch < 1 || src < 1 || bits < 8) throw new Exception("no format before the data");
					int bps = bits / 8, frames = Math.Min(size, b.Length - body) / (bps * ch);
					float[] mono = new float[frames];
					for (int i = 0; i < frames; i++) {
						float sum = 0f;
						for (int c = 0; c < ch; c++) {
							int o = body + (i * ch + c) * bps;
							float x;
							if (fmt == 3 && bits == 32) x = BitConverter.ToSingle(b, o);
							else if (bits == 8) x = (b[o] - 128) / 128f;
							else if (bits == 16) x = BitConverter.ToInt16(b, o) / 32768f;
							else if (bits == 24) x = ((b[o] | (b[o + 1] << 8) | ((sbyte)b[o + 2] << 16))) / 8388608f;
							else if (bits == 32) x = BitConverter.ToInt32(b, o) / 2147483648f;
							else throw new Exception(bits + "-bit samples");
							sum += x;
						}
						mono[i] = sum / ch;
					}
					return Resample(mono, src, rate);
				}
				p = body + size + (size & 1);
			}
			throw new Exception("no data");
		}

		static float[] Resample(float[] x, int from, int to)
		{
			if (from == to || x.Length == 0) return x;
			int n = (int)((long)x.Length * to / from);
			float[] y = new float[n];
			for (int i = 0; i < n; i++) {
				double s = (double)i * from / to;
				int k = (int)s;
				float f = (float)(s - k);
				y[i] = k + 1 < x.Length ? x[k] + (x[k + 1] - x[k]) * f : x[x.Length - 1];
			}
			return y;
		}

		/// <summary>Mono samples as a 16-bit WAV file.</summary>
		public static void Write(string path, float[] d, int rate)
		{
			using (BinaryWriter w = new BinaryWriter(File.Create(path))) {
				int bytes = d.Length * 2;
				w.Write(Encoding.ASCII.GetBytes("RIFF")); w.Write(36 + bytes); w.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
				w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(rate); w.Write(rate * 2);
				w.Write((short)2); w.Write((short)16); w.Write(Encoding.ASCII.GetBytes("data")); w.Write(bytes);
				foreach (float x in d) w.Write((short)Mathf.Clamp(Mathf.RoundToInt(x * 32767f), -32768, 32767));
			}
		}
	}
}
