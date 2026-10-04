namespace Intake.Rules;

public sealed record GistClause(string Key, string Sentence);

public sealed record ClientGist(string Text, IReadOnlyList<GistClause> Clauses);

public static class GistRules
{
    private static readonly HashSet<string> Allowed = new(StringComparer.OrdinalIgnoreCase)
    {
        "age", "date", "of", "birth", "citizen", "citizenship", "country", "address",
        "marital", "status", "given", "names", "name", "family", "passport", "expiry",
        "purpose", "school", "province", "spouse", "applying", "for", "a", "an", "the",
        "visitor", "visa", "study", "permit", "planned", "arrival", "departure", "start", "and",
        "more", "required", "items", "are", "empty"
    };

    public static ClientGist FromAnswers(
        string program,
        IReadOnlyDictionary<string, string> answers,
        DateOnly asOf,
        string? phase,
        IReadOnlyList<string> missing)
    {
        var clauses = new List<GistClause>();
        void add(string key, string? sentence)
        {
            if (!string.IsNullOrWhiteSpace(sentence))
                clauses.Add(new GistClause(key, sentence));
        }

        add("person.given_names", Line(answers, "person.given_names", value => "Given names " + value + "."));
        add("person.family_name", Line(answers, "person.family_name", value => "Family name " + value + "."));
        if (answers.TryGetValue("person.date_of_birth", out var dob) && DateOnly.TryParse(dob, out var born))
        {
            var age = asOf.Year - born.Year;
            if (born > asOf.AddYears(-age))
                age--;
            add("person.date_of_birth", "Age " + age + ", date of birth " + dob + ".");
        }

        add("person.citizenship", Line(answers, "person.citizenship", value => "Citizenship " + value + "."));
        add("person.country_of_birth", Line(answers, "person.country_of_birth", value => "Country of birth " + value + "."));
        add("address.country", Line(answers, "address.country", value => "Address country " + value + "."));
        add("person.marital_status", Line(answers, "person.marital_status", value => "Marital status " + value + "."));
        add("spouse.family_name", Line(answers, "spouse.family_name", value => "Spouse family name " + value + "."));
        add("visit.purpose", Line(answers, "visit.purpose", value => "Purpose " + value + "."));
        add("visit.arrival_date", Line(answers, "visit.arrival_date", value => "Planned arrival " + value + "."));
        add("visit.departure_date", Line(answers, "visit.departure_date", value => "Planned departure " + value + "."));
        add("study.start_date", Line(answers, "study.start_date", value => "Study start " + value + "."));
        add("study.school_name", Line(answers, "study.school_name", value => "School " + value + "."));
        add("study.province", Line(answers, "study.province", value => "Province " + value + "."));
        add("passport.expiry_date", Line(answers, "passport.expiry_date", value => "Passport expiry " + value + "."));
        if (program == "visitor")
            add("case.program", "Applying for a visitor visa.");
        else if (program == "study")
            add("case.program", "Applying for a study permit.");
        if (phase is "Draft" or "Submitted" or "ChangesRequested" or "Accepted" or "Withdrawn")
            add("case.phase", "The file is " + phase + ".");

        var shown = missing.Take(6).ToArray();
        foreach (var key in shown)
            add("missing:" + key, "Still needed " + key + ".");
        var rest = missing.Count - shown.Length;
        if (rest > 0)
            add("case.more_missing", "And " + rest + " more required items are empty.");

        return KeepGrounded(new ClientGist("", clauses), answers, asOf);
    }

    public static ClientGist KeepGrounded(ClientGist candidate, IReadOnlyDictionary<string, string> answers, DateOnly asOf)
    {
        var kept = candidate.Clauses.Where(clause => Grounded(clause, answers, asOf)).ToArray();
        return new ClientGist(string.Join(" ", kept.Select(clause => clause.Sentence)), kept);
    }

    private static string? Line(IReadOnlyDictionary<string, string> answers, string key, Func<string, string> sentence)
    {
        if (!answers.TryGetValue(key, out var value) || string.IsNullOrWhiteSpace(value))
            return null;
        return sentence(value.Trim());
    }

    private static bool Grounded(GistClause clause, IReadOnlyDictionary<string, string> answers, DateOnly asOf)
    {
        if (clause.Key == "case.program")
            return clause.Sentence is "Applying for a visitor visa." or "Applying for a study permit.";
        if (clause.Key == "case.phase")
            return clause.Sentence is "The file is Draft." or "The file is Submitted." or "The file is ChangesRequested." or "The file is Accepted." or "The file is Withdrawn.";
        if (clause.Key.StartsWith("missing:", StringComparison.Ordinal))
            return clause.Sentence == "Still needed " + clause.Key["missing:".Length..] + ".";
        if (clause.Key == "case.more_missing")
            return System.Text.RegularExpressions.Regex.IsMatch(clause.Sentence, "^And [0-9]+ more required items are empty\\.$");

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
