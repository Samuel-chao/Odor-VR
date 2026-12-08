"""Create a private local AP password and a phone connection note; never print it."""
from pathlib import Path
import re
import secrets

project = Path(__file__).resolve().parents[1]
header = project / 'include' / 'wifi_secrets.h'
if header.exists():
    match = re.search(r'^#define ODOR_AP_PASSWORD "([A-Za-z0-9-]{8,63})"$',
                      header.read_text(encoding='utf-8'), re.MULTILINE)
    if not match:
        raise SystemExit('Existing password header needs manual review; it was not changed.')
    password = match.group(1)
else:
    password = 'Odor-' + secrets.token_hex(4)
    header.write_text('#pragma once\n#define ODOR_AP_PASSWORD "' + password + '"\n', encoding='utf-8')
note = project.parent / 'work' / 'mobile-control' / 'wifi-access.txt'
note.parent.mkdir(parents=True, exist_ok=True)
note.write_text('手机连接说明（仅本机保存，不提交Git）\n\n'
                'Wi-Fi 名称：Odor-ESP32\n密码：' + password + '\n'
                '网页地址：http://192.168.4.1/\n\n'
                '手机提示此网络没有互联网时，选择继续连接/仍然使用。\n'
                '保持5V气泵适配器断电、气泵不接。网页显示的是软件状态。\n', encoding='utf-8')
print('Private AP configuration ready. Connection note: ' + str(note))
