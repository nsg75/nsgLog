using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using NsgLog.Web.Data;

namespace NsgLog.Tests;

public sealed class SchemaUpgraderTests
{
    [Fact]
    public async Task Adds_the_tables_of_a_newer_version_and_keeps_the_data()
    {
        var file = Path.Combine(Path.GetTempPath(), $"nsglog-test-{Guid.NewGuid():N}.db");
        try
        {
            var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite($"Data Source={file};Pooling=False").Options;

            // A database of version 0.1: everything, but without the comparisons.
            await using (var db = new AppDbContext(options))
            {
                await db.Database.EnsureCreatedAsync();
                await db.Database.ExecuteSqlRawAsync("DROP TABLE \"ComparisonItems\"; DROP TABLE \"Comparisons\";");
                db.Users.Add(new User { UserName = "admin", DisplayName = "Admin" });
                await db.SaveChangesAsync();
            }

            await using (var db = new AppDbContext(options))
            {
                var created = await SchemaUpgrader.UpgradeAsync(db);
                Assert.Equal(["Comparisons", "ComparisonItems"], created.Order().Reverse());

                db.Comparisons.Add(new Comparison { PublicId = "abc", Title = "Test" });
                await db.SaveChangesAsync();
                Assert.Equal(1, await db.Users.CountAsync());
                Assert.Empty(await SchemaUpgrader.UpgradeAsync(db));
            }
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            File.Delete(file);
        }
    }
}
