namespace Intake.Rules;

public enum BoardTone
{
    Missing,
    Complete,
    Warning,
    Risk
}

public sealed record BoardField(string Key, string Prompt, string? Value, bool Required, bool Answered = true);

public sealed record BoardCard(
    string Id,
    string Title,
    BoardTone Tone,
    string ToneLabel,
    int Percent,
    int Filled,
    int Total,
    int Risks,
    int Warnings,
    int Missing,
    IReadOnlyList<BoardField> Fields,
    IReadOnlyList<FormProgress> Forms);

public sealed record BoardHealth(
    int Readiness,
    int Risks,
    int Warnings,
    int Complete,
    int Missing,
    string Phase,
    int FormsPercent);

public sealed record CaseBoard(BoardHealth Health, IReadOnlyList<BoardCard> Cards);

public static class BoardRules
{
    private static readonly (string Id, string Title, string[] Sections)[] Slots =
    {
        ("applicant", "Applicant", new[] { "Personal details", "Applicant", "Contact", "Background" }),
        ("passport", "Passport and identity", new[] { "Passport" }),
        ("travel", "Travel and purpose", new[] { "Details of the visit" }),
        ("family", "Family", new[] { "Family information", "Parents", "Children", "Siblings" }),
        ("education", "Education and work", new[] { "Intended study", "Education", "Employment" }),
        ("finances", "Finances", new[] { "Finances", "Funds" }),
        ("pathway", "Pathway", new[] { "Pathway" }),
        ("documents", "Documents", new[] { "Documents" }),
        ("forms", "Forms required", System.Array.Empty<string>()),
        ("flags", "Review flags", System.Array.Empty<string>()),
        ("representative", "Representative and consent", new[] { "Appointment", "Representative" })
    };

    private static readonly (string Key, string Prompt)[] RepresentativeFields =
    {
        ("representative.name", "Representative name"),
        ("representative.membership_id", "Membership id"),
        ("representative.body", "Membership body"),
        ("representative.email", "Representative email"),
        ("representative.phone", "Representative phone"),
        ("representative.fee", "Paid or unpaid")
    };

    public static CaseBoard Build(
        IReadOnlyList<AskedQuestion> questions,
        IReadOnlyList<AskedDocument> documents,
        IReadOnlyList<StoredName> files,
        IReadOnlyList<FormProgress> forms,
        IReadOnlyList<Suggestion> suggestions,
        IReadOnlyDictionary<string, string> representative,
        bool reviewAvailable,
        string phase,
        int requiredFilled,
        int requiredTotal)
    {
        var claimed = new HashSet<string>(StringComparer.Ordinal);
        var cards = new List<BoardCard>();
        foreach (var slot in Slots)
        {
            var fields = new List<BoardField>();
            if (slot.Id == "documents")
            {
                foreach (var document in documents.OrderBy(item => item.Order))
                {
                    var stored = files.FirstOrDefault(item => item.Key == document.Key);
                    fields.Add(new BoardField(document.Key, document.Prompt, stored?.Name, document.Required, !string.IsNullOrWhiteSpace(stored?.Name)));
                }
            }
            else if (slot.Id != "forms" && slot.Id != "flags")
            {
                foreach (var question in questions.Where(item => Belongs(item, slot)))
                {
                    if (!claimed.Add(question.Key))
                        continue;
                    var answered = question.Key != HistoryRules.Key || HistoryRules.IsComplete(question.Value, question.LookbackYears, DateOnly.FromDateTime(DateTime.UtcNow));
                    fields.Add(new BoardField(question.Key, question.Prompt, question.Value, question.Required, answered && !string.IsNullOrWhiteSpace(question.Value)));
                }
            }

            if (slot.Id == "representative")
            {
                foreach (var field in RepresentativeFields)
                {
                    if (fields.Any(item => item.Key == field.Key))
                        continue;
                    representative.TryGetValue(field.Key, out var value);
                    fields.Add(new BoardField(field.Key, field.Prompt, string.IsNullOrWhiteSpace(value) ? null : value.Trim(), true, !string.IsNullOrWhiteSpace(value)));
                }
            }

            cards.Add(Score(slot.Id, slot.Title, fields, slot.Id == "forms" ? forms : Array.Empty<FormProgress>(), suggestions, reviewAvailable));
        }

        var readiness = requiredTotal == 0 ? 0 : 100 * requiredFilled / requiredTotal;
        var formsPercent = forms.Count == 0
            ? 0
            : forms.Sum(form => form.Total == 0 ? 0 : 100 * form.Filled / form.Total) / forms.Count;
        var health = new BoardHealth(
            readiness,
            suggestions.Count(item => item.Severity == Severity.Risk),
            suggestions.Count(item => item.Severity == Severity.Warning),
            cards.Count(card => card.Tone == BoardTone.Complete),
            cards.Count(card => card.Tone == BoardTone.Missing),
            phase,
            formsPercent);
        return new CaseBoard(health, cards);
    }

    private static bool Belongs(AskedQuestion question, (string Id, string Title, string[] Sections) slot)
    {
        if (slot.Sections.Contains(question.Section))
            return true;
        if (slot.Id != "applicant")
            return false;
        return Slots.All(item => !item.Sections.Contains(question.Section));
    }

    private static BoardCard Score(
        string id,
        string title,
        IReadOnlyList<BoardField> fields,
        IReadOnlyList<FormProgress> forms,
        IReadOnlyList<Suggestion> suggestions,
        bool reviewAvailable)
    {
        if (id == "flags")
        {
            var risks = suggestions.Count(item => item.Severity == Severity.Risk);
            var warnings = suggestions.Count(item => item.Severity == Severity.Warning);
            BoardTone tone;
            string label;
            if (risks > 0)
            {
                tone = BoardTone.Risk;
                label = "Risk";
            }
            else if (warnings > 0)
            {
                tone = BoardTone.Warning;
                label = "Warning";
            }
            else if (!reviewAvailable)
            {
                tone = BoardTone.Missing;
                label = "Review off";
            }
            else if (suggestions.Count == 0)
            {
                tone = BoardTone.Missing;
                label = "No review yet";
            }
            else
            {
                tone = BoardTone.Complete;
                label = "Clear";
            }

            var percent = risks + warnings == 0 ? 100 : 0;
            return new BoardCard(id, title, tone, label, percent, suggestions.Count, suggestions.Count, risks, warnings, 0, fields, forms);
        }

        if (id == "forms")
        {
            var filled = forms.Sum(form => form.Filled);
            var total = forms.Sum(form => form.Total);
            var percent = total == 0 ? 0 : 100 * filled / total;
            var missing = forms.Sum(form => form.Missing.Count);
            var tone = forms.Count > 0 && missing == 0 ? BoardTone.Complete : BoardTone.Missing;
            var label = tone == BoardTone.Complete ? "Complete" : forms.Count == 0 ? "Not started" : "Missing";
            return new BoardCard(id, title, tone, label, percent, filled, total, 0, 0, missing, fields, forms);
        }

        var keys = fields.Select(field => field.Key).ToHashSet(StringComparer.Ordinal);
        var risksOnCard = suggestions.Count(item => item.Severity == Severity.Risk && item.Citations.Any(citation => keys.Contains(citation.Key)));
        var warningsOnCard = suggestions.Count(item => item.Severity == Severity.Warning && item.Citations.Any(citation => keys.Contains(citation.Key)));
        var required = fields.Where(field => field.Required).ToArray();
        var pool = required.Length > 0 ? required : fields.ToArray();
        var done = pool.Count(field => field.Answered);
        var percentFields = pool.Length == 0 ? 0 : 100 * done / pool.Length;
        var missingFields = pool.Count(field => !field.Answered);
        BoardTone cardTone;
        string cardLabel;
        if (risksOnCard > 0)
        {
            cardTone = BoardTone.Risk;
            cardLabel = "Risk";
        }
        else if (warningsOnCard > 0)
        {
            cardTone = BoardTone.Warning;
            cardLabel = "Warning";
        }
        else if (pool.Length == 0 || done == 0)
        {
            cardTone = BoardTone.Missing;
            cardLabel = "Not started";
        }
        else if (missingFields > 0)
        {
            cardTone = BoardTone.Missing;
            cardLabel = "Missing";
        }
        else
        {
            cardTone = BoardTone.Complete;
            cardLabel = "Complete";
        }

        return new BoardCard(id, title, cardTone, cardLabel, percentFields, done, pool.Length, risksOnCard, warningsOnCard, missingFields, fields, forms);
    }
}

public sealed record StoredName(string Key, string Name);
