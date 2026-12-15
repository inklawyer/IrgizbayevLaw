using IrgizbayevLaw.Services.Finance;
using Xunit;

namespace IrgizbayevLaw.Tests;

public sealed class FinanceCalculationTests
{
    [Fact]
    public void UserContract_300000_50_50_CalculatesTaxAndShares()
    {
        var r = FinanceCalculator.Calculate(30_000_000, "User", 1000, 5000);
        Assert.Equal(3_000_000, r.DeductionAmount);
        Assert.Equal(27_000_000, r.DistributionBase);
        Assert.Equal(13_500_000, r.UserShare);
        Assert.Equal(13_500_000, r.PartnerShare);
        Assert.Equal(3_000_000, r.UserTaxAmount);
    }

    [Fact]
    public void PartnerContract_DeductionIsNotUsersTax()
    {
        var r = FinanceCalculator.Calculate(30_000_000, "Partner", 1000, 5000);
        Assert.Equal(3_000_000, r.DeductionAmount);
        Assert.Equal(13_500_000, r.UserShare);
        Assert.Equal(13_500_000, r.PartnerShare);
        Assert.Equal(0, r.UserTaxAmount);
    }

    [Fact]
    public void NoContract_HasNoDeduction()
    {
        var r = FinanceCalculator.Calculate(30_000_000, "None", 0, 5000);
        Assert.Equal(0, r.DeductionAmount);
        Assert.Equal(30_000_000, r.DistributionBase);
        Assert.Equal(15_000_000, r.UserShare);
        Assert.Equal(15_000_000, r.PartnerShare);
        Assert.Equal(0, r.UserTaxAmount);
    }

    [Fact]
    public void PartialReceipts_AreCalculatedIndependently()
    {
        var first = FinanceCalculator.Calculate(10_000_000, "User", 1000, 5000);
        var second = FinanceCalculator.Calculate(20_000_000, "User", 1000, 5000);
        Assert.Equal((1_000_000, 4_500_000L, 4_500_000L),
            (first.DeductionAmount, first.UserShare, first.PartnerShare));
        Assert.Equal((2_000_000, 9_000_000L, 9_000_000L),
            (second.DeductionAmount, second.UserShare, second.PartnerShare));
    }

    [Fact]
    public void UnequalShares_AndRoundingRemainder_ReconcileExactly()
    {
        var r = FinanceCalculator.Calculate(27_000_001, "User", 0, 6000);
        Assert.Equal(r.DistributionBase, r.UserShare + r.PartnerShare);
        Assert.Equal(16_200_001, r.UserShare);
        Assert.Equal(10_800_000, r.PartnerShare);
    }

    [Fact]
    public void ChangedTerms_ApplyOnlyToLaterReceipts()
    {
        var first = FinanceCalculator.Calculate(10_000_000, "User", 1000, 5000);
        var second = FinanceCalculator.Calculate(20_000_000, "User", 1000, 6000);
        Assert.Equal(4_500_000, first.UserShare);
        Assert.Equal(10_800_000, second.UserShare);
        Assert.Equal(15_300_000, first.UserShare + second.UserShare);
        Assert.Equal(11_700_000, first.PartnerShare + second.PartnerShare);
    }

    [Fact]
    public void NoContract_CannotHaveTaxRate()
    {
        Assert.Throws<ArgumentException>(() => FinanceCalculator.Calculate(100_00, "None", 1000, 5000));
    }
}
