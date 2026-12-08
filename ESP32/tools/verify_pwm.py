"""Verify PWM configuration and controls; this does not measure an electrical waveform."""
import argparse
from datetime import datetime
import json
from pathlib import Path
import sys
import time

from verify_web import DEFAULT_FIRMWARE, TEST_OFF_MS, Verification as HttpVerification, require


class Verification(HttpVerification):
    @staticmethod
    def idle(data):
        return (data.get('mode') == 'IDLE' and data.get('level') == 'LOW'
                and data.get('duty_percent') == 0 and data.get('pwm_duty_ticks') == 0)

    def validate(self, data):
        require(data.get('firmware') == self.firmware and data.get('protocol') == 1,
                'Unexpected firmware or protocol')
        require(data.get('gpio') == self.gpio and data.get('max_on_ms') == self.max_on_ms
                and data.get('test_off_ms') == TEST_OFF_MS, 'Unexpected GPIO or test timing')
        require(data.get('pwm_ready') is True, 'PWM driver is not ready')
        require(data.get('pwm_frequency_hz') == 1000
                and data.get('pwm_resolution_bits') == 10
                and data.get('pwm_period_ticks') == 1024, 'Unexpected PWM test settings')
        duty = data.get('duty_percent')
        require(type(duty) is int and 0 <= duty <= 100, 'Invalid software duty percentage')
        target = data.get('target_duty_percent')
        require(type(target) is int and 0 <= target <= 100, 'Invalid target duty percentage')
        ticks = data.get('pwm_duty_ticks')
        require(type(ticks) is int and 0 <= ticks <= 1024, 'Invalid driver duty readback')
        level = 'LOW' if duty == 0 else 'HIGH' if duty == 100 else 'PWM'
        require(data.get('level') == level
                and data.get('pump') == ('ON' if duty else 'OFF'), 'Inconsistent output fields')
        require(data.get('mode') in ('IDLE', 'MANUAL', 'TEST_BEFORE', 'TEST_ON', 'TEST_AFTER'),
                'Unknown control mode')
        for field in ('uptime_ms', 'state_since_ms', 'phase_remaining_ms'):
            require(type(data.get(field)) is int and data[field] >= 0,
                    f'Missing timing field {field}')
        if self.token is None:
            token = data.get('token')
            require(isinstance(token, str) and len(token) == 32
                    and all(c in '0123456789abcdefABCDEF' for c in token), 'Invalid session token')
            self.token = token
        else:
            require(data.get('token') == self.token, 'Device rebooted or session changed')
        self.update_revision(data)
        return data

    def status(self, expected_mode=None):
        data, headers = self.json_request('GET', '/api/status')
        require(data.get('ok') is True, 'Status did not report ok=true')
        require('no-store' in headers.get('cache-control', ''), 'Status must not be cached')
        self.validate(data)
        if expected_mode is not None:
            require(data['mode'] == expected_mode, f'Expected {expected_mode}, got {data["mode"]}')
        self.record(f'STATE mode={data["mode"]} duty_percent={data["duty_percent"]} '
                    f'driver_ticks={data["pwm_duty_ticks"]} uptime_ms={data["uptime_ms"]}')
        return data

    def post(self, body, expected=(200,)):
        data, _ = self.json_request('POST', '/api/command', body,
                                    {'Content-Type': 'application/json',
                                     'X-Control-Token': self.token, 'Origin': self.origin}, expected)
        return data

    def command(self, name, duty=None, expected=(200,), result='OK', revision=None):
        body = {'command': name}
        if name in ('PWM', 'PUMP_ON', 'TEST'):
            body['revision'] = self.revision if revision is None else revision
        if duty is not None:
            body['duty_percent'] = duty
        data = self.post(json.dumps(body), expected)
        require(data.get('result') == result, f'Unexpected result for {name}: {data.get("result")}')
        self.validate(data)
        self.record(f'COMMAND {name} duty={duty} RESULT={result} mode={data["mode"]} '
                    f'reported_duty={data["duty_percent"]}')
        return data

    def wait_output(self, duty, mode, seconds=0.8):
        ticks = (duty * 1024 + 50) // 100
        # LEDC updates at the next PWM cycle; POST readback may still show the old duty.
        data = self.wait_for(lambda state: state['duty_percent'] == duty
                             and state['pwm_duty_ticks'] == ticks and state['mode'] == mode, seconds)
        if 'pwm_driver_frequency_hz' in data:
            require(data['pwm_driver_frequency_hz'] == (1000 if duty else 0),
                    'Unexpected driver frequency readback')
        return data

    def off(self):
        self.command('PUMP_OFF')
        return self.wait_output(0, 'IDLE')

    def passive_stage(self):
        require(self.idle(self.status('IDLE')), 'Start with idle zero output')
        page, _ = self.request('GET', '/')
        html = page.decode('utf-8')
        require('viewport' in html and 'duty_percent' in html and 'PWM' in html,
                'Device page does not contain the PWM controls')
        self.record('PASS PWM settings and embedded page; no nonzero request sent')

    def gpio_stage(self):
        self.record('NOTICE keep external 5V adapter disconnected; '
                    'driver readback is not a waveform or voltage measurement')
        for value in (-1, 101, 0.5, '50', True, None):
            body = {'command': 'PWM', 'duty_percent': value, 'revision': self.revision}
            self.post(json.dumps(body), (400,))
            require(self.idle(self.status('IDLE')), 'Invalid duty changed output')
        self.post(json.dumps({'command': 'PWM', 'revision': self.revision}), (400,))
        for value in (-1, 0.5, True, '1'):
            self.post(json.dumps({'command': 'PWM', 'duty_percent': 50, 'revision': value}), (400,))
        self.post(json.dumps({'command': 'PWM', 'duty_percent': 50}), (400,))
        escaped = json.dumps({'command': 'PWM\x00junk', 'duty_percent': 50,
                              'revision': self.revision})
        nul_tail = json.dumps({'command': 'PWM', 'duty_percent': 50,
                               'revision': self.revision}).encode('ascii') + b'\x00tail'
        for body in (escaped, nul_tail):
            self.post(body, (400,))
        require(self.idle(self.status('IDLE')), 'Malformed PWM command changed output')
        self.record('PASS invalid duty/revision and NUL command rejection')

        for duty in (25, 50, 75, 100):
            started = self.command('PWM', duty)
            active = self.wait_output(duty, 'MANUAL')
            require(active['target_duty_percent'] == duty, 'Target duty was not retained')
            if duty == 25:
                self.command('PWM', 0)
                self.wait_output(0, 'IDLE')
                self.record('PASS PWM 25% driver readback, then 0% stops output')
            else:
                stopped = self.wait_for(self.idle, self.max_on_ms / 1000 + 0.4)
                duration = (stopped['state_since_ms'] - started['state_since_ms']) & 0xffffffff
                require(self.max_on_ms - 50 <= duration <= self.max_on_ms + 300,
                        f'Auto-off interval invalid: {duration} ms')
                require(stopped['target_duty_percent'] == 0, 'Idle target was not cleared')
                self.record(f'PASS PWM {duty}% driver readback and auto-off; '
                            f'device_reported_interval_ms={duration}')

        old_revision = self.revision
        self.off()
        self.command('PWM', 50, expected=(409,), result='STALE', revision=old_revision)
        require(self.idle(self.status('IDLE')), 'Delayed old PWM request restarted output')
        self.record('PASS STOP invalidates delayed nonzero PWM requests')

        started = self.command('PWM', 50)
        self.wait_output(50, 'MANUAL')
        self.command('PWM', 75, expected=(409,), result='BUSY')
        current = self.status()
        require(current['duty_percent'] == 50, 'BUSY request changed duty')
        stopped = self.wait_for(self.idle, self.max_on_ms / 1000 + 0.4)
        duration = (stopped['state_since_ms'] - started['state_since_ms']) & 0xffffffff
        require(self.max_on_ms - 50 <= duration <= self.max_on_ms + 300,
                'Repeated request extended output')
        self.record(f'PASS BUSY preserves duty and auto-off; device_reported_interval_ms={duration}')

        before = self.command('TEST', 50)
        require(before['target_duty_percent'] == 50 and before['duty_percent'] == 0,
                'TEST preparation must retain target but output zero')
        on = self.wait_for(lambda state: state['mode'] == 'TEST_ON'
                           and state['duty_percent'] == 50 and state['pwm_duty_ticks'] == 512,
                           TEST_OFF_MS / 1000 + 0.6)
        after = self.wait_for(lambda state: state['mode'] == 'TEST_AFTER'
                              and state['duty_percent'] == 0 and state['pwm_duty_ticks'] == 0,
                              self.max_on_ms / 1000 + 0.6)
        require(after['target_duty_percent'] == 50, 'TEST post-phase lost target')
        done = self.wait_for(self.idle, TEST_OFF_MS / 1000 + 0.6)
        spans = [((b['state_since_ms'] - a['state_since_ms']) & 0xffffffff)
                 for a, b in ((before, on), (on, after), (after, done))]
        for actual, nominal in zip(spans, (TEST_OFF_MS, self.max_on_ms, TEST_OFF_MS)):
            require(nominal - 50 <= actual <= nominal + 300, f'TEST intervals invalid: {spans}')
        self.record(f'PASS TEST at 50%; device_reported_intervals_ms={spans}')

        self.command('TEST', 25)
        self.status('TEST_BEFORE')
        self.off()
        time.sleep(TEST_OFF_MS / 1000 + 0.1)
        require(self.idle(self.status('IDLE')), 'Cancelled TEST later started')
        self.command('TEST', 75)
        self.wait_for(lambda state: state['mode'] == 'TEST_ON'
                      and state['duty_percent'] == 75, TEST_OFF_MS / 1000 + 0.6)
        self.off()
        time.sleep(self.max_on_ms / 1000 + 0.1)
        require(self.idle(self.status('IDLE')), 'Cancelled PWM phase resumed')
        self.record('PASS STOP cancels TEST during preparation and PWM output')


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--base-url', default='http://192.168.4.1')
    parser.add_argument('--firmware', default=DEFAULT_FIRMWARE, help='Expected firmware version.')
    parser.add_argument('--gpio', type=int, default=13, help='Expected pump GPIO (classic: 13, historical: 25, C3: 4).')
    parser.add_argument('--gpio-test', action='store_true',
                        help='Send finite nonzero PWM tests; keep 5V adapter disconnected.')
    parser.add_argument('--log-dir', type=Path)
    args = parser.parse_args()
    logs = args.log_dir or Path(__file__).resolve().parents[2] / 'work' / 'pwm-control'
    logs.mkdir(parents=True, exist_ok=True)
    path = logs / f'pwm-{datetime.now():%Y%m%d-%H%M%S}.log'
    result = 0
    with path.open('w', encoding='utf-8') as log:
        check = Verification(args.base_url, log, args.firmware, args.gpio)
        check.record(f'TARGET={check.origin} GPIO={args.gpio} '
                     f'GPIO_TEST={args.gpio_test} DRIVER_CONFIGURATION_ONLY')
        try:
            check.passive_stage()
            if args.gpio_test:
                check.gpio_stage()
        except (Exception, KeyboardInterrupt) as error:
            result = 1
            check.record(f'FAIL {type(error).__name__}: {error}')
        finally:
            if check.token:
                try:
                    check.off()
                    check.record('PASS cleanup duty=0 driver_ticks=0 LOW/IDLE')
                except (Exception, KeyboardInterrupt) as error:
                    result = 1
                    check.record(f'FAIL cleanup: {error}; output unconfirmed')
        check.record(f'RESULT={"PASS" if result == 0 else "FAIL"} LOG={path}')
    return result


if __name__ == '__main__':
    sys.exit(main())
