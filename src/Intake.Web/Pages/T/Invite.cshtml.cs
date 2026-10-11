using Intake.Application.Products;
using Intake.Data;
using Intake.Domain.Products;
using Intake.Rules;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Intake.Web.Pages.T;

[RequireProduct(ProductId.Intake)]
public class InviteModel : PageModel
{
    private readonly TenantContext _tenant;
    private readonly CaseDesk _desk;
    private readonly IEntitlementGate _gate;
    private readonly FirmMail _mail;

    public InviteModel(TenantContext tenant, CaseDesk desk, IEntitlementGate gate, FirmMail mail)
    {
        _tenant = tenant;
        _desk = desk;
        _gate = gate;
        _mail = mail;
    }

    public string Slug => _tenant.Slug;
    public string? Error { get; private set; }
    public string? Link { get; private set; }
    public bool Sent { get; private set; }
    public bool Returning { get; private set; }
    public string Email { get; private set; } = "";
    public string FamilyForm { get; private set; } = FamilyForms.Standard;
    public IReadOnlyList<string> Codes { get; private set; } = Array.Empty<string>();

    public async Task<IActionResult> OnGet()
    {
        if (_tenant.Role is not (FirmRole.Professional or FirmRole.FirmAdmin))
            return RedirectToPage("Login", new { slug = _tenant.Slug });
        if (await _gate.IsEnabledAsync(ProductId.Crm))
            return RedirectToPage("Clients", new { slug = _tenant.Slug });
        return Page();
    }

    public async Task<IActionResult> OnGetPreview(string[] codes, string familyForm)
    {
        if (_tenant.Role is not (FirmRole.Professional or FirmRole.FirmAdmin))
            return Unauthorized();
        var preview = await _desk.PreviewInviteAsync(codes ?? Array.Empty<string>(), familyForm);
        return new JsonResult(preview);
    }

    public async Task<IActionResult> OnPost(string slug, string email, string[] codes, string familyForm, bool acknowledgeWarnings)
    {
        if (_tenant.Role is not (FirmRole.Professional or FirmRole.FirmAdmin))
            return RedirectToPage("Login", new { slug });
        if (await _gate.IsEnabledAsync(ProductId.Crm))
            return RedirectToPage("Clients", new { slug });
        Email = email ?? "";
        FamilyForm = familyForm ?? FamilyForms.Standard;
        Codes = codes ?? Array.Empty<string>();
        var result = await _desk.InviteAsync(Email, Codes, FamilyForm, acknowledgeWarnings);
        if (result.Error is not null || result.Token is null)
        {
            Error = result.Error ?? "The invite could not be created.";
            return Page();
        }

        Returning = await _desk.HasConfirmedAccountAsync(Email);
        var expires = DateTimeOffset.UtcNow.AddDays(14);
        try
        {
            if (Returning)
            {
                Link = $"{Request.Scheme}://{Request.Host}/t/{slug}/login";
                await _mail.SendReturningInviteAsync(Email, _tenant.Name, Link, expires, _tenant.ContactEmail);
            }
            else
            {
                Link = $"{Request.Scheme}://{Request.Host}/t/{slug}/join/{result.Token}";
                await _mail.SendInviteAsync(Email, _tenant.Name, Link, expires, _tenant.ContactEmail);
            }

            Sent = true;
        }
        catch (Exception ex)
        {
            Error = "The invite was created, but the email did not send. " + ex.Message;
        }

        return Page();
    }
}
