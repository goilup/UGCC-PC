// Theme.cs -- every colour, size, font and switch of UGCC's look, by name.
// The fields hold the built-in look (GC4); a skin's skin.ini overrides any of
// them ([Section] Key = value, docs/skins.md) -- the GC3 look is such a skin,
// built in (Skin.cs) -- and Theme.WriteIni writes them all out, with their
// descriptions, as a template.  To add a skinnable value, declare it here
// with a [Key], use the field, and give the GC3 skin its value too: the skin
// loader and the template writer find the keys by reflection.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using UnityEngine;

namespace Ugcc
{
	[AttributeUsage(AttributeTargets.Field)]
	public sealed class KeyAttribute : Attribute
	{
		public readonly string Section, Note;
		public KeyAttribute(string section, string note) { Section = section; Note = note; }
	}

	public static class Theme
	{
		static Color C(float r, float g, float b, float a = 1f) { return new Color(r, g, b, a); }

		/// <summary>A colour as skin.ini writes it: RRGGBB or RRGGBBAA.</summary>
		static Color H(string hex) { Color c; if (!ParseColor(hex, out c)) throw new ArgumentException("not a colour: " + hex); return c; }

		/// <summary>`c` with its alpha scaled by `a` (the look's colours used fainter).</summary>
		public static Color A(Color c, float a) { c.a *= a; return c; }

		// ---- [Menu]: the pages (select music, select mode, how to play, result, title) ------------
		// The built-in values are the GC4 look; the GC3 look is the skin Skin.Gc3 (Skin.cs), which sets
		// every key of this section.  A key marked (GC4) or (GC3) is drawn by that look only.

		[Key("Menu", "the look's layout: GC4 (purple pages, the chosen song opened up in the list) or GC3 (cream pages, the song's card beside the list)")]
		public static string Look = "GC4";

		[Key("Menu", "the page's gradient, top")] public static Color PageTop = H("5B3FC0");
		[Key("Menu", "the page's gradient, middle")] public static Color PageMiddle = H("A866BE");
		[Key("Menu", "the page's gradient, bottom")] public static Color PageBottom = H("F093B8");
		[Key("Menu", "the colour a page comes up out of (and fades into)")] public static Color Wash = H("FFF8FC");
		[Key("Menu", "the wireframe globe turning behind the page (00000000: none)")] public static Color Globe = H("FFF0FF6B");
		[Key("Menu", "the faint panes drifting across the page (00000000: none)")] public static Color PagePanes = H("FFBFCC00");
		[Key("Menu", "their edges")] public static Color PagePaneEdges = H("F28C9E00");
		[Key("Menu", "the stripes across the page's top and bottom")] public static Color PageStripes = H("FFA6E080");
		[Key("Menu", "(GC4) the bar across the very top, top")] public static Color TopBarTop = H("4419C2");
		[Key("Menu", "(GC4) the top bar, bottom")] public static Color TopBarBottom = H("6E45E6");
		[Key("Menu", "(GC4) the lines along the top bar")] public static Color TopBarLines = H("B59CFF8C");
		[Key("Menu", "(GC4) the game's name in the top bar")] public static Color TopBarText = H("E6E0FFD9");
		[Key("Menu", "the title band (SELECT MUSIC ...), left end")] public static Color HeaderLeft = H("140F4D00");
		[Key("Menu", "the title band, middle")] public static Color HeaderMiddle = H("140F4DD9");
		[Key("Menu", "the title band, right end")] public static Color HeaderRight = H("0F0B40EB");
		[Key("Menu", "the lines along the title band")] public static Color HeaderLines = H("9C8CFF99");
		[Key("Menu", "the title band's text")] public static Color HeaderText = H("FFFFFF");
		[Key("Menu", "(GC3) the pill at the band's right (the game), top")] public static Color PillTop = H("FFF7F5");
		[Key("Menu", "(GC3) the pill, bottom")] public static Color PillBottom = H("FFE6E6");
		[Key("Menu", "(GC3) the pill's text")] public static Color PillText = H("735966");
		[Key("Menu", "text on the page")] public static Color Text = H("FFFFFF");
		[Key("Menu", "quieter text on the page")] public static Color TextDim = H("EBE0FFD9");
		[Key("Menu", "white text's shadow")] public static Color TextShadow = H("2E0D4799");
		[Key("Menu", "the rim of big titles")] public static Color TitleRim = H("FFFFFFF2");
		[Key("Menu", "the accent: the chosen thing's frame, the search box in use")] public static Color Accent = H("FFD94C");
		[Key("Menu", "the chevrons above and below the chosen song, between the tabs")] public static Color Chevron = H("FFD94C");
		[Key("Menu", "the light that sweeps over what was chosen")] public static Color Flash = H("FFFFFFD9");
		[Key("Menu", "error messages")] public static Color Error = H("FF4C66");
		[Key("Menu", "the controls' strip at the bottom, top")] public static Color HelpTop = H("1F1440A6");
		[Key("Menu", "the controls' strip, bottom")] public static Color HelpBottom = H("0D0626C7");
		[Key("Menu", "its edge")] public static Color HelpFrame = H("CCB2FF80");
		[Key("Menu", "(GC4) the band with the line saying what to do")] public static Color SayBand = H("2E2147A6");
		[Key("Menu", "the help's text")] public static Color HelpText = H("FFFFFF");
		[Key("Menu", "the help's quieter text")] public static Color HelpTextDim = H("E0D9FAD9");
		[Key("Menu", "a difficulty's colour: SIMPLE / EASY")] public static Color Difficulty1 = H("5CE0E0");
		[Key("Menu", "NORMAL")] public static Color Difficulty2 = H("F7DB59");
		[Key("Menu", "HARD")] public static Color Difficulty3 = H("F55C8C");
		[Key("Menu", "EXTRA / MASTER")] public static Color Difficulty4 = H("B899F2");
		[Key("Menu", "the dark score panels, top")] public static Color PanelTop = H("1A124DEB");
		[Key("Menu", "the dark score panels, bottom")] public static Color PanelBottom = H("0D0833F2");
		[Key("Menu", "their frames")] public static Color PanelFrame = H("8C80E6B2");
		[Key("Menu", "labels on the panels")] public static Color PanelLabel = H("E0E0FF");
		[Key("Menu", "numbers and text on the panels")] public static Color PanelText = H("FFFFFF");
		[Key("Menu", "a jacket's frame")] public static Color JacketFrame = H("261A59");
		[Key("Menu", "NEW RECORD")] public static Color NewRecord = H("FFD933");
		[Key("Menu", "a rank badge, top")] public static Color BadgeTop = H("2E2659");
		[Key("Menu", "a rank badge, bottom")] public static Color BadgeBottom = H("1A1438");
		[Key("Menu", "a rank badge's frame")] public static Color BadgeFrame = H("D9C780CC");
		[Key("Menu", "the rank's letters (S++ ...)")] public static Color Rank = H("FFE033");
		[Key("Menu", "their rim")] public static Color RankRim = H("664000");
		[Key("Menu", "the PERFECT badge, top")] public static Color PerfectTop = H("FF8CCC");
		[Key("Menu", "the PERFECT badge, bottom")] public static Color PerfectBottom = H("BF73FF");
		[Key("Menu", "FULL CHAIN, top")] public static Color FullChainTop = H("73F28C");
		[Key("Menu", "FULL CHAIN, bottom")] public static Color FullChainBottom = H("33B280");
		[Key("Menu", "NO MISS, top")] public static Color NoMissTop = H("FFBF4C");
		[Key("Menu", "NO MISS, bottom")] public static Color NoMissBottom = H("F28033");
		[Key("Menu", "CLEAR, top")] public static Color ClearTop = H("80CCFF");
		[Key("Menu", "CLEAR, bottom")] public static Color ClearBottom = H("4C8CF2");
		[Key("Menu", "FAILED, top")] public static Color FailedTop = H("8C8C99");
		[Key("Menu", "FAILED, bottom")] public static Color FailedBottom = H("666673");
		[Key("Menu", "the badges' text")] public static Color BadgeText = H("FFFFFF");
		[Key("Menu", "(GC4) the big CLEAR / FAILED on the result, top")] public static Color StampTop = H("FFFBE6");
		[Key("Menu", "(GC4) the big word, bottom")] public static Color StampBottom = H("FFC773");
		[Key("Menu", "(GC4) its rim")] public static Color StampRim = H("F2668C");

		[Key("Menu", "a sort tab, chosen, top")] public static Color TabOnTop = H("FFFDF0");
		[Key("Menu", "a sort tab, chosen, bottom")] public static Color TabOnBottom = H("FFF0B8");
		[Key("Menu", "a chosen tab's text")] public static Color TabOnText = H("F23D99");
		[Key("Menu", "a sort tab, top")] public static Color TabOffTop = H("33207380");
		[Key("Menu", "a sort tab, bottom")] public static Color TabOffBottom = H("1F1452A6");
		[Key("Menu", "a tab's text")] public static Color TabOffText = H("FFFFFF");
		[Key("Menu", "a tab's frame (00000000: none)")] public static Color TabFrame = H("D9CCFFBF");
		[Key("Menu", "the search box")] public static Color SearchBack = H("1A0F4099");
		[Key("Menu", "the search box's frame")] public static Color SearchFrame = H("CCBFFFB2");
		[Key("Menu", "the search box's magnifier and hint")] public static Color SearchIcon = H("D9CCFF");
		[Key("Menu", "a song row, left end")] public static Color RowLeft = H("FFFFFFBF");
		[Key("Menu", "a song row, right end")] public static Color RowRight = H("D9C7FF73");
		[Key("Menu", "a song row's frame")] public static Color RowFrame = H("FFFFFFD9");
		[Key("Menu", "the chosen row, left end")] public static Color RowOnLeft = H("FFFDF0");
		[Key("Menu", "the chosen row, right end")] public static Color RowOnRight = H("FFF2C2");
		[Key("Menu", "the chosen row's frame")] public static Color RowOnFrame = H("FFCC4C");
		[Key("Menu", "the glow around the chosen row")] public static Color RowGlow = H("FFE68073");
		[Key("Menu", "a row's title")] public static Color RowText = H("FF3D99");
		[Key("Menu", "its rim")] public static Color RowTextRim = H("FFFFFFF2");
		[Key("Menu", "a folder, left end")] public static Color FolderLeft = H("0D1A47F2");
		[Key("Menu", "a folder, right end")] public static Color FolderRight = H("1F336BF2");
		[Key("Menu", "a folder's frame (00000000: none)")] public static Color FolderFrame = H("F2CC66");
		[Key("Menu", "a folder's name")] public static Color FolderText = H("FFFFFF");
		[Key("Menu", "its rim")] public static Color FolderTextRim = H("050A26CC");
		[Key("Menu", "the RANDOM button (the sort tabs' last), top")] public static Color RandomLeft = H("8C59E6");
		[Key("Menu", "the RANDOM button, bottom")] public static Color RandomRight = H("CCA6FF");
		[Key("Menu", "the favourite star")] public static Color Favourite = H("FFD91A");
		[Key("Menu", "the song's card, top")] public static Color CardTop = H("FFFDF0F7");
		[Key("Menu", "the song's card, bottom")] public static Color CardBottom = H("FFF7D6F7");
		[Key("Menu", "the card's frame (GC4: the hexagon round the jacket)")] public static Color CardFrame = H("FAD14C");
		[Key("Menu", "the song's title on the card")] public static Color CardTitle = H("F23D99");
		[Key("Menu", "the card's title rim")] public static Color CardTitleRim = H("FFFFFFE6");
		[Key("Menu", "text on the card")] public static Color CardText = H("33264D");
		[Key("Menu", "quieter text on the card")] public static Color CardTextDim = H("736680");
		[Key("Menu", "a missing jacket")] public static Color JacketBack = H("1F144D");

		[Key("Menu", "the \"Let's GROOVE!\" band")] public static Color GrooveBand = H("1F0D2ED9");
		[Key("Menu", "its lines")] public static Color GrooveLines = H("FF99D999");
		[Key("Menu", "its words")] public static Color GrooveText = H("FF669E");
		[Key("Menu", "their rim")] public static Color GrooveRim = H("FFFFFF");

		[Key("Menu", "HOW TO PLAY: the page")] public static Color HowToPage = H("4D40B8");
		[Key("Menu", "HOW TO PLAY: its edges")] public static Color HowToEdge = H("120D47");
		[Key("Menu", "HOW TO PLAY: the banner")] public static Color HowToBanner = H("FFF299");
		[Key("Menu", "HOW TO PLAY: the banner's words")] public static Color HowToTitle = H("F23D99");
		[Key("Menu", "HOW TO PLAY: a tile, top")] public static Color HowToTileTop = H("1F142E");
		[Key("Menu", "HOW TO PLAY: a tile, bottom")] public static Color HowToTileBottom = H("0F0A1A");
		[Key("Menu", "HOW TO PLAY: a tile's frame")] public static Color HowToTileFrame = H("FFF299");
		[Key("Menu", "HOW TO PLAY: the rail in a tile")] public static Color HowToRail = H("33A6F2");
		[Key("Menu", "HOW TO PLAY: the controls box, left end")] public static Color HowToTipLeft = H("FFFFFFF2");
		[Key("Menu", "HOW TO PLAY: the controls box, right end")] public static Color HowToTipRight = H("FFF7EBF2");
		[Key("Menu", "HOW TO PLAY: the controls box's words")] public static Color HowToTipText = H("E6337F");

		[Key("Menu", "the title screen's rail")] public static Color TitleRail = H("2EE6F2D9");
		[Key("Menu", "the title screen's subtitle")] public static Color TitleSubtitle = H("F2E6FF");
		[Key("Menu", "PRESS ENTER / START")] public static Color TitlePress = H("FFE066");

		[Key("Menu", "CONTROLS: the left hand's controls")] public static Color ControlLeft = H("339EF2");
		[Key("Menu", "CONTROLS: the right hand's controls")] public static Color ControlRight = H("ED4C80");

		// ---- [Hud]: over the play -------------------------------------------------------------------

		[Key("Hud", "GREAT")] public static Color Great = C(0.86f, 1f, 0.22f);
		[Key("Hud", "COOL")] public static Color Cool = C(1f, 0.3f, 0.92f);
		[Key("Hud", "GOOD")] public static Color Good = C(0.3f, 0.88f, 1f);
		[Key("Hud", "MISS")] public static Color Miss = C(0.38f, 0.42f, 1f);
		[Key("Hud", "AD-LIB (beside the rider)")] public static Color Adlib = C(1f, 0.55f, 0.15f);
		[Key("Hud", "FAST")] public static Color Fast = C(0.3f, 0.9f, 1f);
		[Key("Hud", "SLOW")] public static Color Slow = C(1f, 0.35f, 0.75f);
		[Key("Hud", "the HUD's text (score, chain, title)")] public static Color HudText = C(1f, 1f, 1f);
		[Key("Hud", "its quieter labels (PLAYER, GROOVE)")] public static Color HudDim = C(0.78f, 0.8f, 0.84f);
		[Key("Hud", "the gauge's back")] public static Color GaugeBack = C(0.45f, 0.47f, 0.5f, 0.55f);
		[Key("Hud", "the gauge under the clear line")] public static Color Gauge = C(0.45f, 0.9f, 1f);
		[Key("Hud", "the gauge over it")] public static Color GaugeClear = C(0.72f, 1f, 0.35f);
		[Key("Hud", "FEVER / TRANCE's letters (TRANCE turns rainbow)")] public static Color Fever = C(0.85f, 0.87f, 0.9f);
		[Key("Hud", "FAILED at the end")] public static Color EndFailed = C(0.6f, 0.62f, 0.7f);

		// ---- [Notes]: the play field ------------------------------------------------------------------

		[Key("Notes", "the marks' size (1 = the arcade's, as measured on its recording)")] public static float NoteScale = 1f;
		[Key("Notes", "a dark rim around every mark (true / false)")] public static bool Outline = true;
		[Key("Notes", "the rim's colour")] public static Color OutlineColor = C(0f, 0f, 0f, 0.784f);
		[Key("Notes", "the rim's size: the mark's silhouette this much larger")] public static float OutlineSize = 1.13f;
		[Key("Notes", "edge lines along holds' bands (true / false)")] public static bool BandEdges = true;
		[Key("Notes", "HIT")] public static Color Hit = C(1f, 1f, 1f);
		[Key("Notes", "SLIDE")] public static Color Slide = C(1f, 38f / 255f, 242f / 255f);
		[Key("Notes", "HOLD")] public static Color Hold = C(1f, 1f, 0f);
		[Key("Notes", "SCRATCH")] public static Color Scratch = C(147f / 255f, 1f, 123f / 255f);
		[Key("Notes", "BEAT")] public static Color Beat = C(150f / 255f, 1f, 235f / 255f);
		[Key("Notes", "CRITICAL")] public static Color Critical = C(70f / 255f, 160f / 255f, 1f);
		[Key("Notes", "SLIDE HOLD")] public static Color SlideHold = C(180f / 255f, 80f / 255f, 1f);
		[Key("Notes", "DUAL HOLD")] public static Color DualHold = C(1f, 150f / 255f, 32f / 255f);
		[Key("Notes", "the rail ahead (without a stage)")] public static Color RailAhead = C(46f / 255f, 216f / 255f, 230f / 255f);
		[Key("Notes", "the rail behind (without a stage)")] public static Color RailBehind = C(225f / 255f, 230f / 255f, 235f / 255f, 200f / 255f);
		[Key("Notes", "the rider")] public static Color Rider = C(1f, 1f, 1f);
		[Key("Notes", "the rider's glow")] public static Color RiderGlow = C(120f / 255f, 220f / 255f, 1f, 150f / 255f);
		[Key("Notes", "the approach ring (the games: white, half alpha)")] public static Color ApproachRing = C(1f, 1f, 1f, 0.5f);

		// ---- [Effects]: what a hit, a miss and a held mark show (the chart's own choice of effect) ----------

		[Key("Effects", "the hit effects' size (1 = the games' measure against the marks)")] public static float EffectScale = 1f;
		[Key("Effects", "their opacity (0 .. 1)")] public static float EffectOpacity = 1f;
		[Key("Effects", "the grey puff where a mark was missed (true / false)")] public static bool MissPuff = true;
		[Key("Effects", "the sparks a held mark throws (true / false)")] public static bool Sparks = true;
		[Key("Effects", "the flare at the rider on every judgement (true / false)")] public static bool Flare = true;

		// ---- [Fonts] and [Sounds] ---------------------------------------------------------------------

		[Key("Fonts", "the menus' font: installed font names, the first found used, the rest for missing characters")]
		public static string FontText = "Segoe UI, Yu Gothic UI, Meiryo UI, Meiryo, Microsoft YaHei UI, Malgun Gothic, Arial Unicode MS, Arial";
		[Key("Fonts", "the narrow font of the song's title in the play (drawn 80 % wide)")]
		public static string FontNarrow = "Bahnschrift, Segoe UI, Yu Gothic UI, Meiryo UI, Meiryo, Arial";
		[Key("Sounds", "the skin's hit sounds' volume (1 = as made)")] public static float SoundVolume = 1f;

		// ---- loading and writing -------------------------------------------------------------------------

		static List<FieldInfo> fields;
		static readonly Dictionary<FieldInfo, object> defaults = new Dictionary<FieldInfo, object>();

		static List<FieldInfo> Fields()
		{
			if (fields != null) return fields;
			fields = new List<FieldInfo>();
			foreach (FieldInfo f in typeof(Theme).GetFields(BindingFlags.Public | BindingFlags.Static))
				if (f.GetCustomAttribute<KeyAttribute>() != null) fields.Add(f);
			fields.Sort((a, b) => a.MetadataToken.CompareTo(b.MetadataToken));     // the declaration order
			foreach (FieldInfo f in fields) defaults[f] = f.GetValue(null);
			return fields;
		}

		/// <summary>The built-in look, then every value `skin` sets.</summary>
		public static void Apply(Skin skin)
		{
			foreach (FieldInfo f in Fields()) {
				f.SetValue(null, defaults[f]);
				KeyAttribute k = f.GetCustomAttribute<KeyAttribute>();
				string v = skin != null ? skin.Get(k.Section, f.Name) : null;
				if (v == null) continue;
				object parsed = Parse(f.FieldType, v);
				if (parsed != null) f.SetValue(null, parsed);
				else Debug.LogWarning("skin " + skin.Name + ": [" + k.Section + "] " + f.Name + " = " + v + " is not a " + f.FieldType.Name);
			}
		}

		static object Parse(Type t, string v)
		{
			v = v.Trim();
			if (t == typeof(Color)) { Color c; return ParseColor(v, out c) ? (object)c : null; }
			if (t == typeof(float)) { float f; return float.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out f) ? (object)f : null; }
			if (t == typeof(bool)) {
				string s = v.ToLowerInvariant();
				if (s == "true" || s == "yes" || s == "on" || s == "1") return true;
				if (s == "false" || s == "no" || s == "off" || s == "0") return false;
				return null;
			}
			if (t == typeof(string)) return v;
			return null;
		}

		/// <summary>RRGGBB or RRGGBBAA (hex, a leading # allowed), or r, g, b[, a] in 0..255.</summary>
		public static bool ParseColor(string v, out Color c)
		{
			c = Color.white;
			v = v.Trim().TrimStart('#');
			if (v.Contains(",")) {
				string[] p = v.Split(',');
				if (p.Length < 3 || p.Length > 4) return false;
				float[] x = new float[4] { 0, 0, 0, 255 };
				for (int i = 0; i < p.Length; i++) if (!float.TryParse(p[i].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out x[i])) return false;
				c = new Color(x[0] / 255f, x[1] / 255f, x[2] / 255f, x[3] / 255f);
				return true;
			}
			uint u;
			if ((v.Length != 6 && v.Length != 8) || !uint.TryParse(v, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out u)) return false;
			if (v.Length == 6) u = (u << 8) | 0xffu;
			c = new Color((u >> 24) / 255f, ((u >> 16) & 0xff) / 255f, ((u >> 8) & 0xff) / 255f, (u & 0xff) / 255f);
			return true;
		}

		static string Hex(Color c)
		{
			Color32 k = c;
			return k.a == 255 ? string.Format("{0:X2}{1:X2}{2:X2}", k.r, k.g, k.b) : string.Format("{0:X2}{1:X2}{2:X2}{3:X2}", k.r, k.g, k.b, k.a);
		}

		/// <summary>The look in use (the skin's values over its base) as a commented skin.ini: the template.</summary>
		public static void WriteIni(string path, string name, string author, string baseLook)
		{
			StringBuilder s = new StringBuilder();
			s.AppendLine("; UGCC skin -- change any value, delete the ones you keep as they are.");
			s.AppendLine("; Colours: RRGGBB or RRGGBBAA in hex (AA = opacity, FF solid), or r, g, b[, a] in 0..255.");
			s.AppendLine("; Lines starting with ; are comments.  The pictures and sounds a skin can replace are");
			s.AppendLine("; listed in README.txt beside this file (docs/skins.md in the source).");
			s.AppendLine("; Base: the built-in look a key left out keeps (GC4 or GC3).");
			s.AppendLine();
			s.AppendLine("[General]");
			s.AppendLine("Name = " + name);
			s.AppendLine("Author = " + author);
			s.AppendLine("Base = " + baseLook);
			string section = "";
			foreach (FieldInfo f in Fields()) {
				KeyAttribute k = f.GetCustomAttribute<KeyAttribute>();
				if (k.Section != section) { section = k.Section; s.AppendLine(); s.AppendLine("[" + section + "]"); }
				object v = f.GetValue(null);
				string text = v is Color ? Hex((Color)v) : v is float ? ((float)v).ToString("0.###", CultureInfo.InvariantCulture) : v is bool ? ((bool)v ? "true" : "false") : v.ToString();
				s.AppendLine(string.Format("{0} = {1}", f.Name, text).PadRight(38) + " ; " + k.Note);
			}
			File.WriteAllText(path, s.ToString(), new UTF8Encoding(false));
		}
	}
}
