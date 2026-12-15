namespace IrgizbayevLaw.Core.Entities;

public sealed class DeadlineHistory
{
    public long HistoryId { get; set; }
    public long DeadlineId { get; set; }
    public string? OldDueDate { get; set; }
    public string NewDueDate { get; set; } = string.Empty;
    public string ChangeDate { get; set; } = DateTimeOffset.UtcNow.ToString("O");
    public string? ChangeReason { get; set; }
    public long? ChangedBy { get; set; }
}
