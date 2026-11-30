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

                db.Comparisons.Add(new Comparison { PublicId = "abc", Title = "Test", OwnerId = (await db.Users.FirstAsync()).Id });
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

    [Fact]
    public async Task Adds_owner_and_visibility_to_a_database_of_version_0_4()
    {
        var file = Path.Combine(Path.GetTempPath(), $"nsglog-test-{Guid.NewGuid():N}.db");
        try
        {
            var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite($"Data Source={file};Pooling=False").Options;

            // The tables of version 0.4: the script of today without the columns of 0.5 (and their indexes and keys).
            await using (var db = new AppDbContext(options))
            {
                var script = db.Database.GenerateCreateScript();
                var old = string.Join('\n', script.Split('\n')
                    .Where(line => !System.Text.RegularExpressions.Regex.IsMatch(line, "\"(OwnerId|Visibility|DefaultVisibility)\"")));
                old = System.Text.RegularExpressions.Regex.Replace(old, @",(\s*\))", "$1");
                foreach (var sql in old.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                             .Where(s => s.StartsWith("CREATE", StringComparison.OrdinalIgnoreCase)))
                {
                    await db.Database.ExecuteSqlRawAsync(sql);
                }

                await db.Database.ExecuteSqlRawAsync("""
                    INSERT INTO "Users" ("UserName", "DisplayName", "Role", "CreatedUtc") VALUES ('admin', 'Administrator', 'Admin', '2026-01-01');
                    INSERT INTO "Users" ("UserName", "DisplayName", "Role", "ExternalSubject", "CreatedUtc") VALUES ('nico', 'Nico', 'Admin', 'sub-1', '2026-01-02');
                    INSERT INTO "Logs" ("PublicId", "Title", "OriginalFileName", "FileSize", "Status", "IsPublic", "CreatedUtc", "Duration",
                        "SampleInterval", "SampleCount", "ChannelCount", "TimeOffset", "MetadataJson")
                    VALUES ('pub', 'Öffentlich', 'a.csv', 1, 1, 1, '2026-01-03', 1, 0.1, 10, 1, 0, '{{}}'),
                           ('priv', 'Privat', 'b.csv', 1, 1, 0, '2026-01-03', 1, 0.1, 10, 1, 0, '{{}}');
                    INSERT INTO "Comparisons" ("PublicId", "Title", "IsPublic", "ChannelsJson", "CreatedUtc", "UpdatedUtc")
                    VALUES ('cmp', 'Vergleich', 1, '[]', '2026-01-04', '2026-01-04');
                    """);
            }

            await using (var db = new AppDbContext(options))
            {
                var added = await SchemaUpgrader.UpgradeAsync(db);
                Assert.Equal(["Comparisons.OwnerId", "Comparisons.Visibility", "Logs.OwnerId", "Logs.Visibility", "Users.DefaultVisibility"], added.Order());
                await DataFixups.OwnersAndVisibilityAsync(db, added, Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance);

                var nico = await db.Users.SingleAsync(u => u.UserName == "nico");
                var logs = await db.Logs.AsNoTracking().OrderBy(l => l.PublicId).ToListAsync();
                Assert.All(logs, l => Assert.Equal(nico.Id, l.OwnerId));
                Assert.Equal([Visibility.Private, Visibility.Public], logs.Select(l => l.Visibility));
                var comparison = await db.Comparisons.AsNoTracking().SingleAsync();
                Assert.Equal((nico.Id, Visibility.Public), (comparison.OwnerId, comparison.Visibility));
                Assert.Equal(Visibility.Private, nico.DefaultVisibility);
                Assert.Empty(await SchemaUpgrader.UpgradeAsync(db));
                Assert.Contains(await db.Database.SqlQueryRaw<string>("SELECT name AS Value FROM sqlite_master WHERE type = 'index'").ToListAsync(),
                    n => n == "IX_Logs_OwnerId_FileSha256");
            }
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            File.Delete(file);
        }
    }
}
