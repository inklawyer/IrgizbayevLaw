namespace IrgizbayevLaw.Core.Entities;

public sealed class PaymentAllocation
{
    public long AllocationId { get; set; }
    public long PaymentId { get; set; }
    public long? CaseId { get; set; }
    public long? AssignmentId { get; set; }
    public long Amount { get; set; }
    public string AllocatedAt { get; set; } = DateTimeOffset.UtcNow.ToString("O");
    public Distribution? Distribution { get; set; }
}
