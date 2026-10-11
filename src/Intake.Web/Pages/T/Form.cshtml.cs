using Intake.Data;
using Intake.Rules;
using Intake.Web;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Intake.Web.Pages.T;

[RequireProduct(ProductId.Intake)]
public class FormModel : PageModel
{
    private readonly TenantContext _tenant;
    private readonly CaseDesk _desk;
    private readonly IWebHostEnvironment _env;

    public FormModel(TenantContext tenant, CaseDesk desk, IWebHostEnvironment env)
    {
        _tenant = tenant;
        _desk = desk;
        _env = env;
    }

    public bool ShowSamples => _env.IsDevelopment();

    [TempData]
    public string? DraftNote { get; set; }

    public CaseFile? Opened { get; private set; }
    public ApplicantHome? Home { get; private set; }
    public IReadOnlyList<string> Errors { get; private set; } = Array.Empty<string>();
    public bool Saved { get; private set; }
    public string? Section { get; private set; }
    public int Step { get; private set; }

    public async Task<IActionResult> OnGet(Guid id, bool saved = false, string? section = null, int step = 0)
    {
        if (_tenant.Role != FirmRole.Applicant)
            return RedirectToPage("Login", new { slug = _tenant.Slug });
        Saved = saved;
        Section = section;
        Step = step;
        return await Show(id);
    }

    public async Task<IActionResult> OnPostSave(string slug, Guid id, string? section, int step, string? go)
    {
        if (_tenant.Role != FirmRole.Applicant)
            return RedirectToPage("Login", new { slug });
        Errors = await _desk.SaveAsync(id, Posts.Answers(Request.Form));
        Section = section;
        Step = step;
        if (Errors.Count > 0)
            return await Show(id);
        var file = await _desk.OpenAsync(id);
        if (file is null)
            return await Show(id);
        var home = Build(file);
        var moved = go switch
        {
            "next" => ApplicantBoard.Move(home, section, step, 1),
            "back" => ApplicantBoard.Move(home, section, step, -1),
            _ => (Section: section, Step: step)
        };
        if (moved.Section is null)
            return RedirectToPage(new { slug, id, saved = true });
        return RedirectToPage(new { slug, id, saved = true, section = moved.Section, step = moved.Step });
    }

    public async Task<IActionResult> OnPostSubmit(string slug, Guid id)
    {
        if (_tenant.Role != FirmRole.Applicant)
            return RedirectToPage("Login", new { slug });
        await _desk.SaveAsync(id, Posts.Answers(Request.Form));
        Errors = await _desk.SubmitAsync(id);
        Saved = Errors.Count == 0;
        return await Show(id);
    }

    public async Task<IActionResult> OnPostReply(string slug, Guid id, Guid requestId, string response, string? section, int step)
    {
        if (_tenant.Role != FirmRole.Applicant)
            return RedirectToPage("Login", new { slug });
        Errors = await _desk.AnswerChangeAsync(id, requestId, response, Posts.Answers(Request.Form));
        Saved = Errors.Count == 0;
        Section = section;
        Step = step;
        return await Show(id);
    }

    public async Task<IActionResult> OnPostUpload(string slug, Guid id, string requirementKey, IFormFile? file)
    {
        if (_tenant.Role != FirmRole.Applicant)
            return RedirectToPage("Login", new { slug });
        if (file is null || file.Length == 0)
        {
            const string message = "Choose a file first.";
            if (UploadJson.Requested(Request))
                return UploadJson.Fail(message);
            Errors = new[] { message };
            Section = "documents";
            return await Show(id);
        }

        await using var stream = new MemoryStream();
        await file.CopyToAsync(stream);
        var fill = string.Equals(Request.Form["fill"], "true", StringComparison.Ordinal);
        var error = await _desk.UploadAsync(id, requirementKey, file.FileName, stream.ToArray());
        if (error is null)
        {
            if (fill && DraftRules.Reads(requirementKey))
                DraftNote = await _desk.ReadIntoFieldsAsync(id, requirementKey);
            if (UploadJson.Requested(Request))
            {
                var opened = await _desk.OpenAsync(id);
                return opened is null
                    ? UploadJson.Fail("That file was not found.")
                    : UploadJson.Ok(opened, requirementKey, DraftRules.Reads(requirementKey));
            }

            return RedirectToPage(new { slug, id, saved = true, section = "documents" });
        }

        if (UploadJson.Requested(Request))
            return UploadJson.Fail(error);
        Errors = new[] { error };
        Section = "documents";
        return await Show(id);
    }

    public async Task<IActionResult> OnPostSample(string slug, Guid id, string kind)
    {
        if (_tenant.Role != FirmRole.Applicant)
            return RedirectToPage("Login", new { slug });
        if (!ShowSamples)
            return RedirectToPage(new { slug, id, section = "documents" });
        var resume = string.Equals(kind, "resume", StringComparison.Ordinal);
        var documentKey = resume ? DraftRules.ResumeDocument : DraftRules.PassportDocument;
        var error = await _desk.UploadAsync(
            id,
            documentKey,
            resume ? "sample-resume.pdf" : "sample-passport.pdf",
            resume ? SampleDocuments.ResumePdf() : SampleDocuments.PassportPdf());
        DraftNote = error ?? await _desk.ReadIntoFieldsAsync(id, documentKey);
        return RedirectToPage(new { slug, id, section = "documents" });
    }

    public async Task<IActionResult> OnPostDraft(string slug, Guid id, string documentKey, string decision, string[]? pick, string[]? replace)
    {
        if (_tenant.Role != FirmRole.Applicant)
            return RedirectToPage("Login", new { slug });
        DraftNote = decision switch
        {
            "discard" => await _desk.DiscardDraftAsync(id, documentKey),
            "reread" => await _desk.RereadAsync(id, documentKey),
            _ => await _desk.AcceptDraftAsync(id, documentKey, decision == "all", pick, replace)
        };
        return RedirectToPage(new { slug, id, section = "documents" });
    }

    public async Task<IActionResult> OnGetFile(string slug, Guid id, Guid docId)
    {
        if (_tenant.Role != FirmRole.Applicant)
            return RedirectToPage("Login", new { slug });
        var link = await _desk.DownloadAsync(id, docId);
        if (link is null)
            return NotFound();
        return Redirect(link.ToString());
    }

    public async Task<IActionResult> OnPostMessage(string slug, Guid id, string body)
    {
        if (_tenant.Role != FirmRole.Applicant)
            return RedirectToPage("Login", new { slug });
        var error = await _desk.MessageAsync(id, body);
        if (error is null)
            return RedirectToPage(new { slug, id, saved = true });
        Errors = new[] { error };
        return await Show(id);
    }

    private async Task<IActionResult> Show(Guid id)
    {
        Opened = await _desk.OpenAsync(id);
        if (Opened is not null)
            Home = Build(Opened);
        if (Home is null || Section is null || Home.Sections.All(item => item.Id != Section))
            Section = null;
        else
        {
            var count = ApplicantBoard.PageCount(Home.Sections.Single(item => item.Id == Section));
            if (Step < 0)
                Step = 0;
            if (Step >= count)
                Step = count - 1;
        }

        return Page();
    }

    private static ApplicantHome Build(CaseFile file)
    {
        return ApplicantBoard.Build(
            file.Questions,
            file.Documents,
            file.Files.Select(item => new StoredName(item.Key, item.DisplayName)).ToArray(),
            file.Changes.Select(item => new ApplicantChange(item.Id, item.TargetKey, item.Note, item.Status)).ToArray(),
            file.Files.ToDictionary(item => item.Key, item => item.Locked),
            file.Drafts is { Count: > 0 });
    }
}
