using System.Globalization;
using System.Security.Claims;
using NsgLog.Web.Data;

namespace NsgLog.Web.Services;

/// <summary>What someone may do with a log or a comparison (MatCan's levels): nothing, look at it, or everything its owner may.</summary>
public enum AccessLevel
{
    None = 0,
    View = 1,
    Manage = 2,
}

/// <summary>Who asks: a signed-in user (by id) or a guest. The role does not matter here: an administrator sees what any user sees.</summary>
public readonly record struct Viewer(int? UserId)
{
    public static readonly Viewer Guest = new(null);

    public bool IsSignedIn => UserId is not null;

    /// <summary>The user of a request (the claim NameIdentifier of nsgLog's cookie); a guest without it.</summary>
    public static Viewer Of(ClaimsPrincipal principal)
        => principal.Identity?.IsAuthenticated == true
           && int.TryParse(principal.FindFirstValue(ClaimTypes.NameIdentifier), NumberStyles.None, CultureInfo.InvariantCulture, out var id)
            ? new Viewer(id)
            : Guest;
}

/// <summary>
/// The one check behind every page, list and data request (docs/MEHRBENUTZER.md). The owner manages; anyone else may look at a released log
/// or a comparison when its visibility lets them (Users: signed in, Public: everyone); a draft is its owner's alone. Something one may not
/// see answers like something that is not there (404), so links cannot be tried out.
/// </summary>
public static class Access
{
    public static AccessLevel Of(LogEntry log, Viewer viewer)
        => Of(log.OwnerId, log.Status == LogStatus.Released, log.Visibility, viewer);

    public static AccessLevel Of(Comparison comparison, Viewer viewer)
        => Of(comparison.OwnerId, released: true, comparison.Visibility, viewer);

    public static AccessLevel Of(int ownerId, bool released, Visibility visibility, Viewer viewer)
    {
        if (viewer.UserId is { } id && id == ownerId) return AccessLevel.Manage;
        if (!released) return AccessLevel.None;
        return visibility switch
        {
            Visibility.Public => AccessLevel.View,
            Visibility.Users when viewer.IsSignedIn => AccessLevel.View,
            _ => AccessLevel.None,
        };
    }

    public static bool CanView(LogEntry log, Viewer viewer) => Of(log, viewer) >= AccessLevel.View;

    public static bool CanManage(LogEntry log, Viewer viewer) => Of(log, viewer) == AccessLevel.Manage;

    public static bool CanView(Comparison comparison, Viewer viewer) => Of(comparison, viewer) >= AccessLevel.View;

    public static bool CanManage(Comparison comparison, Viewer viewer) => Of(comparison, viewer) == AccessLevel.Manage;

    /// <summary>
    /// A log as part of a comparison: shown when the viewer may see the log itself, or when it is a released log of the comparison's owner and
    /// the viewer may see the comparison (so the owner can share a comparison of his private logs). Another owner's log never gets more
    /// visible through a comparison.
    /// </summary>
    public static bool CanViewIn(LogEntry log, Comparison comparison, Viewer viewer)
        => CanView(log, viewer)
           || (log.OwnerId == comparison.OwnerId && log.Status == LogStatus.Released && CanView(comparison, viewer));

    /// <summary>Where the place (GPS) and the VIN of a log show: only for its owner, not for other users and guests.</summary>
    public static bool SeesPrivateData(LogEntry log, Viewer viewer) => viewer.UserId is { } id && id == log.OwnerId;

    /// <summary>The logs the viewer may see, for the database: his own (also drafts) and the released ones of others he may see.</summary>
    public static IQueryable<LogEntry> VisibleTo(this IQueryable<LogEntry> logs, Viewer viewer)
        => viewer.UserId is { } id
            ? logs.Where(l => l.OwnerId == id || (l.Status == LogStatus.Released && l.Visibility != Visibility.Private))
            : logs.Where(l => l.Status == LogStatus.Released && l.Visibility == Visibility.Public);

    /// <summary>The comparisons the viewer may see.</summary>
    public static IQueryable<Comparison> VisibleTo(this IQueryable<Comparison> comparisons, Viewer viewer)
        => viewer.UserId is { } id
            ? comparisons.Where(c => c.OwnerId == id || c.Visibility != Visibility.Private)
            : comparisons.Where(c => c.Visibility == Visibility.Public);

    /// <summary>
    /// The most open visibility a merged log may have: as open as its merger wants (<paramref name="wanted"/>), but never more open than the
    /// most closed log of another owner in it.
    /// </summary>
    public static Visibility MergedVisibility(Visibility wanted, int merger, IEnumerable<LogEntry> sources)
    {
        var result = wanted;
        foreach (var log in sources)
        {
            if (log.OwnerId != merger && log.Visibility < result) result = log.Visibility;
        }

        return result;
    }

    /// <summary>The name of a visibility as the pages show it.</summary>
    public static string Label(Visibility visibility) => visibility switch
    {
        Visibility.Users => "Benutzer",
        Visibility.Public => "Öffentlich",
        _ => "Privat",
    };
}
