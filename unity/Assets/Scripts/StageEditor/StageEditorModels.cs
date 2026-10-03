// StageEditorModels.cs -- the STAGE tab's own models: a model of the author's
// (.obj, .gltf / .glb, or a .tumo) imported into the project's models/ folder
// and named in stage.json; the build makes it into the games' own .tumo
// (core mesh.c, tumo.c) and puts it beside the song's charts, where UGCC looks
// first.  The library shows it beside the game's, turning, with its numbers
// and what the real games would make of it: within their limits, or for a
// stage made for UGCC only.
using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using Ugcc.Core;

namespace Ugcc
{
	public sealed partial class StageEditor
	{
		bool libOwn;                                              // the library shows the author's own models
		readonly Dictionary<string, ModelImport> ownInfo = new Dictionary<string, ModelImport>();
		Vector2 ownIssuesScroll;

		string OwnKey(OwnModel m) { return m.Name + "|" + m.File + "|" + m.Scale + "|" + m.ZUp + "|" + m.Mirror; }

		string OwnPreviewPath(OwnModel m) { return Path.Combine(DataDir, "models", p.Name, m.Name + ".tumo"); }

		/// <summary>The model made into a .tumo (cached by its file and options): the numbers, the checks, the preview's file.</summary>
		ModelImport OwnMade(OwnModel m)
		{
			ModelImport r;
			string k = OwnKey(m);
			if (ownInfo.TryGetValue(k, out r)) return r;
			string src = Path.IsPathRooted(m.File) ? m.File : Path.Combine(p.Folder, m.File.Replace('/', Path.DirectorySeparatorChar));
			string dst = OwnPreviewPath(m);
			Directory.CreateDirectory(Path.GetDirectoryName(dst));
			r = ModelImport.Run(src, m.Scale, m.ZUp, m.Mirror, dst);
			ownInfo[k] = r;
			return r;
		}

		static string SafeName(string s)
		{
			System.Text.StringBuilder b = new System.Text.StringBuilder();
			foreach (char c in s) if (b.Length < 25 && (char.IsLetterOrDigit(c) && c < 128 || c == '_' || c == '-')) b.Append(c);
			return b.Length > 0 ? b.ToString() : "model";
		}

		/// <summary>A model file of the author's into the project (models/, with a .gltf's buffers), named in stage.json.</summary>
		void ImportModel()
		{
			string f = FolderPicker.PickFile("Choose a model", null, "Models (OBJ, glTF, GLB, .tumo)", "*.obj;*.gltf;*.glb;*.tumo");
			if (string.IsNullOrEmpty(f)) return;
			ImportModelFile(f);
		}

		/// <summary>(Also the autotest's way in.) The model's name in the project, or null.</summary>
		string ImportModelFile(string f)
		{
			try {
				string dir = Path.Combine(p.Folder, "models");
				Directory.CreateDirectory(dir);
				string name = SafeName(Path.GetFileNameWithoutExtension(f)), n0 = name;
				for (int i = 2; StageD.Own(name) != null; i++) name = n0.Substring(0, Math.Min(n0.Length, 22)) + "_" + i;
				string file = Path.GetFileName(f), dst = Path.Combine(dir, file);
				for (int i = 2; File.Exists(dst) && !SamePath(dst, f); i++) { file = Path.GetFileNameWithoutExtension(f) + "_" + i + Path.GetExtension(f); dst = Path.Combine(dir, file); }
				if (!SamePath(dst, f)) File.Copy(f, dst);
				// a .gltf's buffers and pictures beside it, by their relative paths
				if (f.EndsWith(".gltf", StringComparison.OrdinalIgnoreCase)) {
					JObj j = Json.Parse(File.ReadAllText(f)) as JObj;
					foreach (string key in new[] { "buffers", "images" }) {
						List<object> list = j != null ? j.Arr(key) : null;
						if (list == null) continue;
						foreach (object o in list) {
							string uri = o is JObj ? ((JObj)o).Str("uri", "") : "";
							if (uri.Length == 0 || uri.StartsWith("data:") || Path.IsPathRooted(uri) || uri.Contains("..")) continue;
							string from = Path.Combine(Path.GetDirectoryName(f), Uri.UnescapeDataString(uri)), to = Path.Combine(dir, Uri.UnescapeDataString(uri));
							if (!File.Exists(from) || File.Exists(to)) continue;
							Directory.CreateDirectory(Path.GetDirectoryName(to));
							File.Copy(from, to);
						}
					}
				}
				Changing();
				OwnModel m = new OwnModel { Name = name, File = "models/" + file, Tag = UnityEngine.Random.Range(0, 65536).ToString("x4") };
				StageD.Models.Add(m);
				StageChanged();
				libOwn = true;
				libPick = name;
				ModelImport r = OwnMade(m);
				if (!r.Ok) Say("Imported " + name + ", but it can't be read: " + r.Error, true);
				else Say(string.Format("Imported {0}: {1:N0} vertices, {2:N0} triangles, {3:N0} lines. {4}", name, r.Report.Vertices, r.Report.Triangles, r.Report.Segments,
				                       r.FitsGames ? "It fits the real games' limits." : "It goes past the real games' limits, so a stage using it only plays in UGCC."), !r.FitsGames && !p.UgccOnly);
				return name;
			} catch (Exception e) {
				Say("Couldn't import it: " + e.Message, true);
				return null;
			}
		}

		/// <summary>One of UGCC's own shapes (UgccShapes) into the project, as a model of the author's; its name, or null.</summary>
		string AddShape(string shape)
		{
			OwnModel had = StageD.Own(shape);
			if (had != null && had.File == "models/" + shape + ".obj") { libOwn = true; libPick = shape; return shape; }
			try {
				string tmp = Path.Combine(DataDir, "shapes", shape + ".obj");
				Directory.CreateDirectory(Path.GetDirectoryName(tmp));
				File.WriteAllText(tmp, UgccShapes.Obj(shape));
				return ImportModelFile(tmp);
			} catch (Exception e) {
				Say("Couldn't add the " + shape + ": " + e.Message, true);
				return null;
			}
		}

		/// <summary>The library's own side: the list, the picked one turning with its numbers, options and checks.</summary>
		void OwnLibrary(Rect r, float x, float y, float w)
		{
			Rect listR = new Rect(x, y, w * 0.4f, r.yMax - y - 70 * u - 120 * u);
			float rh = 34 * u;
			if (StageD.Models.Count == 0)
				Ui.Para(new Rect(listR.x, listR.y, listR.width, 160 * u), "No models yet. Import an .obj, glTF (.gltf, .glb) or .tumo file, or add one of UGCC's shapes below. Models are saved in the project's models folder and travel with the stage.", 18 * u, Theme.PanelLabel, TextAnchor.UpperLeft);
			// UGCC's shapes: a stage without any game data or 3D files of one's own
			float sy = listR.yMax + 10 * u, bw = (listR.width - 3 * 8 * u) / 4f;
			Ui.Fit(new Rect(listR.x, sy, listR.width, 26 * u), "UGCC'S SHAPES", 15 * u, Theme.PanelLabel, TextAnchor.MiddleLeft, true);
			for (int i = 0; i < UgccShapes.Names.Length; i++)
				if (Button(new Rect(listR.x + (i % 4) * (bw + 8 * u), sy + 30 * u + (i / 4) * 42 * u, bw, 36 * u), UgccShapes.Names[i].ToUpperInvariant())) AddShape(UgccShapes.Names[i]);
			libScroll = GUI.BeginScrollView(listR, libScroll, new Rect(0, 0, listR.width - 20 * u, StageD.Models.Count * rh), GUIStyle.none, GUI.skin.verticalScrollbar);
			for (int i = 0; i < StageD.Models.Count; i++) {
				OwnModel m = StageD.Models[i];
				ModelImport mi;
				string tag = ownInfo.TryGetValue(OwnKey(m), out mi) ? (!mi.Ok ? "   (can't be read)" : mi.FitsGames ? "" : "   UGCC only") : "";
				if (RowButton(new Rect(0, i * rh, listR.width - 24 * u, rh - 2 * u), m.Name + tag, m.Name == libPick)) libPick = m.Name;
			}
			GUI.EndScrollView();

			Rect info = new Rect(listR.xMax + 20 * u, listR.y, r.xMax - listR.xMax - 40 * u, listR.height);
			OwnModel sel = libPick != null ? StageD.Own(libPick) : null;
			Ui.Fill(info, new Color(0.03f, 0.04f, 0.1f));
			if (sel != null) {
				ModelImport made = OwnMade(sel);
				float py = info.y + 10 * u, px = info.x + 14 * u, pw = info.width - 28 * u, half = info.height * 0.5f;
				Rect view = new Rect(info.x, info.y, info.width, half);
				if (made.Ok) {
					string path = OwnPreviewPath(sel);
					if (libInfoName != path + OwnKey(sel)) {
						libInfoName = path + OwnKey(sel);
						libVerts = null;
						libEdges = null;
						if (Game.FileModelInfo(path, out libInfo)) {
							libVerts = new float[libInfo.VertexCount * 3];
							libEdges = new int[libInfo.EdgeIndexCount];
							int[] tris = new int[libInfo.TriIndexCount], lines = new int[libInfo.LineIndexCount];
							if (!Game.FileModelData(path, libVerts, tris, lines, libEdges)) libVerts = null;
						}
					}
					if (libVerts != null) DrawTurning(view, libVerts, libEdges, libInfo);
				} else Ui.Fit(view, "This model can't be read: " + made.Error, 18 * u, Theme.Error, TextAnchor.MiddleCenter);
				py = info.y + half + 8 * u;
				Ui.Fit(new Rect(px, py, pw, 28 * u), sel.Name + "   ·   " + sel.File, 18 * u, Color.white, TextAnchor.MiddleLeft, true);
				py += 32 * u;
				if (made.Ok) {
					Vector3 a = new Vector3(made.Report.BboxMin[0], made.Report.BboxMin[1], made.Report.BboxMin[2]), b = new Vector3(made.Report.BboxMax[0], made.Report.BboxMax[1], made.Report.BboxMax[2]), size = b - a;
					Ui.Fit(new Rect(px, py, pw, 26 * u), string.Format("{0:N0} vertices, {1:N0} triangles, {2:N0} lines   ·   {3:0.#} x {4:0.#} x {5:0.#}   ·   {6:N0} bytes as a .tumo",
					       made.Report.Vertices, made.Report.Triangles, made.Report.Segments, size.x, size.y, size.z, made.Report.Bytes), 15 * u, Theme.PanelLabel, TextAnchor.MiddleLeft);
					py += 30 * u;
					Ui.Fit(new Rect(px, py, pw, 26 * u), made.FitsGames ? "Fits the real games' limits." : "Goes past the real games' limits, so a stage using it only plays in UGCC" + (p.UgccOnly ? "." : " (set Made for to UGCC only on the SONG tab)."),
					       16 * u, made.FitsGames ? new Color(0.45f, 0.9f, 0.55f) : p.UgccOnly ? Theme.Accent : Theme.Error, TextAnchor.MiddleLeft, true);
					py += 32 * u;
				}
				// its options: they change the made model, not the file
				double v;
				Label(new Rect(px, py, 70 * u, 36 * u), "Scale", true);
				if (Number(new Rect(px + 70 * u, py, 230 * u, 36 * u), "ownscale", sel.Scale, 0.5, 0.0001, 100000, "0.####", out v)) { Changing(); sel.Scale = v; StageChanged(); }
				if (Toggle(new Rect(px + 310 * u, py, 120 * u, 36 * u), "Z up", sel.ZUp)) { Changing(); sel.ZUp = !sel.ZUp; StageChanged(); }
				if (Toggle(new Rect(px + 440 * u, py, 120 * u, 36 * u), "Mirror", sel.Mirror)) { Changing(); sel.Mirror = !sel.Mirror; StageChanged(); }
				if (Button(new Rect(info.xMax - 134 * u, py, 120 * u, 36 * u), "Remove")) {
					int users = StageD.Objects.FindAll(o => o.Model == sel.Name).Count;
					if (users > 0) Say(sel.Name + " is used by " + users + " object" + (users == 1 ? "" : "s") + ". Change or delete them first.", true);
					else { Changing(); StageD.Models.Remove(sel); libPick = null; StageChanged(); Say("Removed " + sel.Name + ". Its file stays in the models folder."); }
				}
				py += 46 * u;
				// what the checks said
				Rect lr = new Rect(px, py, pw, info.yMax - py - 8 * u);
				ownIssuesScroll = GUI.BeginScrollView(lr, ownIssuesScroll, new Rect(0, 0, lr.width - 20 * u, made.Issues.Count * 24 * u), GUIStyle.none, GUI.skin.verticalScrollbar);
				for (int i = 0; i < made.Issues.Count; i++) {
					BuildIssue x0 = made.Issues[i];
					Ui.Fit(new Rect(0, i * 24 * u, lr.width - 24 * u, 22 * u), (x0.Severity == 2 ? "ERROR  " : x0.Severity == 1 ? "warning  " : "") + x0.Text, 14 * u,
					       x0.Severity == 2 ? Theme.Error : x0.Severity == 1 ? Theme.Accent : Theme.PanelLabel, TextAnchor.MiddleLeft);
				}
				GUI.EndScrollView();
			}
			if (Button(new Rect(r.xMax - 360 * u, r.yMax - 58 * u, 170 * u, 44 * u), "Use it", false, sel != null && OwnMade(sel).Ok)) {
				libOpen = false;
				if (libDone != null) libDone(sel.Name);
			}
			if (Button(new Rect(r.xMax - 180 * u, r.yMax - 58 * u, 160 * u, 44 * u), "Cancel")) libOpen = false;
		}

		/// <summary>A model's edges (or lines, or triangles' sides), turning, fitted into r.</summary>
		void DrawTurning(Rect r, float[] verts, int[] edges, ModelInfo mi)
		{
			Vector3 a = new Vector3(mi.MinX, mi.MinY, mi.MinZ), b = new Vector3(mi.MaxX, mi.MaxY, mi.MaxZ), c = (a + b) * 0.5f;
			float s = Mathf.Min(r.width, r.height) * 0.42f / Mathf.Max(0.001f, (b - a).magnitude * 0.5f);
			Quaternion q = Quaternion.Euler(-20f, Time.realtimeSinceStartup * 40f, 0f);
			Vector2 o = r.center;
			int lim = Mathf.Min(edges.Length / 2, 6000);
			for (int i = 0; i < lim; i++) {
				Vector3 p0 = q * (new Vector3(verts[edges[2 * i] * 3], verts[edges[2 * i] * 3 + 1], verts[edges[2 * i] * 3 + 2]) - c);
				Vector3 p1 = q * (new Vector3(verts[edges[2 * i + 1] * 3], verts[edges[2 * i + 1] * 3 + 1], verts[edges[2 * i + 1] * 3 + 2]) - c);
				Ui.Line(o + new Vector2(-p0.x, -p0.y) * s, o + new Vector2(-p1.x, -p1.y) * s, Theme.A(Theme.RailAhead, 0.8f), 1.2f * u);
			}
		}
	}
}
