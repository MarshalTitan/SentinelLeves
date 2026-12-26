"""Package only the two rebuilt modules, verified dependencies and reviewed files."""
from pathlib import Path
from hashlib import sha256
from xml.etree.ElementTree import parse
import json
import re
import os
import subprocess
import sys
import time
import urllib.request
import zipfile

NAME = 'SentinelLeves'
REPO = 'MarshalTitan/' + NAME
OUTPUT = Path('.bin/SentinelLeves.zip')
VERSION = parse('src/Directory.Build.props').findtext('PropertyGroup/Version')
if not re.fullmatch(r'\d+\.\d+\.\d+\.\d+', VERSION):
    raise ValueError('Expected four part version')
TAG = 'v' + VERSION
SHA = subprocess.check_output(['git','rev-parse','HEAD'],text=True).strip()
if not re.fullmatch('[0-9a-f]{40}', SHA):
    raise ValueError('A Git checkout is required to stamp the source commit')
URL = 'https://github.com/' + REPO + '/releases/download/' + TAG + '/' + NAME + '.zip'
ICON = 'assets/leves-crest.png'
APP = ['SentinelLeves.dll','SentinelLeves.World.dll']
CORE = ['SentinelCore.dll','SentinelCore.UI.dll']
METADATA = ['SentinelLeves.json','SentinelLeves.deps.json','THIRD-PARTY-NOTICES.txt',ICON,'SOURCE_COMMIT.txt']

def require(ok, message):
    if not ok:
        raise ValueError(message)

def validate():
    with zipfile.ZipFile(OUTPUT) as package:
        require(sorted(package.namelist()) == sorted(APP + CORE + METADATA) and not package.testzip(), 'ZIP allowlist')
        require(package.read('SOURCE_COMMIT.txt').decode().strip() == SHA, 'Wrong release checkout')
        require(sha256(package.read(ICON)).hexdigest() == '200c66b02c7b5869cdf934abb58e99204c7171b016ca9f364858989cb86ee074', 'Unexpected crest')
        manifest = json.loads(package.read(NAME+'.json'))
        require(manifest['InternalName']==NAME and manifest['AssemblyVersion']==VERSION and manifest['DalamudApiLevel']==15, 'Plugin identity')
        require(manifest['IconUrl']=='https://raw.githubusercontent.com/'+REPO+'/main/'+ICON, 'Icon URL')
        deps = json.loads(package.read(NAME+'.deps.json'))
        runtime = deps['targets'][deps['runtimeTarget']['name']]
        modules = [Path(path).name for dep in runtime.values() for path in dep.get('runtime',{})]
        require(sorted(modules)==sorted(APP+CORE), 'Inconsistent plugin runtime dependencies '+str(modules))
        for name in APP+CORE:
            data = package.read(name)
            require(data.startswith(b'MZ') and b'SentinelLeves.Link' not in data, 'Unexpected assembly or reference surface')
            require(not re.search(rb'(?i)([a-z]:\\(?:Users|workspace)\\|/home/|discord(?:app)?\.com/api/webhooks/|gh[pors]_[a-z0-9]{32,})',data), 'Unexpected local or private data')
    print(NAME, VERSION, SHA, 'SHA256',sha256(OUTPUT.read_bytes()).hexdigest())
    return manifest

def plugin_deps(data):
    # MSBuild can copy transitive Dalamud libraries from the SDK. The host owns
    # them. Only omit entries verified against those exact game API files.
    deps = json.loads(data)
    external = set()
    for libraries in deps['targets'].values():
        for key, lib in list(libraries.items()):
            dlls = list(lib.get('runtime', {}))
            if not dlls or all(f in APP + CORE for f in dlls):
                continue
            for dll in dlls:
                sdk = Path('.sdk') / dll
                require(Path(dll).name == dll and sdk.is_file() and dll not in APP + CORE,
                        'Unreviewed runtime dependency ' + dll)
            external.add(key.partition('/')[0])
            del libraries[key]
            deps['libraries'].pop(key, None)
    for libraries in deps['targets'].values():
        for lib in libraries.values():
            for name in external:
                lib.get('dependencies', {}).pop(name, None)
    return (json.dumps(deps, indent=2) + '\n').encode()

def pack():
    if os.getenv('GITHUB_ACTIONS'):
        require(not subprocess.check_output(['git','status','--porcelain']), 'Build changed source files')
    dest=Path('src/SentinelLeves/bin/Release/net10.0-windows')
    files = {f:(dest/f).read_bytes() for f in APP+CORE+[NAME+'.deps.json']}
    files[NAME+'.deps.json'] = plugin_deps(files[NAME+'.deps.json'])
    for item in CORE:
        require(files[item]==(Path('.deps')/item).read_bytes(), 'Wrong Core binary')
    files[ICON] = Path(ICON).read_bytes()
    files['THIRD-PARTY-NOTICES.txt'] = Path('THIRD-PARTY-NOTICES.txt').read_bytes()
    files['SOURCE_COMMIT.txt'] = (SHA+'\n').encode()
    info=json.loads(Path(NAME+'.json').read_bytes())
    info['AssemblyVersion']=VERSION
    files[NAME+'.json']=(json.dumps(info,indent=2,ensure_ascii=False)+'\n').encode()
    OUTPUT.parent.mkdir(exist_ok=True)
    with zipfile.ZipFile(OUTPUT,'w') as archive:
        for path, data in sorted(files.items()):
            header=zipfile.ZipInfo(path,(2000,1,1,0,0,0))
            header.create_system=3
            header.external_attr=0o100644 << 16
            archive.writestr(header,data,compress_type=zipfile.ZIP_DEFLATED,compresslevel=9)
    validate()

def publish():
    require(os.environ['GITHUB_REPOSITORY']==REPO and os.environ['GITHUB_REF']=='refs/heads/main'
            and os.environ['GITHUB_SHA']==SHA, 'Only the reviewed default branch can publish')
    info=validate()
    manifest, = json.loads(Path('repo.json').read_bytes())
    require(manifest['InternalName']==NAME and tuple(map(int,manifest['AssemblyVersion'].split('.'))) <
            tuple(map(int,VERSION.split('.'))), 'Existing or older releases are immutable')
    notes=Path('.bin/current.md')
    notes.write_text(Path('CHANGELOG.md').read_text(encoding='utf-8').split('\n## Sentinel Leves ',1)[0].strip()+'\n',encoding='utf-8')
    subprocess.run(['gh','release','create',TAG,str(OUTPUT),'--repo',REPO,'--target',SHA,
                    '--title',info['Name']+' '+VERSION,'--notes-file',str(notes)],check=True)
    for attempt in range(6):
        try:
            with urllib.request.urlopen(URL,timeout=60) as response:
                require(response.read()==OUTPUT.read_bytes(),'Release bytes differ')
            break
        except OSError:
            if attempt==5: raise
            time.sleep(5)
    print('Anonymous release download matches both clean builds.')
    manifest.update(info,TestingAssemblyVersion=VERSION,TestingDalamudApiLevel=15,
                    DownloadLinkInstall=URL,DownloadLinkUpdate=URL,DownloadLinkTesting=URL,LastUpdate=int(time.time()))
    Path('repo.json').write_bytes((json.dumps([manifest],indent=2,ensure_ascii=False)+'\n').encode())
    for command in [['config','user.name','github-actions[bot]'],
                    ['config','user.email','41898282+github-actions[bot]@users.noreply.github.com'],
                    ['add','repo.json'],['commit','-m','Update public Leves manifest to '+VERSION+' [skip ci]'],
                    ['push','origin','HEAD:main']]:
        subprocess.run(['git',*command],check=True)

if __name__=='__main__':
    if sys.argv[1:] == ['publish']: publish()
    elif not sys.argv[1:]: pack()
    else: raise ValueError('Unexpected command')
