using Microsoft.EntityFrameworkCore;

namespace NsgLog.Web.Data;

/// <summary>What a database of an earlier version needs once its new columns are there.</summary>
public static class DataFixups
{
    /// <summary>
    /// Version 0.5 gave logs and comparisons an owner and a visibility. The ones that were there before belong to the first person who signs in
    /// through MatIdentity (an administrator first; the one who used nsgLog until then), else the local administrator, and their visibility
    /// comes from the switch "Öffentlich" of before.
    /// </summary>
    public static async Task OwnersAndVisibilityAsync(AppDbContext db, IReadOnlyList<string> added, ILogger logger, CancellationToken ct = default)
    {
        var owner = await db.Users
            .OrderBy(u => u.ExternalSubject == null).ThenBy(u => u.Role != Roles.Admin).ThenBy(u => u.Id).Select(u => (int?)u.Id).FirstOrDefaultAsync(ct);
        if (owner is null) return;

        var logs = await db.Logs.Where(l => l.OwnerId == 0).ExecuteUpdateAsync(s => s.SetProperty(l => l.OwnerId, owner.Value), ct);
        var comparisons = await db.Comparisons.Where(c => c.OwnerId == 0).ExecuteUpdateAsync(s => s.SetProperty(c => c.OwnerId, owner.Value), ct);
        if (added.Contains("Logs.Visibility"))
        {
            await db.Logs.ExecuteUpdateAsync(s => s.SetProperty(l => l.Visibility, l => l.IsPublic ? Visibility.Public : Visibility.Private), ct);
        }

        if (added.Contains("Comparisons.Visibility"))
        {
            await db.Comparisons.ExecuteUpdateAsync(s => s.SetProperty(c => c.Visibility, c => c.IsPublic ? Visibility.Public : Visibility.Private), ct);
        }

        if (logs + comparisons > 0) logger.LogInformation("Gave {Logs} logs and {Comparisons} comparisons without owner to user {Owner}", logs, comparisons, owner);
    }
}
