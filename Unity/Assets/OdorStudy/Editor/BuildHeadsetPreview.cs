using System;
using System.IO;
using UnityEditor;
using UnityEditor.XR.Management;
using UnityEditor.XR.Management.Metadata;
using UnityEditor.XR.OpenXR.Features;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.XR.Management;
using UnityEngine.XR.OpenXR;
using UnityEngine.XR.OpenXR.Features.Interactions;

namespace OdorStudy.Editor
{
    public static class BuildHeadsetPreview
    {
        private const string Output = "Builds/M4-Headset/GreenhouseVR.exe";
        private const string SerialOutput = "Builds/M4-Headset-Serial/GreenhouseVR.exe";
        private const string LoaderType = "UnityEngine.XR.OpenXR.OpenXRLoader";
        private const string SettingsPath = "Assets/OdorStudy/Settings/HeadsetSettings.asset";
        private const BuildTargetGroup Group = BuildTargetGroup.Standalone;

        [MenuItem("Tools/Odor Study/Build Headset Preview")]
        public static void Build()
        {
            BuildAt(Output);
        }

        [MenuItem("Tools/Odor Study/Build Headset Serial Dry Run")]
        public static void BuildSerialDryRun()
        {
            BuildAt(SerialOutput, serialDryRun: true);
        }

        internal static void BuildAt(string output, bool serialDryRun = false)
        {
            XRGeneralSettings general = ConfigureOpenXr();
            BuildTarget target = BuildTarget.StandaloneWindows64;
            bool previousStartup = general.InitManagerOnStart;
            bool defaultGraphics = PlayerSettings.GetUseDefaultGraphicsAPIs(target);
            GraphicsDeviceType[] previousGraphics = PlayerSettings.GetGraphicsAPIs(target);
            string previousProduct = PlayerSettings.productName;
            try
            {
                general.InitManagerOnStart = true;
                EditorUtility.SetDirty(general);
                AssetDatabase.SaveAssets();
                PlayerSettings.SetUseDefaultGraphicsAPIs(target, false);
                PlayerSettings.SetGraphicsAPIs(target, new[] { GraphicsDeviceType.Direct3D11 });
                BuildDesktopM2.BuildPlayer(output, serialDryRun ? "Greenhouse VR Serial Dry Run" : "Greenhouse VR Preview");

                string assets = Path.Combine(Path.GetDirectoryName(output),
                    Path.GetFileNameWithoutExtension(output) + "_Data", "StreamingAssets");
                File.WriteAllText(Path.Combine(assets, "HeadsetPreview.txt"), "OpenXR PC headset preview\n");
                string serialMarker = Path.Combine(assets, "SerialDryRun.txt");
                if (serialDryRun)
                    File.WriteAllText(serialMarker,
                        "Classic ESP32 serial dry run only. Disconnect the pump's external 5 V supply before use.\n");
                else
                    File.Delete(serialMarker);
                Debug.Log("Headset preview built at " + Path.GetFullPath(output));
            }
            finally
            {
                general.InitManagerOnStart = previousStartup;
                EditorUtility.SetDirty(general);
                PlayerSettings.SetGraphicsAPIs(target, previousGraphics);
                PlayerSettings.SetUseDefaultGraphicsAPIs(target, defaultGraphics);
                PlayerSettings.productName = previousProduct;
                AssetDatabase.SaveAssets();
            }
        }

        private static XRGeneralSettings ConfigureOpenXr()
        {
            if (!EditorBuildSettings.TryGetConfigObject(XRGeneralSettings.k_SettingsKey,
                    out XRGeneralSettingsPerBuildTarget perTarget) || perTarget == null)
            {
                perTarget = AssetDatabase.LoadAssetAtPath<XRGeneralSettingsPerBuildTarget>(SettingsPath);
                if (perTarget == null)
                {
                    if (!AssetDatabase.IsValidFolder("Assets/OdorStudy/Settings"))
                        AssetDatabase.CreateFolder("Assets/OdorStudy", "Settings");
                    perTarget = ScriptableObject.CreateInstance<XRGeneralSettingsPerBuildTarget>();
                    AssetDatabase.CreateAsset(perTarget, SettingsPath);
                }
                EditorBuildSettings.AddConfigObject(XRGeneralSettings.k_SettingsKey, perTarget, true);
            }

            if (!perTarget.HasSettingsForBuildTarget(Group))
            {
                perTarget.CreateDefaultSettingsForBuildTarget(Group);
                XRGeneralSettings created = perTarget.SettingsForBuildTarget(Group);
                created.InitManagerOnStart = false;
                EditorUtility.SetDirty(created);
            }
            if (!perTarget.HasManagerSettingsForBuildTarget(Group))
                perTarget.CreateDefaultManagerSettingsForBuildTarget(Group);

            XRGeneralSettings general = perTarget.SettingsForBuildTarget(Group);
            if (!XRPackageMetadataStore.IsLoaderAssigned(LoaderType, Group) &&
                !XRPackageMetadataStore.AssignLoader(general.Manager, LoaderType, Group))
                throw new InvalidOperationException("Could not assign the OpenXR loader.");

            FeatureHelpers.RefreshFeatures(Group);
            OpenXRSettings openXr = OpenXRSettings.GetSettingsForBuildTargetGroup(Group);
            if (openXr == null)
                throw new InvalidOperationException("OpenXR Standalone settings are missing.");

            var simpleController = openXr.GetFeature<KHRSimpleControllerProfile>();
            var focusController = openXr.GetFeature<FocusVisionControllerProfile>();
            if (simpleController == null || focusController == null)
                throw new InvalidOperationException("OpenXR controller profiles are missing.");
            simpleController.enabled = true;
            focusController.enabled = true;
            openXr.renderMode = OpenXRSettings.RenderMode.MultiPass;

            EditorUtility.SetDirty(perTarget);
            EditorUtility.SetDirty(simpleController);
            EditorUtility.SetDirty(focusController);
            EditorUtility.SetDirty(openXr);
            AssetDatabase.SaveAssets();
            return general;
        }
    }
}
