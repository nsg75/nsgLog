using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;

namespace NsgLog.Tests;

/// <summary>The limit in the running app: Program.cs registers it, the page asks for it, and the error page says why.</summary>
public sealed class SignInLimitTests : IDisposable
{
    private readonly string _data = Directory.CreateTempSubdirectory("nsglog-test-").FullName;

    [Fact]
    public async Task The_eleventh_form_is_refused_with_its_reason_and_the_page_still_opens()
    {
        await using var app = new WebApplicationFactory<Program>().WithWebHostBuilder(b => b.UseEnvironment("Production").UseSetting("NSGLOG_DATA_DIR", _data));
        using var http = app.CreateClient();
        for (var i = 1; i <= 11; i++)
        {
            // Without its token a form is refused before the password is checked: it counts all the same.
            var answer = await http.PostAsync("/Account/Login?local=1", new FormUrlEncodedContent([new("UserName", "admin")]));
            Assert.Equal(i <= 10 ? HttpStatusCode.BadRequest : HttpStatusCode.TooManyRequests, answer.StatusCode);
            Assert.Contains(i <= 10 ? "Etwas ist schiefgegangen" : "Zu viele Versuche", WebUtility.HtmlDecode(await answer.Content.ReadAsStringAsync()));
        }

        Assert.Equal(HttpStatusCode.OK, (await http.GetAsync("/Account/Login?local=1")).StatusCode);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_data, true); } catch (IOException) { /* only a temporary folder */ }
    }
}
