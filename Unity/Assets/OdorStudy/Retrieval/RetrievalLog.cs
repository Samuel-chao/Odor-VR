using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using UnityEngine;

namespace OdorStudy.Retrieval
{
    internal sealed class RetrievalLog : IDisposable
    {
        private static readonly Encoding Utf8 = new UTF8Encoding(false);
        private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

        [Serializable]
        private sealed class Manifest
        {
            public int schemaVersion;
            public string participantId;
            public string bottleCode;
            public string mode;
            public string serialPort;
            public string firmwareVersion;
            public string status;
            public string startedUtc;
            public string endedUtc;
            public string unityVersion;
            public int seed;
            public int trialCount;
            public int pulseCount;
            public double plannedActiveSeconds;
            public double trialSeconds;
            public double starDelaySeconds;
            public double pulseSeconds;
        }

        private readonly Manifest manifest;
        private readonly StreamWriter events;
        private readonly StreamWriter trials;
        private readonly StreamWriter reports;
        private readonly StreamWriter pulses;
        private readonly StreamWriter serial;
        private double lastDiskFlush;
        private bool finished;
        private bool disposed;

        internal string DirectoryPath { get; }

        internal RetrievalLog(string logRoot, string participantId, string bottleCode, RetrievalPlan plan,
            string serialPort, string firmwareVersion)
        {
            if (!ConfigLoader.IsParticipantIdValid(participantId))
                throw new ArgumentException("The participant ID contains invalid characters.", nameof(participantId));
            if (bottleCode == null || !Regex.IsMatch(bottleCode, @"\A[A-Z][0-9]{2}\z", RegexOptions.CultureInvariant))
                throw new ArgumentException("An anonymous bottle code is required.", nameof(bottleCode));
            if (plan == null)
                throw new ArgumentNullException(nameof(plan));

            DateTime start = DateTime.UtcNow;
            manifest = new Manifest
            {
                schemaVersion = 2,
                participantId = participantId,
                bottleCode = bottleCode,
                mode = "real_serial",
                serialPort = serialPort,
                firmwareVersion = firmwareVersion,
                status = "running",
                startedUtc = FormatUtc(start),
                endedUtc = "",
                unityVersion = Application.unityVersion,
                seed = plan.Seed,
                trialCount = plan.TrialCount,
                pulseCount = plan.PulseCount,
                plannedActiveSeconds = plan.TrialCount * plan.TrialSeconds,
                trialSeconds = plan.TrialSeconds,
                starDelaySeconds = plan.StarDelaySeconds,
                pulseSeconds = plan.PulseSeconds
            };

            DirectoryPath = ReserveDirectory(Path.GetFullPath(logRoot), participantId, start);
            try
            {
                SaveSchedule(plan);
                events = OpenCsv("events.csv", "t_monotonic_sec,t_utc,t_active_sec,trial,event,detail");
                trials = OpenCsv("trials.csv", "trial,tone_side,star_side,is_same,planned_active_sec,pulse_index,tone_monotonic_sec,star_monotonic_sec,response_monotonic_sec,response_active_sec,response_key,correct,rt_ms");
                reports = OpenCsv("reports.csv", "report_id,trial,press_monotonic_sec,press_active_sec,submit_monotonic_sec,keywords,clarity,specificity,origin");
                pulses = OpenCsv("pulses.csv", "pulse_index,trial,planned_active_sec,start_monotonic_sec,end_monotonic_sec,target_duration_sec,status,mode,tone_target_monotonic_sec,start_device_ms,end_device_ms,device_duration_ms");
                serial = OpenCsv("serial.csv", "t_monotonic_sec,t_utc,pulse_index,trial,direction,kind,request_id,device_uptime_ms,device_state_since_ms,round_trip_ms,line");
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        internal void Event(double mono, double active, int trial, string name, string detail)
        {
            RequireActive();
            Row(events, Number(mono), FormatUtc(DateTime.UtcNow), Number(active), Integer(trial), name, detail);
            if (mono - lastDiskFlush >= 5d)
            {
                FlushFiles();
                lastDiskFlush = mono;
            }
        }

        internal void Trial(RetrievalTrial trial, double toneMono, double starMono, double responseMono,
            double responseActive, string key, double? rtMs)
        {
            RequireActive();
            bool same = trial.ToneRight == trial.StarRight;
            string correct = string.IsNullOrEmpty(key) ? "" :
                Boolean(same ? string.Equals(key, "F", StringComparison.OrdinalIgnoreCase) :
                    string.Equals(key, "J", StringComparison.OrdinalIgnoreCase));
            Row(trials, Integer(trial.Number), Side(trial.ToneRight), Side(trial.StarRight), Boolean(same),
                Number(trial.PlannedActiveSeconds), PulseIndex(trial.Pulse), Number(toneMono), Number(starMono),
                Number(responseMono), Number(responseActive), key, correct, rtMs.HasValue ? Number(rtMs.Value) : "");
        }

        internal void Report(int id, int trial, double pressMono, double pressActive, double submitMono,
            string keywords, int clarity, int specificity, string origin)
        {
            RequireActive();
            Row(reports, Integer(id), Integer(trial), Number(pressMono), Number(pressActive), Number(submitMono),
                keywords, Integer(clarity), Integer(specificity), origin);
            FlushFile(reports);
        }

        internal void Pulse(int id, int trial, double plannedActive, double startMono, double endMono, string status,
            double toneTargetMono, uint? startDeviceMs, uint? endDeviceMs)
        {
            RequireActive();
            uint? deviceDurationMs = startDeviceMs.HasValue && endDeviceMs.HasValue
                ? unchecked(endDeviceMs.Value - startDeviceMs.Value) : (uint?)null;
            Row(pulses, Integer(id), Integer(trial), Number(plannedActive), Number(startMono), Number(endMono),
                Number(manifest.pulseSeconds), status, manifest.mode, Number(toneTargetMono), DeviceMillis(startDeviceMs),
                DeviceMillis(endDeviceMs), DeviceMillis(deviceDurationMs));
            FlushFile(pulses);
        }

        internal void Serial(int pulse, int trial, MockSerialRecord record)
        {
            RequireActive();
            Row(serial, Number(record.At), FormatUtc(record.Utc ?? DateTime.UtcNow), PulseIndex(pulse), Integer(trial),
                record.Direction, record.Kind, Integer(record.RequestId), DeviceMillis(record.DeviceUptimeMs),
                DeviceMillis(record.DeviceStateSinceMs), record.RoundTripMs.HasValue ? Number(record.RoundTripMs.Value) : "",
                record.Line);
        }

        internal void SetFirmwareVersion(string firmwareVersion)
        {
            RequireActive();
            manifest.firmwareVersion = firmwareVersion;
        }

        internal void Finish(string status)
        {
            if (finished || disposed)
                return;

            FlushFiles();
            manifest.status = status;
            manifest.endedUtc = FormatUtc(DateTime.UtcNow);
            string path = Path.Combine(DirectoryPath, "session.json");
            string temporary = path + ".tmp";
            using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
                SaveManifest(stream);

            File.Replace(temporary, path, null);
            finished = true;
        }

        public void Dispose()
        {
            if (disposed)
                return;

            try
            {
                Finish("aborted");
            }
            finally
            {
                disposed = true;
                try { events?.Dispose(); }
                finally
                {
                    try { trials?.Dispose(); }
                    finally
                    {
                        try { reports?.Dispose(); }
                        finally
                        {
                            try { pulses?.Dispose(); }
                            finally { serial?.Dispose(); }
                        }
                    }
                }
            }
        }

        private string ReserveDirectory(string root, string participantId, DateTime start)
        {
            Directory.CreateDirectory(root);
            string prefix = participantId + "_" + start.ToString("yyyyMMdd_HHmmss_fff", Invariant);
            for (int suffix = 0; ; suffix++)
            {
                string name = suffix == 0 ? prefix : prefix + "_" + Integer(suffix);
                string path = Path.Combine(root, name);
                Directory.CreateDirectory(path);
                string session = Path.Combine(path, "session.json");
                FileStream claim;
                try
                {
                    claim = new FileStream(session, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
                }
                catch (IOException) when (File.Exists(session))
                {
                    continue;
                }

                using (claim)
                    SaveManifest(claim);
                return path;
            }
        }

        private void SaveManifest(FileStream stream)
        {
            byte[] data = Utf8.GetBytes(JsonUtility.ToJson(manifest, true) + Environment.NewLine);
            stream.Write(data, 0, data.Length);
            stream.Flush(true);
        }

        private void SaveSchedule(RetrievalPlan plan)
        {
            using (var writer = OpenCsv("schedule.csv", "trial,tone_side,star_side,is_same,planned_active_sec,pulse_index"))
            {
                foreach (RetrievalTrial trial in plan.Trials)
                    Row(writer, Integer(trial.Number), Side(trial.ToneRight), Side(trial.StarRight),
                        Boolean(trial.ToneRight == trial.StarRight), Number(trial.PlannedActiveSeconds),
                        PulseIndex(trial.Pulse));
                FlushFile(writer);
            }
        }

        private StreamWriter OpenCsv(string fileName, string header)
        {
            var stream = new FileStream(Path.Combine(DirectoryPath, fileName), FileMode.CreateNew,
                FileAccess.Write, FileShare.Read);
            var writer = new StreamWriter(stream, Utf8);
            try
            {
                writer.WriteLine(header);
                writer.AutoFlush = true;
                return writer;
            }
            catch
            {
                writer.Dispose();
                throw;
            }
        }

        private void FlushFiles()
        {
            FlushFile(events);
            FlushFile(trials);
            FlushFile(reports);
            FlushFile(pulses);
            FlushFile(serial);
        }

        private static void FlushFile(StreamWriter writer)
        {
            if (writer == null)
                return;
            writer.Flush();
            ((FileStream)writer.BaseStream).Flush(true);
        }

        private void RequireActive()
        {
            if (disposed || finished)
                throw new InvalidOperationException("The retrieval session has ended.");
        }

        private static void Row(StreamWriter writer, params string[] cells)
        {
            var line = new StringBuilder();
            for (int i = 0; i < cells.Length; i++)
            {
                if (i > 0)
                    line.Append(',');
                string value = cells[i];
                if (string.IsNullOrEmpty(value))
                    continue;
                if (value.Contains(",") || value.Contains("\"") || value.Contains("\r") || value.Contains("\n"))
                    line.Append('"').Append(value.Replace("\"", "\"\"")).Append('"');
                else
                    line.Append(value);
            }

            writer.WriteLine(line.ToString());
        }

        private static string Side(bool right) => right ? "R" : "L";
        private static string Boolean(bool value) => value ? "true" : "false";
        private static string Integer(int value) => value.ToString(Invariant);
        private static string DeviceMillis(uint? value) => value.HasValue ? value.Value.ToString(Invariant) : "";
        private static string PulseIndex(int value) => value > 0 ? Integer(value) : "";
        private static string Number(double value) =>
            double.IsNaN(value) || double.IsInfinity(value) ? "" : value.ToString("R", Invariant);
        private static string FormatUtc(DateTime value) =>
            value.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", Invariant);
    }
}
