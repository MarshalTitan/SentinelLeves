"""Prepare the Dalamud API and pinned Core assemblies for a clean checkout."""
import hashlib
import json
from pathlib import Path
import subprocess
import zipfile
import urllib.request

def download(url, path, digest=None):
    if not path.exists():
        urllib.request.urlretrieve(url, path)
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
    download('https://raw.githubusercontent.com/goatcorp/dalamud-distrib/def51a4c46309bc091803ca4b83df5154387699c/latest.zip',packages/'api.zip','e91ca4fc52599221dd754f54c9c965b17ca8329479047b7da75f44082cdcea96')
    with zipfile.ZipFile(packages/'api.zip') as sdk:
        sdk.extractall('.sdk')

if __name__ == '__main__':
    prepare()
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
