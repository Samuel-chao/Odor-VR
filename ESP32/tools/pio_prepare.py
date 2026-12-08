"""Regenerate the embedded page before every PlatformIO build."""
from pathlib import Path
import runpy

Import('env')
project = Path(env['PROJECT_DIR'])
if not (project / 'include' / 'wifi_secrets.h').exists():
    raise RuntimeError('Run the PlatformIO Python with tools/setup_wifi.py before building.')
embed = runpy.run_path(str(project / 'tools' / 'embed_web.py'))['embed']
embed(project / 'web' / 'index.html', project / 'include' / 'web_page.h')
