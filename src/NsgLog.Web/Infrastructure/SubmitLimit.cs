using System.Net;
using System.Net.Sockets;
using System.Threading.RateLimiting;

namespace NsgLog.Web.Infrastructure;

/// <summary>
/// How often a password can be tried: at most ten sign-in forms a minute are sent from one address. Opening the page is no attempt and is
/// never counted (nor is the sign-in through MatIdentity), and nobody uses up the attempts of someone else.
/// </summary>
public static class SubmitLimit
{
    public const string Policy = "sign-in";
    public const int PerMinute = 10;

    public static RateLimitPartition<string> Partition(HttpContext http)
        => HttpMethods.IsGet(http.Request.Method) || HttpMethods.IsHead(http.Request.Method)
            ? RateLimitPartition.GetNoLimiter("read")
            : RateLimitPartition.GetFixedWindowLimiter(Caller(http), _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = PerMinute,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
            });

    /// <summary>The address that sends (of IPv6 the network, /56: a line at home has up to 256 networks).</summary>
    public static string Caller(HttpContext http)
    {
        if (http.Connection.RemoteIpAddress is not { } address) return "unknown";
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        if (address.AddressFamily != AddressFamily.InterNetworkV6) return address.ToString();
        var bytes = address.GetAddressBytes();
        Array.Clear(bytes, 7, 9);
        return new IPAddress(bytes) + "/56";
    }
}
