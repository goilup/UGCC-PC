// Skin.cs -- skins: a folder with a skin.ini (the look's colours, sizes,
// fonts: Theme's keys) and, optionally, pictures and sounds that replace the
// built-in ones by name (notes/hit.png, menu/background.png,
// sounds/hit.wav ...; docs/skins.md).  Anything a skin leaves out keeps the
// built-in look it is based on: GC4 (Theme's own values, the default) or GC3
// (the cream pages: the skin.ini text Gc3Ini below, built in).  Skins are
// found in the Skins folder beside the game and in the player's data folder;
// the look in use can be written out as a template to start from (Export).
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

namespace Ugcc
{
	public sealed class Skin
	{
		public const string BuiltInName = "GC4 (built-in)";
		public const string Gc3Name = "GC3 (built-in)";

		public readonly string Name, Folder;              // Folder: null for a built-in look
		readonly Dictionary<string, Dictionary<string, string>> ini = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
		readonly Dictionary<string, Texture2D> images = new Dictionary<string, Texture2D>(StringComparer.OrdinalIgnoreCase);

		public static Skin Current { get; private set; }
		/// <summary>Raised after a skin is put on (the atlas, fonts and sounds already follow it).</summary>
		public static event Action Changed;

		Skin(string name, string folder, string text = null)
		{
			Name = name;
			Folder = folder;
			if (text != null) Read(text.Split('\n'));
			if (folder == null) return;
			string path = Path.Combine(folder, "skin.ini");
			if (!File.Exists(path)) return;
			string[] lines = File.ReadAllLines(path, Encoding.UTF8);
			// [General] Base = GC3 -- or no Base, as every skin made before GC4 came -- puts the GC3 look under the
			// skin's own values
			Read(lines);
			string b = Get("General", "Base");
			if (b == null || IsGc3(b)) { ini.Clear(); Read(Gc3Ini.Split('\n')); Read(lines); }
		}

		static Skin() { Current = new Skin(BuiltInName, null); }

		static bool IsGc3(string name) { return string.Equals(name.Trim(), "GC3", StringComparison.OrdinalIgnoreCase) || name == Gc3Name; }

		// ---- skin.ini ----------------------------------------------------------------------------

		void Read(string[] lines)
		{
			Dictionary<string, string> sec = null;
			foreach (string raw in lines) {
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

		/// <summary>The skins there are (the built-in looks first), by name.</summary>
		public static List<string> Available()
		{
			List<string> names = new List<string> { BuiltInName, Gc3Name };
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

		/// <summary>Put on the skin called `name`: GC4 when it is empty or not found, GC3 by its name (or "GC3").</summary>
		public static void Use(string name)
		{
			string folder = string.IsNullOrEmpty(name) || name == BuiltInName || IsGc3(name) ? null : FolderOf(name);
			if (Current != null) Current.Release();
			if (folder != null) Current = new Skin(name, folder);
			else if (!string.IsNullOrEmpty(name) && IsGc3(name)) Current = new Skin(Gc3Name, null, Gc3Ini);
			else Current = new Skin(BuiltInName, null);
			Theme.Apply(Current);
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

		/// <summary>Write the look in use as a skin to start from: skin.ini with every value (based on GC4 or
		/// GC3, whichever is on), the note pictures, the hit effects' pictures, the hit sounds and a
		/// README.  Returns the folder.</summary>
		public static string Export(string name)
		{
			string dir = Path.Combine(Roots[1], name);
			try {
				Directory.CreateDirectory(Roots[0]);
				dir = Path.Combine(Roots[0], name);                    // beside the game when it can be written there
			} catch (Exception) { }
			Directory.CreateDirectory(dir);
			Theme.WriteIni(Path.Combine(dir, "skin.ini"), name, "you", IsGc3(Theme.Look) ? "GC3" : "GC4");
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
skin does not set keeps the built-in look it is based on ([General] Base:
GC4 or GC3; GC3 when it has none): delete what you do not change.  The folder's name is the
skin's name.

skin.ini
  Every colour, size and font by name, under [Menu], [Hud], [Notes],
  [Fonts] and [Sounds], each with a comment saying what it colours.
  Colours are RRGGBB or RRGGBBAA in hex (AA is the opacity, FF solid).
  [Menu] Look picks the layout: GC4 or GC3.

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

  menu/background.png    the menus' page (in place of the drawn one)
  menu/logo.png          the title screen's name (in place of UGCC)
  menu/navigator.png     a character standing at the bottom right of the menus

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

		/// <summary>The GC3 look: UGCC's first look, after GROOVE COASTER 3's cream pages, as a skin.ini's
		/// [Menu] (every key; the other sections are GC4's, which are the same).</summary>
		public const string Gc3Ini =
			"[General]\n" +
			"Name = GC3\n" +
			"[Menu]\n" +
			"Look = GC3\n" +
			"PageTop = FCF7F2\n" +
			"PageMiddle = FCF2EC\n" +
			"PageBottom = FCEDE6\n" +
			"Wash = FCF7F2\n" +
			"Globe = 00000000\n" +
			"PagePanes = FFBFCC1A\n" +
			"PagePaneEdges = F28C9E1A\n" +
			"PageStripes = F79EA84C\n" +
			"TopBarTop = ED2954\n" +
			"TopBarBottom = F78C9E\n" +
			"TopBarLines = FFFFFF80\n" +
			"TopBarText = FFFFFF\n" +
			"HeaderLeft = ED2954\n" +
			"HeaderMiddle = F78C9E\n" +
			"HeaderRight = FCDBE0\n" +
			"HeaderLines = ED4066CC\n" +
			"HeaderText = FFFFFF\n" +
			"PillTop = FFF7F5\n" +
			"PillBottom = FFE6E6\n" +
			"PillText = 735966\n" +
			"Text = 382B30\n" +
			"TextDim = 73616B\n" +
			"TextShadow = 401A1F8C\n" +
			"TitleRim = 8C1A33E6\n" +
			"Accent = FF9E33\n" +
			"Chevron = FF9E33\n" +
			"Flash = FFFFFFD9\n" +
			"Error = D91A33\n" +
			"HelpTop = FFFFFFEB\n" +
			"HelpBottom = FFE6EDEB\n" +
			"HelpFrame = E699BFE6\n" +
			"SayBand = FFFFFFEB\n" +
			"HelpText = 382B30\n" +
			"HelpTextDim = 73616B\n" +
			"Difficulty1 = 59E6D9\n" +
			"Difficulty2 = FAE059\n" +
			"Difficulty3 = F25980\n" +
			"Difficulty4 = C7C7D1\n" +
			"PanelTop = 4C454CF0\n" +
			"PanelBottom = 332E33F0\n" +
			"PanelFrame = E64C73CC\n" +
			"PanelLabel = E0E0ED\n" +
			"PanelText = FFFFFF\n" +
			"JacketFrame = 596680\n" +
			"NewRecord = FFD933\n" +
			"BadgeTop = 4C474C\n" +
			"BadgeBottom = 2E292E\n" +
			"BadgeFrame = BFB280CC\n" +
			"Rank = FFED33\n" +
			"RankRim = 594000\n" +
			"PerfectTop = FF8CCC\n" +
			"PerfectBottom = BF73FF\n" +
			"FullChainTop = 73F28C\n" +
			"FullChainBottom = 33B280\n" +
			"NoMissTop = FFBF4C\n" +
			"NoMissBottom = F28033\n" +
			"ClearTop = 80CCFF\n" +
			"ClearBottom = 4C8CF2\n" +
			"FailedTop = 8C8C99\n" +
			"FailedBottom = 666673\n" +
			"BadgeText = FFFFFF\n" +
			"StampTop = FFFFFF\n" +
			"StampBottom = FFE08C\n" +
			"StampRim = ED2954\n" +
			"TabOnTop = FFDB73\n" +
			"TabOnBottom = FF9E33\n" +
			"TabOnText = 733300\n" +
			"TabOffTop = DBD4D1\n" +
			"TabOffBottom = BDB5B5\n" +
			"TabOffText = 4C474C\n" +
			"TabFrame = 00000000\n" +
			"SearchBack = FFFFFFF2\n" +
			"SearchFrame = D999B2\n" +
			"SearchIcon = B2738C\n" +
			"RowLeft = F58094\n" +
			"RowRight = FCCCD4\n" +
			"RowFrame = E64066\n" +
			"RowOnLeft = FFA833\n" +
			"RowOnRight = FFDB80\n" +
			"RowOnFrame = F2661A\n" +
			"RowGlow = FFBF338C\n" +
			"RowText = FFFFFF\n" +
			"RowTextRim = 731A2EE6\n" +
			"FolderLeft = 8CCCFAF2\n" +
			"FolderRight = BFE6FF59\n" +
			"FolderFrame = 00000000\n" +
			"FolderText = FFFFFF\n" +
			"FolderTextRim = 3373BFCC\n" +
			"RandomLeft = B273F2\n" +
			"RandomRight = F2BFFF\n" +
			"Favourite = FFD91A\n" +
			"CardTop = FFB84CF5\n" +
			"CardBottom = FFE08CF5\n" +
			"CardFrame = F26633\n" +
			"CardTitle = FFFFFF\n" +
			"CardTitleRim = 8C400DE6\n" +
			"CardText = 4C2E1A\n" +
			"CardTextDim = 734726\n" +
			"JacketBack = 4C4752\n" +
			"GrooveBand = 383338EB\n" +
			"GrooveLines = ED4C73CC\n" +
			"GrooveText = FF6B8C\n" +
			"GrooveRim = FFE6F2\n" +
			"HowToPage = FCF5EB\n" +
			"HowToEdge = F27385\n" +
			"HowToBanner = ED335C\n" +
			"HowToTitle = FFFFFF\n" +
			"HowToTileTop = 40333B\n" +
			"HowToTileBottom = 30262B\n" +
			"HowToTileFrame = ED406B\n" +
			"HowToRail = 33A6F2\n" +
			"HowToTipLeft = 1F4080F2\n" +
			"HowToTipRight = 59596BF2\n" +
			"HowToTipText = FFFFFF\n" +
			"TitleRail = 2EBFD9D9\n" +
			"TitleSubtitle = 8C596B\n" +
			"TitlePress = ED335C\n" +
			"ControlLeft = 339EF2\n" +
			"ControlRight = ED4C80\n";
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
