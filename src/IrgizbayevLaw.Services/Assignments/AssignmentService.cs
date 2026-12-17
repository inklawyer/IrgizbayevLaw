using IrgizbayevLaw.Core.Entities;
using IrgizbayevLaw.Infrastructure.Database;
using Microsoft.EntityFrameworkCore;

namespace IrgizbayevLaw.Services.Assignments;

public sealed record AssignmentDraft(long ClientId, string Title, int? Year = null,
    long? ServiceTypeId = null, string ContractStatus = "None", long ServicePrice = 0);

/// <summary>Creates and lists standalone legal assignments.</summary>
public sealed class AssignmentService(PracticeDbContext db)
{
    public async Task<Assignment> CreateAsync(AssignmentDraft draft, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(draft);
        if (string.IsNullOrWhiteSpace(draft.Title)) throw new ArgumentException("Укажите содержание поручения.");
        if (draft.ServicePrice < 0) throw new ArgumentOutOfRangeException(nameof(draft.ServicePrice));
        if (!new[] { "None", "Planned", "Signed" }.Contains(draft.ContractStatus))
            throw new ArgumentException("Недопустимый статус договора.");
        if (!await db.Clients.AnyAsync(x => x.ClientId == draft.ClientId, cancellationToken))
            throw new KeyNotFoundException("Клиент не найден.");

        var year = draft.Year ?? DateTime.Now.Year;
        if (year is < 2000 or > 2100) throw new ArgumentOutOfRangeException(nameof(draft.Year));
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.Database.ExecuteSqlInterpolatedAsync($@"
            INSERT INTO SequenceCounters(CounterType, Year, CategoryCode, LastValue)
            VALUES ('Assignment', {year}, 'ПР', 0)
            ON CONFLICT(CounterType, Year, CategoryCode) DO NOTHING;", cancellationToken);
        await db.Database.ExecuteSqlInterpolatedAsync($@"
            UPDATE SequenceCounters SET LastValue = LastValue + 1
            WHERE CounterType = 'Assignment' AND Year = {year} AND CategoryCode = 'ПР';", cancellationToken);
        var sequence = await db.Database.SqlQueryRaw<int>(
            "SELECT LastValue AS Value FROM SequenceCounters WHERE CounterType='Assignment' AND Year={0} AND CategoryCode='ПР'",
            year).SingleAsync(cancellationToken);

        var now = DateTimeOffset.UtcNow.ToString("O");
        var item = new Assignment
        {
            Year = year, SequenceNo = sequence, AssignmentNumber = $"{year}-ПР-{sequence:000}",
            ClientId = draft.ClientId, Title = draft.Title.Trim(), ServiceTypeId = draft.ServiceTypeId,
            ContractStatus = draft.ContractStatus, ServicePrice = draft.ServicePrice,
            CreatedAt = now, UpdatedAt = now
        };
        db.Assignments.Add(item);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return item;
    }

    public async Task<List<Assignment>> SearchAsync(string? query, int take = 1000,
        CancellationToken cancellationToken = default, int? year = null)
    {
        take = Math.Clamp(take, 1, 5000);
        var items = await db.Assignments.AsNoTracking().Include(x => x.Client)
            .Where(x => !x.IsVoided && (!year.HasValue || x.Year == year.Value))
            .OrderByDescending(x => x.Year).ThenByDescending(x => x.SequenceNo)
            .ToListAsync(cancellationToken);

        var term = query?.Trim();
        if (string.IsNullOrEmpty(term)) return items.Take(take).ToList();

        return items.Where(x =>
                ContainsIgnoreCase(x.AssignmentNumber, term) ||
                ContainsIgnoreCase(x.Title, term) ||
                ContainsIgnoreCase(x.Client?.FullName, term))
            .Take(take)
            .ToList();
    }

    public async Task UpdateDetailsAsync(long assignmentId, string title, string contractStatus, long servicePrice, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(title)) throw new ArgumentException("Укажите содержание поручения.");
        if (servicePrice < 0) throw new ArgumentOutOfRangeException(nameof(servicePrice));
        if (!new[] { "None", "Planned", "Signed" }.Contains(contractStatus))
            throw new ArgumentException("Недопустимый статус договора.");
        var item = await db.Assignments.SingleOrDefaultAsync(x => x.AssignmentId == assignmentId && !x.IsVoided, cancellationToken)
            ?? throw new KeyNotFoundException("Поручение не найдено или аннулировано.");
        item.Title = title.Trim();
        item.ContractStatus = contractStatus;
        item.ServicePrice = servicePrice;
        item.UpdatedAt = DateTimeOffset.UtcNow.ToString("O");
        await db.SaveChangesAsync(cancellationToken);
    }

    public Task<List<Assignment>> GetByClientAsync(long clientId, CancellationToken cancellationToken = default) =>
        db.Assignments.AsNoTracking().Where(x => x.ClientId == clientId && !x.IsVoided)
            .OrderByDescending(x => x.Year).ThenBy(x => x.AssignmentNumber).ToListAsync(cancellationToken);

    public async Task VoidAsync(long assignmentId, CancellationToken cancellationToken = default)
    {
        var item = await db.Assignments.SingleOrDefaultAsync(x => x.AssignmentId == assignmentId, cancellationToken)
            ?? throw new KeyNotFoundException("Поручение не найдено.");
        if (item.IsVoided) return;
        item.IsVoided = true;
        item.UpdatedAt = DateTimeOffset.UtcNow.ToString("O");
        await db.SaveChangesAsync(cancellationToken);
    }

    private static bool ContainsIgnoreCase(string? value, string query) =>
        value?.Contains(query, StringComparison.OrdinalIgnoreCase) == true;
}
