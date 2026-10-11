using System.Globalization;
using Intake.Data;
using Microsoft.AspNetCore.Mvc;

namespace Intake.Web;

public sealed class FileTile
{
    public required string Key { get; init; }
    public required string Prompt { get; init; }
    public bool Required { get; init; } = true;
    public string? FileName { get; init; }
    public long? Size { get; init; }
    public DateTimeOffset? UploadedAt { get; init; }
    public Guid? DocumentId { get; init; }
    public Guid? VersionId { get; init; }
    public bool Locked { get; init; }
    public bool CanReplace { get; init; }
    public string? ChangeNote { get; init; }
    public string UploadHandler { get; init; } = "Upload";
    public string ViewHandler { get; init; } = "File";
    public bool ShowVersions { get; init; }
    public bool CanLock { get; init; }
    public bool OfferRead { get; init; }
    public IReadOnlyList<DocumentCopy> Earlier { get; init; } = Array.Empty<DocumentCopy>();

    public string Tone =>
        !string.IsNullOrWhiteSpace(ChangeNote) ? "change" : FileName is null ? "missing" : "uploaded";

    public (string Title, string Hint) SplitPrompt()
    {
        var text = Prompt.Trim();
        var dot = text.IndexOf(". ", StringComparison.Ordinal);
        if (dot > 0 && dot < text.Length - 2)
            return (text[..dot], text[(dot + 2)..].Trim().TrimEnd('.'));
        return (text.TrimEnd('.'), "PDF, JPEG, or PNG.");
    }

    public string SizeLabel => Size is null ? "" : FormatSize(Size.Value);

    public string When => UploadedAt is null
        ? ""
        : UploadedAt.Value.UtcDateTime.ToString("d MMM yyyy", CultureInfo.InvariantCulture);

    public static string FormatSize(long size) =>
        size < 1024
            ? size + " bytes"
            : (size / 1024.0).ToString("0.#", CultureInfo.InvariantCulture) + " KB";
}

public static class UploadJson
{
    public static bool Requested(HttpRequest request) =>
        string.Equals(request.Headers["X-Wicket-Upload"], "1", StringComparison.Ordinal);

    public static IActionResult Ok(CaseFile file, string key, bool review = false)
    {
        var current = file.History.FirstOrDefault(item => item.Key == key && item.Current);
        var slot = file.Files.FirstOrDefault(item => item.Key == key);
        return new JsonResult(new
        {
            ok = true,
            name = current?.DisplayName ?? slot?.DisplayName ?? "",
            sizeLabel = FileTile.FormatSize(current?.Size ?? 0),
            uploadedAt = current is null
                ? ""
                : current.UploadedAt.UtcDateTime.ToString("d MMM yyyy", CultureInfo.InvariantCulture),
            documentId = slot?.Id,
            versionId = current?.Id,
            review
        });
    }

    public static IActionResult Fail(string error) =>
        new BadRequestObjectResult(new { ok = false, error });
}
