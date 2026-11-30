using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using NsgLog.Web.Data;

namespace NsgLog.Web.Services;

/// <summary>What the page of a comparison sends when it saves: the logs with their start and offset, the channels and the x axis.</summary>
public sealed record ComparisonState(string? Title, string? XAxis, IReadOnlyList<string> Channels, IReadOnlyList<ComparisonItemState> Items);
public sealed record ComparisonItemState(string LogPublicId, double Start, double Offset);

/// <summary>
/// The saved comparisons: create, read, save, delete. A comparison belongs to the one who made it; only he changes it, and only logs he may
/// see go into it (his own and the released ones others share).
/// </summary>
public sealed class ComparisonService(AppDbContext db)
{
    public const int MaxLogs = 8;

    /// <summary>The comparisons of one owner, the last changed first.</summary>
    public Task<List<Comparison>> ListAsync(int ownerId, CancellationToken ct)
        => db.Comparisons.AsNoTracking().Where(c => c.OwnerId == ownerId).Include(c => c.Items).ThenInclude(i => i.Log)
            .OrderByDescending(c => c.UpdatedUtc).ToListAsync(ct);

    /// <summary>The comparison of a link with its logs and owner. The caller checks with <see cref="Access"/> who may see it and which of its logs.</summary>
    public Task<Comparison?> FindAsync(string publicId, CancellationToken ct)
        => db.Comparisons.Include(c => c.Owner)
            .Include(c => c.Items.OrderBy(i => i.Order)).ThenInclude(i => i.Log).ThenInclude(l => l!.Channels.OrderBy(ch => ch.Index))
            .Include(c => c.Items.OrderBy(i => i.Order)).ThenInclude(i => i.Log).ThenInclude(l => l!.Owner)
            .AsSplitQuery().FirstOrDefaultAsync(c => c.PublicId == publicId, ct);

    /// <summary>A new, private comparison of the given logs (in this order) that its owner may see, named after the moment it was made.</summary>
    public async Task<Comparison?> CreateAsync(int ownerId, IEnumerable<string> logPublicIds, CancellationToken ct)
    {
        var ids = logPublicIds.Distinct().Take(MaxLogs).ToList();
        var logs = await db.Logs.VisibleTo(new Viewer(ownerId)).Where(l => ids.Contains(l.PublicId)).ToListAsync(ct);
        if (logs.Count == 0) return null;
        var comparison = new Comparison
        {
            PublicId = NewPublicId(),
            Title = "Vergleich " + DateTime.Now.ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture),
            OwnerId = ownerId,
            Visibility = Visibility.Private,
            Items = ids.Select(id => logs.FirstOrDefault(l => l.PublicId == id)).OfType<LogEntry>()
                .Select((l, n) => new ComparisonItem { LogId = l.Id, Order = n }).ToList(),
        };
        db.Comparisons.Add(comparison);
        await db.SaveChangesAsync(ct);
        return comparison;
    }

    /// <summary>Replaces what the comparison of <paramref name="ownerId"/> shows with what the page sends. Logs he may not see are left out.</summary>
    public async Task<bool> SaveAsync(int ownerId, string publicId, ComparisonState state, CancellationToken ct)
    {
        var comparison = await db.Comparisons.Include(c => c.Items).FirstOrDefaultAsync(c => c.PublicId == publicId && c.OwnerId == ownerId, ct);
        if (comparison is null) return false;
        var wanted = state.Items.Select(i => i.LogPublicId).Distinct().Take(MaxLogs).ToList();
        var logs = await db.Logs.VisibleTo(new Viewer(ownerId)).Where(l => wanted.Contains(l.PublicId))
            .Select(l => new { l.Id, l.PublicId }).ToListAsync(ct);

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

    /// <summary>Title and visibility of a comparison of <paramref name="ownerId"/>.</summary>
    public async Task<bool> UpdateAsync(int ownerId, string publicId, string title, Visibility visibility, CancellationToken ct)
    {
        if (!Enum.IsDefined(visibility)) visibility = Visibility.Private;
        return await db.Comparisons.Where(c => c.PublicId == publicId && c.OwnerId == ownerId).ExecuteUpdateAsync(s => s
            .SetProperty(c => c.Title, string.IsNullOrWhiteSpace(title) ? "Vergleich" : title.Trim())
            .SetProperty(c => c.Visibility, visibility)
            .SetProperty(c => c.IsPublic, visibility == Visibility.Public)
            .SetProperty(c => c.UpdatedUtc, DateTime.UtcNow), ct) > 0;
    }

    public async Task<bool> DeleteAsync(int ownerId, string publicId, CancellationToken ct)
        => await db.Comparisons.Where(c => c.PublicId == publicId && c.OwnerId == ownerId).ExecuteDeleteAsync(ct) > 0;

    /// <summary>Deletes the comparisons of <paramref name="ownerId"/> with these public ids (the choice of the list); the logs stay. Answers how many there were.</summary>
    public async Task<int> DeleteManyAsync(int ownerId, IEnumerable<string> publicIds, CancellationToken ct)
    {
        var wanted = publicIds.Distinct().ToList();
        return await db.Comparisons.Where(c => c.OwnerId == ownerId && wanted.Contains(c.PublicId)).ExecuteDeleteAsync(ct);
    }

    /// <summary>The released logs a user may add to his comparison (his own and those others share with him), newest first.</summary>
    public Task<List<LogEntry>> CandidatesAsync(int userId, CancellationToken ct)
        => db.Logs.AsNoTracking().VisibleTo(new Viewer(userId)).Include(l => l.Owner).Where(l => l.Status == LogStatus.Released)
            .OrderByDescending(l => l.RecordedAt ?? l.CreatedUtc).ThenByDescending(l => l.Id).Take(500).ToListAsync(ct);

    private static string NewPublicId()
        => RandomNumberGenerator.GetString("abcdefghijkmnopqrstuvwxyzABCDEFGHJKLMNPQRSTUVWXYZ23456789", 14);
}
