using System;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

#if UNITY_EDITOR
using System.ComponentModel;
using System.Diagnostics;
#endif

namespace OdorStudy
{
    public sealed class SessionLogger : IDisposable
    {
        private static readonly Encoding Utf8 = new UTF8Encoding(false);
        private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

        [Serializable]
        private sealed class SessionManifest
        {
            public ExperimentConfig config;
            public string appVersion;
            public string unityVersion;
            public string startedUtc;
            public string headsetModel;
            public bool eyeTrackingAvailable;
            public bool desktopSimEffective;
            public bool odorSimulatedEffective;
            public bool autoRun;
            public string endStatus;
            public string endedUtc;
        }

        private readonly SessionManifest manifest;
        private readonly StreamWriter events;
        private readonly StreamWriter gaze;
        private readonly StreamWriter ratings;
        private readonly StreamWriter attention;
        private readonly StreamWriter device;
        private double lastUnityTime;
        private double lastFlushTime = double.NegativeInfinity;
        private string lastState = "";
        private bool finished;
        private bool disposed;

        public string DirectoryPath { get; }

        public SessionLogger(ExperimentConfig config)
            : this(config, false)
        {
        }

        internal SessionLogger(ExperimentConfig config, bool includeDeviceLog, string headsetModel = null,
            bool realSerialDryRun = false)
        {
            if (config == null || !ConfigLoader.IsParticipantIdValid(config.participantId) || config.logging == null)
            {
                throw new ArgumentException("A valid experiment configuration is required.", nameof(config));
            }

            DateTime started = DateTime.UtcNow;
            manifest = new SessionManifest
            {
                config = JsonUtility.FromJson<ExperimentConfig>(JsonUtility.ToJson(config)),
                appVersion = ReadAppVersion(),
                unityVersion = Application.unityVersion,
                startedUtc = FormatUtc(started),
                headsetModel = headsetModel ?? "none",
                eyeTrackingAvailable = false,
                desktopSimEffective = headsetModel == null,
                odorSimulatedEffective = !realSerialDryRun,
                autoRun = headsetModel == null && Array.IndexOf(Environment.GetCommandLineArgs(), "-odorAutoRun") >= 0,
                // A session that terminates before finalization retains the aborted default.
                endStatus = "aborted",
                endedUtc = ""
            };

            string root = ConfigLoader.ResolveLogRoot(config.logging.root);
            Directory.CreateDirectory(root);
            DirectoryPath = ReserveDirectory(root, config.participantId, started);

            try
            {
                events = OpenCsv("events.csv", "t_unity,t_utc,state,event,detail");
                gaze = OpenCsv("gaze.csv", "t_unity,head_pos_xyz,head_rot_quat,eye_valid,eye_origin_xyz,eye_dir_xyz,hit_object");
                ratings = OpenCsv("ratings.csv", "station,plant,value,rt_ms");
                attention = OpenCsv("event_attention.csv",
                    "eventId,paired,trigger_t,onset_t,trigger_mode,angle_at_onset_deg,min_angle_first_1s_deg,attended");
                if (includeDeviceLog)
                    device = OpenCsv("device.csv", "t_unity,t_utc,state,direction,kind,request_id,line,round_trip_ms");
            }
            catch
            {
                CloseWriters();
                throw;
            }
        }

        public void LogEvent(double time, string state, string eventName, string detail = "")
        {
            LogEvent(time, state, eventName, detail, null);
        }

        internal void LogEvent(double time, string state, string eventName, string detail, DateTime? utc)
        {
            RequireActive();
            WriteEvent(time, utc ?? DateTime.UtcNow, state, eventName, detail);
        }

        public void LogGaze(double time, Transform head, string hitObject)
        {
            RequireActive();
            Vector3 position = head.position;
            Quaternion rotation = head.rotation;
            WriteRow(gaze,
                FormatNumber(time),
                FormatVector(position),
                string.Join(" ", FormatNumber(rotation.x), FormatNumber(rotation.y),
                    FormatNumber(rotation.z), FormatNumber(rotation.w)),
                "false", "", "", hitObject);
            lastUnityTime = Math.Max(lastUnityTime, time);
        }

        public void LogRating(string station, string plant, int value, double elapsedMilliseconds)
        {
            RequireActive();
            WriteRow(ratings, station, plant, value.ToString(Invariant), FormatNumber(elapsedMilliseconds));
        }

        internal void LogEventAttention(string eventId, bool paired, double triggerTime, double onsetTime,
            bool forced, float angleAtOnset, float minimumAngle, bool attended)
        {
            RequireActive();
            WriteRow(attention, eventId, paired ? "true" : "false", FormatNumber(triggerTime),
                FormatNumber(onsetTime), forced ? "forced" : "gaze", FormatNumber(angleAtOnset),
                FormatNumber(minimumAngle), attended ? "true" : "false");
        }

        internal void LogDeviceRecord(string state, MockSerialRecord record)
        {
            RequireActive();
            WriteRow(device, FormatNumber(record.At), FormatUtc(record.Utc ?? DateTime.UtcNow), state, record.Direction,
                record.Kind, record.RequestId.ToString(Invariant), record.Line,
                record.RoundTripMs.HasValue ? FormatNumber(record.RoundTripMs.Value) : string.Empty);
            lastUnityTime = Math.Max(lastUnityTime, record.At);
        }

        public void FlushIfDue(double time)
        {
            if (!finished && !disposed && time - lastFlushTime >= 1.0)
            {
                FlushWriters();
                lastFlushTime = time;
            }
        }

        public void Finish(double time, string state, bool completed)
        {
            if (finished || disposed)
            {
                return;
            }

            finished = true;
            DateTime ended = DateTime.UtcNow;
            manifest.endStatus = completed ? "completed" : "aborted";
            manifest.endedUtc = FormatUtc(ended);
            WriteEvent(time, ended, state, "SESSION_END", manifest.endStatus);
            FlushWriters();
            ReplaceManifest();
        }

        internal void RecordSerialPulseLimit(int pulseLimitMs)
        {
            RequireActive();
            manifest.config.odor.pulseMs = pulseLimitMs;
            ReplaceManifest();
        }

        private void ReplaceManifest()
        {
            string sessionPath = Path.Combine(DirectoryPath, "session.json");
            string temporaryPath = sessionPath + ".tmp";
            SaveManifest(temporaryPath, FileMode.Create);
            File.Replace(temporaryPath, sessionPath, null);
        }

        public void Dispose()
        {
            if (disposed)
            {
                return;
            }

            try
            {
                Finish(lastUnityTime, lastState, false);
            }
            finally
            {
                disposed = true;
                CloseWriters();
            }
        }

        private string ReserveDirectory(string root, string participantId, DateTime stamp)
        {
            // Claim the file exclusively so simultaneous runs cannot share a CSV directory.
            while (true)
            {
                string directory = Path.Combine(root, participantId + "_" + stamp.ToString("yyyyMMdd_HHmmss", Invariant));
                Directory.CreateDirectory(directory);
                string sessionPath = Path.Combine(directory, "session.json");
                FileStream claim;
                try
                {
                    claim = new FileStream(sessionPath, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
                }
                catch (IOException) when (File.Exists(sessionPath))
                {
                    stamp = stamp.AddSeconds(1);
                    continue;
                }

                using (claim)
                {
                    SaveManifest(claim);
                }

                return directory;
            }
        }

        private void SaveManifest(string path, FileMode mode)
        {
            using (var stream = new FileStream(path, mode, FileAccess.Write, FileShare.Read))
            {
                SaveManifest(stream);
            }
        }

        private void SaveManifest(FileStream stream)
        {
            using (var writer = new StreamWriter(stream, Utf8, 1024, true))
            {
                writer.WriteLine(JsonUtility.ToJson(manifest, true));
                writer.Flush();
                stream.Flush(true);
            }
        }

        private StreamWriter OpenCsv(string fileName, string header)
        {
            string path = Path.Combine(DirectoryPath, fileName);
            var stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read);
            var writer = new StreamWriter(stream, Utf8);
            try
            {
                if (stream.Length == 0)
                {
                    writer.WriteLine(header);
                    FlushWriter(writer);
                }

                return writer;
            }
            catch
            {
                writer.Dispose();
                throw;
            }
        }

        private void WriteEvent(double time, DateTime utc, string state, string eventName, string detail)
        {
            WriteRow(events, FormatNumber(time), FormatUtc(utc), state, eventName, detail);
            lastState = state;
            lastUnityTime = Math.Max(lastUnityTime, time);
        }

        private void RequireActive()
        {
            if (finished || disposed)
            {
                throw new InvalidOperationException("The experiment session has already ended.");
            }
        }

        private void FlushWriters()
        {
            FlushWriter(events);
            FlushWriter(gaze);
            FlushWriter(ratings);
            FlushWriter(attention);
            if (device != null)
                FlushWriter(device);
        }

        private static void FlushWriter(StreamWriter writer)
        {
            writer.Flush();
            ((FileStream)writer.BaseStream).Flush(true);
        }

        private void CloseWriters()
        {
            try
            {
                events?.Dispose();
            }
            finally
            {
                try
                {
                    gaze?.Dispose();
                }
                finally
                {
                    try
                    {
                        ratings?.Dispose();
                    }
                    finally
                    {
                        try
                        {
                            attention?.Dispose();
                        }
                        finally
                        {
                            device?.Dispose();
                        }
                    }
                }
            }
        }

        private static void WriteRow(StreamWriter writer, params string[] cells)
        {
            for (int i = 0; i < cells.Length; i++)
            {
                if (i > 0)
                {
                    writer.Write(',');
                }

                string value = cells[i];
                if (string.IsNullOrEmpty(value))
                {
                    continue;
                }

                if (value.Contains(",") || value.Contains("\"") || value.Contains("\r") || value.Contains("\n"))
                {
                    writer.Write('"');
                    writer.Write(value.Replace("\"", "\"\""));
                    writer.Write('"');
                }
                else
                {
                    writer.Write(value);
                }
            }

            writer.WriteLine();
        }

        private static string FormatUtc(DateTime utc)
        {
            return utc.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", Invariant);
        }

        private static string FormatNumber(double value)
        {
            return value.ToString("R", Invariant);
        }

        private static string FormatNumber(float value)
        {
            return value.ToString("R", Invariant);
        }

        private static string FormatVector(Vector3 value)
        {
            return string.Join(" ", FormatNumber(value.x), FormatNumber(value.y), FormatNumber(value.z));
        }

        private static string ReadAppVersion()
        {
            string path = Path.Combine(Application.streamingAssetsPath, "BuildRevision.txt");
            if (File.Exists(path))
            {
                string revision = ParseRevision(File.ReadAllText(path));
                if (revision != null)
                {
                    return revision;
                }
            }

#if UNITY_EDITOR
            // Editor play can run before a player build has generated revision metadata.
            try
            {
                var options = new ProcessStartInfo
                {
                    FileName = "git",
                    Arguments = "rev-parse HEAD",
                    WorkingDirectory = Path.Combine(Application.dataPath, ".."),
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                };

                using (Process git = Process.Start(options))
                {
                    if (git != null)
                    {
                        if (!git.WaitForExit(750))
                        {
                            git.Kill();
                        }
                        else if (git.ExitCode == 0)
                        {
                            return ParseRevision(git.StandardOutput.ReadToEnd()) ?? "unknown";
                        }
                    }
                }
            }
            catch (Win32Exception)
            {
                // Git is optional on an editor machine.
            }
            catch (InvalidOperationException)
            {
                // A timed-out Git process may have exited before Kill.
            }
#endif
            return "unknown";
        }

        private static string ParseRevision(string text)
        {
            string revision = text.Trim();
            if (revision.Length != 40)
            {
                return null;
            }

            foreach (char character in revision)
            {
                if (!Uri.IsHexDigit(character))
                {
                    return null;
                }
            }

            return revision.ToLowerInvariant();
        }
    }
}
