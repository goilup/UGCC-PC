// Theme.cs -- every colour, size, font and switch of UGCC's look, by name.
// The fields hold the built-in look; a skin's skin.ini overrides any of them
// ([Section] Key = value, docs/skins.md), and Theme.WriteIni writes them all
// out, with their descriptions, as a template.  To add a skinnable value,
// declare it here with a [Key] and use the field: the skin loader and the
// template writer find it by reflection.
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

		/// <summary>`c` with its alpha scaled by `a` (the look's colours used fainter).</summary>
		public static Color A(Color c, float a) { c.a *= a; return c; }

		// ---- [Menu]: the pages (select music, select mode, how to play, result, title) ------------

		[Key("Menu", "the page's gradient, top")] public static Color PageTop = C(0.99f, 0.97f, 0.95f);
		[Key("Menu", "the page's gradient, bottom")] public static Color PageBottom = C(0.99f, 0.93f, 0.9f);
		[Key("Menu", "the faint panes drifting across the page")] public static Color PagePanes = C(1f, 0.75f, 0.8f, 0.1f);
		[Key("Menu", "their edges")] public static Color PagePaneEdges = C(0.95f, 0.55f, 0.62f, 0.1f);
		[Key("Menu", "the stripes at the page's top and bottom")] public static Color PageStripes = C(0.97f, 0.62f, 0.66f, 0.3f);
		[Key("Menu", "the title band (SELECT MUSIC ...), left end")] public static Color HeaderLeft = C(0.93f, 0.16f, 0.33f);
		[Key("Menu", "the title band, middle")] public static Color HeaderMiddle = C(0.97f, 0.55f, 0.62f);
		[Key("Menu", "the title band, right end")] public static Color HeaderRight = C(0.99f, 0.86f, 0.88f);
		[Key("Menu", "the lines along the title band")] public static Color HeaderLines = C(0.93f, 0.25f, 0.4f, 0.8f);
		[Key("Menu", "the title band's text")] public static Color HeaderText = C(1f, 1f, 1f);
		[Key("Menu", "the pill at the band's right (the game), top")] public static Color PillTop = C(1f, 0.97f, 0.96f);
		[Key("Menu", "the pill, bottom")] public static Color PillBottom = C(1f, 0.9f, 0.9f);
		[Key("Menu", "the pill's text")] public static Color PillText = C(0.45f, 0.35f, 0.4f);
		[Key("Menu", "text on the page")] public static Color Text = C(0.22f, 0.17f, 0.19f);
		[Key("Menu", "quieter text on the page")] public static Color TextDim = C(0.45f, 0.38f, 0.42f);
		[Key("Menu", "white text's shadow")] public static Color TextShadow = C(0.25f, 0.1f, 0.12f, 0.55f);
		[Key("Menu", "the rim of white titles")] public static Color TitleRim = C(0.55f, 0.1f, 0.2f, 0.9f);
		[Key("Menu", "the accent: the chosen thing's frame, the search box in use")] public static Color Accent = C(1f, 0.62f, 0.2f);
		[Key("Menu", "error messages")] public static Color Error = C(0.85f, 0.1f, 0.2f);
		[Key("Menu", "the help box at the bottom, top")] public static Color HelpTop = C(1f, 1f, 1f, 0.92f);
		[Key("Menu", "the help box, bottom")] public static Color HelpBottom = C(1f, 0.9f, 0.93f, 0.92f);
		[Key("Menu", "the help box's frame")] public static Color HelpFrame = C(0.9f, 0.6f, 0.75f, 0.9f);
		[Key("Menu", "a difficulty's colour: SIMPLE / EASY")] public static Color Difficulty1 = C(0.35f, 0.9f, 0.85f);
		[Key("Menu", "NORMAL")] public static Color Difficulty2 = C(0.98f, 0.88f, 0.35f);
		[Key("Menu", "HARD")] public static Color Difficulty3 = C(0.95f, 0.35f, 0.5f);
		[Key("Menu", "EXTRA / MASTER")] public static Color Difficulty4 = C(0.78f, 0.78f, 0.82f);
		[Key("Menu", "the dark score panels, top")] public static Color PanelTop = C(0.3f, 0.27f, 0.3f, 0.94f);
		[Key("Menu", "the dark score panels, bottom")] public static Color PanelBottom = C(0.2f, 0.18f, 0.2f, 0.94f);
		[Key("Menu", "their frames")] public static Color PanelFrame = C(0.9f, 0.3f, 0.45f, 0.8f);
		[Key("Menu", "labels on the panels")] public static Color PanelLabel = C(0.88f, 0.88f, 0.93f);
		[Key("Menu", "numbers and text on the panels")] public static Color PanelText = C(1f, 1f, 1f);
		[Key("Menu", "a jacket's frame")] public static Color JacketFrame = C(0.35f, 0.4f, 0.5f);
		[Key("Menu", "NEW RECORD")] public static Color NewRecord = C(1f, 0.85f, 0.2f);
		[Key("Menu", "a rank badge, top")] public static Color BadgeTop = C(0.3f, 0.28f, 0.3f);
		[Key("Menu", "a rank badge, bottom")] public static Color BadgeBottom = C(0.18f, 0.16f, 0.18f);
		[Key("Menu", "a rank badge's frame")] public static Color BadgeFrame = C(0.75f, 0.7f, 0.5f, 0.8f);
		[Key("Menu", "the rank's letters (S++ ...)")] public static Color Rank = C(1f, 0.93f, 0.2f);
		[Key("Menu", "their rim")] public static Color RankRim = C(0.35f, 0.25f, 0f);
		[Key("Menu", "the PERFECT badge, top")] public static Color PerfectTop = C(1f, 0.55f, 0.8f);
		[Key("Menu", "the PERFECT badge, bottom")] public static Color PerfectBottom = C(0.75f, 0.45f, 1f);
		[Key("Menu", "FULL CHAIN, top")] public static Color FullChainTop = C(0.45f, 0.95f, 0.55f);
		[Key("Menu", "FULL CHAIN, bottom")] public static Color FullChainBottom = C(0.2f, 0.7f, 0.5f);
		[Key("Menu", "NO MISS, top")] public static Color NoMissTop = C(1f, 0.75f, 0.3f);
		[Key("Menu", "NO MISS, bottom")] public static Color NoMissBottom = C(0.95f, 0.5f, 0.2f);
		[Key("Menu", "CLEAR, top")] public static Color ClearTop = C(0.5f, 0.8f, 1f);
		[Key("Menu", "CLEAR, bottom")] public static Color ClearBottom = C(0.3f, 0.55f, 0.95f);
		[Key("Menu", "FAILED, top")] public static Color FailedTop = C(0.55f, 0.55f, 0.6f);
		[Key("Menu", "FAILED, bottom")] public static Color FailedBottom = C(0.4f, 0.4f, 0.45f);
		[Key("Menu", "the badges' text")] public static Color BadgeText = C(1f, 1f, 1f);

		[Key("Menu", "a sort tab, chosen, top")] public static Color TabOnTop = C(1f, 0.86f, 0.45f);
		[Key("Menu", "a sort tab, chosen, bottom")] public static Color TabOnBottom = C(1f, 0.62f, 0.2f);
		[Key("Menu", "a chosen tab's text")] public static Color TabOnText = C(0.45f, 0.2f, 0f);
		[Key("Menu", "a sort tab, top")] public static Color TabOffTop = C(0.86f, 0.83f, 0.82f);
		[Key("Menu", "a sort tab, bottom")] public static Color TabOffBottom = C(0.74f, 0.71f, 0.71f);
		[Key("Menu", "a tab's text")] public static Color TabOffText = C(0.3f, 0.28f, 0.3f);
		[Key("Menu", "the search box")] public static Color SearchBack = C(1f, 1f, 1f, 0.95f);
		[Key("Menu", "the search box's frame")] public static Color SearchFrame = C(0.85f, 0.6f, 0.7f);
		[Key("Menu", "the search box's magnifier and hint")] public static Color SearchIcon = C(0.7f, 0.45f, 0.55f);
		[Key("Menu", "a song row, left end")] public static Color RowLeft = C(0.96f, 0.5f, 0.58f);
		[Key("Menu", "a song row, right end")] public static Color RowRight = C(0.99f, 0.8f, 0.83f);
		[Key("Menu", "a song row's frame")] public static Color RowFrame = C(0.9f, 0.25f, 0.4f);
		[Key("Menu", "the chosen row, left end")] public static Color RowOnLeft = C(1f, 0.66f, 0.2f);
		[Key("Menu", "the chosen row, right end")] public static Color RowOnRight = C(1f, 0.86f, 0.5f);
		[Key("Menu", "the chosen row's frame")] public static Color RowOnFrame = C(0.95f, 0.4f, 0.1f);
		[Key("Menu", "the glow around the chosen row")] public static Color RowGlow = C(1f, 0.75f, 0.2f, 0.55f);
		[Key("Menu", "a row's title")] public static Color RowText = C(1f, 1f, 1f);
		[Key("Menu", "its rim")] public static Color RowTextRim = C(0.45f, 0.1f, 0.18f, 0.9f);
		[Key("Menu", "a folder header, left end")] public static Color FolderLeft = C(0.55f, 0.8f, 0.98f, 0.95f);
		[Key("Menu", "a folder header, right end")] public static Color FolderRight = C(0.75f, 0.9f, 1f, 0.35f);
		[Key("Menu", "a folder's name")] public static Color FolderText = C(1f, 1f, 1f);
		[Key("Menu", "its rim")] public static Color FolderTextRim = C(0.2f, 0.45f, 0.75f, 0.8f);
		[Key("Menu", "the RANDOM row, left end")] public static Color RandomLeft = C(0.7f, 0.45f, 0.95f);
		[Key("Menu", "the RANDOM row, right end")] public static Color RandomRight = C(0.95f, 0.75f, 1f);
		[Key("Menu", "the RANDOM row's frame")] public static Color RandomFrame = C(0.55f, 0.3f, 0.8f);
		[Key("Menu", "the favourite star")] public static Color Favourite = C(1f, 0.85f, 0.1f);
		[Key("Menu", "the song's card, top")] public static Color CardTop = C(1f, 0.72f, 0.3f, 0.96f);
		[Key("Menu", "the song's card, bottom")] public static Color CardBottom = C(1f, 0.88f, 0.55f, 0.96f);
		[Key("Menu", "the card's frame")] public static Color CardFrame = C(0.95f, 0.4f, 0.2f);
		[Key("Menu", "the card's title rim")] public static Color CardTitleRim = C(0.55f, 0.25f, 0.05f, 0.9f);
		[Key("Menu", "text on the card")] public static Color CardText = C(0.3f, 0.18f, 0.1f);
		[Key("Menu", "quieter text on the card")] public static Color CardTextDim = C(0.45f, 0.28f, 0.15f);
		[Key("Menu", "a missing jacket")] public static Color JacketBack = C(0.3f, 0.28f, 0.32f);

		[Key("Menu", "the \"Let's GROOVE!\" band")] public static Color GrooveBand = C(0.22f, 0.2f, 0.22f, 0.92f);
		[Key("Menu", "its lines")] public static Color GrooveLines = C(0.93f, 0.3f, 0.45f, 0.8f);
		[Key("Menu", "its words")] public static Color GrooveText = C(1f, 0.42f, 0.55f);
		[Key("Menu", "their rim")] public static Color GrooveRim = C(1f, 0.9f, 0.95f);

		[Key("Menu", "HOW TO PLAY: the page")] public static Color HowToPage = C(0.99f, 0.96f, 0.92f);
		[Key("Menu", "HOW TO PLAY: its pink edges")] public static Color HowToEdge = C(0.95f, 0.45f, 0.52f);
		[Key("Menu", "HOW TO PLAY: the banner")] public static Color HowToBanner = C(0.93f, 0.2f, 0.36f);
		[Key("Menu", "HOW TO PLAY: a tile, top")] public static Color HowToTileTop = C(0.25f, 0.2f, 0.23f);
		[Key("Menu", "HOW TO PLAY: a tile, bottom")] public static Color HowToTileBottom = C(0.19f, 0.15f, 0.17f);
		[Key("Menu", "HOW TO PLAY: a tile's frame")] public static Color HowToTileFrame = C(0.93f, 0.25f, 0.42f);
		[Key("Menu", "HOW TO PLAY: the rail in a tile")] public static Color HowToRail = C(0.2f, 0.65f, 0.95f);
		[Key("Menu", "HOW TO PLAY: the controls banner, left end")] public static Color HowToTipLeft = C(0.12f, 0.25f, 0.5f, 0.95f);
		[Key("Menu", "HOW TO PLAY: the controls banner, right end")] public static Color HowToTipRight = C(0.35f, 0.35f, 0.42f, 0.95f);

		[Key("Menu", "the title screen's rail")] public static Color TitleRail = C(0.18f, 0.75f, 0.85f, 0.85f);
		[Key("Menu", "the title screen's subtitle")] public static Color TitleSubtitle = C(0.55f, 0.35f, 0.42f);
		[Key("Menu", "PRESS ENTER / START")] public static Color TitlePress = C(0.93f, 0.2f, 0.36f);

		[Key("Menu", "the options / pause box")] public static Color OptionsBack = C(0.02f, 0.025f, 0.05f, 0.92f);
		[Key("Menu", "its accent (the top line, the chosen tab)")] public static Color OptionsAccent = C(0.3f, 0.85f, 1f);
		[Key("Menu", "the chosen row")] public static Color OptionsSelected = C(0.25f, 0.55f, 1f, 0.35f);
		[Key("Menu", "its text")] public static Color OptionsText = C(1f, 1f, 1f);
		[Key("Menu", "a value")] public static Color OptionsValue = C(0.6f, 0.9f, 1f);
		[Key("Menu", "the hint line")] public static Color OptionsHint = C(0.6f, 0.65f, 0.75f);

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

		/// <summary>The built-in values as a commented skin.ini (the template).</summary>
		public static void WriteIni(string path, string name, string author)
		{
			StringBuilder s = new StringBuilder();
			s.AppendLine("; UGCC skin -- change any value, delete the ones you keep as they are.");
			s.AppendLine("; Colours: RRGGBB or RRGGBBAA in hex (AA = opacity, FF solid), or r, g, b[, a] in 0..255.");
			s.AppendLine("; Lines starting with ; are comments.  The pictures and sounds a skin can replace are");
			s.AppendLine("; listed in README.txt beside this file (docs/skins.md in the source).");
			s.AppendLine();
			s.AppendLine("[General]");
			s.AppendLine("Name = " + name);
			s.AppendLine("Author = " + author);
			string section = "";
			foreach (FieldInfo f in Fields()) {
				KeyAttribute k = f.GetCustomAttribute<KeyAttribute>();
				if (k.Section != section) { section = k.Section; s.AppendLine(); s.AppendLine("[" + section + "]"); }
				object v = defaults[f];
				string text = v is Color ? Hex((Color)v) : v is float ? ((float)v).ToString("0.###", CultureInfo.InvariantCulture) : v is bool ? ((bool)v ? "true" : "false") : v.ToString();
				s.AppendLine(string.Format("{0} = {1}", f.Name, text).PadRight(38) + " ; " + k.Note);
			}
			File.WriteAllText(path, s.ToString(), new UTF8Encoding(false));
		}
	}
}
