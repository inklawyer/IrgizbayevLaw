namespace IrgizbayevLaw.Core.Entities;

public sealed class Distribution
{
    public long DistributionId { get; set; }
    public long AllocationId { get; set; }
    public long GrossAmount { get; set; }
    public long DeductionAmount { get; set; }
    public long DistributionBase { get; set; }
    public long UserShare { get; set; }
    public long PartnerShare { get; set; }
    public long UserTaxAmount { get; set; }
    public string ContractPartySnapshot { get; set; } = "None";
    public int TaxRateBpsSnapshot { get; set; }
    public int UserShareBpsSnapshot { get; set; }
    public string TermsDateSnapshot { get; set; } = string.Empty;
    public string CreatedAt { get; set; } = DateTimeOffset.UtcNow.ToString("O");
}
