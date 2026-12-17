using IrgizbayevLaw.Core.Entities;
using IrgizbayevLaw.Infrastructure.Database;
using Microsoft.EntityFrameworkCore;

namespace IrgizbayevLaw.Services.Contracts;

public sealed record ContractDraft(string? ContractNumber, DateOnly? ContractDate, long ClientId,
    string SignedBy, long? Amount, string? Notes);

public sealed class ContractService(PracticeDbContext db)
{
    public async Task<Contract> CreateAsync(ContractDraft draft, CancellationToken cancellationToken = default)
    {
        if (draft.ClientId <= 0) throw new ArgumentException("Выберите клиента.");
        if (draft.SignedBy is not ("User" or "Partner")) throw new ArgumentException("Укажите, кем заключен договор.");
        if (draft.Amount is < 0) throw new ArgumentOutOfRangeException(nameof(draft.Amount));
        if (!await db.Clients.AnyAsync(x => x.ClientId == draft.ClientId && !x.IsArchived, cancellationToken))
            throw new KeyNotFoundException("Клиент не найден или архивирован.");
        var item = new Contract
        {
            ContractNumber = Clean(draft.ContractNumber), ContractDate = draft.ContractDate?.ToString("yyyy-MM-dd"),
            ClientId = draft.ClientId, SignedBy = draft.SignedBy, Amount = draft.Amount,
            Notes = Clean(draft.Notes), Status = "Active"
        };
        db.Contracts.Add(item);
        await db.SaveChangesAsync(cancellationToken);
        return item;
    }

    public async Task<List<Contract>> SearchAsync(string? query = null, CancellationToken cancellationToken = default)
    {
        var items = await db.Contracts.AsNoTracking().Include(x => x.Client)
            .OrderByDescending(x => x.ContractDate).ThenByDescending(x => x.ContractId).ToListAsync(cancellationToken);
        var term = query?.Trim();
        if (string.IsNullOrEmpty(term)) return items;
        return items.Where(x => Contains(x.ContractNumber, term) || Contains(x.Client?.FullName, term) ||
            Contains(x.Notes, term)).ToList();
    }

    private static bool Contains(string? text, string query) =>
        text?.Contains(query, StringComparison.OrdinalIgnoreCase) == true;
    private static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
}