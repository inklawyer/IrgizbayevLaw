using IrgizbayevLaw.Core.Entities;
using IrgizbayevLaw.Infrastructure.Database;
using IrgizbayevLaw.Services.Assignments;
using IrgizbayevLaw.Services.Cases;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace IrgizbayevLaw.Tests;

public sealed class WorkRegistrySearchTests
{
    [Fact]
    public async Task CaseAndAssignmentSearch_FindCyrillicTextRegardlessOfCase()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<PracticeDbContext>()
            .UseSqlite(connection)
            .Options;

        await using var db = new PracticeDbContext(options);
        await db.Database.EnsureCreatedAsync();

        var client = new Client
        {
            FullName = "ТЕСТОВЫЙ КЛИЕНТ",
            CreatedAt = DateTimeOffset.UtcNow.ToString("O"),
            UpdatedAt = DateTimeOffset.UtcNow.ToString("O")
        };
        db.Clients.Add(client);
        await db.SaveChangesAsync();

        db.Cases.Add(new LegalCase
        {
            CaseNumber = "2026-ГД-001",
            Year = 2026,
            CategoryCode = "ГД",
            SequenceNo = 1,
            ClientId = client.ClientId,
            Title = "ГРАЖДАНСКОЕ ДЕЛО"
        });
        db.Assignments.Add(new Assignment
        {
            AssignmentNumber = "2026-ПР-001",
            Year = 2026,
            SequenceNo = 1,
            ClientId = client.ClientId,
            Title = "КОНСУЛЬТАЦИЯ"
        });
        await db.SaveChangesAsync();

        var caseService = new CaseService(db);
        var assignmentService = new AssignmentService(db);

        var casesByTitle = await caseService.SearchAsync("гражданское дело");
        var casesByNumber = await caseService.SearchAsync("2026-гд-001");
        var casesByClient = await caseService.SearchAsync("тестовый клиент");
        var assignmentsByTitle = await assignmentService.SearchAsync("консультация");
        var assignmentsByClient = await assignmentService.SearchAsync("тестовый клиент");

        Assert.Single(casesByTitle);
        Assert.Single(casesByNumber);
        Assert.Single(casesByClient);
        Assert.Single(assignmentsByTitle);
        Assert.Single(assignmentsByClient);
    }
}