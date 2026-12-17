using IrgizbayevLaw.Core.Entities;
using IrgizbayevLaw.Services.Deadlines;
using Xunit;

namespace IrgizbayevLaw.Tests;

public sealed class DeadlineReminderPlannerTests
{
    [Fact]
    public void PlannerShowsSevenDayTodayAndOverdueItemsButSkipsCompletedItems()
    {
        var today = new DateOnly(2026, 12, 17);
        var reminders = DeadlineReminderPlanner.GetDueReminders(
        [
            Create(1, "Через семь дней", today.AddDays(7)),
            Create(2, "Еще не срок", today.AddDays(2)),
            Create(3, "Сегодня", today),
            Create(4, "Просрочено", today.AddDays(-1), "Overdue"),
            Create(5, "Уже выполнено", today, "Completed")
        ], today);

        Assert.Equal(new long[] { 4, 3, 1 }, reminders.Select(x => x.DeadlineId));
    }

    [Fact]
    public void PlannerHonorsCustomReminderDays()
    {
        var today = new DateOnly(2026, 12, 17);
        var reminders = DeadlineReminderPlanner.GetDueReminders(
        [
            Create(1, "Настроено на три дня", today.AddDays(3), reminderSettings: "[3]"),
            Create(2, "Напоминание отключено", today.AddDays(7), reminderSettings: "[]")
        ], today);

        Assert.Equal(new long[] { 1 }, reminders.Select(x => x.DeadlineId));
    }

    private static Deadline Create(long id, string title, DateOnly dueDate, string status = "Pending",
        string? reminderSettings = null) =>
        new()
        {
            DeadlineId = id,
            Title = title,
            DueDate = dueDate.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
            Status = status,
            ReminderSettings = reminderSettings
        };
}
