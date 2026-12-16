"""Compile and load each module alone, then all modules, using a fresh NuGet cache."""

import os
from pathlib import Path
import subprocess
import sys
from tempfile import TemporaryDirectory
from xml.sax.saxutils import quoteattr

from beta import assemblies, PACKAGES, validate_version


def run(directory, modules, version):
    directory.mkdir()
    references = '\n'.join(f'<PackageReference Include="{name}" Version="[{version}]" />' for name in modules)
    (directory / 'Consumer.csproj').write_text(f'''<Project Sdk="Microsoft.NET.Sdk">
      <PropertyGroup>
        <OutputType>Exe</OutputType>
        <TargetFramework>net10.0</TargetFramework>
        <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
      </PropertyGroup>
      <ItemGroup>{references}</ItemGroup>
    </Project>''')
    (directory / 'Program.cs').write_text('''using System.Reflection;
foreach (var name in args)
{
    var assembly = Assembly.Load(name);
    var version = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
    if (version?.Split('+')[0] != "''' + version + '''" || assembly.GetExportedTypes().Length == 0)
        throw new System.Exception($"Unexpected assembly: {name} {version}");
    System.Console.WriteLine($"Loaded {name} {version}");
}
''')
    subprocess.run(['dotnet', 'run', '--', *modules], cwd=directory, check=True,
                   env=dict(os.environ, NUGET_PACKAGES=str(directory.parent / 'cache')))


def sources(public):
    local = '' if public else f'<add key="beta" value={quoteattr(str(PACKAGES.resolve()))} />'
    mapping = '' if public else '<packageSource key="beta"><package pattern="Yubico.YubiKit.*" /></packageSource>'
    return f'''<configuration>
          <packageSources><clear />
            {local}
            <add key="nuget.org" value="https://api.nuget.org/v3/index.json" />
          </packageSources>
          <packageSourceMapping><clear />
            {mapping}
            <packageSource key="nuget.org"><package pattern="*" /></packageSource>
          </packageSourceMapping>
        </configuration>'''


if __name__ == '__main__':
    if len(sys.argv) < 2 or sys.argv[2:] not in ([], ['--public']):
        sys.exit('Usage: consume.py VERSION [--public]')
    version = sys.argv[1]
    validate_version(version)
    Path('artifacts').mkdir(exist_ok=True)
    with TemporaryDirectory(dir=Path('artifacts').resolve()) as temp:
        root = Path(temp)
        for filename in ('Directory.Build.props', 'Directory.Build.targets', 'Directory.Packages.props'):
            (root / filename).write_text('<Project />')
        (root / 'NuGet.Config').write_text(sources('--public' in sys.argv))
        names = list(assemblies())
        for name in names:
            run(root / name, [name], version)
        run(root / 'all', names, version)
