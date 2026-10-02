// BuildTools.cs -- the project's builds, from the menu (UGCC > ...) or the
// command line:
//   Unity.exe -batchmode -quit -projectPath unity -executeMethod Ugcc.EditorTools.BuildTools.BuildWindows   (or .BuildLinux)
// The build goes to unity/Builds/Windows/UGCC-PC.exe (-ugccBuildDir <name>: to
// unity/Builds/<name>/ instead, e.g. a second copy while another runs).  The
// one scene is an empty boot scene; GameMain builds everything from code.
using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Ugcc.EditorTools
{
	public static class BuildTools
	{
		const string BootScene = "Assets/Scenes/Boot.unity";

		[MenuItem("UGCC/Build Windows (x64)")]
		public static void BuildWindows() { Build(BuildTarget.StandaloneWindows64, Path.Combine(DirArg("Windows"), "UGCC-PC.exe")); }

		/// <summary>The -ugccBuildDir argument, else `fallback`.</summary>
		static string DirArg(string fallback)
		{
			string[] a = System.Environment.GetCommandLineArgs();
			for (int i = 0; i + 1 < a.Length; i++) if (a[i] == "-ugccBuildDir" && a[i + 1].Length > 0) return a[i + 1];
			return fallback;
		}

		/// <summary>The Linux player (unity/Builds/Linux/UGCC-PC.x86_64): the core built by core/build.sh
		/// (build/libugcc_core.so) is copied into Assets/Plugins/x86_64 first.</summary>
		[MenuItem("UGCC/Build Linux (x64)")]
		public static void BuildLinux()
		{
			string so = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "build", "libugcc_core.so"));
			string dst = Path.Combine(Application.dataPath, "Plugins", "x86_64", "libugcc_core.so");
			if (File.Exists(so)) {
				File.Copy(so, dst, true);
				AssetDatabase.ImportAsset("Assets/Plugins/x86_64/libugcc_core.so", ImportAssetOptions.ForceUpdate);
			} else if (!File.Exists(dst)) {
				Debug.LogError("UGCC build: no build/libugcc_core.so (sh core/build.sh on Linux or WSL)");
				if (Application.isBatchMode) EditorApplication.Exit(1);
				return;
			}
			Build(BuildTarget.StandaloneLinux64, Path.Combine("Linux", "UGCC-PC.x86_64"));
		}

		static void Build(BuildTarget target, string rel)
		{
			EnsureBootScene();
			string exe = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Builds", rel));
			BuildPlayerOptions o = new BuildPlayerOptions {
				scenes = new[] { BootScene },
				locationPathName = exe,
				target = target,
				options = BuildOptions.None
			};
			// the version goes in the stamp, not PlayerSettings (setting those re-saves ProjectSettings.asset)
			string version = ReadVersion();
			BuildReport r = BuildPipeline.BuildPlayer(o);
			if (r.summary.result == BuildResult.Succeeded) Stamp(exe, version);
			Debug.Log("UGCC build: " + r.summary.result + ", " + r.summary.totalErrors + " error(s), " + exe + ", v" + version);
			if (Application.isBatchMode && r.summary.result != BuildResult.Succeeded) EditorApplication.Exit(1);
		}

		static string RepoRoot { get { return Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..")); } }

		/// <summary>VERSION at the repository's root (docs/releasing.md), "0.0.0" when it is not there.</summary>
		static string ReadVersion()
		{
			string p = Path.Combine(RepoRoot, "VERSION");
			return File.Exists(p) ? File.ReadAllText(p).Trim() : "0.0.0";
		}

		/// <summary>Which build this is, beside the player's data (StreamingAssets/build.txt, read by
		/// BuildInfo.cs): the version, the commit, whether the tree had changes, the day.</summary>
		static void Stamp(string exe, string version)
		{
			string commit = Git("rev-parse --short HEAD").Trim(), changes = Git("status --porcelain").Trim();
			string dir = Path.Combine(Path.GetDirectoryName(exe), Path.GetFileNameWithoutExtension(exe) + "_Data", "StreamingAssets");
			Directory.CreateDirectory(dir);
			File.WriteAllText(Path.Combine(dir, "build.txt"),
				"version=" + version + "\ncommit=" + commit + "\ndirty=" + (changes.Length > 0 ? "1" : "0") +
				"\nbuilt=" + System.DateTime.Now.ToString("yyyy-MM-dd") + "\n");
			Debug.Log("UGCC build: stamped v" + version + " (" + (commit.Length > 0 ? commit : "no git") + (changes.Length > 0 ? " + changes" : "") + ")");
		}

		static string Git(string args)
		{
			try {
				System.Diagnostics.ProcessStartInfo si = new System.Diagnostics.ProcessStartInfo("git", "-C \"" + RepoRoot + "\" " + args) {
					UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true
				};
				using (System.Diagnostics.Process p = System.Diagnostics.Process.Start(si)) {
					string s = p.StandardOutput.ReadToEnd();
					p.WaitForExit();
					return p.ExitCode == 0 ? s : "";
				}
			} catch (System.Exception) {
				return "";
			}
		}

		[MenuItem("UGCC/Create Boot Scene")]
		public static void EnsureBootScene()
		{
			if (!File.Exists(BootScene)) {
				Directory.CreateDirectory(Path.GetDirectoryName(BootScene));
				var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
				EditorSceneManager.SaveScene(scene, BootScene);
			}
			EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(BootScene, true) };
		}
	}

	/// <summary>The core (Assets/Plugins/x86_64/ugcc_core.dll, built by core/build.ps1)
	/// is a 64-bit Windows plugin for the editor and the player.</summary>
	public sealed class CorePluginImport : AssetPostprocessor
	{
		void OnPreprocessAsset()
		{
			PluginImporter p = assetImporter as PluginImporter;
			if (p == null) return;
			if (assetPath.EndsWith("/libugcc_core.so")) {
				// the Linux player's core (not the editor's: the editor here is Windows)
				p.SetCompatibleWithAnyPlatform(false);
				p.SetCompatibleWithEditor(false);
				p.SetCompatibleWithPlatform(BuildTarget.StandaloneLinux64, true);
				p.SetPlatformData(BuildTarget.StandaloneLinux64, "CPU", "x86_64");
				return;
			}
			if (!assetPath.EndsWith("/ugcc_core.dll")) return;
			p.SetCompatibleWithAnyPlatform(false);
			p.SetCompatibleWithEditor(true);
			p.SetEditorData("CPU", "x86_64");
			p.SetEditorData("OS", "Windows");
			p.SetCompatibleWithPlatform(BuildTarget.StandaloneWindows64, true);
			p.SetPlatformData(BuildTarget.StandaloneWindows64, "CPU", "x86_64");
			p.SetCompatibleWithPlatform(BuildTarget.StandaloneWindows, false);
		}
	}
}
