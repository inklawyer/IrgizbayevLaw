namespace IrgizbayevLaw.Core.Entities;

public sealed class Contract
{
    public long ContractId { get; set; }
    public string? ContractNumber { get; set; }
    public string? ContractDate { get; set; }
    public long ClientId { get; set; }
    public string SignedBy { get; set; } = "User";
    public long? Amount { get; set; }
    public string Status { get; set; } = "Active";
    public long? FileDocumentId { get; set; }
    public string? Notes { get; set; }
    public Client? Client { get; set; }
}