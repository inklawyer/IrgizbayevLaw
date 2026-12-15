namespace IrgizbayevLaw.Core.Entities;

public sealed class FinancialTerm
{
    public long FinancialTermsId { get; set; }
    public long? CaseId { get; set; }
    public long? AssignmentId { get; set; }
    public string ValidFrom { get; set; } = string.Empty;
    public string? ValidTo { get; set; }
    public string ContractParty { get; set; } = "None";
    public int TaxRateBps { get; set; }
    public int UserShareBps { get; set; } = 5000;
    public string CreatedAt { get; set; } = DateTimeOffset.UtcNow.ToString("O");
    public long? CreatedBy { get; set; }
}
