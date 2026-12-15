using IrgizbayevLaw.Core.Entities;
using IrgizbayevLaw.Infrastructure.Database;
using Microsoft.EntityFrameworkCore;

namespace IrgizbayevLaw.Services.Deadlines;

public sealed record DeadlineLinkInput(long? ClientId = null, long? CaseId = null, long? AssignmentId = null);
public sealed record DeadlineCreateRequest(string Title, string? Description, DateOnly? StartDate,
    DateOnly DueDate, DeadlineLinkInput Link, long? ResponsibleUserId = null,
    IReadOnlyList<int>? ReminderDaysBefore = null);

/// <summary>Stores user-entered deadlines and preserves every due-date change.</summary>
public sealed class DeadlineService(PracticeDbContext db)
{
    private static readonly string[] ValidStatuses = ["Pending", "InProgress", "Completed", "Overdue", "Cancelled"];

    public async Task<long> CreateAsync(DeadlineCreateRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(request.Title)) throw new ArgumentException("Укажите название срока.");
        if (request.StartDate.HasValue && request.StartDate.Value > request.DueDate)
            throw new ArgumentException("Дата начала не может быть позже конечной даты.");
        ValidateLinkShape(request.Link);
        await ValidateLinkExistsAsync(request.Link, ct);
        var reminders = (request.ReminderDaysBefore ?? [7, 3, 1, 0]).Distinct().Order().ToArray();
        if (reminders.Any(x => x < 0 || x > 365)) throw new ArgumentException("Интервал напоминания должен быть от 0 до 365 дней.");

        var deadline = new Deadline
        {
            Title = request.Title.Trim(), Description = request.Description?.Trim(),
            StartDate = request.StartDate?.ToString("yyyy-MM-dd"),
            DueDate = request.DueDate.ToString("yyyy-MM-dd"), Status = "Pending",
            ResponsibleUserId = request.ResponsibleUserId,
            ReminderSettings = System.Text.Json.JsonSerializer.Serialize(reminders),
            CreatedAt = DateTimeOffset.UtcNow.ToString("O"),
            Links = [new DeadlineLink { ClientId = request.Link.ClientId, CaseId = request.Link.CaseId, AssignmentId = request.Link.AssignmentId }]
        };
        db.Deadlines.Add(deadline);
        await db.SaveChangesAsync(ct);
        return deadline.DeadlineId;
    }

    public async Task RescheduleAsync(long deadlineId, DateOnly newDueDate, string reason, long? changedBy = null, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(reason)) throw new ArgumentException("Укажите причину переноса срока.");
        var item = await db.Deadlines.SingleOrDefaultAsync(x => x.DeadlineId == deadlineId, ct)
            ?? throw new KeyNotFoundException("Срок не найден.");
        if (item.Status is "Completed" or "Cancelled") throw new InvalidOperationException("Нельзя переносить исполненный или отмененный срок.");
        var newValue = newDueDate.ToString("yyyy-MM-dd");
        if (item.DueDate == newValue) return;
        db.DeadlineHistory.Add(new DeadlineHistory
        {
            DeadlineId = deadlineId, OldDueDate = item.DueDate, NewDueDate = newValue,
            ChangeDate = DateTimeOffset.UtcNow.ToString("O"), ChangeReason = reason.Trim(), ChangedBy = changedBy
        });
        item.DueDate = newValue;
        if (item.Status == "Overdue") item.Status = "Pending";
        await db.SaveChangesAsync(ct);
    }

    public async Task SetStatusAsync(long deadlineId, string status, CancellationToken ct = default)
    {
        if (!ValidStatuses.Contains(status, StringComparer.Ordinal)) throw new ArgumentException("Недопустимый статус срока.");
        var item = await db.Deadlines.SingleOrDefaultAsync(x => x.DeadlineId == deadlineId, ct)
            ?? throw new KeyNotFoundException("Срок не найден.");
        if (item.Status is "Completed" or "Cancelled") throw new InvalidOperationException("Закрытый срок нельзя повторно менять.");
        if (status == "Overdue" && DateOnly.ParseExact(item.DueDate, "yyyy-MM-dd") >= DateOnly.FromDateTime(DateTime.Today))
            throw new InvalidOperationException("Просроченный статус устанавливается только после конечной даты.");
        item.Status = status;
        item.CompletedAt = status == "Completed" ? DateTimeOffset.UtcNow.ToString("O") : null;
        await db.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyList<Deadline>> GetOpenAsync(DateOnly? from = null, DateOnly? to = null, CancellationToken ct = default)
    {
        var query = db.Deadlines.AsNoTracking().Include(x => x.Links)
            .Where(x => x.Status != "Completed" && x.Status != "Cancelled");
        if (from.HasValue) query = query.Where(x => string.Compare(x.DueDate, from.Value.ToString("yyyy-MM-dd")) >= 0);
        if (to.HasValue) query = query.Where(x => string.Compare(x.DueDate, to.Value.ToString("yyyy-MM-dd")) <= 0);
        return await query.OrderBy(x => x.DueDate).ThenBy(x => x.Title).ToListAsync(ct);
    }

    public async Task<IReadOnlyList<Deadline>> GetOverdueAsync(DateOnly? today = null, CancellationToken ct = default)
    {
        var date = (today ?? DateOnly.FromDateTime(DateTime.Today)).ToString("yyyy-MM-dd");
        var items = await db.Deadlines.Include(x => x.Links)
            .Where(x => x.DueDate.CompareTo(date) < 0 && (x.Status == "Pending" || x.Status == "InProgress" || x.Status == "Overdue"))
            .OrderBy(x => x.DueDate).ToListAsync(ct);
        foreach (var item in items) item.Status = "Overdue";
        if (items.Count > 0) await db.SaveChangesAsync(ct);
        return items;
    }

    public async Task<IReadOnlyList<DeadlineHistory>> GetHistoryAsync(long deadlineId, CancellationToken ct = default) =>
        await db.DeadlineHistory.AsNoTracking().Where(x => x.DeadlineId == deadlineId)
            .OrderBy(x => x.ChangeDate).ToListAsync(ct);

    private static void ValidateLinkShape(DeadlineLinkInput link)
    {
        var count = (link.ClientId.HasValue ? 1 : 0) + (link.CaseId.HasValue ? 1 : 0) + (link.AssignmentId.HasValue ? 1 : 0);
        if (count != 1) throw new ArgumentException("Срок должен быть связан ровно с одним клиентом, делом или поручением.");
    }

    private async Task ValidateLinkExistsAsync(DeadlineLinkInput link, CancellationToken ct)
    {
        var exists = link.ClientId.HasValue
            ? await db.Clients.AnyAsync(x => x.ClientId == link.ClientId.Value, ct)
            : link.CaseId.HasValue
                ? await db.Cases.AnyAsync(x => x.CaseId == link.CaseId.Value && !x.IsVoided, ct)
                : await db.Assignments.AnyAsync(x => x.AssignmentId == link.AssignmentId!.Value && !x.IsVoided, ct);
        if (!exists) throw new ArgumentException("Связанный клиент, дело или поручение не найдено либо аннулировано.");
    }
}
