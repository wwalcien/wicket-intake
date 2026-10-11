using System.Globalization;
using System.Text.Json;

namespace Intake.Rules;

public sealed record Imm5476Text(string Path, string Value, bool Rich, string? Label = null);

public sealed record Imm5476Choice(string Path, string State);

public sealed record Imm5476Dataset(string Tag, int Which, string Value, bool Rich, bool Replace = false);

public sealed record ImmNode(string Path, string Value, string? Lov = null, bool Replace = false);

public sealed record ImmField(string Path, string Value, string Kind = "text");

public sealed record Imm5476Instruction(
    IReadOnlyList<Imm5476Text> Text,
    IReadOnlyList<Imm5476Choice> Choice,
    IReadOnlyList<Imm5476Dataset> Datasets,
    IReadOnlyList<Imm5476Choice>? Check = null,
    IReadOnlyList<ImmNode>? Nodes = null,
    IReadOnlyList<ImmField>? Fields = null)
{
    public string ToJson()
    {
        return JsonSerializer.Serialize(this, JsonOptions);
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };
}

/// <summary>
/// Maps stored answers onto the November 2025 IMM 5476. The paths are the real
/// AcroForm names. Dataset indexes follow the blank datasets packet: family
/// name 0 is section A and 1 is section B, and dateApplicantSigned 1 is section E.
/// </summary>
public static class Imm5476
{
    public const string Code = "IMM5476";

    private const string ApplicantFamily = "IMM_5476[0].Page1[0].SectionA[0].familyName[0]";
    private const string ApplicantGiven = "IMM_5476[0].Page1[0].SectionA[0].givenName[0]";
    private const string ApplicantDob = "IMM_5476[0].Page1[0].SectionA[0].DOB[0]";
    private const string ApplicantEmail = "IMM_5476[0].Page1[0].SectionA[0].office[0]";
    private const string Appoint = "IMM_5476[0].Page1[0].RadioButtonList[0]";
    private const string RepFamily = "IMM_5476[0].Page1[0].SectionB[0].familyName[0]";
    private const string RepGiven = "IMM_5476[0].Page1[0].SectionB[0].givenName[0]";
    private const string Unpaid = "IMM_5476[0].Page1[0].SectionB[0].question6[0].questionI[0].uncompensated[0]";
    private const string Paid = "IMM_5476[0].Page1[0].SectionB[0].question6[0].questionII[0].compensated[0]";
    private const string UnpaidCiccId = "IMM_5476[0].Page1[0].SectionB[0].question6[0].questionI[0].membership[0]";
    private const string UnpaidLawId = "IMM_5476[0].Page1[0].SectionB[0].question6[0].questionI[0].membership2[0]";
    private const string UnpaidQuebecId = "IMM_5476[0].Page1[0].SectionB[0].question6[0].questionI[0].membership[1]";
    private const string OtherRep = "IMM_5476[0].Page1[0].SectionB[0].question6[0].questionI[0].otherRep[0]";
    private const string PaidCiccId = "IMM_5476[0].Page1[0].SectionB[0].question6[0].questionII[0].ICCRCMember[0]";
    private const string PaidLawId = "IMM_5476[0].Page1[0].SectionB[0].question6[0].questionII[0].membership[0]";
    private const string PaidQuebecId = "IMM_5476[0].Page1[0].SectionB[0].question6[0].questionII[0].quebecLaw[0]";
    private const string RepEmail = "IMM_5476[0].Page1[0].SectionB[0].question7[0].email[0]";
    private const string RepPhone = "IMM_5476[0].Page1[0].SectionB[0].question7[0].phoneNumber[0]";
    private const string ApplicantSigned = "IMM_5476[0].Page1[0].sectionE[0].dateApplicantSigned[0]";

    public static Imm5476Instruction Build(
        IReadOnlyDictionary<string, string> answers,
        IReadOnlyDictionary<string, string> representative)
    {
        var text = new List<Imm5476Text>();
        var choice = new List<Imm5476Choice>();
        var datasets = new List<Imm5476Dataset>();

        void put(string path, string tag, int which, string? value, bool rich = false)
        {
            if (string.IsNullOrWhiteSpace(value))
                return;
            var trimmed = value.Trim();
            text.Add(new Imm5476Text(path, trimmed, rich));
            datasets.Add(new Imm5476Dataset(tag, which, trimmed, rich));
        }

        put(ApplicantFamily, "familyName", 0, Take(answers, "person.family_name"), rich: true);
        put(ApplicantGiven, "givenName", 0, Take(answers, "person.given_names"));
        var dob = Take(answers, "person.date_of_birth");
        if (IsIsoDate(dob))
            put(ApplicantDob, "DOB", 0, dob);
        put(ApplicantEmail, "office", 0, Take(answers, "person.email"));

        if (IsYes(Take(answers, "representation.consent")))
        {
            choice.Add(new Imm5476Choice(Appoint, "0"));
            datasets.Add(new Imm5476Dataset("RadioButtonList", 0, "1", false));
        }

        var signed = Take(answers, "representation.signature_date");
        if (IsIsoDate(signed))
            put(ApplicantSigned, "dateApplicantSigned", 1, signed);

        var (given, family) = SplitName(Take(representative, "representative.name"));
        put(RepGiven, "givenName", 1, given);
        put(RepFamily, "familyName", 1, family, rich: true);
        put(RepEmail, "email", 0, Take(representative, "representative.email"));
        put(RepPhone, "phoneNumber", 0, Take(representative, "representative.phone"));
        AddStanding(choice, datasets, text, representative);

        return new Imm5476Instruction(text, choice, datasets);
    }

    private static void AddStanding(
        List<Imm5476Choice> choice,
        List<Imm5476Dataset> datasets,
        List<Imm5476Text> text,
        IReadOnlyDictionary<string, string> representative)
    {
        var fee = Take(representative, "representative.fee");
        var body = Take(representative, "representative.body");
        var membership = Take(representative, "representative.membership_id");
        var paid = string.Equals(fee, "paid", StringComparison.OrdinalIgnoreCase);
        var unpaid = string.Equals(fee, "unpaid", StringComparison.OrdinalIgnoreCase);
        if (!paid && !unpaid)
            return;

        var kind = BodyKind(body);
        if (paid && kind == "other" && body is null)
            kind = "cicc";
        if (unpaid && kind == "other" && body is null)
            kind = "friend";

        if (paid && kind == "cicc")
            Circle(choice, datasets, Paid, "0", "compensated", "1", text, PaidCiccId, "ICCRCMember", 0, membership);
        else if (paid && kind == "law")
            Circle(choice, datasets, Paid, "1", "compensated", "2", text, PaidLawId, "membership", 2, membership);
        else if (paid && kind == "quebec")
            Circle(choice, datasets, Paid, "2", "compensated", "3", text, PaidQuebecId, "quebecLaw", 0, membership);
        else if (unpaid && kind == "friend")
            Circle(choice, datasets, Unpaid, "0", "uncompensated", "1", text, null, null, 0, null);
        else if (unpaid && kind == "cicc")
            Circle(choice, datasets, Unpaid, "1", "uncompensated", "2", text, UnpaidCiccId, "membership", 0, membership);
        else if (unpaid && kind == "law")
            Circle(choice, datasets, Unpaid, "3", "uncompensated", "4", text, UnpaidLawId, "membership2", 0, membership);
        else if (unpaid && kind == "quebec")
            Circle(choice, datasets, Unpaid, "4", "uncompensated", "5", text, UnpaidQuebecId, "membership", 1, membership);
        else if (unpaid && body is not null)
            Circle(choice, datasets, Unpaid, "2", "uncompensated", "3", text, OtherRep, "otherRep", 0, body);
    }

    private static void Circle(
        List<Imm5476Choice> choice,
        List<Imm5476Dataset> datasets,
        string path,
        string state,
        string tag,
        string datasetValue,
        List<Imm5476Text> text,
        string? idPath,
        string? idTag,
        int idWhich,
        string? idValue)
    {
        choice.Add(new Imm5476Choice(path, state));
        datasets.Add(new Imm5476Dataset(tag, 0, datasetValue, false));
        if (idPath is null || idTag is null || string.IsNullOrWhiteSpace(idValue))
            return;
        var trimmed = idValue.Trim();
        text.Add(new Imm5476Text(idPath, trimmed, false));
        datasets.Add(new Imm5476Dataset(idTag, idWhich, trimmed, false));
    }

    private static string BodyKind(string? body)
    {
        if (string.IsNullOrWhiteSpace(body))
            return "other";
        var text = body.ToLowerInvariant();
        if (text.Contains("chambre", StringComparison.Ordinal) || text.Contains("notaire", StringComparison.Ordinal) || text.Contains("quebec", StringComparison.Ordinal) || text.Contains("québec", StringComparison.Ordinal))
            return "quebec";
        if (text.Contains("cicc", StringComparison.Ordinal) || text.Contains("iccrc", StringComparison.Ordinal) || text.Contains("college", StringComparison.Ordinal))
            return "cicc";
        if (text.Contains("law", StringComparison.Ordinal) || text.Contains("society", StringComparison.Ordinal) || text.Contains("lawyer", StringComparison.Ordinal))
            return "law";
        if (text.Contains("friend", StringComparison.Ordinal) || text.Contains("family", StringComparison.Ordinal))
            return "friend";
        return "other";
    }

    private static (string? Given, string? Family) SplitName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return (null, null);
        var parts = name.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0)
            return (null, null);
        if (parts.Length == 1)
            return (null, parts[0]);
        return (string.Join(" ", parts[..^1]), parts[^1]);
    }

    private static string? Take(IReadOnlyDictionary<string, string> bag, string key)
    {
        return bag.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value) ? value.Trim() : null;
    }

    private static bool IsYes(string? value)
    {
        return string.Equals(value, "yes", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsIsoDate(string? value)
    {
        return value is not null && DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _);
    }
}
