using System.Text.Json;

namespace Intake.Rules;

public sealed record CaseApp(string Code, string Status, DateTimeOffset? PinnedAt = null);

public readonly record struct AppRef(string Code, string Program);

public static class ApplicationRules
{
    public const string Targeted = "targeted";
    public const string Exploratory = "exploratory";
    public const string Active = "active";
    public const string Narrowed = "narrowed";

    public sealed record Definition(string Code, string Label, string Program, string Chip, bool Exploratory = false);

    public static readonly IReadOnlyList<Definition> All = new Definition[]
    {
        new("visitor_trv", "Visitor visa (TRV)", "visitor", "Visitor"),
        new("eta", "Electronic travel authorization (eTA)", "visitor", "eTA"),
        new("study_permit", "Study permit", "study", "Study"),
        new("work_permit", "Work permit", "work", "Work"),
        new("pgwp", "Post-graduation work permit", "work", "PGWP"),
        new("ee_fsw", "Express Entry, Federal Skilled Worker", "ee", "FSW"),
        new("ee_cec", "Express Entry, Canadian Experience Class", "ee", "CEC"),
        new("ee_fst", "Express Entry, Federal Skilled Trades", "ee", "FST"),
        new("pnp", "Provincial Nominee (stream TBC by rep)", "pnp", "PNP"),
        new("family_sponsor_inland", "Spousal sponsorship, inland", "family", "Inland spouse"),
        new("family_sponsor_outland", "Spousal sponsorship, outland", "family", "Outland spouse"),
        new("study_to_pr", "Study to permanent residence", "study", "Study to PR"),
        new("aip", "Atlantic Immigration Program", "aip", "AIP"),
        new("rural", "Rural and francophone community pilots", "rural", "Rural"),
        new("exploratory_pr", "Best PR pathway", "exploratory", "Pathway", true)
    };

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static Definition? Find(string? code) =>
        All.FirstOrDefault(item => item.Code == code);

    public static string Chip(string code) => Find(code)?.Chip ?? code;

    public static string? ProgramOf(string code) => Find(code)?.Program;

    public static IReadOnlyList<CaseApp> FromProgram(string? program)
    {
        var match = program switch
        {
            "study" => "study_permit",
            "exploratory" => "exploratory_pr",
            _ => "visitor_trv"
        };
        if (Find(program ?? "") is Definition named)
            match = named.Code;
        return new[] { new CaseApp(match, Active, DateTimeOffset.UtcNow) };
    }

    public static string Write(IReadOnlyList<CaseApp> apps) => JsonSerializer.Serialize(apps, Json);

    public static IReadOnlyList<CaseApp> Read(string? json)
    {
        if (string.IsNullOrWhiteSpace(json) || json.Trim() == "[]")
            return Array.Empty<CaseApp>();
        try
        {
            return JsonSerializer.Deserialize<List<CaseApp>>(json, Json) ?? new List<CaseApp>();
        }
        catch (JsonException)
        {
            return Array.Empty<CaseApp>();
        }
    }

    public static IReadOnlyList<CaseApp> WithStatus(IReadOnlyList<CaseApp> apps, string code, string status)
    {
        return apps.Select(app => app.Code == code ? app with { Status = status } : app).ToArray();
    }

    public static bool IsExploratory(string? mode, string? json)
    {
        if (string.Equals(mode, Exploratory, StringComparison.Ordinal))
            return true;
        var active = Read(json).Where(app => app.Status == Active).ToArray();
        return active.Length == 1 && active[0].Code == "exploratory_pr";
    }

    public static string ModeOf(IReadOnlyList<CaseApp> apps) =>
        apps.Any(app => app.Status == Active && app.Code == "exploratory_pr") ? Exploratory : Targeted;

    public static string PrimaryProgram(IReadOnlyList<CaseApp> apps, string fallback)
    {
        var first = apps.FirstOrDefault(app => app.Status == Active);
        return first is null ? fallback : ProgramOf(first.Code) ?? fallback;
    }

    public static IReadOnlyList<AppRef> ActiveRefs(string? json, string fallbackProgram)
    {
        var active = Read(json).Where(app => app.Status == Active).ToArray();
        if (active.Length == 0)
            active = FromProgram(fallbackProgram).ToArray();
        return active
            .Select(app => new AppRef(app.Code, ProgramOf(app.Code) ?? fallbackProgram))
            .ToArray();
    }

    public static string Summary(IReadOnlyList<CaseApp>? apps, string fallbackProgram)
    {
        var active = (apps ?? Array.Empty<CaseApp>()).Where(app => app.Status == Active).ToArray();
        if (active.Length == 0)
            return Chip(FromProgram(fallbackProgram)[0].Code);
        return string.Join(", ", active.Select(app => Chip(app.Code)));
    }
}

public sealed record InviteChip(string Code, string Label, int Count);

public sealed record InvitePreview(
    IReadOnlyList<CompatibilityHit> Hits,
    int Questions,
    int Documents,
    int Shared,
    IReadOnlyList<InviteChip> Chips,
    bool Blocked)
{
    public static InvitePreview Build(ReleaseBody release, IReadOnlyList<string> codes, string? familyForm, DateOnly asOf)
    {
        var hits = CompatibilityRules.Evaluate(codes);
        if (codes.Count == 0)
            return new InvitePreview(hits, 0, 0, 0, Array.Empty<InviteChip>(), false);
        var refs = codes.Select(code => new AppRef(code, ApplicationRules.ProgramOf(code) ?? code)).ToArray();
        var interview = CatalogueRules.Compose(release, refs, new Dictionary<string, string>(), new HashSet<string>(), asOf, true, familyForm);
        var shared = interview.Questions.Count(question => (question.Apps?.Count ?? 0) > 1);
        var chips = codes.Select(code => new InviteChip(
            code,
            ApplicationRules.Chip(code),
            interview.Questions.Count(question => question.Apps?.Contains(code) == true && (question.Apps?.Count ?? 0) == 1)
            + interview.Documents.Count(document => document.Apps?.Contains(code) == true && (document.Apps?.Count ?? 0) == 1))).ToArray();
        return new InvitePreview(hits, interview.Questions.Count, interview.Documents.Count, shared, chips, hits.Any(hit => hit.Severity == CompatibilityRules.Block));
    }
}
