using System;
using System.IO;
using UnityEngine;

namespace OdorStudy
{
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Camera))]
    public sealed class ExperimentController : MonoBehaviour
    {
        private const double PlantAAfterFadeSeconds = 2d;
        private const double AutoConfirmDelaySeconds = 0.245d;
        private const double AttentionWindowSeconds = 1d;
        private const float AttentionAngleDegrees = 30f;
        private const double OperatorCompletionSeconds = 2.5d;
        private const double HeadsetStartupSeconds = 12d;
        private const double HeadsetTrackingTimeoutSeconds = 3d;
        private const double HeadsetErrorDisplaySeconds = 8d;
        private const string SerialDryRunMarker = "SerialDryRun.txt";
        private const string SerialDryRunFlag = "-odorSerialDryRun";

        private enum Step
        {
            Entrance,
            FadeOut,
            FadeIn,
            PlantADelay,
            RatePlantA,
            WaitToArm,
            Armed,
            WaitForOdorLead,
            PlantBDelay,
            RatePlantB,
            WaitForStationMinimum,
            Exit,
            FinalFade,
            ConnectingDevice,
            Complete,
            Aborted
        }

        private ExperimentConfig config;
        private SessionLogger logger;
        private DesktopSimRig desktop;
        private HeadsetPreviewRig headset;
        private HeadsetRatingInput headsetRatingInput;
        private bool headsetPreview;
        private bool headsetStarting;
        private double headsetDeadline;
        private string headsetError;
        private double headsetExitAt;
        private RatingPanel panel;
        private OperatorSession operatorSession;
        private MockSerialDevice mockSerial;
        private RealSerialDevice realSerial;
        private string serialDryRunPort;
        private int serialStudyPulseMs;
        private string mockPulseEventId = string.Empty;
        private string realPulseEventId = string.Empty;
        private bool mockSerialMode;
        private string sessionDirectory = string.Empty;
        private StationController[] stations;
        private AudioSource[] ambient = Array.Empty<AudioSource>();
        private int stationIndex;
        private Step step;
        private double stationStarted;
        private double stepStarted;
        private double nextGazeAt;
        private double lastEventOnset = double.NegativeInfinity;
        private double eventTriggerTime;
        private double loggedEventOnset;
        private double? pausedAt;
        private float eventOnsetAngle;
        private float minimumEventAngle;
        private int selectedRating;
        private bool ratingWarned;
        private bool autoRun;
        private bool autoLookAway;
        private bool eventForced;
        private bool animationPlaying;
        private bool attentionWindowOpen;
        private bool audioWasPaused;
        private bool operatorLaunchRequired;

        private StationController Station => stations[stationIndex];
        private bool EventPaired => string.Equals(config.version, Station.PairedVersion, StringComparison.Ordinal);
        private bool UsesDesktopLook => !headsetPreview && !autoRun;
        private static double Clock => Time.realtimeSinceStartupAsDouble;

        private void Start()
        {
            string[] args = Environment.GetCommandLineArgs();
            autoRun = Array.IndexOf(args, "-odorAutoRun") >= 0;
            autoLookAway = autoRun && Array.IndexOf(args, "-odorAutoLookAway") >= 0;

            try
            {
                headsetPreview = File.Exists(Path.Combine(Application.streamingAssetsPath, HeadsetPreviewRig.PackageMarker));
                bool serialDryRun = File.Exists(Path.Combine(Application.streamingAssetsPath, SerialDryRunMarker));
                if (serialDryRun || Array.IndexOf(args, SerialDryRunFlag) >= 0)
                {
                    operatorLaunchRequired = true;
                    if (!serialDryRun || Array.IndexOf(args, OperatorSession.SessionFlag) >= 0 ||
                        Array.IndexOf(args, OperatorSession.MockSerialFlag) >= 0 ||
                        File.Exists(Path.Combine(Application.streamingAssetsPath, OperatorSession.PackageMarker)) ||
                        File.Exists(Path.Combine(Application.streamingAssetsPath, OperatorSession.MockSerialPackageMarker)))
                        throw new InvalidOperationException("Real serial is available only in the standalone dry-run package.");

                    serialDryRunPort = OperatorSession.RequiredArgument(args, SerialDryRunFlag);
                    realSerial = new RealSerialDevice(serialDryRunPort);
                }

                if (headsetPreview)
                {
                    autoRun = false;
                    autoLookAway = false;
                    headset = new HeadsetPreviewRig(transform);
                    headsetRatingInput = new HeadsetRatingInput();
                    headsetStarting = true;
                    headsetDeadline = Clock + HeadsetStartupSeconds;
                    return;
                }

                if (realSerial != null)
                {
                    InitializeSession(args, null);
                    return;
                }

                mockSerialMode = Array.IndexOf(args, OperatorSession.MockSerialFlag) >= 0 ||
                    File.Exists(Path.Combine(Application.streamingAssetsPath, OperatorSession.MockSerialPackageMarker));
                operatorLaunchRequired = mockSerialMode || Array.IndexOf(args, OperatorSession.SessionFlag) >= 0 ||
                    File.Exists(Path.Combine(Application.streamingAssetsPath, OperatorSession.PackageMarker));
                operatorSession = OperatorSession.Open(args);
                if (operatorSession == null && operatorLaunchRequired)
                {
                    Debug.LogError(mockSerialMode
                        ? "Open the simulated serial operator console to start a participant session."
                        : "Open the M3a operator console to start a participant session.");
                    Application.Quit(2);
                    return;
                }

                string scenario = mockSerialMode
                    ? OperatorSession.RequiredArgument(args, OperatorSession.MockSerialFlag)
                    : null;
                if (scenario != null)
                    mockSerial = new MockSerialDevice(scenario);
                InitializeSession(args, scenario);
            }
            catch (Exception error)
            {
                Fail(error);
            }
        }

        private void InitializeSession(string[] args, string scenario)
        {
            config = ConfigLoader.Load();
            if (headsetPreview)
            {
                config.desktopSim = false;
                config.odor.simulate = true;
            }
            operatorSession?.ApplyAssignment(config, args);
            if (realSerial != null)
            {
                config.participantId = headsetPreview ? "M4-SERIAL-DRYRUN" : "M3C-DRYRUN";
                config.retrievalGroup = string.Empty;
                config.bottleCode = string.Empty;
                config.version = "A";
                config.desktopSim = !headsetPreview;
                config.odor.enabled = true;
                config.odor.simulate = false;
                config.odor.port = serialDryRunPort;
                config.odor.baud = RealSerialDevice.BaudRate;
                serialStudyPulseMs = config.odor.pulseMs;
                config.odor.pulseMs = 0;
                config.odor.duty = RealSerialDevice.DutyPercent;
                config.odor.odorLeadMs = 0;
            }
            GameObject stationRoot = GameObject.Find("Greenhouse/Stations");
            if (stationRoot == null)
                throw new InvalidOperationException("Greenhouse/Stations is missing. Rebuild the scene.");

            Transform root = stationRoot.transform;
            stations = new[]
            {
                new StationController(root, "S0_Entrance", null, null),
                new StationController(root, "S1_Door", "E_BELL", "B"),
                new StationController(root, "S2_Bed", "E_KEY", "A"),
                new StationController(root, "S3_Bench", "E_POTS", "C"),
                new StationController(root, "S4_Exit", null, null)
            };

            Transform ambientRoot = root.parent.Find("Ambient");
            if (ambientRoot != null)
                ambient = ambientRoot.GetComponentsInChildren<AudioSource>();

            panel = new RatingPanel(GetComponent<Camera>(), root.parent, headsetPreview);
            if (!headsetPreview)
                desktop = new DesktopSimRig(transform);
            logger = new SessionLogger(config, mockSerialMode || realSerial != null, headset?.HeadsetName,
                realSerial != null);
            sessionDirectory = logger.DirectoryPath;

            Application.runInBackground = true;
            Application.targetFrameRate = 90;
            if (UsesDesktopLook && mockSerial == null && realSerial == null)
                DesktopSimRig.CaptureMouse();

            string sessionMode = headsetPreview
                ? "desktopSim=false;odorSim=true;mode=headset_preview"
                : "desktopSim=true;odorSim=true";
            if (mockSerialMode)
                sessionMode += $";device=mock_serial;scenario={scenario}";
            if (realSerial != null)
            {
                string desktopMode = config.desktopSim ? "true" : "false";
                sessionMode = $"desktopSim={desktopMode};odorSim=false;mode=serial_dry_run;port={config.odor.port};version=A";
            }
            Log("SESSION_START", sessionMode);
            if (operatorSession != null)
                Log("OPERATOR_ACTION", "action=start");

            if (mockSerial != null || realSerial != null)
            {
                // Start the station timer and ambience after connection verification.
                panel.SetFade(1f);
                stationStarted = Clock;
                ChangeStep(Step.ConnectingDevice, stationStarted);
                if (realSerial != null)
                {
                    realSerial.Trace += LogRealSerialRecord;
                    realSerial.BeginPreflight(stationStarted);
                }
                else
                {
                    mockSerial.Trace += LogMockSerialRecord;
                    mockSerial.BeginPreflight(stationStarted);
                }
                logger.FlushIfDue(stationStarted);
                PublishOperatorStatus(stationStarted, true);
                return;
            }

            BeginParticipantFlow();
        }

        private void BeginParticipantFlow()
        {
            EnterStation();
            ChangeStep(Step.Entrance, stationStarted);
            foreach (AudioSource source in ambient)
                source.Play();
            nextGazeAt = Clock;
            if (operatorSession != null)
            {
                logger.FlushIfDue(nextGazeAt);
                PublishOperatorStatus(nextGazeAt, true);
            }
        }

        private void Update()
        {
            if (headsetError != null)
            {
                if (Clock >= headsetExitAt)
                    Application.Quit(1);
                return;
            }

            if (step == Step.Complete)
            {
                if (autoRun && Clock - stepStarted >= 0.15d)
                    Application.Quit();
                else if (operatorSession != null && Clock - stepStarted >= OperatorCompletionSeconds)
                    Application.Quit();
                return;
            }

            if (headsetPreview && !UpdateHeadsetPreview())
                return;

            if (logger == null)
                return;

            try
            {
                double now = Clock;
                if (mockSerial != null)
                {
                    mockSerial.Poll(now);
                    if (mockSerial.Faulted)
                    {
                        AbortForMockSerialFault();
                        return;
                    }
                }
                if (realSerial != null)
                {
                    realSerial.Poll();
                    if (realSerial.Faulted)
                    {
                        AbortForRealSerialFault();
                        return;
                    }
                }

                if (operatorSession != null && !PollOperator(now))
                    return;

                if (step == Step.ConnectingDevice)
                {
                    if (realSerial?.Ready ?? mockSerial.Ready)
                    {
                        if (realSerial != null)
                        {
                            config.odor.pulseMs = realSerial.FirmwarePulseLimitMs;
                            logger.RecordSerialPulseLimit(config.odor.pulseMs);
                            logger.LogEvent(now, Station.Name, "SERIAL_PREFLIGHT", FormattableString.Invariant(
                                $"fw={realSerial.FirmwareVersion};firmware_limit_ms={config.odor.pulseMs};study_pulse_ms={serialStudyPulseMs}"));
                        }
                        if (UsesDesktopLook)
                            DesktopSimRig.CaptureMouse();
                        BeginParticipantFlow();
                    }
                    else
                    {
                        logger.FlushIfDue(now);
                    }
                    return;
                }

                if (UsesDesktopLook)
                    desktop.PollLook(step != Step.FadeOut && step != Step.FadeIn && step != Step.FinalFade);

                now = Clock;
                UpdateEvent(now);
                UpdateFlow(now);
                if (logger != null)
                {
                    double sampleAt = Clock;
                    SampleGaze(sampleAt);
                    logger.FlushIfDue(sampleAt);
                }
            }
            catch (Exception error)
            {
                Fail(error);
            }
        }

        private bool UpdateHeadsetPreview()
        {
            try
            {
                double now = Clock;
                if (!headset.UpdatePose())
                {
                    headsetRatingInput.Reset();
                    if (now >= headsetDeadline)
                        Fail(new InvalidOperationException(headsetStarting
                            ? "No tracked OpenXR headset. Start VIVE PC streaming and relaunch the preview."
                            : "OpenXR headset tracking was lost. Reconnect the headset and relaunch the preview."));
                    return false;
                }

                headsetDeadline = now + HeadsetTrackingTimeoutSeconds;
                if (!headsetStarting)
                    return true;

                headsetStarting = false;
                InitializeSession(Array.Empty<string>(), null);
                Application.onBeforeRender += RefreshHeadsetRenderPose;
                return true;
            }
            catch (Exception error)
            {
                Fail(error);
                return false;
            }
        }

        private void RefreshHeadsetRenderPose()
        {
            headset.UpdatePose();
        }

        private void OnGUI()
        {
            if (step == Step.ConnectingDevice && realSerial != null && logger != null)
            {
                GUI.Label(new Rect(24f, 24f, Screen.width - 48f, 24f),
                    $"Odor serial dry run · {config.odor.port} · {realSerial.State}");
                GUI.Label(new Rect(24f, 56f, Screen.width - 48f, 40f), realSerial.Detail);
                return;
            }

            if (!headsetStarting && headsetError == null)
                return;

            GUI.DrawTexture(new Rect(0f, 0f, Screen.width, Screen.height), Texture2D.blackTexture);
            GUI.Label(new Rect(24f, 24f, Screen.width - 48f, 24f), "Odor · Headset Preview");
            GUI.Label(new Rect(24f, 56f, Screen.width - 48f, 40f),
                headsetError ?? "Waiting for a tracked OpenXR headset…");
        }

        private bool PollOperator(double now)
        {
            string action = operatorSession.ReadCommand(now);
            switch (action)
            {
                case "pause":
                    if (!pausedAt.HasValue)
                    {
                        pausedAt = now;
                        audioWasPaused = AudioListener.pause;
                        AudioListener.pause = true;
                        if (UsesDesktopLook)
                            DesktopSimRig.ReleaseMouse();
                        logger.LogEvent(now, Station.Name, "OPERATOR_ACTION", "action=pause");
                    }
                    break;
                case "resume":
                    if (pausedAt.HasValue)
                    {
                        ResumeFromPause(now);
                        logger.LogEvent(now, Station.Name, "OPERATOR_ACTION", "action=resume");
                    }
                    break;
                case "abort":
                    logger.LogEvent(now, Station.Name, "OPERATOR_ACTION", "action=abort");
                    FinishSession(false);
                    Application.Quit();
                    return false;
            }

            PublishOperatorStatus(now, action != null);
            if (!pausedAt.HasValue)
                return true;

            logger.FlushIfDue(now);
            return false;
        }

        private void PublishOperatorStatus(double now, bool immediate, string terminalState = null, string error = "")
        {
            if (operatorSession == null)
                return;

            string state = terminalState ?? (pausedAt.HasValue ? "paused" : "running");
            string station = stations == null ? string.Empty : Station.Name;
            double elapsed = Math.Max(0d, (pausedAt ?? now) - stationStarted);
            operatorSession.Publish(now, state, station, step.ToString(), elapsed, sessionDirectory, immediate, error,
                mockSerialMode ? mockSerial?.State ?? "error" : null,
                mockSerialMode ? mockSerial?.Detail ?? error : string.Empty, mockSerial?.LastAckMilliseconds);
        }

        private void ResumeFromPause(double now)
        {
            if (!pausedAt.HasValue)
                return;

            double duration = now - pausedAt.Value;
            // Shift scheduling markers while keeping all recorded timestamps on the real clock.
            stationStarted += duration;
            stepStarted += duration;
            nextGazeAt += duration;
            lastEventOnset += duration;
            AudioListener.pause = audioWasPaused;
            pausedAt = null;
        }

        private void UpdateFlow(double now)
        {
            double elapsed = now - stepStarted;
            switch (step)
            {
                case Step.Entrance:
                    if (now - stationStarted >= config.timing.entranceSec)
                        BeginFadeOut(now);
                    break;
                case Step.FadeOut:
                    panel.SetFade((float)(elapsed / config.timing.fadeSec));
                    if (elapsed >= config.timing.fadeSec)
                    {
                        panel.Hide();
                        stationIndex++;
                        EnterStation();
                        double fadeInTime = Clock;
                        ChangeStep(Step.FadeIn, fadeInTime);
                        logger.LogEvent(fadeInTime, Station.Name, "FADE_IN", string.Empty);
                    }
                    break;
                case Step.FadeIn:
                    panel.SetFade(1f - (float)(elapsed / config.timing.fadeSec));
                    if (elapsed >= config.timing.fadeSec)
                        ChangeStep(stationIndex == stations.Length - 1 ? Step.Exit : Step.PlantADelay, now);
                    break;
                case Step.PlantADelay:
                    if (elapsed >= PlantAAfterFadeSeconds)
                        ShowRating(true);
                    break;
                case Step.RatePlantA:
                case Step.RatePlantB:
                    UpdateRating(now);
                    break;
                case Step.WaitToArm:
                    if (elapsed >= config.timing.armDelaySec
                        && now - lastEventOnset >= config.timing.minInterEventSec)
                    {
                        ArmEvent(now);
                        TryTriggerEvent(now);
                    }
                    break;
                case Step.Armed:
                    TryTriggerEvent(now);
                    break;
                case Step.WaitForOdorLead:
                    if (elapsed >= config.odor.odorLeadMs / 1000d)
                        BeginEvent(now);
                    break;
                case Step.PlantBDelay:
                    if (elapsed >= config.timing.ratingBDelaySec)
                        ShowRating(false);
                    break;
                case Step.WaitForStationMinimum:
                    if (now - stationStarted >= config.timing.stationMinSec
                        && !animationPlaying && !attentionWindowOpen)
                        BeginFadeOut(now);
                    break;
                case Step.Exit:
                    if (now - stationStarted >= config.timing.exitSec)
                        BeginFadeOut(now, final: true);
                    break;
                case Step.FinalFade:
                    panel.SetFade((float)(elapsed / config.timing.fadeSec));
                    if (elapsed >= config.timing.fadeSec && (mockSerial == null || mockSerial.Ready)
                        && (realSerial == null || realSerial.Ready))
                    {
                        panel.Hide();
                        panel.ShowFinalOverlay();
                        FinishSession(true);
                    }
                    break;
            }
        }

        private void EnterStation()
        {
            if (headsetPreview)
                headset.PlaceAt(Station.View);
            else
                desktop.PlaceAt(Station.View);
            if (stationIndex == 0)
            {
                panel.ShowMessage(RatingPanel.Welcome, Station.View);
                panel.SetFade(0f);
            }
            else if (stationIndex == stations.Length - 1)
            {
                panel.ShowMessage(RatingPanel.Completion, Station.View);
            }

            Physics.SyncTransforms();
            stationStarted = Clock;
            logger.LogEvent(stationStarted, Station.Name, "STATE_ENTER", string.Empty);
        }

        private void BeginFadeOut(double now, bool final = false)
        {
            ChangeStep(final ? Step.FinalFade : Step.FadeOut, now);
            logger.LogEvent(now, Station.Name, "FADE_OUT", string.Empty);
        }

        private void ChangeStep(Step nextStep, double now)
        {
            step = nextStep;
            stepStarted = now;
        }

        private void ShowRating(bool plantA)
        {
            selectedRating = 0;
            headsetRatingInput?.Reset();
            ratingWarned = false;
            Station.Highlight(plantA);
            panel.ShowRating(Station.View);
            Physics.SyncTransforms();
            double shown = Clock;
            ChangeStep(plantA ? Step.RatePlantA : Step.RatePlantB, shown);
            logger.LogEvent(shown, Station.Name, "RATING_SHOWN", plantA ? "plant=A" : "plant=B");
        }

        private void UpdateRating(double now)
        {
            double elapsed = now - stepStarted;

            if (autoRun)
            {
                if (elapsed >= AutoConfirmDelaySeconds)
                {
                    SelectRating(3);
                    ConfirmRating(now);
                }
                return;
            }

            int key = DesktopSimRig.SelectedRating();
            if (key > 0)
                SelectRating(key);

            bool controllerConfirm = false;
            if (headsetRatingInput != null)
            {
                headsetRatingInput.Poll(out int direction, out bool triggerPressed);
                if (key == 0 && direction != 0)
                {
                    int value = selectedRating == 0 ? 3 : Mathf.Clamp(selectedRating + direction, 1, 5);
                    if (value != selectedRating)
                    {
                        SelectRating(value);
                        string tilt = direction < 0 ? "left" : "right";
                        logger.LogEvent(now, Station.Name, "RATING_INPUT",
                            $"control=thumbstick;direction={tilt};value={value}");
                    }
                }
                // Selection and confirmation require separate inputs.
                controllerConfirm = triggerPressed && direction == 0 && key == 0;
            }

            bool keyboardConfirm = Input.GetKeyDown(KeyCode.Space);
            if (selectedRating != 0 && (keyboardConfirm || controllerConfirm))
            {
                if (!keyboardConfirm)
                    logger.LogEvent(now, Station.Name, "RATING_INPUT", $"control=trigger;value={selectedRating}");
                ConfirmRating(now);
                return;
            }

            if (!ratingWarned && elapsed >= config.timing.ratingWarnSec)
            {
                ratingWarned = true;
                string plant = step == Step.RatePlantA ? "A" : "B";
                Log("RATING_WARN", $"plant={plant}");
                Debug.LogWarning($"Waiting for plant {plant} rating at {Station.Name}.");
            }
        }

        private void SelectRating(int value)
        {
            selectedRating = value;
            panel.Highlight(value);
        }

        private void ConfirmRating(double now)
        {
            bool plantA = step == Step.RatePlantA;
            string plant = plantA ? "A" : "B";
            double reactionMilliseconds = (now - stepStarted) * 1000d;

            panel.Hide();
            Station.ClearHighlight();
            Physics.SyncTransforms();
            logger.LogRating(Station.Name, plant, selectedRating, reactionMilliseconds);
            string detail = FormattableString.Invariant($"plant={plant};value={selectedRating};rt_ms={reactionMilliseconds:F3}");
            logger.LogEvent(now, Station.Name, "RATING_DONE", detail);
            ChangeStep(plantA ? Step.WaitToArm : Step.WaitForStationMinimum, now);
        }

        private void ArmEvent(double now)
        {
            if (autoLookAway)
                transform.rotation = Quaternion.LookRotation(transform.position - Station.EventAnchor.position, Station.View.up);

            ChangeStep(Step.Armed, now);
            logger.LogEvent(now, Station.Name, "EVENT_ARMED", $"eventId={Station.EventId}");
        }

        private void TryTriggerEvent(double now)
        {
            float angle = AngleToEvent();
            bool lookingAtEvent = angle <= config.timing.gazeAngleDeg;
            if (!lookingAtEvent && now - stepStarted < config.timing.maxArmWaitSec)
                return;

            eventForced = !lookingAtEvent;
            eventTriggerTime = now;
            string paired = EventPaired ? "true" : "false";
            string forced = eventForced ? "true" : "false";
            string trigger = FormattableString.Invariant(
                $"eventId={Station.EventId};paired={paired};forced={forced};angle_deg={angle:R}");
            logger.LogEvent(now, Station.Name, "EVENT_TRIGGER", trigger);

            if (config.odor.enabled && EventPaired)
            {
                if (realSerial != null)
                {
                    realPulseEventId = Station.EventId;
                    BeginEvent(Clock);
                    double requestedAt = Clock;
                    logger.LogEvent(requestedAt, Station.Name, "ODOR_CMD",
                        $"mode=serial_dry_run;eventId={realPulseEventId};command=PWM {config.odor.duty};firmware_limit_ms={config.odor.pulseMs}");
                    if (!realSerial.RequestPulse())
                        AbortForRealSerialFault();
                    return;
                }
                else if (mockSerial == null)
                {
                    string command = FormattableString.Invariant(
                        $"mode=simulated;eventId={Station.EventId};command=PULSE {config.odor.channel} {config.odor.pulseMs} {config.odor.duty}");
                    logger.LogEvent(now, Station.Name, "ODOR_CMD", command);
                }
                else if (!RequestMockPulse(now))
                {
                    return;
                }
            }

            if (config.odor.odorLeadMs == 0)
                BeginEvent(now);
            else
                ChangeStep(Step.WaitForOdorLead, now);
        }

        private bool RequestMockPulse(double now)
        {
            mockPulseEventId = Station.EventId;
            string command = FormattableString.Invariant(
                $"mode=mock_serial;eventId={mockPulseEventId};requested_ms={config.odor.pulseMs};mock_firmware_limit_ms={MockSerialDevice.FirmwarePulseLimitMs};command=PULSE {config.odor.channel} {config.odor.pulseMs} {config.odor.duty}");
            logger.LogEvent(now, Station.Name, "ODOR_CMD", command);
            if (mockSerial.RequestPulse(now, config.odor.pulseMs, config.odor.duty))
                return true;

            if (!mockSerial.Faulted)
                logger.LogEvent(now, Station.Name, "ODOR_ERR",
                    $"mode=mock_serial;eventId={mockPulseEventId};kind=request_rejected");
            AbortForMockSerialFault();
            return false;
        }

        private void LogMockSerialRecord(MockSerialRecord record)
        {
            logger.LogDeviceRecord(Station.Name, record);

            string eventName;
            switch (record.Kind)
            {
                case "ack": eventName = "ODOR_ACK"; break;
                case "auto_off": eventName = "ODOR_DONE"; break;
                case "error":
                case "disconnect":
                case "timeout": eventName = "ODOR_ERR"; break;
                default: return;
            }

            string scope = string.IsNullOrEmpty(mockPulseEventId) ? "preflight" : "pulse";
            string detail = FormattableString.Invariant(
                $"mode=mock_serial;scope={scope};eventId={mockPulseEventId};request_id={record.RequestId};kind={record.Kind};line={record.Line}");
            if (record.RoundTripMs.HasValue)
                detail += FormattableString.Invariant($";round_trip_ms={record.RoundTripMs.Value:F3}");
            logger.LogEvent(record.At, Station.Name, eventName, detail);
        }

        private void AbortForMockSerialFault()
        {
            panel.SetFade(1f);
            string error = string.IsNullOrWhiteSpace(mockSerial.Detail) ? "Mock serial request rejected." : mockSerial.Detail;
            FinishSession(false, error);
            Application.Quit(1);
        }

        private void LogRealSerialRecord(MockSerialRecord record)
        {
            logger.LogDeviceRecord(Station.Name, record);

            string eventName;
            switch (record.Kind)
            {
                case "pwm": eventName = "PWM_TX"; break;
                case "ack": eventName = "ODOR_ACK"; break;
                case "auto_off": eventName = "ODOR_DONE"; break;
                case "final_status": eventName = "ODOR_OFF_CONFIRMED"; break;
                case "error":
                case "disconnect":
                case "timeout": eventName = "ODOR_ERR"; break;
                default: return;
            }

            string scope = string.IsNullOrEmpty(realPulseEventId) ? "preflight" : "pulse";
            string detail = FormattableString.Invariant(
                $"mode=serial_dry_run;scope={scope};eventId={realPulseEventId};request_id={record.RequestId};kind={record.Kind};line={record.Line}");
            if (record.DeviceUptimeMs.HasValue)
                detail += FormattableString.Invariant($";device_uptime_ms={record.DeviceUptimeMs.Value}");
            if (record.DeviceStateSinceMs.HasValue)
                detail += FormattableString.Invariant($";device_state_since_ms={record.DeviceStateSinceMs.Value}");
            if (record.RoundTripMs.HasValue)
                detail += FormattableString.Invariant($";round_trip_ms={record.RoundTripMs.Value:F3}");
            logger.LogEvent(record.At, Station.Name, eventName, detail, record.Utc);
        }

        private void AbortForRealSerialFault()
        {
            panel.SetFade(1f);
            string error = string.IsNullOrWhiteSpace(realSerial.Detail)
                ? "Serial dry-run request rejected."
                : realSerial.Detail;
            Debug.LogError(error);
            FinishSession(false, error);
            Application.Quit(1);
        }

        private void BeginEvent(double now)
        {
            Station.Event.Begin();
            lastEventOnset = now;
            loggedEventOnset = now;
            eventOnsetAngle = AngleToEvent();
            minimumEventAngle = eventOnsetAngle;
            animationPlaying = true;
            attentionWindowOpen = true;
            ChangeStep(Step.PlantBDelay, now);
            logger.LogEvent(now, Station.Name, "EVENT_ONSET", $"eventId={Station.EventId}");
        }

        private void UpdateEvent(double now)
        {
            double elapsed = now - lastEventOnset;
            if (animationPlaying)
            {
                bool ended = Station.Event.Tick(elapsed);
                Physics.SyncTransforms();
                if (ended)
                {
                    animationPlaying = false;
                    logger.LogEvent(now, Station.Name, "EVENT_END", $"eventId={Station.EventId}");
                }
            }

            if (!attentionWindowOpen)
                return;

            if (elapsed <= AttentionWindowSeconds)
                minimumEventAngle = Mathf.Min(minimumEventAngle, AngleToEvent());
            if (elapsed >= AttentionWindowSeconds)
            {
                attentionWindowOpen = false;
                logger.LogEventAttention(Station.EventId, EventPaired, eventTriggerTime, loggedEventOnset,
                    eventForced, eventOnsetAngle, minimumEventAngle, minimumEventAngle <= AttentionAngleDegrees);
            }
        }

        private float AngleToEvent()
        {
            return Vector3.Angle(transform.forward, Station.EventAnchor.position - transform.position);
        }

        private void SampleGaze(double now)
        {
            if (now < nextGazeAt)
                return;

            double period = 1d / config.logging.gazeHz;
            // Skip missed intervals after a slow frame instead of duplicating samples.
            nextGazeAt += (Math.Floor((now - nextGazeAt) / period) + 1d) * period;
            string hitObject = Physics.Raycast(transform.position, transform.forward, out RaycastHit hit,
                Mathf.Infinity, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)
                ? hit.collider.gameObject.name
                : string.Empty;
            logger.LogGaze(now, transform, hitObject);
        }

        private void Log(string eventName, string detail = "")
        {
            logger.LogEvent(Clock, Station.Name, eventName, detail);
        }

        private void FinishSession(bool completed, string operatorError = null)
        {
            foreach (AudioSource source in ambient)
            {
                if (source != null)
                    source.Stop();
            }

            if (operatorSession != null && animationPlaying)
                Station.Event.Stop();
            double now = Clock;
            if (!completed && logger != null && mockSerial != null && !mockSerial.Faulted)
                mockSerial.Cancel(now);
            if (realSerial != null)
            {
                try
                {
                    if (!completed && logger != null)
                        realSerial.Cancel();
                }
                finally
                {
                    realSerial.Dispose();
                }
                if (logger != null)
                    realSerial.Poll();
            }
            ResumeFromPause(now);
            ChangeStep(completed ? Step.Complete : Step.Aborted, now);

            if (UsesDesktopLook)
                DesktopSimRig.ReleaseMouse();

            SessionLogger finished = logger;
            logger = null;
            if (finished == null)
            {
                if (operatorError != null)
                    PublishOperatorStatus(Clock, true, "error", operatorError);
                return;
            }

            try
            {
                finished.Finish(Clock, Station.Name, completed);
            }
            finally
            {
                finished.Dispose();
            }
            PublishOperatorStatus(Clock, true,
                operatorError != null ? "error" : (completed ? "completed" : "aborted"), operatorError ?? string.Empty);
        }

        private void Fail(Exception error)
        {
            Debug.LogException(error, this);
            try
            {
                FinishSession(false, error.Message);
            }
            catch (Exception loggingError)
            {
                Debug.LogException(loggingError, this);
                PublishOperatorStatus(Clock, true, "error", error.Message);
            }

            panel?.SetFade(1f);
            if (headsetPreview)
            {
                Application.onBeforeRender -= RefreshHeadsetRenderPose;
                headsetError = error.Message;
                headsetExitAt = Clock + HeadsetErrorDisplaySeconds;
            }
            else if (autoRun || operatorLaunchRequired)
                Application.Quit(1);
        }

        private void OnApplicationQuit()
        {
            AbortIfRunning();
        }

        private void OnDestroy()
        {
            if (headsetPreview)
                Application.onBeforeRender -= RefreshHeadsetRenderPose;
            AbortIfRunning();
        }

        private void AbortIfRunning()
        {
            if (logger == null)
                return;

            try
            {
                if (operatorSession != null)
                    Log("OPERATOR_ACTION", "action=abort;reason=player_closed");
                FinishSession(false);
            }
            catch (Exception error)
            {
                Debug.LogException(error, this);
            }
        }
    }
}
