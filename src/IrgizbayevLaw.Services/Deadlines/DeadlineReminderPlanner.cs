using System.Text.Json;
using IrgizbayevLaw.Core.Entities;

namespace IrgizbayevLaw.Services.Deadlines;

public sealed record DeadlineReminder(long DeadlineId, string Title, DateOnly DueDate, int DaysRemaining, string? Description);

/// <summary>Determines which local reminders should be shown on application start or during a session.</summary>
public static class DeadlineReminderPlanner
{
    public static IReadOnlyList<DeadlineReminder> GetDueReminders(IEnumerable<Deadline> deadlines, DateOnly today)
    {
        var result = new List<DeadlineReminder>();
        foreach (var deadline in deadlines)
        {
            if (deadline.Status is "Completed" or "Cancelled") continue;
            if (!DateOnly.TryParseExact(deadline.DueDate, "yyyy-MM-dd", out var dueDate)) continue;
            var days = dueDate.DayNumber - today.DayNumber;
            int[] reminderDays;
            try { reminderDays = string.IsNullOrWhiteSpace(deadline.ReminderSettings) ? [7, 3, 1, 0] : JsonSerializer.Deserialize<int[]>(deadline.ReminderSettings) ?? [7, 3, 1, 0]; }
            catch (JsonException) { reminderDays = [7, 3, 1, 0]; }
            if (days <= 0 || reminderDays.Contains(days))
                result.Add(new DeadlineReminder(deadline.DeadlineId, deadline.Title, dueDate, days, deadline.Description));
        }
        return result.OrderBy(x => x.DaysRemaining).ThenBy(x => x.DueDate).ToArray();
    }
}
