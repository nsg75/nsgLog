using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using NsgLog.Web.Data;

namespace NsgLog.Web.Services;

/// <summary>What the page of a comparison sends when it saves: the logs with their start and offset, the channels and the x axis.</summary>
public sealed record ComparisonState(string? Title, string? XAxis, IReadOnlyList<string> Channels, IReadOnlyList<ComparisonItemState> Items);
public sealed record ComparisonItemState(string LogPublicId, double Start, double Offset);

/// <summary>The saved comparisons: create, read, save, delete.</summary>
public sealed class ComparisonService(AppDbContext db)
{
    public const int MaxLogs = 8;

    public Task<List<Comparison>> ListAsync(CancellationToken ct)
        => db.Comparisons.AsNoTracking().Include(c => c.Items).ThenInclude(i => i.Log)
            .OrderByDescending(c => c.UpdatedUtc).ToListAsync(ct);

    public Task<Comparison?> FindAsync(string publicId, CancellationToken ct)
        => db.Comparisons.Include(c => c.Items.OrderBy(i => i.Order)).ThenInclude(i => i.Log).ThenInclude(l => l!.Channels.OrderBy(ch => ch.Index))
            .AsSplitQuery().FirstOrDefaultAsync(c => c.PublicId == publicId, ct);

    /// <summary>A new comparison of the given logs (in this order), named after the moment it was made.</summary>
    public async Task<Comparison?> CreateAsync(IEnumerable<string> logPublicIds, CancellationToken ct)
    {
        var ids = logPublicIds.Distinct().Take(MaxLogs).ToList();
        var logs = await db.Logs.Where(l => ids.Contains(l.PublicId)).ToListAsync(ct);
        if (logs.Count == 0) return null;
        var comparison = new Comparison
        {
            PublicId = NewPublicId(),
            Title = "Vergleich " + DateTime.Now.ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture),
            Items = ids.Select(id => logs.FirstOrDefault(l => l.PublicId == id)).OfType<LogEntry>()
                .Select((l, n) => new ComparisonItem { LogId = l.Id, Order = n }).ToList(),
        };
        db.Comparisons.Add(comparison);
        await db.SaveChangesAsync(ct);
        return comparison;
    }

    /// <summary>Replaces what the comparison shows with what the page sends. Logs it does not know are left out.</summary>
    public async Task<bool> SaveAsync(string publicId, ComparisonState state, CancellationToken ct)
    {
        var comparison = await db.Comparisons.Include(c => c.Items).FirstOrDefaultAsync(c => c.PublicId == publicId, ct);
        if (comparison is null) return false;
        var wanted = state.Items.Select(i => i.LogPublicId).Distinct().Take(MaxLogs).ToList();
        var logs = await db.Logs.Where(l => wanted.Contains(l.PublicId)).Select(l => new { l.Id, l.PublicId }).ToListAsync(ct);

        if (!string.IsNullOrWhiteSpace(state.Title)) comparison.Title = state.Title.Trim()[..Math.Min(state.Title.Trim().Length, 200)];
        comparison.XAxis = string.IsNullOrWhiteSpace(state.XAxis) ? null : state.XAxis;
        comparison.ChannelsJson = JsonSerializer.Serialize(state.Channels.Distinct().Take(32).ToList());
        comparison.UpdatedUtc = DateTime.UtcNow;
        db.ComparisonItems.RemoveRange(comparison.Items);
        comparison.Items = state.Items
            .Select(i => (Item: i, Log: logs.FirstOrDefault(l => l.PublicId == i.LogPublicId)))
            .Where(x => x.Log is not null && double.IsFinite(x.Item.Start) && double.IsFinite(x.Item.Offset))
            .DistinctBy(x => x.Log!.Id)
            .Select((x, n) => new ComparisonItem { LogId = x.Log!.Id, Order = n, Start = x.Item.Start, Offset = x.Item.Offset })
            .ToList();
        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<bool> UpdateAsync(string publicId, string title, bool isPublic, CancellationToken ct)
        => await db.Comparisons.Where(c => c.PublicId == publicId).ExecuteUpdateAsync(s => s
            .SetProperty(c => c.Title, string.IsNullOrWhiteSpace(title) ? "Vergleich" : title.Trim())
            .SetProperty(c => c.IsPublic, isPublic)
            .SetProperty(c => c.UpdatedUtc, DateTime.UtcNow), ct) > 0;

    public async Task<bool> DeleteAsync(string publicId, CancellationToken ct)
        => await db.Comparisons.Where(c => c.PublicId == publicId).ExecuteDeleteAsync(ct) > 0;

    /// <summary>Deletes the comparisons with these public ids (the choice of the list); the logs stay. Answers how many there were.</summary>
    public async Task<int> DeleteManyAsync(IEnumerable<string> publicIds, CancellationToken ct)
    {
        var wanted = publicIds.Distinct().ToList();
        return await db.Comparisons.Where(c => wanted.Contains(c.PublicId)).ExecuteDeleteAsync(ct);
    }

    /// <summary>The released logs one may add to a comparison, newest first.</summary>
    public Task<List<LogEntry>> CandidatesAsync(CancellationToken ct)
        => db.Logs.AsNoTracking().Where(l => l.Status == LogStatus.Released)
            .OrderByDescending(l => l.RecordedAt ?? l.CreatedUtc).ThenByDescending(l => l.Id).Take(500).ToListAsync(ct);

    private static string NewPublicId()
        => RandomNumberGenerator.GetString("abcdefghijkmnopqrstuvwxyzABCDEFGHJKLMNPQRSTUVWXYZ23456789", 14);
}
