using Microsoft.EntityFrameworkCore;

namespace NsgLog.Web.Data;

/// <summary>
/// Brings an existing database up to the model without migrations: <c>EnsureCreated</c> only builds a new database, so the tables (and their
/// indexes) that a later version adds are created here from the model's own create script. Nothing existing is changed or dropped.
/// </summary>
public static class SchemaUpgrader
{
    public static async Task<IReadOnlyList<string>> UpgradeAsync(AppDbContext db, CancellationToken ct = default)
    {
        var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var connection = db.Database.GetDbConnection();
        if (connection.State != System.Data.ConnectionState.Open) await connection.OpenAsync(ct);
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = "SELECT name FROM sqlite_master WHERE type = 'table'";
            await using var reader = await command.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct)) existing.Add(reader.GetString(0));
        }

        var created = new List<string>();
        var statements = db.Database.GenerateCreateScript()
            .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(s => s.StartsWith("CREATE", StringComparison.OrdinalIgnoreCase))
            .ToList();

        // First the tables, then the indexes of the new tables.
        foreach (var sql in statements.Where(s => s.StartsWith("CREATE TABLE", StringComparison.OrdinalIgnoreCase)))
        {
            var table = NameAfter(sql, "CREATE TABLE");
            if (existing.Contains(table)) continue;
            await db.Database.ExecuteSqlRawAsync(sql, ct);
            created.Add(table);
        }

        foreach (var sql in statements.Where(s => s.Contains(" INDEX ", StringComparison.OrdinalIgnoreCase)))
        {
            var table = NameAfter(sql, " ON ");
            if (!created.Contains(table, StringComparer.OrdinalIgnoreCase)) continue;
            await db.Database.ExecuteSqlRawAsync(sql, ct);
        }

        return created;
    }

    /// <summary>The quoted name after a keyword: <c>CREATE TABLE "Comparisons" (</c> → Comparisons.</summary>
    private static string NameAfter(string sql, string keyword)
    {
        var at = sql.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) + keyword.Length;
        var start = sql.IndexOf('"', at) + 1;
        return sql[start..sql.IndexOf('"', start)];
    }
}
