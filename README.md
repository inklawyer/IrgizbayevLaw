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
The WPF shell now connects to the local SQLite database and exposes working client and deadline registry flows: dashboard counters, client search/creation with duplicate confirmation, and deadline listing/creation linked to a client. Other menu sections are still placeholders. At v1.2 the application had not yet been compiled or runtime-tested. The v1.5 Windows workflow has since passed build, tests, publish and installer creation; the user confirmed first and repeat launches on Windows on 2026-12-17; client search in the new installed build and data-retention checks remain pending.

## v1.3 — Court cases and standalone assignments

The WPF shell now includes connected registries for court cases and standalone assignments. Both registries load from the local SQLite database, support basic filtering, and create records through their existing transactional services. Court case numbering is separated by year and case category; assignment numbering is separated by year. This increment was source code only when published. A later Windows build and test run passed in v1.5; the user confirmed first and repeat launches on Windows on 2026-12-17; functional scenario and data-retention checks remain pending. See `IMPLEMENTATION_STATUS_v1_3.txt` for the original scope and limitations.


## v1.5 — WPF startup reliability

The navigation style resources are declared before the controls that use them. Database initialization and window creation now have separate error dialogs that display full exception details. Client search now ignores letter case for Cyrillic and Latin text across names, IIN and contacts. Windows GitHub Actions passed schema/source validation, solution build, automated tests (including case-insensitive Cyrillic client search), self-contained publish and installer creation for this increment. The user confirmed first and repeat launches on Windows. The user confirmed lowercase client search works in the updated installation and that the fictitious client remained after closing and reopening the updated app. See `IMPLEMENTATION_STATUS_v1_5.txt`.


## v1.6 — Case and assignment search

Search in the court case and standalone assignment registries now ignores letter case for Cyrillic and Latin text in numbers, titles and client names. The Windows CI workflow passed the new SQLite-backed xUnit coverage, full solution build, win-x64 publish and installer creation. Manual search in the updated Windows installation remains to be confirmed. See `IMPLEMENTATION_STATUS_v1_6.txt`.
