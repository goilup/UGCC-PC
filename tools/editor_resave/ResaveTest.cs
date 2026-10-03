// ResaveTest.cs -- the stage editor's save, checked on imported projects: each project in <from> is read
// as the editor reads it (StageProject.Load) and saved as the editor saves it, with every course, camera
// and stage (the song's and each difficulty's own) written from the editor's models, into <to>.  With
// --whole every camera key and course point is written whole too, as if each had been changed in the
// editor (else those not changed come back as they were read).
// import_roundtrip --projects <to> then builds them and compares them with the game's own charts.
//   resave_test <from projects folder> <to folder> [--whole]
using System;
using System.IO;

namespace Ugcc
{
	static class ResaveTest
	{
		static int Main(string[] args)
		{
			if (args.Length < 2) { Console.Error.WriteLine("usage: resave_test <from projects folder> <to folder> [--whole]"); return 2; }
			bool whole = args.Length > 2 && args[2] == "--whole";
			int done = 0, failed = 0, notes = 0, written = 0, keys = 0, points = 0;
			Directory.CreateDirectory(args[1]);
			foreach (string dir in Directory.GetDirectories(args[0], "*.ugcproj")) {
				string name = Path.GetFileName(dir);
				try {
					StageProject p = StageProject.Load(dir);
					foreach (string s in p.LoadNotes) Console.WriteLine("  " + name + ": " + s);
					notes += p.LoadNotes.Count;
					for (int i = 0; i < 5; i++) {
						// every part from its model: what the editor writes once it is changed there
						if (p.CourseParts[i] != null && p.CourseParts[i].Model != null) {
							p.CourseParts[i].Edited = true; written++;
							if (whole && p.CourseParts[i].Model.Points != null) foreach (CoursePoint c in p.CourseParts[i].Model.Points) { c.Edited = true; points++; }
						}
						if (p.CameraParts[i] != null && p.CameraParts[i].Model != null) {
							p.CameraParts[i].Edited = true; written++;
							if (whole && p.CameraParts[i].Model.Keys != null) foreach (CamKey k in p.CameraParts[i].Model.Keys) { k.Edited = true; keys++; }
						}
						if (p.StageParts[i] != null && p.StageParts[i].Model != null) { p.StageParts[i].Edited = true; written++; }
					}
					p.Folder = Path.Combine(args[1], name);
					// an earlier run's charts and difficulties' own files go first (this project may not have them all)
					if (Directory.Exists(p.Folder))
						foreach (string f in Directory.GetFiles(p.Folder, "*.json", SearchOption.AllDirectories)) File.Delete(f);
					p.Save();
					done++;
				} catch (Exception e) {
					Console.WriteLine("  " + name + ": " + e.GetType().Name + ": " + e.Message);
					failed++;
				}
			}
			Console.WriteLine(done + " projects saved again (" + written + " course, camera and stage files from the editor's models" +
			                  (whole ? ", " + keys + " camera keys and " + points + " course points written whole" : "") + "), " + failed + " failed, " + notes + " load notes");
			return failed > 0 || notes > 0 ? 1 : 0;
		}
	}
}
