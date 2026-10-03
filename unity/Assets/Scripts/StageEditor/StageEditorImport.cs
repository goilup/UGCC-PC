// StageEditorImport.cs -- the start page's "From a game's song": a song of
// the game in use (the arcade's or Wai Wai Party's) made into a stage project
// (core importer.h; docs/stage-project.md, "Importing a game's song") and
// opened, to change it or to see how it is made.  Its charts, course, camera
// and stage come over as the game has them (a difficulty's own files where
// they differ); the music and the hit tracks are named where they are in the
// game folder (nothing of the game is copied but the jacket, made a PNG).
using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using Ugcc.Core;
using Ev = UnityEngine.Event;

namespace Ugcc
{
	public sealed partial class StageEditor
	{
		bool impOpen;
		string impFilter = "";
		int impStyle;                         // 0 Standard, 1 Active (Wai Wai Party)
		Vector2 impScroll;

		/// <summary>A real game's data is open: its songs can be imported.</summary>
		bool CanImport { get { Game g = game(); return g != null && g.HasData; } }

		readonly Dictionary<string, bool> impHad = new Dictionary<string, bool>();   // folder: an import is there (the list asks every frame)

		/// <summary>The folder an earlier import of the song made (the core's name for it, its project.json naming
		/// where it was "imported" from), or null.</summary>
		string ImportedFolder(Song s, int style, string root = null)
		{
			string name = s.Short.Length > 0 ? s.Short : s.Title;
			char[] bad = { '<', '>', ':', '"', '/', '\\', '|', '?', '*' };
			char[] c = name.ToCharArray();
			for (int i = 0; i < c.Length; i++) if (c[i] < ' ' || Array.IndexOf(bad, c[i]) >= 0) c[i] = '_';
			name = new string(c).TrimEnd(' ', '.');
			if (name.Length == 0) name = "song";
			string dir = Path.Combine(root ?? ProjectRoots[0], name + (style == 1 ? " (Active)" : "") + ".ugcproj");
			bool had;
			if (!impHad.TryGetValue(dir, out had)) {
				string pj = Path.Combine(dir, "project.json");
				try { had = File.Exists(pj) && File.ReadAllText(pj).Contains("\"imported\""); } catch (IOException) { had = false; }
				impHad[dir] = had;
			}
			return had ? dir : null;
		}

		void ImportPage(Rect area)
		{
			Game g = game();
			Panel(area);
			float x = area.x + 24 * u, y = area.y + 18 * u, w = area.width - 48 * u;
			Ui.Text(new Rect(x, y, w, 40 * u), "Import from game", 30 * u, Theme.PanelText, TextAnchor.MiddleLeft, true);   // (Back, top right, returns)
			y += 50 * u;
			if (g == null || !g.HasData) { Ui.Fit(new Rect(x, y, w, 40 * u), "Choose a game folder on the title screen first.", 20 * u, Theme.PanelLabel, TextAnchor.MiddleLeft); return; }
			Ui.Para(new Rect(x, y, w, 52 * u), "Click a song to turn it into a project in " + ProjectRoots[0] + ", with its charts, course, camera and stage exactly as in " + g.KindName + "." +
			       " The music and hit tracks are played from the game folder; only the jacket is copied.", 18 * u, Theme.PanelLabel, TextAnchor.UpperLeft);
			y += 60 * u;
			impFilter = Field(new Rect(x, y, Mathf.Min(560 * u, w * 0.5f), 44 * u), impFilter, "impfilter");
			float bx = x + Mathf.Min(560 * u, w * 0.5f) + 16 * u;
			bool wwp = g.Info.Kind == GameKind.WaiWaiParty;
			if (wwp) {
				if (Tab(new Rect(bx, y, 190 * u, 44 * u), "STANDARD", impStyle == 0)) impStyle = 0;
				if (Tab(new Rect(bx + 196 * u, y, 190 * u, 44 * u), "ACTIVE", impStyle == 1)) impStyle = 1;
			} else impStyle = 0;
			Ui.Fit(new Rect(x + w * 0.62f, y, w * 0.38f, 44 * u), "Shift+click imports a fresh copy", 16 * u, Theme.PanelLabel, TextAnchor.MiddleRight);
			y += 58 * u;

			string f = impFilter.Trim().ToLowerInvariant();
			List<Song> shown = new List<Song>();
			foreach (Song s in g.Songs) {
				if (s.IsCustom || !s.Info.HasStyle(impStyle)) continue;
				if (f.Length > 0 && s.Title.ToLowerInvariant().IndexOf(f, StringComparison.Ordinal) < 0 && s.Artist.ToLowerInvariant().IndexOf(f, StringComparison.Ordinal) < 0 &&
				    s.Short.ToLowerInvariant().IndexOf(f, StringComparison.Ordinal) < 0) continue;
				shown.Add(s);
			}
			Rect listR = new Rect(x, y, w, area.yMax - y - 16 * u);
			float rh = 66 * u;
			Jackets.Pump(4f);
			impScroll = GUI.BeginScrollView(listR, impScroll, new Rect(0, 0, listR.width - 20 * u, shown.Count * rh), GUIStyle.none, GUI.skin.verticalScrollbar);
			Song pick = null;
			for (int i = 0; i < shown.Count; i++) {
				float ry = i * rh;
				if (ry + rh < impScroll.y || ry > impScroll.y + listR.height) continue;
				Song s = shown[i];
				Rect row = new Rect(0, ry, listR.width - 24 * u, rh - 6 * u);
				string levels = "";
				for (int d = 0; d < 4; d++) if (s.Info.HasChart(impStyle * 4 + d)) levels += "   " + DiffName(d) + " " + s.Info.Level(impStyle * 4 + d);
				string had = ImportedFolder(s, impStyle) != null ? "   ·   imported" : "";
				if (RowButton(row, "", false)) pick = s;
				Jackets.Draw(new Rect(row.x + 6 * u, row.y + 4 * u, row.height - 8 * u, row.height - 8 * u), s);
				float tx = row.x + row.height + 10 * u, tw = row.width - row.height - 20 * u;
				Ui.Fit(new Rect(tx, row.y + 4 * u, tw, row.height * 0.5f), s.Title, 20 * u, Theme.PanelText, TextAnchor.MiddleLeft, true);
				Ui.Fit(new Rect(tx, row.y + row.height * 0.5f, tw, row.height * 0.45f), s.Artist + "   ·" + levels + had, 16 * u, Theme.PanelLabel, TextAnchor.MiddleLeft);
			}
			GUI.EndScrollView();
			if (shown.Count == 0) Ui.Fit(new Rect(x, y, w, 40 * u), f.Length > 0 ? "No songs match." : "No songs with these charts.", 20 * u, Theme.PanelLabel, TextAnchor.MiddleLeft);
			if (pick != null) ImportSong(pick, impStyle, Ev.current.shift);
		}

		/// <summary>The song made into a project in `root` (null: ProjectRoots[0]; or the earlier import of it opened, unless
		/// `fresh`), then opened.</summary>
		void ImportSong(Song s, int style, bool fresh, string root = null)
		{
			root = root ?? ProjectRoots[0];
			string had = ImportedFolder(s, style, root);
			if (had != null && !fresh) {
				impOpen = false;
				OpenProject(had);
				if (p != null) Say("Opened your earlier import of " + s.Title + ". Shift+click it in the list to import a fresh copy.");
				return;
			}
			try {
				Directory.CreateDirectory(root);
				impHad.Clear();
				BuildReport r = BuildReport.Import(game(), s.Index, style, root);
				if (!r.Ok) {
					string why = "the import failed";
					foreach (BuildIssue x in r.Issues) if (x.Severity == 2) { why = x.Text; break; }
					Say("Couldn't import " + s.Title + ": " + why, true);
					return;
				}
				byte[] png = Jackets.Png(s);
				if (png != null) {
					// the game's jacket, a PNG in the project (the export puts it back in the game's form)
					Directory.CreateDirectory(Path.Combine(r.Folder, "art"));
					File.WriteAllBytes(Path.Combine(r.Folder, "art", "jacket.png"), png);
					StageProject np = StageProject.Load(r.Folder);
					np.Jacket = "art/jacket.png";
					np.Save();
				}
				impOpen = false;
				ScanProjects();
				OpenProject(r.Folder);
				if (p == null) return;
				string own = "";
				for (int d = 0; d < 4; d++) if (p.OwnFiles(d).Length > 0) own += (own.Length > 0 ? ", " : "") + DiffName(d);
				Say("Imported " + s.Title + " as " + p.Name + (own.Length > 0 ? " (" + own + " with a course, camera or stage of its own)" : "") + ". The music plays from the game's folder.");
			} catch (Exception e) {
				Say("Couldn't import " + s.Title + ": " + e.Message, true);
			}
		}
	}
}
