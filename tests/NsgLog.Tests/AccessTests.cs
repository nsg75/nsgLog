using NsgLog.Web.Data;
using NsgLog.Web.Services;

namespace NsgLog.Tests;

/// <summary>Every combination of owner, another user and a guest with the three visibilities, for a draft and a released log.</summary>
public sealed class AccessTests
{
    private const int Owner = 1;
    private static readonly Viewer OwnerViewer = new(Owner);
    private static readonly Viewer Other = new(2);

    private static LogEntry Log(Visibility visibility, LogStatus status = LogStatus.Released, int owner = Owner)
        => new() { OwnerId = owner, Visibility = visibility, Status = status };

    [Theory]
    [InlineData(Visibility.Private, AccessLevel.Manage, AccessLevel.None, AccessLevel.None)]
    [InlineData(Visibility.Users, AccessLevel.Manage, AccessLevel.View, AccessLevel.None)]
    [InlineData(Visibility.Public, AccessLevel.Manage, AccessLevel.View, AccessLevel.View)]
    public void A_released_log(Visibility visibility, AccessLevel owner, AccessLevel other, AccessLevel guest)
    {
        var log = Log(visibility);
        Assert.Equal(owner, Access.Of(log, OwnerViewer));
        Assert.Equal(other, Access.Of(log, Other));
        Assert.Equal(guest, Access.Of(log, Viewer.Guest));
    }

    [Theory]
    [InlineData(Visibility.Private)]
    [InlineData(Visibility.Users)]
    [InlineData(Visibility.Public)]
    public void A_draft_is_its_owners_alone(Visibility visibility)
    {
        var log = Log(visibility, LogStatus.Draft);
        Assert.Equal(AccessLevel.Manage, Access.Of(log, OwnerViewer));
        Assert.Equal(AccessLevel.None, Access.Of(log, Other));
        Assert.Equal(AccessLevel.None, Access.Of(log, Viewer.Guest));
    }

    [Theory]
    [InlineData(Visibility.Private, AccessLevel.None, AccessLevel.None)]
    [InlineData(Visibility.Users, AccessLevel.View, AccessLevel.None)]
    [InlineData(Visibility.Public, AccessLevel.View, AccessLevel.View)]
    public void A_comparison(Visibility visibility, AccessLevel other, AccessLevel guest)
    {
        var comparison = new Comparison { OwnerId = Owner, Visibility = visibility };
        Assert.Equal(AccessLevel.Manage, Access.Of(comparison, OwnerViewer));
        Assert.Equal(other, Access.Of(comparison, Other));
        Assert.Equal(guest, Access.Of(comparison, Viewer.Guest));
    }

    [Fact]
    public void A_public_comparison_shows_the_private_logs_of_its_owner_but_never_those_of_others()
    {
        var comparison = new Comparison { OwnerId = Owner, Visibility = Visibility.Public };
        var own = Log(Visibility.Private);
        var ownDraft = Log(Visibility.Private, LogStatus.Draft);
        var foreignUsers = Log(Visibility.Users, owner: 3);
        var foreignPublic = Log(Visibility.Public, owner: 3);

        Assert.True(Access.CanViewIn(own, comparison, Viewer.Guest));
        Assert.True(Access.CanViewIn(own, comparison, Other));
        Assert.False(Access.CanViewIn(ownDraft, comparison, Other));
        Assert.False(Access.CanViewIn(foreignUsers, comparison, Viewer.Guest));
        Assert.True(Access.CanViewIn(foreignUsers, comparison, Other));
        Assert.True(Access.CanViewIn(foreignPublic, comparison, Viewer.Guest));

        // The log's owner sees his log in someone else's comparison; a private comparison shows nothing to others.
        Assert.True(Access.CanViewIn(foreignUsers, comparison, new Viewer(3)));
        var closed = new Comparison { OwnerId = Owner, Visibility = Visibility.Private };
        Assert.False(Access.CanViewIn(own, closed, Other));
    }

    [Fact]
    public void Place_and_VIN_only_for_the_owner()
    {
        var log = Log(Visibility.Public);
        Assert.True(Access.SeesPrivateData(log, OwnerViewer));
        Assert.False(Access.SeesPrivateData(log, Other));
        Assert.False(Access.SeesPrivateData(log, Viewer.Guest));
    }

    [Fact]
    public void A_merged_log_is_never_more_open_than_a_foreign_source()
    {
        LogEntry[] own = [Log(Visibility.Private), Log(Visibility.Private)];
        Assert.Equal(Visibility.Public, Access.MergedVisibility(Visibility.Public, Owner, own));
        LogEntry[] mixed = [Log(Visibility.Private), Log(Visibility.Users, owner: 3), Log(Visibility.Public, owner: 4)];
        Assert.Equal(Visibility.Users, Access.MergedVisibility(Visibility.Public, Owner, mixed));
        Assert.Equal(Visibility.Private, Access.MergedVisibility(Visibility.Private, Owner, mixed));
    }

    [Fact]
    public void The_database_filter_answers_like_the_check()
    {
        var logs = new List<LogEntry>();
        var id = 0;
        foreach (var owner in new[] { Owner, 2, 3 })
        foreach (var status in new[] { LogStatus.Draft, LogStatus.Released })
        foreach (var visibility in Enum.GetValues<Visibility>())
        {
            logs.Add(new LogEntry { Id = ++id, OwnerId = owner, Status = status, Visibility = visibility });
        }

        foreach (var viewer in new[] { OwnerViewer, Other, Viewer.Guest })
        {
            var filtered = logs.AsQueryable().VisibleTo(viewer).Select(l => l.Id).ToList();
            Assert.Equal(logs.Where(l => Access.CanView(l, viewer)).Select(l => l.Id).ToList(), filtered);
        }
    }

    [Fact]
    public void The_viewer_of_a_request()
    {
        var signedIn = new System.Security.Claims.ClaimsPrincipal(new System.Security.Claims.ClaimsIdentity(
            [new System.Security.Claims.Claim(System.Security.Claims.ClaimTypes.NameIdentifier, "7")], "test"));
        Assert.Equal(new Viewer(7), Viewer.Of(signedIn));
        Assert.Equal(Viewer.Guest, Viewer.Of(new System.Security.Claims.ClaimsPrincipal(new System.Security.Claims.ClaimsIdentity())));
    }
}
