namespace IrgizbayevLaw.Core.Entities;

public sealed class PaymentReversal
{
    public long PaymentReversalId { get; set; }
    public long PaymentId { get; set; }
    public string ReversalDate { get; set; } = string.Empty;
    public string Reason { get; set; } = string.Empty;
    public string CreatedAt { get; set; } = DateTimeOffset.UtcNow.ToString("O");
}
