using Intake.Application.Products;
using Intake.Data;
using Intake.Domain.Products;
using Intake.Rules;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Intake.Web.Pages.T;

[RequireProduct(ProductId.Crm)]
public class ClientModel : PageModel
{
    private readonly TenantContext _tenant;
    private readonly IClientBook _clients;
    private readonly IEntitlementGate _gate;
    private readonly CaseDesk _desk;
    private readonly FirmMail _mail;

    public ClientModel(TenantContext tenant, IClientBook clients, IEntitlementGate gate, CaseDesk desk, FirmMail mail)
    {
        _tenant = tenant;
        _clients = clients;
        _gate = gate;
        _desk = desk;
        _mail = mail;
    }

    public string Slug => _tenant.Slug;
    public ClientDetail? Client { get; private set; }
    public string? Error { get; private set; }
    public bool Intake { get; private set; }
    public bool Forms { get; private set; }
    public bool CanInvite { get; private set; }
    public bool CanArchive { get; private set; }
    public string? Notice { get; private set; }
    public bool Sent { get; private set; }
    public bool Returning { get; private set; }
    public string? Link { get; private set; }
    public string FamilyForm { get; private set; } = FamilyForms.Standard;
    public IReadOnlyList<string> Codes { get; private set; } = Array.Empty<string>();

    public async Task<IActionResult> OnGet(Guid id)
    {
        if (!Staff())
            return RedirectToPage("Login", new { slug = _tenant.Slug });
        await Load(id);
        return Page();
    }

    public async Task<IActionResult> OnPost(Guid id, string displayName, string email, string phone, string status, string notes)
    {
        if (!Staff())
            return RedirectToPage("Login", new { slug = _tenant.Slug });
        Error = await _clients.UpdateAsync(id, new ClientInput(displayName, email, phone, status, notes));
        await Load(id);
        return Page();
    }

    public async Task<IActionResult> OnPostArchive(Guid id, Guid fileId)
    {
        if (!Staff())
            return RedirectToPage("Login", new { slug = _tenant.Slug });
        if (!CanStaffInvite())
        {
            Error = "You cannot archive a file.";
            await Load(id);
            return Page();
        }

        Error = await _desk.ArchiveAsync(id, fileId);
        if (Error is null)
            Notice = "Archived. The passport, CV, and other uploads on that file were deleted.";
        await Load(id);
        return Page();
    }

    public async Task<IActionResult> OnGetPreview(Guid id, string[] codes, string familyForm)
    {
        if (!CanStaffInvite())
            return Unauthorized();
        var preview = await _desk.PreviewInviteAsync(codes ?? Array.Empty<string>(), familyForm);
        return new JsonResult(preview);
    }

    public async Task<IActionResult> OnPostInvite(Guid id, string[] codes, string familyForm, bool acknowledgeWarnings)
    {
        if (!Staff())
            return RedirectToPage("Login", new { slug = _tenant.Slug });
        FamilyForm = familyForm ?? FamilyForms.Standard;
        Codes = codes ?? Array.Empty<string>();
        if (!CanStaffInvite())
        {
            Error = "You cannot send an invite.";
            await Load(id);
            return Page();
        }

        var result = await _desk.InviteAsync("", Codes, FamilyForm, acknowledgeWarnings, id);
        await Load(id);
        if (result.Error is not null || result.Token is null)
        {
            Error = result.Error ?? "The invite could not be created.";
            return Page();
        }

        var email = Client?.Email ?? "";
        var expires = DateTimeOffset.UtcNow.AddDays(14);
        try
        {
            if (Returning)
            {
                Link = $"{Request.Scheme}://{Request.Host}/t/{_tenant.Slug}/login";
                await _mail.SendReturningInviteAsync(email, _tenant.Name, Link, expires, _tenant.ContactEmail);
            }
            else
            {
                Link = $"{Request.Scheme}://{Request.Host}/t/{_tenant.Slug}/join/{result.Token}";
                await _mail.SendInviteAsync(email, _tenant.Name, Link, expires, _tenant.ContactEmail);
            }

            Sent = true;
        }
        catch (Exception ex)
        {
            Error = "The invite was created, but the email did not send. " + ex.Message;
        }

        return Page();
    }

    private async Task Load(Guid id)
    {
        Intake = await _gate.IsEnabledAsync(ProductId.Intake);
        Forms = await _gate.IsEnabledAsync(ProductId.Forms);
        CanInvite = Intake && CanStaffInvite();
        CanArchive = CanStaffInvite();
        Client = await _clients.GetAsync(id);
        Returning = Client is not null && await _desk.HasConfirmedAccountAsync(Client.Email);
    }

    private bool Staff() => _tenant.Role is FirmRole.Professional or FirmRole.FirmAdmin or FirmRole.Assistant;

    private bool CanStaffInvite() => _tenant.Role is FirmRole.Professional or FirmRole.FirmAdmin;
}
