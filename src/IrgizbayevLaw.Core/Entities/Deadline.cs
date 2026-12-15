namespace IrgizbayevLaw.Core.Entities;

public sealed class Deadline
{
    public long DeadlineId { get; set; }
    public string Title { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string? StartDate { get; set; }
    public string DueDate { get; set; } = string.Empty;
    public string Status { get; set; } = "Pending";
    public long? ResponsibleUserId { get; set; }
    public string? ReminderSettings { get; set; }
    public string CreatedAt { get; set; } = DateTimeOffset.UtcNow.ToString("O");
    public string? CompletedAt { get; set; }
    public List<DeadlineLink> Links { get; set; } = [];
}
