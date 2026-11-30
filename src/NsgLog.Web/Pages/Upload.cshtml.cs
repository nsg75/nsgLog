using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using NsgLog.Web.Services;

namespace NsgLog.Web.Pages;

/// <summary>Upload one or more log files; released at once or kept as drafts.</summary>
[RequestSizeLimit(LogService.MaxFileBytes * 20)]
[RequestFormLimits(MultipartBodyLengthLimit = LogService.MaxFileBytes * 20)]
public sealed class UploadModel(LogService logs) : PageModel
{
    [BindProperty] public List<IFormFile> Files { get; set; } = [];
    [BindProperty] public bool Release { get; set; } = true;

    public sealed record Outcome(string FileName, string? PublicId, string? Title, string? Error, bool Duplicate, IReadOnlyList<string> Warnings);
    public List<Outcome> Results { get; } = [];

    public void OnGet() { }

    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        if (Files.Count == 0)
        {
            ModelState.AddModelError(nameof(Files), "Wähle mindestens eine Datei aus.");
            return Page();
        }

        foreach (var file in Files)
        {
            await using var stream = file.OpenReadStream();
            var result = await logs.ImportAsync(stream, file.FileName, Release, ct);
            if (result.Duplicate is { } dup) Results.Add(new Outcome(file.FileName, dup.PublicId, dup.Title, null, true, []));
            else if (result.Log is { } log) Results.Add(new Outcome(file.FileName, log.PublicId, log.Title, null, false, result.Warnings));
            else Results.Add(new Outcome(file.FileName, null, null, result.Error, false, []));
        }

        // One new log: straight to it.
        if (Results is [{ PublicId: { } only, Error: null, Duplicate: false }]) return Redirect($"/l/{only}");
        return Page();
    }
}
