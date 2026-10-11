namespace Intake.Rules;

public static class CarryRules
{
    public const string Origin = "carried";
    public const string IdentityForm = "IDENTITY";
    public const string PassportSlot = "doc.passport";

    public static bool StaysOnTheFile(string? key)
    {
        if (string.IsNullOrWhiteSpace(key))
            return true;
        if (key.StartsWith("visit.", StringComparison.Ordinal)
            || key.StartsWith("study.", StringComparison.Ordinal)
            || key.StartsWith("representative.", StringComparison.Ordinal))
            return true;
        return key is "representation.consent" or "representation.signature_date" or FamilyForms.Key;
    }

    public static string SourceName(string? applicationsJson, string fallbackProgram)
    {
        var apps = ApplicationRules.Read(applicationsJson).Where(app => app.Status == ApplicationRules.Active).ToArray();
        if (apps.Length == 0)
            apps = ApplicationRules.FromProgram(fallbackProgram).ToArray();
        return string.Join(", ", apps.Select(app => ApplicationRules.Find(app.Code)?.Label ?? ApplicationRules.Chip(app.Code)));
    }

    public static string? Note(IEnumerable<string> sourceNames)
    {
        var names = sourceNames.Where(name => !string.IsNullOrWhiteSpace(name)).Distinct(StringComparer.Ordinal).ToArray();
        if (names.Length == 0)
            return null;
        var body = names.Length == 1
            ? names[0]
            : names.Length == 2
                ? names[0] + " and " + names[1]
                : string.Join(", ", names.Take(names.Length - 1)) + ", and " + names[^1];
        var note = "Brought from " + body + ".";
        return note.Length <= 300 ? note : note[..297] + "...";
    }
}
