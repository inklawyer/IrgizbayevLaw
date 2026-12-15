using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace IrgizbayevLaw.Services.Backup;

public sealed record BackupManifest(
    int FormatVersion,
    DateTimeOffset CreatedAt,
    string DatabaseFile,
    string DocumentsFolder,
    string DatabaseSha256,
    long DocumentFileCount,
    long DocumentBytes);

public sealed record BackupResult(string ArchivePath, DateTimeOffset CreatedAt, long DocumentFileCount, long DocumentBytes);
public sealed record RestorePreview(DateTimeOffset CreatedAt, long DocumentFileCount, long DocumentBytes, string DatabaseSha256);

/// <summary>Creates and restores a single portable archive containing a consistent SQLite snapshot and managed documents.</summary>
public sealed class BackupService(string databasePath, string documentsRoot)
{
    private const string ManifestName = "backup-manifest.json";
    private const string DatabaseName = "practice.sqlite";
    private const string DocumentsFolderName = "documents";
    private readonly string _databasePath = Path.GetFullPath(databasePath);
    private readonly string _documentsRoot = Path.GetFullPath(documentsRoot);

    public async Task<BackupResult> CreateAsync(string archivePath, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(archivePath);
        if (!File.Exists(_databasePath)) throw new FileNotFoundException("Файл базы данных не найден.", _databasePath);
        var destination = Path.GetFullPath(archivePath);
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        var work = Path.Combine(Path.GetTempPath(), "IrgizbayevLaw_Backup_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        var temporaryArchive = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            var snapshotPath = Path.Combine(work, DatabaseName);
            await CreateSqliteSnapshotAsync(_databasePath, snapshotPath, cancellationToken);
            await ValidateDatabaseAsync(snapshotPath, cancellationToken);

            var documentTarget = Path.Combine(work, DocumentsFolderName);
            long fileCount = 0, bytes = 0;
            if (Directory.Exists(_documentsRoot))
            {
                CopyDirectory(_documentsRoot, documentTarget, ref fileCount, ref bytes);
            }
            else Directory.CreateDirectory(documentTarget);

            var manifest = new BackupManifest(1, DateTimeOffset.UtcNow, DatabaseName, DocumentsFolderName,
                await Sha256Async(snapshotPath, cancellationToken), fileCount, bytes);
            await File.WriteAllTextAsync(Path.Combine(work, ManifestName), JsonSerializer.Serialize(manifest, JsonOptions), cancellationToken);

            if (File.Exists(temporaryArchive)) File.Delete(temporaryArchive);
            ZipFile.CreateFromDirectory(work, temporaryArchive, CompressionLevel.Optimal, false);
            if (File.Exists(destination)) File.Delete(destination);
            File.Move(temporaryArchive, destination);
            return new BackupResult(destination, manifest.CreatedAt, fileCount, bytes);
        }
        finally
        {
            try { if (File.Exists(temporaryArchive)) File.Delete(temporaryArchive); } catch { }
            try { if (Directory.Exists(work)) Directory.Delete(work, true); } catch { }
        }
    }

    public async Task<RestorePreview> InspectAsync(string archivePath, CancellationToken cancellationToken = default)
    {
        var manifest = await ReadAndValidateArchiveAsync(archivePath, cancellationToken);
        return new RestorePreview(manifest.CreatedAt, manifest.DocumentFileCount, manifest.DocumentBytes, manifest.DatabaseSha256);
    }

    /// <summary>Restore replaces the current database and managed document directory. The application must be closed.</summary>
    public async Task RestoreAsync(string archivePath, CancellationToken cancellationToken = default)
    {
        var source = Path.GetFullPath(archivePath);
        var manifest = await ReadAndValidateArchiveAsync(source, cancellationToken);
        var parent = Path.GetDirectoryName(_databasePath)!;
        Directory.CreateDirectory(parent);
        Directory.CreateDirectory(Path.GetDirectoryName(_documentsRoot)!);
        var stage = Path.Combine(parent, ".restore-stage-" + Guid.NewGuid().ToString("N"));
        var oldDatabase = _databasePath + ".restore-old-" + Guid.NewGuid().ToString("N");
        var oldDocuments = _documentsRoot + ".restore-old-" + Guid.NewGuid().ToString("N");
        Directory.CreateDirectory(stage);
        var databaseInstalled = false;
        var documentsInstalled = false;
        try
        {
            ZipFile.ExtractToDirectory(source, stage, false);
            var stagedDb = Path.Combine(stage, DatabaseName);
            var stagedDocs = Path.Combine(stage, DocumentsFolderName);
            if (!File.Exists(stagedDb) || !Directory.Exists(stagedDocs)) throw new InvalidDataException("В архиве отсутствует база или папка документов.");
            if (!string.Equals(await Sha256Async(stagedDb, cancellationToken), manifest.DatabaseSha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Контрольная сумма базы данных не совпадает с манифестом.");
            await ValidateDatabaseAsync(stagedDb, cancellationToken);
            var (restoredCount, restoredBytes) = CountFiles(stagedDocs);
            if (restoredCount != manifest.DocumentFileCount || restoredBytes != manifest.DocumentBytes)
                throw new InvalidDataException("Количество или общий размер файлов документов не совпадает с манифестом.");

            if (File.Exists(_databasePath)) File.Move(_databasePath, oldDatabase);
            if (Directory.Exists(_documentsRoot)) Directory.Move(_documentsRoot, oldDocuments);
            File.Move(stagedDb, _databasePath);
            databaseInstalled = true;
            Directory.Move(stagedDocs, _documentsRoot);
            documentsInstalled = true;

            TryDeleteFile(oldDatabase);
            TryDeleteDirectory(oldDocuments);
        }
        catch
        {
            if (documentsInstalled) TryDeleteDirectory(_documentsRoot);
            if (Directory.Exists(oldDocuments)) Directory.Move(oldDocuments, _documentsRoot);
            if (databaseInstalled) TryDeleteFile(_databasePath);
            if (File.Exists(oldDatabase)) File.Move(oldDatabase, _databasePath);
            throw;
        }
        finally { TryDeleteDirectory(stage); }
    }

    private static async Task<BackupManifest> ReadAndValidateArchiveAsync(string archivePath, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(archivePath);
        var full = Path.GetFullPath(archivePath);
        if (!File.Exists(full)) throw new FileNotFoundException("Резервная копия не найдена.", full);
        using var zip = ZipFile.OpenRead(full);
        foreach (var entry in zip.Entries)
        {
            var normalized = entry.FullName.Replace('\\', '/');
            if (normalized.StartsWith('/') || normalized.Split('/').Any(x => x == "..") || Path.IsPathRooted(normalized))
                throw new InvalidDataException("Архив содержит недопустимый путь.");
        }
        var manifestEntry = zip.GetEntry(ManifestName) ?? throw new InvalidDataException("В архиве отсутствует манифест.");
        await using var stream = manifestEntry.Open();
        var manifest = await JsonSerializer.DeserializeAsync<BackupManifest>(stream, JsonOptions, ct)
            ?? throw new InvalidDataException("Манифест резервной копии поврежден.");
        if (manifest.FormatVersion != 1 || manifest.DatabaseFile != DatabaseName || manifest.DocumentsFolder != DocumentsFolderName)
            throw new InvalidDataException("Версия или структура резервной копии не поддерживается.");
        if (zip.GetEntry(DatabaseName) is null || !zip.Entries.Any(x => x.FullName.StartsWith(DocumentsFolderName + "/", StringComparison.Ordinal)))
            throw new InvalidDataException("В архиве отсутствуют обязательные данные.");
        return manifest;
    }

    private static async Task CreateSqliteSnapshotAsync(string sourcePath, string targetPath, CancellationToken ct)
    {
        var source = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = sourcePath, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
        var target = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = targetPath, Mode = SqliteOpenMode.ReadWriteCreate, Pooling = false }.ToString());
        await using (source)
        await using (target)
        {
            await source.OpenAsync(ct);
            await target.OpenAsync(ct);
            source.BackupDatabase(target);
        }
    }

    private static async Task ValidateDatabaseAsync(string path, CancellationToken ct)
    {
        await using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadOnly, ForeignKeys = true, Pooling = false }.ToString());
        await connection.OpenAsync(ct);
        await using (var integrity = connection.CreateCommand())
        {
            integrity.CommandText = "PRAGMA integrity_check;";
            var result = (string?)await integrity.ExecuteScalarAsync(ct);
            if (!string.Equals(result, "ok", StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Проверка целостности базы не пройдена: " + result);
        }
        await using (var fk = connection.CreateCommand())
        {
            fk.CommandText = "PRAGMA foreign_key_check;";
            await using var reader = await fk.ExecuteReaderAsync(ct);
            if (await reader.ReadAsync(ct)) throw new InvalidDataException("В базе обнаружены нарушения внешних ключей.");
        }
    }

    private static void CopyDirectory(string source, string target, ref long count, ref long bytes)
    {
        Directory.CreateDirectory(target);
        foreach (var file in Directory.EnumerateFiles(source))
        {
            var destination = Path.Combine(target, Path.GetFileName(file));
            File.Copy(file, destination, false);
            var info = new FileInfo(file); count++; bytes += info.Length;
        }
        foreach (var directory in Directory.EnumerateDirectories(source))
            CopyDirectory(directory, Path.Combine(target, Path.GetFileName(directory)), ref count, ref bytes);
    }

    private static (long Count, long Bytes) CountFiles(string root)
    {
        long count = 0, bytes = 0;
        foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
        {
            count++;
            bytes += new FileInfo(file).Length;
        }
        return (count, bytes);
    }

    private static async Task<string> Sha256Async(string path, CancellationToken ct)
    {
        await using var stream = File.OpenRead(path);
        var hash = await SHA256.HashDataAsync(stream, ct);
        return Convert.ToHexString(hash);
    }

    private static void TryDeleteFile(string path) { try { if (File.Exists(path)) File.Delete(path); } catch { } }
    private static void TryDeleteDirectory(string path) { try { if (Directory.Exists(path)) Directory.Delete(path, true); } catch { } }
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
}
