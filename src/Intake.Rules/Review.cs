using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Intake.Rules;

public enum Severity
{
    Info,
    Warning,
    Risk
}

public sealed record Citation(string Source, string Key, string Note);

public sealed record Suggestion(Severity Severity, string Title, string Detail, IReadOnlyList<Citation> Citations);

public sealed record PacketQuestion(string Key, bool Required, string? Value);

public sealed record PacketDocument(string Key, bool Required, bool Uploaded);

public sealed record ReviewPacket(
    string CaseId,
    string Program,
    string ReleaseHash,
    DateTimeOffset AsOf,
    IReadOnlyList<PacketQuestion> Questions,
    IReadOnlyList<PacketDocument> Documents,
    string? Phase = null);

public sealed record ReviewResult(IReadOnlyList<Suggestion> Suggestions, ClientGist? Gist = null);

public interface ICaseReviewer
{
    string ModelName { get; }
    string PromptVersion { get; }
    ReviewResult Review(ReviewPacket packet);
}

public static class ReviewRules
{
    public const string PromptVersion = "2026-10-04.3";

    public static ReviewResult KeepCited(ReviewPacket packet, ReviewResult raw)
    {
        var known = packet.Questions.Select(q => q.Key).Concat(packet.Documents.Select(d => d.Key)).ToHashSet(StringComparer.Ordinal);
        var kept = raw.Suggestions
            .Where(suggestion => suggestion.Citations.Count > 0 && suggestion.Citations.All(citation => known.Contains(citation.Key)))
            .ToArray();
        return new ReviewResult(kept, raw.Gist);
    }

    public static string Hash(ReviewPacket packet)
    {
        var json = JsonSerializer.Serialize(new
        {
            packet.CaseId,
            packet.Program,
            packet.ReleaseHash,
            questions = packet.Questions.OrderBy(q => q.Key, StringComparer.Ordinal).Select(q => new { q.Key, q.Required, q.Value }),
            documents = packet.Documents.OrderBy(d => d.Key, StringComparer.Ordinal).Select(d => new { d.Key, d.Required, d.Uploaded })
        });
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(json))).ToLowerInvariant();
    }
}

public sealed class FakeCaseReviewer : ICaseReviewer
{
    public string ModelName => "fake-rules-1";
    public string PromptVersion => ReviewRules.PromptVersion;

    public ReviewResult Review(ReviewPacket packet)
    {
        var suggestions = new List<Suggestion>();
        var expiry = packet.Questions.FirstOrDefault(q => q.Key == "passport.expiry_date");
        if (expiry?.Value is not null && DateOnly.TryParse(expiry.Value, out var expiryDate))
        {
            var today = DateOnly.FromDateTime(packet.AsOf.UtcDateTime);
            var spoken = expiryDate.ToString("d MMMM yyyy", CultureInfo.InvariantCulture);
            if (expiryDate < today)
            {
                suggestions.Add(new Suggestion(
                    Severity.Risk,
                    "Passport expiry is in the past",
                    "The passport expired on " + spoken + ", which is before the review date. An expired passport is a common reason a visitor or study application is refused. This is a suggestion for the professional, not a decision.",
                    new[] { new Citation("answer", "passport.expiry_date", expiry.Value) }));
            }
            else if (expiryDate < today.AddMonths(6))
            {
                suggestions.Add(new Suggestion(
                    Severity.Warning,
                    "Passport expires within six months",
                    "The passport is dated " + spoken + ". Many offices expect the passport to remain valid well past the stay. This is a suggestion for the professional, not a decision.",
                    new[] { new Citation("answer", "passport.expiry_date", expiry.Value) }));
            }
        }

        FlagDateOrder(packet, suggestions, "visit.arrival_date", "visit.departure_date", "The planned departure is before the planned arrival.");
        FlagDateOrder(packet, suggestions, "study.start_date", "study.end_date", "The study end date is before the start date.");

        var refused = packet.Questions.FirstOrDefault(q => q.Key == "background.visa_refused");
        if (refused?.Value == "yes")
        {
            suggestions.Add(new Suggestion(
                Severity.Risk,
                "Prior visa refusal is disclosed",
                "The applicant answered yes to a prior visa or entry refusal. The professional should read the explanation and the supporting documents before filing. This is a suggestion for the professional, not a decision.",
                new[] { new Citation("answer", "background.visa_refused", "yes") }));
        }

        foreach (var document in packet.Documents.Where(d => d.Required && !d.Uploaded))
        {
            suggestions.Add(new Suggestion(
                Severity.Warning,
                "Required document is missing",
                "The checklist still needs " + GistRules.LabelFor(document.Key) + ". This is a suggestion for the professional, not a decision.",
                new[] { new Citation("document", document.Key, "missing") }));
        }

        foreach (var question in packet.Questions.Where(q => q.Required && string.IsNullOrWhiteSpace(q.Value)))
        {
            suggestions.Add(new Suggestion(
                Severity.Risk,
                "Required answer is empty",
                Lead(question.Key) + " is required on this file and has no answer. This is a suggestion for the professional, not a decision.",
                new[] { new Citation("answer", question.Key, "empty") }));
        }

        var answers = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var question in packet.Questions)
        {
            if (!string.IsNullOrWhiteSpace(question.Value))
                answers[question.Key] = question.Value!;
        }

        var missing = packet.Questions.Where(question => question.Required && string.IsNullOrWhiteSpace(question.Value)).Select(question => question.Key).ToArray();
        var day = DateOnly.FromDateTime(packet.AsOf.UtcDateTime);
        var gist = GistRules.FromAnswers(packet.Program, answers, day, packet.Phase, missing, suggestions, BriefingVoice.Reviewer);
        return ReviewRules.KeepCited(packet, new ReviewResult(suggestions, gist));
    }

    private static string Lead(string key)
    {
        var label = GistRules.LabelFor(key);
        if (label.Length == 0)
            return label;
        return char.ToUpperInvariant(label[0]) + label[1..];
    }

    private static void FlagDateOrder(ReviewPacket packet, List<Suggestion> suggestions, string startKey, string endKey, string detail)
    {
        var start = packet.Questions.FirstOrDefault(q => q.Key == startKey);
        var end = packet.Questions.FirstOrDefault(q => q.Key == endKey);
        if (start?.Value is null || end?.Value is null)
            return;
        if (!DateOnly.TryParse(start.Value, out var startDate) || !DateOnly.TryParse(end.Value, out var endDate))
            return;
        if (endDate >= startDate)
            return;
        suggestions.Add(new Suggestion(
            Severity.Risk,
            "Dates are in an impossible order",
            detail + " This is a suggestion for the professional, not a decision.",
            new[]
            {
                new Citation("answer", startKey, start.Value),
                new Citation("answer", endKey, end.Value)
            }));
    }
}

public static class ReviewPlacement
{
    public static string? SingleAnswerKey(Suggestion suggestion)
    {
        if (suggestion.Citations.Count != 1)
            return null;
        var citation = suggestion.Citations[0];
        return citation.Source == "answer" ? citation.Key : null;
    }
}
