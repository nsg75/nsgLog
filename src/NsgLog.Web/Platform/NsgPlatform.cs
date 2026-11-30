using System.Reflection;
using MatPlatform;
using NsgLog.Web.Data;
using NsgLog.Web.Infrastructure;
using NsgLog.Web.Services;

namespace NsgLog.Web.Platform;

/// <summary>
/// nsgLog as the Mat apps describe themselves (MatDesign docs/PLATFORM.md): the MatApiDefinition at <c>/api</c> with the tiles MatOS shows on
/// its Manage page and home screen, the health of the app, and that it signs people in through MatIdentity.
/// </summary>
public sealed class NsgPlatform(LogService logs, NsgPaths paths) : IMatPlatformState, IMatPlatformHealth
{
    public const string AppId = "nsglog";
    public const string Accent = "#4d7c0f";

    public static string Version
        => typeof(NsgPlatform).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0]
           ?? typeof(NsgPlatform).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";

    public static void Describe(MatPlatformBuilder o)
    {
        o.App(AppId, "nsgLog", o.T("Log-Dateien speichern, ansehen und vergleichen.", "Store, view and compare log files."), Version, "/icon.svg", Accent);
        o.Tile("logs", o.T("Logs", "Logs"), icon: "activity");
        o.Tile("drafts", o.T("Entwürfe", "Drafts"), icon: "file-text");
        o.LinkAction("upload", o.T("Log hochladen", "Upload a log"), "upload", "/Upload");
        o.Page("overview", o.T("Übersicht", "Overview"), "dashboard",
            MatSection.Tiles("logs", "drafts"),
            MatSection.Actions("upload"));
        o.Role("admin", o.T("Administrator", "Administrator"));
        o.Role("user", o.T("Benutzer", "User"));
        o.Consumes("identity.oidc", optional: true, label: o.T("Anmeldung", "Sign-in"));
        o.Launcher("nsglog", "nsgLog", "/icon.svg", "/", badge: "drafts");
        o.QuickAction("nsglog", o.T("Log hochladen", "Upload a log"), "upload", "/Upload");
    }

    public async Task<IReadOnlyDictionary<string, MatStateValue>> GetStateAsync(MatPlatformCall call, CancellationToken ct)
    {
        var drafts = await logs.CountAllAsync(LogStatus.Draft, ct);
        return new Dictionary<string, MatStateValue>
        {
            ["logs"] = new(await logs.CountAllAsync(LogStatus.Released, ct)),
            ["drafts"] = new(drafts, drafts > 0 ? "info" : null),
        };
    }

    public Task<IReadOnlyList<MatHealthCheck>> CheckHealthAsync(MatPlatformCall call, CancellationToken ct)
    {
        IReadOnlyList<MatHealthCheck> checks;
        try
        {
            var probe = Path.Combine(paths.DataRoot, ".health");
            File.WriteAllText(probe, "ok");
            File.Delete(probe);
            checks = [new MatHealthCheck("data", "ok")];
        }
        catch (Exception ex)
        {
            checks = [new MatHealthCheck("data", "down", call.T("Der Datenordner ist nicht beschreibbar: ", "The data folder is not writable: ") + ex.Message)];
        }

        return Task.FromResult(checks);
    }
}
