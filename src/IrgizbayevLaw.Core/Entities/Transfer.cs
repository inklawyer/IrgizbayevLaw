namespace IrgizbayevLaw.Core.Entities;

public sealed class Transfer
{
    public long TransferId { get; set; }
    public string TransferDate { get; set; } = string.Empty;
    public string FromParty { get; set; } = "Partner";
    public string ToParty { get; set; } = "User";
    public long Amount { get; set; }
    public string? Notes { get; set; }
    public string CreatedAt { get; set; } = DateTimeOffset.UtcNow.ToString("O");
    public List<TransferAllocation> Allocations { get; set; } = [];
}
