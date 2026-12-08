"""Verify the ESP32 direct-Wi-Fi page and API; voltage and pump motion are not measured."""
import argparse
from datetime import datetime
import http.client
import json
from pathlib import Path
import re
import socket
import sys
import time
from urllib.parse import urlsplit


DEFAULT_FIRMWARE = '0.4.5'
MAX_ON_MS_BY_FIRMWARE = {
    '0.4.1': 2000, '0.4.2': 2000, '0.4.3': 2000,
    '0.4.4': 4000, '0.4.5': 4000,
}
TEST_OFF_MS = 3000


def require(condition, message):
    if not condition:
        raise RuntimeError(message)


class Verification:
    def __init__(self, base_url, log, firmware=DEFAULT_FIRMWARE, gpio=13):
        parsed = urlsplit(base_url)
        require(parsed.scheme == 'http' and parsed.hostname and
                not parsed.username and not parsed.password and
                parsed.path in ('', '/') and not parsed.query and not parsed.fragment,
                'Use an HTTP device origin, for example http://192.168.4.1')
        self.host = parsed.hostname
        self.port = parsed.port or 80
        self.authority = parsed.netloc
        self.origin = f'http://{self.authority}'
        self.log = log
        self.started = time.monotonic()
        self.token = None
        self.revision = None
        self.firmware = firmware
        self.gpio = gpio
        self.max_on_ms = MAX_ON_MS_BY_FIRMWARE.get(firmware, 1000)

    def record(self, message):
        # Session tokens and AP passwords are deliberately excluded from logs.
        text = (f'{datetime.now().astimezone().isoformat(timespec="milliseconds")} '
                f'+{time.monotonic() - self.started:07.3f}s {message}')
        print(text, flush=True)
        self.log.write(text + '\n')
        self.log.flush()

    def request(self, method, path, body=None, headers=None, expected=(200,)):
        connection = http.client.HTTPConnection(self.host, self.port, timeout=3)
        request_headers = {'Host': self.authority, 'Connection': 'close'}
        if headers:
            request_headers.update(headers)
        try:
            connection.request(method, path, body=body, headers=request_headers)
            response = connection.getresponse()
            status = response.status
            response_headers = {key.lower(): value for key, value in response.getheaders()}
            raw = response.read(65537)
        finally:
            connection.close()
        self.record(f'{method} {path} HTTP={status} BYTES={len(raw)}')
        require(status in expected, f'Unexpected HTTP status {status} for {method} {path}')
        require(len(raw) <= 65536, 'Response exceeded test size limit')
        require(response_headers.get('access-control-allow-origin') != '*',
                'Device API must not enable wildcard CORS')
        return raw, response_headers

    def json_request(self, method, path, body=None, headers=None, expected=(200,)):
        raw, response_headers = self.request(method, path, body, headers, expected)
        require('application/json' in response_headers.get('content-type', ''),
                f'Expected JSON response from {method} {path}')
        data = json.loads(raw)
        require(isinstance(data, dict), 'Expected a JSON object')
        return data, response_headers

    def status(self, expected_mode=None):
        data, headers = self.json_request('GET', '/api/status')
        require(data.get('ok') is True, 'Status did not report ok=true')
        require('no-store' in headers.get('cache-control', ''), 'Status must not be cached')
        require(data.get('firmware') == self.firmware and data.get('protocol') == 1,
                'Unexpected firmware or protocol')
        require(data.get('gpio') == self.gpio and data.get('max_on_ms') == self.max_on_ms and
                data.get('test_off_ms') == TEST_OFF_MS, 'Unexpected GPIO or test limits')
        require(data.get('level') in ('LOW', 'PWM', 'HIGH') and
                data.get('pump') == ('OFF' if data['level'] == 'LOW' else 'ON'),
                'Inconsistent software output fields')
        require(data.get('mode') in ('IDLE', 'MANUAL', 'TEST_BEFORE',
                                     'TEST_ON', 'TEST_AFTER'), 'Unknown mode')
        require(isinstance(data.get('uptime_ms'), int) and
                isinstance(data.get('phase_remaining_ms'), int) and
                isinstance(data.get('state_since_ms'), int), 'Missing timing fields')
        token = data.get('token', '')
        require(isinstance(token, str) and re.fullmatch(r'[0-9a-fA-F]{32}', token),
                'Missing or invalid session token')
        if self.token is None:
            self.token = token
        else:
            require(token == self.token, 'Device rebooted or session token changed')
        self.update_revision(data)
        wifi = data.get('wifi', {})
        require(wifi.get('mode') == 'AP' and wifi.get('ssid') == 'Odor-ESP32' and
                wifi.get('ip') == '192.168.4.1', 'Unexpected AP configuration')
        if expected_mode is not None:
            require(data['mode'] == expected_mode,
                    f'Expected {expected_mode}, got {data["mode"]}')
        self.record(f'STATE mode={data["mode"]} level={data["level"]} '
                    f'uptime_ms={data["uptime_ms"]}')
        return data

    def update_revision(self, data):
        value = data.get('revision')
        require(type(value) is int and 0 <= value <= 0xffffffff,
                'Missing or invalid command revision')
        self.revision = value

    def command(self, name, expected=(200,), result='OK', revision=None):
        body = {'command': name}
        if name in ('PUMP_ON', 'TEST'):
            body['revision'] = self.revision if revision is None else revision
        data, _ = self.json_request(
            'POST', '/api/command', json.dumps(body),
            {'Content-Type': 'application/json', 'X-Control-Token': self.token,
             'Origin': self.origin}, expected)
        require(data.get('result') == result, f'Unexpected command result for {name}')
        self.update_revision(data)
        self.record(f'COMMAND {name} RESULT={result} mode={data.get("mode")} '
                    f'level={data.get("level")} uptime_ms={data.get("uptime_ms")}')
        return data

    @staticmethod
    def idle(data):
        return data.get('mode') == 'IDLE' and data.get('level') == 'LOW'

    def wait_for(self, predicate, seconds):
        deadline = time.monotonic() + seconds
        while time.monotonic() < deadline:
            data = self.status()
            if predicate(data):
                return data
            time.sleep(0.08)
        raise RuntimeError('Timed out waiting for expected device state')

    def off(self):
        require(self.idle(self.command('PUMP_OFF')), 'OFF did not report idle LOW')
        require(self.idle(self.status('IDLE')), 'Final status is not idle LOW')

    def passive_stage(self):
        require(self.idle(self.status('IDLE')), 'Start verification with output idle LOW')
        raw, _ = self.request('GET', '/')
        html = raw.decode('utf-8')
        require('<html' in html.lower() and 'viewport' in html and '/api/' in html,
                'Device did not serve the embedded mobile page')
        self.request('GET', '/api/status', headers={'Host': 'example.invalid'},
                     expected=(400,))
        self.request('GET', '/api/command', expected=(404, 405))
        safe_body = json.dumps({'command': 'PUMP_OFF'})
        common = {'Content-Type': 'application/json'}
        self.request('POST', '/api/command', safe_body, common, (403,))
        self.request('POST', '/api/command', safe_body,
                     {**common, 'X-Control-Token': '0' * 32}, (403,))
        self.request('POST', '/api/command', safe_body,
                     {**common, 'X-Control-Token': self.token,
                      'Origin': 'http://example.invalid'}, (403,))
        self.request('POST', '/api/command', safe_body,
                     {**common, 'X-Control-Token': self.token,
                      'Host': 'example.invalid'}, (403,))
        self.request('POST', '/api/command', '{',
                     {**common, 'X-Control-Token': self.token}, (400,))
        for bad_body in (b'{"command":"PUMP_OFF"}\x00trailing',
                         b'{"command":"PUMP_OFF\\u0000junk"}'):
            self.request('POST', '/api/command', bad_body,
                         {**common, 'X-Control-Token': self.token}, (400,))
        self.request('POST', '/api/command', ' ' * 97,
                     {**common, 'X-Control-Token': self.token}, (400, 413))
        self.command('UNSUPPORTED', expected=(400,), result='UNKNOWN_COMMAND')
        require(self.idle(self.status('IDLE')), 'Rejected requests changed output state')
        self.record('PASS page, status, POST-only controls, token/origin checks, malformed '
                    'and oversized input; no ON or TEST command sent in this stage')

    def gpio_stage(self):
        self.record('NOTICE keep external 5V adapter and pump disconnected; '
                    'software reports only, not voltage measurements')
        common = {'Content-Type': 'application/json', 'X-Control-Token': self.token}
        for revision in (-1, 0.5, 4294967296, True, '1'):
            self.request('POST', '/api/command',
                         json.dumps({'command': 'PUMP_ON', 'revision': revision}),
                         common, (400,))
        self.request('POST', '/api/command', json.dumps({'command': 'PUMP_ON'}),
                     common, (400,))
        escaped = ('{"command":"PUMP_ON\\u0000junk","revision":' +
                   str(self.revision) + '}').encode('ascii')
        nul_tail = json.dumps({'command': 'PUMP_ON',
                               'revision': self.revision}).encode('ascii') + b'\x00trailing'
        for bad_body in (escaped, nul_tail):
            self.request('POST', '/api/command', bad_body, common, (400,))
        require(self.idle(self.status('IDLE')), 'Invalid revision or NUL command changed output')
        self.record('PASS revision validation and NUL command rejection remain LOW')
        self.command('PUMP_ON')
        require(self.status('MANUAL')['level'] == 'HIGH', 'ON did not report HIGH')
        self.off()
        self.record('PASS manual ON and OFF')

        old_revision = self.revision
        self.off()
        self.command('PUMP_ON', expected=(409,), result='STALE', revision=old_revision)
        require(self.idle(self.status('IDLE')), 'Stale command after OFF changed output')
        self.record('PASS OFF invalidates an older ON request; stale replay stays LOW')

        self.command('PUMP_ON')
        safe_body = json.dumps({'command': 'PUMP_OFF'})
        common = {'Content-Type': 'application/json'}
        self.request('POST', '/api/command', safe_body, common, (403,))
        self.request('POST', '/api/command', safe_body,
                     {**common, 'X-Control-Token': self.token,
                      'Origin': 'http://example.invalid'}, (403,))
        self.request('POST', '/api/command', '{',
                     {**common, 'X-Control-Token': self.token}, (400,))
        for bad_body in (b'{"command":"PUMP_OFF"}\x00trailing',
                         b'{"command":"PUMP_OFF\\u0000junk"}'):
            self.request('POST', '/api/command', bad_body,
                         {**common, 'X-Control-Token': self.token}, (400,))
        require(self.status('MANUAL')['level'] == 'HIGH',
                'Rejected token/origin/JSON request changed the active output')
        self.off()
        self.record('PASS rejected token/origin/JSON/NUL requests cannot change an active operation')

        started = self.command('PUMP_ON')
        time.sleep(0.35)
        self.command('PUMP_ON', expected=(409,), result='BUSY')
        stopped = self.wait_for(self.idle, self.max_on_ms / 1000 + 0.2)
        duration = (stopped['state_since_ms'] - started['state_since_ms']) & 0xffffffff
        require(self.max_on_ms - 50 <= duration <= self.max_on_ms + 300,
                'Repeated ON may have extended automatic OFF')
        self.record(f'PASS automatic OFF and busy rejection; '
                    f'device_reported_interval_ms={duration}')

        started = self.command('PUMP_ON')
        time.sleep(0.3)
        payload = (f'POST /api/command HTTP/1.1\r\nHost: {self.authority}\r\n'
                   'Content-Type: application/json\r\nContent-Length: 32\r\n'
                   f'X-Control-Token: {self.token}\r\nConnection: close\r\n\r\n' + '{')
        with socket.create_connection((self.host, self.port), timeout=3) as slow:
            slow.sendall(payload.encode('ascii'))
            time.sleep(self.max_on_ms / 1000 + 0.2)
        stopped = self.wait_for(self.idle, 2)
        duration = (stopped['state_since_ms'] - started['state_since_ms']) & 0xffffffff
        require(self.max_on_ms - 50 <= duration <= self.max_on_ms + 300,
                f'Slow body delayed device-reported automatic OFF: {duration} ms')
        self.record(f'PASS automatic OFF during incomplete slow HTTP body; '
                    f'device_reported_interval_ms={duration}')

        started = self.command('TEST')
        self.command('TEST', expected=(409,), result='BUSY')
        on = self.wait_for(lambda state: state['mode'] == 'TEST_ON', TEST_OFF_MS / 1000 + 0.6)
        require(on['level'] == 'HIGH', 'TEST_ON did not report HIGH')
        off = self.wait_for(lambda state: state['mode'] == 'TEST_AFTER',
                            self.max_on_ms / 1000 + 0.6)
        require(off['level'] == 'LOW', 'TEST_AFTER did not report LOW')
        done = self.wait_for(self.idle, TEST_OFF_MS / 1000 + 0.6)
        spans = [((end['state_since_ms'] - begin['state_since_ms']) & 0xffffffff)
                 for begin, end in ((started, on), (on, off), (off, done))]
        for duration, nominal in zip(spans, (TEST_OFF_MS, self.max_on_ms, TEST_OFF_MS)):
            require(nominal - 50 <= duration <= nominal + 300,
                    'TEST device-reported phase durations outside tolerance')
        self.record(f'PASS complete TEST; device_reported_intervals_ms={spans}')

        self.command('TEST')
        self.status('TEST_BEFORE')
        self.off()
        time.sleep(TEST_OFF_MS / 1000 + 0.1)
        require(self.idle(self.status('IDLE')), 'Cancelled TEST restarted unexpectedly')
        self.record('PASS OFF cancels TEST before HIGH, remains idle past ON deadline')

        self.command('TEST')
        self.wait_for(lambda state: state['mode'] == 'TEST_ON', TEST_OFF_MS / 1000 + 0.6)
        self.off()
        time.sleep(self.max_on_ms / 1000 + 0.1)
        require(self.idle(self.status('IDLE')), 'Cancelled HIGH phase restarted')
        self.record('PASS OFF cancels TEST during HIGH')


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--base-url', default='http://192.168.4.1')
    parser.add_argument('--firmware', default=DEFAULT_FIRMWARE, help='Expected firmware version.')
    parser.add_argument('--gpio', type=int, default=13, help='Expected pump GPIO (classic: 13, historical: 25, C3: 4).')
    parser.add_argument('--gpio-test', action='store_true',
                        help='Enable finite HIGH tests; keep external 5V adapter disconnected.')
    parser.add_argument('--log-dir', type=Path)
    args = parser.parse_args()
    log_dir = args.log_dir or Path(__file__).resolve().parents[2] / 'work' / 'mobile-control'
    log_dir.mkdir(parents=True, exist_ok=True)
    log_path = log_dir / f'web-{datetime.now():%Y%m%d-%H%M%S}.log'
    result = 0
    with log_path.open('w', encoding='utf-8') as log:
        check = Verification(args.base_url, log, args.firmware, args.gpio)
        check.record(f'TARGET={check.origin} GPIO={args.gpio} '
                     f'SOFTWARE_REPORTS_ONLY GPIO_TEST={args.gpio_test}')
        try:
            check.passive_stage()
            if args.gpio_test:
                check.gpio_stage()
        except (Exception, KeyboardInterrupt) as error:
            result = 1
            check.record(f'FAIL {type(error).__name__}: {error}')
        finally:
            if check.token is not None:
                try:
                    check.off()
                    check.record(f'PASS cleanup PUMP=OFF GPIO{args.gpio}=LOW MODE=IDLE')
                except (Exception, KeyboardInterrupt) as error:
                    result = 1
                    check.record(f'FAIL cleanup: {error}; device state unconfirmed')
        check.record(f'RESULT={"PASS" if result == 0 else "FAIL"} LOG={log_path}')
    return result


if __name__ == '__main__':
    sys.exit(main())
