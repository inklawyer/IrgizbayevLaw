namespace IrgizbayevLaw.Core.Entities;

public sealed class Assignment
{
    public long AssignmentId { get; set; }
    public string AssignmentNumber { get; set; } = string.Empty;
    public int Year { get; set; }
    public int SequenceNo { get; set; }
    public long ClientId { get; set; }
    public string Title { get; set; } = string.Empty;
    public long? ServiceTypeId { get; set; }
    public long? StatusId { get; set; }
    public string ContractStatus { get; set; } = "None";
    public long ServicePrice { get; set; }
    public string CreatedAt { get; set; } = DateTime.UtcNow.ToString("O");
    public string UpdatedAt { get; set; } = DateTime.UtcNow.ToString("O");
    public bool IsVoided { get; set; }
    public Client? Client { get; set; }
}
