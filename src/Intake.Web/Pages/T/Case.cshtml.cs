using System.Text;
using Intake.Data;
using Intake.Rules;
using Intake.Web;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Intake.Web.Pages.T;

[RequireProduct(ProductId.Intake)]
public class CaseModel : PageModel
{
    private readonly TenantContext _tenant;
    private readonly CaseDesk _desk;

    public CaseModel(TenantContext tenant, CaseDesk desk)
    {
        _tenant = tenant;
        _desk = desk;
    }

    public CaseFile? Opened { get; private set; }
    public string? Notice { get; private set; }
    public string Slug => _tenant.Slug;

    public async Task<IActionResult> OnGet(Guid id)
    {
        if (_tenant.Role is not (FirmRole.Professional or FirmRole.FirmAdmin or FirmRole.Assistant))
            return RedirectToPage("Login", new { slug = _tenant.Slug });
        Opened = await _desk.OpenAsync(id);
        return Page();
    }

    public async Task<IActionResult> OnPostFamilyForm(string slug, Guid id, string familyForm)
    {
        if (_tenant.Role is not (FirmRole.Professional or FirmRole.FirmAdmin))
            return RedirectToPage("Login", new { slug });
        var error = await _desk.SetFamilyFormAsync(id, familyForm);
        Notice = error ?? "Family information form saved.";
        Opened = await _desk.OpenAsync(id);
        return Page();
    }

    public async Task<IActionResult> OnPostApplication(string slug, Guid id, string code, string status)
    {
        if (_tenant.Role is not (FirmRole.Professional or FirmRole.FirmAdmin))
            return RedirectToPage("Login", new { slug });
        var error = await _desk.SetApplicationStatusAsync(id, code, status);
        Notice = error ?? (status == ApplicationRules.Narrowed ? "That application is narrowed. Its answers stay on the file." : "That application is active again.");
        Opened = await _desk.OpenAsync(id);
        return Page();
    }

    public async Task<IActionResult> OnPostConvert(string slug, Guid id, string[] codes)
    {
        if (_tenant.Role is not (FirmRole.Professional or FirmRole.FirmAdmin))
            return RedirectToPage("Login", new { slug });
        var error = await _desk.ConvertExploratoryAsync(id, codes ?? Array.Empty<string>());
        Notice = error ?? "The file is now the applications you picked. Earlier answers are still stored.";
        Opened = await _desk.OpenAsync(id);
        return Page();
    }

    public async Task<IActionResult> OnPostReview(string slug, Guid id)
    {
        if (!Staff())
            return RedirectToPage("Login", new { slug });
        var outcome = await _desk.ReviewAsync(id);
        Notice = outcome.Message;
        Opened = await _desk.OpenAsync(id);
        return Page();
    }

    public async Task<IActionResult> OnPostRequest(string slug, Guid id, string targetKey, string note)
    {
        if (!Staff())
            return RedirectToPage("Login", new { slug });
        Notice = await _desk.RequestChangeAsync(id, targetKey, note) ?? "The applicant can see that request.";
        Opened = await _desk.OpenAsync(id);
        return Page();
    }

    public async Task<IActionResult> OnPostMessage(string slug, Guid id, string body)
    {
        if (!Staff())
            return RedirectToPage("Login", new { slug });
        Notice = await _desk.MessageAsync(id, body);
        Opened = await _desk.OpenAsync(id);
        return Page();
    }

    public async Task<IActionResult> OnPostAccept(string slug, Guid id)
    {
        if (!Staff())
            return RedirectToPage("Login", new { slug });
        Notice = await _desk.AcceptAsync(id) ?? "Intake marked accepted. This is not a filing decision.";
        Opened = await _desk.OpenAsync(id);
        return Page();
    }

    public async Task<IActionResult> OnPostErase(string slug, Guid id)
    {
        if (_tenant.Role != FirmRole.FirmAdmin)
            return RedirectToPage("Login", new { slug });
        Notice = await _desk.EraseAsync(id) ?? "Applicant answers, documents, and messages were erased. The case row and access log remain.";
        Opened = await _desk.OpenAsync(id);
        return Page();
    }

    public async Task<IActionResult> OnGetPlans(string slug, Guid id)
    {
        if (!Staff())
            return RedirectToPage("Login", new { slug });
        var plans = await _desk.PlansAsync(id);
        if (plans is null)
            return NotFound();
        var official = new List<(string Name, byte[] Bytes)>();
        var missed = new List<string>();
        foreach (var plan in plans.Where(item => OfficialForms.HasBlank(item.FormCode)))
        {
            var filled = await _desk.TryOfficialAsync(id, plan.FormCode);
            if (filled?.Pdf is not null)
                official.Add((plan.FormCode + ".pdf", filled.Pdf));
            else if (filled is not null)
                missed.Add(plan.FormCode + (string.IsNullOrWhiteSpace(filled.Reason) ? "" : ": " + filled.Reason));
        }

        var note = new StringBuilder();
        note.AppendLine("These files contain applicant answers.");
        note.AppendLine("Keep them on this computer. Do not paste them into a cloud chat.");
        if (official.Count > 0)
        {
            note.AppendLine(string.Join(", ", official.Select(item => item.Name)) + (official.Count == 1 ? " is the official form with answers written in." : " are the official forms with answers written in."));
            note.AppendLine("Open each PDF in Acrobat Reader, review every field, validate the barcode, and sign.");
            note.AppendLine("This app does not submit the form.");
        }

        foreach (var line in missed)
            note.AppendLine("The official " + line + " The field plan is included.");
        note.AppendLine("The professional reviews every field, validates the barcode, and signs.");
        note.AppendLine("This app does not submit the form.");
        var files = new List<(string Name, byte[] Bytes)>
        {
            ("READ-ME.txt", Encoding.UTF8.GetBytes(note.ToString()))
        };
        files.AddRange(official);
        foreach (var plan in plans)
        {
            files.Add((plan.FormCode + "-field-plan.json", Encoding.UTF8.GetBytes(FormRules.PlanJson(plan))));
            files.Add((plan.FormCode + "-data-sheet.pdf", DataSheet.Pdf(plan)));
        }

        return File(DataSheet.Zip(files), "application/zip", "form-pack.zip");
    }

    public async Task<IActionResult> OnGetExport(string slug, Guid id, string form, string format)
    {
        if (!Staff())
            return RedirectToPage("Login", new { slug });
        var file = await _desk.ExportAsync(id, form, format);
        if (file is null)
            return NotFound();
        return File(System.Text.Encoding.UTF8.GetBytes(file.Value.Body), file.Value.ContentType, file.Value.FileName);
    }

    public async Task<IActionResult> OnPostReplace(string slug, Guid id, string requirementKey, IFormFile? file)
    {
        if (!Staff())
            return RedirectToPage("Login", new { slug });
        if (file is null || file.Length == 0)
        {
            const string message = "Choose a file first.";
            if (UploadJson.Requested(Request))
                return UploadJson.Fail(message);
            Notice = message;
            Opened = await _desk.OpenAsync(id);
            return Page();
        }

        await using var stream = new MemoryStream();
        await file.CopyToAsync(stream);
        var error = await _desk.UploadAsync(id, requirementKey, file.FileName, stream.ToArray());
        if (UploadJson.Requested(Request))
        {
            if (error is not null)
                return UploadJson.Fail(error);
            var opened = await _desk.OpenAsync(id);
            return opened is null
                ? UploadJson.Fail("That file was not found.")
                : UploadJson.Ok(opened, requirementKey, DraftRules.Reads(requirementKey));
        }

        Notice = error ?? "Document saved. Earlier versions stay on the file.";
        Opened = await _desk.OpenAsync(id);
        return Page();
    }

    public async Task<IActionResult> OnPostExtract(string slug, Guid id, string requirementKey)
    {
        if (!Staff())
            return RedirectToPage("Login", new { slug });
        Notice = await _desk.ExtractAsync(id, requirementKey);
        Opened = await _desk.OpenAsync(id);
        return Page();
    }

    public async Task<IActionResult> OnPostClearDrafts(string slug, Guid id)
    {
        if (!Staff())
            return RedirectToPage("Login", new { slug });
        Notice = await _desk.ClearDraftsAsync(id);
        Opened = await _desk.OpenAsync(id);
        return Page();
    }

    public async Task<IActionResult> OnPostLock(string slug, Guid id, string requirementKey, bool locked)
    {
        if (_tenant.Role is not (FirmRole.Professional or FirmRole.FirmAdmin))
            return RedirectToPage("Login", new { slug });
        var error = await _desk.SetDocumentLockAsync(id, requirementKey, locked);
        Notice = error ?? (locked ? "Document accepted. The applicant cannot replace it." : "Document reopened.");
        Opened = await _desk.OpenAsync(id);
        return Page();
    }

    public async Task<IActionResult> OnGetDocument(string slug, Guid id, Guid docId, Guid? copy)
    {
        if (!Staff())
            return RedirectToPage("Login", new { slug });
        var link = copy is null
            ? await _desk.DownloadAsync(id, docId)
            : await _desk.DownloadVersionAsync(id, copy.Value);
        if (link is null)
            return NotFound();
        return Redirect(link.ToString());
    }

    private bool Staff() => _tenant.Role is FirmRole.Professional or FirmRole.FirmAdmin or FirmRole.Assistant;
}
