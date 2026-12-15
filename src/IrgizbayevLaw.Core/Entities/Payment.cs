namespace IrgizbayevLaw.Core.Entities;

public sealed class Payment
{
    public long PaymentId { get; set; }
    public long ClientId { get; set; }
    public string PaymentDate { get; set; } = string.Empty;
    public long Amount { get; set; }
    public string ReceivedBy { get; set; } = "User";
    public long? PaymentMethodId { get; set; }
    public string? ReferenceNumber { get; set; }
    public string? Notes { get; set; }
    public string CreatedAt { get; set; } = DateTimeOffset.UtcNow.ToString("O");
    public bool IsReversed { get; set; }
    public List<PaymentAllocation> Allocations { get; set; } = [];
}
