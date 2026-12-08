"""Verify the shared serial control protocol; reports do not measure GPIO voltage."""
import argparse
from collections import deque
from datetime import datetime
from pathlib import Path
import re
import sys
import time

import serial


DEFAULT_FIRMWARE = '0.4.5'
MAX_ON_MS_BY_FIRMWARE = {
    '0.4.1': 2000, '0.4.2': 2000, '0.4.3': 2000,
    '0.4.4': 4000, '0.4.5': 4000,
}
TEST_OFF_MS = 3000


def require(condition, message):
    if not condition:
        raise RuntimeError(message)


def timestamp(line, field):
    match = re.search(rf'\b{field}=(\d+)\b', line)
    require(match is not None, f'Missing {field} device timestamp: {line}')
    return int(match.group(1))


class Verification:
    def __init__(self, connection, log, firmware=DEFAULT_FIRMWARE, gpio=13, chip=None):
        self.connection = connection
        self.log = log
        self.started = time.monotonic()
        self.buffer = b''
        self.pending = deque()
        self.firmware = firmware
        self.gpio = gpio
        self.chip = chip
        self.max_on_ms = MAX_ON_MS_BY_FIRMWARE.get(firmware, 1000)
        self.state_time_field = 'STATE_SINCE_MS' if firmware == '0.4.5' else 'UPTIME_MS'

    def record(self, text):
        elapsed = time.monotonic() - self.started
        text = f'{datetime.now().astimezone().isoformat(timespec="milliseconds")} +{elapsed:07.3f}s {text}'
        print(text, flush=True)
        self.log.write(text + '\n')
        self.log.flush()

    def send(self, data):
        self.record(f'TX {data!r}')
        self.connection.write(data)
        self.connection.flush()

    def receive(self, seconds):
        deadline = time.monotonic() + seconds
        while time.monotonic() < deadline:
            if self.pending:
                line = self.pending.popleft().decode('utf-8', errors='replace').strip()
                if line:
                    self.record('RX ' + line)
                    return line
            else:
                self.buffer += self.connection.read(self.connection.in_waiting or 1)
                parts = self.buffer.split(b'\n')
                self.buffer = parts.pop()
                self.pending.extend(parts)
        return None

    def until(self, prefix, seconds=2):
        deadline = time.monotonic() + seconds
        while time.monotonic() < deadline:
            line = self.receive(max(0.001, deadline - time.monotonic()))
            if line and line.startswith(prefix):
                return line
            if line and line.startswith('ODOR_ESP32_READY'):
                raise RuntimeError('Unexpected firmware reset while testing')
        raise RuntimeError(f'Timed out waiting for {prefix!r}')

    def command(self, command, prefix=None):
        self.send(command.encode('ascii') + b'\n')
        return self.until(prefix or f'ACK {command} ')

    def status(self, high=False, mode='IDLE'):
        line = self.command('STATUS', 'STATUS ')
        state = 'HIGH' if high else 'LOW'
        require(f'GPIO{self.gpio}={state} ' in line and f'MODE={mode} ' in line,
                f'Unexpected status: {line}')
        timestamp(line, 'UPTIME_MS')
        if self.state_time_field != 'UPTIME_MS':
            timestamp(line, self.state_time_field)
        return line

    def state_interval(self, started, stopped):
        return (timestamp(stopped, self.state_time_field) -
                timestamp(started, self.state_time_field)) & 0xffffffff

    def low_for(self, seconds):
        deadline = time.monotonic() + seconds
        while time.monotonic() < deadline:
            line = self.receive(max(0.001, deadline - time.monotonic()))
            if line:
                require(f'GPIO{self.gpio}=HIGH' not in line and not line.startswith('ACK PUMP_ON '),
                        f'Unexpected HIGH report: {line}')
                require(not line.startswith('ODOR_ESP32_READY'), 'Unexpected firmware reset')

    def off(self):
        line = self.command('PUMP_OFF')
        require(f'GPIO{self.gpio}=LOW MODE=IDLE' in line, f'OFF did not report idle LOW: {line}')
        self.status()

    def serial_stage(self, reset=True):
        if reset:
            # Legacy USB-UART boards: pulse EN via RTS. Native USB uses --no-reset.
            self.connection.rts = True
            time.sleep(0.15)
            self.connection.reset_input_buffer()
            self.connection.rts = False
            line = self.until('ODOR_ESP32_READY ', 10)
            require(f'VERSION={self.firmware} PROTOCOL=1' in line, f'Wrong firmware: {line}')
        else:
            # Attach without intentionally resetting EN or interrupting the AP.
            self.connection.reset_input_buffer()
            self.send(b'\nPUMP_OFF\n')
            stopped = self.until('ACK PUMP_OFF ')
            require(f'GPIO{self.gpio}=LOW MODE=IDLE' in stopped, f'Attach OFF failed: {stopped}')
        for _ in range(2):
            heartbeat = self.until('HEARTBEAT ', 4)
            require(f'GPIO{self.gpio}=LOW MODE=IDLE' in heartbeat,
                    f'Unexpected startup state: {heartbeat}')
        self.status()
        require(self.command('PING', 'PONG') == 'PONG', 'PING compatibility failed')
        info_line = self.command('INFO', 'INFO ')
        info = dict(re.findall(r'(\w+)=(\S+)', info_line))
        require(info.get('fw') == self.firmware and info.get('chip') and
                info.get('cores', '').isdigit() and int(info['cores']) > 0 and
                info.get('flash_bytes', '').isdigit() and int(info['flash_bytes']) > 0,
                f'Unexpected INFO: {info_line}')
        if self.chip is not None:
            require(info['chip'] == self.chip, f'Unexpected chip: {info_line}')
        help_line = self.command('HELP', 'HELP ')
        require(all(name in help_line.split() for name in
                    ('PUMP_ON', 'PUMP_OFF', 'STATUS', 'TEST', 'PING', 'INFO', 'HELP')),
                f'Incomplete HELP: {help_line}')
        if self.firmware in ('0.3.0', '0.4.0') or self.firmware in MAX_ON_MS_BY_FIRMWARE:
            network = self.command('NETWORK', 'NETWORK ')
            require('MODE=AP SSID=Odor-ESP32 IP=192.168.4.1' in network and
                    'WEB=READY' in network, f'Web/AP startup failed: {network}')
        start_mode = 'reset' if reset else 'attach without reset'
        self.record(f'PASS serial: {start_mode}, version, two heartbeats, STATUS, PING, INFO, HELP')

    def gpio_stage(self):
        self.record('NOTICE external 5V adapter must remain disconnected; pump disconnected')
        self.send(b'\n\r\nSTATUS\r\n')
        require(f'GPIO{self.gpio}=LOW MODE=IDLE' in self.until('STATUS '), 'CRLF status failed')
        self.command('WRONG', 'ERR UNKNOWN_COMMAND ')
        self.status()
        self.send(b'PING\r')
        require(self.until('PONG') == 'PONG', 'CR terminator failed')
        self.send(b'A' * 63 + b'\n')
        self.until('ERR UNKNOWN_COMMAND ')
        self.status()
        self.record('PASS LF/CR/CRLF, empty lines, unknown command and 63-character frame')

        self.command('PUMP_ON')
        self.status(high=True, mode='MANUAL')
        self.off()
        self.record('PASS manual ON, status HIGH, OFF, status LOW')

        started = self.command('PUMP_ON')
        time.sleep(0.45)
        self.command('PUMP_ON', 'ERR BUSY')
        stopped = self.until('EVENT AUTO_OFF ', self.max_on_ms / 1000 + 1)
        duration = self.state_interval(started, stopped)
        require(self.max_on_ms - 50 <= duration <= self.max_on_ms + 300,
                f'Auto-off duration out of range: {duration} ms')
        self.status()
        self.record(f'PASS automatic OFF, repeated ON did not extend interval: {duration} ms')

        self.send(b'PUMP_')
        self.low_for(0.25)
        self.send(b'ON\n')
        self.until('ACK PUMP_ON ')
        self.status(high=True, mode='MANUAL')
        self.off()
        self.record('PASS fragmented command executes only after line delimiter')

        self.send(b'PUMP_')
        self.until('ERR INCOMPLETE_LINE ', 2)
        self.send(b'PUMP_ON\n')
        self.low_for(0.2)
        self.status()
        self.send(b'PUMP_\x00PUMP_ON\n')
        self.until('ERR INVALID_CHARACTER ')
        self.low_for(0.2)
        self.status()
        self.send(b'A' * 64 + b'PUMP_ON\n')
        self.until('ERR LINE_TOO_LONG ')
        self.low_for(0.2)
        self.status()
        self.record('PASS incomplete, invalid and oversized frames discard tails and recover LOW')

        self.command('PUMP_ON')
        self.command('WRONG', 'ERR UNKNOWN_COMMAND ')
        self.status()
        self.record('PASS unknown command cancels an active ON operation')

        before = self.command('TEST')
        self.command('TEST', 'ERR BUSY')
        on = self.until('EVENT TEST_ON ', TEST_OFF_MS / 1000 + 1)
        self.status(high=True, mode='TEST_ON')
        off = self.until('EVENT TEST_OFF ', self.max_on_ms / 1000 + 1)
        self.status(mode='TEST_AFTER')
        done = self.until('EVENT TEST_DONE ', TEST_OFF_MS / 1000 + 1)
        spans = [self.state_interval(a, b) for a, b in ((before, on), (on, off), (off, done))]
        for duration, expected in zip(spans, (TEST_OFF_MS, self.max_on_ms, TEST_OFF_MS)):
            require(expected - 50 <= duration <= expected + 300,
                    f'TEST phase out of range: {spans}')
        self.status()
        self.record(f'PASS complete OFF/ON/OFF sequence, device durations_ms={spans}')

        self.command('TEST')
        self.status(mode='TEST_BEFORE')
        self.off()
        self.low_for(TEST_OFF_MS / 1000 + 0.2)
        self.status()
        self.record('PASS OFF cancels TEST before HIGH; remains LOW past original ON deadline')

        self.command('TEST')
        self.until('EVENT TEST_ON ', TEST_OFF_MS / 1000 + 1)
        self.status(high=True, mode='TEST_ON')
        self.off()
        self.low_for(self.max_on_ms / 1000 + 0.2)
        self.status()
        self.record('PASS OFF cancels TEST during HIGH and remains idle LOW')


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--port', default='COM5',
                        help='Current serial port; re-enumerate after changing boards.')
    parser.add_argument('--gpio', type=int, default=13, help='Expected pump GPIO (classic: 13, historical: 25, C3: 4).')
    parser.add_argument('--chip', help='Optional expected INFO chip, for example ESP32-C3.')
    parser.add_argument('--gpio-test', action='store_true',
                        help='Run output tests; keep external 5V adapter and pump disconnected.')
    parser.add_argument('--firmware', default=DEFAULT_FIRMWARE, help='Expected firmware version.')
    parser.add_argument('--no-reset', action='store_true',
                        help='Attach without pulsing EN; required for native USB, keeps Wi-Fi running.')
    parser.add_argument('--log-dir', type=Path,
                        help='Log directory; defaults to repository work/odor-v01.')
    args = parser.parse_args()
    stage = 'gpio-v01' if args.gpio_test else 'serial-v01'
    log_dir = args.log_dir or Path(__file__).resolve().parents[2] / 'work' / 'odor-v01'
    log_dir.mkdir(parents=True, exist_ok=True)
    log_path = log_dir / f'{stage}-{datetime.now():%Y%m%d-%H%M%S}.log'
    connection = serial.Serial(port=None, baudrate=115200, timeout=0.05, write_timeout=2)
    connection.dtr = False
    connection.rts = False
    connection.port = args.port
    result = 0
    with log_path.open('w', encoding='utf-8') as log:
        check = Verification(connection, log, args.firmware, args.gpio, args.chip)
        check.record(f'STAGE={stage} PORT={args.port} BAUD=115200 GPIO={args.gpio} '
                     f'RESET={not args.no_reset} SOFTWARE_REPORTS_ONLY')
        try:
            connection.open()
            check.serial_stage(reset=not args.no_reset)
            if args.gpio_test:
                check.gpio_stage()
        except (Exception, KeyboardInterrupt) as error:
            result = 1
            check.record(f'FAIL {type(error).__name__}: {error}')
        finally:
            if connection.is_open:
                try:
                    # Delimiter also clears a malformed frame's discard state.
                    check.send(b'\nPUMP_OFF\n')
                    check.until('ACK PUMP_OFF ', 2)
                    check.status()
                    check.record(f'PASS final cleanup: PUMP=OFF GPIO{args.gpio}=LOW MODE=IDLE')
                except (Exception, KeyboardInterrupt) as error:
                    result = 1
                    check.record(f'FAIL cleanup: {error}')
                finally:
                    connection.rts = False
                    connection.dtr = False
                    connection.close()
        check.record(f'RESULT={"PASS" if result == 0 else "FAIL"} LOG={log_path}')
    return result


if __name__ == '__main__':
    sys.exit(main())
