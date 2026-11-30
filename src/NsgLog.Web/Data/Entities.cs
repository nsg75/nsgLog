namespace NsgLog.Web.Data;

/// <summary>A person who may sign in. Every log and comparison belongs to one person (its owner); an administrator sees the users, not their private logs.</summary>
public sealed class User
{
    public int Id { get; set; }
    public string UserName { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string? Email { get; set; }
    /// <summary>Null: no local password (signs in through MatIdentity only).</summary>
    public string? PasswordHash { get; set; }
    /// <summary>The <c>sub</c> of MatIdentity once the account is linked.</summary>
    public string? ExternalSubject { get; set; }
    public string Role { get; set; } = Roles.User;
    /// <summary>The visibility a new log of this person gets (the profile changes it).</summary>
    public Visibility DefaultVisibility { get; set; } = Visibility.Private;
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
}

public static class Roles
{
    public const string Admin = "Admin";
    public const string User = "User";
}

/// <summary>Who sees a log or a comparison besides its owner (the three steps of sharing in MatCan).</summary>
public enum Visibility
{
    /// <summary>Only the owner.</summary>
    Private = 0,
    /// <summary>Every signed-in user of nsgLog (listed under "Von anderen").</summary>
    Users = 1,
    /// <summary>Everyone with the link, also without signing in (never listed for them).</summary>
    Public = 2,
}

/// <summary>A sign-in. The cookie names it; a session that ended (sign-out, back-channel logout of MatIdentity) signs the next request out.</summary>
public sealed class UserSession
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public int UserId { get; set; }
    public User? User { get; set; }
    /// <summary>The claim <c>sid</c> of MatIdentity's ID token, for the back-channel logout.</summary>
    public string? IdentitySessionId { get; set; }
    /// <summary>The ID token of the sign-in, sent as <c>id_token_hint</c> when signing out at MatIdentity.</summary>
    public string? IdToken { get; set; }
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    public DateTime ExpiresUtc { get; set; }
    public DateTime? EndedUtc { get; set; }
}

public enum LogStatus
{
    /// <summary>Imported, waiting to be released: not in the list of logs yet.</summary>
    Draft = 0,
    Released = 1,
}

/// <summary>One log: what was read from its file. The measured values are in the series file of the log (<see cref="Storage.SeriesStore"/>).</summary>
public sealed class LogEntry
{
    public int Id { get; set; }
    /// <summary>The part of the public address (<c>/l/{PublicId}</c>): random, not guessable.</summary>
    public string PublicId { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string OriginalFileName { get; set; } = string.Empty;
    /// <summary>SHA-256 of the file as uploaded: the same file is not imported twice. Null for a cut-out.</summary>
    public string? FileSha256 { get; set; }
    public long FileSize { get; set; }
    public LogStatus Status { get; set; } = LogStatus.Draft;
    /// <summary>Who uploaded, cut out or merged it.</summary>
    public int OwnerId { get; set; }
    public User? Owner { get; set; }
    public Visibility Visibility { get; set; } = Visibility.Private;
    /// <summary>The switch of version 0.x, kept because older databases have the column: mirrors <see cref="Visibility"/> == Public.</summary>
    public bool IsPublic { get; set; }
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    /// <summary>When it was recorded (local time of the logger, read from the file name when it has one).</summary>
    public DateTime? RecordedAt { get; set; }
    public double Duration { get; set; }
    /// <summary>The usual time between two rows (median), in seconds.</summary>
    public double SampleInterval { get; set; }
    public int SampleCount { get; set; }
    public int ChannelCount { get; set; }
    /// <summary>The time of the first row in the file (the times in the series start at 0).</summary>
    public double TimeOffset { get; set; }
    /// <summary>The logger, when the format was recognised (e.g. "MHD 5.24").</summary>
    public string? Source { get; set; }
    /// <summary>The map or tune, when the format names it.</summary>
    public string? MapName { get; set; }
    /// <summary>The lines <c>#Key: Value</c> at the top of the file, as a JSON object.</summary>
    public string MetadataJson { get; set; } = "{}";
    public string? Notes { get; set; }
    /// <summary>A cut-out: the log it was cut from, and the range there (seconds of that log).</summary>
    public int? SourceLogId { get; set; }
    public double? RangeStart { get; set; }
    public double? RangeEnd { get; set; }
    public List<LogChannel> Channels { get; set; } = [];
}

/// <summary>A saved comparison of several logs: which logs, where each one starts and how far it is shifted, the channels and the x axis.</summary>
public sealed class Comparison
{
    public int Id { get; set; }
    /// <summary>The part of the public address (<c>/v/{PublicId}</c>).</summary>
    public string PublicId { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    /// <summary>Who made it.</summary>
    public int OwnerId { get; set; }
    public User? Owner { get; set; }
    public Visibility Visibility { get; set; } = Visibility.Private;
    /// <summary>The switch of version 0.x, kept because older databases have the column: mirrors <see cref="Visibility"/> == Public.</summary>
    public bool IsPublic { get; set; }
    /// <summary>The channel on the x axis (its name, e.g. "RPM"); null = the time.</summary>
    public string? XAxis { get; set; }
    /// <summary>The names of the channels shown, as a JSON array.</summary>
    public string ChannelsJson { get; set; } = "[]";
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedUtc { get; set; } = DateTime.UtcNow;
    public List<ComparisonItem> Items { get; set; } = [];
}

/// <summary>One log in a comparison: it is drawn from <see cref="Start"/> on (seconds of the log), at x = time − start + offset.</summary>
public sealed class ComparisonItem
{
    public int Id { get; set; }
    public int ComparisonId { get; set; }
    public int LogId { get; set; }
    public LogEntry? Log { get; set; }
    public int Order { get; set; }
    public double Start { get; set; }
    public double Offset { get; set; }
}

public enum ChannelKind
{
    Number = 0,
    /// <summary>Text values: stored as the index of the value in <see cref="LogChannel.LabelsJson"/>, drawn as steps.</summary>
    Text = 1,
}

/// <summary>One column of a log, read from the header of its file.</summary>
public sealed class LogChannel
{
    public int Id { get; set; }
    public int LogId { get; set; }
    /// <summary>The position in the series file (0 = the first channel after the time).</summary>
    public int Index { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Unit { get; set; }
    /// <summary>The header as it was in the file.</summary>
    public string Header { get; set; } = string.Empty;
    public ChannelKind Kind { get; set; }
    /// <summary>The same value in every row (or no value): hidden by default.</summary>
    public bool IsConstant { get; set; }
    public double? Min { get; set; }
    public double? Max { get; set; }
    public string? LabelsJson { get; set; }
}
