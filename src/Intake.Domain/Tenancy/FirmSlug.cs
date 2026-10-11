namespace Intake.Domain.Tenancy;

public static class FirmSlug
{
    private static readonly HashSet<string> Reserved = new(StringComparer.Ordinal)
    {
        "admin", "t", "logout", "css", "js", "brand", "wicket", "account"
    };

    public static string? Normalize(string? slug)
    {
        var text = (slug ?? "").Trim().ToLowerInvariant();
        if (text.Length < 2 || text.Length > 40)
            return null;
        if (!text.All(ch => char.IsAsciiLetterOrDigit(ch) || ch == '-'))
            return null;
        if (text.StartsWith('-') || text.EndsWith('-'))
            return null;
        if (Reserved.Contains(text))
            return null;
        return text;
    }
}
