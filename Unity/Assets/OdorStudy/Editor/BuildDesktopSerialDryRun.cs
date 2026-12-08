using System.IO;
using UnityEditor;

namespace OdorStudy.Editor
{
    public static class BuildDesktopSerialDryRun
    {
        private const string Output = "Builds/M3c-Serial/Greenhouse.exe";

        [MenuItem("Tools/Odor Study/Build Serial Dry Run")]
        public static void Build()
        {
            string previousProduct = PlayerSettings.productName;
            try
            {
                BuildDesktopM2.BuildPlayer(Output, "Greenhouse Serial Dry Run");
                string assets = Path.Combine(Path.GetDirectoryName(Output), "Greenhouse_Data", "StreamingAssets");
                File.WriteAllText(Path.Combine(assets, "SerialDryRun.txt"),
                    "Classic ESP32 serial dry run only. Disconnect the pump's external 5 V supply before use.\n");
            }
            finally
            {
                PlayerSettings.productName = previousProduct;
                AssetDatabase.SaveAssets();
            }
        }
    }
}
