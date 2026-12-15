from pathlib import Path
import re
import xml.etree.ElementTree as ET

root = Path(__file__).resolve().parents[1]
schema = (root / 'src/IrgizbayevLaw.Infrastructure/Database/schema.sql').read_text(encoding='utf-8')
main_xaml = root / 'src/IrgizbayevLaw.App/MainWindow.xaml'
main_cs = root / 'src/IrgizbayevLaw.App/MainWindow.xaml.cs'
xaml_text = main_xaml.read_text(encoding='utf-8')
cs_text = main_cs.read_text(encoding='utf-8')
case_service = (root / 'src/IrgizbayevLaw.Services/Cases/CaseService.cs').read_text(encoding='utf-8')
assignment_service = (root / 'src/IrgizbayevLaw.Services/Assignments/AssignmentService.cs').read_text(encoding='utf-8')

ET.parse(main_xaml)
assert re.search(r'CREATE TABLE IF NOT EXISTS Cases\s*\(', schema)
assert re.search(r'CREATE TABLE IF NOT EXISTS Assignments\s*\(', schema)
assert "CHECK(CategoryCode IN('УД','ГД','АД','ИС'))" in schema
assert 'UNIQUE(Year,CategoryCode,SequenceNo)' in schema
assert 'UNIQUE(Year,SequenceNo)' in schema
assert "'Case'" in case_service and "'Assignment'" in assignment_service
assert 'SequenceNo' in case_service and 'SequenceNo' in assignment_service
assert 'IsVoided' in case_service and 'IsVoided' in assignment_service
for name in ['CasesPage', 'AssignmentsPage']:
    assert f'x:Name="{name}"' in xaml_text
for method in ['LoadCasesAsync', 'LoadAssignmentsAsync', 'AddCase_Click', 'AddAssignment_Click']:
    assert method in cs_text
for tag in ['Cases', 'Assignments']:
    assert f'Tag="{tag}"' in xaml_text
assert 'new CaseService(db).CreateAsync' in cs_text
assert 'new AssignmentService(db).CreateAsync' in cs_text
assert 'CaseEntryWindow' in cs_text and 'AssignmentEntryWindow' in cs_text
print('work_registers: ok; case categories: 4; numbering: annual and category-specific; assignments: annual; WPF XAML: parsed')
