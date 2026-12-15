# IRGIZBAYEV LAW

Локальное Windows-приложение для учета юридической практики.

## Технологии
- C# / WPF / .NET 10
- SQLite / Entity Framework Core
- xUnit для автоматических тестов
- GitHub Actions для сборки Windows-приложения
- Inno Setup для установочного файла

## Состав
- `src/IrgizbayevLaw.App` — интерфейс Windows.
- `src/IrgizbayevLaw.Core` — основные сущности и правила предметной области.
- `src/IrgizbayevLaw.Services` — прикладные операции.
- `src/IrgizbayevLaw.Infrastructure` — база данных и файловое хранилище.
- `tests/IrgizbayevLaw.Tests` — автоматические тесты.
- `installer` — сценарий создания установщика.

## Важно
Это начальный каркас исходного проекта, а не готовая программа. На текущем этапе интерфейс демонстрационный, модель данных неполная, а SQL-схема и финансовые операции еще не реализованы целиком. Перед использованием требуется завершить базу данных, сервисы, проверки, резервирование и приемочные тесты.

## Сборка
Сборка выполняется в Windows runner через GitHub Actions. Рабочая программа после установки не зависит от GitHub и интернета.

## Document storage service (implementation stage)

The service layer includes local file storage, SHA-256 metadata, per-matter document registration, and version storage. Files are copied into the application's managed storage directory; source files are not modified. A shared physical document can have separate registration records in multiple matters. OCR and electronic-signature validation are not part of this implementation stage.


## Financial corrections (v0.9)
Full payment and partner-transfer cancellations are recorded as separate immutable reversal records. Original ledger entries remain. Partial client refunds are not included in this increment. See IMPLEMENTATION_STATUS_v0_9.txt.

## Backup and restore (v1.1)
`BackupService` creates a portable ZIP archive containing a SQLite online-backup snapshot, the managed document store, and a manifest with a database SHA-256 hash and document counts. Restore validates the archive, SQLite integrity, foreign keys, and document inventory before replacing the current data. Restore must be performed with the application closed. The WPF workflow, scheduled backups, retention settings, and recovery wizard are not yet connected.

## WPF integration status (v1.2)
The WPF shell now connects to the local SQLite database and exposes working client and deadline registry flows: dashboard counters, client search/creation with duplicate confirmation, and deadline listing/creation linked to a client. Other menu sections are still placeholders. The application has not yet been compiled or runtime-tested in this environment because the .NET SDK is unavailable; use the Windows GitHub Actions workflow for the first real build and test run.

## v1.3 — Court cases and standalone assignments

The WPF shell now includes connected registries for court cases and standalone assignments. Both registries load from the local SQLite database, support basic filtering, and create records through their existing transactional services. Court case numbering is separated by year and case category; assignment numbering is separated by year. This increment is still source code, not a compiled Windows application. See `IMPLEMENTATION_STATUS_v1_3.txt` for validation scope and limitations.
