// StageModels.cs -- the course, the camera and the song's sections as the
// stage editor edits them (docs/stage-project.md: course.json's segments,
// camera.json's shots, project.json's sections).  A course given as points
// and a camera given as raw keys are kept as they are (shown, not edited).
using System;
using System.Collections.Generic;
using System.Text;

namespace Ugcc
{
	public sealed class Segment
	{
		public double Beats = 8;
		public double Turn, Climb;          // degrees: right (negative left), up (negative down)
		public double Speed;                // units per beat; 0 = the course's
		public Segment Clone() { return (Segment)MemberwiseClone(); }
	}

	public sealed class CourseModel
	{
		public double Speed = 7, Heading, Pitch;
		public double[] Start = { 0, 0, 0 };
		public List<Segment> Segments = new List<Segment>();
		public List<object> Points;         // the course as points (from elsewhere): kept, not edited

		public CourseModel Clone()
		{
			CourseModel c = (CourseModel)MemberwiseClone();
			c.Start = (double[])Start.Clone();
			c.Segments = Segments.ConvertAll(s => s.Clone());
			return c;
		}

		public static CourseModel Parse(string text)
		{
			JObj j = Json.Parse(text) as JObj;
			if (j == null) throw new FormatException("course.json is not a { ... } object");
			CourseModel c = new CourseModel { Speed = j.Num("speed", 7), Heading = j.Num("heading", 0), Pitch = j.Num("pitch", 0) };
			List<object> st = j.Arr("start");
			if (st != null && st.Count == 3) for (int k = 0; k < 3; k++) c.Start[k] = st[k] is double ? (double)st[k] : 0;
			c.Points = j.Arr("points");
			List<object> seg = j.Arr("segments");
			if (seg != null)
				foreach (object o in seg) {
					JObj s = o as JObj;
					if (s == null || s.Num("beats", 0) <= 0) continue;
					c.Segments.Add(new Segment { Beats = s.Num("beats", 8), Turn = s.Num("turn", 0), Climb = s.Num("climb", 0), Speed = s.Num("speed", 0) });
				}
			return c;
		}

		public string ToJson()
		{
			StringBuilder b = new StringBuilder("// The course from the music's start: segments in beats (docs/stage-project.md).\n{\n");
			b.Append("\t\"speed\": ").Append(Json.Num(Speed));
			if (Heading != 0) b.Append(",\n\t\"heading\": ").Append(Json.Num(Heading));
			if (Pitch != 0) b.Append(",\n\t\"pitch\": ").Append(Json.Num(Pitch));
			if (Start[0] != 0 || Start[1] != 0 || Start[2] != 0) b.Append(",\n\t\"start\": ").Append(Json.Inline(new List<object> { Start[0], Start[1], Start[2] }));
			if (Points != null) b.Append(",\n\t\"points\": ").Append(Json.Inline(Points));
			else {
				b.Append(",\n\t\"segments\": [\n");
				for (int i = 0; i < Segments.Count; i++) {
					Segment s = Segments[i];
					b.Append("\t\t{ \"beats\": ").Append(Json.Num(Math.Round(s.Beats, 6)));
					if (s.Turn != 0) b.Append(", \"turn\": ").Append(Json.Num(Math.Round(s.Turn, 3)));
					if (s.Climb != 0) b.Append(", \"climb\": ").Append(Json.Num(Math.Round(s.Climb, 3)));
					if (s.Speed != 0) b.Append(", \"speed\": ").Append(Json.Num(s.Speed));
					b.Append(i + 1 < Segments.Count ? " },\n" : " }\n");
				}
				b.Append("\t]");
			}
			return b.Append("\n}\n").ToString();
		}
	}

	public sealed class Shot
	{
		public static readonly string[] Kinds = { "follow", "near", "far", "high", "low", "top", "behind", "side_right", "side_left", "front", "spin", "tripod", "fixed", "free" };

		public double Beat;
		public string Kind = "follow";
		public double Blend;                    // beats of turning into this shot (0: a cut)
		public bool Course = true;              // turns with the course's heading
		// overrides of the kind's numbers (NaN: the kind's)
		public double Dist = double.NaN, Yaw = double.NaN, Elev = double.NaN, Roll = double.NaN, Spin = double.NaN;
		public double[] Offset, Target, Eye;    // null: the kind's

		public Shot Clone()
		{
			Shot s = (Shot)MemberwiseClone();
			if (Offset != null) s.Offset = (double[])Offset.Clone();
			if (Target != null) s.Target = (double[])Target.Clone();
			if (Eye != null) s.Eye = (double[])Eye.Clone();
			return s;
		}

		public string Label { get { return Kind.Replace('_', ' ').ToUpperInvariant(); } }
	}

	public sealed class CameraModel
	{
		public List<Shot> Shots = new List<Shot>();
		public List<object> Keys;               // the camera as raw keys (from a file): kept, not edited

		public CameraModel Clone()
		{
			CameraModel c = (CameraModel)MemberwiseClone();
			c.Shots = Shots.ConvertAll(s => s.Clone());
			return c;
		}

		static double[] Vec(JObj o, string k)
		{
			List<object> a = o.Arr(k);
			if (a == null || a.Count != 3) return null;
			double[] v = new double[3];
			for (int i = 0; i < 3; i++) v[i] = a[i] is double ? (double)a[i] : 0;
			return v;
		}

		public static CameraModel Parse(string text)
		{
			JObj j = Json.Parse(text) as JObj;
			if (j == null) throw new FormatException("camera.json is not a { ... } object");
			CameraModel c = new CameraModel();
			List<object> shots = j.Arr("shots");
			if (shots == null) { c.Keys = j.Arr("keys"); return c; }
			foreach (object o in shots) {
				JObj s = o as JObj;
				if (s == null || !s.Has("beat")) continue;
				Shot x = new Shot {
					Beat = s.Num("beat", 0), Kind = s.Str("shot", "follow"), Blend = s.Num("blend", 0), Course = s.Bool("course", s.Str("shot", "") != "free"),
					Dist = s.Num("dist", double.NaN), Yaw = s.Num("yaw", double.NaN), Elev = s.Num("elev", double.NaN), Roll = s.Num("roll", double.NaN),
					Spin = s.Num("spin", double.NaN), Offset = Vec(s, "offset"), Target = Vec(s, "target"), Eye = Vec(s, "eye")
				};
				c.Shots.Add(x);
			}
			c.Shots.Sort((a, b) => a.Beat.CompareTo(b.Beat));
			return c;
		}

		static void Opt(StringBuilder b, string k, double v) { if (!double.IsNaN(v)) b.Append(", \"").Append(k).Append("\": ").Append(Json.Num(Math.Round(v, 3))); }
		static void Opt(StringBuilder b, string k, double[] v) { if (v != null) b.Append(", \"").Append(k).Append("\": ").Append(Json.Inline(new List<object> { v[0], v[1], v[2] })); }

		public string ToJson()
		{
			StringBuilder b = new StringBuilder("// The camera as shots, each to the next one (docs/stage-project.md).\n{\n");
			if (Keys != null && Shots.Count == 0) return b.Append("\t\"keys\": ").Append(Json.Inline(Keys)).Append("\n}\n").ToString();
			b.Append("\t\"shots\": [\n");
			for (int i = 0; i < Shots.Count; i++) {
				Shot s = Shots[i];
				b.Append("\t\t{ \"beat\": ").Append(Json.Num(Math.Round(s.Beat, 6))).Append(", \"shot\": ").Append(Json.Quote(s.Kind));
				if (s.Blend > 0) b.Append(", \"blend\": ").Append(Json.Num(Math.Round(s.Blend, 6)));
				if (s.Course != (s.Kind != "free")) b.Append(", \"course\": ").Append(s.Course ? "true" : "false");
				Opt(b, "dist", s.Dist); Opt(b, "yaw", s.Yaw); Opt(b, "elev", s.Elev); Opt(b, "roll", s.Roll); Opt(b, "spin", s.Spin);
				Opt(b, "offset", s.Offset); Opt(b, "target", s.Target); Opt(b, "eye", s.Eye);
				b.Append(i + 1 < Shots.Count ? " },\n" : " }\n");
			}
			return b.Append("\t]\n}\n").ToString();
		}
	}

	// ---- stage.json ------------------------------------------------------------------------------

	public sealed class BackKey
	{
		public double Beat;
		public string[] Colors = { "#000000", "#000000", "#000000", "#000000" };   // top-left, top-right, bottom-left, bottom-right
		public bool Lerp = true, Pulse;
		public BackKey Clone() { BackKey b = (BackKey)MemberwiseClone(); b.Colors = (string[])Colors.Clone(); return b; }
	}

	/// <summary>A scene object: a model of the game at a beat on the course (repeated) or in the world.</summary>
	public sealed class StageObject
	{
		public string Name = "", Model = "";
		public bool OnCourse = true;
		public double At, Every, Until;
		public double[] Offset = { 0, 0, 0 }, Pos = { 0, 0, 0 }, Scale = { 1, 1, 1 }, Rotate = { 0, 0, 0 };
		public bool Mirror, Face = true, Wire, Hue, NoFade;
		public string Color = "#ffffff";
		public double[] Show, Near, Fade;       // [from, to] beats; [before, after]; null: none
		public double Pulse, Spin, Bob;
		public int Scatter, Seed = 1;           // (in the world) this many, scattered over Spread round Pos
		public double[] Spread = { 60, 40, 60 };

		public StageObject Clone()
		{
			StageObject o = (StageObject)MemberwiseClone();
			o.Offset = (double[])Offset.Clone(); o.Pos = (double[])Pos.Clone(); o.Scale = (double[])Scale.Clone(); o.Rotate = (double[])Rotate.Clone();
			if (Show != null) o.Show = (double[])Show.Clone();
			if (Near != null) o.Near = (double[])Near.Clone();
			if (Fade != null) o.Fade = (double[])Fade.Clone();
			o.Spread = (double[])Spread.Clone();
			return o;
		}

		/// <summary>How many objects of the scene this one makes.</summary>
		public int Copies { get { int c = OnCourse && Every > 0 && Until > At ? (int)Math.Floor((Until - At) / Every + 1e-9) + 1 : !OnCourse && Scatter > 0 ? Scatter : 1; return Mirror ? 2 * c : c; } }
		public double EndBeat { get { return OnCourse && Every > 0 && Until > At ? Until : At; } }
		public string Label { get { return Name.Length > 0 ? Name : Model; } }
	}

	/// <summary>A model of the author's own (stage.json "models"): a file in the project, made into the games' .tumo by the build.</summary>
	public sealed class OwnModel
	{
		public string Name = "", File = "", Tag = "";
		public double Scale = 1;
		public bool ZUp, Mirror;
		public OwnModel Clone() { return (OwnModel)MemberwiseClone(); }
	}

	/// <summary>How far ahead the way is drawn from a beat on (stage.json "way" "keys"; 0 hides it).</summary>
	public sealed class WayKey
	{
		public double Beat, Beats = 8;
		public WayKey Clone() { return (WayKey)MemberwiseClone(); }
	}

	/// <summary>The fog from a beat on (stage.json "fog" "keys"); Blend fades it into the next key's.</summary>
	public sealed class FogKey
	{
		public double Beat, Density = 0.01;
		public bool On = true, Blend;
		public string Color = "#000000";
		public FogKey Clone() { return (FogKey)MemberwiseClone(); }
	}

	public sealed class FxCue
	{
		public static readonly string[] Kinds = { "off", "spokes", "bands", "spectrum", "rings", "rays", "wheel", "arcs" };
		public double Beat;
		public string Effect = "rays", Color = "#ffffff4c";
		public FxCue Clone() { return (FxCue)MemberwiseClone(); }
	}

	public sealed class ParticleCue
	{
		public static readonly string[] Modes = { "off", "scatter", "grid", "circle" };
		public double Beat;
		public string Mode = "scatter", Color = "#ffffff7f";
		public int Sprite = 3;
		public double Every = 0.5, Life = 8, Size = 120;
		public double[] Drift = { 0, 0, 0 };
		public ParticleCue Clone() { ParticleCue c = (ParticleCue)MemberwiseClone(); c.Drift = (double[])Drift.Clone(); return c; }
	}

	public sealed class StageData
	{
		public List<BackKey> Background = new List<BackKey>();
		public bool FogOn = true;
		public double FogDensity = 0.01;
		public string FogColor = "#000000";
		public double WayBeats = 8;
		public string WayAhead = "#00ffff", WayPassed = "#ffffff";
		public double ParticleSpread = double.NaN;
		public List<StageObject> Objects = new List<StageObject>();
		public List<FxCue> Effects = new List<FxCue>();
		public List<ParticleCue> Particles = new List<ParticleCue>();
		public List<OwnModel> Models = new List<OwnModel>();
		public List<WayKey> WayKeys = new List<WayKey>();
		public List<FogKey> FogKeys = new List<FogKey>();

		/// <summary>The author's own model of that name, or null (one of the game's).</summary>
		public OwnModel Own(string name) { return Models.Find(m => m.Name == name); }

		public StageData Clone()
		{
			StageData d = (StageData)MemberwiseClone();
			d.Background = Background.ConvertAll(x => x.Clone());
			d.Objects = Objects.ConvertAll(x => x.Clone());
			d.Effects = Effects.ConvertAll(x => x.Clone());
			d.Particles = Particles.ConvertAll(x => x.Clone());
			d.Models = Models.ConvertAll(x => x.Clone());
			d.WayKeys = WayKeys.ConvertAll(x => x.Clone());
			d.FogKeys = FogKeys.ConvertAll(x => x.Clone());
			return d;
		}

		static double[] Vec(JObj o, string k, double[] def)
		{
			object v = o[k];
			if (v is double) return new[] { (double)v, (double)v, (double)v };
			List<object> a = v as List<object>;
			if (a == null || a.Count < 2) return def;
			double[] r = new double[a.Count];
			for (int i = 0; i < a.Count; i++) r[i] = a[i] is double ? (double)a[i] : 0;
			return r;
		}

		public static StageData Parse(string text)
		{
			JObj j = Json.Parse(text) as JObj;
			if (j == null) throw new FormatException("stage.json is not a { ... } object");
			StageData d = new StageData();
			List<object> bg = j.Arr("background");
			if (bg != null)
				foreach (object o in bg) {
					JObj b = o as JObj;
					if (b == null) continue;
					BackKey k = new BackKey { Beat = b.Num("beat", 0), Lerp = b.Bool("lerp", true), Pulse = b.Bool("pulse", false) };
					List<object> cs = b.Arr("colors");
					if (cs != null && cs.Count > 0) {
						string[] c = cs.ConvertAll(x => x as string ?? "#000000").ToArray();
						k.Colors = c.Length == 4 ? c : c.Length == 2 ? new[] { c[0], c[0], c[1], c[1] } : new[] { c[0], c[0], c[0], c[0] };
					}
					d.Background.Add(k);
				}
			JObj fog = j.Obj("fog");
			if (fog != null) {
				d.FogOn = fog.Bool("on", true); d.FogDensity = fog.Num("density", 0.01); d.FogColor = fog.Str("color", "#000000");
				List<object> ks = fog.Arr("keys");
				if (ks != null)
					foreach (object o in ks) {
						JObj e = o as JObj;
						if (e != null) d.FogKeys.Add(new FogKey { Beat = e.Num("beat", 0), On = e.Bool("on", true), Density = e.Num("density", d.FogDensity), Color = e.Str("color", d.FogColor), Blend = e.Bool("blend", false) });
					}
			}
			JObj way = j.Obj("way");
			if (way != null) {
				d.WayBeats = way.Num("beats", 8); d.WayAhead = way.Str("ahead", "#00ffff"); d.WayPassed = way.Str("passed", "#ffffff");
				List<object> ks = way.Arr("keys");
				if (ks != null)
					foreach (object o in ks) {
						JObj e = o as JObj;
						if (e != null) d.WayKeys.Add(new WayKey { Beat = e.Num("beat", 0), Beats = e.Num("beats", d.WayBeats) });
					}
			}
			d.ParticleSpread = j.Num("particle_spread", double.NaN);
			List<object> ms = j.Arr("models");
			if (ms != null)
				foreach (object o in ms) {
					JObj e = o as JObj;
					if (e == null) continue;
					d.Models.Add(new OwnModel { Name = e.Str("name", ""), File = e.Str("file", ""), Tag = e.Str("tag", ""), Scale = e.Num("scale", 1),
					                            ZUp = e.Str("up", "y") == "z", Mirror = e.Bool("mirror", false) });
				}
			List<object> objs = j.Arr("objects");
			if (objs != null)
				foreach (object o in objs) {
					JObj e = o as JObj;
					if (e == null) continue;
					StageObject x = new StageObject {
						Name = e.Str("name", ""), Model = e.Str("model", ""), OnCourse = e.Has("at"), At = e.Num("at", 0), Every = e.Num("every", 0),
						Mirror = e.Bool("mirror", false), Wire = e.Bool("wire", false), Hue = e.Bool("hue", false), NoFade = e.Bool("nofade", false),
						Color = e.Str("color", "#ffffff"), Pulse = e.Num("pulse", 0), Spin = e.Num("spin", 0), Bob = e.Num("bob", 0),
						Scatter = (int)e.Num("scatter", 0), Seed = (int)e.Num("seed", 1)
					};
					x.Spread = Vec(e, "spread", x.Spread);
					x.Until = e.Num("until", x.At);
					x.Face = e.Bool("face", x.OnCourse);
					x.Offset = Vec(e, "offset", x.Offset);
					x.Pos = Vec(e, "pos", x.Pos);
					x.Scale = Vec(e, "scale", x.Scale);
					x.Rotate = Vec(e, "rotate", x.Rotate);
					x.Show = Vec(e, "show", null);
					x.Near = Vec(e, "near", null);
					x.Fade = Vec(e, "fade", null);
					d.Objects.Add(x);
				}
			List<object> fx = j.Arr("effects");
			if (fx != null)
				foreach (object o in fx) {
					JObj e = o as JObj;
					if (e == null) continue;
					object k = e["effect"];
					d.Effects.Add(new FxCue { Beat = e.Num("beat", 0), Effect = k is double ? FxCue.Kinds[Math.Max(0, Math.Min(7, (int)(double)k))] : e.Str("effect", "off"), Color = e.Str("color", "#ffffff4c") });
				}
			List<object> pt = j.Arr("particles");
			if (pt != null)
				foreach (object o in pt) {
					JObj e = o as JObj;
					if (e == null) continue;
					d.Particles.Add(new ParticleCue { Beat = e.Num("beat", 0), Mode = e.Str("mode", "scatter"), Sprite = (int)e.Num("sprite", 3), Every = e.Num("every", 0.5),
					                                  Life = e.Num("life", 8), Drift = Vec(e, "drift", new double[] { 0, 0, 0 }), Size = e.Num("size", 120), Color = e.Str("color", "#ffffff7f") });
				}
			else if (j["particles"] is double) d.ParticleSpread = (double)j["particles"];
			return d;
		}

		static string V(double[] v) { return Json.Inline(new List<object>(Array.ConvertAll(v, x => (object)Math.Round(x, 4)))); }

		/// <summary>stage.json; bsBase (the project folder) names the models' files whole: the build's working copy.</summary>
		public string ToJson(string absBase = null)
		{
			StringBuilder b = new StringBuilder("// The stage: background, fog, the way, the scene's objects, screen effects, particles (docs/stage-project.md).\n{\n");
			List<string> parts = new List<string>();
			if (Background.Count > 0) {
				StringBuilder s = new StringBuilder("\t\"background\": [\n");
				for (int i = 0; i < Background.Count; i++) {
					BackKey k = Background[i];
					s.Append("\t\t{ \"beat\": ").Append(Json.Num(Math.Round(k.Beat, 6))).Append(", \"colors\": ").Append(Json.Inline(new List<object>(k.Colors)));
					if (!k.Lerp) s.Append(", \"lerp\": false");
					if (k.Pulse) s.Append(", \"pulse\": true");
					s.Append(i + 1 < Background.Count ? " },\n" : " }\n");
				}
				parts.Add(s.Append("\t]").ToString());
			}
			string fogKeys = "", wayKeys = "";
			if (FogKeys.Count > 0) {
				List<string> ks = FogKeys.ConvertAll(k => "{ \"beat\": " + Json.Num(Math.Round(k.Beat, 6)) + (k.On ? "" : ", \"on\": false") + ", \"density\": " + Json.Num(k.Density) + ", \"color\": " + Json.Quote(k.Color) + (k.Blend ? ", \"blend\": true" : "") + " }");
				fogKeys = ", \"keys\": [" + string.Join(", ", ks.ToArray()) + "]";
			}
			if (WayKeys.Count > 0) {
				List<string> ks = WayKeys.ConvertAll(k => "{ \"beat\": " + Json.Num(Math.Round(k.Beat, 6)) + ", \"beats\": " + Json.Num(k.Beats) + " }");
				wayKeys = ", \"keys\": [" + string.Join(", ", ks.ToArray()) + "]";
			}
			parts.Add(string.Format("\t\"fog\": {{ \"on\": {0}, \"density\": {1}, \"color\": {2}{3} }}", FogOn ? "true" : "false", Json.Num(FogDensity), Json.Quote(FogColor), fogKeys));
			parts.Add(string.Format("\t\"way\": {{ \"beats\": {0}, \"ahead\": {1}, \"passed\": {2}{3} }}", Json.Num(WayBeats), Json.Quote(WayAhead), Json.Quote(WayPassed), wayKeys));
			if (!double.IsNaN(ParticleSpread)) parts.Add("\t\"particle_spread\": " + Json.Num(ParticleSpread));
			if (Models.Count > 0) {
				StringBuilder s = new StringBuilder("\t\"models\": [\n");
				for (int i = 0; i < Models.Count; i++) {
					OwnModel m = Models[i];
					string file = absBase != null && !System.IO.Path.IsPathRooted(m.File) ? System.IO.Path.Combine(absBase, m.File.Replace('/', System.IO.Path.DirectorySeparatorChar)) : m.File;
					s.Append("\t\t{ \"name\": ").Append(Json.Quote(m.Name)).Append(", \"file\": ").Append(Json.Quote(file));
					if (m.Tag.Length > 0) s.Append(", \"tag\": ").Append(Json.Quote(m.Tag));
					if (m.Scale != 1) s.Append(", \"scale\": ").Append(Json.Num(m.Scale));
					if (m.ZUp) s.Append(", \"up\": \"z\"");
					if (m.Mirror) s.Append(", \"mirror\": true");
					s.Append(i + 1 < Models.Count ? " },\n" : " }\n");
				}
				parts.Add(s.Append("\t]").ToString());
			}
			if (Objects.Count > 0) {
				StringBuilder s = new StringBuilder("\t\"objects\": [\n");
				for (int i = 0; i < Objects.Count; i++) {
					StageObject o = Objects[i];
					s.Append("\t\t{ ");
					if (o.Name.Length > 0) s.Append("\"name\": ").Append(Json.Quote(o.Name)).Append(", ");
					s.Append("\"model\": ").Append(Json.Quote(o.Model));
					if (o.OnCourse) {
						s.Append(", \"at\": ").Append(Json.Num(Math.Round(o.At, 6)));
						if (o.Every > 0) s.Append(", \"every\": ").Append(Json.Num(o.Every)).Append(", \"until\": ").Append(Json.Num(Math.Round(o.Until, 6)));
						if (o.Offset[0] != 0 || o.Offset[1] != 0 || o.Offset[2] != 0) s.Append(", \"offset\": ").Append(V(o.Offset));
						if (!o.Face) s.Append(", \"face\": false");
					} else {
						s.Append(", \"pos\": ").Append(V(o.Pos));
						if (o.Scatter > 0) s.Append(", \"scatter\": ").Append(o.Scatter).Append(", \"spread\": ").Append(V(o.Spread)).Append(", \"seed\": ").Append(o.Seed);
					}
					if (o.Mirror) s.Append(", \"mirror\": true");
					if (o.Scale[0] != 1 || o.Scale[1] != 1 || o.Scale[2] != 1) s.Append(", \"scale\": ").Append(o.Scale[0] == o.Scale[1] && o.Scale[1] == o.Scale[2] ? Json.Num(Math.Round(o.Scale[0], 4)) : V(o.Scale));
					if (o.Rotate[0] != 0 || o.Rotate[1] != 0 || o.Rotate[2] != 0) s.Append(", \"rotate\": ").Append(V(o.Rotate));
					if (!string.Equals(o.Color, "#ffffff", StringComparison.OrdinalIgnoreCase) && !string.Equals(o.Color, "#ffffffff", StringComparison.OrdinalIgnoreCase)) s.Append(", \"color\": ").Append(Json.Quote(o.Color));
					if (o.Wire) s.Append(", \"wire\": true");
					if (o.Hue) s.Append(", \"hue\": true");
					if (o.NoFade) s.Append(", \"nofade\": true");
					if (o.Show != null) s.Append(", \"show\": ").Append(V(o.Show));
					if (o.Near != null) s.Append(", \"near\": ").Append(V(o.Near));
					if (o.Fade != null) s.Append(", \"fade\": ").Append(V(o.Fade));
					if (o.Pulse != 0) s.Append(", \"pulse\": ").Append(Json.Num(o.Pulse));
					if (o.Spin != 0) s.Append(", \"spin\": ").Append(Json.Num(o.Spin));
					if (o.Bob != 0) s.Append(", \"bob\": ").Append(Json.Num(o.Bob));
					s.Append(i + 1 < Objects.Count ? " },\n" : " }\n");
				}
				parts.Add(s.Append("\t]").ToString());
			}
			if (Effects.Count > 0) {
				StringBuilder s = new StringBuilder("\t\"effects\": [\n");
				for (int i = 0; i < Effects.Count; i++)
					s.Append("\t\t{ \"beat\": ").Append(Json.Num(Math.Round(Effects[i].Beat, 6))).Append(", \"effect\": ").Append(Json.Quote(Effects[i].Effect))
					 .Append(", \"color\": ").Append(Json.Quote(Effects[i].Color)).Append(i + 1 < Effects.Count ? " },\n" : " }\n");
				parts.Add(s.Append("\t]").ToString());
			}
			if (Particles.Count > 0) {
				StringBuilder s = new StringBuilder("\t\"particles\": [\n");
				for (int i = 0; i < Particles.Count; i++) {
					ParticleCue c = Particles[i];
					s.Append("\t\t{ \"beat\": ").Append(Json.Num(Math.Round(c.Beat, 6))).Append(", \"mode\": ").Append(Json.Quote(c.Mode));
					if (c.Mode != "off") {
						s.Append(", \"sprite\": ").Append(c.Sprite).Append(", \"every\": ").Append(Json.Num(c.Every)).Append(", \"life\": ").Append(Json.Num(c.Life));
						if (c.Drift[0] != 0 || c.Drift[1] != 0 || c.Drift[2] != 0) s.Append(", \"drift\": ").Append(V(c.Drift));
						if (c.Mode != "scatter") s.Append(", \"size\": ").Append(Json.Num(c.Size));
						s.Append(", \"color\": ").Append(Json.Quote(c.Color));
					}
					s.Append(i + 1 < Particles.Count ? " },\n" : " }\n");
				}
				parts.Add(s.Append("\t]").ToString());
			}
			b.Append(string.Join(",\n", parts.ToArray()));
			return b.Append("\n}\n").ToString();
		}
	}

	public sealed class Section
	{
		public double Beat;
		public string Name = "";
		public float Energy;                    // (found from the music) 0 calm .. 1 loud; not saved
		public Section Clone() { return (Section)MemberwiseClone(); }
	}
}
