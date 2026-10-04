using Intake.Data;
using Intake.Rules;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace Intake.Web.Pages.T;

public class ProfileModel : PageModel
{
    private readonly AppDbContext _db;
    private readonly TenantContext _tenant;

    public ProfileModel(AppDbContext db, TenantContext tenant)
    {
        _db = db;
        _tenant = tenant;
    }

    public bool Represents { get; private set; }
    public string RepName { get; private set; } = "";
    public string RepMembershipId { get; private set; } = "";
    public string RepBody { get; private set; } = "";
    public string RepEmail { get; private set; } = "";
    public string RepPhone { get; private set; } = "";
    public string RepFee { get; private set; } = "";
    public bool Saved { get; private set; }

    public async Task<IActionResult> OnGet(bool saved = false)
    {
        if (!Staff())
            return RedirectToPage("Login", new { slug = _tenant.Slug });
        Saved = saved;
        await Load();
        return Page();
    }

    public async Task<IActionResult> OnPost(string slug, bool represents, string repName, string repMembershipId, string repBody, string repEmail, string repPhone, string repFee)
    {
        if (!Staff())
            return RedirectToPage("Login", new { slug });
        var tenant = await _db.Tenants.FirstAsync(item => item.Id == _tenant.TenantId);
        tenant.RepresentsApplicants = represents;
        tenant.RepName = repName?.Trim() ?? "";
        tenant.RepMembershipId = repMembershipId?.Trim() ?? "";
        tenant.RepBody = repBody?.Trim() ?? "";
        tenant.RepEmail = repEmail?.Trim() ?? "";
        tenant.RepPhone = repPhone?.Trim() ?? "";
        tenant.RepFee = repFee is "paid" or "unpaid" ? repFee : "";
        await _db.SaveChangesAsync();
        return RedirectToPage(new { slug, saved = true });
    }

    private async Task Load()
    {
        var tenant = await _db.Tenants.AsNoTracking().FirstAsync(item => item.Id == _tenant.TenantId);
        Represents = tenant.RepresentsApplicants;
        RepName = tenant.RepName;
        RepMembershipId = tenant.RepMembershipId;
        RepBody = tenant.RepBody;
        RepEmail = tenant.RepEmail;
        RepPhone = tenant.RepPhone;
        RepFee = tenant.RepFee;
    }

    private bool Staff() => _tenant.Role is FirmRole.Professional or FirmRole.FirmAdmin;
}
