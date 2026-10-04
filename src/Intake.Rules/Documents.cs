namespace Intake.Rules;

public static class DocumentRules
{
    public static bool ApplicantMayReplace(bool locked, bool openChange, bool applicant)
    {
        return !applicant || !locked || openChange;
    }

    public static IReadOnlyList<Suggestion> WithoutDocument(IReadOnlyList<Suggestion> suggestions, string key)
    {
        var next = new List<Suggestion>();
        foreach (var suggestion in suggestions)
        {
            var citations = suggestion.Citations
                .Where(citation => !(citation.Source == "document" && string.Equals(citation.Key, key, StringComparison.Ordinal)))
                .ToArray();
            if (citations.Length == 0)
                continue;
            next.Add(citations.Length == suggestion.Citations.Count ? suggestion : suggestion with { Citations = citations });
        }

        return next;
    }
}
