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

        db.Cases.AddRange(
            new LegalCase
            {
                CaseNumber = "2026-ГД-001",
                Year = 2026,
                CategoryCode = "ГД",
                SequenceNo = 1,
                ClientId = client.ClientId,
                Title = "ГРАЖДАНСКОЕ ДЕЛО"
            },
            new LegalCase
            {
                CaseNumber = "2025-ГД-001",
                Year = 2025,
                CategoryCode = "ГД",
                SequenceNo = 1,
                ClientId = client.ClientId,
                Title = "ПРОШЛОГОДНЕЕ ДЕЛО"
            });
        db.Assignments.AddRange(
            new Assignment
            {
                AssignmentNumber = "2026-ПР-001",
                Year = 2026,
                SequenceNo = 1,
                ClientId = client.ClientId,
                Title = "КОНСУЛЬТАЦИЯ"
            },
            new Assignment
            {
                AssignmentNumber = "2025-ПР-001",
                Year = 2025,
                SequenceNo = 1,
                ClientId = client.ClientId,
                Title = "ПРОШЛОГОДНЕЕ ПОРУЧЕНИЕ"
            });
        await db.SaveChangesAsync();

        var caseService = new CaseService(db);
        var assignmentService = new AssignmentService(db);

        var casesByTitle = await caseService.SearchAsync("гражданское дело");
        var casesByNumber = await caseService.SearchAsync("2026-гд-001");
        var casesByClient = await caseService.SearchAsync("тестовый клиент");
        var assignmentsByTitle = await assignmentService.SearchAsync("консультация");
        var assignmentsByClient = await assignmentService.SearchAsync("тестовый клиент");
        var currentYearCases = await caseService.SearchAsync("тестовый клиент", year: 2026);
        var priorYearCases = await caseService.SearchAsync("тестовый клиент", year: 2025);
        var allYearCases = await caseService.SearchAsync("тестовый клиент", year: null);
        var currentYearAssignments = await assignmentService.SearchAsync("тестовый клиент", year: 2026);
        var priorYearAssignments = await assignmentService.SearchAsync("тестовый клиент", year: 2025);

        Assert.Single(casesByTitle);
        Assert.Single(casesByNumber);
        Assert.Equal(2, casesByClient.Count);
        Assert.Single(assignmentsByTitle);
        Assert.Equal(2, assignmentsByClient.Count);
        Assert.Equal("2026-ГД-001", Assert.Single(currentYearCases).CaseNumber);
        Assert.Equal("2025-ГД-001", Assert.Single(priorYearCases).CaseNumber);
        Assert.Equal(2, allYearCases.Count);
        Assert.Equal("2026-ПР-001", Assert.Single(currentYearAssignments).AssignmentNumber);
        Assert.Equal("2025-ПР-001", Assert.Single(priorYearAssignments).AssignmentNumber);
    }
}