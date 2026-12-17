using IrgizbayevLaw.Core.Entities;
using IrgizbayevLaw.Infrastructure.Database;
using IrgizbayevLaw.Services.Cases;
using IrgizbayevLaw.Services.Assignments;
using IrgizbayevLaw.Services.Finance;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace IrgizbayevLaw.Tests;

public sealed class IncrementWorkflowTests
{
    [Fact]
    public async Task CaseAndAssignmentDetailsCanBeUpdatedWithoutChangingRegistryNumbers()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<PracticeDbContext>().UseSqlite(connection).Options;
        await using var db = new PracticeDbContext(options);
        await db.Database.EnsureCreatedAsync();

        var client = new Client { FullName = "Тестовый клиент", CreatedAt = "2026-01-01", UpdatedAt = "2026-01-01" };
        db.Clients.Add(client);
        await db.SaveChangesAsync();
        var matter = new LegalCase { CaseNumber = "2026-ГД-001", Year = 2026, CategoryCode = "ГД", SequenceNo = 1, ClientId = client.ClientId, Title = "Старое название" };
        var assignment = new Assignment { AssignmentNumber = "2026-ПР-001", Year = 2026, SequenceNo = 1, ClientId = client.ClientId, Title = "Старое поручение" };
        db.Cases.Add(matter);
        db.Assignments.Add(assignment);
        await db.SaveChangesAsync();

        await new CaseService(db).UpdateDetailsAsync(matter.CaseId, "Новое дело", "Суд Костаная", "Signed", 125050);
        await new AssignmentService(db).UpdateDetailsAsync(assignment.AssignmentId, "Новое поручение", "Planned", 250075);

        var savedCase = await db.Cases.SingleAsync(x => x.CaseId == matter.CaseId);
        var savedAssignment = await db.Assignments.SingleAsync(x => x.AssignmentId == assignment.AssignmentId);
        Assert.Equal("2026-ГД-001", savedCase.CaseNumber);
        Assert.Equal(125050L, savedCase.ServicePrice);
        Assert.Equal("Новое дело", savedCase.Title);
        Assert.Equal("2026-ПР-001", savedAssignment.AssignmentNumber);
        Assert.Equal(250075L, savedAssignment.ServicePrice);
        Assert.Equal("Новое поручение", savedAssignment.Title);
    }

    [Fact]
    public async Task RecordedPaymentProducesVisiblePartnerObligation()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<PracticeDbContext>().UseSqlite(connection).Options;
        await using var db = new PracticeDbContext(options);
        await db.Database.EnsureCreatedAsync();

        var client = new Client { FullName = "Тестовый клиент", CreatedAt = "2026-01-01", UpdatedAt = "2026-01-01" };
        db.Clients.Add(client);
        await db.SaveChangesAsync();
        var matter = new LegalCase { CaseNumber = "2026-ГД-002", Year = 2026, CategoryCode = "ГД", SequenceNo = 2, ClientId = client.ClientId, Title = "Тестовое дело" };
        db.Cases.Add(matter);
        await db.SaveChangesAsync();

        var service = new FinanceService(db);
        await service.AddTermsAsync(new FinancialTermsDraft(matter.CaseId, null, new DateOnly(2026, 1, 1), "User", 0, 5000));
        await service.RecordPaymentAsync(new PaymentDraft(client.ClientId, new DateOnly(2026, 1, 2), 10000,
            "User", null, null, null, [new PaymentAllocationDraft(matter.CaseId, null, 10000)]));

        var obligations = await service.GetOpenObligationsAsync();
        var obligation = Assert.Single(obligations);
        Assert.Equal("2026-ГД-002", obligation.MatterLabel.Replace("Дело ", ""));
        Assert.Equal(5000L, obligation.Outstanding);
        Assert.Equal("User", obligation.FromParty);
        Assert.Equal("Partner", obligation.ToParty);
    }
    [Fact]
    public async Task OneReceiptCanBeAllocatedAcrossMultipleMatters()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<PracticeDbContext>().UseSqlite(connection).Options;
        await using var db = new PracticeDbContext(options);
        await db.Database.EnsureCreatedAsync();

        var client = new Client { FullName = "Тестовый клиент", CreatedAt = "2026-01-01", UpdatedAt = "2026-01-01" };
        db.Clients.Add(client);
        await db.SaveChangesAsync();
        var first = new LegalCase { CaseNumber = "2026-ГД-003", Year = 2026, CategoryCode = "ГД", SequenceNo = 3, ClientId = client.ClientId, Title = "Первое дело" };
        var second = new LegalCase { CaseNumber = "2026-ГД-004", Year = 2026, CategoryCode = "ГД", SequenceNo = 4, ClientId = client.ClientId, Title = "Второе дело" };
        db.Cases.AddRange(first, second);
        await db.SaveChangesAsync();

        var service = new FinanceService(db);
        await service.AddTermsAsync(new FinancialTermsDraft(first.CaseId, null, new DateOnly(2026, 1, 1), "User", 0, 5000));
        await service.AddTermsAsync(new FinancialTermsDraft(second.CaseId, null, new DateOnly(2026, 1, 1), "User", 0, 5000));
        var payment = await service.RecordPaymentAsync(new PaymentDraft(client.ClientId, new DateOnly(2026, 1, 2), 20000,
            "User", null, null, null,
            [new PaymentAllocationDraft(first.CaseId, null, 12000), new PaymentAllocationDraft(second.CaseId, null, 8000)]));

        var allocations = await db.PaymentAllocations.Where(x => x.PaymentId == payment.PaymentId).OrderBy(x => x.Amount).ToListAsync();
        Assert.Equal(2, allocations.Count);
        Assert.Equal(20000L, allocations.Sum(x => x.Amount));
        var distributions = await db.Distributions.Where(x => allocations.Select(a => a.AllocationId).Contains(x.AllocationId)).ToListAsync();
        Assert.Equal(2, distributions.Count);
        Assert.Equal(10000L, distributions.Sum(x => x.UserShare));
        Assert.Equal(10000L, distributions.Sum(x => x.PartnerShare));
    }

}
