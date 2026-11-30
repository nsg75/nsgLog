using Microsoft.AspNetCore.Mvc.RazorPages;
using NsgLog.Web.Services;

namespace NsgLog.Web.Pages.Admin;

/// <summary>Who uses nsgLog (administrators only): how many logs and comparisons, when last signed in. Nothing of the content.</summary>
public sealed class UsersModel(AccountService accounts) : PageModel
{
    public List<AccountService.UserOverview> Users { get; private set; } = [];

    public async Task OnGetAsync(CancellationToken ct) => Users = await accounts.OverviewAsync(ct);
}
