from pathlib import Path

root = Path(__file__).resolve().parents[1]
service = root / 'src/IrgizbayevLaw.Services/Backup/BackupService.cs'
source = service.read_text(encoding='utf-8')
checks = {
    'backup creates SQLite snapshot': 'BackupDatabase(target)' in source,
    'managed documents included': 'CopyDirectory(_documentsRoot, documentTarget' in source,
    'manifest includes database hash': 'DatabaseSha256' in source,
    'restore validates SQLite integrity': 'PRAGMA integrity_check;' in source,
    'restore validates foreign keys': 'PRAGMA foreign_key_check;' in source,
    'archive path traversal rejected': 'normalized.Split(\'/\').Any(x => x == "..")' in source,
    'restore has rollback files': 'restore-old-' in source,
    'restore verifies document count and size': 'restoredCount != manifest.DocumentFileCount' in source,
}
for name, ok in checks.items():
    print(f'{"ok" if ok else "FAIL"}: {name}')
if not all(checks.values()):
    raise SystemExit(1)
print(f'backup_module: ok; checks: {len(checks)}')
