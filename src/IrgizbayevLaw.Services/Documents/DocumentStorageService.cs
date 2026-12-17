using System.Security.Cryptography;
using Microsoft.Data.Sqlite;

namespace IrgizbayevLaw.Services.Documents;

public sealed record DocumentRegistrationDraft(
    string Direction,
    DateOnly? RegistrationDate = null,
    DateOnly? DocumentDate = null,
    int? DocumentTypeId = null,
    string? SenderRecipient = null,
    int? DeliveryMethodId = null,
    string? Notes = null);

public sealed record StoredDocument(
    long DocumentId,
    string OriginalFileName,
    string StorageRelativePath,
    long FileSize,
    string Sha256,
    DateTimeOffset CreatedAt);

public sealed record RegisteredDocument(
    long RegistrationId,
    long DocumentId,
    string RegistrationNumber,
    string Direction,
    int SequenceNo);

public sealed record DocumentArchiveItem(long DocumentId, string OriginalFileName, string StorageRelativePath,
    long FileSize, string Sha256, string CreatedAt, string LinkedTo);

/// <summary>
/// Stores each physical file once. Registrations are independent per case/assignment,
/// so one file can receive different registration numbers in several matters.
/// </summary>
public sealed class DocumentStorageService(string connectionString, string storageRoot)
{
    private static readonly HashSet<string> AllowedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".pdf", ".doc", ".docx", ".rtf", ".odt", ".xls", ".xlsx", ".jpg", ".jpeg", ".png", ".tif", ".tiff"
    };

    private readonly string _storageRoot = Path.GetFullPath(storageRoot);

    public async Task<StoredDocument> AddAsync(
        string sourceFilePath,
        long? clientId = null,
        long? caseId = null,
        long? assignmentId = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceFilePath);
        if (!File.Exists(sourceFilePath)) throw new FileNotFoundException("Исходный документ не найден.", sourceFilePath);
        if ((caseId.HasValue ? 1 : 0) + (assignmentId.HasValue ? 1 : 0) > 1)
            throw new ArgumentException("Документ можно сразу связать только с одним делом или поручением.");

        var originalName = Path.GetFileName(sourceFilePath);
        var extension = Path.GetExtension(originalName);
        if (!AllowedExtensions.Contains(extension))
            throw new InvalidOperationException("Этот формат файла пока не поддерживается для хранения в архиве.");

        await using var connection = new SqliteConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        if (caseId.HasValue)
            clientId = await GetTargetClientAsync(connection, "Cases", "CaseId", caseId.Value, cancellationToken);
        else if (assignmentId.HasValue)
            clientId = await GetTargetClientAsync(connection, "Assignments", "AssignmentId", assignmentId.Value, cancellationToken);
        else if (clientId.HasValue)
            await EnsureExistsAsync(connection, "Clients", "ClientId", clientId.Value, cancellationToken);

        var documentFolder = Path.Combine(_storageRoot, DateTime.UtcNow.ToString("yyyy"), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(documentFolder);
        var destination = Path.Combine(documentFolder, originalName);
        await using (var input = new FileStream(sourceFilePath, FileMode.Open, FileAccess.Read, FileShare.Read,
                         81920, FileOptions.Asynchronous | FileOptions.SequentialScan))
        await using (var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                         81920, FileOptions.Asynchronous | FileOptions.SequentialScan))
        {
            await input.CopyToAsync(output, cancellationToken);
            await output.FlushAsync(cancellationToken);
        }

        try
        {
            var info = new FileInfo(destination);
            var hash = await ComputeSha256Async(destination, cancellationToken);
            var relativePath = Path.GetRelativePath(_storageRoot, destination).Replace(Path.DirectorySeparatorChar, '/');
            var now = DateTimeOffset.UtcNow.ToString("O");
            await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
            await using (var command = connection.CreateCommand())
            {
                command.Transaction = (SqliteTransaction)transaction;
                command.CommandText = @"INSERT INTO Documents(ClientId, OriginalFileName, StorageRelativePath, MimeType, FileSize, Sha256, CreatedAt)
VALUES($clientId, $name, $path, $mime, $size, $hash, $createdAt);
SELECT last_insert_rowid();";
                command.Parameters.AddWithValue("$clientId", (object?)clientId ?? DBNull.Value);
                command.Parameters.AddWithValue("$name", originalName);
                command.Parameters.AddWithValue("$path", relativePath);
                command.Parameters.AddWithValue("$mime", GetMimeType(extension));
                command.Parameters.AddWithValue("$size", info.Length);
                command.Parameters.AddWithValue("$hash", hash);
                command.Parameters.AddWithValue("$createdAt", now);
                var id = Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken));

                if (caseId.HasValue || assignmentId.HasValue || clientId.HasValue)
                {
                    await using var link = connection.CreateCommand();
                    link.Transaction = (SqliteTransaction)transaction;
                    link.CommandText = @"INSERT INTO DocumentLinks(DocumentId, ClientId, CaseId, AssignmentId)
VALUES($documentId, $clientId, $caseId, $assignmentId);";
                    link.Parameters.AddWithValue("$documentId", id);
                    link.Parameters.AddWithValue("$clientId", caseId.HasValue || assignmentId.HasValue ? DBNull.Value : (object?)clientId ?? DBNull.Value);
                    link.Parameters.AddWithValue("$caseId", (object?)caseId ?? DBNull.Value);
                    link.Parameters.AddWithValue("$assignmentId", (object?)assignmentId ?? DBNull.Value);
                    await link.ExecuteNonQueryAsync(cancellationToken);
                }

                await transaction.CommitAsync(cancellationToken);
                return new StoredDocument(id, originalName, relativePath, info.Length, hash, DateTimeOffset.Parse(now));
            }
        }
        catch
        {
            try { File.Delete(destination); Directory.Delete(documentFolder, false); } catch { /* retain original exception */ }
            throw;
        }
    }

    public async Task<RegisteredDocument> RegisterAsync(
        long documentId,
        long? caseId,
        long? assignmentId,
        DocumentRegistrationDraft draft,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(draft);
        if ((caseId.HasValue ? 1 : 0) + (assignmentId.HasValue ? 1 : 0) != 1)
            throw new ArgumentException("Регистрацию необходимо связать ровно с одним делом или поручением.");
        if (draft.Direction is not ("Incoming" or "Outgoing" or "Other"))
            throw new ArgumentException("Направление документа должно быть Incoming, Outgoing или Other.");

        await using var connection = new SqliteConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        var target = caseId.HasValue
            ? await GetCaseNumberAsync(connection, (SqliteTransaction)transaction, caseId.Value, cancellationToken)
            : await GetAssignmentNumberAsync(connection, (SqliteTransaction)transaction, assignmentId!.Value, cancellationToken);
        if (target.ClientId != await GetDocumentClientAsync(connection, (SqliteTransaction)transaction, documentId, cancellationToken))
            throw new InvalidOperationException("Документ и выбранное дело/поручение относятся к разным клиентам.");

        var sequenceSql = caseId.HasValue
            ? "SELECT COALESCE(MAX(SequenceNo),0)+1 FROM DocumentRegistrations WHERE CaseId=$targetId;"
            : "SELECT COALESCE(MAX(SequenceNo),0)+1 FROM DocumentRegistrations WHERE AssignmentId=$targetId;";
        int sequence;
        await using (var seq = connection.CreateCommand())
        {
            seq.Transaction = (SqliteTransaction)transaction;
            seq.CommandText = sequenceSql;
            seq.Parameters.AddWithValue("$targetId", caseId ?? assignmentId!.Value);
            sequence = Convert.ToInt32(await seq.ExecuteScalarAsync(cancellationToken));
        }

        var number = $"{target.Number}-{sequence:000}";
        var registrationDate = (draft.RegistrationDate ?? DateOnly.FromDateTime(DateTime.Today)).ToString("yyyy-MM-dd");
        await using var insert = connection.CreateCommand();
        insert.Transaction = (SqliteTransaction)transaction;
        insert.CommandText = @"INSERT INTO DocumentRegistrations(DocumentId, CaseId, AssignmentId, RegistrationNumber, Direction,
RegistrationDate, DocumentDate, DocumentTypeId, SenderRecipient, DeliveryMethodId, Notes, SequenceNo)
VALUES($documentId, $caseId, $assignmentId, $number, $direction, $registrationDate, $documentDate,
$typeId, $senderRecipient, $methodId, $notes, $sequence);
SELECT last_insert_rowid();";
        insert.Parameters.AddWithValue("$documentId", documentId);
        insert.Parameters.AddWithValue("$caseId", (object?)caseId ?? DBNull.Value);
        insert.Parameters.AddWithValue("$assignmentId", (object?)assignmentId ?? DBNull.Value);
        insert.Parameters.AddWithValue("$number", number);
        insert.Parameters.AddWithValue("$direction", draft.Direction);
        insert.Parameters.AddWithValue("$registrationDate", registrationDate);
        insert.Parameters.AddWithValue("$documentDate", (object?)draft.DocumentDate?.ToString("yyyy-MM-dd") ?? DBNull.Value);
        insert.Parameters.AddWithValue("$typeId", (object?)draft.DocumentTypeId ?? DBNull.Value);
        insert.Parameters.AddWithValue("$senderRecipient", (object?)Clean(draft.SenderRecipient) ?? DBNull.Value);
        insert.Parameters.AddWithValue("$methodId", (object?)draft.DeliveryMethodId ?? DBNull.Value);
        insert.Parameters.AddWithValue("$notes", (object?)Clean(draft.Notes) ?? DBNull.Value);
        insert.Parameters.AddWithValue("$sequence", sequence);
        var registrationId = Convert.ToInt64(await insert.ExecuteScalarAsync(cancellationToken));

        await using (var link = connection.CreateCommand())
        {
            link.Transaction = (SqliteTransaction)transaction;
            link.CommandText = caseId.HasValue
                ? "INSERT INTO DocumentLinks(DocumentId, CaseId) SELECT $documentId, $targetId WHERE NOT EXISTS(SELECT 1 FROM DocumentLinks WHERE DocumentId=$documentId AND CaseId=$targetId);"
                : "INSERT INTO DocumentLinks(DocumentId, AssignmentId) SELECT $documentId, $targetId WHERE NOT EXISTS(SELECT 1 FROM DocumentLinks WHERE DocumentId=$documentId AND AssignmentId=$targetId);";
            link.Parameters.AddWithValue("$documentId", documentId);
            link.Parameters.AddWithValue("$targetId", caseId ?? assignmentId!.Value);
            await link.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return new RegisteredDocument(registrationId, documentId, number, draft.Direction, sequence);
    }

    public async Task<IReadOnlyList<RegisteredDocument>> GetRegistrationsAsync(long documentId,
        CancellationToken cancellationToken = default)
    {
        await using var connection = new SqliteConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = @"SELECT RegistrationId, DocumentId, RegistrationNumber, Direction, SequenceNo
FROM DocumentRegistrations WHERE DocumentId=$id ORDER BY RegistrationId;";
        command.Parameters.AddWithValue("$id", documentId);
        var result = new List<RegisteredDocument>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
            result.Add(new RegisteredDocument(reader.GetInt64(0), reader.GetInt64(1), reader.GetString(2),
                reader.GetString(3), reader.GetInt32(4)));
        return result;
    }

    public async Task<IReadOnlyList<DocumentArchiveItem>> SearchAsync(string? query = null, int take = 500,
        CancellationToken cancellationToken = default, int? year = null)
    {
        take = Math.Clamp(take, 1, 5000);
        await using var connection = new SqliteConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = @"SELECT d.DocumentId, d.OriginalFileName, d.StorageRelativePath, d.FileSize,
       COALESCE(d.Sha256,''), d.CreatedAt,
       COALESCE(
         (SELECT c.FullName FROM DocumentLinks l JOIN Clients c ON c.ClientId=l.ClientId WHERE l.DocumentId=d.DocumentId LIMIT 1),
         (SELECT ca.CaseNumber FROM DocumentLinks l JOIN Cases ca ON ca.CaseId=l.CaseId WHERE l.DocumentId=d.DocumentId LIMIT 1),
         (SELECT a.AssignmentNumber FROM DocumentLinks l JOIN Assignments a ON a.AssignmentId=l.AssignmentId WHERE l.DocumentId=d.DocumentId LIMIT 1),
         'Без связи')
FROM Documents d WHERE d.IsVoided=0
 AND ($year IS NULL
   OR EXISTS (SELECT 1 FROM DocumentLinks l JOIN Cases ca ON ca.CaseId=l.CaseId WHERE l.DocumentId=d.DocumentId AND ca.Year=$year)
   OR EXISTS (SELECT 1 FROM DocumentLinks l JOIN Assignments a ON a.AssignmentId=l.AssignmentId WHERE l.DocumentId=d.DocumentId AND a.Year=$year)
   OR (NOT EXISTS (SELECT 1 FROM DocumentLinks l WHERE l.DocumentId=d.DocumentId AND (l.CaseId IS NOT NULL OR l.AssignmentId IS NOT NULL))
       AND substr(d.CreatedAt,1,4)=CAST($year AS TEXT)))
ORDER BY d.CreatedAt DESC;";
        command.Parameters.AddWithValue("$year", (object?)year ?? DBNull.Value);
        var items = new List<DocumentArchiveItem>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var term = query?.Trim();
        while (await reader.ReadAsync(cancellationToken))
        {
            var item = new DocumentArchiveItem(reader.GetInt64(0), reader.GetString(1), reader.GetString(2),
                reader.GetInt64(3), reader.GetString(4), reader.GetString(5), reader.GetString(6));
            if (string.IsNullOrEmpty(term) ||
                item.OriginalFileName.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                item.LinkedTo.Contains(term, StringComparison.OrdinalIgnoreCase))
                items.Add(item);
            if (items.Count >= take) break;
        }
        return items;
    }

    public async Task<StoredDocument> GetAsync(long documentId, CancellationToken cancellationToken = default)
    {
        await using var connection = new SqliteConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = @"SELECT OriginalFileName, StorageRelativePath, FileSize, Sha256, CreatedAt
FROM Documents WHERE DocumentId=$id AND IsVoided=0;";
        command.Parameters.AddWithValue("$id", documentId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken)) throw new KeyNotFoundException("Документ не найден или аннулирован.");
        return new StoredDocument(documentId, reader.GetString(0), reader.GetString(1), reader.GetInt64(2),
            reader.IsDBNull(3) ? string.Empty : reader.GetString(3), DateTimeOffset.Parse(reader.GetString(4)));
    }

    public async Task<StoredDocument> AddVersionAsync(long documentId, string sourceFilePath, string? notes = null,
        CancellationToken cancellationToken = default)
    {
        if (!File.Exists(sourceFilePath)) throw new FileNotFoundException("Файл версии не найден.", sourceFilePath);
        var extension = Path.GetExtension(sourceFilePath);
        if (!AllowedExtensions.Contains(extension)) throw new InvalidOperationException("Этот формат файла не поддерживается.");

        await using var connection = new SqliteConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        string originalName;
        await using (var check = connection.CreateCommand())
        {
            check.Transaction = (SqliteTransaction)transaction;
            check.CommandText = "SELECT OriginalFileName FROM Documents WHERE DocumentId=$id AND IsVoided=0;";
            check.Parameters.AddWithValue("$id", documentId);
            originalName = (string?)await check.ExecuteScalarAsync(cancellationToken)
                ?? throw new KeyNotFoundException("Документ не найден или аннулирован.");
        }
        int version;
        await using (var seq = connection.CreateCommand())
        {
            seq.Transaction = (SqliteTransaction)transaction;
            seq.CommandText = "SELECT COALESCE(MAX(VersionNo),0)+1 FROM DocumentVersions WHERE DocumentId=$id;";
            seq.Parameters.AddWithValue("$id", documentId);
            version = Convert.ToInt32(await seq.ExecuteScalarAsync(cancellationToken));
        }

        var folder = Path.Combine(_storageRoot, "Versions", documentId.ToString(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var destination = Path.Combine(folder, Path.GetFileName(sourceFilePath));
        try
        {
            File.Copy(sourceFilePath, destination, false);
            var relative = Path.GetRelativePath(_storageRoot, destination).Replace(Path.DirectorySeparatorChar, '/');
            var hash = await ComputeSha256Async(destination, cancellationToken);
            await using var insert = connection.CreateCommand();
            insert.Transaction = (SqliteTransaction)transaction;
            insert.CommandText = @"INSERT INTO DocumentVersions(DocumentId, VersionNo, StorageRelativePath, Sha256, CreatedAt, Notes)
VALUES($documentId,$version,$path,$hash,$createdAt,$notes);";
            insert.Parameters.AddWithValue("$documentId", documentId);
            insert.Parameters.AddWithValue("$version", version);
            insert.Parameters.AddWithValue("$path", relative);
            insert.Parameters.AddWithValue("$hash", hash);
            insert.Parameters.AddWithValue("$createdAt", DateTimeOffset.UtcNow.ToString("O"));
            insert.Parameters.AddWithValue("$notes", (object?)Clean(notes) ?? DBNull.Value);
            await insert.ExecuteNonQueryAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            var info = new FileInfo(destination);
            return new StoredDocument(documentId, $"{originalName} (версия {version})", relative, info.Length, hash, DateTimeOffset.UtcNow);
        }
        catch
        {
            try { File.Delete(destination); Directory.Delete(folder, false); } catch { }
            throw;
        }
    }

    public string GetAbsolutePath(string relativePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(relativePath);
        var fullPath = Path.GetFullPath(Path.Combine(_storageRoot, relativePath.Replace('/', Path.DirectorySeparatorChar)));
        var rootPrefix = _storageRoot.EndsWith(Path.DirectorySeparatorChar) ? _storageRoot : _storageRoot + Path.DirectorySeparatorChar;
        if (!fullPath.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Путь документа выходит за пределы хранилища.");
        return fullPath;
    }

    private static async Task<long> GetTargetClientAsync(SqliteConnection connection, string table, string key, long id,
        CancellationToken ct)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = $"SELECT ClientId FROM {table} WHERE {key}=$id AND " + (table == "Cases" ? "IsVoided=0" : "IsVoided=0") + ";";
        command.Parameters.AddWithValue("$id", id);
        var result = await command.ExecuteScalarAsync(ct);
        return result is null or DBNull ? throw new KeyNotFoundException("Связанная запись не найдена или аннулирована.") : Convert.ToInt64(result);
    }

    private static async Task EnsureExistsAsync(SqliteConnection connection, string table, string key, long id, CancellationToken ct)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = $"SELECT 1 FROM {table} WHERE {key}=$id;";
        command.Parameters.AddWithValue("$id", id);
        if (await command.ExecuteScalarAsync(ct) is null) throw new KeyNotFoundException("Связанная запись не найдена.");
    }

    private static async Task<(string Number, long ClientId)> GetCaseNumberAsync(SqliteConnection c, SqliteTransaction t, long id, CancellationToken ct)
    {
        await using var cmd = c.CreateCommand(); cmd.Transaction = t;
        cmd.CommandText = "SELECT CaseNumber, ClientId FROM Cases WHERE CaseId=$id AND IsVoided=0;"; cmd.Parameters.AddWithValue("$id", id);
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct)) throw new KeyNotFoundException("Судебное дело не найдено или аннулировано.");
        return (reader.GetString(0), reader.GetInt64(1));
    }

    private static async Task<(string Number, long ClientId)> GetAssignmentNumberAsync(SqliteConnection c, SqliteTransaction t, long id, CancellationToken ct)
    {
        await using var cmd = c.CreateCommand(); cmd.Transaction = t;
        cmd.CommandText = "SELECT AssignmentNumber, ClientId FROM Assignments WHERE AssignmentId=$id AND IsVoided=0;"; cmd.Parameters.AddWithValue("$id", id);
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct)) throw new KeyNotFoundException("Поручение не найдено или аннулировано.");
        return (reader.GetString(0), reader.GetInt64(1));
    }

    private static async Task<long?> GetDocumentClientAsync(SqliteConnection c, SqliteTransaction t, long id, CancellationToken ct)
    {
        await using var cmd = c.CreateCommand(); cmd.Transaction = t;
        cmd.CommandText = "SELECT ClientId FROM Documents WHERE DocumentId=$id AND IsVoided=0;"; cmd.Parameters.AddWithValue("$id", id);
        var value = await cmd.ExecuteScalarAsync(ct);
        if (value is null) throw new KeyNotFoundException("Документ не найден или аннулирован.");
        return value is DBNull ? null : Convert.ToInt64(value);
    }

    private static async Task<string> ComputeSha256Async(string path, CancellationToken ct)
    {
        await using var stream = File.OpenRead(path);
        var hash = await SHA256.HashDataAsync(stream, ct);
        return Convert.ToHexString(hash);
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string GetMimeType(string extension) => extension.ToLowerInvariant() switch
    {
        ".pdf" => "application/pdf", ".doc" => "application/msword",
        ".docx" => "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
        ".rtf" => "application/rtf", ".odt" => "application/vnd.oasis.opendocument.text",
        ".xls" => "application/vnd.ms-excel",
        ".xlsx" => "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
        ".jpg" or ".jpeg" => "image/jpeg", ".png" => "image/png",
        ".tif" or ".tiff" => "image/tiff", _ => "application/octet-stream"
    };
}
