using Intake.Data;
using Intake.Rules;
using Intake.Web;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Intake.Web.Pages.T;

public class FormModel : PageModel
{
    private readonly TenantContext _tenant;
    private readonly CaseDesk _desk;

    public FormModel(TenantContext tenant, CaseDesk desk)
    {
        _tenant = tenant;
        _desk = desk;
    }

    public CaseFile? Opened { get; private set; }
    public IReadOnlyList<string> Errors { get; private set; } = Array.Empty<string>();
    public bool Saved { get; private set; }

    public async Task<IActionResult> OnGet(Guid id, bool saved = false)
    {
        if (_tenant.Role != FirmRole.Applicant)
            return RedirectToPage("Login", new { slug = _tenant.Slug });
        Saved = saved;
        Opened = await _desk.OpenAsync(id);
        return Page();
    }

    public async Task<IActionResult> OnPostSave(string slug, Guid id)
    {
        if (_tenant.Role != FirmRole.Applicant)
            return RedirectToPage("Login", new { slug });
        Errors = await _desk.SaveAsync(id, Posts.Answers(Request.Form));
        if (Errors.Count == 0)
            return RedirectToPage(new { slug, id, saved = true });
        Opened = await _desk.OpenAsync(id);
        return Page();
    }

    public async Task<IActionResult> OnPostSubmit(string slug, Guid id)
    {
        if (_tenant.Role != FirmRole.Applicant)
            return RedirectToPage("Login", new { slug });
        await _desk.SaveAsync(id, Posts.Answers(Request.Form));
        Errors = await _desk.SubmitAsync(id);
        Opened = await _desk.OpenAsync(id);
        Saved = Errors.Count == 0;
        return Page();
    }

    public async Task<IActionResult> OnPostReply(string slug, Guid id, Guid requestId, string response)
    {
        if (_tenant.Role != FirmRole.Applicant)
            return RedirectToPage("Login", new { slug });
        Errors = await _desk.AnswerChangeAsync(id, requestId, response, Posts.Answers(Request.Form));
        Opened = await _desk.OpenAsync(id);
        Saved = Errors.Count == 0;
        return Page();
    }

    public async Task<IActionResult> OnPostUpload(string slug, Guid id, string requirementKey, IFormFile? file)
    {
        if (_tenant.Role != FirmRole.Applicant)
            return RedirectToPage("Login", new { slug });
        if (file is null)
        {
            Errors = new[] { "Choose a file first." };
        }
        else
        {
            await using var stream = new MemoryStream();
            await file.CopyToAsync(stream);
            var error = await _desk.UploadAsync(id, requirementKey, file.FileName, stream.ToArray());
            Errors = error is null ? Array.Empty<string>() : new[] { error };
        }
        Opened = await _desk.OpenAsync(id);
        return Page();
    }

    public async Task<IActionResult> OnPostMessage(string slug, Guid id, string body)
    {
        if (_tenant.Role != FirmRole.Applicant)
            return RedirectToPage("Login", new { slug });
        var error = await _desk.MessageAsync(id, body);
        Errors = error is null ? Array.Empty<string>() : new[] { error };
        Opened = await _desk.OpenAsync(id);
        return Page();
    }
}
