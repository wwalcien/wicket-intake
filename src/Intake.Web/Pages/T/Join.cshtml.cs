using Intake.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace Intake.Web.Pages.T;

[RequireProduct(ProductId.Intake)]
public class JoinModel : PageModel
{
    private readonly AppDbContext _db;
    private readonly TenantContext _tenant;
    private readonly CaseDesk _desk;
    private readonly SignInManager<AppUser> _signIn;
    private readonly FirmMail _mail;
    private readonly IWebHostEnvironment _env;

    public JoinModel(AppDbContext db, TenantContext tenant, CaseDesk desk, SignInManager<AppUser> signIn, FirmMail mail, IWebHostEnvironment env)
    {
        _db = db;
        _tenant = tenant;
        _desk = desk;
        _signIn = signIn;
        _mail = mail;
        _env = env;
    }

    public InviteRecord? Invite { get; private set; }
    public string FirmName => _tenant.Name;
    public string Region => _tenant.DataRegion;
    public string? Error { get; private set; }
    public bool NeedsCode { get; private set; }
    public bool UseLogin { get; private set; }
    public string? DemoCode { get; private set; }
    public string Slug => _tenant.Slug;

    public async Task OnGet(string token)
    {
        Invite = await Find(token);
        NeedsCode = Invite?.PendingUserId is not null;
    }

    public async Task<IActionResult> OnPost(string slug, string token, string password, string? consent)
    {
        Invite = await Find(token);
        if (Invite is null)
            return Page();
        var result = await _desk.BeginJoinAsync(token, password, consent == "true");
        if (result.Error is not null || result.Code is null)
        {
            Error = result.Error ?? "The account could not be started.";
            UseLogin = Error.Contains("Sign in instead", StringComparison.Ordinal);
            Invite = await Find(token);
            return Page();
        }

        return await ShowCode(slug, token, Invite.Email, result.Code);
    }

    public async Task<IActionResult> OnPostResend(string slug, string token)
    {
        Invite = await Find(token);
        if (Invite is null)
            return Page();
        var result = await _desk.ResendCodeAsync(token);
        if (result.Error is not null || result.Code is null)
        {
            Error = result.Error ?? "The code could not be sent.";
            NeedsCode = true;
            return Page();
        }

        return await ShowCode(slug, token, Invite.Email, result.Code);
    }

    public async Task<IActionResult> OnPostConfirm(string slug, string token, string code)
    {
        Invite = await Find(token);
        var result = await _desk.ConfirmJoinAsync(token, code);
        if (result.Error is not null || result.UserId is null || result.CaseId is null)
        {
            Error = result.Error ?? "The code could not be confirmed.";
            Invite = await Find(token);
            NeedsCode = true;
            return Page();
        }

        var user = await _signIn.UserManager.FindByIdAsync(result.UserId.Value.ToString());
        if (user is not null)
            await _signIn.SignInAsync(user, isPersistent: false);
        return RedirectToPage("Form", new { slug, id = result.CaseId });
    }

    private async Task<IActionResult> ShowCode(string slug, string token, string email, string code)
    {
        NeedsCode = true;
        Invite = await Find(token);
        if (_env.IsDevelopment())
            DemoCode = code;
        try
        {
            await _mail.SendCodeAsync(email, _tenant.Name, code, _tenant.ContactEmail);
        }
        catch (Exception ex)
        {
            Error = "The code could not be emailed. " + ex.Message;
        }

        return Page();
    }

    private Task<InviteRecord?> Find(string token)
    {
        if (!_tenant.TenantId.HasValue)
            return Task.FromResult<InviteRecord?>(null);
        return _db.Invites.FirstOrDefaultAsync(item => item.Token == token && item.TenantId == _tenant.TenantId.Value && item.AcceptedAt == null && item.ExpiresAt > DateTimeOffset.UtcNow);
    }
}
