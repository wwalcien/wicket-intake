using System.Globalization;
using System.Text;

namespace Intake.Rules;

public sealed record GistClause(string Key, string Sentence);

public sealed record ClientGist(string Text, IReadOnlyList<GistClause> Clauses);

public enum BriefingVoice
{
    Template,
    Reviewer
}

public static class GistRules
{
    private static readonly HashSet<string> Allowed = new(StringComparer.OrdinalIgnoreCase)
    {
        "age", "date", "of", "birth", "citizen", "citizenship", "country", "address",
        "marital", "status", "given", "names", "name", "family", "passport", "expiry",
        "purpose", "school", "province", "spouse", "applying", "for", "a", "an", "the",
        "visitor", "visa", "study", "permit", "planned", "arrival", "departure", "start", "and",
        "more", "required", "items", "are", "empty", "applicant", "is", "residence",
        "you", "briefing", "on", "this", "file"
    };

    private static readonly Dictionary<string, string> Labels = new(StringComparer.Ordinal)
    {
        ["person.sex"] = "sex",
        ["person.email"] = "the email address",
        ["person.phone"] = "a phone number",
        ["person.country_of_birth"] = "country of birth",
        ["person.citizenship"] = "citizenship",
        ["person.family_name"] = "family name",
        ["person.given_names"] = "given names",
        ["person.marital_status"] = "marital status",
        ["person.date_of_birth"] = "date of birth",
        ["address.country"] = "country of residence",
        ["address.city"] = "city",
        ["correspondence.language"] = "preferred language",
        ["family.mother_name"] = "mother's name",
        ["family.father_name"] = "father's name",
        ["family.has_children"] = "whether there are children",
        ["family.has_siblings"] = "whether there are siblings",
        ["family.package"] = "the family information form",
        ["representation.consent"] = "consent for the representative form",
        ["representation.signature_date"] = "the signature date for the representative form",
        ["passport.expiry_date"] = "the passport",
        ["passport.number"] = "the passport number",
        ["passport.issue_date"] = "the passport issue date",
        ["passport.issuing_country"] = "the passport issuing country",
        ["study.school_name"] = "the school",
        ["study.province"] = "the province",
        ["study.dli_number"] = "the DLI number",
        ["study.level"] = "the level of study",
        ["study.field"] = "the field of study",
        ["study.start_date"] = "the study start date",
        ["study.end_date"] = "the study end date",
        ["visit.purpose"] = "the purpose of the visit",
        ["background.visa_refused"] = "a prior visa refusal",
        ["doc.passport"] = "the passport copy",
        ["doc.resume"] = "a resume or CV",
        ["doc.photo"] = "a photo",
        ["doc.funds"] = "proof of funds",
        ["doc.invitation"] = "an invitation",
        ["doc.letter_of_acceptance"] = "the letter of acceptance",
        ["doc.pal"] = "the provincial attestation letter",
        ["doc.caq"] = "the Quebec acceptance certificate"
    };

    private static readonly Dictionary<string, string> Demonyms = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Vietnam"] = "Vietnamese",
        ["Canada"] = "Canadian",
        ["India"] = "Indian",
        ["China"] = "Chinese",
        ["Philippines"] = "Philippine",
        ["France"] = "French",
        ["Nigeria"] = "Nigerian",
        ["Mexico"] = "Mexican",
        ["Brazil"] = "Brazilian",
        ["Korea"] = "Korean",
        ["Japan"] = "Japanese"
    };

    private static readonly Dictionary<string, string> Provinces = new(StringComparer.OrdinalIgnoreCase)
    {
        ["AB"] = "Alberta",
        ["BC"] = "British Columbia",
        ["MB"] = "Manitoba",
        ["NB"] = "New Brunswick",
        ["NL"] = "Newfoundland and Labrador",
        ["NS"] = "Nova Scotia",
        ["NT"] = "the Northwest Territories",
        ["NU"] = "Nunavut",
        ["ON"] = "Ontario",
        ["PE"] = "Prince Edward Island",
        ["QC"] = "Quebec",
        ["SK"] = "Saskatchewan",
        ["YT"] = "Yukon"
    };

    public static string LabelFor(string key)
    {
        if (Labels.TryGetValue(key, out var label))
            return label;
        var tail = key.Contains('.') ? key[(key.LastIndexOf('.') + 1)..] : key;
        return tail.Replace('_', ' ');
    }

    public static ClientGist FromAnswers(
        string program,
        IReadOnlyDictionary<string, string> answers,
        DateOnly asOf,
        string? phase,
        IReadOnlyList<string> missing,
        IReadOnlyList<Suggestion>? suggestions = null,
        BriefingVoice voice = BriefingVoice.Template,
        bool offerReview = false)
    {
        _ = voice;
        var list = suggestions ?? Array.Empty<Suggestion>();
        var clauses = new List<GistClause>();
        var who = Who(answers, asOf, program, phase);
        if (who.Sentence is not null)
            clauses.Add(new GistClause("who|" + string.Join("|", who.Keys), who.Sentence));
        var concern = Concern(list, answers, asOf, offerReview);
        if (concern.Sentence is not null)
            clauses.Add(new GistClause(concern.Key, concern.Sentence));
        var gap = Gap(missing, list);
        if (gap.Sentence is not null)
            clauses.Add(new GistClause(gap.Key, gap.Sentence));
        return KeepGrounded(new ClientGist("", clauses), answers, asOf, missing, list, program, phase);
    }

    public static ClientGist KeepGrounded(
        ClientGist candidate,
        IReadOnlyDictionary<string, string> answers,
        DateOnly asOf,
        IReadOnlyList<string>? missing = null,
        IReadOnlyList<Suggestion>? suggestions = null,
        string? program = null,
        string? phase = null)
    {
        var kept = candidate.Clauses.Where(clause => Grounded(clause, answers, asOf, missing, suggestions, program, phase)).ToArray();
        return new ClientGist(string.Join("\n\n", kept.Select(clause => clause.Sentence)), kept);
    }

    private static (string? Sentence, string[] Keys) Who(
        IReadOnlyDictionary<string, string> answers,
        DateOnly asOf,
        string? program,
        string? phase)
    {
        var keys = new List<string>();
        string? read(string key)
        {
            if (!answers.TryGetValue(key, out var value) || string.IsNullOrWhiteSpace(value))
                return null;
            return value.Trim();
        }

        var given = read("person.given_names");
        var family = read("person.family_name");
        if (given is not null)
            keys.Add("person.given_names");
        if (family is not null)
            keys.Add("person.family_name");
        var name = given is not null && family is not null ? given + " " + family : given ?? family;
        int? age = null;
        if (read("person.date_of_birth") is string dob && DateOnly.TryParse(dob, out var born))
        {
            var years = asOf.Year - born.Year;
            if (born > asOf.AddYears(-years))
                years--;
            age = years;
            keys.Add("person.date_of_birth");
        }

        var citizen = read("person.citizenship");
        if (citizen is not null)
            keys.Add("person.citizenship");
        var home = read("address.country");
        if (home is not null)
            keys.Add("address.country");
        var marital = read("person.marital_status");
        if (marital is not null)
            keys.Add("person.marital_status");
        var school = read("study.school_name");
        var province = read("study.province");
        var purpose = read("visit.purpose");
        if (program == "study" && school is not null)
            keys.Add("study.school_name");
        if (program == "study" && school is not null && province is not null)
            keys.Add("study.province");
        if (program == "visitor" && purpose is not null)
            keys.Add("visit.purpose");
        var hope = Hope(program, school, province, purpose);
        if (hope is not null && program is "study" or "visitor")
            keys.Add("case.program");
        var phaseLine = PhaseLine(phase);
        if (phaseLine is not null)
            keys.Add("case.phase");

        if (name is null && age is null && citizen is null && hope is null && phaseLine is null)
            return (null, Array.Empty<string>());

        var text = new StringBuilder(name ?? "The applicant");
        text.Append(" is");
        if (age is not null)
            text.Append(" a ").Append(age.Value).Append("-year-old");
        if (citizen is not null)
        {
            if (Demonyms.TryGetValue(citizen, out var demonym))
            {
                if (age is null)
                    text.Append(" a");
                text.Append(' ').Append(demonym).Append(" citizen");
            }
            else
            {
                text.Append(age is null ? " a citizen of " : " citizen of ").Append(citizen);
            }
        }

        if (home is not null)
            text.Append(" living in ").Append(home);
        if (marital is not null)
            text.Append(", ").Append(marital);
        if (hope is not null)
            text.Append(", ").Append(hope);
        text.Append('.');
        if (phaseLine is not null)
            text.Append(' ').Append(phaseLine);
        return (text.ToString(), keys.ToArray());
    }

    private static string? Hope(string? program, string? school, string? province, string? purpose)
    {
        if (program == "study")
        {
            if (school is not null && province is not null)
                return "hoping to study at " + school + " in " + Place(province);
            if (school is not null)
                return "hoping to study at " + school;
            return "hoping to study";
        }

        if (program == "visitor")
            return purpose is not null ? "hoping to visit for " + purpose : "hoping to visit";
        return null;
    }

    private static string Place(string code) => Provinces.TryGetValue(code, out var name) ? name : code;

    private static string? PhaseLine(string? phase) => phase switch
    {
        "Draft" => "The file is still a draft.",
        "Submitted" => "The file has been submitted.",
        "ChangesRequested" => "The file is waiting on changes.",
        "Accepted" => "The file has been accepted.",
        "Withdrawn" => "The file has been withdrawn.",
        _ => null
    };

    private static (string? Sentence, string Key) Concern(
        IReadOnlyList<Suggestion> suggestions,
        IReadOnlyDictionary<string, string> answers,
        DateOnly asOf,
        bool offerReview)
    {
        if (suggestions.Count == 0)
            return offerReview ? ("Run the review when you want the risks called out.", "concern|review") : (null, "");

        var risks = suggestions.Count(item => item.Severity == Severity.Risk);
        var warnings = suggestions.Count(item => item.Severity == Severity.Warning);
        var top = suggestions.FirstOrDefault(item => item.Severity == Severity.Risk)
            ?? suggestions.FirstOrDefault(item => item.Severity == Severity.Warning)
            ?? suggestions[0];
        var cited = top.Citations.FirstOrDefault()?.Key;
        var text = new StringBuilder();
        if (cited == "passport.expiry_date"
            && answers.TryGetValue("passport.expiry_date", out var raw)
            && DateOnly.TryParse(raw, out var expiry))
        {
            var spoken = expiry.ToString("d MMMM yyyy", CultureInfo.InvariantCulture);
            text.Append(expiry < asOf
                ? "The main concern is the passport, which expired on " + spoken + ", so a new one is needed before filing."
                : "The main concern is the passport, which is dated " + spoken + ".");
        }
        else if (cited is not null)
        {
            text.Append("The main concern is ").Append(LabelFor(cited)).Append('.');
        }

        text.Append(" The review also raised ")
            .Append(risks).Append(risks == 1 ? " risk" : " risks")
            .Append(" and ")
            .Append(warnings).Append(warnings == 1 ? " warning" : " warnings")
            .Append('.');
        return (text.ToString().Trim(), "concern|" + (cited ?? "count"));
    }

    private static (string? Sentence, string Key) Gap(IReadOnlyList<string> missing, IReadOnlyList<Suggestion> suggestions)
    {
        var names = new List<string>();
        var covered = new List<string>();
        var skip = new HashSet<string>(StringComparer.Ordinal);
        var bothRepresentative = missing.Contains("representation.consent") && missing.Contains("representation.signature_date");
        foreach (var item in missing)
        {
            if (skip.Contains(item) || names.Count >= 5)
                continue;
            if (bothRepresentative && item is "representation.consent" or "representation.signature_date")
            {
                names.Add("consent and signature date for the representative form");
                covered.Add("representation.consent");
                covered.Add("representation.signature_date");
                skip.Add("representation.consent");
                skip.Add("representation.signature_date");
                continue;
            }

            names.Add(LabelFor(item));
            covered.Add(item);
        }

        var start = StartKey(missing, suggestions);
        if (names.Count == 0 && start is null)
            return (null, "");

        var text = new StringBuilder();
        if (names.Count > 0)
        {
            var rest = missing.Count - covered.Count;
            text.Append("We're still missing ").Append(JoinList(names));
            if (rest > 0)
                text.Append(", plus ").Append(rest).Append(" more");
            text.Append('.');
        }

        if (start is not null)
        {
            if (text.Length > 0)
                text.Append(' ');
            text.Append(start == "passport.expiry_date"
                ? "I'd start with the passport."
                : "I'd start with " + LabelFor(start) + ".");
        }

        var key = "gap|" + string.Join("|", covered) + (start is null ? "" : "|start:" + start);
        return (text.ToString(), key);
    }

    private static string? StartKey(IReadOnlyList<string> missing, IReadOnlyList<Suggestion> suggestions)
    {
        if (suggestions.Count > 0)
        {
            var top = suggestions.FirstOrDefault(item => item.Severity == Severity.Risk)
                ?? suggestions.FirstOrDefault(item => item.Severity == Severity.Warning)
                ?? suggestions[0];
            return top.Citations.FirstOrDefault()?.Key;
        }

        return missing.Count > 0 ? missing[0] : null;
    }

    private static string JoinList(IReadOnlyList<string> names)
    {
        if (names.Count == 1)
            return names[0];
        if (names.Count == 2)
            return names[0] + " and " + names[1];
        return string.Join(", ", names.Take(names.Count - 1)) + ", and " + names[^1];
    }

    private static bool Grounded(
        GistClause clause,
        IReadOnlyDictionary<string, string> answers,
        DateOnly asOf,
        IReadOnlyList<string>? missing,
        IReadOnlyList<Suggestion>? suggestions,
        string? program,
        string? phase)
    {
        var list = suggestions ?? Array.Empty<Suggestion>();
        var absent = missing ?? Array.Empty<string>();
        if (clause.Key.StartsWith("who|", StringComparison.Ordinal))
        {
            if (program is null)
                return false;
            var who = Who(answers, asOf, program, phase);
            return who.Sentence is not null
                && clause.Sentence == who.Sentence
                && clause.Key == "who|" + string.Join("|", who.Keys);
        }

        if (clause.Key.StartsWith("concern|", StringComparison.Ordinal))
        {
            var concern = Concern(list, answers, asOf, clause.Key == "concern|review");
            return concern.Sentence is not null && clause.Sentence == concern.Sentence && clause.Key == concern.Key;
        }

        if (clause.Key.StartsWith("gap|", StringComparison.Ordinal))
        {
            var gap = Gap(absent, list);
            return gap.Sentence is not null && clause.Sentence == gap.Sentence && clause.Key == gap.Key;
        }

        if (!answers.TryGetValue(clause.Key, out var value) || string.IsNullOrWhiteSpace(value))
            return false;
        value = value.Trim();
        if (!clause.Sentence.Contains(value, StringComparison.Ordinal))
            return false;

        var rest = clause.Sentence.Replace(value, " ", StringComparison.Ordinal);
        if (clause.Key == "person.date_of_birth" && DateOnly.TryParse(value, out var born))
        {
            var age = asOf.Year - born.Year;
            if (born > asOf.AddYears(-age))
                age--;
            rest = rest.Replace(age.ToString(), " ", StringComparison.Ordinal);
        }

        foreach (var word in Words(rest))
        {
            if (!Allowed.Contains(word))
                return false;
        }

        return true;
    }

    private static IEnumerable<string> Words(string text)
    {
        var current = new List<char>();
        foreach (var ch in text)
        {
            if (char.IsLetter(ch))
            {
                current.Add(ch);
                continue;
            }

            if (current.Count > 0)
            {
                yield return new string(current.ToArray());
                current.Clear();
            }
        }

        if (current.Count > 0)
            yield return new string(current.ToArray());
    }
}
