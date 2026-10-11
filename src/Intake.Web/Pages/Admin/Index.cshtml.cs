using Intake.Data;
using Intake.Domain.Tenancy;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace Intake.Web.Pages.Admin;

public class DashboardModel : PageModel
{
    private readonly AppDbContext _db;
    private readonly UserManager<AppUser> _users;

    public DashboardModel(AppDbContext db, UserManager<AppUser> users)
    {
        _db = db;
        _users = users;
    }

    public int FirmCount { get; private set; }
    public int PendingNotices { get; private set; }

    public async Task<IActionResult> OnGet()
    {
        if (!await Admin())
            return RedirectToPage("Login");
        FirmCount = await _db.Tenants.CountAsync(item => item.Type == TenantKind.Firm);
        PendingNotices = await _db.Notices.CountAsync(item => item.Status == "Pending");
        return Page();
    }

    private async Task<bool> Admin()
    {
        var user = await _users.GetUserAsync(User);
        return user?.IsPlatformAdmin == true;
    }
}
