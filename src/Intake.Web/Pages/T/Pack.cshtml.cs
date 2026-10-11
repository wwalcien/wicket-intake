using System.Net.Mime;
using System.Text;
using Intake.Data;
using Intake.Domain.Products;
using Intake.Rules;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Intake.Web.Pages.T;

[RequireProduct(ProductId.Forms)]
public class PackModel : PageModel
{
    private readonly TenantContext _tenant;
    private readonly CaseDesk _desk;

    public PackModel(TenantContext tenant, CaseDesk desk)
    {
        _tenant = tenant;
        _desk = desk;
    }

    public string Slug => _tenant.Slug;
    public PackView? Pack { get; private set; }
    public IReadOnlyList<PackField> Fields { get; private set; } = Array.Empty<PackField>();
    public string? Error { get; private set; }

    public async Task<IActionResult> OnGet(Guid id)
    {
        if (!Staff())
            return RedirectToPage("Login", new { slug = _tenant.Slug });
        await Load(id);
        return Page();
    }

    public async Task<IActionResult> OnPost(Guid id, Dictionary<string, string> answers)
    {
        if (!Staff())
            return RedirectToPage("Login", new { slug = _tenant.Slug });
        var errors = await _desk.SavePackAsync(id, answers ?? new Dictionary<string, string>());
        if (errors.Count > 0)
            Error = string.Join(" ", errors);
        await Load(id);
        return Page();
    }

    public Task<IActionResult> OnGetPdf(Guid id, string form) => PdfResult(id, form);

    public async Task<IActionResult> OnPostPdf(Guid id, string form, Dictionary<string, string> answers)
    {
        if (!Staff())
            return RedirectToPage("Login", new { slug = _tenant.Slug });
        var errors = await _desk.SavePackAsync(id, answers ?? new Dictionary<string, string>());
        if (errors.Count > 0)
        {
            Error = string.Join(" ", errors);
            await Load(id);
            return Page();
        }

        return await PdfResult(id, form);
    }

    private async Task<IActionResult> PdfResult(Guid id, string form)
    {
        if (!Staff())
            return RedirectToPage("Login", new { slug = _tenant.Slug });
        var pdf = await _desk.PdfAsync(id, form);
        if (pdf is null)
            return NotFound();
        if (pdf.Bytes is null)
            return Content(pdf.Reason ?? "The official form could not be filled on this computer.", "text/plain", Encoding.UTF8);
        Response.Headers.ContentDisposition = new ContentDisposition
        {
            Inline = true,
            FileName = PdfFileName(pdf.Code, pdf.Official)
        }.ToString();
        return File(pdf.Bytes, "application/pdf");
    }

    private static string PdfFileName(string code, bool official)
    {
        var safe = new string(code.Where(char.IsAsciiLetterOrDigit).ToArray());
        if (safe.Length == 0)
            safe = "form";
        return official ? safe + ".pdf" : safe + "-data-sheet.pdf";
    }

    private async Task Load(Guid id)
    {
        Pack = await _desk.PackAsync(id);
        if (Pack is null)
            return;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var fields = new List<PackField>();
        foreach (var form in Pack.Forms)
        {
            foreach (var field in form.Fields)
            {
                if (string.IsNullOrEmpty(field.Key) || field.Key.StartsWith("representative.", StringComparison.Ordinal) || !seen.Add(field.Key))
                    continue;
                fields.Add(field);
            }
        }

        Fields = fields;
    }

    private bool Staff() => _tenant.Role is FirmRole.Professional or FirmRole.FirmAdmin or FirmRole.Assistant;
}
