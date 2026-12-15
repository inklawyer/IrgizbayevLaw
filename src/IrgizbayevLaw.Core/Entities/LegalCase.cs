namespace IrgizbayevLaw.Core.Entities;

public sealed class LegalCase
{
    public long CaseId { get; set; }
    public string CaseNumber { get; set; } = string.Empty;
    public int Year { get; set; }
    public string CategoryCode { get; set; } = "ГД";
    public int SequenceNo { get; set; }
    public long ClientId { get; set; }
    public string Title { get; set; } = string.Empty;
    public string? CourtName { get; set; }
    public long? CaseStatusId { get; set; }
    public string ContractStatus { get; set; } = "None";
    public long ServicePrice { get; set; }
    public string CreatedAt { get; set; } = DateTime.UtcNow.ToString("O");
    public string UpdatedAt { get; set; } = DateTime.UtcNow.ToString("O");
    public bool IsVoided { get; set; }
    public Client? Client { get; set; }
}
