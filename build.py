"""Prepare the Dalamud API and pinned Core assemblies for a clean checkout."""
import hashlib
import json
from pathlib import Path
import subprocess
import zipfile
import time
import urllib.error
import urllib.request

def download(url, path, digest=None):
    if not path.exists():
        pending = path.with_suffix(path.suffix + '.part')
        for attempt in range(5):
            try:
                urllib.request.urlretrieve(url, pending)
                pending.replace(path)
                break
            except OSError as error:
                pending.unlink(missing_ok=True)
                if attempt == 4 or (isinstance(error, urllib.error.HTTPError) and error.code not in {408,429,500,502,503,504}):
                    raise
                time.sleep(2 ** (attempt + 1))
    actual = hashlib.sha256(path.read_bytes()).hexdigest()
    if digest and actual != digest:
        raise ValueError(f"{path.name} checksum failed")
    print(path.name, actual)

def prepare():
    packages = Path('.deps')
    packages.mkdir(exist_ok=True)
    for pin in json.loads(Path('sentinelcore-packages.json').read_text())['packages']:
        target = packages / pin['file']
        download(pin['url'],target,pin['sha256'])
        with zipfile.ZipFile(target) as z:
            entry, = [n for n in z.namelist() if n.startswith('lib/') and n.endswith('/'+pin['assembly'])]
            (packages/pin['assembly']).write_bytes(z.read(entry))
    # Match the API used by the published Core assemblies during JIT verification.
    api = packages / 'dalamud-15.0.5.0.zip'
    download('https://raw.githubusercontent.com/goatcorp/dalamud-distrib/ab5a79e4759de309924415f2c11ebb7a3f870793/latest.zip', api, '180f92091ce4860db43f8033e3a33c614d6bf57bd1cb6a9f8d1de1b5ee6a114b')
    data = api.read_bytes()
    if hashlib.sha1(f"blob {len(data)}\0".encode() + data).hexdigest() != 'e0e7b625ac24775cb48ecad3302ed291f563b208':
        raise ValueError('Dalamud archive differs from the pinned upstream Git blob')
    with zipfile.ZipFile(api) as sdk:
        sdk.extractall('.sdk')

if __name__ == '__main__':
    prepare()
    subprocess.run(['dotnet','run','--project','checks/NavigationChecks','-c','Release'],check=True)
    subprocess.run(['dotnet','run','--project','checks/BaitPullChecks','-c','Release'],check=True)
    subprocess.run(['dotnet','run','--project','checks/RouteLedgerChecks','-c','Release'],check=True)
    subprocess.run(['dotnet','build','SentinelLeves.slnx','-c','Release'],check=True)
    # A comparison fixture only. Both projects have already compiled without it.
    baseline = Path('.deps') / 'baseline.zip'
    download('https://github.com/MarshalTitan/SentinelLeves/releases/download/v0.2.0.0/SentinelLeves.zip',
             baseline, '56cf63d15225bde7ed96f96c6721e6bdd96e640b3d97e1c691445717c1274990')
    with zipfile.ZipFile(baseline) as source:
        source.extractall('.deps/baseline')
    subprocess.run(['dotnet','run','--project','tests/Verify.csproj','-c','Release','--no-build','--',
                    'src/SentinelLeves/bin/Release/net10.0-windows','.sdk'],check=True)
    import sys
    subprocess.run([sys.executable,'package_release.py'],check=True)
