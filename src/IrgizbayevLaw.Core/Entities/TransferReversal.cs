namespace IrgizbayevLaw.Core.Entities;

public sealed class TransferReversal
{
    public long TransferReversalId { get; set; }
    public long TransferId { get; set; }
    public string ReversalDate { get; set; } = string.Empty;
    public string Reason { get; set; } = string.Empty;
    public string CreatedAt { get; set; } = DateTimeOffset.UtcNow.ToString("O");
}
