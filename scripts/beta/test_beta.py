import unittest
from pathlib import Path
from tempfile import TemporaryDirectory
from unittest.mock import patch
from zipfile import ZipFile

import beta
import consume


class ReleaseTests(unittest.TestCase):
    def test_public_install_cannot_fall_back_to_staged_packages(self):
        config = consume.sources(True)
        self.assertIn('https://api.nuget.org/v3/index.json', config)
        self.assertNotIn('key="beta"', config)
        self.assertNotIn(str(beta.PACKAGES.resolve()), config)
        self.assertIn('key="beta"', consume.sources(False))

    def test_only_numbered_betas(self):
        for version in ('2.0.0', '2.0.0-alpha.1', '2.0.0-beta.01', '2.0.0-beta.1/other'):
            with self.subTest(version=version), self.assertRaises(ValueError):
                beta.validate_version(version)

    def test_missing_symbols_and_unexpected_packages_block_signing(self):
        with TemporaryDirectory() as tmp:
            directory = Path(tmp)
            name = 'Yubico.YubiKit.Core.2.0.0-beta.1'
            (directory / (name + '.nupkg')).touch()
            with self.assertRaisesRegex(ValueError, 'snupkg'):
                beta.check_set(directory, [name])
            (directory / (name + '.snupkg')).touch()
            beta.check_set(directory, [name])
            (directory / 'Other.nupkg').touch()
            with self.assertRaisesRegex(ValueError, 'Other'):
                beta.check_set(directory, [name])

    def test_development_dependency_blocks_signing(self):
        with self.assertRaisesRegex(ValueError, 'Core'):
            beta.check_dependency('Yubico.YubiKit.Core', '2.0.0-alpha.2', '2.0.0-beta.1')

    def test_package_must_match_the_selected_build(self):
        name = 'Yubico.YubiKit.Core'
        version = '2.0.0-beta.1'
        library = 'lib/net10.0/' + name
        spec = f'''<package><metadata><id>{name}</id><version>{version}</version>
            <authors>Yubico</authors><license>Apache-2.0</license><readme>README.md</readme>
            <projectUrl>https://github.com/Yubico/Yubico.NET.SDK/tree/{version}</projectUrl>
            <repository commit="selected"/><releaseNotes>Beta</releaseNotes></metadata></package>'''
        page = f'Beta - not for production\ndotnet add package {name} --version {version}\n/blob/{version}/'
        entries = {name + '.nuspec': spec, 'README.md': page, library + '.dll': b'assembly',
                   library + '.xml': b'docs', library + '.pdb': b'symbols'}
        with TemporaryDirectory() as tmp, patch.object(beta, 'STAGE', Path(tmp)), \
                patch.object(beta, 'PACKAGES', Path(tmp)):
            dll = Path(tmp) / (name + '.dll')
            dll.write_bytes(b'assembly')
            dll.with_suffix('.pdb').write_bytes(b'symbols')

            def check(**changes):
                base = Path(tmp) / f'{name}.{version}'
                with ZipFile(str(base) + '.nupkg', 'w') as package, ZipFile(str(base) + '.snupkg', 'w') as symbols:
                    symbols.writestr(name + '.nuspec', spec)
                    for path, content in (entries | changes).items():
                        target = symbols if path.endswith('.pdb') else package
                        target.writestr(path, content)
                beta.check_package(name, version, dll, 'selected')

            check()
            for path, change, reason in [
                (name + '.nuspec', spec.replace('selected', 'other'), 'revision'),
                (name + '.nuspec', spec.replace('Apache-2.0', 'MIT'), 'license'),
                ('README.md', page.replace('Beta', 'Alpha'), 'disclaimer'),
                (library + '.dll', b'rebuilt', 'assembly'),
                (library + '.pdb', b'other symbols', 'symbols'),
                ('build/Other.targets', b'extra', 'unexpected package contents'),
            ]:
                with self.subTest(reason=reason), self.assertRaisesRegex(ValueError, reason):
                    check(**{path: change})


if __name__ == '__main__':
    unittest.main()
