using IrgizbayevLaw.Core.Entities;
using IrgizbayevLaw.Infrastructure.Database;
using Microsoft.EntityFrameworkCore;

namespace IrgizbayevLaw.Services.Cases;

public sealed record CaseDraft(long ClientId, string CategoryCode, string Title,
    int? Year = null, string? CourtName = null, string ContractStatus = "None", long ServicePrice = 0);

/// <summary>Creates and searches court matters. Sequence numbers are allocated transactionally.</summary>
public sealed class CaseService(PracticeDbContext db)
{
    private static readonly HashSet<string> Categories = ["УД", "ГД", "АД", "ИС"];

    public async Task<LegalCase> CreateAsync(CaseDraft draft, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(draft);
        var category = draft.CategoryCode?.Trim().ToUpperInvariant() ?? string.Empty;
        if (!Categories.Contains(category)) throw new ArgumentException("Недопустимое направление судебного дела.");
        if (string.IsNullOrWhiteSpace(draft.Title)) throw new ArgumentException("Укажите наименование дела.");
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
            VALUES ('Case', {year}, {category}, 0)
            ON CONFLICT(CounterType, Year, CategoryCode) DO NOTHING;", cancellationToken);
        await db.Database.ExecuteSqlInterpolatedAsync($@"
            UPDATE SequenceCounters SET LastValue = LastValue + 1
            WHERE CounterType = 'Case' AND Year = {year} AND CategoryCode = {category};", cancellationToken);
        var sequence = await db.Database.SqlQueryRaw<int>(
            "SELECT LastValue AS Value FROM SequenceCounters WHERE CounterType='Case' AND Year={0} AND CategoryCode={1}",
            year, category).SingleAsync(cancellationToken);

        var now = DateTimeOffset.UtcNow.ToString("O");
        var item = new LegalCase
        {
            Year = year, CategoryCode = category, SequenceNo = sequence,
            CaseNumber = $"{year}-{category}-{sequence:000}", ClientId = draft.ClientId,
            Title = draft.Title.Trim(), CourtName = Clean(draft.CourtName),
            ContractStatus = draft.ContractStatus, ServicePrice = draft.ServicePrice,
            CreatedAt = now, UpdatedAt = now
        };
        db.Cases.Add(item);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return item;
    }

    public async Task<List<LegalCase>> SearchAsync(string? query, int take = 1000,
        CancellationToken cancellationToken = default, int? year = null)
    {
        take = Math.Clamp(take, 1, 5000);
        var items = await db.Cases.AsNoTracking().Include(x => x.Client)
            .Where(x => !x.IsVoided && (!year.HasValue || x.Year == year.Value))
            .OrderByDescending(x => x.Year).ThenByDescending(x => x.SequenceNo)
            .ToListAsync(cancellationToken);

        var term = query?.Trim();
        if (string.IsNullOrEmpty(term)) return items.Take(take).ToList();

        return items.Where(x =>
                ContainsIgnoreCase(x.CaseNumber, term) ||
                ContainsIgnoreCase(x.Title, term) ||
                ContainsIgnoreCase(x.Client?.FullName, term))
            .Take(take)
            .ToList();
    }

    public async Task UpdateDetailsAsync(long caseId, string title, string? courtName, string contractStatus, long servicePrice, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(title)) throw new ArgumentException("Укажите наименование дела.");
        if (servicePrice < 0) throw new ArgumentOutOfRangeException(nameof(servicePrice));
        if (!new[] { "None", "Planned", "Signed" }.Contains(contractStatus))
            throw new ArgumentException("Недопустимый статус договора.");
        var item = await db.Cases.SingleOrDefaultAsync(x => x.CaseId == caseId && !x.IsVoided, cancellationToken)
            ?? throw new KeyNotFoundException("Судебное дело не найдено или аннулировано.");
        item.Title = title.Trim();
        item.CourtName = Clean(courtName);
        item.ContractStatus = contractStatus;
        item.ServicePrice = servicePrice;
        item.UpdatedAt = DateTimeOffset.UtcNow.ToString("O");
        await db.SaveChangesAsync(cancellationToken);
    }

    public Task<List<LegalCase>> GetByClientAsync(long clientId, CancellationToken cancellationToken = default) =>
        db.Cases.AsNoTracking().Where(x => x.ClientId == clientId && !x.IsVoided)
            .OrderByDescending(x => x.Year).ThenBy(x => x.CaseNumber).ToListAsync(cancellationToken);

    public async Task VoidAsync(long caseId, CancellationToken cancellationToken = default)
    {
        var item = await db.Cases.SingleOrDefaultAsync(x => x.CaseId == caseId, cancellationToken)
            ?? throw new KeyNotFoundException("Судебное дело не найдено.");
        if (item.IsVoided) return;
        item.IsVoided = true;
        item.UpdatedAt = DateTimeOffset.UtcNow.ToString("O");
        await db.SaveChangesAsync(cancellationToken);
    }

    private static bool ContainsIgnoreCase(string? value, string query) =>
        value?.Contains(query, StringComparison.OrdinalIgnoreCase) == true;

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
