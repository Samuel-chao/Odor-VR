"""Interactive USB serial console. Keep the external 5V adapter disconnected."""
import argparse
import threading
import time

import serial


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--port', default='COM5',
                        help='Current serial port; re-enumerate after changing boards.')
    args = parser.parse_args()
    connection = serial.Serial(port=None, baudrate=115200, timeout=0.1,
                               write_timeout=2)
    connection.dtr = False
    connection.rts = False
    connection.port = args.port
    stop = threading.Event()

    def receive():
        while not stop.is_set():
            try:
                raw = connection.readline()
                if raw:
                    print(raw.decode('utf-8', errors='replace').rstrip(), flush=True)
            except serial.SerialException:
                stop.set()

    with connection:
        reader = threading.Thread(target=receive, daemon=True)
        reader.start()
        print('Keep external 5V adapter and pump disconnected.')
        print('PWM <0..100> / PUMP_ON / PUMP_OFF / STATUS / TEST / PING / INFO / NETWORK / HELP; Q to quit.')
        print('PUMP_ON auto-stops after 2 seconds; TEST runs OFF 3s / ON 2s / OFF 3s.')
        connection.write(b'\nPUMP_OFF\nSTATUS\n')
        try:
            while not stop.is_set():
                command = input('> ').strip().upper()
                if command in ('Q', 'QUIT', 'EXIT'):
                    break
                if not command:
                    continue
                pwm = command.split(' ')
                valid_pwm = (len(pwm) == 2 and pwm[0] == 'PWM' and pwm[1].isascii()
                             and pwm[1].isdigit() and 0 <= int(pwm[1]) <= 100)
                if not valid_pwm and command not in ('PUMP_ON', 'PUMP_OFF', 'STATUS', 'TEST',
                                                     'PING', 'INFO', 'NETWORK', 'HELP'):
                    print('Use a listed command, or Q to quit.')
                    continue
                connection.write(command.encode('ascii') + b'\n')
        except (KeyboardInterrupt, EOFError):
            pass
        finally:
            try:
                connection.write(b'\nPUMP_OFF\nSTATUS\n')
                connection.flush()
                time.sleep(0.25)
            finally:
                stop.set()
                reader.join(timeout=1)


if __name__ == '__main__':
    try:
        main()
    except serial.SerialException as error:
        raise SystemExit(f'Serial connection failed: {error}')
