using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace OdorStudy.Operator
{
    internal static class Program
    {
        [STAThread]
        private static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new OperatorForm(AppDomain.CurrentDomain.BaseDirectory));
        }
    }

    internal sealed class PilotAssignment
    {
        internal readonly string ParticipantId;
        internal readonly string BottleCode;
        internal readonly string Version;

        private PilotAssignment(string participantId, string bottleCode, string version)
        {
            ParticipantId = participantId;
            BottleCode = bottleCode;
            Version = version;
        }

        internal static PilotAssignment Load(string file, string participantId)
        {
            string[] rows = File.ReadAllLines(file, Encoding.UTF8);
            if (rows.Length != 13 || rows[0] != "participantId,bottleCode,version")
                throw new InvalidDataException("Pilot 分配表应包含 12 个有效编号和三列固定字段。");

            var assignments = new Dictionary<string, PilotAssignment>(StringComparer.Ordinal);
            var codes = new HashSet<string>(StringComparer.Ordinal);
            var block = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 1; i < rows.Length; i++)
            {
                string[] fields = rows[i].Split(',');
                string expected = "P" + i.ToString("D3", CultureInfo.InvariantCulture);
                if (fields.Length != 3 || fields[0] != expected || fields[2] != "A" ||
                    !Regex.IsMatch(fields[1], @"\AB[0-9]{2}\z"))
                    throw new InvalidDataException("Pilot 分配表编号、版本或瓶码格式有误。");
                if (!block.Add(fields[1]))
                    throw new InvalidDataException("Pilot 分配表的每个三人区组应包含三个不同瓶码。");
                if (i % 3 == 0)
                    block.Clear();
                codes.Add(fields[1]);
                assignments.Add(expected, new PilotAssignment(expected, fields[1], fields[2]));
            }
            if (codes.Count != 3)
                throw new InvalidDataException("Pilot 分配表应使用三个匿名瓶码。");

            PilotAssignment result;
            if (!assignments.TryGetValue(participantId, out result))
                throw new InvalidDataException("请输入 P001 到 P012 中的一个 Pilot 编号。");
            return result;
        }
    }

    internal sealed class PlayerStatus
    {
        internal string State;
        internal int Acknowledged;
        internal string Station;
        internal string Step;
        internal double StationSeconds;
        internal string LogDirectory;
        internal string Error;
        internal string DeviceState;
        internal string DeviceDetail;
        internal double? DeviceAckMilliseconds;

        internal bool IsTerminal
        {
            get { return State == "completed" || State == "aborted" || State == "error"; }
        }

        internal static PlayerStatus Read(string path)
        {
            using (var file = new FileStream(path, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete))
            using (var reader = new StreamReader(file, Encoding.UTF8))
            {
                string state = reader.ReadLine();
                string acknowledgement = reader.ReadLine();
                string station = reader.ReadLine();
                string step = reader.ReadLine();
                string seconds = reader.ReadLine();
                string directory = reader.ReadLine();
                string error = reader.ReadLine() ?? string.Empty;
                string deviceState = reader.ReadLine();
                string deviceDetail = reader.ReadLine();
                string deviceAck = reader.ReadLine();
                int number;
                double elapsed;
                double ackMilliseconds;
                if ((state != "running" && state != "paused" && state != "completed" &&
                     state != "aborted" && state != "error") ||
                    !int.TryParse(acknowledgement, NumberStyles.None, CultureInfo.InvariantCulture, out number) ||
                    !double.TryParse(seconds, NumberStyles.Float, CultureInfo.InvariantCulture, out elapsed) ||
                    double.IsNaN(elapsed) || double.IsInfinity(elapsed) || elapsed < 0 ||
                    station == null || step == null || directory == null)
                    return null;
                return new PlayerStatus
                {
                    State = state, Acknowledged = number, Station = station, Step = step,
                    StationSeconds = elapsed, LogDirectory = directory, Error = error,
                    DeviceState = deviceState, DeviceDetail = deviceDetail,
                    DeviceAckMilliseconds = double.TryParse(deviceAck, NumberStyles.Float,
                        CultureInfo.InvariantCulture, out ackMilliseconds) &&
                        !double.IsNaN(ackMilliseconds) && !double.IsInfinity(ackMilliseconds) &&
                        ackMilliseconds >= 0 ? (double?)ackMilliseconds : null
                };
            }
        }
    }

    internal sealed class OperatorForm : Form
    {
        private static readonly Color Ink = Color.FromArgb(31, 57, 48);
        private static readonly Color Muted = Color.FromArgb(76, 99, 90);
        private static readonly Color Paper = Color.FromArgb(238, 242, 237);
        private static readonly Color Green = Color.FromArgb(36, 101, 76);
        private static readonly Color Red = Color.FromArgb(150, 49, 45);
        private static readonly string[] MockScenarios =
            { "normal", "preflight_timeout", "pulse_error", "disconnect", "ack_timeout" };
        private static readonly string[] MockScenarioNames =
            { "正常应答", "连接超时", "输出错误", "应答后断连", "输出应答超时" };

        private readonly string playerPath;
        private readonly string assignmentPath;
        private readonly string logRoot;
        private readonly string controlRoot;
        private readonly bool mockMode;
        private readonly Stopwatch deviceClock = Stopwatch.StartNew();
        private readonly TextBox participantId;
        private readonly Label assignmentValue;
        private readonly Label preflight;
        private readonly Label statusValue;
        private readonly Label locationValue;
        private readonly TextBox logPath;
        private readonly Button lookup;
        private readonly Button start;
        private readonly Button pause;
        private readonly Button resume;
        private readonly Button abort;
        private readonly Button openLogs;
        private readonly Timer refresh;
        private readonly ComboBox deviceScenario;
        private readonly Button connectDevice;
        private readonly Button testPulse;
        private readonly Label deviceStateValue;

        private PilotAssignment selected;
        private Process player;
        private string controlDirectory;
        private PlayerStatus status;
        private int sent;
        private DateTime requestAt;
        private DateTime startedAt;
        private DateTime exitedAt;
        private bool closeAfterAbort;
        private bool closeAllowed;
        private MockSerialDevice mockDevice;
        private string deviceLogPath;
        private string deviceLogError;
        private string lastDeviceOutcome;

        internal OperatorForm(string package)
        {
            playerPath = Path.Combine(package, "Greenhouse.exe");
            assignmentPath = Path.Combine(package, "PilotAllocation.csv");
            logRoot = Path.GetFullPath(Path.Combine(package, "Logs"));
            mockMode = File.Exists(Path.Combine(package, "Greenhouse_Data", "StreamingAssets", "MockSerialManaged.txt"));
            string milestone = mockMode ? "M3b" : "M3a";
            controlRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "OdorStudy", milestone, "control");

            Name = "OperatorConsole";
            Text = milestone + " 模拟主试台";
            int deviceSpace = mockMode ? 152 : 0;
            ClientSize = new Size(760, 540 + deviceSpace);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterScreen;
            MaximizeBox = false;
            Font = new Font("Microsoft YaHei UI", 10f);
            AutoScaleMode = AutoScaleMode.Font;
            BackColor = Paper;
            ForeColor = Ink;

            var header = new Panel { Location = Point.Empty, Size = new Size(760, 84), BackColor = Ink };
            Controls.Add(header);
            header.Controls.Add(Caption(Text, 28, 16, 490, 48, 22, Color.White));
            header.Controls.Add(Caption(mockMode ? "软件串口模拟" : "桌面模拟模式",
                570, 29, 162, 25, 11, Color.FromArgb(209, 232, 219)));

            var setup = Card(108, 160);
            setup.Controls.Add(Caption("会话准备", 18, 12, 650, 25, 12, Ink));
            setup.Controls.Add(Caption("参与者编号", 18, 54, 95, 29, 10, Muted));
            participantId = new TextBox
            {
                Name = "ParticipantId", AccessibleName = "参与者编号", CharacterCasing = CharacterCasing.Upper,
                MaxLength = 4, Location = new Point(112, 55), Size = new Size(100, 28)
            };
            setup.Controls.Add(participantId);
            lookup = ActionButton(setup, "Lookup", "核对编号", 224, 50, 100, Color.White, Ink);
            assignmentValue = Caption("瓶码  —     版本  —", 346, 54, 326, 29, 11, Ink);
            assignmentValue.Name = "PilotAssignment";
            setup.Controls.Add(assignmentValue);
            preflight = Caption("请输入 Pilot 编号（P001–P012）。", 18, 108, 664, 38, 10, Muted);
            preflight.Name = "PreflightStatus";
            preflight.AccessibleName = "预检结果";
            setup.Controls.Add(preflight);

            if (mockMode)
            {
                var deviceCard = Card(288, 132);
                deviceCard.Controls.Add(Caption("模拟设备 · 大 ESP32", 18, 12, 650, 25, 12, Ink));
                deviceCard.Controls.Add(Caption("回包情形", 18, 49, 84, 29, 10, Muted));
                deviceScenario = new ComboBox
                {
                    Name = "MockScenario", AccessibleName = "回包情形",
                    DropDownStyle = ComboBoxStyle.DropDownList,
                    Location = new Point(110, 52), Size = new Size(166, 29)
                };
                deviceScenario.Items.AddRange(MockScenarioNames);
                deviceScenario.SelectedIndex = 0;
                deviceCard.Controls.Add(deviceScenario);
                connectDevice = ActionButton(deviceCard, "ConnectDevice", "连接预检", 288, 46, 112, Color.White, Ink);
                testPulse = ActionButton(deviceCard, "TestPulse", "模拟测试脉冲", 412, 46, 138, Color.White, Ink);
                deviceStateValue = Caption("待连接预检", 18, 92, 664, 31, 10, Muted);
                deviceStateValue.Name = "DeviceState";
                deviceStateValue.AccessibleName = "模拟设备状态";
                deviceCard.Controls.Add(deviceStateValue);
                deviceScenario.SelectedIndexChanged += delegate { ResetDevicePreflight(); };
                connectDevice.Click += delegate { ConnectMockDevice(); };
                testPulse.Click += delegate { RunMockPulse(); };
            }

            var session = Card(288 + deviceSpace, 162);
            session.Controls.Add(Caption("会话状态", 18, 12, 160, 26, 12, Ink));
            statusValue = Caption("等待开始", 175, 12, 502, 28, 11, Green);
            statusValue.Name = "SessionState";
            session.Controls.Add(statusValue);
            locationValue = Caption("机位  —     阶段  —", 18, 50, 664, 40, 10, Muted);
            locationValue.Name = "SessionLocation";
            session.Controls.Add(locationValue);
            session.Controls.Add(Caption("日志", 18, 107, 48, 27, 10, Muted));
            logPath = new TextBox
            {
                Name = "LogDirectory", AccessibleName = "日志目录", ReadOnly = true,
                Location = new Point(65, 107), Size = new Size(490, 28), BackColor = Paper, Text = logRoot
            };
            session.Controls.Add(logPath);
            openLogs = ActionButton(session, "OpenLogs", "打开日志", 568, 101, 114, Color.White, Ink);

            int actionTop = 473 + deviceSpace;
            start = ActionButton(this, "Start", "开始会话", 24, actionTop, 156, Green, Color.White);
            pause = ActionButton(this, "Pause", "暂停", 194, actionTop, 112, Color.White, Ink);
            resume = ActionButton(this, "Resume", "继续", 320, actionTop, 112, Color.White, Ink);
            abort = ActionButton(this, "Abort", "中止", 624, actionTop, 112, Color.White, Red);
            start.Height = pause.Height = resume.Height = abort.Height = 42;

            participantId.TextChanged += delegate { CheckSetup(false); };
            participantId.KeyDown += delegate(object sender, KeyEventArgs args)
            {
                if (args.KeyCode == Keys.Enter)
                {
                    args.SuppressKeyPress = true;
                    CheckSetup(true);
                }
            };
            lookup.Click += delegate { CheckSetup(true); };
            start.Click += delegate { StartSession(); };
            pause.Click += delegate { Queue("pause"); };
            resume.Click += delegate { Queue("resume"); };
            abort.Click += delegate
            {
                if (ConfirmAbort())
                    Queue("abort");
            };
            openLogs.Click += delegate { OpenLogDirectory(); };
            FormClosing += OnClosing;
            refresh = new Timer { Interval = mockMode ? 40 : 200 };
            refresh.Tick += delegate { RefreshSession(); };
            refresh.Start();
            UpdateButtons();
        }

        private Panel Card(int top, int height)
        {
            var card = new Panel { Location = new Point(24, top), Size = new Size(712, height), BackColor = Color.White };
            Controls.Add(card);
            return card;
        }

        private static Label Caption(string text, int x, int y, int width, int height, float size, Color color)
        {
            return new Label
            {
                Text = text, Location = new Point(x, y), Size = new Size(width, height),
                TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true, ForeColor = color,
                Font = new Font("Microsoft YaHei UI", size)
            };
        }

        private static Button ActionButton(Control owner, string name, string text, int x, int y, int width,
            Color background, Color foreground)
        {
            var button = new Button
            {
                Name = name, AccessibleName = text, Text = text, UseVisualStyleBackColor = false,
                Location = new Point(x, y), Size = new Size(width, 36), FlatStyle = FlatStyle.Flat,
                BackColor = background, ForeColor = foreground, Cursor = Cursors.Hand
            };
            button.FlatAppearance.BorderColor = background == Color.White ? Color.FromArgb(183, 199, 191) : background;
            owner.Controls.Add(button);
            return button;
        }

        private void CheckSetup(bool requested)
        {
            if (player != null) return;
            selected = null;
            assignmentValue.Text = "瓶码  —     版本  —";
            string id = participantId.Text.Trim();
            if (!requested && id.Length != 4)
            {
                SetPreflight("请输入 Pilot 编号（P001–P012）。", Muted);
                UpdateButtons();
                return;
            }

            try
            {
                PilotAssignment entry = PilotAssignment.Load(assignmentPath, id);
                string config = Path.Combine(Path.GetDirectoryName(playerPath),
                    "Greenhouse_Data", "StreamingAssets", "ExperimentConfig.json");
                if (!File.Exists(playerPath) || !File.Exists(config))
                    throw new FileNotFoundException("桌面播放器或会话配置缺失。");
                CheckWritable(logRoot);
                CheckWritable(controlRoot);
                selected = entry;
                assignmentValue.Text = "瓶码  " + entry.BottleCode + "     版本  " + entry.Version;
                ShowSetupReady();
            }
            catch (Exception error)
            {
                if (!IsOperationalError(error)) throw;
                SetPreflight("预检未通过 · " + error.Message, Red);
            }
            UpdateButtons();
        }

        private void ShowSetupReady()
        {
            if (mockMode && !DeviceReady)
                SetPreflight("编号已核对，播放器和日志目录可用。请完成连接预检。", Muted);
            else
                SetPreflight("预检通过。编号已核对，播放器和日志目录可用。", Green);
        }

        private bool DeviceReady
        {
            get { return mockDevice != null && mockDevice.Ready && deviceLogError == null; }
        }

        private bool DeviceBusy
        {
            get
            {
                return mockDevice != null && deviceLogError == null &&
                    (mockDevice.State == "connecting" || mockDevice.State == "awaiting_ack" || mockDevice.State == "active");
            }
        }

        private void ResetDevicePreflight()
        {
            if (player != null) return;
            if (mockDevice != null)
                mockDevice.Cancel(deviceClock.Elapsed.TotalSeconds);
            mockDevice = null;
            deviceLogPath = deviceLogError = lastDeviceOutcome = null;
            deviceStateValue.Text = "待连接预检";
            deviceStateValue.ForeColor = Muted;
            if (selected != null) ShowSetupReady();
            UpdateButtons();
        }

        private void ConnectMockDevice()
        {
            if (player != null || DeviceBusy) return;
            ResetDevicePreflight();
            try
            {
                CheckWritable(logRoot);
                string directory = Path.Combine(logRoot, "DevicePreflight");
                Directory.CreateDirectory(directory);
                deviceLogPath = Path.Combine(directory, "attempt-" +
                    DateTime.UtcNow.ToString("yyyyMMdd-HHmmssfff", CultureInfo.InvariantCulture) +
                    "-" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".csv");
                File.WriteAllText(deviceLogPath,
                    "t_monotonic_sec,t_utc,direction,kind,request_id,line,round_trip_ms" + Environment.NewLine,
                    new UTF8Encoding(false));
                mockDevice = new MockSerialDevice(MockScenarios[deviceScenario.SelectedIndex]);
                mockDevice.Trace += WriteDeviceTrace;
                mockDevice.BeginPreflight(deviceClock.Elapsed.TotalSeconds);
            }
            catch (Exception error)
            {
                if (!IsOperationalError(error)) throw;
                deviceLogError = "无法启动连接预检 · " + error.Message;
            }
            RenderLocalDevice();
            UpdateButtons();
        }

        private void RunMockPulse()
        {
            if (player != null || !DeviceReady) return;
            mockDevice.RequestPulse(deviceClock.Elapsed.TotalSeconds, MockSerialDevice.FirmwarePulseLimitMs, 50);
            RenderLocalDevice();
            UpdateButtons();
        }

        private void WriteDeviceTrace(MockSerialRecord record)
        {
            lastDeviceOutcome = record.Kind;
            if (deviceLogError != null) return;
            try
            {
                string utc = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);
                string roundTrip = record.RoundTripMs.HasValue
                    ? record.RoundTripMs.Value.ToString("0.000", CultureInfo.InvariantCulture) : string.Empty;
                string csvLine = record.At.ToString("0.000000", CultureInfo.InvariantCulture) + "," + utc + "," +
                    record.Direction + "," + record.Kind + "," + record.RequestId.ToString(CultureInfo.InvariantCulture) +
                    ",\"" + record.Line.Replace("\"", "\"\"") + "\"," + roundTrip + Environment.NewLine;
                File.AppendAllText(deviceLogPath, csvLine, new UTF8Encoding(false));
            }
            catch (Exception error)
            {
                if (!IsOperationalError(error)) throw;
                deviceLogError = "设备日志写入失败 · " + error.Message;
            }
        }

        private void RenderLocalDevice()
        {
            if (deviceLogError != null)
            {
                deviceStateValue.Text = deviceLogError;
                deviceStateValue.ForeColor = Red;
            }
            else if (mockDevice != null)
            {
                RenderDevice(mockDevice.State, mockDevice.Detail, mockDevice.LastAckMilliseconds, lastDeviceOutcome);
            }
            if (selected != null) ShowSetupReady();
        }

        private void RenderDevice(string state, string detail, double? ackMilliseconds, string outcome)
        {
            string label;
            switch (state)
            {
                case "connecting": label = "正在连接预检"; break;
                case "ready": label = outcome == "auto_off" ? "已自动停止 · 就绪" : "设备就绪"; break;
                case "awaiting_ack": label = "等待输出应答"; break;
                case "active": label = "模拟输出中"; break;
                case "error": label = outcome == "timeout" ? "设备应答超时" : "设备报错"; break;
                case "disconnected": label = "模拟连接已断开"; break;
                default: label = "待连接预检"; break;
            }
            if (ackMilliseconds.HasValue)
                label += " · 应答 " + ackMilliseconds.Value.ToString("0.0", CultureInfo.InvariantCulture) + " ms";
            if (!string.IsNullOrEmpty(detail))
                label += " · " + detail;
            deviceStateValue.Text = label;
            deviceStateValue.ForeColor = state == "error" || state == "disconnected" ? Red :
                state == "idle" ? Muted : Green;
        }

        private static void CheckWritable(string directory)
        {
            if (!Path.IsPathRooted(directory))
                throw new IOException("本机目录不可用。");
            Directory.CreateDirectory(directory);
            string probe = Path.Combine(directory, ".preflight-" + Guid.NewGuid().ToString("N"));
            using (var handle = new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                4096, FileOptions.DeleteOnClose))
                handle.WriteByte(0);
        }

        private void StartSession()
        {
            if (player != null) return;
            CheckSetup(true);
            if (selected == null || (mockMode && !DeviceReady)) return;
            try
            {
                controlDirectory = Path.Combine(controlRoot, Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(Path.Combine(controlDirectory, "commands"));
                var info = new ProcessStartInfo
                {
                    FileName = playerPath,
                    WorkingDirectory = Path.GetDirectoryName(playerPath),
                    UseShellExecute = false,
                    WindowStyle = ProcessWindowStyle.Normal,
                    Arguments = "-odorOperatorSession " + QuotePath(controlDirectory) +
                        " -odorParticipantId " + selected.ParticipantId + " -odorBottleCode " + selected.BottleCode +
                        " -odorLogRoot " + QuotePath(logRoot) +
                        (mockMode ? " -odorMockSerial " + MockScenarios[deviceScenario.SelectedIndex] : "")
                };
                player = Process.Start(info);
                if (player == null)
                    throw new InvalidOperationException("播放器未启动。");
                status = null;
                sent = 0;
                startedAt = DateTime.UtcNow;
                exitedAt = DateTime.MinValue;
                logPath.Text = logRoot;
                SetStatus("正在启动播放器…", Green);
                locationValue.Text = "机位  —     阶段  —";
                if (mockMode)
                {
                    mockDevice = null;
                    RenderDevice("connecting", "等待播放器连接", null, null);
                }
            }
            catch (Exception error)
            {
                if (!IsOperationalError(error)) throw;
                SetStatus(error.Message, Red);
            }
            UpdateButtons();
        }

        private static string QuotePath(string path)
        {
            return "\"" + path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + "\"";
        }

        private bool Pending
        {
            get { return sent > (status == null ? 0 : status.Acknowledged); }
        }

        private void Queue(string action)
        {
            if (player == null || Pending || (status != null && status.IsTerminal)) return;
            string temporary = null;
            try
            {
                int number = sent + 1;
                string file = number.ToString("D8", CultureInfo.InvariantCulture) + "." + action;
                string commands = Path.Combine(controlDirectory, "commands");
                string target = Path.Combine(commands, file);
                temporary = Path.Combine(commands, Guid.NewGuid().ToString("N") + ".tmp");
                using (File.Create(temporary)) { }
                File.Move(temporary, target);
                sent = number;
                requestAt = DateTime.UtcNow;
                SetStatus("等待播放器确认…", Green);
            }
            catch (Exception error)
            {
                if (!IsOperationalError(error)) throw;
                DeleteTemporary(temporary);
                SetStatus("操作未送达 · " + error.Message, Red);
            }
            UpdateButtons();
        }

        private void RefreshSession()
        {
            if (player == null)
            {
                if (mockMode && mockDevice != null)
                {
                    mockDevice.Poll(deviceClock.Elapsed.TotalSeconds);
                    RenderLocalDevice();
                    UpdateButtons();
                }
                return;
            }
            ReadStatus();
            if (player.HasExited)
            {
                if (exitedAt == DateTime.MinValue) exitedAt = DateTime.UtcNow;
                if ((status == null || !status.IsTerminal) &&
                    (DateTime.UtcNow - exitedAt).TotalMilliseconds < 600)
                    return;
                ReadStatus();
                if (status == null || !status.IsTerminal)
                    SetStatus("播放器已退出 · 请核对会话日志。", Red);
                player.Dispose();
                player = null;
                if (mockMode && selected != null) ShowSetupReady();
                if (closeAfterAbort)
                {
                    closeAllowed = true;
                    Close();
                    return;
                }
            }
            else
            {
                if (closeAfterAbort && !Pending && (status == null || !status.IsTerminal))
                    Queue("abort");
                if (Pending && (DateTime.UtcNow - requestAt).TotalSeconds > 5)
                    SetStatus("播放器确认超时 · 可在播放器窗口关闭本次会话。", Red);
                else if (status == null && !Pending && (DateTime.UtcNow - startedAt).TotalSeconds > 12)
                    SetStatus("等待启动状态超时 · 可中止本次会话。", Red);
            }
            UpdateButtons();
        }

        private void ReadStatus()
        {
            try
            {
                PlayerStatus current = PlayerStatus.Read(Path.Combine(controlDirectory, "status.txt"));
                if (current == null || (status != null && current.Acknowledged < status.Acknowledged))
                    return;
                status = current;
                locationValue.Text = "机位  " + StationName(status.Station) + "     阶段  " +
                    StepName(status.Step) + "     已用  " + status.StationSeconds.ToString("0.0", CultureInfo.InvariantCulture) + " 秒";
                if (IsSafeLogDirectory(status.LogDirectory)) logPath.Text = status.LogDirectory;
                if (mockMode && status.DeviceState != null)
                    RenderDevice(status.DeviceState, status.DeviceDetail, status.DeviceAckMilliseconds, null);
                if (!Pending || status.IsTerminal)
                {
                    switch (status.State)
                    {
                        case "paused": SetStatus("已暂停", Green); break;
                        case "completed": SetStatus("已完成", Green); break;
                        case "aborted": SetStatus("已中止 · 已保存会话日志", Red); break;
                        case "error": SetStatus(string.IsNullOrEmpty(status.Error) ? "播放器报告错误" : status.Error, Red); break;
                        default: SetStatus("运行中", Green); break;
                    }
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        private bool IsSafeLogDirectory(string directory)
        {
            if (string.IsNullOrEmpty(directory) || !Path.IsPathRooted(directory)) return false;
            string full = Path.GetFullPath(directory).TrimEnd(Path.DirectorySeparatorChar);
            return (string.Equals(full, logRoot, StringComparison.OrdinalIgnoreCase) ||
                full.StartsWith(logRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) &&
                Directory.Exists(full);
        }

        private void OpenLogDirectory()
        {
            try
            {
                if (IsSafeLogDirectory(logPath.Text))
                    Process.Start(new ProcessStartInfo(logPath.Text) { UseShellExecute = true });
            }
            catch (Exception error)
            {
                if (!IsOperationalError(error)) throw;
                SetStatus("无法打开日志目录 · " + error.Message, Red);
            }
        }

        private void OnClosing(object sender, FormClosingEventArgs args)
        {
            if (closeAllowed || player == null || player.HasExited || (status != null && status.IsTerminal))
            {
                refresh.Stop();
                if (mockDevice != null)
                    mockDevice.Cancel(deviceClock.Elapsed.TotalSeconds);
                return;
            }
            args.Cancel = true;
            if (!closeAfterAbort && ConfirmAbort())
            {
                closeAfterAbort = true;
                Queue("abort");
            }
        }

        private bool ConfirmAbort()
        {
            return MessageBox.Show(this, "中止本次会话？已记录的日志会保留。", "确认中止",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
        }

        private void UpdateButtons()
        {
            bool idle = player == null;
            bool terminal = status != null && status.IsTerminal;
            participantId.Enabled = lookup.Enabled = idle;
            start.Enabled = idle && selected != null && (!mockMode || DeviceReady);
            pause.Enabled = !idle && !Pending && status != null && status.State == "running";
            resume.Enabled = !idle && !Pending && status != null && status.State == "paused";
            abort.Enabled = !idle && !Pending && !terminal;
            openLogs.Enabled = IsSafeLogDirectory(logPath.Text);
            if (mockMode)
            {
                deviceScenario.Enabled = connectDevice.Enabled = idle && !DeviceBusy;
                testPulse.Enabled = idle && DeviceReady;
            }
        }

        private void SetPreflight(string text, Color color)
        {
            preflight.Text = text;
            preflight.ForeColor = color;
        }

        private void SetStatus(string text, Color color)
        {
            statusValue.Text = text;
            statusValue.ForeColor = color;
        }

        private static string StationName(string name)
        {
            switch (name)
            {
                case "S0_Entrance": return "入口";
                case "S1_Door": return "门边";
                case "S2_Bed": return "花床";
                case "S3_Bench": return "工作台";
                case "S4_Exit": return "出口";
                default: return "—";
            }
        }

        private static string StepName(string step)
        {
            switch (step)
            {
                case "Entrance": return "欢迎";
                case "ConnectingDevice": return "设备连接预检";
                case "FadeOut":
                case "FadeIn":
                case "FinalFade": return "转场";
                case "PlantADelay": return "等待评分";
                case "RatePlantA": return "第一株评分";
                case "RatePlantB": return "第二株评分";
                case "WaitToArm": return "等待事件";
                case "Armed": return "事件待触发";
                case "WaitForOdorLead": return "等待播放";
                case "PlantBDelay": return "事件与评分间隔";
                case "WaitForStationMinimum": return "站点停留";
                case "Exit": return "离场";
                case "Complete": return "结束";
                case "Aborted": return "中止";
                default: return "—";
            }
        }

        private static bool IsOperationalError(Exception error)
        {
            return error is IOException || error is InvalidDataException || error is UnauthorizedAccessException ||
                error is InvalidOperationException || error is System.ComponentModel.Win32Exception;
        }

        private static void DeleteTemporary(string path)
        {
            if (path == null) return;
            try { File.Delete(path); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
