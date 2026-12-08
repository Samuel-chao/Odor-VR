using System;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using UnityEngine;

namespace OdorStudy.Retrieval
{
    [DisallowMultipleComponent]
    public sealed class RetrievalController : MonoBehaviour
    {
        private const double AudioLookAhead = .10;
        private const double MinimumAudioLead = .035;
        private enum Screen { Setup, Preflight, Task, Report, Finished, Error }

        private RetrievalView view;
        private RetrievalAudio stimulusAudio;
        private RetrievalPlan plan;
        private RetrievalLog log;
        private RealSerialDevice pump;
        private Screen screen;
        private string participantId;
        private string bottleCode;
        private string logRoot;
        private string serialPort;
        private double activeAnchor;
        private double pauseTotal;
        private double reportPress;
        private double reportActive;
        private int reportCount;

        private int currentIndex = -1;
        private int queuedIndex = -1;
        private double queuedAt;
        private double queuedDsp;
        private double toneAt;
        private double toneActive;
        private double starAt;
        private double starActive;
        private double responseAt;
        private double responseActive;
        private string responseKey;
        private bool starShown;

        private int pulseIndex;
        private int pulseTrial;
        private double pulsePlan;
        private double pulseToneTarget;
        private double pulseStart;
        private double pulseEnd;
        private uint? pulseStartDeviceMs;
        private uint? pulseEndDeviceMs;
        private int confirmedPulses;

        private static double Clock => Time.realtimeSinceStartupAsDouble;
        private int TrialNumber => currentIndex < 0 ? 0 : plan.Trials[currentIndex].Number;

        private void Start()
        {
            string[] args = Environment.GetCommandLineArgs();
            try
            {
                Application.runInBackground = true;
                Application.targetFrameRate = 90;
                Cursor.visible = true;
                Cursor.lockState = CursorLockMode.None;
                view = new RetrievalView(gameObject);
                view.LookupRequested += Lookup;
                view.StartRequested += BeginSession;
                view.ReportSubmitted += SaveReport;
                logRoot = AbsoluteOption(args, "-retrievalLogRoot")
                    ?? Path.Combine(Path.GetDirectoryName(Application.dataPath), "Logs");
                if (Array.IndexOf(args, "-retrievalAutoRun") >= 0 || Array.IndexOf(args, "-retrievalSmoke") >= 0)
                    throw new ArgumentException("Start the real-serial retrieval task from the session setup screen.");
                int portIndex = Array.IndexOf(args, "-retrievalPort");
                if (portIndex >= 0 && portIndex + 1 >= args.Length)
                    throw new ArgumentException("Pass a Windows COM port after -retrievalPort.");
                serialPort = portIndex < 0 ? "COM5" : args[portIndex + 1].ToUpperInvariant();
                view.ShowSetup();
            }
            catch (Exception ex)
            {
                Fail(ex);
            }
        }

        private void Lookup(string input)
        {
            participantId = null;
            bottleCode = null;
            try
            {
                string id = input.Trim().ToUpperInvariant();
                string table = Application.isEditor
                    ? Path.Combine(Path.GetDirectoryName(Application.dataPath), "tools", "OperatorConsole", "PilotAllocation.csv")
                    : Path.Combine(Application.streamingAssetsPath, "RetrievalPilotAllocation.csv");
                string[] lines = File.ReadAllLines(table);
                if (lines.Length != 13 || lines[0] != "participantId,bottleCode,version")
                    throw new InvalidDataException("The coded Pilot table must contain twelve A-version assignments.");

                string foundCode = null;
                for (int i = 1; i < lines.Length; i++)
                {
                    string[] fields = lines[i].Split(',');
                    string expected = "P" + i.ToString("000", CultureInfo.InvariantCulture);
                    if (fields.Length != 3 || fields[0] != expected || fields[2] != "A" ||
                        !Regex.IsMatch(fields[1], @"\A[A-Z][0-9]{2}\z", RegexOptions.CultureInvariant))
                        throw new InvalidDataException("The coded Pilot table has an invalid assignment.");
                    if (fields[0] == id)
                        foundCode = fields[1];
                }

                if (foundCode == null)
                {
                    view.SetSetupInfo("Enter a Pilot ID from P001 to P012.", false);
                    return;
                }

                Directory.CreateDirectory(logRoot);
                string probe = Path.Combine(logRoot, ".preflight-" + Guid.NewGuid().ToString("N"));
                using (var stream = new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                    4096, FileOptions.DeleteOnClose))
                    stream.WriteByte(0);
                participantId = id;
                bottleCode = foundCode;
                view.SetSetupInfo($"Pilot assignment verified. Bottle code {foundCode}.", true);
            }
            catch (IOException ex)
            {
                view.SetSetupInfo(ex.Message, false);
            }
            catch (UnauthorizedAccessException ex)
            {
                view.SetSetupInfo(ex.Message, false);
            }
        }

        private void BeginSession()
        {
            if (screen != Screen.Setup || participantId == null)
                return;
            try
            {
                plan = RetrievalPlan.Create(participantId);
                pump = new RealSerialDevice(serialPort, timedPulseMs: (int)(plan.PulseSeconds * 1000d));
                log = new RetrievalLog(logRoot, participantId, bottleCode, plan, serialPort, "");
                double now = Clock;
                screen = Screen.Preflight;
                log.Event(now, 0, 0, "PREFLIGHT_START", $"port={serialPort}");
                pump.Trace += HandleSerialRecord;
                pump.BeginPreflight(now);
            }
            catch (Exception ex)
            {
                Fail(ex);
            }
        }

        private void StartTask(double now)
        {
            log.SetFirmwareVersion(pump.FirmwareVersion);
            log.Event(now, 0, 0, "SERIAL_PREFLIGHT",
                $"port={serialPort};fw={pump.FirmwareVersion};firmware_limit_ms={pump.FirmwarePulseLimitMs}");
            stimulusAudio = new RetrievalAudio(gameObject, false);
            stimulusAudio.StartNoise();
            activeAnchor = now + AudioLookAhead + .10;
            screen = Screen.Task;
            view.ShowFixation();
            log.Event(now, 0, 0, "SESSION_START", $"mode=real_serial;port={serialPort}");
        }

        private void Update()
        {
            double now = Clock;
            try
            {
                pump?.Poll();
                if (pump != null && pump.Faulted)
                    throw new InvalidOperationException("Pump connection failed. " + pump.Detail);
                if (screen == Screen.Preflight && pump.Ready)
                {
                    StartTask(now);
                    return;
                }
                if (screen == Screen.Task)
                    RunTask(now);
            }
            catch (Exception ex)
            {
                Fail(ex);
            }
        }

        private void RunTask(double now)
        {
            double active = now - activeAnchor - pauseTotal;
            int next = currentIndex + 1;
            if (queuedIndex < 0 && next < plan.TrialCount &&
                active >= plan.Trials[next].PlannedActiveSeconds - AudioLookAhead)
            {
                RetrievalTrial trial = plan.Trials[next];
                double lead = Math.Max(MinimumAudioLead, trial.PlannedActiveSeconds - active);
                queuedIndex = next;
                queuedAt = now + lead;
                queuedDsp = stimulusAudio.ScheduleTone(trial.ToneRight, lead);
                log.Event(now, Math.Max(0, active), trial.Number, "TONE_QUEUED",
                    Invariant($"side={Side(trial.ToneRight)};target_mono={queuedAt:F6};target_dsp={queuedDsp:F6}"));
            }

            if (queuedIndex >= 0 && now >= queuedAt)
                BeginQueuedTrial(now);

            if (currentIndex >= 0 && !starShown && active >= toneActive + plan.StarDelaySeconds)
            {
                RetrievalTrial trial = plan.Trials[currentIndex];
                starShown = true;
                starAt = now;
                starActive = active;
                view.ShowStar(trial.StarRight);
                log.Event(now, active, trial.Number, "STAR_SHOWN", $"side={Side(trial.StarRight)}");
            }

            if (starShown && responseKey == null)
            {
                if (Input.GetKeyDown(KeyCode.F))
                    Respond("F", now);
                else if (Input.GetKeyDown(KeyCode.J))
                    Respond("J", now);
            }

            if (Input.GetKeyDown(KeyCode.Space))
            {
                OpenReport(now);
                return;
            }

            if (currentIndex == plan.TrialCount - 1 && starShown &&
                active >= Math.Max(plan.TrialCount * plan.TrialSeconds, toneActive + plan.StarDelaySeconds))
            {
                SaveTrial();
                if (confirmedPulses != plan.PulseCount)
                    throw new InvalidOperationException("The pump did not confirm every scheduled pulse.");
                EndSession("completed");
                screen = Screen.Finished;
                view.ShowFinished();
            }
        }

        private void BeginQueuedTrial(double now)
        {
            if (currentIndex >= 0)
                SaveTrial();
            currentIndex = queuedIndex;
            queuedIndex = -1;
            RetrievalTrial trial = plan.Trials[currentIndex];
            toneAt = queuedAt;
            toneActive = Math.Max(0, toneAt - activeAnchor - pauseTotal);
            starAt = starActive = responseAt = responseActive = double.NaN;
            responseKey = null;
            starShown = false;
            view.ShowFixation();
            log.Event(now, toneActive, trial.Number, "TONE_ONSET_TARGET",
                Invariant($"side={Side(trial.ToneRight)};target_mono={toneAt:F6};target_dsp={queuedDsp:F6}"));
            if (trial.Pulse == 0)
                return;

            if (pulseIndex != 0)
                throw new InvalidOperationException("The previous pump pulse has not been confirmed off.");
            pulseIndex = trial.Pulse;
            pulseTrial = trial.Number;
            pulsePlan = trial.PlannedActiveSeconds;
            pulseToneTarget = toneAt;
            pulseStart = pulseEnd = double.NaN;
            pulseStartDeviceMs = pulseEndDeviceMs = null;
            log.Event(now, toneActive, trial.Number, "PULSE_REQUEST",
                Invariant($"pulse={pulseIndex};mode=real_serial;tone_target_mono={pulseToneTarget:F6};duration_s={plan.PulseSeconds:F3}"));
            if (!pump.RequestPulse())
                throw new InvalidOperationException("The pump was not ready at the scheduled cue. " + pump.Detail);
        }

        private void HandleSerialRecord(MockSerialRecord record)
        {
            log.Serial(pulseIndex, pulseIndex == 0 ? TrialNumber : pulseTrial, record);
            if (pulseIndex == 0 || record.Direction != "rx")
                return;
            if (record.Kind == "ack")
            {
                pulseStart = record.At;
                pulseStartDeviceMs = record.DeviceStateSinceMs;
            }
            if ((record.Kind == "timed_stop_ack" || record.Kind == "stop_ack" || record.Kind == "auto_off") &&
                double.IsNaN(pulseEnd))
            {
                pulseEnd = record.At;
                pulseEndDeviceMs = record.DeviceStateSinceMs;
            }
            if (record.Kind == "final_status")
            {
                SavePulse(record.At, "confirmed");
                confirmedPulses++;
            }
        }

        private void SavePulse(double now, string result)
        {
            log.Event(now, Active(now), pulseTrial, "PULSE_END", $"pulse={pulseIndex};status={result}");
            log.Pulse(pulseIndex, pulseTrial, pulsePlan, pulseStart, pulseEnd, result,
                pulseToneTarget, pulseStartDeviceMs, pulseEndDeviceMs);
            pulseIndex = 0;
        }

        private void Respond(string key, double now)
        {
            responseKey = key;
            responseAt = now;
            responseActive = Active(now);
            log.Event(now, responseActive, TrialNumber, "RESPONSE",
                Invariant($"key={key};rt_ms={(responseActive - starActive) * 1000:F3}"));
        }

        private void SaveTrial()
        {
            double? reaction = responseKey == null ? (double?)null : (responseActive - starActive) * 1000;
            log.Trial(plan.Trials[currentIndex], toneAt, starAt, responseAt, responseActive, responseKey, reaction);
        }

        private void OpenReport(double now)
        {
            if (queuedIndex >= 0)
            {
                stimulusAudio.StopTone();
                log.Event(now, Active(now), plan.Trials[queuedIndex].Number, "TONE_CANCELLED_BEFORE_ONSET", "report_pause");
                queuedIndex = -1;
            }

            reportActive = Active(now);
            reportPress = now;
            reportCount++;
            screen = Screen.Report;
            log.Event(now, reportActive, TrialNumber, "REPORT_OPEN", $"report={reportCount}");
            view.ShowReport();
        }

        private void SaveReport(RetrievalReport report)
        {
            if (screen != Screen.Report)
                return;
            try
            {
                double now = Clock;
                log.Report(reportCount, TrialNumber, reportPress, reportActive, now,
                    report.Keywords.Trim(), report.Clarity, report.Specificity, report.Origin);
                pauseTotal += now - reportPress;
                log.Event(now, reportActive, TrialNumber, "REPORT_SAVE",
                    Invariant($"report={reportCount};paused_wall_s={now - reportPress:F6}"));
                screen = Screen.Task;
                if (starShown)
                    view.ShowStar(plan.Trials[currentIndex].StarRight);
                else
                    view.ShowFixation();
            }
            catch (Exception ex)
            {
                Fail(ex);
            }
        }

        private void EndSession(string result)
        {
            try
            {
                ClosePumpConnection();
                if (log == null)
                    return;
                double now = Clock;
                if (pulseIndex != 0)
                    SavePulse(now, double.IsNaN(pulseEnd) ? "off_unconfirmed" : "interrupted");
                log.Event(now, Active(now), TrialNumber, "SESSION_END", $"status={result}");
                log.Finish(result);
            }
            finally
            {
                RetrievalLog ending = log;
                log = null;
                try { ending?.Dispose(); }
                finally { stimulusAudio?.Stop(); }
            }
        }

        private void ClosePumpConnection()
        {
            RealSerialDevice device = pump;
            pump = null;
            if (device == null)
                return;
            try
            {
                device.Dispose();
                device.Poll();
            }
            finally
            {
                device.Trace -= HandleSerialRecord;
            }
        }

        private void OnDestroy()
        {
            try
            {
                EndSession("aborted");
            }
            catch (Exception ex)
            {
                Debug.LogException(ex, this);
            }
            stimulusAudio?.Dispose();
        }

        private void Fail(Exception error)
        {
            Debug.LogException(error, this);
            try { EndSession("aborted"); }
            catch (Exception logError) { Debug.LogException(logError, this); }
            screen = Screen.Error;
            view?.ShowError(error.Message);
        }

        private double Active(double now) => activeAnchor == 0 ? 0 :
            Math.Max(0, (screen == Screen.Report ? reportPress : now) - activeAnchor - pauseTotal);

        private static string AbsoluteOption(string[] args, string option)
        {
            int index = Array.IndexOf(args, option);
            if (index < 0)
                return null;
            if (index + 1 >= args.Length || !Path.IsPathRooted(args[index + 1]))
                throw new ArgumentException($"Pass an absolute path after {option}.");
            return Path.GetFullPath(args[index + 1]);
        }

        private static string Side(bool right) => right ? "R" : "L";
        private static string Invariant(FormattableString value) => value.ToString(CultureInfo.InvariantCulture);
    }
}
