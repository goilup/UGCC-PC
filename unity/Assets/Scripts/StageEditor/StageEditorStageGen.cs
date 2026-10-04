// StageEditorStageGen.cs -- the STAGE tab's "Stage from the music": a stage
// laid on the song's sections as the course and the camera are (MusicShape):
// for each section, background colours (dark and calm where it is quiet,
// brighter and pulsing on the beat where it is loud, the hue moving on from
// section to section and jumping at a drop), the fog, a screen effect on the
// loud ones, particles, and scenery kits (floaters where it is quiet, pillars,
// rings and arches as it gets louder, stars over the whole song): the rings and
// arches UGCC's hollow ring and frame, the rest small models of the game in use
// sized to fit the kits (or UGCC's own shapes without game data).  GENTLE,
// LIVELY or WILD; Again for another one.  It replaces only what it made before
// (its objects are named "auto ..."): the author's own objects and an import's
// scene stay, and Ctrl+Z takes it all back.
using System;
using System.Collections.Generic;
using UnityEngine;
using Ugcc.Core;

namespace Ugcc
{
	public sealed partial class StageEditor
	{
		int stageSeed = 1;

		static string Hex(Color c) { return "#" + ColorUtility.ToHtmlStringRGB(c).ToLowerInvariant(); }
		static string HexA(Color c, int alpha) { return Hex(c) + alpha.ToString("x2"); }
		static Color Hsv(double h, double s, double v) { return Color.HSVToRGB((float)(h - Math.Floor(h)), Mathf.Clamp01((float)s), Mathf.Clamp01((float)v)); }
		static string Many(int n, string what) { return n + " " + what + (n == 1 ? "" : "s"); }

		/// <summary>A model for each kit, by its number (null: none).  The rings and arches stand on the course itself,
		/// so they are always UGCC's hollow ring and frame (the rider goes through them; a game's model there would
		/// fill the view).  The pillars, floaters and stars, beside the course and off it, are small models of the
		/// game (a few hundred points at most, as its own scenery is), or UGCC's pillar, cube and star.</summary>
		string[] KitModels(int seed)
		{
			List<string> small = new List<string>();
			Game g = game();
			if (g != null && g.HasData) {
				string[] names = g.ModelNames();
				int start = names.Length > 0 ? (int)((seed * 7919L) % names.Length) : 0;
				for (int k = 0; k < names.Length && small.Count < 3; k++) {
					string m = names[(start + k) % names.Length];
					ModelInfo mi;
					if (!g.ModelInfo(m, out mi) || mi.VertexCount < 8 || mi.VertexCount > 400 || mi.TriIndexCount <= 0) continue;
					float side = Mathf.Max(mi.MaxX - mi.MinX, Mathf.Max(mi.MaxY - mi.MinY, mi.MaxZ - mi.MinZ));
					if (side < 0.05f || side > 2000f) continue;           // (a speck or a whole scene)
					small.Add(m);
				}
			}
			string[] got = new string[6];
			got[0] = small.Count > 0 ? small[0] : AddShape("pillar");
			got[1] = AddShape("ring");
			got[3] = AddShape("frame");
			got[4] = small.Count > 1 ? small[1] : AddShape("cube");
			got[5] = small.Count > 2 ? small[2] : AddShape("star");
			return got;
		}

		/// <summary>A kit of the generator's (sized to fit, as every kit is), named "auto ...".</summary>
		StageObject GenKit(int kit, string model, double a, double b)
		{
			StageObject o = MakeKit(kit, model, a, b);
			o.Name = "auto " + o.Name;
			return o;
		}

		/// <summary>The stage from the music (StageEditorStageGen.cs): on the sections (found first if there are none).</summary>
		void StageFromMusic(bool again)
		{
			if (p.Sections.Count == 0) FindSections();
			if (again) stageSeed++;
			System.Random rng = new System.Random(stageSeed * 7 + (int)shapeStyle);
			MusicShape.Style style = shapeStyle;
			Changing();
			StageData d = StageD;
			List<Section> secs = p.Sections.Count > 0 ? p.Sections : new List<Section> { new Section { Beat = Math.Ceiling(p.BeatAt(0) / 4) * 4, Energy = 0.5f, Name = "song" } };
			double end = Math.Ceiling(MusicEndBeat);

			// what it made before goes (the author's own objects stay)
			d.Background.Clear();
			d.FogKeys.Clear();
			d.Effects.Clear();
			d.Particles.Clear();
			d.Objects.RemoveAll(o => o.Name.StartsWith("auto ", StringComparison.Ordinal));

			double sat = style == MusicShape.Style.Gentle ? 0.55 : style == MusicShape.Style.Lively ? 0.75 : 0.9;
			double hue = rng.NextDouble(), step = style == MusicShape.Style.Gentle ? 0.06 : style == MusicShape.Style.Lively ? 0.11 : 0.17;
			string[] fx = { "rays", "spokes", "rings", "bands", "arcs", "wheel", "spectrum" };
			string[] models = KitModels(stageSeed);
			int made = 0;
			for (int i = 0; i < secs.Count; i++) {
				Section s = secs[i];
				double a = i == 0 ? Math.Min(s.Beat, Math.Floor(p.BeatAt(0))) : s.Beat, b = i + 1 < secs.Count ? secs[i + 1].Beat : Math.Max(a + 16, end);
				double e = s.Energy;
				bool drop = i > 0 && e - secs[i - 1].Energy > 0.3;
				if (i > 0) hue += drop && style != MusicShape.Style.Gentle ? 0.33 : step * (rng.NextDouble() < 0.5 ? 1 : -1);
				// the background: top and bottom, brighter and pulsing where it is loud
				Color top = Hsv(hue, sat, 0.05 + 0.15 * e), bottom = Hsv(hue + 0.06, sat, 0.14 + (style == MusicShape.Style.Wild ? 0.5 : 0.36) * e);
				d.Background.Add(new BackKey { Beat = a, Colors = new[] { Hex(top), Hex(top), Hex(bottom), Hex(bottom) }, Lerp = true, Pulse = e >= 0.6 && style != MusicShape.Style.Gentle });
				// the fog, the colour of the bottom, thicker where it is quiet
				d.FogKeys.Add(new FogKey { Beat = a, On = true, Density = Math.Round(0.016 - 0.008 * e, 4), Color = Hex(bottom * 0.6f), Blend = true });
				// a screen effect where it is loud
				if (e >= (style == MusicShape.Style.Gentle ? 0.8 : 0.6))
					d.Effects.Add(new FxCue { Beat = a, Effect = fx[rng.Next(fx.Length)], Color = HexA(Hsv(hue + 0.5, 0.3, 1), 0x4c) });
				else if (d.Effects.Count > 0 && d.Effects[d.Effects.Count - 1].Effect != "off")
					d.Effects.Add(new FxCue { Beat = a, Effect = "off" });
				// particles: drifting where it is quiet, a ring or a grid where it is loud
				if (style == MusicShape.Style.Gentle && e < 0.35) d.Particles.Add(new ParticleCue { Beat = a, Mode = "off" });
				else d.Particles.Add(new ParticleCue {
					Beat = a, Mode = e < 0.6 ? "scatter" : style == MusicShape.Style.Wild && rng.Next(2) == 0 ? "grid" : "circle",
					Sprite = 1 + rng.Next(5), Every = e < 0.6 ? 1 : style == MusicShape.Style.Wild ? 0.25 : 0.5, Life = 8,
					Size = e < 0.6 ? 100 : 140, Color = HexA(Hsv(hue + 0.12, 0.4, 1), 0x7f)
				});
				// scenery: floaters where it is quiet, pillars, then rings (and arches, wild) as it gets louder
				List<int> kits = new List<int>();
				if (e < 0.35) { if (style != MusicShape.Style.Gentle) kits.Add(4); }
				else if (e < 0.65) kits.Add(0);
				else { kits.Add(1); if (style == MusicShape.Style.Wild) kits.Add(3); else kits.Add(0); }
				foreach (int k in kits) {
					if (models[k] == null) continue;
					StageObject o = GenKit(k, models[k], Math.Max(0, a), b);   // (whole beats from 0 on, as an author would set them)
					if (k == 1 || k == 3) o.Color = Hex(Hsv(hue + 0.5, 0.5, 1));
					d.Objects.Add(o);
					made++;
				}
			}
			// stars over the whole song
			if (models[5] != null && style != MusicShape.Style.Gentle) {
				StageObject st = GenKit(5, models[5], Math.Max(0, secs[0].Beat), end);
				st.Scatter = style == MusicShape.Style.Wild ? 48 : 24;
				d.Objects.Add(st);
				made++;
			}
			d.Background.Sort((x, y) => x.Beat.CompareTo(y.Beat));
			d.FogOn = true;
			selObj = -1;
			selCue = -1;
			StageChanged();
			int effects = d.Effects.FindAll(f => f.Effect != "off").Count;
			Say(string.Format("Made a {0} stage for the song's {1}: colours, fog, {2}, particles and {3} of scenery. Again makes another one; change any part you like.",
			                  style.ToString().ToLowerInvariant(), Many(secs.Count, "section"), Many(effects, "screen effect"), Many(made, "set")));
		}
	}
}
