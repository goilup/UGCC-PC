// StageProject.cs -- a stage project as the editor holds it
// (docs/stage-project.md): project.json and the charts, editable; course,
// camera and stage kept as their text (their tabs come later), written back
// as they were.  Reads the same forms the core reads; writes the plain ones
// (comments in a file the editor saves are not kept).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace Ugcc
{
	public static class EdType
	{
		public const int Hit = 1, Slide = 2, Hold = 3, Scratch = 4, Beat = 5, Multi = 6, Critical = 9, SlideHold = 10, DualHold = 15;

		public static bool Sustained(int t) { return t == Hold || t == Scratch || t == Beat || t == SlideHold || t == DualHold; }
		public static bool IsSlide(int t) { return t == Slide || t == SlideHold; }
		public static bool Legal(int t) { return (t >= 1 && t <= 6) || t == 9 || t == 10 || t == 15; }

		public static string FileName(int t)
		{
			switch (t) {
			case Hit: return "hit"; case Slide: return "slide"; case Hold: return "hold"; case Scratch: return "scratch";
			case Beat: return "beat"; case Multi: return "multi"; case Critical: return "critical";
			case SlideHold: return "slide_hold"; case DualHold: return "dual_hold"; default: return "hit";
			}
		}

		public static string Label(int t)
		{
			switch (t) {
			case Hit: return "HIT"; case Slide: return "SLIDE"; case Hold: return "HOLD"; case Scratch: return "SCRATCH";
			case Beat: return "BEAT"; case Multi: return "MULTI"; case Critical: return "CRITICAL";
			case SlideHold: return "SLIDE HOLD"; case DualHold: return "DUAL HOLD"; default: return "?";
			}
		}
	}

	/// <summary>A note as the author writes it.</summary>
	public sealed class EdNote
	{
		public double Beat;
		public int Type = EdType.Hit;
		public bool Adlib;
		public float Dir;                 // slides: on screen, 0 up, 90 right, clockwise
		public bool Dual;                 // a DUAL SLIDE: a second arrow at Dir2
		public float Dir2;
		public double Length;             // sustained types: beats
		public int Hits = 2;              // MULTI
		public float Spacing = 0.75f;
		public object FlyIn;              // null, true or the file's object (kept as written)
		public double Appear = double.NaN; // NaN: the way's length; 0 (a game's ghost notes): only at its time
		public string Color;              // null: the type's
		public bool Fake;                 // not judged: drawn as stage objects that look like it (the build's fake notes)
		public int Bounces;               // a fly-in that bounces in (GC4MAX's BOUND notes): whole hops before it lands; 0 straight in
		public double BounceAt = double.NaN;   // the bounce point as the games store it (0..1 of the fly-in's distance; above 1: 2 - it); NaN: their 1.4
		public JObj Extra;                // keys the editor does not edit, as read (an import's "look", "flags", "guide", "fx_color"); never changed in place
		public string ExtraOf;            // the note's Kind when they were read: "look", "flags" and "guide" go with that kind only

		/// <summary>What a note's look follows: its type, AD-LIB, DUAL and fly-in.</summary>
		public string Kind { get { return Type + (Adlib ? "a" : "") + (Dual ? "d" : "") + (FlyIn != null ? "f" : ""); } }

		public EdNote Clone() { return (EdNote)MemberwiseClone(); }
		public bool Sustained { get { return EdType.Sustained(Type); } }
		// as the games play it: every AD-LIB is a tap, whatever its type (game.decrypted.exe's loader and src_chart.c's rewrite 1);
		// its length and arrow stay in the file for when it is not an AD-LIB any more
		public bool PlaysSustained { get { return Sustained && !Adlib; } }
		public bool PlaysSlide { get { return EdType.IsSlide(Type) && !Adlib; } }
		public double EndBeat { get { return Sustained ? Beat + Length : Beat; } }
		public string Label { get { return (Fake ? "FAKE " : "") + (Adlib ? "AD-LIB" : Type == EdType.Slide && Dual ? "DUAL SLIDE" : EdType.Label(Type)); } }
	}

	/// <summary>A course, camera or stage file: its text as on disk (null: none), the model read from it (null: none, or
	/// not readable: the text is kept), and whether the editor changed it (then it is written from the model).</summary>
	public sealed class ProjectPart<T> where T : class
	{
		public string Text;
		public T Model;
		public bool Edited;
	}

	public sealed class StageProject
	{
		public static readonly string[] DiffFiles = { "easy", "normal", "hard", "extra" };

		public string Folder = "";
		public JObj Info = new JObj();              // project.json as read: keys the editor does not edit stay
		public string Title = "", Artist = "", Sort = "", Music = "", Jacket = "";
		public double Offset;                       // ms of beat 0 in the music
		public readonly List<double> TempoBeat = new List<double>();
		public readonly List<int> TempoBpm = new List<int>();
		public double PreviewFrom = double.NaN, PreviewTo = double.NaN;
		public double End = double.NaN;
		public readonly int[] Level = new int[4];
		public readonly List<EdNote>[] Charts = new List<EdNote>[4];   // null: no chart for that difficulty
		public readonly JObj[] ChartExtra = new JObj[4];                // a chart file's keys besides "notes" (an import's "timing"), kept

		// course.json, camera.json and stage.json: [4] the song's, [0..3] a difficulty's own (course.extra.json; null: it
		// uses the song's).  Course, Camera and Stage below are the ones of ActiveDiff, the difficulty the editor shows.
		public readonly ProjectPart<CourseModel>[] CourseParts = new ProjectPart<CourseModel>[5];
		public readonly ProjectPart<CameraModel>[] CameraParts = new ProjectPart<CameraModel>[5];
		public readonly ProjectPart<StageData>[] StageParts = new ProjectPart<StageData>[5];
		int activeDiff = 2;
		public int ActiveDiff { get { return activeDiff; } set { activeDiff = Math.Max(0, Math.Min(3, value)); } }

		public StageProject()
		{
			CourseParts[4] = new ProjectPart<CourseModel>();
			CameraParts[4] = new ProjectPart<CameraModel>();
			StageParts[4] = new ProjectPart<StageData>();
		}

		ProjectPart<CourseModel> CoursePart { get { return CourseParts[activeDiff] ?? CourseParts[4]; } }
		ProjectPart<CameraModel> CameraPart { get { return CameraParts[activeDiff] ?? CameraParts[4]; } }
		ProjectPart<StageData> StagePart { get { return StageParts[activeDiff] ?? StageParts[4]; } }
		public string CourseText { get { return CoursePart.Text; } set { CoursePart.Text = value; } }     // as on disk (null: none)
		public string CameraText { get { return CameraPart.Text; } set { CameraPart.Text = value; } }
		public string StageText { get { return StagePart.Text; } set { StagePart.Text = value; } }
		public CourseModel Course { get { return CoursePart.Model; } set { CoursePart.Model = value; } }  // read (null: none, or not readable: the text kept)
		public CameraModel Camera { get { return CameraPart.Model; } set { CameraPart.Model = value; } }
		public StageData Stage { get { return StagePart.Model; } set { StagePart.Model = value; } }
		public bool CourseEdited { get { return CoursePart.Edited; } set { CoursePart.Edited = value; } }  // changed in the editor: written from the model
		public bool CameraEdited { get { return CameraPart.Edited; } set { CameraPart.Edited = value; } }
		public bool StageEdited { get { return StagePart.Edited; } set { StagePart.Edited = value; } }

		/// <summary>The files of its own difficulty d has ("course", "camera", "stage"; none: it uses the song's).</summary>
		public string OwnFiles(int d)
		{
			List<string> s = new List<string>();
			if (CourseParts[d] != null) s.Add("course");
			if (CameraParts[d] != null) s.Add("camera");
			if (StageParts[d] != null) s.Add("stage");
			return string.Join(", ", s.ToArray());
		}

		public List<Section> Sections = new List<Section>();            // project.json "sections"
		public readonly List<string> LoadNotes = new List<string>();     // what reading skipped, for the editor to show

		public string Name
		{
			get {
				string n = Path.GetFileName(Folder.TrimEnd('/', '\\'));
				return n.EndsWith(".ugcproj", StringComparison.OrdinalIgnoreCase) ? n.Substring(0, n.Length - 8) : n;
			}
		}

		/// <summary>Made for UGCC only (project.json "target": "ugcc"): the real games' limits are notes, not errors, and it
		/// cannot be exported to them.</summary>
		public bool UgccOnly
		{
			get { return Info.Str("target", "games") == "ugcc"; }
			set { if (value) Info["target"] = "ugcc"; else Info.Remove("target"); }
		}

		/// <summary>A chart's hit track (project.json "shot", the arcade's SHOT.wav): "make" (rendered from the
		/// chart at each build), an audio file of the author's (relative to the project), or "" none.</summary>
		public string Shot(int d)
		{
			JObj s = Info.Obj("shot");
			return s != null ? s.Str(DiffFiles[d], "") : "";
		}

		public void SetShot(int d, string v)
		{
			JObj s = Info.Obj("shot") ?? new JObj();
			if (string.IsNullOrEmpty(v)) s.Remove(DiffFiles[d]); else s[DiffFiles[d]] = v;
			if (s.Keys.Count == 0) Info.Remove("shot"); else Info["shot"] = s;
		}

		/// <summary>The author's hit track file for chart d, where it is ("" for none or "make").</summary>
		public string ShotPath(int d) { string s = Shot(d); return s.Length == 0 || s == "make" ? "" : Resolve(s); }

		/// <summary>The sound pack a "make" hit track is rendered with ("": the skin's sounds; project.json "shot_sounds").</summary>
		public string ShotSounds
		{
			get { return Info.Str("shot_sounds", ""); }
			set { if (string.IsNullOrEmpty(value)) Info.Remove("shot_sounds"); else Info["shot_sounds"] = value; }
		}

		public string MusicPath { get { return Resolve(Music); } }
		public string JacketPath { get { return string.IsNullOrEmpty(Jacket) ? "" : Resolve(Jacket); } }
		string Resolve(string p) { return string.IsNullOrEmpty(p) ? "" : Path.IsPathRooted(p) ? p : Path.Combine(Folder, p.Replace('/', Path.DirectorySeparatorChar)); }

		// ---- the tempo map (project.c pj_ms_at) -------------------------------------------------

		public int BpmAt(double beat)
		{
			if (TempoBpm.Count == 0) return 120;
			int bpm = TempoBpm[0];
			for (int i = 1; i < TempoBpm.Count && TempoBeat[i] <= beat; i++) bpm = TempoBpm[i];
			return bpm;
		}

		double Span(double beat)
		{
			double lo = Math.Min(beat, 0.0), hi = Math.Max(beat, 0.0), at = lo, sum = 0.0;
			for (int i = 1; i <= TempoBpm.Count; i++) {
				double b = i < TempoBpm.Count ? TempoBeat[i] : hi;
				if (b <= at) continue;
				if (b > hi) b = hi;
				sum += (b - at) * 60000.0 / BpmAt(0.5 * (at + b));
				at = b;
				if (at >= hi) break;
			}
			if (at < hi) sum += (hi - at) * 60000.0 / BpmAt(hi);
			return beat < 0.0 ? -sum : sum;
		}

		/// <summary>The music's time (ms) of a beat.</summary>
		public double MsAt(double beat) { return Offset + Span(beat); }

		/// <summary>The beat at a music time (ms).</summary>
		public double BeatAt(double ms)
		{
			double lo = -1.0, hi = 1.0;
			while (MsAt(lo) > ms) lo *= 2.0;
			while (MsAt(hi) < ms) hi *= 2.0;
			for (int i = 0; i < 60; i++) {
				double mid = 0.5 * (lo + hi);
				if (MsAt(mid) < ms) lo = mid; else hi = mid;
			}
			return 0.5 * (lo + hi);
		}

		public void SetSingleTempo(int bpm)
		{
			TempoBeat.Clear();
			TempoBpm.Clear();
			TempoBeat.Add(0);
			TempoBpm.Add(Math.Max(1, Math.Min(9999, bpm)));
		}

		// ---- reading ---------------------------------------------------------------------------

		public static StageProject Load(string folder)
		{
			StageProject p = new StageProject();
			p.Folder = folder;
			string pj = Path.Combine(folder, "project.json");
			if (!File.Exists(pj)) throw new IOException("no project.json in " + folder);
			JObj info = Json.Parse(File.ReadAllText(pj, Encoding.UTF8)) as JObj;
			if (info == null) throw new FormatException("project.json is not a { ... } object");
			p.Info = info;
			p.Title = info.Str("title", "");
			p.Artist = info.Str("artist", "");
			p.Sort = info.Str("sort", "");
			p.Music = info.Str("music", "");
			p.Jacket = info.Str("jacket", "");
			p.Offset = info.Num("offset", 0);
			p.End = info.Num("end", double.NaN);
			List<object> tempo = info.Arr("tempo");
			if (tempo != null) {
				foreach (object e in tempo) {
					JObj o = e as JObj;
					if (o == null || !o.Has("beat") || !o.Has("bpm")) continue;
					p.TempoBeat.Add(o.Num("beat", 0));
					p.TempoBpm.Add((int)Math.Round(o.Num("bpm", 120)));
				}
			}
			if (p.TempoBpm.Count == 0) p.SetSingleTempo((int)Math.Round(info.Num("bpm", 120)));
			JObj pv = info.Obj("preview");
			if (pv != null) { p.PreviewFrom = pv.Num("from", double.NaN); p.PreviewTo = pv.Num("to", double.NaN); }
			JObj lv = info.Obj("levels");
			for (int d = 0; d < 4; d++) {
				p.Level[d] = lv != null ? (int)lv.Num(DiffFiles[d], 0) : 0;
				string cf = Path.Combine(folder, "charts", DiffFiles[d] + ".json");
				if (!File.Exists(cf)) continue;
				try {
					p.Charts[d] = ReadChart(File.ReadAllText(cf, Encoding.UTF8), p.LoadNotes, "charts/" + DiffFiles[d] + ".json", out p.ChartExtra[d]);
				} catch (FormatException e) {
					throw new FormatException("charts/" + DiffFiles[d] + ".json: " + e.Message);
				}
				if (p.Level[d] <= 0) p.Level[d] = 1;
			}
			for (int i = 0; i < 5; i++) {
				p.CourseParts[i] = p.ReadPart(PartFile("course", i), CourseModel.Parse, i == 4);
				p.CameraParts[i] = p.ReadPart(PartFile("camera", i), CameraModel.Parse, i == 4);
				p.StageParts[i] = p.ReadPart(PartFile("stage", i), StageData.Parse, i == 4);
			}
			List<object> secs = info.Arr("sections");
			if (secs != null)
				foreach (object o in secs) {
					JObj sj = o as JObj;
					if (sj != null && sj.Has("beat")) p.Sections.Add(new Section { Beat = sj.Num("beat", 0), Name = sj.Str("name", "") });
				}
			p.Sections.Sort((a, b) => a.Beat.CompareTo(b.Beat));
			return p;
		}

		static string ReadIf(string path) { return File.Exists(path) ? File.ReadAllText(path, Encoding.UTF8) : null; }

		/// <summary>course.json (i 4) or a difficulty's own course.extra.json (i 0..3); likewise camera and stage.</summary>
		public static string PartFile(string what, int i) { return what + (i < 4 ? "." + DiffFiles[i] : "") + ".json"; }

		ProjectPart<T> ReadPart<T>(string file, Func<string, T> parse, bool always) where T : class
		{
			string text = ReadIf(Path.Combine(Folder, file));
			if (text == null && !always) return null;
			ProjectPart<T> part = new ProjectPart<T> { Text = text };
			try { if (text != null) part.Model = parse(text); } catch (FormatException e) { LoadNotes.Add(file + ": " + e.Message + " (kept as it is)"); }
			return part;
		}

		static readonly string[] DirNames = { "up", "upright", "right", "downright", "down", "downleft", "left", "upleft" };

		static string Squash(string s)
		{
			StringBuilder b = new StringBuilder();
			foreach (char c in s) if (c != '_' && c != ' ' && c != '-') b.Append(char.ToLowerInvariant(c));
			return b.ToString();
		}

		static bool ReadDir(object v, out float deg)
		{
			deg = 0;
			if (v is double) { double d = (double)v % 360.0; deg = (float)(d < 0 ? d + 360 : d); return true; }
			string s = v as string;
			if (s == null) return false;
			int k = Array.IndexOf(DirNames, Squash(s));
			if (k < 0) return false;
			deg = 45f * k;
			return true;
		}

		static readonly string[] NoteKeys = { "beat", "type", "adlib", "dir", "dir2", "length", "hits", "spacing", "flyin", "appear", "color", "fake", "bounces", "bounce_at" };
		// an import's note keys that go with the note's kind (a slide's or MULTI's own arrow, a DUAL SLIDE's partner, a MULTI's spin)
		static readonly string[] KindKeys = { "look", "flags", "guide", "arrow", "partner", "spin" };

		public static List<EdNote> ReadChart(string text, List<string> notes, string file)
		{
			JObj extra;
			return ReadChart(text, notes, file, out extra);
		}

		/// <summary>A chart file's notes; `extra`: its other keys (null: none).</summary>
		public static List<EdNote> ReadChart(string text, List<string> notes, string file, out JObj extra)
		{
			JObj j = Json.Parse(text) as JObj;
			List<object> arr = j != null ? j.Arr("notes") : null;
			if (arr == null) throw new FormatException("needs \"notes\": [ ... ]");
			extra = null;
			foreach (string k in j.Keys) {
				if (k == "notes") continue;
				if (extra == null) extra = new JObj();
				extra[k] = j[k];
			}
			List<EdNote> list = new List<EdNote>();
			foreach (object e in arr) {
				JObj o = e as JObj;
				if (o == null || !o.Has("beat")) { notes.Add(file + ": a note without a \"beat\" was left out"); continue; }
				EdNote n = new EdNote { Beat = o.Num("beat", 0) };
				object t = o["type"];
				if (t is double) n.Type = (int)(double)t;
				else if (t is string) {
					string s = Squash((string)t);
					switch (s) {
					case "hit": case "tap": n.Type = EdType.Hit; break;
					case "slide": n.Type = EdType.Slide; break;
					case "hold": n.Type = EdType.Hold; break;
					case "scratch": n.Type = EdType.Scratch; break;
					case "beat": n.Type = EdType.Beat; break;
					case "multi": n.Type = EdType.Multi; break;
					case "critical": n.Type = EdType.Critical; break;
					case "slidehold": n.Type = EdType.SlideHold; break;
					case "dualhold": n.Type = EdType.DualHold; break;
					case "adlib": n.Type = EdType.Hit; n.Adlib = true; break;
					case "dualslide": n.Type = EdType.Slide; n.Dual = true; break;
					default: notes.Add(file + ", beat " + Json.Num(n.Beat) + ": \"" + t + "\" is not a note type; it was left out"); continue;
					}
				}
				if (!EdType.Legal(n.Type)) { notes.Add(file + ", beat " + Json.Num(n.Beat) + ": type " + n.Type + " was left out"); continue; }
				n.Adlib = o.Bool("adlib", n.Adlib);
				float d;
				if (o.Has("dir") && ReadDir(o["dir"], out d)) n.Dir = d;
				if (o.Has("dir2") && ReadDir(o["dir2"], out d)) { n.Dir2 = d; n.Dual = true; }
				n.Length = o.Num("length", 0);
				if (n.Sustained && (n.Length < 0 || !o.Has("length"))) n.Length = 1;     // (0 is kept: a few shipped holds have no length)
				n.Hits = (int)o.Num("hits", 2);
				n.Spacing = (float)o.Num("spacing", 0.75);
				if (o.Has("flyin") && !(o["flyin"] is bool && !(bool)o["flyin"])) n.FlyIn = o["flyin"];
				n.Appear = o.Num("appear", double.NaN);
				n.Color = o.Str("color", null);
				n.Fake = o.Bool("fake", false);
				n.Bounces = (int)o.Num("bounces", 0);
				n.BounceAt = o.Num("bounce_at", double.NaN);
				foreach (string k in o.Keys) {
					if (Array.IndexOf(NoteKeys, k) >= 0 && !(k == "bounce_at" && double.IsNaN(n.BounceAt))) continue;   // (a bounce_at that is not a plain number -- an import's "f32:..." -- kept as read)
					if (n.Extra == null) n.Extra = new JObj();
					n.Extra[k] = o[k];
				}
				if (n.Extra != null) n.ExtraOf = n.Kind;
				list.Add(n);
			}
			SortNotes(list);
			return list;
		}

		public static void SortNotes(List<EdNote> list)
		{
			// stable: equal beats keep their order
			List<KeyValuePair<int, EdNote>> k = new List<KeyValuePair<int, EdNote>>(list.Count);
			for (int i = 0; i < list.Count; i++) k.Add(new KeyValuePair<int, EdNote>(i, list[i]));
			k.Sort((a, b) => a.Value.Beat != b.Value.Beat ? a.Value.Beat.CompareTo(b.Value.Beat) : a.Key.CompareTo(b.Key));
			for (int i = 0; i < list.Count; i++) list[i] = k[i].Value;
		}

		// ---- writing ---------------------------------------------------------------------------

		static string DirText(float deg)
		{
			float r = Mathf45(deg);
			if (r >= 0) return Json.Quote(new[] { "up", "up-right", "right", "down-right", "down", "down-left", "left", "up-left" }[(int)r]);
			return Json.Num(Math.Round(deg, 3));
		}

		static float Mathf45(float deg)
		{
			double k = deg / 45.0;
			return Math.Abs(k - Math.Round(k)) < 1e-6 ? (float)(((int)Math.Round(k) % 8 + 8) % 8) : -1f;
		}

		/// <summary>A chart file: the notes, then `extra`'s keys (a chart's other keys as read; null: none).</summary>
		public static string WriteChart(List<EdNote> notes, JObj extra = null)
		{
			StringBuilder b = new StringBuilder("{\n\t\"notes\": [\n");
			for (int i = 0; i < notes.Count; i++) {
				EdNote n = notes[i];
				b.Append("\t\t{ \"beat\": ").Append(Json.Num(Json.Tidy(n.Beat)));
				string type = n.Adlib && n.Type == EdType.Hit ? "adlib" : EdType.FileName(n.Type);
				b.Append(", \"type\": ").Append(Json.Quote(type));
				if (EdType.IsSlide(n.Type)) b.Append(", \"dir\": ").Append(DirText(n.Dir));
				if (n.Type == EdType.Slide && n.Dual) b.Append(", \"dir2\": ").Append(DirText(n.Dir2));
				if (n.Sustained) b.Append(", \"length\": ").Append(Json.Num(Json.Tidy(n.Length)));
				if (n.Type == EdType.Multi) b.Append(", \"hits\": ").Append(n.Hits).Append(", \"spacing\": ").Append(Json.Num(n.Spacing));
				if (n.Adlib && n.Type != EdType.Hit) b.Append(", \"adlib\": true");
				if (n.FlyIn != null) b.Append(", \"flyin\": ").Append(Json.Inline(n.FlyIn));
				if (n.Bounces != 0) b.Append(", \"bounces\": ").Append(n.Bounces);
				if (!double.IsNaN(n.BounceAt)) b.Append(", \"bounce_at\": ").Append(Json.Num(n.BounceAt));
				if (!double.IsNaN(n.Appear)) b.Append(", \"appear\": ").Append(Json.Num(n.Appear));
				if (!string.IsNullOrEmpty(n.Color)) b.Append(", \"color\": ").Append(Json.Quote(n.Color));
				if (n.Fake) b.Append(", \"fake\": true");
				if (n.Extra != null) {
					bool same = n.ExtraOf == n.Kind;          // a note made another kind loses the old kind's look
					foreach (string k in n.Extra.Keys)
						if (same || Array.IndexOf(KindKeys, k) < 0) b.Append(", ").Append(Json.Quote(k)).Append(": ").Append(Json.Inline(n.Extra[k]));
				}
				b.Append(i + 1 < notes.Count ? " },\n" : " }\n");
			}
			b.Append("\t]");
			if (extra != null)
				foreach (string k in extra.Keys) b.Append(",\n\t").Append(Json.Quote(k)).Append(": ").Append(Json.Inline(extra[k]));
			return b.Append("\n}\n").ToString();
		}

		/// <summary>project.json: the keys the editor edits set (in the file's order), the rest as read.</summary>
		public JObj InfoForWrite(bool absoluteMedia)
		{
			JObj o = new JObj();
			o["format"] = "ugcproj 1";
			foreach (string k in Info.Keys) o[k] = Info[k];
			o["format"] = "ugcproj 1";
			o["title"] = Title;
			o["artist"] = Artist;
			if (Sort.Length > 0) o["sort"] = Sort; else o.Remove("sort");
			o["music"] = absoluteMedia ? MusicPath : Music;
			if (Jacket.Length > 0) o["jacket"] = absoluteMedia ? JacketPath : Jacket; else o.Remove("jacket");
			if (absoluteMedia && Info.Obj("shot") != null) {
				// the working copy names the author's hit tracks where they are
				JObj sh = new JObj();
				for (int d = 0; d < 4; d++) { string s = Shot(d); if (s.Length > 0) sh[DiffFiles[d]] = s == "make" ? s : ShotPath(d); }
				o["shot"] = sh;
			}
			o["offset"] = Math.Round(Offset, 3);
			if (TempoBpm.Count <= 1) {
				o.Remove("tempo");
				o["bpm"] = (double)(TempoBpm.Count > 0 ? TempoBpm[0] : 120);
			} else {
				o.Remove("bpm");
				List<object> t = new List<object>();
				for (int i = 0; i < TempoBpm.Count; i++) {
					JObj e = new JObj();
					e["beat"] = TempoBeat[i];
					e["bpm"] = (double)TempoBpm[i];
					t.Add(e);
				}
				o["tempo"] = t;
			}
			if (!double.IsNaN(PreviewFrom) && !double.IsNaN(PreviewTo) && PreviewTo > PreviewFrom) {
				JObj pv = new JObj();
				pv["from"] = PreviewFrom;
				pv["to"] = PreviewTo;
				o["preview"] = pv;
			} else o.Remove("preview");
			if (!double.IsNaN(End)) o["end"] = End; else o.Remove("end");
			JObj lv = new JObj();
			for (int d = 0; d < 4; d++) if (Charts[d] != null) lv[DiffFiles[d]] = (double)Math.Max(1, Level[d]);
			o["levels"] = lv;
			if (Sections.Count > 0) {
				List<object> secs = new List<object>();
				foreach (Section x in Sections) { JObj e = new JObj(); e["beat"] = Math.Round(x.Beat, 6); e["name"] = x.Name; secs.Add(e); }
				o["sections"] = secs;
			} else o.Remove("sections");
			return o;
		}

		static void WriteText(string path, string text)
		{
			Directory.CreateDirectory(Path.GetDirectoryName(path));
			string tmp = path + ".tmp";
			File.WriteAllText(tmp, text, new UTF8Encoding(false));
			if (File.Exists(path)) File.Delete(path);
			File.Move(tmp, path);
		}

		/// <summary>The project into its folder: project.json and every chart (a chart removed in the editor is
		/// renamed to .json.removed, never deleted).  course / camera / stage (the song's and each difficulty's own)
		/// are written when changed, else left as they are.</summary>
		public void Save()
		{
			Directory.CreateDirectory(Folder);
			WriteText(Path.Combine(Folder, "project.json"), "// A UGCC-PC stage project (docs/stage-project.md), saved by the stage editor.\n" + Json.Pretty(InfoForWrite(false)));
			for (int i = 0; i < 5; i++) {
				SavePart(CourseParts[i], PartFile("course", i), m => m.ToJson());
				SavePart(CameraParts[i], PartFile("camera", i), m => m.ToJson());
				SavePart(StageParts[i], PartFile("stage", i), m => m.ToJson());
			}
			for (int d = 0; d < 4; d++) {
				string cf = Path.Combine(Folder, "charts", DiffFiles[d] + ".json");
				if (Charts[d] != null) WriteText(cf, WriteChart(Charts[d], ChartExtra[d]));
				else if (File.Exists(cf)) {
					string gone = cf + ".removed";
					if (File.Exists(gone)) File.Delete(gone);
					File.Move(cf, gone);
				}
			}
		}

		/// <summary>A copy to build from (the editor's preview and playtest): the same project in `dir`, its
		/// music and jacket named where they are.  `emptyFill`: a chart with no notes gets one AD-LIB (invisible)
		/// at the first beat so the course and camera can still be built and shown.</summary>
		public void WriteWorkingCopy(string dir, bool emptyFill)
		{
			if (Directory.Exists(Path.Combine(dir, "charts")))
				foreach (string f in Directory.GetFiles(Path.Combine(dir, "charts"))) File.Delete(f);
			WriteText(Path.Combine(dir, "project.json"), Json.Pretty(InfoForWrite(true)));
			for (int d = 0; d < 4; d++) {
				if (Charts[d] == null) continue;
				List<EdNote> notes = Charts[d];
				if (notes.Count == 0 && emptyFill) notes = new List<EdNote> { new EdNote { Beat = Math.Max(0, Math.Ceiling(BeatAt(0))), Adlib = true } };
				WriteText(Path.Combine(dir, "charts", DiffFiles[d] + ".json"), WriteChart(notes, ChartExtra[d]));
			}
			for (int i = 0; i < 5; i++) {
				// (a difficulty without a file of its own has none in the copy either)
				WorkPart(dir, PartFile("course", i), CourseParts[i], m => m.ToJson(), null);
				WorkPart(dir, PartFile("camera", i), CameraParts[i], m => m.ToJson(), null);
				// the stage with its models' files named where they are (the copy is not in the project folder)
				WorkPart(dir, PartFile("stage", i), StageParts[i], m => m.ToJson(Folder), m => m.Models.Count > 0);
			}
		}

		void SavePart<T>(ProjectPart<T> part, string file, Func<T, string> write) where T : class
		{
			if (part == null || !part.Edited || part.Model == null) return;
			part.Text = write(part.Model);
			WriteText(Path.Combine(Folder, file), part.Text);
			part.Edited = false;
		}

		static void WorkPart<T>(string dir, string file, ProjectPart<T> part, Func<T, string> write, Func<T, bool> always) where T : class
		{
			string text = part == null ? null : part.Model != null && (part.Edited || (always != null && always(part.Model))) ? write(part.Model) : part.Text;
			string path = Path.Combine(dir, file);
			if (text != null) WriteText(path, text);
			else if (File.Exists(path)) File.Delete(path);
		}

		/// <summary>A new project in `folder` for the music file at `musicSrc` (copied into audio/), with an
		/// empty HARD chart.</summary>
		public static StageProject Create(string folder, string title, string musicSrc, int bpm, double offsetMs)
		{
			if (Directory.Exists(folder) && File.Exists(Path.Combine(folder, "project.json"))) throw new IOException("there is already a project in " + folder);
			StageProject p = new StageProject();
			p.Folder = folder;
			p.Title = title;
			string ext = Path.GetExtension(musicSrc).ToLowerInvariant();
			if (musicSrc.EndsWith(".wav.opus", StringComparison.OrdinalIgnoreCase)) ext = ".wav.opus";
			Directory.CreateDirectory(Path.Combine(folder, "audio"));
			File.Copy(musicSrc, Path.Combine(folder, "audio", "song" + ext), true);
			p.Music = "audio/song" + ext;
			p.SetSingleTempo(bpm);
			p.Offset = offsetMs;
			p.Charts[2] = new List<EdNote>();
			p.Level[2] = 5;
			p.Save();
			return p;
		}

		/// <summary>A picture copied into art/ as the jacket.</summary>
		public void SetJacket(string src)
		{
			string ext = Path.GetExtension(src).ToLowerInvariant();
			Directory.CreateDirectory(Path.Combine(Folder, "art"));
			string to = Path.Combine(Folder, "art", "jacket" + ext);
			if (!string.Equals(Path.GetFullPath(src), Path.GetFullPath(to), StringComparison.OrdinalIgnoreCase)) File.Copy(src, to, true);
			Jacket = "art/jacket" + ext;
		}

		public static string Fmt(double v) { return v.ToString("0.###", CultureInfo.InvariantCulture); }
	}
}
