using IrgizbayevLaw.Core.Entities;
using IrgizbayevLaw.Infrastructure.Database;
using Microsoft.EntityFrameworkCore;

namespace IrgizbayevLaw.Services.Clients;

public sealed record ClientDraft(
    string FullName,
    string? Iin = null,
    string? BirthDate = null,
    string? Address = null,
    string? Notes = null,
    IReadOnlyCollection<ClientContactDraft>? Contacts = null);

public sealed record ClientContactDraft(string ContactType, string ContactValue, bool IsPrimary = false);

public sealed record PossibleClientMatch(long ClientId, string FullName, string? Iin, string? BirthDate);

public sealed class DuplicateClientException(IReadOnlyList<PossibleClientMatch> matches)
    : InvalidOperationException("Обнаружены возможные совпадения клиента.")
{
    public IReadOnlyList<PossibleClientMatch> Matches { get; } = matches;
}

/// <summary>Application service for client creation, editing, search and archival.</summary>
public sealed class ClientService(PracticeDbContext db)
{
    public async Task<IReadOnlyList<Client>> SearchAsync(string query, int take = 100,
        CancellationToken cancellationToken = default)
    {
        var normalized = query?.Trim() ?? string.Empty;
        if (normalized.Length == 0) return Array.Empty<Client>();
        take = Math.Clamp(take, 1, 500);

        // SQLite's default case folding only handles ASCII. Filter the local client
        // registry in .NET so Cyrillic names work regardless of letter case.
        var clients = await db.Clients.AsNoTracking().Include(x => x.Contacts)
            .OrderBy(x => x.FullName)
            .ToListAsync(cancellationToken);

        return clients.Where(x =>
                ContainsIgnoreCase(x.FullName, normalized) ||
                ContainsIgnoreCase(x.Iin, normalized) ||
                x.Contacts.Any(c => ContainsIgnoreCase(c.ContactValue, normalized)))
            .Take(take)
            .ToList();
    }

    public async Task<Client> GetAsync(long clientId, CancellationToken cancellationToken = default)
    {
        return await db.Clients
            .Include(x => x.Contacts)
            .SingleOrDefaultAsync(x => x.ClientId == clientId, cancellationToken)
            ?? throw new KeyNotFoundException($"Клиент с идентификатором {clientId} не найден.");
    }

    public async Task<Client> CreateAsync(ClientDraft draft, bool confirmDifferentPerson = false,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(draft);
        var input = new ClientInput(draft.FullName, draft.Iin, draft.BirthDate, draft.Address);
        var issues = ClientInputValidator.Validate(input);
        if (issues.Count > 0)
            throw new ArgumentException(string.Join(Environment.NewLine, issues.Select(x => x.Message)));

        var fullName = draft.FullName.Trim();
        var iin = string.IsNullOrWhiteSpace(draft.Iin) ? null : draft.Iin.Trim();
        var birthDate = string.IsNullOrWhiteSpace(draft.BirthDate) ? null : draft.BirthDate.Trim();

        var matchesQuery = db.Clients.AsNoTracking().Where(x => !x.IsArchived);
        List<Client> matches;
        if (iin is not null)
        {
            matches = await matchesQuery.Where(x => x.Iin == iin).ToListAsync(cancellationToken);
        }
        else
        {
            matches = await matchesQuery.Where(x => x.FullName == fullName &&
                (birthDate == null || x.BirthDate == birthDate)).ToListAsync(cancellationToken);
        }

        if (matches.Count > 0 && !confirmDifferentPerson)
            throw new DuplicateClientException(matches.Select(x =>
                new PossibleClientMatch(x.ClientId, x.FullName, x.Iin, x.BirthDate)).ToArray());

        var now = DateTimeOffset.UtcNow.ToString("O");
        var client = new Client
        {
            FullName = fullName,
            Iin = iin,
            BirthDate = birthDate,
            Address = Normalize(draft.Address),
            Notes = Normalize(draft.Notes),
            CreatedAt = now,
            UpdatedAt = now
        };

        foreach (var contact in draft.Contacts ?? Array.Empty<ClientContactDraft>())
        {
            if (string.IsNullOrWhiteSpace(contact.ContactType) || string.IsNullOrWhiteSpace(contact.ContactValue))
                throw new ArgumentException("Тип и значение контакта обязательны.");
            client.Contacts.Add(new ClientContact
            {
                ContactType = contact.ContactType.Trim(),
                ContactValue = contact.ContactValue.Trim(),
                IsPrimary = contact.IsPrimary
            });
        }

        db.Clients.Add(client);
        await db.SaveChangesAsync(cancellationToken);
        return client;
    }

    public async Task UpdateAsync(long clientId, ClientDraft draft,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(draft);
        var issues = ClientInputValidator.Validate(
            new ClientInput(draft.FullName, draft.Iin, draft.BirthDate, draft.Address));
        if (issues.Count > 0)
            throw new ArgumentException(string.Join(Environment.NewLine, issues.Select(x => x.Message)));

        var client = await db.Clients.Include(x => x.Contacts)
            .SingleOrDefaultAsync(x => x.ClientId == clientId, cancellationToken)
            ?? throw new KeyNotFoundException($"Клиент с идентификатором {clientId} не найден.");

        var iin = string.IsNullOrWhiteSpace(draft.Iin) ? null : draft.Iin.Trim();
        if (iin is not null && await db.Clients.AnyAsync(x => x.ClientId != clientId && x.Iin == iin,
                cancellationToken))
            throw new InvalidOperationException("Этот ИИН уже указан в другой карточке клиента.");

        client.FullName = draft.FullName.Trim();
        client.Iin = iin;
        client.BirthDate = Normalize(draft.BirthDate);
        client.Address = Normalize(draft.Address);
        client.Notes = Normalize(draft.Notes);
        client.UpdatedAt = DateTimeOffset.UtcNow.ToString("O");

        db.ClientContacts.RemoveRange(client.Contacts);
        client.Contacts.Clear();
        foreach (var contact in draft.Contacts ?? Array.Empty<ClientContactDraft>())
        {
            if (string.IsNullOrWhiteSpace(contact.ContactType) || string.IsNullOrWhiteSpace(contact.ContactValue))
                throw new ArgumentException("Тип и значение контакта обязательны.");
            client.Contacts.Add(new ClientContact
            {
                ClientId = clientId,
                ContactType = contact.ContactType.Trim(),
                ContactValue = contact.ContactValue.Trim(),
                IsPrimary = contact.IsPrimary
            });
        }

        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task ArchiveAsync(long clientId, CancellationToken cancellationToken = default)
    {
        var client = await db.Clients.SingleOrDefaultAsync(x => x.ClientId == clientId, cancellationToken)
            ?? throw new KeyNotFoundException($"Клиент с идентификатором {clientId} не найден.");
        client.IsArchived = true;
        client.UpdatedAt = DateTimeOffset.UtcNow.ToString("O");
        await db.SaveChangesAsync(cancellationToken);
    }

    private static bool ContainsIgnoreCase(string? value, string query) =>
        value?.Contains(query, StringComparison.OrdinalIgnoreCase) == true;

    private static string? Normalize(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
