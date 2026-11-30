using System.Runtime.InteropServices;
using NsgLog.Web.Infrastructure;

namespace NsgLog.Web.Storage;

/// <summary>
/// The measured values of a log, one file per log (<c>series/{id}.bin</c>), so that a view reads only the channels it shows:
/// <c>"NSGS"</c>, version, rows, channels (int32 each), then the times (float64 × rows), then each channel (float32 × rows, NaN = no value).
/// </summary>
public sealed class SeriesStore(NsgPaths paths)
{
    private const int HeaderSize = 16;
    private static readonly byte[] Magic = "NSGS"u8.ToArray();

    public async Task WriteAsync(int logId, double[] time, IReadOnlyList<float[]> channels, CancellationToken ct)
    {
        var file = paths.SeriesFile(logId);
        var temp = file + ".tmp";
        await using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16, useAsync: true))
        {
            var header = new byte[HeaderSize];
            Magic.CopyTo(header, 0);
            BitConverter.TryWriteBytes(header.AsSpan(4), 1);
            BitConverter.TryWriteBytes(header.AsSpan(8), time.Length);
            BitConverter.TryWriteBytes(header.AsSpan(12), channels.Count);
            await stream.WriteAsync(header, ct);
            await stream.WriteAsync(MemoryMarshal.AsBytes(time.AsSpan()).ToArray(), ct);
            foreach (var values in channels)
            {
                if (values.Length != time.Length) throw new ArgumentException("Every channel needs one value per row.");
                await stream.WriteAsync(MemoryMarshal.AsBytes(values.AsSpan()).ToArray(), ct);
            }
        }

        File.Move(temp, file, overwrite: true);
    }

    /// <summary>The times and the asked channels (by their index); an index the file does not have is left out.</summary>
    public async Task<SeriesData> ReadAsync(int logId, IEnumerable<int> channelIndexes, CancellationToken ct)
    {
        await using var stream = new FileStream(paths.SeriesFile(logId), FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, useAsync: true);
        var header = new byte[HeaderSize];
        await stream.ReadExactlyAsync(header, ct);
        if (!header.AsSpan(0, 4).SequenceEqual(Magic)) throw new InvalidDataException($"Series file of log {logId} is damaged.");
        var rows = BitConverter.ToInt32(header, 8);
        var count = BitConverter.ToInt32(header, 12);

        var timeBytes = new byte[rows * sizeof(double)];
        await stream.ReadExactlyAsync(timeBytes, ct);
        var time = MemoryMarshal.Cast<byte, double>(timeBytes).ToArray();

        var result = new Dictionary<int, float[]>();
        foreach (var index in channelIndexes.Distinct().Where(i => i >= 0 && i < count))
        {
            stream.Position = HeaderSize + (long)rows * sizeof(double) + (long)index * rows * sizeof(float);
            var bytes = new byte[rows * sizeof(float)];
            await stream.ReadExactlyAsync(bytes, ct);
            result[index] = MemoryMarshal.Cast<byte, float>(bytes).ToArray();
        }

        return new SeriesData(time, result, count);
    }

    public void Delete(int logId)
    {
        var file = paths.SeriesFile(logId);
        if (File.Exists(file)) File.Delete(file);
    }
}

public sealed record SeriesData(double[] Time, IReadOnlyDictionary<int, float[]> Channels, int ChannelCount);
