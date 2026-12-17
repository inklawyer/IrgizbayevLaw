using IrgizbayevLaw.Core.Entities;
using IrgizbayevLaw.Infrastructure.Database;
using IrgizbayevLaw.Services.Clients;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace IrgizbayevLaw.Tests;

public sealed class ClientSearchTests
{
    [Theory]
    [InlineData("ТЕСТОВЫЙ КЛИЕНТ")]
    [InlineData("тестовый клиент")]
    [InlineData("ТеСтОвЫй Клиент")]
    public async Task SearchAsync_FindsCyrillicNameRegardlessOfCase(string query)
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();

        var options = new DbContextOptionsBuilder<PracticeDbContext>()
            .UseSqlite(connection)
            .Options;

        await using (var setupDb = new PracticeDbContext(options))
        {
            await setupDb.Database.EnsureCreatedAsync();
            setupDb.Clients.Add(new Client
            {
                FullName = "ТЕСТОВЫЙ КЛИЕНТ",
                CreatedAt = DateTimeOffset.UtcNow.ToString("O"),
                UpdatedAt = DateTimeOffset.UtcNow.ToString("O")
            });
            await setupDb.SaveChangesAsync();
        }

        await using var searchDb = new PracticeDbContext(options);
        var results = await new ClientService(searchDb).SearchAsync(query);

        Assert.Single(results);
        Assert.Equal("ТЕСТОВЫЙ КЛИЕНТ", results[0].FullName);
    }
}
