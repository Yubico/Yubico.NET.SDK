"""Stage and check the beta from the repository root. Never sign or publish."""

import os
from pathlib import Path
import re
import shutil
import subprocess
import sys
import xml.etree.ElementTree as ET
from zipfile import ZipFile


STAGE = Path('artifacts/beta')
PACKAGES = Path('artifacts/packages')


def validate_version(version):
    if not re.fullmatch(r'2\.0\.0-beta\.[1-9][0-9]*', version):
        raise ValueError('Expected 2.0.0-beta.N with a positive integer N')


def check_set(directory, names):
    expected = {name + suffix for name in names for suffix in ('.nupkg', '.snupkg')}
    actual = {path.name for path in directory.iterdir()}
    if actual != expected:
        raise ValueError(f'Missing: {expected - actual}; unexpected: {actual - expected}')


def check_dependency(package, actual, expected):
    if package.startswith('Yubico.YubiKit.') and actual != expected:
        raise ValueError(f'{package} requires {actual}, expected {expected}')


def assemblies():
    # The explicit Scribe input list doubles as the release manifest.
    manifest = Path('.github/scribe/sdk-assemblies.yaml').read_text()
    paths = [Path(p) for p in re.findall(r'^\s*- (src/\S+\.dll)$', manifest, re.M)]
    result = {p.stem: p for p in paths}
    if not paths or len(paths) != len(result):
        raise ValueError('Expected distinct assemblies in sdk-assemblies.yaml')
    return result


def stage(files):
    STAGE.mkdir(parents=True, exist_ok=True)
    for name, dll in files.items():
        project = dll.parents[3]
        # Pack can read either copy. Preserve the exact input to detect any rebuild.
        shutil.copyfile(dll, project / 'obj/Release/net10.0' / dll.name)
        shutil.copyfile(dll, STAGE / dll.name)


def check_contents(archive, expected):
    metadata = {'[Content_Types].xml', '_rels/.rels'}
    payload = [p for p in archive.namelist() if p not in metadata and not re.fullmatch(
        r'package/services/metadata/core-properties/[a-zA-Z0-9-]+\.psmdcp', p)]
    if sorted(payload) != sorted(expected):
        raise ValueError(f'{archive.filename}: unexpected package contents: {payload}')


def check_package(name, version, dll, commit):
    base = PACKAGES / f'{name}.{version}'
    with ZipFile(str(base) + '.nupkg') as package:
        meta = ET.fromstring(package.read(name + '.nuspec')).find('{*}metadata')
        repo = meta.find('{*}repository')
        expected = {'id': name, 'version': version, 'authors': 'Yubico', 'license': 'Apache-2.0',
                    'projectUrl': 'https://github.com/Yubico/Yubico.NET.SDK/tree/' + version,
                    'readme': 'README.md'}
        for key, value in expected.items():
            actual = meta.findtext('{*}' + key)
            if actual != value:
                raise ValueError(f'{name}: expected {key}={value}, found {actual}')
        if repo.get('commit') != commit or 'Beta' not in meta.findtext('{*}releaseNotes', ''):
            raise ValueError(f'{name}: incorrect source revision or release notes')
        for dep in meta.iterfind('.//{*}dependency'):
            check_dependency(dep.attrib['id'], dep.attrib['version'], version)
        page = package.read('README.md').decode()
        if ('alpha' in page.lower() or f'package {name} --version {version}' not in page
                or f'/blob/{version}/' not in page or 'Beta - not for production' not in page):
            raise ValueError(f'{name}: check the beta disclaimer, links and install command')
        library = f'lib/net10.0/{name}'
        check_contents(package, [name + '.nuspec', 'README.md', library + '.dll', library + '.xml'])
        if package.read(library + '.dll') != (STAGE / dll.name).read_bytes():
            raise ValueError(f'{name}: packing changed the assembly')
    with ZipFile(str(base) + '.snupkg') as symbols:
        check_contents(symbols, [name + '.nuspec', library + '.pdb'])
        if symbols.read(library + '.pdb') != dll.with_suffix('.pdb').read_bytes():
            raise ValueError(f'{name}: unexpected debug symbols')
    print(f'Checked {base.name} and symbols')


if __name__ == '__main__':
    operation, version = sys.argv[1:]
    validate_version(version)
    files = assemblies()
    if operation == 'list':
        print(*files, sep='\n')
    elif operation == 'paths':
        print(*files.values(), sep='\n')
    elif operation == 'pack':
        stage(files)
        subprocess.run(['dotnet', 'toolchain.cs', '--', 'pack-existing', '--include-docs'],
                       env=dict(os.environ, YubiKitBetaVersion=version), check=True)
        check_set(PACKAGES, [f'{name}.{version}' for name in files])
        commit = subprocess.check_output(['git', 'rev-parse', 'HEAD'], text=True).strip()
        for name, dll in files.items():
            check_package(name, version, dll, commit)
    else:
        raise ValueError('Expected list or pack')
