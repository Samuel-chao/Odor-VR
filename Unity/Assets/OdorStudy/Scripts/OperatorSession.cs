using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using UnityEngine;

namespace OdorStudy
{
    internal sealed class OperatorSession
    {
        internal const string PackageMarker = "OperatorManaged.txt";
        internal const string MockSerialPackageMarker = "MockSerialManaged.txt";
        internal const string SessionFlag = "-odorOperatorSession";
        internal const string MockSerialFlag = "-odorMockSerial";
        private const double PollIntervalSeconds = .12;
        private const double StatusIntervalSeconds = .25;
        private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;
        private static readonly Encoding Utf8 = new UTF8Encoding(false);

        private readonly string commands;
        private readonly string status;
        private double nextPoll;
        private double nextStatus;
        private int lastCommand;

        private OperatorSession(string controlRoot)
        {
            commands = Path.Combine(controlRoot, "commands");
            status = Path.Combine(controlRoot, "status.txt");
        }

        internal static OperatorSession Open(string[] args)
        {
            if (Array.IndexOf(args, SessionFlag) < 0)
                return null;

            string root = RequiredArgument(args, SessionFlag);
            if (!Path.IsPathRooted(root) || !Directory.Exists(root))
                throw new InvalidDataException("The operator session directory must be an existing absolute path.");

            return new OperatorSession(Path.GetFullPath(root));
        }

        internal void ApplyAssignment(ExperimentConfig config, string[] args)
        {
            if (!Directory.Exists(commands))
                throw new InvalidDataException("The operator command directory is missing.");

            RequiredArgument(args, "-odorLogRoot");
            string participant = RequiredArgument(args, "-odorParticipantId");
            string bottle = RequiredArgument(args, "-odorBottleCode");
            if (participant.Length != 4 || participant[0] != 'P' ||
                !int.TryParse(participant.Substring(1), NumberStyles.None, Invariant, out int number) ||
                number < 1 || number > 12)
                throw new InvalidDataException("The pilot participant must be P001 through P012.");
            if (!Regex.IsMatch(bottle, @"\A[A-Z][0-9]{2}\z", RegexOptions.CultureInvariant))
                throw new InvalidDataException("The operator must provide an anonymous bottle code.");

            config.participantId = participant;
            config.bottleCode = bottle;
            config.retrievalGroup = string.Empty;
            config.version = "A";
            config.desktopSim = true;
            config.odor.simulate = true;
        }

        internal string ReadCommand(double now)
        {
            if (now < nextPoll)
                return null;
            nextPoll = now + PollIntervalSeconds;

            string name = (lastCommand + 1).ToString("D8", Invariant);
            string action = null;
            if (File.Exists(Path.Combine(commands, name + ".abort")))
                action = "abort";
            else if (File.Exists(Path.Combine(commands, name + ".pause")))
                action = "pause";
            else if (File.Exists(Path.Combine(commands, name + ".resume")))
                action = "resume";

            if (action != null)
                lastCommand++;
            return action;
        }

        internal void Publish(double now, string state, string station, string step, double stationElapsed,
            string logDirectory, bool immediate = false, string error = "", string deviceState = null,
            string deviceDetail = "", double? lastAckMilliseconds = null)
        {
            if (!immediate && now < nextStatus)
                return;

            nextStatus = now + StatusIntervalSeconds;
            string[] lines =
            {
                state,
                lastCommand.ToString(Invariant),
                station,
                step,
                stationElapsed.ToString("0.000", Invariant),
                logDirectory,
                OneLine(error)
            };
            if (deviceState != null)
            {
                Array.Resize(ref lines, 10);
                lines[7] = OneLine(deviceState);
                lines[8] = OneLine(deviceDetail);
                lines[9] = lastAckMilliseconds?.ToString("0.000", Invariant) ?? string.Empty;
            }

            string temporary = status + ".tmp";
            try
            {
                File.WriteAllLines(temporary, lines, Utf8);
                if (File.Exists(status))
                    File.Replace(temporary, status, null);
                else
                    File.Move(temporary, status);
            }
            catch (IOException writeError)
            {
                // The next publication can recover from a receiver polling during replacement.
                Debug.LogWarning($"Could not publish the operator session status: {writeError.Message}");
            }
            catch (UnauthorizedAccessException writeError)
            {
                Debug.LogWarning($"Could not publish the operator session status: {writeError.Message}");
            }
        }

        private static string OneLine(string value) => (value ?? string.Empty).Replace('\r', ' ').Replace('\n', ' ');

        internal static string RequiredArgument(string[] args, string key)
        {
            int index = Array.IndexOf(args, key);
            if (index < 0 || index + 1 >= args.Length || string.IsNullOrWhiteSpace(args[index + 1]) ||
                args[index + 1].StartsWith("-", StringComparison.Ordinal))
                throw new InvalidDataException($"{key} requires a value.");

            return args[index + 1];
        }
    }
}
