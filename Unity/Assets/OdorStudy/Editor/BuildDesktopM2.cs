using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace OdorStudy.Editor
{
    public static class BuildDesktopM2
    {
        private const string ScenePath = "Assets/OdorStudy/Scenes/Greenhouse.unity";
        private const string OutputPath = "Builds/M2/Greenhouse.exe";
        private const string RevisionPath = "Assets/StreamingAssets/BuildRevision.txt";

        [MenuItem("Tools/Odor Study/Build Desktop Prototype")]
        public static void Build()
        {
            BuildPlayer(OutputPath);
        }

        internal static void BuildPlayer(string outputPath, string productName = "Greenhouse")
        {
            BuildGreenhouse.Build();
            PlayerSettings.productName = productName;
            PlayerSettings.runInBackground = true;
            PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
            PlayerSettings.defaultScreenWidth = 1280;
            PlayerSettings.defaultScreenHeight = 720;
            StampBuildRevision();

            Directory.CreateDirectory(Path.GetDirectoryName(outputPath));
            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = new[] { ScenePath },
                locationPathName = outputPath,
                target = BuildTarget.StandaloneWindows64,
                options = BuildOptions.StrictMode
            });

            if (report.summary.result != BuildResult.Succeeded)
                throw new InvalidOperationException($"Desktop build ended with {report.summary.result}.");

            Debug.Log($"Desktop prototype built at {Path.GetFullPath(outputPath)}");
        }

        private static void StampBuildRevision()
        {
            string revision = "unknown";
            try
            {
                using (var git = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = "git",
                    Arguments = "rev-parse HEAD",
                    WorkingDirectory = Path.GetDirectoryName(Application.dataPath),
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                }))
                {
                    if (git != null && !git.WaitForExit(3000))
                        git.Kill();
                    else if (git != null && git.ExitCode == 0)
                        revision = git.StandardOutput.ReadToEnd().Trim();
                }
            }
            catch (System.ComponentModel.Win32Exception)
            {
                Debug.LogWarning("Git was unavailable while recording the desktop build revision.");
            }

            File.WriteAllText(RevisionPath, revision);
            AssetDatabase.ImportAsset(RevisionPath, ImportAssetOptions.ForceSynchronousImport);
        }
    }
}
