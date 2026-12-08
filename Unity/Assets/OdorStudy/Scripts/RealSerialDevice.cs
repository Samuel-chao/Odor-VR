using System;
using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace OdorStudy
{
    internal sealed class RealSerialDevice : IDisposable
    {
        internal const int BaudRate = 115200;
        internal const int DutyPercent = 50;
        private const double ReplyTimeoutSeconds = 1.0;
        private const double StopTimeoutSeconds = 0.4;
        private const int TimedPulseToleranceMs = 100;
        private const string PumpGpio = "GPIO13";
        private const string Chip = "ESP32-D0WDQ6";

        private readonly string port;
        private readonly int timedPulseMs;
        private readonly ConcurrentQueue<Notice> notices = new ConcurrentQueue<Notice>();
        private Thread worker;
        private double clockOrigin;
        private long ticksOrigin;
        private int pulseRequested;
        private int cancellationRequested;
        private int requestId;
        private bool disposed;

        private sealed class Notice
        {
            internal MockSerialRecord Record;
            internal string State;
            internal string Detail;
        }

        private sealed class ProtocolFailure : Exception
        {
            internal ProtocolFailure(string message) : base(message) { }
        }

        private readonly struct SnapshotTiming
        {
            internal readonly uint UptimeMs;
            internal readonly uint StateSinceMs;

            internal SnapshotTiming(uint uptimeMs, uint stateSinceMs)
            {
                UptimeMs = uptimeMs;
                StateSinceMs = stateSinceMs;
            }
        }

        internal RealSerialDevice(string port, int timedPulseMs = 0)
        {
            if (string.IsNullOrEmpty(port) || !port.StartsWith("COM", StringComparison.OrdinalIgnoreCase) ||
                !int.TryParse(port.Substring(3), NumberStyles.None, CultureInfo.InvariantCulture, out int number) || number < 1)
                throw new ArgumentException("A Windows COM port such as COM5 is required.", nameof(port));
            if (timedPulseMs < 0)
                throw new ArgumentOutOfRangeException(nameof(timedPulseMs));
            this.port = "COM" + number.ToString(CultureInfo.InvariantCulture);
            this.timedPulseMs = timedPulseMs;
        }

        internal event Action<MockSerialRecord> Trace;
        internal string State { get; private set; } = "idle";
        internal string Detail { get; private set; } = "Waiting for connection preflight.";
        internal string FirmwareVersion { get; private set; }
        internal int FirmwarePulseLimitMs { get; private set; }
        internal bool Ready => State == "ready" || State == "complete";
        internal bool Faulted => State == "error" || State == "disconnected";

        private bool IsCancelled => Volatile.Read(ref cancellationRequested) != 0;
        private bool HasTransitionTiming => FirmwareVersion == "0.4.5";
        private double Clock => clockOrigin + (Stopwatch.GetTimestamp() - ticksOrigin) / (double)Stopwatch.Frequency;

        internal void BeginPreflight(double now)
        {
            if (disposed || worker != null || IsCancelled)
                return;

            ticksOrigin = Stopwatch.GetTimestamp();
            clockOrigin = now;
            State = "connecting";
            Detail = "Opening " + port + " and checking the classic ESP32.";
            worker = new Thread(Run) { IsBackground = true, Name = "Odor ESP32 serial" };
            worker.Start();
        }

        internal bool RequestPulse()
        {
            if (disposed || IsCancelled || State != "ready" || Volatile.Read(ref pulseRequested) != 0)
                return false;
            State = "awaiting_ack";
            Detail = "Waiting for ACK PWM.";
            Volatile.Write(ref pulseRequested, 1);
            return true;
        }

        internal void Poll()
        {
            while (notices.TryDequeue(out Notice notice))
            {
                if (notice.State != null)
                {
                    State = notice.State;
                    Detail = notice.Detail;
                }
                if (notice.Record != null)
                    Trace?.Invoke(notice.Record);
            }
        }

        internal void Cancel()
        {
            if (IsCancelled || worker == null || State == "complete" || Faulted)
                return;
            Volatile.Write(ref cancellationRequested, 1);
            State = "stopping";
            Detail = "Cancelling the serial check.";
        }

        public void Dispose()
        {
            if (disposed)
                return;
            disposed = true;
            Volatile.Write(ref cancellationRequested, 1);
            if (worker != null && worker.IsAlive)
                worker.Join(800);
        }

        private void Run()
        {
            WindowsSerial wire = null;
            bool needsStop = false;
            bool cancelled = false;
            try
            {
                ThrowIfCancelled();
                wire = new WindowsSerial(port);
                Check(wire, "PING", "ping", "PONG", "pong", line => line == "PONG");
                string firmware = null;
                int pulseLimitMs = 0;
                Check(wire, "INFO", "info_request", "INFO", "info",
                    line => TryReadFirmwareLimit(line, out firmware, out pulseLimitMs));
                Check(wire, "HELP", "help_request", "PWM_USAGE", "help",
                    line => FieldIs(line, "MAX_ON_MS=", pulseLimitMs.ToString(CultureInfo.InvariantCulture)));
                // Publish the negotiated settings before the worker queues the ready notice.
                FirmwareVersion = firmware;
                FirmwarePulseLimitMs = pulseLimitMs;
                if (timedPulseMs > 0 && (!HasTransitionTiming || timedPulseMs >= pulseLimitMs))
                    throw new ProtocolFailure("Timed pulses require timestamped firmware and a duration below the ESP32 cutoff.");

                SnapshotTiming idleTiming = default;
                Check(wire, "STATUS", "status_request", "STATUS", "status",
                    line => IsSnapshot(line, 0, out idleTiming),
                    "ready", $"Classic ESP32 {firmware} ready, {PumpGpio} LOW, {pulseLimitMs} ms pulse limit.");

                do
                {
                    WaitForPulseRequest(wire);
                    ThrowIfCancelled();
                    // A partial write or an unobserved ACK can still leave the device running.
                    needsStop = true;
                    SnapshotTiming ackTiming = default;
                    double ackReceivedAt = Check(wire, "PWM " + DutyPercent.ToString(CultureInfo.InvariantCulture), "pwm",
                        "ACK PWM", "ack", line => IsSnapshot(line, DutyPercent, out ackTiming) &&
                            (!HasTransitionTiming || (IsAtOrAfter(ackTiming.StateSinceMs, idleTiming.UptimeMs) &&
                                unchecked(ackTiming.UptimeMs - ackTiming.StateSinceMs) < (uint)pulseLimitMs)),
                        "active", "ESP32 acknowledged the 50% pulse.");

                    SnapshotTiming offTiming = timedPulseMs > 0
                        ? StopTimedPulse(wire, ackTiming, ackReceivedAt)
                        : AwaitAutomaticStop(wire, ackTiming, pulseLimitMs);
                    Check(wire, "STATUS", "final_status_request", "STATUS", "final_status",
                        line => IsSnapshot(line, 0, out idleTiming) && FieldIs(line, "PWM_TICKS=", "0") &&
                            (!HasTransitionTiming || (idleTiming.StateSinceMs == offTiming.StateSinceMs &&
                                IsAtOrAfter(idleTiming.UptimeMs, offTiming.UptimeMs))),
                        timedPulseMs == 0 ? "complete" : null,
                        $"Automatic stop and {PumpGpio} LOW confirmed.");
                    needsStop = false;

                    if (timedPulseMs > 0)
                    {
                        Volatile.Write(ref pulseRequested, 0);
                        Publish(null, "ready", $"Timed stop and {PumpGpio} LOW confirmed.");
                    }
                } while (timedPulseMs > 0);
            }
            catch (OperationCanceledException)
            {
                cancelled = true;
            }
            catch (ProtocolFailure error)
            {
                Publish(null, "error", error.Message);
            }
            catch (TimeoutException error)
            {
                Record(Clock, DateTime.UtcNow, "link", "timeout", error.Message, null, "error", error.Message);
            }
            catch (Exception error)
            {
                string kind = wire == null ? "error" : "disconnect";
                string state = wire == null ? "error" : "disconnected";
                Record(Clock, DateTime.UtcNow, "link", kind, error.Message, null, state, error.Message);
            }
            finally
            {
                bool stopped = !needsStop || TryStop(wire);
                wire?.Dispose();
                if (cancelled)
                    Record(Clock, DateTime.UtcNow, "link", "cancel", "SERIAL_CHECK_CANCELLED", null,
                        "cancelled", stopped ? "Serial check cancelled." : "Cancelled; STOP could not be confirmed.");
            }
        }

        private void WaitForPulseRequest(WindowsSerial wire)
        {
            while (Volatile.Read(ref pulseRequested) == 0)
            {
                ThrowIfCancelled();
                string line = wire.ReadLine();
                if (IsDeviceError(line))
                    Reject(line, requestId, "Device reported an error while idle.", null);
                if (HasPrefix(line, "HEARTBEAT") && !IsSnapshot(line, 0))
                    Reject(line, requestId, "The ESP32 is no longer idle.", null);
            }
        }

        private SnapshotTiming AwaitAutomaticStop(WindowsSerial wire, SnapshotTiming ackTiming, int pulseLimitMs)
        {
            SnapshotTiming offTiming = default;
            Await(wire, "EVENT AUTO_OFF", "auto_off", line => IsSnapshot(line, 0, out offTiming) &&
                    (!HasTransitionTiming || (IsAtOrAfter(offTiming.UptimeMs, offTiming.StateSinceMs) &&
                        IsAtOrAfter(offTiming.StateSinceMs, unchecked(ackTiming.StateSinceMs + (uint)pulseLimitMs)))),
                null,
                pulseLimitMs / 1000.0 + ReplyTimeoutSeconds,
                "confirming_off", "Automatic stop reported; verifying idle STATUS.");
            return offTiming;
        }

        private SnapshotTiming StopTimedPulse(WindowsSerial wire, SnapshotTiming ackTiming, double ackReceivedAt)
        {
            // The firmware still provides an independent four-second cutoff if this connection fails.
            uint elapsedAtAckMs = unchecked(ackTiming.UptimeMs - ackTiming.StateSinceMs);
            double deadline = ackReceivedAt + (timedPulseMs - (double)elapsedAtAckMs) / 1000.0;
            while (Clock < deadline)
            {
                ThrowIfCancelled();
                string line = wire.ReadLine();
                if (IsDeviceError(line) || HasPrefix(line, "EVENT AUTO_OFF"))
                    Reject(line, requestId, "Device reported an unexpected event during the timed pulse.", null);
                if (HasPrefix(line, "HEARTBEAT") && !IsSnapshot(line, DutyPercent))
                    Reject(line, requestId, "The timed pulse ended or changed before the stop request.", null);
            }

            ThrowIfCancelled();
            SnapshotTiming offTiming = default;
            Check(wire, "PUMP_OFF", "timed_stop", "ACK PUMP_OFF", "timed_stop_ack",
                line => IsSnapshot(line, 0, out offTiming) &&
                    IsAtOrAfter(offTiming.UptimeMs, offTiming.StateSinceMs) &&
                    IsAtOrAfter(offTiming.StateSinceMs, ackTiming.StateSinceMs),
                "confirming_off", "Timed stop acknowledged; verifying idle STATUS.");
            uint deliveredMs = unchecked(offTiming.StateSinceMs - ackTiming.StateSinceMs);
            string timing = FormattableString.Invariant($"target_ms={timedPulseMs};device_duration_ms={deliveredMs}");
            Record(Clock, DateTime.UtcNow, "link", "pulse_timing", timing);
            if (Math.Abs(deliveredMs - (double)timedPulseMs) > TimedPulseToleranceMs)
                throw new ProtocolFailure("The timed pulse was outside the allowed duration. " + timing);

            return offTiming;
        }

        private double Check(WindowsSerial wire, string command, string requestKind, string response, string responseKind,
            Predicate<string> valid, string state = null, string detail = null)
        {
            double sentAt = Send(wire, command, requestKind);
            return Await(wire, response, responseKind, valid, sentAt, ReplyTimeoutSeconds, state, detail);
        }

        private double Send(WindowsSerial wire, string command, string kind)
        {
            requestId++;
            double sentAt = Clock;
            DateTime sentUtc = DateTime.UtcNow;
            wire.Write(command);
            Record(sentAt, sentUtc, "tx", kind, command);
            return sentAt;
        }

        private double Await(WindowsSerial wire, string expected, string kind, Predicate<string> valid, double? sentAt,
            double timeout, string state = null, string detail = null, bool allowAfterCancel = false)
        {
            double deadline = (sentAt ?? Clock) + timeout;
            while (Clock < deadline)
            {
                if (!allowAfterCancel)
                    ThrowIfCancelled();
                string line = wire.ReadLine();
                if (line == null)
                    continue;
                double receivedAt = Clock;
                DateTime receivedUtc = DateTime.UtcNow;
                double? rtt = sentAt.HasValue ? (receivedAt - sentAt.Value) * 1000 : (double?)null;
                if (IsDeviceError(line))
                    Reject(line, requestId, "Device reported an error while waiting for " + expected + ".", rtt);
                if (timedPulseMs > 0 && !allowAfterCancel && HasPrefix(line, "EVENT AUTO_OFF"))
                    Reject(line, requestId, "The firmware cutoff ended the timed pulse.", rtt);
                if (!HasPrefix(line, expected))
                    continue;
                if (!valid(line))
                    Reject(line, requestId, "Invalid device response for " + expected + ".", rtt);
                Record(receivedAt, receivedUtc, "rx", kind, line, rtt, state, detail);
                return receivedAt;
            }
            throw new TimeoutException("Timed out waiting for " + expected + ".");
        }

        private bool TryStop(WindowsSerial wire)
        {
            try
            {
                double sentAt = Send(wire, "PUMP_OFF", "stop");
                Await(wire, "ACK PUMP_OFF", "stop_ack", line => IsSnapshot(line, 0), sentAt,
                    StopTimeoutSeconds, allowAfterCancel: true);
                return true;
            }
            catch (Exception error)
            {
                Record(Clock, DateTime.UtcNow, "link", "stop_unconfirmed", error.Message);
                return false;
            }
        }

        private void Reject(string line, int id, string reason, double? rtt)
        {
            Publish(new MockSerialRecord(Clock, "rx", "error", id, line, rtt, DateTime.UtcNow));
            throw new ProtocolFailure(reason + " " + line);
        }

        private void ThrowIfCancelled()
        {
            if (IsCancelled)
                throw new OperationCanceledException();
        }

        private void Record(double at, DateTime utc, string direction, string kind, string line, double? rtt = null,
            string state = null, string detail = null)
        {
            SnapshotTiming? timing = direction == "rx" && HasTransitionTiming &&
                TryReadSnapshotTiming(line, out SnapshotTiming snapshot) ? snapshot : (SnapshotTiming?)null;
            Publish(new MockSerialRecord(at, direction, kind, requestId, line, rtt, utc,
                timing?.UptimeMs, timing?.StateSinceMs), state, detail);
        }

        private void Publish(MockSerialRecord record, string state = null, string detail = null)
        {
            notices.Enqueue(new Notice { Record = record, State = state, Detail = detail });
        }

        private static bool IsDeviceError(string line) => HasPrefix(line, "ERR") || HasPrefix(line, "FATAL") ||
            HasPrefix(line, "EVENT PWM_FAULT") || HasPrefix(line, "ODOR_ESP32_READY");

        private static bool HasPrefix(string line, string prefix) => line != null &&
            (line == prefix || line.StartsWith(prefix + " ", StringComparison.Ordinal));

        private bool IsSnapshot(string line, int duty) => IsSnapshot(line, duty, out _);

        private bool IsSnapshot(string line, int duty, out SnapshotTiming timing)
        {
            timing = default;
            bool idle = duty == 0;
            string value = duty.ToString(CultureInfo.InvariantCulture);
            return FieldIs(line, "PUMP=", idle ? "OFF" : "ON") && FieldIs(line, PumpGpio + "=", idle ? "LOW" : "PWM") &&
                FieldIs(line, "MODE=", idle ? "IDLE" : "MANUAL") && FieldIs(line, "DUTY_PERCENT=", value) &&
                FieldIs(line, "TARGET_DUTY=", value) && FieldIs(line, "PWM_READY=", "1") && FieldIs(line, "PWM_HZ=", "1000") &&
                (!HasTransitionTiming || TryReadSnapshotTiming(line, out timing));
        }

        private static bool TryReadSnapshotTiming(string line, out SnapshotTiming timing)
        {
            timing = default;
            if (!uint.TryParse(FieldValue(line, "UPTIME_MS="), NumberStyles.None, CultureInfo.InvariantCulture, out uint uptimeMs) ||
                !uint.TryParse(FieldValue(line, "STATE_SINCE_MS="), NumberStyles.None, CultureInfo.InvariantCulture, out uint stateSinceMs))
                return false;
            timing = new SnapshotTiming(uptimeMs, stateSinceMs);
            return true;
        }

        // Compare nearby device timestamps across the uint32 millis() wrap.
        private static bool IsAtOrAfter(uint timestamp, uint reference) => unchecked(timestamp - reference) < 0x80000000u;

        private static bool TryReadFirmwareLimit(string line, out string version, out int pulseLimitMs)
        {
            version = FieldValue(line, "fw=");
            switch (version)
            {
                case "0.4.2":
                case "0.4.3": pulseLimitMs = 2000; break;
                case "0.4.4":
                case "0.4.5": pulseLimitMs = 4000; break;
                default: pulseLimitMs = 0; break;
            }
            return pulseLimitMs > 0 && FieldIs(line, "chip=", Chip);
        }

        private static bool FieldIs(string line, string prefix, string value) => FieldValue(line, prefix) == value;

        private static string FieldValue(string line, string prefix)
        {
            string value = null;
            foreach (string field in line.Split(' '))
            {
                if (!field.StartsWith(prefix, StringComparison.Ordinal))
                    continue;
                if (value != null)
                    return null;
                value = field.Substring(prefix.Length);
            }
            return value;
        }

        // Synchronous Windows I/O is confined to the worker. Driver timeouts keep all reads and writes bounded.
        private sealed class WindowsSerial : IDisposable
        {
            private const uint ReadWrite = 0xC0000000;
            private const uint OpenExisting = 3;
            private readonly SafeFileHandle handle;
            private readonly byte[] buffer = new byte[256];
            private readonly StringBuilder line = new StringBuilder(256);
            private int available;
            private int cursor;

            internal WindowsSerial(string port)
            {
                handle = CreateFile(@"\\.\" + port, ReadWrite, 0, IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
                try
                {
                    if (handle.IsInvalid)
                        throw Failure("Opening " + port);
                    var state = new DeviceControlBlock
                    {
                        Length = (uint)Marshal.SizeOf(typeof(DeviceControlBlock)),
                        BaudRate = RealSerialDevice.BaudRate,
                        Flags = 1, // Binary mode, with DTR, RTS, and hardware/software flow control disabled.
                        ByteSize = 8,
                        XonChar = 0x11,
                        XoffChar = 0x13
                    };
                    if (!SetCommState(handle, ref state))
                        throw Failure("Configuring " + port);
                    var timeouts = new CommTimeouts
                    {
                        ReadIntervalTimeout = uint.MaxValue,
                        ReadTotalTimeoutMultiplier = uint.MaxValue,
                        ReadTotalTimeoutConstant = 40,
                        WriteTotalTimeoutConstant = 200
                    };
                    if (!SetCommTimeouts(handle, ref timeouts))
                        throw Failure("Setting COM timeouts");
                    if (!PurgeComm(handle, 0x0008))
                        throw Failure("Clearing stale serial input");
                }
                catch
                {
                    handle.Dispose();
                    throw;
                }
            }

            internal void Write(string command)
            {
                byte[] bytes = Encoding.ASCII.GetBytes(command + "\n");
                if (!WriteFile(handle, bytes, bytes.Length, out int written, IntPtr.Zero))
                    throw Failure("Writing to the ESP32");
                if (written != bytes.Length)
                    throw new IOException("Incomplete serial write to the ESP32.");
            }

            internal string ReadLine()
            {
                if (cursor == available)
                {
                    if (!ReadFile(handle, buffer, buffer.Length, out available, IntPtr.Zero))
                        throw Failure("Reading from the ESP32");
                    cursor = 0;
                }

                while (cursor < available)
                {
                    char value = (char)buffer[cursor++];
                    if (value == '\n')
                    {
                        string result = line.ToString().TrimEnd('\r');
                        line.Clear();
                        return result;
                    }
                    if (line.Length == 512)
                        throw new IOException("Unexpectedly long serial response from the ESP32.");
                    line.Append(value);
                }
                return null;
            }

            public void Dispose() => handle.Dispose();

            private static Win32Exception Failure(string action)
            {
                int error = Marshal.GetLastWin32Error();
                return new Win32Exception(error, action + ": " + new Win32Exception(error).Message);
            }

            [StructLayout(LayoutKind.Sequential)]
            private struct DeviceControlBlock
            {
                internal uint Length, BaudRate, Flags;
                internal ushort Reserved, XonLimit, XoffLimit;
                internal byte ByteSize, Parity, StopBits;
                internal byte XonChar, XoffChar, ErrorChar, EofChar, EventChar;
                internal ushort Reserved1;
            }

            [StructLayout(LayoutKind.Sequential)]
            private struct CommTimeouts
            {
                internal uint ReadIntervalTimeout, ReadTotalTimeoutMultiplier, ReadTotalTimeoutConstant;
                internal uint WriteTotalTimeoutMultiplier, WriteTotalTimeoutConstant;
            }

            [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, SetLastError = true)]
            private static extern SafeFileHandle CreateFile(string path, uint access, uint sharing,
                IntPtr security, uint disposition, uint attributes, IntPtr template);

            [DllImport("kernel32.dll", SetLastError = true)]
            private static extern bool SetCommState(SafeFileHandle handle, ref DeviceControlBlock state);

            [DllImport("kernel32.dll", SetLastError = true)]
            private static extern bool SetCommTimeouts(SafeFileHandle handle, ref CommTimeouts timeouts);

            [DllImport("kernel32.dll", SetLastError = true)]
            private static extern bool PurgeComm(SafeFileHandle handle, uint flags);

            [DllImport("kernel32.dll", SetLastError = true)]
            private static extern bool WriteFile(SafeFileHandle handle, byte[] bytes, int length,
                out int written, IntPtr overlapped);

            [DllImport("kernel32.dll", SetLastError = true)]
            private static extern bool ReadFile(SafeFileHandle handle, [Out] byte[] bytes, int length,
                out int received, IntPtr overlapped);
        }
    }
}
