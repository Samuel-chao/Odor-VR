using System;
using System.Globalization;

namespace OdorStudy
{
    internal sealed class MockSerialRecord
    {
        internal MockSerialRecord(double at, string direction, string kind, int requestId, string line,
            double? roundTripMs, DateTime? utc = null, uint? deviceUptimeMs = null, uint? deviceStateSinceMs = null)
        {
            At = at;
            Direction = direction;
            Kind = kind;
            RequestId = requestId;
            Line = line;
            RoundTripMs = roundTripMs;
            Utc = utc;
            DeviceUptimeMs = deviceUptimeMs;
            DeviceStateSinceMs = deviceStateSinceMs;
        }

        internal double At { get; private set; }
        internal string Direction { get; private set; }
        internal string Kind { get; private set; }
        internal int RequestId { get; private set; }
        internal string Line { get; private set; }
        internal double? RoundTripMs { get; private set; }
        internal DateTime? Utc { get; }
        internal uint? DeviceUptimeMs { get; }
        internal uint? DeviceStateSinceMs { get; }
    }

    // An in-memory transport for the classic ESP32 line protocol. Callers supply a monotonic clock.
    internal sealed class MockSerialDevice
    {
        internal const int FirmwarePulseLimitMs = 2000;
        private const string PumpGpioField = "GPIO25=";
        private const int PwmFrequencyHz = 1000;
        private const int PwmPeriodTicks = 1024;
        private const double ReplyDelay = 0.025;
        private const double ReplyTimeout = 0.60;
        private const double DisconnectDelay = 0.15;

        private enum Phase { Idle, Ping, Status, Ready, PulseAck, Active, Error, Disconnected }
        private enum Reply { Unrelated, Pong, Status, Ack, AutoOff, Error }

        private readonly string scenario;
        private Phase phase;
        private string scheduledLine;
        private double scheduledAt;
        private double sentAt;
        private double deadline;
        private double connectedAt;
        private double disconnectAt = double.PositiveInfinity;
        private int requestId;
        private int requestedDurationMs;
        private int requestedDuty;

        internal MockSerialDevice(string scenario)
        {
            switch (scenario)
            {
                case "normal":
                case "preflight_timeout":
                case "pulse_error":
                case "disconnect":
                case "ack_timeout":
                    this.scenario = scenario;
                    break;
                default:
                    throw new ArgumentException("Unknown mock serial scenario.", "scenario");
            }
            Detail = "Waiting for simulated connection preflight.";
        }

        internal event Action<MockSerialRecord> Trace;

        internal string State
        {
            get
            {
                switch (phase)
                {
                    case Phase.Ping:
                    case Phase.Status: return "connecting";
                    case Phase.Ready: return "ready";
                    case Phase.PulseAck: return "awaiting_ack";
                    case Phase.Active: return "active";
                    case Phase.Error: return "error";
                    case Phase.Disconnected: return "disconnected";
                    default: return "idle";
                }
            }
        }

        internal string Detail { get; private set; }
        internal double? LastAckMilliseconds { get; private set; }
        internal bool Ready { get { return phase == Phase.Ready; } }
        internal bool Faulted { get { return phase == Phase.Error || phase == Phase.Disconnected; } }

        internal void BeginPreflight(double now)
        {
            if (phase == Phase.Ping || phase == Phase.Status || phase == Phase.PulseAck || phase == Phase.Active)
                return;

            LastAckMilliseconds = null;
            connectedAt = now;
            Detail = "Waiting for PONG.";
            Send(now, Phase.Ping, "ping", "PING", scenario == "preflight_timeout" ? null : "PONG");
        }

        internal bool RequestPulse(double now, int requestedMs, int duty)
        {
            if (!Ready)
                return false;
            if (requestedMs <= 0 || duty < 1 || duty > 100)
            {
                phase = Phase.Error;
                Detail = "Invalid simulated pulse request.";
                Emit(now, "link", "error", "INVALID_PULSE_PARAMETERS", null);
                return false;
            }

            requestedDurationMs = requestedMs;
            requestedDuty = duty;
            LastAckMilliseconds = null;
            Detail = "Waiting for ACK PWM.";
            string reply = null;
            if (scenario == "pulse_error")
                reply = "ERR BUSY";
            else if (scenario != "ack_timeout")
                reply = Snapshot("ACK PWM", now + ReplyDelay, duty);

            Send(now, Phase.PulseAck, "pwm", "PWM " + duty.ToString(CultureInfo.InvariantCulture), reply);
            return true;
        }

        internal void Poll(double now)
        {
            while (scheduledLine != null && now >= scheduledAt)
            {
                string line = scheduledLine;
                double producedAt = scheduledAt;
                scheduledLine = null;
                Receive(now, producedAt, line);
            }

            if (phase == Phase.Active && now >= disconnectAt)
            {
                phase = Phase.Disconnected;
                Detail = "Simulated link disconnected. No output status was received.";
                Emit(now, "link", "disconnect", "SIMULATED_LINK_LOST", null);
            }
            else if ((phase == Phase.Ping || phase == Phase.Status || phase == Phase.PulseAck || phase == Phase.Active) &&
                now >= deadline)
            {
                string missing = phase == Phase.Ping ? "PONG" : phase == Phase.Status ? "STATUS" :
                    phase == Phase.PulseAck ? "ACK PWM" : "EVENT AUTO_OFF";
                phase = Phase.Error;
                Detail = "Timed out waiting for " + missing + ".";
                Emit(now, "link", "timeout", "TIMEOUT " + missing, null);
            }
        }

        internal void Cancel(double now)
        {
            if (phase == Phase.Idle || Faulted)
                return;

            bool inProgress = phase != Phase.Ready;
            phase = Phase.Idle;
            scheduledLine = null;
            disconnectAt = double.PositiveInfinity;
            Detail = "Simulated connection closed.";
            if (inProgress)
                Emit(now, "link", "cancel", "MOCK_OPERATION_ABANDONED", null);
        }

        private void Send(double now, Phase waitingFor, string kind, string command, string reply)
        {
            phase = waitingFor;
            requestId++;
            sentAt = now;
            deadline = now + ReplyTimeout;
            Schedule(now + ReplyDelay, reply);
            Emit(now, "tx", kind, command, null);
        }

        private void Receive(double now, double producedAt, string line)
        {
            line = line.TrimEnd('\r', '\n');
            Reply reply = Classify(line);
            double roundTripMs = Math.Max(0, (now - sentAt) * 1000);
            if (reply == Reply.Error)
            {
                Fail(now, line, phase == Phase.Active || phase == Phase.Ready ? (double?)null : roundTripMs);
                return;
            }

            if (phase == Phase.Ping && reply == Reply.Pong)
            {
                Emit(now, "rx", "pong", line, roundTripMs);
                Detail = "Waiting for idle STATUS.";
                Send(now, Phase.Status, "status_request", "STATUS", Snapshot("STATUS", now + ReplyDelay, 0));
            }
            else if (phase == Phase.Status && reply == Reply.Status)
            {
                if (!IsSnapshot(line, 0))
                {
                    Fail(now, line, roundTripMs);
                    return;
                }

                phase = Phase.Ready;
                Detail = "PONG and idle STATUS verified.";
                Emit(now, "rx", "status", line, roundTripMs);
            }
            else if (phase == Phase.PulseAck && reply == Reply.Ack)
            {
                if (!IsSnapshot(line, requestedDuty))
                {
                    Fail(now, line, roundTripMs);
                    return;
                }

                phase = Phase.Active;
                LastAckMilliseconds = roundTripMs;
                Detail = "Mock output on for " + FirmwarePulseLimitMs + " ms; requested " + requestedDurationMs + " ms.";
                double stopAt = producedAt + FirmwarePulseLimitMs / 1000.0;
                deadline = stopAt + ReplyTimeout;
                if (scenario == "disconnect")
                    disconnectAt = producedAt + DisconnectDelay;
                else
                    Schedule(stopAt, Snapshot("EVENT AUTO_OFF", stopAt, 0));

                Emit(now, "rx", "ack", line, roundTripMs);
            }
            else if (phase == Phase.Active && reply == Reply.AutoOff)
            {
                if (!IsSnapshot(line, 0))
                {
                    Fail(now, line, null);
                    return;
                }

                phase = Phase.Ready;
                Detail = "Simulated automatic stop confirmed.";
                Emit(now, "rx", "auto_off", line, null);
            }
        }

        private void Fail(double now, string line, double? roundTripMs)
        {
            phase = Phase.Error;
            scheduledLine = null;
            disconnectAt = double.PositiveInfinity;
            Detail = "Simulated device error: " + line;
            Emit(now, "rx", "error", line, roundTripMs);
        }

        private void Schedule(double at, string line)
        {
            scheduledAt = at;
            scheduledLine = line;
        }

        private void Emit(double now, string direction, string kind, string line, double? roundTripMs)
        {
            Action<MockSerialRecord> listener = Trace;
            if (listener != null)
                listener(new MockSerialRecord(now, direction, kind, requestId, line, roundTripMs));
        }

        private string Snapshot(string prefix, double at, int duty)
        {
            bool off = duty == 0;
            uint uptime = (uint)Math.Min(uint.MaxValue, Math.Max(0, Math.Floor((at - connectedAt) * 1000)));
            int ticks = (duty * PwmPeriodTicks + 50) / 100;
            return string.Format(CultureInfo.InvariantCulture,
                "{0} PUMP={1} {2}{3} MODE={4} UPTIME_MS={5} DUTY_PERCENT={6} TARGET_DUTY={6} " +
                "PWM_HZ={7} PWM_TICKS={8} PWM_READY=1",
                prefix, off ? "OFF" : "ON", PumpGpioField, OutputLevel(duty), off ? "IDLE" : "MANUAL",
                uptime, duty, PwmFrequencyHz, ticks);
        }

        private static Reply Classify(string line)
        {
            if (string.Equals(line, "PONG", StringComparison.Ordinal))
                return Reply.Pong;
            if (HasPrefix(line, "STATUS"))
                return Reply.Status;
            if (HasPrefix(line, "ACK PWM"))
                return Reply.Ack;
            if (HasPrefix(line, "EVENT AUTO_OFF"))
                return Reply.AutoOff;
            if (HasPrefix(line, "ERR") || HasPrefix(line, "FATAL") || HasPrefix(line, "EVENT PWM_FAULT"))
                return Reply.Error;
            return Reply.Unrelated;
        }

        private static bool HasPrefix(string line, string prefix)
        {
            return string.Equals(line, prefix, StringComparison.Ordinal) ||
                line.StartsWith(prefix + " ", StringComparison.Ordinal);
        }

        private static bool IsSnapshot(string line, int duty)
        {
            string[] fields = line.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            bool off = duty == 0;
            return FieldMatches(fields, "PUMP=", off ? "OFF" : "ON") &&
                FieldMatches(fields, PumpGpioField, OutputLevel(duty)) &&
                FieldMatches(fields, "MODE=", off ? "IDLE" : "MANUAL") &&
                FieldMatches(fields, "PWM_READY=", "1") &&
                FieldMatches(fields, "DUTY_PERCENT=", duty.ToString(CultureInfo.InvariantCulture));
        }

        private static string OutputLevel(int duty)
        {
            return duty == 0 ? "LOW" : duty == 100 ? "HIGH" : "PWM";
        }

        private static bool FieldMatches(string[] fields, string key, string value)
        {
            bool matched = false;
            foreach (string field in fields)
            {
                if (!field.StartsWith(key, StringComparison.Ordinal))
                    continue;
                if (matched || !string.Equals(field.Substring(key.Length), value, StringComparison.Ordinal))
                    return false;
                matched = true;
            }
            return matched;
        }
    }
}
