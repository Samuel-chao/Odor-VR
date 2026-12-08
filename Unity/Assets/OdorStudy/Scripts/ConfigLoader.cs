using System;
using System.IO;
using UnityEngine;

namespace OdorStudy
{
    [Serializable]
    public sealed class ExperimentConfig
    {
        public string participantId;
        public string retrievalGroup;
        public string bottleCode;
        public string version;
        public bool desktopSim;
        public OdorConfig odor;
        public TimingConfig timing;
        public LoggingConfig logging;
    }

    [Serializable]
    public sealed class OdorConfig
    {
        public bool enabled;
        public bool simulate;
        public string port;
        public int baud;
        public int channel;
        public int pulseMs;
        public int duty;
        public int odorLeadMs;
    }

    [Serializable]
    public sealed class TimingConfig
    {
        public float entranceSec;
        public float stationMinSec;
        public float exitSec;
        public float armDelaySec;
        public float gazeAngleDeg;
        public float maxArmWaitSec;
        public float minInterEventSec;
        public float ratingBDelaySec;
        public float ratingWarnSec;
        public float fadeSec;
    }

    [Serializable]
    public sealed class LoggingConfig
    {
        public string root;
        public int gazeHz;
    }

    public static class ConfigLoader
    {
        public static ExperimentConfig Load()
        {
            string path = Path.Combine(Application.streamingAssetsPath, "ExperimentConfig.json");
            var config = JsonUtility.FromJson<ExperimentConfig>(File.ReadAllText(path));
            if (config == null || config.odor == null || config.timing == null || config.logging == null)
            {
                throw new InvalidDataException("ExperimentConfig.json requires odor, timing, and logging sections.");
            }

            if (!IsParticipantIdValid(config.participantId))
            {
                throw new InvalidDataException("participantId must contain only ASCII letters, numbers, hyphens, or underscores.");
            }

            if (config.version != "A" && config.version != "B" && config.version != "C" && config.version != "NONE")
            {
                throw new InvalidDataException("version must be A, B, C, or NONE.");
            }

            if (config.odor.odorLeadMs < 0 || config.odor.baud <= 0 || config.odor.channel <= 0
                || config.odor.pulseMs <= 0 || config.odor.duty < 0 || config.odor.duty > 100
                || string.IsNullOrWhiteSpace(config.odor.port))
            {
                throw new InvalidDataException("ExperimentConfig.json has invalid odor parameters.");
            }

            ValidateTiming(config.timing);
            if (config.logging.gazeHz <= 0 || string.IsNullOrWhiteSpace(config.logging.root))
            {
                throw new InvalidDataException("ExperimentConfig.json requires a relative logging.root and a positive gazeHz.");
            }

            return config;
        }

        internal static string ResolveLogRoot(string configuredRoot)
        {
            string[] args = Environment.GetCommandLineArgs();
            int overrideIndex = Array.IndexOf(args, "-odorLogRoot");
            if (overrideIndex >= 0)
            {
                if (overrideIndex + 1 == args.Length
                    || !Uri.TryCreate(args[overrideIndex + 1], UriKind.Absolute, out Uri uri)
                    || !uri.IsFile
                    || !Path.IsPathRooted(args[overrideIndex + 1]))
                {
                    throw new InvalidDataException("-odorLogRoot requires an absolute file-system path.");
                }

                return Path.GetFullPath(args[overrideIndex + 1]);
            }

            if (Path.IsPathRooted(configuredRoot))
            {
                throw new InvalidDataException("logging.root must be relative.");
            }

            string baseDirectory = Application.isEditor
                ? Path.GetFullPath(Path.Combine(Application.dataPath, ".."))
                : Directory.GetCurrentDirectory();
            string fullPath = Path.GetFullPath(Path.Combine(baseDirectory, configuredRoot));
            string basePrefix = baseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                + Path.DirectorySeparatorChar;
            StringComparison comparison = Path.DirectorySeparatorChar == '/'
                ? StringComparison.Ordinal
                : StringComparison.OrdinalIgnoreCase;
            if (!fullPath.StartsWith(basePrefix, comparison) || fullPath.Length == basePrefix.Length)
            {
                throw new InvalidDataException("logging.root must resolve to a directory inside the launch directory.");
            }

            return fullPath;
        }

        internal static bool IsParticipantIdValid(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return false;
            }

            foreach (char character in value)
            {
                bool valid = (character >= 'A' && character <= 'Z')
                    || (character >= 'a' && character <= 'z')
                    || (character >= '0' && character <= '9')
                    || character == '-' || character == '_';
                if (!valid)
                {
                    return false;
                }
            }

            return true;
        }

        private static void ValidateTiming(TimingConfig timing)
        {
            RequirePositive(timing.entranceSec, nameof(timing.entranceSec));
            RequirePositive(timing.stationMinSec, nameof(timing.stationMinSec));
            RequirePositive(timing.exitSec, nameof(timing.exitSec));
            RequirePositive(timing.armDelaySec, nameof(timing.armDelaySec));
            RequirePositive(timing.gazeAngleDeg, nameof(timing.gazeAngleDeg));
            if (timing.gazeAngleDeg > 180f)
            {
                throw new InvalidDataException("gazeAngleDeg must not exceed 180 degrees.");
            }

            RequirePositive(timing.maxArmWaitSec, nameof(timing.maxArmWaitSec));
            RequirePositive(timing.minInterEventSec, nameof(timing.minInterEventSec));
            RequirePositive(timing.ratingBDelaySec, nameof(timing.ratingBDelaySec));
            RequirePositive(timing.ratingWarnSec, nameof(timing.ratingWarnSec));
            RequirePositive(timing.fadeSec, nameof(timing.fadeSec));
        }

        private static void RequirePositive(float value, string name)
        {
            if (!(value > 0f) || float.IsInfinity(value))
            {
                throw new InvalidDataException(name + " must be finite and positive.");
            }
        }
    }
}
