namespace IrgizbayevLaw.Core.Entities;

public sealed class TransferAllocation
{
    public long TransferAllocationId { get; set; }
    public long TransferId { get; set; }
    public long DistributionId { get; set; }
    public long Amount { get; set; }
    public string CreatedAt { get; set; } = DateTimeOffset.UtcNow.ToString("O");
}
