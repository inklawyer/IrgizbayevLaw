namespace IrgizbayevLaw.Services.Finance;

public sealed record DistributionCalculation(
    long GrossAmount, long DeductionAmount, long DistributionBase,
    long UserShare, long PartnerShare, long UserTaxAmount);

/// <summary>All monetary values are integer tiyn; rates are basis points (100 = 1%).</summary>
public static class FinanceCalculator
{
    public static DistributionCalculation Calculate(long grossAmount, string contractParty,
        int taxRateBps, int userShareBps)
    {
        if (grossAmount <= 0) throw new ArgumentOutOfRangeException(nameof(grossAmount));
        if (contractParty is not ("User" or "Partner" or "None"))
            throw new ArgumentException("Неизвестная сторона договора.", nameof(contractParty));
        if (taxRateBps is < 0 or > 10000) throw new ArgumentOutOfRangeException(nameof(taxRateBps));
        if (userShareBps is < 0 or > 10000) throw new ArgumentOutOfRangeException(nameof(userShareBps));
        if (contractParty == "None" && taxRateBps != 0)
            throw new ArgumentException("При отсутствии договора удержание должно быть равно нулю.");

        var deduction = contractParty == "None" ? 0 : RoundBps(grossAmount, taxRateBps);
        var baseAmount = checked(grossAmount - deduction);
        var userShare = RoundBps(baseAmount, userShareBps);
        var partnerShare = checked(baseAmount - userShare); // remainder always reconciles exactly
        var userTax = contractParty == "User" ? deduction : 0;
        return new(grossAmount, deduction, baseAmount, userShare, partnerShare, userTax);
    }

    private static long RoundBps(long amount, int bps) =>
        checked((long)(((decimal)amount * bps / 10000m) + 0.5m));
}
