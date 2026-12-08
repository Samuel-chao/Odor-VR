using System;
using System.Diagnostics;
using System.IO;
using UnityEditor;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace OdorStudy.Editor
{
    public static class BuildDesktopM3a
    {
        private const string ConsoleSources = "tools/OperatorConsole";
        private const string SharedProtocol = "Assets/OdorStudy/Scripts/MockSerialDevice.cs";

        [MenuItem("Tools/Odor Study/Build M3a Operator Preview")]
        public static void Build()
        {
            BuildPackage("Builds/M3a", mockSerial: false);
        }

        internal static void BuildPackage(string output, bool mockSerial)
        {
            string compiler = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),
                @"Microsoft.NET\Framework64\v4.0.30319\csc.exe");
            string source = Path.GetFullPath(Path.Combine(ConsoleSources, "Program.cs"));
            string protocol = Path.GetFullPath(SharedProtocol);
            string allocation = Path.Combine(ConsoleSources, "PilotAllocation.csv");
            if (!File.Exists(compiler) || !File.Exists(source) || !File.Exists(protocol) || !File.Exists(allocation))
                throw new InvalidOperationException("The Windows C# compiler, operator source and coded Pilot table are required.");

            BuildDesktopM2.BuildPlayer(Path.Combine(output, "Greenhouse.exe"));
            PrepareSimulationPackage(output, allocation, mockSerial);
            CompileConsole(compiler, source, protocol, output);
            Debug.Log($"Operator preview built at {Path.GetFullPath(output)}");
        }

        private static void PrepareSimulationPackage(string output, string allocation, bool mockSerial)
        {
            string assets = Path.Combine(output, "Greenhouse_Data", "StreamingAssets");
            string configPath = Path.Combine(assets, "ExperimentConfig.json");
            var config = JsonUtility.FromJson<ExperimentConfig>(File.ReadAllText(configPath));
            config.participantId = mockSerial ? "M3B" : "M3A";
            config.retrievalGroup = "";
            config.version = "A";
            config.desktopSim = true;
            config.odor.simulate = true;
            File.WriteAllText(configPath, JsonUtility.ToJson(config, true) + Environment.NewLine);
            File.Delete(Path.Combine(assets, "counterbalance.csv"));
            File.WriteAllText(Path.Combine(assets, "OperatorManaged.txt"), "Desktop simulation" + Environment.NewLine);
            string mockMarker = Path.Combine(assets, "MockSerialManaged.txt");
            if (mockSerial)
                File.WriteAllText(mockMarker, "Loopback serial simulation" + Environment.NewLine);
            else
                File.Delete(mockMarker);
            File.Copy(allocation, Path.Combine(output, "PilotAllocation.csv"), true);
        }

        private static void CompileConsole(string compiler, string source, string protocol, string output)
        {
            string target = Path.GetFullPath(Path.Combine(output, "OperatorConsole.exe"));
            using (var process = Process.Start(new ProcessStartInfo
            {
                FileName = compiler,
                Arguments = $"/nologo /target:winexe /optimize+ /codepage:65001 /out:\"{target}\" " +
                    $"/reference:System.Windows.Forms.dll /reference:System.Drawing.dll \"{source}\" \"{protocol}\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true
            }))
            {
                if (process == null)
                    throw new InvalidOperationException("Could not start the Windows C# compiler.");
                string diagnostics = process.StandardOutput.ReadToEnd();
                process.WaitForExit();
                if (process.ExitCode != 0)
                    throw new InvalidOperationException("Operator console compilation failed. " + diagnostics);
                if (!string.IsNullOrWhiteSpace(diagnostics))
                    Debug.Log(diagnostics);
            }
        }
    }
}
