namespace Intake.Rules;

public enum ApplicantPace
{
    NotStarted,
    InProgress,
    Complete,
    ChangesRequested
}

public sealed record ApplicantChange(Guid Id, string Key, string Note, string Status);

public sealed record ApplicantField(
    string Key,
    string Prompt,
    AnswerKind Kind,
    bool Required,
    string? Value,
    IReadOnlyList<string> Options,
    bool Document,
    string? FileName,
    bool Locked = false,
    IReadOnlyList<string>? Tags = null,
    int? LookbackYears = null);

public sealed record ApplicantAsk(Guid Id, string Key, string Note);

public sealed record ApplicantSection(
    string Id,
    string Title,
    ApplicantPace Pace,
    string PaceLabel,
    int Answered,
    int Total,
    int Percent,
    IReadOnlyList<ApplicantField> Fields,
    IReadOnlyList<ApplicantAsk> Asks,
    IReadOnlyList<string>? Tags = null);

public sealed record ApplicantHome(
    int Percent,
    int Answered,
    int Total,
    string? NextTitle,
    string Line,
    IReadOnlyList<ApplicantSection> Sections);

public static class ApplicantBoard
{
    public const int PageSize = 4;

    private static readonly (string Id, string Title, string[] Sections)[] Slots =
    {
        ("documents", "Start with documents", new[] { "Documents" }),
        ("applicant", "Applicant", new[] { "Personal details", "Applicant", "Contact", "Background" }),
        ("passport", "Passport and identity", new[] { "Passport" }),
        ("travel", "Travel and purpose", new[] { "Details of the visit" }),
        ("family", "Family", new[] { "Family information", "Parents", "Children", "Siblings" }),
        ("education", "Education and work", new[] { "Intended study", "Education", "Employment" }),
        ("finances", "Finances", new[] { "Finances", "Funds" }),
        ("pathway", "Pathway", new[] { "Pathway" }),
        ("representative", "Representative and consent", new[] { "Appointment", "Representative" })
    };

    public static ApplicantHome Build(
        IReadOnlyList<AskedQuestion> questions,
        IReadOnlyList<AskedDocument> documents,
        IReadOnlyList<StoredName> files,
        IReadOnlyList<ApplicantChange> changes,
        IReadOnlyDictionary<string, bool>? lockedDocuments = null,
        bool draftsWaiting = false)
    {
        var open = changes.Where(item => item.Status == "Open").ToArray();
        var claimed = new HashSet<string>(StringComparer.Ordinal);
        var sections = new List<ApplicantSection>();
        foreach (var slot in Slots)
        {
            var fields = new List<ApplicantField>();
            if (slot.Id == "documents")
            {
                foreach (var document in documents.OrderBy(item => item.Order))
                {
                    var stored = files.FirstOrDefault(item => item.Key == document.Key);
                    var locked = lockedDocuments is not null && lockedDocuments.TryGetValue(document.Key, out var isLocked) && isLocked;
                    fields.Add(new ApplicantField(document.Key, document.Prompt, AnswerKind.Text, document.Required, document.Uploaded ? document.Key : null, Array.Empty<string>(), true, stored?.Name, locked, document.Apps));
                }
            }
            else
            {
                foreach (var question in questions.Where(item => Belongs(item, slot)).OrderBy(item => item.SectionOrder).ThenBy(item => item.Order))
                {
                    if (!claimed.Add(question.Key))
                        continue;
                    fields.Add(new ApplicantField(question.Key, question.Prompt, question.Kind, question.Required, question.Value, question.Options, false, null, false, question.Apps, question.LookbackYears));
                }
            }

            if (fields.Count == 0)
                continue;

            var keys = fields.Select(field => field.Key).ToHashSet(StringComparer.Ordinal);
            var asks = open.Where(item => keys.Contains(item.Key)).Select(item => new ApplicantAsk(item.Id, item.Key, item.Note)).ToArray();
            var pool = fields.Where(field => field.Required).ToArray();
            if (pool.Length == 0)
                pool = fields.ToArray();
            var answered = pool.Count(Done);
            var started = pool.Count(field => Done(field) || Started(field));
            var percent = pool.Length == 0 ? 0 : 100 * answered / pool.Length;
            ApplicantPace pace;
            string label;
            if (asks.Length > 0)
            {
                pace = ApplicantPace.ChangesRequested;
                label = "Changes requested";
            }
            else if (started == 0)
            {
                pace = ApplicantPace.NotStarted;
                label = "Not started";
            }
            else if (answered < pool.Length)
            {
                pace = ApplicantPace.InProgress;
                label = "In progress";
            }
            else
            {
                pace = ApplicantPace.Complete;
                label = "Complete";
            }

            var tags = fields.SelectMany(field => field.Tags ?? Array.Empty<string>()).Distinct(StringComparer.Ordinal).ToArray();
            sections.Add(new ApplicantSection(slot.Id, slot.Title, pace, label, answered, pool.Length, percent, fields, asks, tags));
        }

        var total = sections.Sum(section => section.Total);
        var done = sections.Sum(section => section.Answered);
        var whole = total == 0 ? 0 : 100 * done / total;
        var documentsNext = sections.FirstOrDefault(section => section.Id == "documents" && section.Pace is ApplicantPace.NotStarted or ApplicantPace.InProgress);
        var next = sections.FirstOrDefault(section => section.Pace == ApplicantPace.ChangesRequested)
            ?? documentsNext
            ?? sections.FirstOrDefault(section => section.Pace == ApplicantPace.InProgress)
            ?? sections.FirstOrDefault(section => section.Pace == ApplicantPace.NotStarted);
        var line = next is null
            ? "You're ready to send this to the firm."
            : next.Pace == ApplicantPace.ChangesRequested
                ? "The firm asked for a change. Next up: " + next.Title + "."
                : next.Id == "documents"
                    ? draftsWaiting
                        ? "Some lines from your upload are not in the form yet. Add the ones you want."
                        : "Uploads come first. A passport or a CV can be read into your answers. You choose on the upload."
                    : "You're " + whole + "% there. Next up: " + next.Title + ".";
        return new ApplicantHome(whole, done, total, next?.Title, line, sections);
    }

    public static int PageCount(ApplicantSection section)
    {
        if (section.Fields.Count == 0)
            return 1;
        return (section.Fields.Count + PageSize - 1) / PageSize;
    }

    public static IReadOnlyList<ApplicantField> Page(ApplicantSection section, int step)
    {
        var index = Math.Max(0, step);
        return section.Fields.Skip(index * PageSize).Take(PageSize).ToArray();
    }

    public static (string? Section, int Step) Move(ApplicantHome home, string? sectionId, int step, int direction)
    {
        if (home.Sections.Count == 0)
            return (null, 0);
        var index = -1;
        for (var i = 0; i < home.Sections.Count; i++)
        {
            if (home.Sections[i].Id == sectionId)
            {
                index = i;
                break;
            }
        }

        if (index < 0)
            return (home.Sections[0].Id, 0);
        var pages = PageCount(home.Sections[index]);
        var target = step + direction;
        if (target >= 0 && target < pages)
            return (sectionId, target);
        var nextIndex = index + (direction < 0 ? -1 : 1);
        if (nextIndex < 0 || nextIndex >= home.Sections.Count)
            return (null, 0);
        var landing = direction < 0 ? PageCount(home.Sections[nextIndex]) - 1 : 0;
        return (home.Sections[nextIndex].Id, landing);
    }

    private static bool Done(ApplicantField field)
    {
        if (field.Document)
            return field.FileName is not null || !string.IsNullOrWhiteSpace(field.Value);
        if (field.Key == HistoryRules.Key)
            return HistoryRules.IsComplete(field.Value, field.LookbackYears, DateOnly.FromDateTime(DateTime.UtcNow));
        return !string.IsNullOrWhiteSpace(field.Value);
    }

    private static bool Started(ApplicantField field)
    {
        if (field.Key != HistoryRules.Key)
            return !string.IsNullOrWhiteSpace(field.Value);
        var document = HistoryRules.Read(field.Value);
        return document.Entries.Count > 0 || !string.IsNullOrWhiteSpace(document.PreviousText);
    }

    private static bool Belongs(AskedQuestion question, (string Id, string Title, string[] Sections) slot)
    {
        if (slot.Sections.Contains(question.Section))
            return true;
        if (slot.Id != "applicant")
            return false;
        return Slots.All(item => !item.Sections.Contains(question.Section));
    }
}
