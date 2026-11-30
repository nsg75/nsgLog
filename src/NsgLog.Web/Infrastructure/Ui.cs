using System.Globalization;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Html;

namespace NsgLog.Web.Infrastructure;

/// <summary>The icon sprite of MatUi (wwwroot/matui/matui-icons.svg), read once and put into every page inline, as MatUi asks.</summary>
public sealed class IconSprite(IWebHostEnvironment env)
{
    private readonly Lazy<HtmlString> _sprite = new(() =>
        new HtmlString(File.ReadAllText(Path.Combine(env.WebRootPath, "matui", "matui-icons.svg"))));

    public HtmlString Html => _sprite.Value;
}

/// <summary>Small helpers for the markup of MatUi and the numbers of the pages (German).</summary>
public static class Ui
{
    public static readonly CultureInfo De = CultureInfo.GetCultureInfo("de-DE");

    public static HtmlString Icon(string name, string? cssClass = null)
        => new($"<svg class=\"mat-icon{(cssClass is null ? "" : " " + cssClass)}\" aria-hidden=\"true\"><use href=\"#mat-i-{HtmlEncoder.Default.Encode(name)}\"></use></svg>");

    public static string Duration(double seconds)
        => seconds < 60 ? seconds.ToString("0.0", De) + " s" : TimeSpan.FromSeconds(seconds).ToString(seconds < 3600 ? @"m\:ss" : @"h\:mm\:ss", De) + " min";

    public static string Date(DateTime? value) => value?.ToString("dd.MM.yyyy HH:mm", De) ?? "–";

    public static string Bytes(long bytes) => bytes switch
    {
        < 1024 => $"{bytes} B",
        < 1024 * 1024 => (bytes / 1024.0).ToString("0.#", De) + " KB",
        _ => (bytes / 1024.0 / 1024.0).ToString("0.#", De) + " MB",
    };

    /// <summary>The visibility as a small pill with its icon (lists and heads).</summary>
    public static HtmlString Visibility(Data.Visibility value)
    {
        var (icon, css) = value switch
        {
            Data.Visibility.Public => ("globe", "mat-pill--info"),
            Data.Visibility.Users => ("users", "mat-pill--accent"),
            _ => ("lock", "mat-pill--plain"),
        };
        return new HtmlString($"<span class=\"mat-pill {css}\">{Icon(icon)}{HtmlEncoder.Default.Encode(Services.Access.Label(value))}</span>");
    }
}
