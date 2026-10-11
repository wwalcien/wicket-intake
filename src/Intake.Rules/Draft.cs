using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Intake.Rules;

public static class DraftRules
{
    public const string PassportDocument = "doc.passport";
    public const string ResumeDocument = "doc.resume";
    public const string High = "high";
    public const string Low = "low";
    public const string BlankFile = "Nothing on this file could be read. Fields were left blank.";
    public const string MissingVisionKey = "This scan could not be read because the vision key is not set. Fields were left blank.";
    public const string UnreadableScan = "This scan could not be read. Fields were left blank.";

    public static string NoScanPhoto(string documentKey) =>
        documentKey == ResumeDocument
            ? "This scan has no photo the reader can send. Upload a JPEG or PNG of the CV. Fields were left blank."
            : "This scan has no photo the reader can send. Upload a JPEG or PNG of the passport. Fields were left blank.";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private static readonly Regex Tj = new(@"\(((?:\\.|[^\\)])*)\)\s*Tj", RegexOptions.Compiled);
    private static readonly Regex EducationLine = new(
        @"^Education:\s*([^|]+)\|([^|]+)\|([^|]+)\|([^|]+)\|([^|]+)\|([^|]+)\|([^|]+)\|([^|]+)\s*$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex WorkLine = new(
        @"^Work:\s*([^|]+)\|([^|]+)\|([^|]+)\|([^|]+)\|([^|]+)\|([^|]+)\|([^|]+)\|([^|]+)(?:\|([^|]+))?\s*$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Dictionary<string, (string Name, bool Explicit)> Places = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Vietnam"] = ("Vietnam", true),
        ["Vietnamese"] = ("Vietnam", false),
        ["Canada"] = ("Canada", true),
        ["Canadian"] = ("Canada", false),
        ["France"] = ("France", true),
        ["French"] = ("France", false),
        ["India"] = ("India", true),
        ["Indian"] = ("India", false),
        ["China"] = ("China", true),
        ["Chinese"] = ("China", false),
        ["Philippines"] = ("Philippines", true),
        ["Philippine"] = ("Philippines", false),
        ["Filipino"] = ("Philippines", false),
        ["Nigeria"] = ("Nigeria", true),
        ["Nigerian"] = ("Nigeria", false),
        ["Mexico"] = ("Mexico", true),
        ["Mexican"] = ("Mexico", false),
        ["Brazil"] = ("Brazil", true),
        ["Brazilian"] = ("Brazil", false),
        ["Korea"] = ("Korea", true),
        ["Korean"] = ("Korea", false),
        ["Japan"] = ("Japan", true),
        ["Japanese"] = ("Japan", false)
    };

    public sealed record Proposal(
        string Key,
        string Label,
        string Value,
        string Display,
        string DocumentKey,
        string DocumentName,
        string? Snippet,
        int? Page,
        string Confidence,
        string? Notice);

    public sealed record Batch(
        string DocumentKey,
        string DocumentName,
        IReadOnlyList<Proposal> Proposals,
        string? Failure);

    public sealed record AnswerState(string Value, bool Confirmed, string Origin);

    public sealed record Decision(
        IReadOnlyList<Proposal> Saved,
        IReadOnlyList<Proposal> Blocked,
        IReadOnlyList<Proposal> Skipped);

    public sealed record PassportSight(
        [property: JsonPropertyName("family_name")] string? FamilyName,
        [property: JsonPropertyName("given_names")] string? GivenNames,
        [property: JsonPropertyName("date_of_birth")] string? DateOfBirth,
        [property: JsonPropertyName("passport_number")] string? PassportNumber,
        [property: JsonPropertyName("issue_date")] string? IssueDate,
        [property: JsonPropertyName("expiry_date")] string? ExpiryDate,
        [property: JsonPropertyName("nationality")] string? Nationality,
        [property: JsonPropertyName("issuing_country")] string? IssuingCountry);

    public sealed record HistorySight(
        [property: JsonPropertyName("type")] string? Type,
        [property: JsonPropertyName("from")] string? From,
        [property: JsonPropertyName("to")] string? To,
        [property: JsonPropertyName("city")] string? City,
        [property: JsonPropertyName("country")] string? Country,
        [property: JsonPropertyName("employer")] string? Employer,
        [property: JsonPropertyName("job_title")] string? JobTitle,
        [property: JsonPropertyName("institution")] string? Institution,
        [property: JsonPropertyName("program")] string? Program,
        [property: JsonPropertyName("credential")] string? Credential,
        [property: JsonPropertyName("study_load")] string? StudyLoad,
        [property: JsonPropertyName("hours_per_week")] int? HoursPerWeek,
        [property: JsonPropertyName("paid")] string? Paid,
        [property: JsonPropertyName("teer")] string? Teer,
        [property: JsonPropertyName("note")] string? Note);

    public sealed record ResumeSight(
        [property: JsonPropertyName("entries")] IReadOnlyList<HistorySight>? Entries,
        [property: JsonPropertyName("highest_credential")] string? HighestCredential);

    public static bool Reads(string? key) =>
        key is PassportDocument or ResumeDocument;

    public static string TextOf(byte[]? content)
    {
        if (content is null || content.Length == 0)
            return "";
        if (content.Length >= 4 && content[0] == 0x25 && content[1] == 0x50 && content[2] == 0x44 && content[3] == 0x46)
        {
            var raw = Encoding.Latin1.GetString(content);
            var lines = new List<string>();
            foreach (Match match in Tj.Matches(raw))
                lines.Add(Unescape(match.Groups[1].Value));
            return string.Join('\n', lines);
        }

        var text = Encoding.UTF8.GetString(content);
        if (text.Contains('\0') || !text.Any(char.IsLetter))
            return "";
        return text;
    }

    public static Batch Read(string documentKey, string documentName, string? text)
    {
        var name = Shown(documentKey, documentName);
        if (string.IsNullOrWhiteSpace(text))
            return new Batch(documentKey, name, Array.Empty<Proposal>(), BlankFile);
        var notes = new List<string>();
        var proposals = documentKey switch
        {
            PassportDocument => Passport(documentKey, name, text, notes),
            ResumeDocument => Resume(documentKey, name, text, notes),
            _ => new List<Proposal>()
        };
        return Finish(documentKey, name, proposals, notes);
    }

    public static Batch SeePassport(string documentName, PassportSight sight)
    {
        var name = Shown(PassportDocument, documentName);
        var notes = new List<string>();
        var proposals = new List<Proposal>();
        AddName(proposals, PassportDocument, name, "person.family_name", "Family name", sight.FamilyName, null, notes);
        AddName(proposals, PassportDocument, name, "person.given_names", "Given names", sight.GivenNames, null, notes);
        AddDate(proposals, PassportDocument, name, "person.date_of_birth", "Date of birth", sight.DateOfBirth, null, notes);
        AddPassportNumber(proposals, PassportDocument, name, sight.PassportNumber, null, notes);
        AddDate(proposals, PassportDocument, name, "passport.issue_date", "Issue date", sight.IssueDate, null, notes);
        AddDate(proposals, PassportDocument, name, "passport.expiry_date", "Expiry date", sight.ExpiryDate, null, notes);
        AddCountry(proposals, PassportDocument, name, "person.citizenship", "Citizenship", sight.Nationality, null, false, notes, true);
        if (!string.IsNullOrWhiteSpace(sight.IssuingCountry))
            AddCountry(proposals, PassportDocument, name, "passport.issuing_country", "Issuing country", sight.IssuingCountry, null, false, notes, true);
        else if (!string.IsNullOrWhiteSpace(sight.Nationality))
            AddCountry(proposals, PassportDocument, name, "passport.issuing_country", "Issuing country", sight.Nationality, null, true, notes, true);
        return Finish(PassportDocument, name, proposals, notes);
    }

    public static Batch SeeResume(string documentName, ResumeSight sight)
    {
        var name = Shown(ResumeDocument, documentName);
        var notes = new List<string>();
        var entries = new List<HistoryRules.Entry>();
        var omittedSkill = false;
        var skippedWork = false;
        var skippedStudy = false;
        foreach (var item in sight.Entries ?? Array.Empty<HistorySight>())
        {
            var type = (item.Type ?? "").Trim().ToLowerInvariant();
            if (!Month(item.From ?? "", out var from) || !Month(item.To ?? "", out var to) || !PlainCountry(item.Country ?? "", out var country))
            {
                NoteSkip(type, notes, ref skippedStudy, ref skippedWork);
                continue;
            }

            var city = TitlePlace(item.City ?? "");
            if (city.Length == 0)
            {
                NoteSkip(type, notes, ref skippedStudy, ref skippedWork);
                continue;
            }

            var id = type + "-" + (entries.Count(entry => entry.Type == type) + 1).ToString(CultureInfo.InvariantCulture);
            HistoryRules.Entry entry;
            if (type == "work")
            {
                var teer = TeerOf(item.Teer);
                entry = new HistoryRules.Entry(
                    id,
                    "work",
                    from,
                    to,
                    city,
                    country,
                    Employer: TitlePlace(item.Employer ?? ""),
                    JobTitle: TitlePlace(item.JobTitle ?? ""),
                    HoursPerWeek: item.HoursPerWeek,
                    Paid: (item.Paid ?? "").Trim().ToLowerInvariant(),
                    Teer: teer);
            }
            else if (type == "study")
            {
                entry = new HistoryRules.Entry(
                    id,
                    "study",
                    from,
                    to,
                    city,
                    country,
                    Institution: TitlePlace(item.Institution ?? ""),
                    Program: TitlePlace(item.Program ?? ""),
                    Credential: (item.Credential ?? "").Trim().ToLowerInvariant(),
                    StudyLoad: StudyLoad(item.StudyLoad ?? ""));
            }
            else
            {
                entry = new HistoryRules.Entry(
                    id,
                    type,
                    from,
                    to,
                    city,
                    country,
                    Note: string.IsNullOrWhiteSpace(item.Note) ? null : item.Note.Trim());
            }

            if (!HistoryRules.CanStore(entry))
            {
                NoteSkip(type, notes, ref skippedStudy, ref skippedWork);
                continue;
            }

            if (type == "work" && entry.Teer is null)
                omittedSkill = true;
            entries.Add(entry);
        }

        if (skippedStudy)
            notes.Add("An education line could not be read, so it was left blank.");
        if (skippedWork)
            notes.Add("A work line was missing dates or hours, so it was left blank.");

        var proposals = new List<Proposal>();
        if (entries.Count > 0)
        {
            var history = HistoryRules.Write(new HistoryRules.Document(HistoryRules.SchemaVersion, null, entries));
            var notice = omittedSkill
                ? "NOC and TEER were not on the resume, so they were left blank."
                : null;
            proposals.Add(new Proposal(
                HistoryRules.Key,
                "Personal history",
                history,
                HistoryRules.Plain(history),
                ResumeDocument,
                name,
                null,
                null,
                High,
                notice));
        }

        var stated = (sight.HighestCredential ?? "").Trim().ToLowerInvariant();
        var level = HistoryRules.CredentialRank(stated) >= 0 ? stated : HistoryRules.HighestCredential(entries);
        if (level is not null)
        {
            proposals.Add(new Proposal(
                "education.level",
                "Education level",
                level,
                level,
                ResumeDocument,
                name,
                null,
                null,
                High,
                null));
        }

        return Finish(ResumeDocument, name, proposals, notes);
    }

    public static Batch ForCase(Batch batch, IReadOnlySet<string> questionKeys)
    {
        var kept = batch.Proposals.Where(item => questionKeys.Contains(item.Key)).ToArray();
        var failure = batch.Failure;
        if (kept.Length == 0 && batch.Proposals.Count > 0 && string.IsNullOrWhiteSpace(failure))
            failure = "Nothing on this file maps to a question on this application. Fields were left blank.";
        return batch with { Proposals = kept, Failure = failure };
    }

    public static Decision Resolve(
        IReadOnlyList<Proposal> proposals,
        IReadOnlyDictionary<string, AnswerState> current,
        IReadOnlyCollection<string>? selected,
        IReadOnlyCollection<string>? replace,
        bool acceptAllSafe)
    {
        var picked = selected is null
            ? new HashSet<string>(StringComparer.Ordinal)
            : new HashSet<string>(selected, StringComparer.Ordinal);
        var replacing = replace is null
            ? new HashSet<string>(StringComparer.Ordinal)
            : new HashSet<string>(replace, StringComparer.Ordinal);
        var saved = new List<Proposal>();
        var blocked = new List<Proposal>();
        var skipped = new List<Proposal>();
        foreach (var proposal in proposals)
        {
            var chosen = acceptAllSafe ? proposal.Confidence == High : picked.Contains(proposal.Key);
            if (!chosen)
            {
                skipped.Add(proposal);
                continue;
            }

            if (IsBlocked(proposal.Key, current, replacing))
                blocked.Add(proposal);
            else
                saved.Add(proposal);
        }

        return new Decision(saved, blocked, skipped);
    }

    public static bool IsBlocked(string key, IReadOnlyDictionary<string, AnswerState> current, IReadOnlySet<string>? replace = null)
    {
        if (replace is not null && replace.Contains(key))
            return false;
        if (!current.TryGetValue(key, out var state) || !state.Confirmed)
            return false;
        return Held(key, state.Value);
    }

    public static bool Held(string key, string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return false;
        if (key != HistoryRules.Key)
            return true;
        var document = HistoryRules.Read(value);
        return document.Entries.Count > 0 || !string.IsNullOrWhiteSpace(document.PreviousText);
    }

    public static Dictionary<string, string> Apply(Decision decision, IReadOnlyDictionary<string, string> existing)
    {
        var next = new Dictionary<string, string>(existing, StringComparer.Ordinal);
        foreach (var item in decision.Saved)
        {
            existing.TryGetValue(item.Key, out var prior);
            next[item.Key] = item.Key == HistoryRules.Key
                ? HistoryRules.MergePrevious(prior, item.Value)
                : item.Value;
        }

        return next;
    }

    public static string Pack(Batch batch) => JsonSerializer.Serialize(batch, Json);

    public static Batch? Unpack(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return null;
        try
        {
            return JsonSerializer.Deserialize<Batch>(json, Json);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static List<Proposal> Passport(string documentKey, string documentName, string text, List<string> notes)
    {
        var lines = Split(text);
        string? surname = null;
        string? given = null;
        string? birth = null;
        string? number = null;
        string? issued = null;
        string? expiry = null;
        string? nationality = null;
        string? issuing = null;
        string? surnameLine = null;
        string? givenLine = null;
        string? birthLine = null;
        string? numberLine = null;
        string? issuedLine = null;
        string? expiryLine = null;
        string? nationalityLine = null;
        string? issuingLine = null;
        foreach (var line in lines)
        {
            if (Take(line, "surname", out var family) || Take(line, "family name", out family))
            {
                surname = family;
                surnameLine = line;
            }
            else if (Take(line, "given names", out var names) || Take(line, "given name", out names))
            {
                given = names;
                givenLine = line;
            }
            else if (Take(line, "date of birth", out var dob))
            {
                birth = dob;
                birthLine = line;
            }
            else if (Take(line, "passport number", out var passport) || Take(line, "passport no.", out passport) || Take(line, "passport no", out passport))
            {
                number = passport;
                numberLine = line;
            }
            else if (Take(line, "date of issue", out var issue))
            {
                issued = issue;
                issuedLine = line;
            }
            else if (Take(line, "date of expiry", out var ends) || Take(line, "expiry date", out ends))
            {
                expiry = ends;
                expiryLine = line;
            }
            else if (Take(line, "issuing country", out var country))
            {
                issuing = country;
                issuingLine = line;
            }
            else if (Take(line, "nationality", out var nation))
            {
                nationality = nation;
                nationalityLine = line;
            }
        }

        var proposals = new List<Proposal>();
        AddName(proposals, documentKey, documentName, "person.family_name", "Family name", surname, surnameLine, notes);
        AddName(proposals, documentKey, documentName, "person.given_names", "Given names", given, givenLine, notes);
        AddDate(proposals, documentKey, documentName, "person.date_of_birth", "Date of birth", birth, birthLine, notes);
        AddPassportNumber(proposals, documentKey, documentName, number, numberLine, notes);
        AddDate(proposals, documentKey, documentName, "passport.issue_date", "Issue date", issued, issuedLine, notes);
        AddDate(proposals, documentKey, documentName, "passport.expiry_date", "Expiry date", expiry, expiryLine, notes);
        AddCountry(proposals, documentKey, documentName, "person.citizenship", "Citizenship", nationality, nationalityLine, false, notes);
        if (!string.IsNullOrWhiteSpace(issuing))
            AddCountry(proposals, documentKey, documentName, "passport.issuing_country", "Issuing country", issuing, issuingLine, false, notes);
        else if (!string.IsNullOrWhiteSpace(nationality))
            AddCountry(proposals, documentKey, documentName, "passport.issuing_country", "Issuing country", nationality, nationalityLine, true, notes);
        return proposals;
    }

    private static List<Proposal> Resume(string documentKey, string documentName, string text, List<string> notes)
    {
        var entries = new List<HistoryRules.Entry>();
        var study = 0;
        var work = 0;
        var skippedWork = false;
        var skippedStudy = false;
        var omittedSkill = false;
        foreach (var line in Split(text))
        {
            if (line.StartsWith("Education:", StringComparison.OrdinalIgnoreCase))
            {
            var education = EducationLine.Match(line);
            if (!education.Success)
            {
                skippedStudy = true;
                continue;
            }
                var credential = education.Groups[1].Value.Trim().ToLowerInvariant();
                var load = StudyLoad(education.Groups[8].Value);
                if (HistoryRules.CredentialRank(credential) < 0 || load is null || !Month(education.Groups[6].Value, out var from) || !Month(education.Groups[7].Value, out var to))
                {
                    skippedStudy = true;
                    continue;
                }

                study++;
                entries.Add(new HistoryRules.Entry(
                    "study-" + study.ToString(CultureInfo.InvariantCulture),
                    "study",
                    from,
                    to,
                    TitlePlace(education.Groups[4].Value),
                    TitlePlace(education.Groups[5].Value),
                    Institution: TitlePlace(education.Groups[2].Value),
                    Program: TitlePlace(education.Groups[3].Value),
                    Credential: credential,
                    StudyLoad: load));
                continue;
            }

            if (!line.StartsWith("Work:", StringComparison.OrdinalIgnoreCase))
                continue;
            var job = WorkLine.Match(line);
            if (!job.Success)
            {
                skippedWork = true;
                continue;
            }
            if (!Month(job.Groups[5].Value, out var started) || !Month(job.Groups[6].Value, out var ended) || !int.TryParse(job.Groups[7].Value.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var hours) || hours <= 0)
            {
                skippedWork = true;
                continue;
            }

            var paid = job.Groups[8].Value.Trim().ToLowerInvariant();
            if (paid is not ("paid" or "unpaid"))
            {
                skippedWork = true;
                continue;
            }

            string? teer = null;
            if (job.Groups[9].Success)
            {
                var token = job.Groups[9].Value.Trim();
                if (token is "0" or "1" or "2" or "3" or "4" or "5")
                    teer = token;
                else if (token.Length > 0)
                    omittedSkill = true;
            }
            else
            {
                omittedSkill = true;
            }

            work++;
            entries.Add(new HistoryRules.Entry(
                "work-" + work.ToString(CultureInfo.InvariantCulture),
                "work",
                started,
                ended,
                TitlePlace(job.Groups[3].Value),
                TitlePlace(job.Groups[4].Value),
                Employer: TitlePlace(job.Groups[2].Value),
                JobTitle: TitlePlace(job.Groups[1].Value),
                HoursPerWeek: hours,
                Paid: paid,
                Teer: teer));
        }

        if (skippedStudy)
            notes.Add("An education line could not be read, so it was left blank.");
        if (skippedWork)
            notes.Add("A work line was missing dates or hours, so it was left blank.");

        var proposals = new List<Proposal>();
        if (entries.Count == 0)
            return proposals;

        var history = HistoryRules.Write(new HistoryRules.Document(HistoryRules.SchemaVersion, null, entries));
        var notice = omittedSkill
            ? "NOC and TEER were not on the resume, so they were left blank."
            : null;
        proposals.Add(new Proposal(
            HistoryRules.Key,
            "Personal history",
            history,
            HistoryRules.Plain(history),
            documentKey,
            documentName,
            FirstUseful(Split(text)),
            1,
            High,
            notice));
        var level = HistoryRules.HighestCredential(entries);
        if (level is not null)
        {
            proposals.Add(new Proposal(
                "education.level",
                "Education level",
                level,
                level,
                documentKey,
                documentName,
                FirstUseful(Split(text).Where(line => line.StartsWith("Education:", StringComparison.OrdinalIgnoreCase)).ToArray()),
                1,
                High,
                null));
        }

        return proposals;
    }

    private static void AddName(List<Proposal> proposals, string documentKey, string documentName, string key, string label, string? raw, string? line, List<string> notes)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return;
        var value = TitleName(raw);
        if (value.Length == 0)
        {
            notes.Add(label + " could not be read, so it was left blank.");
            return;
        }

        proposals.Add(Item(documentKey, documentName, key, label, value, value, line, High, null));
    }

    private static void AddDate(List<Proposal> proposals, string documentKey, string documentName, string key, string label, string? raw, string? line, List<string> notes)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return;
        if (!Date(raw, out var value))
        {
            notes.Add(label + " could not be read, so it was left blank.");
            return;
        }

        proposals.Add(Item(documentKey, documentName, key, label, value, value, line, High, null));
    }

    private static void AddPassportNumber(List<Proposal> proposals, string documentKey, string documentName, string? raw, string? line, List<string> notes)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return;
        var value = new string(raw.Trim().ToUpperInvariant().Where(c => char.IsAsciiLetterOrDigit(c)).ToArray());
        if (value.Length < 5)
        {
            notes.Add("The passport number could not be read, so it was left blank.");
            return;
        }

        proposals.Add(Item(documentKey, documentName, "passport.number", "Passport number", value, value, line, High, null));
    }

    private static void AddCountry(List<Proposal> proposals, string documentKey, string documentName, string key, string label, string? raw, string? line, bool inferred, List<string> notes, bool allowPlain = false)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return;
        if (!Place(raw, out var name, out var named))
        {
            if (allowPlain && PlainCountry(raw, out name))
            {
                var plainConfidence = inferred ? Low : High;
                var plainNotice = inferred ? "Taken from the nationality line. Check the issuing country before you accept." : null;
                proposals.Add(Item(documentKey, documentName, key, label, name, name, line, plainConfidence, plainNotice));
                return;
            }

            notes.Add(label + " could not be matched to a country, so it was left blank.");
            return;
        }

        var confidence = named ? High : Low;
        string? notice = null;
        if (inferred)
        {
            confidence = Low;
            notice = "Taken from the nationality line. Check the issuing country before you accept.";
        }
        else if (!named)
        {
            notice = "This was a description, not a country name. Check it before you accept.";
        }

        proposals.Add(Item(documentKey, documentName, key, label, name, name, line, confidence, notice));
    }

    private static Proposal Item(string documentKey, string documentName, string key, string label, string value, string display, string? line, string confidence, string? notice) =>
        new(key, label, value, display, documentKey, documentName, line, line is null ? null : 1, confidence, notice);

    private static bool Take(string line, string label, out string value)
    {
        value = "";
        if (!line.StartsWith(label, StringComparison.OrdinalIgnoreCase))
            return false;
        if (line.Length == label.Length)
            return false;
        if (line[label.Length] is not (' ' or ':' or '\t'))
            return false;
        value = line[(label.Length + 1)..].Trim().TrimStart(':', '.', ' ');
        return value.Length > 0;
    }

    private static bool Place(string raw, out string name, out bool named)
    {
        var letters = new string(raw.Where(char.IsLetter).ToArray());
        if (Places.TryGetValue(letters, out var known))
        {
            name = known.Name;
            named = known.Explicit;
            return true;
        }

        name = "";
        named = false;
        return false;
    }

    private static bool PlainCountry(string raw, out string name)
    {
        var cleaned = string.Join(' ', raw.Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (cleaned.Length < 2 || cleaned.Length > 56 || cleaned.Any(c => !char.IsLetter(c) && c is not (' ' or '-' or '\'')))
        {
            name = "";
            return false;
        }

        name = CultureInfo.InvariantCulture.TextInfo.ToTitleCase(cleaned.ToLowerInvariant());
        return true;
    }

    private static bool Date(string raw, out string iso)
    {
        var text = CultureInfo.InvariantCulture.TextInfo.ToTitleCase(raw.Trim().ToLowerInvariant());
        var formats = new[] { "d MMM yyyy", "dd MMM yyyy", "yyyy-MM-dd", "dd/MM/yyyy", "d/M/yyyy", "MMM d yyyy", "MMMM d yyyy" };
        if (DateTime.TryParseExact(text, formats, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out var parsed))
        {
            iso = parsed.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            return true;
        }

        iso = "";
        return false;
    }

    private static bool Month(string raw, out string value)
    {
        var text = raw.Trim();
        if (text.Equals("present", StringComparison.OrdinalIgnoreCase))
        {
            value = "present";
            return true;
        }

        if (DateTime.TryParseExact(text, new[] { "yyyy-MM", "yyyy-MM-dd" }, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
        {
            value = parsed.ToString("yyyy-MM", CultureInfo.InvariantCulture);
            return true;
        }

        value = "";
        return false;
    }

    private static string? StudyLoad(string raw)
    {
        var text = raw.Trim().ToLowerInvariant().Replace(" ", "", StringComparison.Ordinal).Replace("-", "", StringComparison.Ordinal);
        if (text is "full" or "fulltime")
            return "full";
        if (text is "part" or "parttime")
            return "part";
        return null;
    }

    private static string TitleName(string raw)
    {
        var cleaned = string.Join(' ', raw.Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (cleaned.Length == 0 || cleaned.Any(c => !char.IsLetter(c) && c is not (' ' or '-' or '\'')))
            return "";
        return CultureInfo.InvariantCulture.TextInfo.ToTitleCase(cleaned.ToLowerInvariant());
    }

    private static string TitlePlace(string raw)
    {
        var cleaned = string.Join(' ', raw.Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return CultureInfo.InvariantCulture.TextInfo.ToTitleCase(cleaned.ToLowerInvariant());
    }

    private static List<string> Split(string text) =>
        text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n').Select(line => line.Trim()).Where(line => line.Length > 0).ToList();

    private static string Shown(string documentKey, string documentName) =>
        string.IsNullOrWhiteSpace(documentName) ? documentKey : documentName.Trim();

    private static Batch Finish(string documentKey, string name, List<Proposal> proposals, List<string> notes)
    {
        if (proposals.Count == 0 && notes.Count == 0)
            notes.Add(BlankFile);
        return new Batch(documentKey, name, proposals, notes.Count == 0 ? null : string.Join(" ", notes.Distinct(StringComparer.Ordinal)));
    }

    private static void NoteSkip(string type, List<string> notes, ref bool skippedStudy, ref bool skippedWork)
    {
        if (type == "study")
            skippedStudy = true;
        else if (type == "work")
            skippedWork = true;
        else
            notes.Add("A history line could not be read, so it was left blank.");
    }

    private static string? TeerOf(string? raw)
    {
        var token = (raw ?? "").Trim();
        return token is "0" or "1" or "2" or "3" or "4" or "5" ? token : null;
    }

    private static string? FirstUseful(IReadOnlyList<string> lines) =>
        lines.FirstOrDefault(line => !line.Equals("RESUME", StringComparison.OrdinalIgnoreCase) && !line.Equals("PASSPORT", StringComparison.OrdinalIgnoreCase));

    private static string Unescape(string value)
    {
        var builder = new StringBuilder(value.Length);
        for (var i = 0; i < value.Length; i++)
        {
            if (value[i] == '\\' && i + 1 < value.Length)
            {
                builder.Append(value[i + 1]);
                i++;
                continue;
            }

            builder.Append(value[i]);
        }

        return builder.ToString();
    }
}

public static class SampleDocuments
{
    public static byte[] PassportPdf() => Pdf(new[]
    {
        "PASSPORT",
        "Surname NGUYEN",
        "Given names MEI",
        "Nationality VIETNAM",
        "Date of birth 14 Mar 1992",
        "Passport No P1234567",
        "Date of issue 01 Jan 2020",
        "Date of expiry 01 Jan 2030"
    });

    public static byte[] ResumePdf() => Pdf(new[]
    {
        "RESUME",
        "Education: bachelors | Example University | Business | Hanoi | Vietnam | 2010-09 | 2014-06 | full",
        "Work: Cook | North Line Cafe | Toronto | Canada | 2024-01 | 2024-12 | 40 | paid",
        "Work: Baker | Atelier | Lyon | France | 2021-01 | 2023-12 | 40 | paid"
    });

    public static byte[] Pdf(IReadOnlyList<string> lines)
    {
        var stream = new StringBuilder();
        stream.Append("BT\n/F1 11 Tf\n72 740 Td\n");
        for (var i = 0; i < lines.Count; i++)
        {
            if (i > 0)
                stream.Append("0 -16 Td\n");
            stream.Append('(');
            foreach (var character in lines[i])
            {
                if (character is '(' or ')' or '\\')
                    stream.Append('\\');
                stream.Append(character);
            }

            stream.Append(") Tj\n");
        }

        stream.Append("ET\n");
        var body = stream.ToString();
        var objects = new[]
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Contents 4 0 R /Resources << /Font << /F1 5 0 R >> >> >>",
            "<< /Length " + body.Length.ToString(CultureInfo.InvariantCulture) + " >>\nstream\n" + body + "endstream",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>"
        };
        var builder = new StringBuilder();
        builder.Append("%PDF-1.4\n");
        var offsets = new int[objects.Length + 1];
        for (var i = 0; i < objects.Length; i++)
        {
            offsets[i + 1] = builder.Length;
            builder.Append(i + 1);
            builder.Append(" 0 obj\n");
            builder.Append(objects[i]);
            builder.Append("\nendobj\n");
        }

        var xref = builder.Length;
        builder.Append("xref\n0 ");
        builder.Append(objects.Length + 1);
        builder.Append("\n0000000000 65535 f \n");
        for (var i = 1; i <= objects.Length; i++)
        {
            builder.Append(offsets[i].ToString("0000000000", CultureInfo.InvariantCulture));
            builder.Append(" 00000 n \n");
        }

        builder.Append("trailer << /Size ");
        builder.Append(objects.Length + 1);
        builder.Append(" /Root 1 0 R >>\nstartxref\n");
        builder.Append(xref);
        builder.Append("\n%%EOF\n");
        return Encoding.ASCII.GetBytes(builder.ToString());
    }
}
