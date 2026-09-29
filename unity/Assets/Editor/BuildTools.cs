// BuildTools.cs -- the project's builds, from the menu (UGCC > ...) or the
// command line:
//   Unity.exe -batchmode -quit -projectPath unity -executeMethod Ugcc.EditorTools.BuildTools.BuildWindows
// The build goes to unity/Builds/Windows/UGCC-PC.exe.  The one scene is an
// empty boot scene; GameMain builds everything from code at start-up.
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
		public static void BuildWindows()
		{
			EnsureBootScene();
			string exe = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Builds", "Windows", "UGCC-PC.exe"));
			BuildPlayerOptions o = new BuildPlayerOptions {
				scenes = new[] { BootScene },
				locationPathName = exe,
				target = BuildTarget.StandaloneWindows64,
				options = BuildOptions.None
			};
			BuildReport r = BuildPipeline.BuildPlayer(o);
			Debug.Log("UGCC build: " + r.summary.result + ", " + r.summary.totalErrors + " error(s), " + exe);
			if (Application.isBatchMode && r.summary.result != BuildResult.Succeeded) EditorApplication.Exit(1);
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
			if (!assetPath.EndsWith("/ugcc_core.dll")) return;
			PluginImporter p = assetImporter as PluginImporter;
			if (p == null) return;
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
