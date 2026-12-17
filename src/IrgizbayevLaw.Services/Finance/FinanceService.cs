using IrgizbayevLaw.Core.Entities;
using IrgizbayevLaw.Infrastructure.Database;
using Microsoft.EntityFrameworkCore;

namespace IrgizbayevLaw.Services.Finance;

public sealed record FinancialTermsDraft(long? CaseId, long? AssignmentId, DateOnly ValidFrom,
    string ContractParty, int TaxRateBps, int UserShareBps);
public sealed record PaymentAllocationDraft(long? CaseId, long? AssignmentId, long Amount);
public sealed record PaymentDraft(long ClientId, DateOnly PaymentDate, long Amount, string ReceivedBy,
    long? PaymentMethodId, string? ReferenceNumber, string? Notes,
    IReadOnlyCollection<PaymentAllocationDraft> Allocations);
public sealed record TransferAllocationDraft(long DistributionId, long Amount);
public sealed record TransferDraft(DateOnly TransferDate, string FromParty, string ToParty,
    long Amount, string? Notes, IReadOnlyCollection<TransferAllocationDraft> Allocations);
public sealed record PartnerObligationOption(long DistributionId, string FromParty, string ToParty, long Outstanding, string ClientName, string MatterLabel);
public sealed record PartnerBalance(long UserOwesPartner, long PartnerOwesUser)
{
    public long Difference => UserOwesPartner - PartnerOwesUser;
}

/// <summary>Records actual receipts, immutable allocation snapshots and actual partner transfers.</summary>
public sealed class FinanceService(PracticeDbContext db)
{
    public async Task<FinancialTerm> AddTermsAsync(FinancialTermsDraft draft,
        CancellationToken cancellationToken = default)
    {
        ValidateMatter(draft.CaseId, draft.AssignmentId);
        if (draft.ContractParty is not ("User" or "Partner" or "None"))
            throw new ArgumentException("Сторона договора должна быть: User, Partner или None.");
        if (draft.TaxRateBps is < 0 or > 10000 || draft.UserShareBps is < 0 or > 10000)
            throw new ArgumentOutOfRangeException(nameof(draft), "Ставки должны находиться в диапазоне 0–10000 базисных пунктов.");
        if (draft.ContractParty == "None" && draft.TaxRateBps != 0)
            throw new ArgumentException("При отсутствии договора налоговое удержание равно нулю.");

        var date = draft.ValidFrom.ToString("yyyy-MM-dd");
        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken);
        var query = db.FinancialTerms.Where(x => x.CaseId == draft.CaseId && x.AssignmentId == draft.AssignmentId);
        var later = await query.AnyAsync(x => string.Compare(x.ValidFrom, date) >= 0, cancellationToken);
        if (later) throw new InvalidOperationException("Уже существуют условия с этой даты или позднее. Новые условия нельзя вставить задним числом.");
        var previous = await query.Where(x => x.ValidTo == null).OrderByDescending(x => x.ValidFrom)
            .FirstOrDefaultAsync(cancellationToken);
        if (previous is not null)
            previous.ValidTo = draft.ValidFrom.AddDays(-1).ToString("yyyy-MM-dd");

        var term = new FinancialTerm
        {
            CaseId = draft.CaseId, AssignmentId = draft.AssignmentId, ValidFrom = date,
            ContractParty = draft.ContractParty, TaxRateBps = draft.TaxRateBps,
            UserShareBps = draft.UserShareBps, CreatedAt = DateTimeOffset.UtcNow.ToString("O")
        };
        db.FinancialTerms.Add(term);
        await db.SaveChangesAsync(cancellationToken);
        await tx.CommitAsync(cancellationToken);
        return term;
    }

    public async Task<Payment> RecordPaymentAsync(PaymentDraft draft,
        CancellationToken cancellationToken = default)
    {
        if (draft.ClientId <= 0 || draft.Amount <= 0) throw new ArgumentException("Клиент и сумма платежа обязательны.");
        if (draft.ReceivedBy is not ("User" or "Partner")) throw new ArgumentException("Получатель платежа должен быть User или Partner.");
        if (draft.Allocations is null || draft.Allocations.Count == 0) throw new ArgumentException("Платеж необходимо распределить хотя бы на одно дело или поручение.");
        if (draft.Allocations.Any(x => x.Amount <= 0 || (x.CaseId.HasValue == x.AssignmentId.HasValue)))
            throw new ArgumentException("Каждое распределение должно содержать положительную сумму и ровно одно дело или поручение.");
        if (draft.Allocations.Sum(x => x.Amount) > draft.Amount)
            throw new ArgumentException("Сумма распределений превышает сумму поступления.");

        var date = draft.PaymentDate.ToString("yyyy-MM-dd");
        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken);
        if (!await db.Clients.AnyAsync(x => x.ClientId == draft.ClientId, cancellationToken))
            throw new KeyNotFoundException("Клиент не найден.");

        var resolved = new List<(PaymentAllocationDraft Draft, FinancialTerm Term)>();
        foreach (var allocation in draft.Allocations)
        {
            var matterClientId = allocation.CaseId.HasValue
                ? await db.Cases.Where(x => x.CaseId == allocation.CaseId && !x.IsVoided).Select(x => (long?)x.ClientId).SingleOrDefaultAsync(cancellationToken)
                : await db.Assignments.Where(x => x.AssignmentId == allocation.AssignmentId && !x.IsVoided).Select(x => (long?)x.ClientId).SingleOrDefaultAsync(cancellationToken);
            if (matterClientId != draft.ClientId) throw new InvalidOperationException("Платеж и выбранное дело/поручение должны относиться к одному клиенту.");

            var term = await db.FinancialTerms.Where(x => x.CaseId == allocation.CaseId && x.AssignmentId == allocation.AssignmentId &&
                    string.Compare(x.ValidFrom, date) <= 0 && (x.ValidTo == null || string.Compare(x.ValidTo, date) >= 0))
                .OrderByDescending(x => x.ValidFrom).FirstOrDefaultAsync(cancellationToken)
                ?? throw new InvalidOperationException("На дату поступления не заданы финансовые условия для одного из дел или поручений.");
            resolved.Add((allocation, term));
        }

        var payment = new Payment
        {
            ClientId = draft.ClientId, PaymentDate = date, Amount = draft.Amount, ReceivedBy = draft.ReceivedBy,
            PaymentMethodId = draft.PaymentMethodId, ReferenceNumber = Normalize(draft.ReferenceNumber),
            Notes = Normalize(draft.Notes), CreatedAt = DateTimeOffset.UtcNow.ToString("O")
        };
        foreach (var item in resolved)
            payment.Allocations.Add(new PaymentAllocation
            {
                CaseId = item.Draft.CaseId, AssignmentId = item.Draft.AssignmentId,
                Amount = item.Draft.Amount, AllocatedAt = DateTimeOffset.UtcNow.ToString("O")
            });
        db.Payments.Add(payment);
        await db.SaveChangesAsync(cancellationToken);

        for (var i = 0; i < payment.Allocations.Count; i++)
        {
            var allocation = payment.Allocations[i];
            var term = resolved[i].Term;
            var calculation = FinanceCalculator.Calculate(allocation.Amount, term.ContractParty,
                term.TaxRateBps, term.UserShareBps);
            db.Distributions.Add(new Distribution
            {
                AllocationId = allocation.AllocationId, GrossAmount = calculation.GrossAmount,
                DeductionAmount = calculation.DeductionAmount, DistributionBase = calculation.DistributionBase,
                UserShare = calculation.UserShare, PartnerShare = calculation.PartnerShare,
                UserTaxAmount = calculation.UserTaxAmount, ContractPartySnapshot = term.ContractParty,
                TaxRateBpsSnapshot = term.TaxRateBps, UserShareBpsSnapshot = term.UserShareBps,
                TermsDateSnapshot = term.ValidFrom, CreatedAt = DateTimeOffset.UtcNow.ToString("O")
            });
        }
        await db.SaveChangesAsync(cancellationToken);
        await tx.CommitAsync(cancellationToken);
        return payment;
    }

    public async Task<Transfer> RecordTransferAsync(TransferDraft draft,
        CancellationToken cancellationToken = default)
    {
        if (draft.FromParty is not ("User" or "Partner") || draft.ToParty is not ("User" or "Partner") || draft.FromParty == draft.ToParty)
            throw new ArgumentException("Укажите разных участников передачи: User и Partner.");
        if (draft.Amount <= 0 || draft.Allocations is null || draft.Allocations.Count == 0 || draft.Allocations.Any(x => x.Amount <= 0))
            throw new ArgumentException("Сумма и распределение фактической передачи обязательны.");
        if (draft.Allocations.Sum(x => x.Amount) != draft.Amount)
            throw new ArgumentException("Сумма распределений должна точно совпадать с суммой передачи.");

        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken);
        var balances = await GetDistributionBalancesAsync(cancellationToken);
        foreach (var group in draft.Allocations.GroupBy(x => x.DistributionId))
        {
            if (!balances.TryGetValue(group.Key, out var balance))
                throw new KeyNotFoundException($"Распределение {group.Key} не найдено.");
            var directionMatches = balance.FromParty == draft.FromParty && balance.ToParty == draft.ToParty;
            if (!directionMatches || group.Sum(x => x.Amount) > balance.Outstanding)
                throw new InvalidOperationException("Передача превышает фактическую задолженность или указано неверное направление.");
        }

        var transfer = new Transfer
        {
            TransferDate = draft.TransferDate.ToString("yyyy-MM-dd"), FromParty = draft.FromParty,
            ToParty = draft.ToParty, Amount = draft.Amount, Notes = Normalize(draft.Notes),
            CreatedAt = DateTimeOffset.UtcNow.ToString("O")
        };
        foreach (var item in draft.Allocations)
            transfer.Allocations.Add(new TransferAllocation
            {
                DistributionId = item.DistributionId, Amount = item.Amount,
                CreatedAt = DateTimeOffset.UtcNow.ToString("O")
            });
        db.Transfers.Add(transfer);
        await db.SaveChangesAsync(cancellationToken);
        await tx.CommitAsync(cancellationToken);
        return transfer;
    }

    /// <summary>Voids a whole receipt without deleting its history. Related transfers must be reversed first.</summary>
    public async Task ReversePaymentAsync(long paymentId, DateOnly reversalDate, string reason,
        CancellationToken cancellationToken = default)
    {
        if (paymentId <= 0) throw new ArgumentOutOfRangeException(nameof(paymentId));
        if (string.IsNullOrWhiteSpace(reason)) throw new ArgumentException("Укажите причину отмены.", nameof(reason));
        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken);
        var payment = await db.Payments.SingleOrDefaultAsync(x => x.PaymentId == paymentId, cancellationToken)
            ?? throw new KeyNotFoundException("Поступление не найдено.");
        if (await db.PaymentReversals.AnyAsync(x => x.PaymentId == paymentId, cancellationToken))
            throw new InvalidOperationException("Это поступление уже отменено.");
        var relatedDistributionIds = await db.PaymentAllocations.Where(x => x.PaymentId == paymentId)
            .Join(db.Distributions, a => a.AllocationId, d => d.AllocationId, (a, d) => d.DistributionId)
            .ToListAsync(cancellationToken);
        var activeTransferExists = await db.TransferAllocations.Where(x => relatedDistributionIds.Contains(x.DistributionId))
            .AnyAsync(x => !db.TransferReversals.Any(r => r.TransferId == x.TransferId), cancellationToken);
        if (activeTransferExists)
            throw new InvalidOperationException("Сначала отмените связанные передачи денег между партнерами. История передач должна быть сохранена.");
        db.PaymentReversals.Add(new PaymentReversal { PaymentId = paymentId,
            ReversalDate = reversalDate.ToString("yyyy-MM-dd"), Reason = reason.Trim(), CreatedAt = DateTimeOffset.UtcNow.ToString("O") });
        await db.SaveChangesAsync(cancellationToken);
        await tx.CommitAsync(cancellationToken);
    }

    /// <summary>Voids a whole partner transfer; the original record remains in the ledger.</summary>
    public async Task ReverseTransferAsync(long transferId, DateOnly reversalDate, string reason,
        CancellationToken cancellationToken = default)
    {
        if (transferId <= 0) throw new ArgumentOutOfRangeException(nameof(transferId));
        if (string.IsNullOrWhiteSpace(reason)) throw new ArgumentException("Укажите причину отмены передачи.", nameof(reason));
        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken);
        if (!await db.Transfers.AnyAsync(x => x.TransferId == transferId, cancellationToken))
            throw new KeyNotFoundException("Передача денег не найдена.");
        if (await db.TransferReversals.AnyAsync(x => x.TransferId == transferId, cancellationToken))
            throw new InvalidOperationException("Эта передача уже отменена.");
        db.TransferReversals.Add(new TransferReversal { TransferId = transferId,
            ReversalDate = reversalDate.ToString("yyyy-MM-dd"), Reason = reason.Trim(), CreatedAt = DateTimeOffset.UtcNow.ToString("O") });
        await db.SaveChangesAsync(cancellationToken);
        await tx.CommitAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<PartnerObligationOption>> GetOpenObligationsAsync(CancellationToken cancellationToken = default)
    {
        var balances = await GetDistributionBalancesAsync(cancellationToken);
        var rows = await (from d in db.Distributions.AsNoTracking()
                          join a in db.PaymentAllocations.AsNoTracking() on d.AllocationId equals a.AllocationId
                          join p in db.Payments.AsNoTracking() on a.PaymentId equals p.PaymentId
                          join c in db.Clients.AsNoTracking() on p.ClientId equals c.ClientId
                          select new { d.DistributionId, c.FullName, a.CaseId, a.AssignmentId })
            .ToListAsync(cancellationToken);
        var caseIds = rows.Where(x => x.CaseId.HasValue).Select(x => x.CaseId!.Value).Distinct().ToArray();
        var assignmentIds = rows.Where(x => x.AssignmentId.HasValue).Select(x => x.AssignmentId!.Value).Distinct().ToArray();
        var cases = await db.Cases.AsNoTracking().Where(x => caseIds.Contains(x.CaseId))
            .ToDictionaryAsync(x => x.CaseId, x => x.CaseNumber, cancellationToken);
        var assignments = await db.Assignments.AsNoTracking().Where(x => assignmentIds.Contains(x.AssignmentId))
            .ToDictionaryAsync(x => x.AssignmentId, x => x.AssignmentNumber, cancellationToken);
        return rows.Where(x => balances.TryGetValue(x.DistributionId, out var balance) && balance.Outstanding > 0)
            .Select(x =>
            {
                var balance = balances[x.DistributionId];
                var matter = x.CaseId is long caseId && cases.TryGetValue(caseId, out var caseNumber) ? "Дело " + caseNumber :
                    x.AssignmentId is long assignmentId && assignments.TryGetValue(assignmentId, out var assignmentNumber) ? "Поручение " + assignmentNumber : "Связь отсутствует";
                return new PartnerObligationOption(x.DistributionId, balance.FromParty, balance.ToParty,
                    balance.Outstanding, x.FullName, matter);
            }).ToList();
    }

    public async Task<PartnerBalance> GetPartnerBalanceAsync(CancellationToken cancellationToken = default)
    {
        var rows = await GetDistributionBalancesAsync(cancellationToken);
        return new(rows.Values.Where(x => x.FromParty == "User").Sum(x => x.Outstanding),
            rows.Values.Where(x => x.FromParty == "Partner").Sum(x => x.Outstanding));
    }

    private async Task<Dictionary<long, (string FromParty, string ToParty, long Outstanding)>> GetDistributionBalancesAsync(CancellationToken ct)
    {
        var distributions = await (
            from d in db.Distributions.AsNoTracking()
            join a in db.PaymentAllocations.AsNoTracking() on d.AllocationId equals a.AllocationId
            join p in db.Payments.AsNoTracking() on a.PaymentId equals p.PaymentId
            where !p.IsReversed && !db.PaymentReversals.Any(r => r.PaymentId == p.PaymentId)
            select new { d.DistributionId, d.UserShare, d.PartnerShare, p.ReceivedBy }
        ).ToListAsync(ct);
        var transferRows = await (
            from ta in db.TransferAllocations.AsNoTracking()
            join t in db.Transfers.AsNoTracking() on ta.TransferId equals t.TransferId
            where !db.TransferReversals.Any(r => r.TransferId == t.TransferId)
            select new { ta.DistributionId, ta.Amount, t.FromParty, t.ToParty }
        ).ToListAsync(ct);
        var result = new Dictionary<long, (string, string, long)>();
        foreach (var d in distributions)
        {
            var from = d.ReceivedBy;
            var to = from == "User" ? "Partner" : "User";
            var obligation = from == "User" ? d.PartnerShare : d.UserShare;
            var paid = transferRows.Where(x => x.DistributionId == d.DistributionId && x.FromParty == from && x.ToParty == to).Sum(x => x.Amount);
            result[d.DistributionId] = (from, to, Math.Max(0, obligation - paid));
        }
        return result;
    }

    private void ValidateMatter(long? caseId, long? assignmentId)
    {
        if (caseId.HasValue == assignmentId.HasValue)
            throw new ArgumentException("Финансовые условия должны относиться ровно к одному делу или поручению.");
    }

    private static string? Normalize(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
