namespace Intake.Rules;

public sealed record CompatibilityHit(string Id, string Severity, string Message, string SourceUrl);

public static class CompatibilityRules
{
    public sealed record Rule(string Id, string[] Apps, string Severity, string Message, string SourceUrl, string? AnswerKey = null, string? AnswerValue = null);

    public const string Block = "block";
    public const string Warn = "warn";
    public const string Info = "info";

    public static readonly IReadOnlyList<Rule> Table = new Rule[]
    {
        new(
            "trv_vs_eta",
            new[] { "visitor_trv", "eta" },
            Block,
            "A visitor visa and an eTA are alternatives. The traveller needs one of them, not both.",
            "https://www.canada.ca/en/immigration-refugees-citizenship/services/visit-canada/eta/eligibility.html"),
        new(
            "study_plus_trv_outland",
            new[] { "study_permit", "visitor_trv" },
            Info,
            "If a visa or an eTA is required, IRCC usually issues it with the study permit. Keep the visitor tick for counselling. Do not pay a separate visitor application unless an inland return visa is actually needed.",
            "https://www.canada.ca/en/immigration-refugees-citizenship/services/study-canada/study-permit/apply.html"),
        new(
            "study_plus_trv_inland",
            new[] { "study_permit", "visitor_trv" },
            Info,
            "A separate visitor visa from inside Canada can be valid when the person holds a study or work permit, needs to leave and return, and the visa is expired, expiring, or single-entry.",
            "https://www.canada.ca/en/immigration-refugees-citizenship/services/visit-canada/apply-new-temporary-resident-visa-within-canada.html"),
        new(
            "inland_vs_outland_spouse",
            new[] { "family_sponsor_inland", "family_sponsor_outland" },
            Block,
            "Inland spouse class and outland Family Class are two classes. The sponsor chooses one class for the filing.",
            "https://www.canada.ca/en/immigration-refugees-citizenship/services/application/application-forms-guides/guide-5289-sponsor-your-spouse-common-law-partner-conjugal-partner-dependent-child-complete-guide.html"),
        new(
            "applicant_vs_sponsor_person",
            new[] { "family_sponsor_inland", "sponsor_undertaking" },
            Block,
            "The person being sponsored and the sponsor are different people. Sponsor undertakings belong on the sponsor's own file, not on this invite.",
            "https://www.canada.ca/en/immigration-refugees-citizenship/services/application/application-forms-guides/imm5645.html"),
        new(
            "work_plus_trv",
            new[] { "work_permit", "visitor_trv" },
            Info,
            "A work permit from outside Canada often includes the visa or eTA. An inland visitor visa is a separate filing only when the worker needs to leave and return.",
            "https://www.canada.ca/en/immigration-refugees-citizenship/services/visit-canada/apply-new-temporary-resident-visa-within-canada.html"),
        new(
            "pgwp_then_ee",
            new[] { "pgwp", "ee_cec" },
            Info,
            "A post-graduation work permit followed by Canadian Experience Class is a sequence, not one same-day filing. The work can support CEC when the TEER and language rules are met.",
            "https://www.canada.ca/en/immigration-refugees-citizenship/services/immigrate-canada/express-entry/who-can-apply/canadian-experience-class.html"),
        new(
            "visitor_only_vs_study_intent",
            new[] { "visitor_trv" },
            Warn,
            "A visit whose purpose is study may cover a short course. A full program of study usually needs a study permit. This is a representative call.",
            "https://www.canada.ca/en/immigration-refugees-citizenship/services/study-canada/study-permit/eligibility.html",
            "visit.purpose",
            "study")
    };

    public static IReadOnlyList<CompatibilityHit> Evaluate(
        IReadOnlyCollection<string> codes,
        IReadOnlyDictionary<string, string>? answers = null)
    {
        var selected = new HashSet<string>(codes.Where(code => !string.IsNullOrWhiteSpace(code)), StringComparer.Ordinal);
        var hits = new List<CompatibilityHit>();
        foreach (var rule in Table)
        {
            if (!rule.Apps.All(selected.Contains))
                continue;
            if (rule.AnswerKey is not null)
            {
                if (answers is null || !answers.TryGetValue(rule.AnswerKey, out var value) || value != rule.AnswerValue)
                    continue;
                if (rule.Id == "visitor_only_vs_study_intent" && selected.Contains("study_permit"))
                    continue;
            }

            hits.Add(new CompatibilityHit(rule.Id, rule.Severity, rule.Message, rule.SourceUrl));
        }

        return hits;
    }
}
