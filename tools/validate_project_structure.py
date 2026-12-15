from pathlib import Path
import re
import xml.etree.ElementTree as ET

root = Path(__file__).resolve().parents[1]
app = root / 'src' / 'IrgizbayevLaw.App'

# Validate all WPF XAML files are well-formed XML.
for path in app.glob('*.xaml'):
    ET.parse(path)

# Every event handler declared in MainWindow.xaml must exist in its code-behind.
xaml = (app / 'MainWindow.xaml').read_text(encoding='utf-8')
code = (app / 'MainWindow.xaml.cs').read_text(encoding='utf-8')
handlers = set(re.findall(r'\b(?:Click|TextChanged|Loaded|SelectionChanged)="([A-Za-z_][A-Za-z0-9_]*)"', xaml))
missing = sorted(name for name in handlers if not re.search(r'\b' + re.escape(name) + r'\s*\(', code))
assert not missing, f'Missing WPF event handlers: {missing}'

# Validate every project reference points to an existing project file.
for project in root.rglob('*.csproj'):
    tree = ET.parse(project)
    for node in tree.findall('.//ProjectReference'):
        target = (project.parent / node.attrib['Include'].replace('\\', '/')).resolve()
        assert target.is_file(), f'Missing project reference: {project} -> {target}'

# Ensure the installer includes the published executable and workflow artifact path agrees.
iss = (root / 'installer' / 'IrgizbayevLaw.iss').read_text(encoding='utf-8')
workflow = (root / '.github' / 'workflows' / 'build.yml').read_text(encoding='utf-8')
assert 'IrgizbayevLaw.App.exe' in iss
assert 'installer/output/IrgizbayevLaw_Setup.exe' in workflow
assert 'dotnet build IrgizbayevLaw.sln' in workflow
assert 'dotnet test IrgizbayevLaw.sln' in workflow

print(f'project_structure: ok; XAML files: {len(list(app.glob("*.xaml")))}; WPF handlers: {len(handlers)}; project references: valid')
