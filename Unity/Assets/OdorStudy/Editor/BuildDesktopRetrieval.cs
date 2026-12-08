using System;
using System.IO;
using OdorStudy.Retrieval;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace OdorStudy.Editor
{
    public static class BuildDesktopRetrieval
    {
        private const string ScenePath = "Assets/OdorStudy/Retrieval/Retrieval.unity";
        private const string OutputDirectory = "Builds/Retrieval";
        private const string CodedTable = "tools/OperatorConsole/PilotAllocation.csv";

        [MenuItem("Tools/Odor Study/Build Desktop Retrieval")]
        public static void Build()
        {
            if (!File.Exists(CodedTable))
                throw new FileNotFoundException("The coded Pilot table is required.", CodedTable);
            if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                return;

            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var camera = new GameObject("Participant Camera", typeof(Camera), typeof(AudioListener));
            camera.tag = "MainCamera";
            camera.GetComponent<Camera>().clearFlags = CameraClearFlags.SolidColor;
            camera.GetComponent<Camera>().backgroundColor = new Color32(16, 20, 25, 255);
            new GameObject("Sound Position Task", typeof(RetrievalController));
            if (!EditorSceneManager.SaveScene(scene, ScenePath))
                throw new InvalidOperationException("Could not save the retrieval scene.");

            Directory.CreateDirectory(OutputDirectory);
            string previousName = PlayerSettings.productName;
            try
            {
                PlayerSettings.productName = "Sound Position Task";
                var result = BuildPipeline.BuildPlayer(new BuildPlayerOptions
                {
                    scenes = new[] { ScenePath },
                    locationPathName = Path.Combine(OutputDirectory, "Retrieval.exe"),
                    target = BuildTarget.StandaloneWindows64,
                    options = BuildOptions.StrictMode
                });
                if (result.summary.result != BuildResult.Succeeded)
                    throw new InvalidOperationException($"Retrieval build ended with {result.summary.result}.");
            }
            finally
            {
                PlayerSettings.productName = previousName;
            }

            string assets = Path.Combine(OutputDirectory, "Retrieval_Data", "StreamingAssets");
            Directory.CreateDirectory(assets);
            File.Delete(Path.Combine(assets, "counterbalance.csv"));
            File.Delete(Path.Combine(assets, "ExperimentConfig.json"));
            File.Copy(CodedTable, Path.Combine(assets, "RetrievalPilotAllocation.csv"), true);
            Debug.Log($"Desktop retrieval built at {Path.GetFullPath(OutputDirectory)}");
        }
    }
}
