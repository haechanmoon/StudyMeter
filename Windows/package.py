"""Build unpublished Windows single-file packages with only the public room client config."""
from pathlib import Path
import os
import plistlib
import re
import shutil
import subprocess
import tempfile


ROOT = Path(__file__).resolve().parent.parent
APP = ROOT / 'Windows' / 'StudyMeter'
CLOUD = ROOT / 'Resources' / 'MeterCloud.plist'
OUT = ROOT / 'Windows' / 'out'


def build() -> None:
    config = plistlib.loads(CLOUD.read_bytes())
    if (set(config) != {'URL', 'PublishableKey'} or
            not re.fullmatch(r'https://[a-z0-9-]+\.supabase\.co/?', config['URL']) or
            not re.fullmatch(r'sb_publishable_[A-Za-z0-9_-]{15,150}', config['PublishableKey'])):
        raise SystemExit('Invalid public client configuration')
    OUT.mkdir(exist_ok=True)
    with tempfile.TemporaryDirectory() as scratch:
        safe = Path(scratch) / 'MeterCloud.plist'
        safe.write_bytes(plistlib.dumps(config))
        for cpu in ('x64', 'arm64'):
            directory = Path(scratch) / cpu
            subprocess.run(['dotnet', 'publish', str(APP), '-c', 'Release', '--no-restore',
                            '--self-contained', 'true', '-r', 'win-' + cpu,
                            '-p:PublishSingleFile=true', '-p:IncludeNativeLibrariesForSelfExtract=true',
                            '-p:DebugType=None', '-p:CloudConfig=' + os.fspath(safe), '-o', str(directory)],
                           check=True, cwd=ROOT)
            path = directory / 'StudyMeter.exe'
            if set(directory.iterdir()) != {path}:
                raise SystemExit('Unexpected dependencies outside the Windows package')
            with path.open('rb') as f:
                package = f.read()
                if not all(marker in package for marker in (safe.read_bytes(), b'StudyMeter.Cloud',
                          b'StudyMeter.Ocr.eng', b'StudyMeter.Ocr.kor', b'tesseract55.dll', b'leptonica-1.87.0.dll',
                          b'StudyMeter.Presence.Notices', b'StudyMeter.Presence.Model',
                          b'onnxruntime.dll', b'onnxruntime_providers_shared.dll')):
                    raise SystemExit('Incomplete application bundle')
            del package
            shutil.copyfile(path, OUT / f'StudyMeter-Windows-{cpu}.exe')


if __name__ == '__main__':
    build()
