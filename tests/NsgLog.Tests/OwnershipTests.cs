using System.Text;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using NsgLog.Web.Data;
using NsgLog.Web.Infrastructure;
using NsgLog.Web.Services;
using NsgLog.Web.Storage;

namespace NsgLog.Tests;

/// <summary>Owners in the services: import, lists, bulk actions, comparisons and merging across owners (on a database in a temporary folder).</summary>
public sealed class OwnershipTests : IAsyncLifetime
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"nsglog-own-{Guid.NewGuid():N}");
    private NsgPaths _paths = null!;
    private AppDbContext _db = null!;
    private LogService _logs = null!;
    private ComparisonService _comparisons = null!;
    private int _anna, _ben;

    // A log with a VIN line, a map and a GPS position.
    private const string Csv = """
        #VIN: WBA0000000TEST
        Time,RPM,Speed,Latitude,Longitude
        0,1000,10,48.1,11.5
        0.1,1100,11,48.1,11.5
        0.2,1200,12,48.1,11.5
        0.3,1300,13,48.1,11.5
        """;

    public async Task InitializeAsync()
    {
        _paths = new NsgPaths(_root);
        _paths.EnsureDirectories();
        _db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(_paths.ConnectionString + ";Pooling=False").Options);
        await _db.Database.EnsureCreatedAsync();
        _db.Users.AddRange(new User { UserName = "anna", DisplayName = "Anna" }, new User { UserName = "ben", DisplayName = "Ben", DefaultVisibility = Visibility.Public });
        await _db.SaveChangesAsync();
        _anna = (await _db.Users.SingleAsync(u => u.UserName == "anna")).Id;
        _ben = (await _db.Users.SingleAsync(u => u.UserName == "ben")).Id;
        _logs = new LogService(_db, new SeriesStore(_paths), _paths, NullLogger<LogService>.Instance);
        _comparisons = new ComparisonService(_db);
    }

    public async Task DisposeAsync()
    {
        await _db.DisposeAsync();
        SqliteConnection.ClearAllPools();
        Directory.Delete(_root, recursive: true);
    }

    private async Task<LogEntry> ImportAsync(int owner, Visibility visibility, string name = "a.csv", string? csv = null)
    {
        var result = await _logs.ImportAsync(new MemoryStream(Encoding.UTF8.GetBytes(csv ?? Csv)), name, release: true, owner, visibility, CancellationToken.None);
        return result.Log ?? result.Duplicate ?? throw new InvalidOperationException(result.Error);
    }

    [Fact]
    public async Task The_same_file_is_a_duplicate_only_for_the_same_owner()
    {
        var first = await ImportAsync(_anna, Visibility.Private);
        var again = await _logs.ImportAsync(new MemoryStream(Encoding.UTF8.GetBytes(Csv)), "a.csv", true, _anna, Visibility.Private, CancellationToken.None);
        var other = await _logs.ImportAsync(new MemoryStream(Encoding.UTF8.GetBytes(Csv)), "a.csv", true, _ben, Visibility.Private, CancellationToken.None);

        Assert.Equal(first.Id, again.Duplicate?.Id);
        Assert.NotNull(other.Log);
        Assert.Equal(_ben, other.Log!.OwnerId);
    }

    [Fact]
    public async Task Lists_and_bulk_actions_stay_with_the_owner()
    {
        var annaPrivate = await ImportAsync(_anna, Visibility.Private, "p.csv", Csv + "\n0.4,1400,14,48.1,11.5");
        var annaShared = await ImportAsync(_anna, Visibility.Users, "s.csv");

        Assert.Equal(2, (await _logs.ListAsync(_anna, LogStatus.Released, null, CancellationToken.None)).Count);
        Assert.Empty(await _logs.ListAsync(_ben, LogStatus.Released, null, CancellationToken.None));
        Assert.Equal([annaShared.PublicId], (await _logs.ListOthersAsync(_ben, null, CancellationToken.None)).Select(l => l.PublicId));

        // Ben may not delete Anna's logs, not even with their links.
        Assert.Equal(0, await _logs.DeleteManyAsync(_ben, [annaPrivate.PublicId, annaShared.PublicId], CancellationToken.None));
        Assert.Equal(2, await _db.Logs.CountAsync());
    }

    [Fact]
    public async Task A_comparison_takes_only_logs_its_owner_may_see()
    {
        var annaPrivate = await ImportAsync(_anna, Visibility.Private, "p.csv", Csv + "\n0.4,1400,14,48.1,11.5");
        var annaShared = await ImportAsync(_anna, Visibility.Users, "s.csv");
        var benOwn = await ImportAsync(_ben, Visibility.Private, "b.csv");

        var comparison = await _comparisons.CreateAsync(_ben, [annaPrivate.PublicId, annaShared.PublicId, benOwn.PublicId], CancellationToken.None);
        Assert.NotNull(comparison);
        Assert.Equal(Visibility.Private, comparison!.Visibility);
        Assert.Equal([annaShared.Id, benOwn.Id], comparison.Items.OrderBy(i => i.Order).Select(i => i.LogId));

        // Anna cannot change or delete Ben's comparison.
        Assert.False(await _comparisons.UpdateAsync(_anna, comparison.PublicId, "x", Visibility.Public, CancellationToken.None));
        Assert.False(await _comparisons.DeleteAsync(_anna, comparison.PublicId, CancellationToken.None));
        Assert.True(await _comparisons.UpdateAsync(_ben, comparison.PublicId, "Mein Vergleich", Visibility.Public, CancellationToken.None));
        var saved = await _db.Comparisons.AsNoTracking().SingleAsync();
        Assert.Equal((Visibility.Public, true), (saved.Visibility, saved.IsPublic));
    }

    [Fact]
    public async Task A_merged_log_gets_nothing_private_of_another_owner_and_is_not_more_open_than_it()
    {
        var annaShared = await ImportAsync(_anna, Visibility.Users, "s.csv");
        var benOwn = await ImportAsync(_ben, Visibility.Private, "b.csv", Csv.Replace("WBA0000000TEST", "WBA1111111BEN0") + "\n0.4,1400,14,48.1,11.5");

        var merged = await _logs.MergeAsync([new(annaShared.PublicId, 0, 0), new(benOwn.PublicId, 0, 0)], _ben, CancellationToken.None);

        Assert.NotNull(merged);
        Assert.Equal(_ben, merged!.OwnerId);
        // Ben's profile says Public, Anna shared hers with the users only.
        Assert.Equal(Visibility.Users, merged.Visibility);
        // Ben's own position and VIN stay, Anna's do not come along.
        Assert.Equal(2, merged.Channels.Count(c => PrivateChannels.IsPrivate(c.Name)));
        Assert.DoesNotContain("WBA0000000TEST", merged.MetadataJson);
        Assert.Contains("WBA1111111BEN0", merged.MetadataJson);

        // The same with the map, which MHD names in a column of its own.
        const string mhd = "Time,RPM,MHD 2.5 N55 annas_map_v4.mhd\n0,1000,0\n0.1,1100,0\n0.2,1200,0\n0.3,1300,0\n";
        var annaMap = await ImportAsync(_anna, Visibility.Users, "m.csv", mhd);
        Assert.Contains("annas_map_v4", annaMap.MetadataJson);
        var withMap = await _logs.MergeAsync([new(annaMap.PublicId, 0, 0), new(benOwn.PublicId, 0, 0)], _ben, CancellationToken.None);
        Assert.DoesNotContain("annas_map_v4", withMap!.MetadataJson);
        Assert.Null(withMap.MapName);

        // Up to 0.3.0 that column became a channel: it does not come along either, and only the owner gets it.
        var old = await _db.Logs.Include(l => l.Channels).SingleAsync(l => l.Id == annaMap.Id);
        old.Channels.Single(c => c.Name == "RPM").Name = "MHD 2.5 N55 annas_map_v4.mhd";
        await _db.SaveChangesAsync();
        var withOld = await _logs.MergeAsync([new(annaMap.PublicId, 0, 0), new(annaShared.PublicId, 0, 0), new(benOwn.PublicId, 0, 0)], _ben, CancellationToken.None);
        Assert.DoesNotContain(withOld!.Channels, c => (c.Name + c.Header).Contains("annas_map_v4"));

        // A private log of Anna cannot be merged by Ben at all.
        var annaPrivate = await ImportAsync(_anna, Visibility.Private, "p.csv", Csv + "\n0.4,1400,14,48.1,11.6\n0.5,1500,15,48.1,11.6");
        Assert.Null(await _logs.MergeAsync([new(annaPrivate.PublicId, 0, 0), new(annaShared.PublicId, 0, 0)], _ben, CancellationToken.None));
    }
}
