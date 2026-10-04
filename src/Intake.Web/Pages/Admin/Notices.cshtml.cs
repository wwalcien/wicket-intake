using Intake.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace Intake.Web.Pages.Admin;

public class NoticesModel : PageModel
{
    private readonly AppDbContext _db;
    private readonly SourceMonitor _monitor;
    private readonly UserManager<AppUser> _users;

    public NoticesModel(AppDbContext db, SourceMonitor monitor, UserManager<AppUser> users)
    {
        _db = db;
        _monitor = monitor;
        _users = users;
    }

    public IReadOnlyList<NoticeRecord> Notices { get; private set; } = Array.Empty<NoticeRecord>();
    public string? Message { get; private set; }
    public int ReleaseCount { get; private set; }
    public string LatestHash { get; private set; } = "";

    public async Task<IActionResult> OnGet()
    {
        if (!await Admin())
            return RedirectToPage("Login");
        await Load();
        return Page();
    }

    public async Task<IActionResult> OnPostCheck()
    {
        if (!await Admin())
            return RedirectToPage("Login");
        await _monitor.RunOnceAsync();
        Message = "Official pages were checked. A notice appears only when a stored hash changes.";
        await Load();
        return Page();
    }

    public async Task<IActionResult> OnPostSample()
    {
        if (!await Admin())
            return RedirectToPage("Login");
        var created = await _monitor.RecordSampleAsync(DemoIds.VisitorFormUrl, "sample-body-" + DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        Message = created
            ? "A notice was recorded. The catalogue text was not edited."
            : "No watch is stored for the visitor form page.";
        await Load();
        return Page();
    }

    public async Task<IActionResult> OnPostApprove(Guid id)
    {
        if (!await Admin())
            return RedirectToPage("Login");
        var user = await _users.GetUserAsync(User);
        var ok = await _monitor.ApproveAsync(id, user?.DisplayName ?? "platform");
        Message = ok ? "Notice marked reviewed. The release text is unchanged." : "That notice was not found.";
        await Load();
        return Page();
    }

    private async Task<bool> Admin()
    {
        var user = await _users.GetUserAsync(User);
        return user?.IsPlatformAdmin == true;
    }

    private async Task Load()
    {
        Notices = await _db.Notices.OrderByDescending(item => item.CreatedAt).ToListAsync();
        ReleaseCount = await _db.Releases.CountAsync();
        var latest = await _db.Releases.OrderByDescending(item => item.PublishedAt).Select(item => item.Hash).FirstOrDefaultAsync();
        LatestHash = latest is null ? "none" : latest[..12];
    }
}
