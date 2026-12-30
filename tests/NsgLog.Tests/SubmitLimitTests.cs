using System.Net;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Http;
using NsgLog.Web.Infrastructure;

namespace NsgLog.Tests;

/// <summary>How often the sign-in form can be sent, and who shares a count.</summary>
public sealed class SubmitLimitTests
{
    private static HttpContext Request(string method, string? address = "203.0.113.7")
    {
        var http = new DefaultHttpContext();
        http.Request.Method = method;
        http.Connection.RemoteIpAddress = address is null ? null : IPAddress.Parse(address);
        return http;
    }

    private static int Accepted(PartitionedRateLimiter<HttpContext> limiter, HttpContext http, int times)
        => Enumerable.Range(0, times).Count(_ => limiter.AttemptAcquire(http).IsAcquired);

    [Fact]
    public void Opening_the_page_is_never_limited_and_uses_up_nothing()
    {
        using var limiter = PartitionedRateLimiter.Create<HttpContext, string>(SubmitLimit.Partition);
        Assert.Equal(100, Accepted(limiter, Request("GET"), 100));
        Assert.Equal(SubmitLimit.PerMinute, Accepted(limiter, Request("POST"), 30));
        Assert.Equal(1, Accepted(limiter, Request("GET"), 1));
    }

    [Fact]
    public void Nobody_uses_up_the_attempts_of_someone_else()
    {
        using var limiter = PartitionedRateLimiter.Create<HttpContext, string>(SubmitLimit.Partition);
        Assert.Equal(SubmitLimit.PerMinute, Accepted(limiter, Request("POST"), 30));
        Assert.Equal(1, Accepted(limiter, Request("POST", "198.51.100.9"), 1));
    }

    [Theory]
    [InlineData("203.0.113.7", "203.0.113.7")]
    [InlineData("::ffff:203.0.113.7", "203.0.113.7")]
    [InlineData("2001:db8:1:2:aaaa::1", "2001:db8:1::/56")]
    [InlineData("2001:db8:1:ff:bbbb::9", "2001:db8:1::/56")]
    [InlineData("2001:db8:1:100::1", "2001:db8:1:100::/56")]
    [InlineData(null, "unknown")]
    public void The_address_of_a_caller(string? address, string caller) => Assert.Equal(caller, SubmitLimit.Caller(Request("POST", address)));
}
