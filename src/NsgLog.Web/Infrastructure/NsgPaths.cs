namespace NsgLog.Web.Infrastructure;

/// <summary>
/// Where nsgLog keeps its data: <c>/data</c> in the container (<c>NSGLOG_DATA_DIR</c>), <c>&lt;content root&gt;/appdata</c> on a development machine.
/// The database, the original files of the logs, the measured values per log and the keys of the cookies.
/// </summary>
public sealed class NsgPaths(string dataRoot)
{
    public string DataRoot { get; } = Path.GetFullPath(dataRoot);
    public string DatabaseFile => Path.Combine(DataRoot, "nsglog.db");
    public string FilesDirectory => Path.Combine(DataRoot, "files");
    public string SeriesDirectory => Path.Combine(DataRoot, "series");
    public string KeysDirectory => Path.Combine(DataRoot, "keys");
    public string ConnectionString => $"Data Source={DatabaseFile}";

    public static NsgPaths Resolve(IConfiguration configuration, string contentRoot)
        => new(configuration["NSGLOG_DATA_DIR"] is { Length: > 0 } dir ? dir : Path.Combine(contentRoot, "appdata"));

    public void EnsureDirectories()
    {
        foreach (var dir in new[] { DataRoot, FilesDirectory, SeriesDirectory, KeysDirectory })
        {
            Directory.CreateDirectory(dir);
        }
    }

    public string OriginalFile(int logId) => Path.Combine(FilesDirectory, $"{logId}.orig");
    public string SeriesFile(int logId) => Path.Combine(SeriesDirectory, $"{logId}.bin");
}
