using Intake.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace Intake.Web.Pages.T;

public class JoinModel : PageModel
{
    private readonly AppDbContext _db;
    private readonly TenantContext _tenant;
    private readonly CaseDesk _desk;
    private readonly SignInManager<AppUser> _signIn;
    private readonly UserManager<AppUser> _users;

    public JoinModel(AppDbContext db, TenantContext tenant, CaseDesk desk, SignInManager<AppUser> signIn, UserManager<AppUser> users)
    {
        _db = db;
        _tenant = tenant;
        _desk = desk;
        _signIn = signIn;
        _users = users;
    }

    public InviteRecord? Invite { get; private set; }
    public string FirmName => _tenant.Name;
    public string Region => _tenant.DataRegion;
    public string? Error { get; private set; }

    public async Task OnGet(string token)
    {
        Invite = await Find(token);
    }

    public async Task<IActionResult> OnPost(string slug, string token, string displayName, string password, string? consent)
    {
        Invite = await Find(token);
        if (Invite is null)
            return Page();
        var result = await _desk.AcceptInviteAsync(token, displayName, password, consent == "true");
        if (result.Error is not null || result.UserId is null || result.CaseId is null)
        {
            Error = result.Error;
            return Page();
        }

        var user = await _users.FindByIdAsync(result.UserId.Value.ToString());
        if (user is not null)
            await _signIn.SignInAsync(user, isPersistent: false);
        return RedirectToPage("Form", new { slug, id = result.CaseId });
    }

    private Task<InviteRecord?> Find(string token)
    {
        if (!_tenant.TenantId.HasValue)
            return Task.FromResult<InviteRecord?>(null);
        return _db.Invites.FirstOrDefaultAsync(item => item.Token == token && item.TenantId == _tenant.TenantId.Value && item.AcceptedAt == null && item.ExpiresAt > DateTimeOffset.UtcNow);
    }
}
