using UnityEditor;

namespace OdorStudy.Editor
{
    public static class BuildDesktopM3b
    {
        [MenuItem("Tools/Odor Study/Build M3b Mock Serial Preview")]
        public static void Build()
        {
            BuildDesktopM3a.BuildPackage("Builds/M3b", mockSerial: true);
        }
    }
}
