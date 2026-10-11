using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Intake.Rules;

public static class HistoryRules
{
    public const string Key = "employment.history";
    public const int SchemaVersion = 1;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private static readonly string[] Types = { "work", "study", "unemployed", "homemaker", "travel", "retired", "other" };
    private static readonly string[] Credentials = { "less_than_secondary", "secondary", "one_year", "two_year", "bachelors", "two_or_more", "masters", "phd" };

    public sealed record Entry(
        string Id,
        string Type,
        string From,
        string To,
        string City,
        string Country,
        string? Employer = null,
        string? JobTitle = null,
        string? Noc = null,
        string? Teer = null,
        int? HoursPerWeek = null,
        string? Paid = null,
        string? Institution = null,
        string? Program = null,
        string? Credential = null,
        string? StudyLoad = null,
        string? Note = null);

    public sealed record Document(int Version, string? PreviousText, IReadOnlyList<Entry> Entries);

    public sealed record MonthMark(string Key, string Label, string Kind);

    public sealed record Coverage(
        DateOnly WindowStart,
        DateOnly WindowEnd,
        IReadOnlyList<MonthMark> Months,
        IReadOnlyList<string> Gaps,
        IReadOnlyList<string> Overlaps);

    public sealed record SkilledWork(int? CanadianYears, int? ForeignYears, IReadOnlyList<string> Gaps);

    public static Document Read(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return new Document(SchemaVersion, null, Array.Empty<Entry>());
        var trimmed = raw.Trim();
        if (trimmed.StartsWith('{'))
        {
            try
            {
                var parsed = JsonSerializer.Deserialize<Document>(trimmed, Json);
                if (parsed is not null && parsed.Version >= 1)
                    return parsed with { Entries = parsed.Entries ?? Array.Empty<Entry>() };
            }
            catch (JsonException)
            {
            }
        }

        return new Document(SchemaVersion, trimmed, Array.Empty<Entry>());
    }

    public static string Write(Document document) =>
        JsonSerializer.Serialize(document with { Version = SchemaVersion, Entries = document.Entries ?? Array.Empty<Entry>() }, Json);

    public static string MergePrevious(string? existing, string incoming)
    {
        var next = Read(incoming);
        var prior = Read(existing);
        var previous = FirstText(next.PreviousText, prior.PreviousText);
        if (string.IsNullOrWhiteSpace(previous) && prior.Entries.Count == 0 && !string.IsNullOrWhiteSpace(existing) && !existing.TrimStart().StartsWith('{'))
            previous = existing.Trim();
        return Write(next with { PreviousText = string.IsNullOrWhiteSpace(previous) ? null : previous.Trim() });
    }

    public static IReadOnlyList<Entry> NewestFirst(IReadOnlyList<Entry> entries) =>
        entries
            .OrderByDescending(entry => MonthKey(entry.From))
            .ThenByDescending(entry => entry.To == "present")
            .ToArray();

    public static bool IsComplete(string? raw, int? lookbackYears, DateOnly asOf)
    {
        var document = Read(raw);
        if (document.Entries.Count == 0 || document.Entries.Any(entry => !IsValid(entry)))
            return false;
        if (lookbackYears is null or <= 0)
            return true;
        return Assess(document, lookbackYears.Value, asOf).Gaps.Count == 0;
    }

    public static Coverage Assess(Document document, int lookbackYears, DateOnly asOf)
    {
        var end = new DateOnly(asOf.Year, asOf.Month, 1);
        var start = end.AddYears(-lookbackYears);
        var ranges = document.Entries.Select(entry => RangeOf(entry, asOf)).Where(range => range is not null).Select(range => range!.Value).ToArray();
        var months = new List<MonthMark>();
        var uncovered = new List<DateOnly>();
        for (var month = start; month <= end; month = month.AddMonths(1))
        {
            var hits = ranges.Count(range => month >= range.Start && month <= range.End);
            string kind;
            if (hits >= 2)
                kind = "overlap";
            else if (hits == 1)
                kind = "covered";
            else
            {
                uncovered.Add(month);
                kind = "open";
            }

            months.Add(new MonthMark(month.ToString("yyyy-MM", CultureInfo.InvariantCulture), Label(month), kind));
        }

        var gaps = new List<string>();
        var index = 0;
        while (index < uncovered.Count)
        {
            var runStart = index;
            while (index + 1 < uncovered.Count && uncovered[index + 1] == uncovered[index].AddMonths(1))
                index++;
            var length = index - runStart + 1;
            if (length > 1)
            {
                gaps.Add("Missing " + Label(uncovered[runStart]) + " to " + Label(uncovered[index]));
                for (var mark = runStart; mark <= index; mark++)
                {
                    var key = uncovered[mark].ToString("yyyy-MM", CultureInfo.InvariantCulture);
                    var at = months.FindIndex(item => item.Key == key);
                    if (at >= 0)
                        months[at] = months[at] with { Kind = "gap" };
                }
            }

            index++;
        }

        var overlaps = new List<string>();
        for (var left = 0; left < ranges.Length; left++)
        {
            for (var right = left + 1; right < ranges.Length; right++)
            {
                var from = ranges[left].Start > ranges[right].Start ? ranges[left].Start : ranges[right].Start;
                var to = ranges[left].End < ranges[right].End ? ranges[left].End : ranges[right].End;
                if (from <= to)
                    overlaps.Add(from == to ? "Overlap " + Label(from) : "Overlap " + Label(from) + " to " + Label(to));
            }
        }

        return new Coverage(start, end, months, gaps, overlaps.Distinct().OrderBy(item => item, StringComparer.Ordinal).ToArray());
    }

    public static SkilledWork SkilledYears(IReadOnlyList<Entry> entries, DateOnly asOf)
    {
        var gaps = new List<string>();
        var canadian = new Dictionary<DateOnly, double>();
        var foreign = new Dictionary<DateOnly, double>();
        foreach (var entry in entries.Where(item => item.Type == "work"))
        {
            var place = string.IsNullOrWhiteSpace(entry.City) ? "that work entry" : entry.City.Trim();
            if (RangeOf(entry, asOf) is not { } range)
            {
                gaps.Add("Work in " + place + " is missing dates, so skilled years are not counted.");
                continue;
            }

            if (string.IsNullOrWhiteSpace(entry.Country))
            {
                gaps.Add("Work in " + place + " is missing a country, so skilled years are not counted.");
                continue;
            }

            if (entry.Paid is not ("paid" or "unpaid"))
            {
                gaps.Add("Work in " + place + " does not say paid or unpaid, so skilled years are not counted.");
                continue;
            }

            if (entry.Paid == "unpaid")
                continue;
            if (entry.Teer is not ("0" or "1" or "2" or "3" or "4" or "5"))
            {
                gaps.Add("Work in " + place + " is missing a TEER, so skilled years are not counted.");
                continue;
            }

            if (entry.Teer is "4" or "5")
                continue;
            if (entry.HoursPerWeek is null or <= 0)
            {
                gaps.Add("Work in " + place + " is missing hours per week, so skilled years are not counted.");
                continue;
            }

            var credit = Math.Min(1d, entry.HoursPerWeek.Value / 30d);
            var bucket = IsCanada(entry.Country) ? canadian : foreign;
            for (var month = range.Start; month <= range.End; month = month.AddMonths(1))
            {
                bucket.TryGetValue(month, out var current);
                bucket[month] = Math.Max(current, credit);
            }
        }

        if (gaps.Count > 0)
            return new SkilledWork(null, null, gaps);
        return new SkilledWork(WholeYears(canadian.Values.Sum()), WholeYears(foreign.Values.Sum()), Array.Empty<string>());
    }

    public static string? Fact(IReadOnlyDictionary<string, string> answers, string key, DateOnly asOf)
    {
        answers.TryGetValue(Key, out var raw);
        var document = Read(raw);
        if (document.Entries.Count > 0)
        {
            if (key is "employment.canadian_years" or "employment.foreign_years")
            {
                var skilled = SkilledYears(document.Entries, asOf);
                if (skilled.Gaps.Count > 0)
                    return null;
                return key == "employment.canadian_years"
                    ? skilled.CanadianYears?.ToString(CultureInfo.InvariantCulture)
                    : skilled.ForeignYears?.ToString(CultureInfo.InvariantCulture);
            }

            if (key == "education.level")
            {
                var credential = HighestCredential(document.Entries);
                if (credential is not null)
                    return credential;
            }

            if (key == "employment.teer")
            {
                var teer = NewestFirst(document.Entries).FirstOrDefault(entry => entry.Type == "work" && entry.Teer is "0" or "1" or "2" or "3")?.Teer;
                if (teer is not null)
                    return teer;
            }
        }

        return answers.TryGetValue(key, out var value) ? value : null;
    }

    public static string? HighestCredential(IReadOnlyList<Entry> entries)
    {
        string? best = null;
        var rank = -1;
        foreach (var entry in entries)
        {
            if (entry.Type != "study" || string.IsNullOrWhiteSpace(entry.Credential))
                continue;
            var next = CredentialRank(entry.Credential);
            if (next > rank)
            {
                rank = next;
                best = entry.Credential;
            }
        }

        return best;
    }

    public static int CredentialRank(string level) => level switch
    {
        "less_than_secondary" => 0,
        "secondary" => 1,
        "one_year" => 2,
        "two_year" => 3,
        "bachelors" => 4,
        "two_or_more" => 5,
        "masters" => 6,
        "phd" => 7,
        _ => -1
    };

    public static string Plain(string? raw)
    {
        var document = Read(raw);
        if (document.Entries.Count == 0)
            return document.PreviousText ?? "";
        var lines = NewestFirst(document.Entries).Select(Line);
        var body = string.Join("\n", lines);
        if (!string.IsNullOrWhiteSpace(document.PreviousText))
            body += "\nPrevious answer. " + document.PreviousText.Trim();
        return body;
    }

    public static string TypeLabel(string type) => type switch
    {
        "work" => "Work",
        "study" => "Study",
        "unemployed" => "Unemployed",
        "homemaker" => "Homemaker/caregiving",
        "travel" => "Travel",
        "retired" => "Retired",
        "other" => "Other",
        _ => type
    };

    public static string When(Entry entry)
    {
        var from = TryMonth(entry.From, out var start) ? Label(start) : entry.From;
        var to = entry.To == "present" ? "Present" : TryMonth(entry.To, out var end) ? Label(end) : entry.To;
        return from + " to " + to;
    }

    private static string Line(Entry entry)
    {
        var where = string.Join(", ", new[] { entry.City, entry.Country }.Where(part => !string.IsNullOrWhiteSpace(part)));
        var detail = entry.Type switch
        {
            "work" => string.Join(", ", new[] { entry.Employer, entry.JobTitle, string.IsNullOrWhiteSpace(entry.Teer) ? null : "TEER " + entry.Teer, entry.HoursPerWeek is null ? null : entry.HoursPerWeek + " hours a week", entry.Paid }.Where(part => !string.IsNullOrWhiteSpace(part))),
            "study" => string.Join(", ", new[] { entry.Institution, entry.Program, entry.Credential, entry.StudyLoad == "full" ? "full time" : entry.StudyLoad == "part" ? "part time" : entry.StudyLoad }.Where(part => !string.IsNullOrWhiteSpace(part))),
            _ => entry.Note ?? ""
        };
        var tail = string.IsNullOrWhiteSpace(detail) ? "" : ". " + detail;
        return TypeLabel(entry.Type) + ", " + When(entry) + (string.IsNullOrWhiteSpace(where) ? "" : ", " + where) + tail;
    }

    public static bool CanStore(Entry entry) => IsValid(entry);

    private static bool IsValid(Entry entry)
    {
        if (!Types.Contains(entry.Type))
            return false;
        if (RangeOf(entry, DateOnly.FromDateTime(DateTime.UtcNow)) is null)
            return false;
        if (string.IsNullOrWhiteSpace(entry.City) || string.IsNullOrWhiteSpace(entry.Country))
            return false;
        return entry.Type switch
        {
            "work" => !string.IsNullOrWhiteSpace(entry.Employer)
                && !string.IsNullOrWhiteSpace(entry.JobTitle)
                && entry.HoursPerWeek is > 0
                && entry.Paid is "paid" or "unpaid",
            "study" => !string.IsNullOrWhiteSpace(entry.Institution)
                && !string.IsNullOrWhiteSpace(entry.Program)
                && Credentials.Contains(entry.Credential)
                && entry.StudyLoad is "full" or "part",
            "unemployed" or "other" => !string.IsNullOrWhiteSpace(entry.Note),
            _ => true
        };
    }

    private readonly record struct Range(DateOnly Start, DateOnly End);

    private static Range? RangeOf(Entry entry, DateOnly asOf)
    {
        if (!TryMonth(entry.From, out var start))
            return null;
        DateOnly end;
        if (entry.To == "present")
            end = new DateOnly(asOf.Year, asOf.Month, 1);
        else if (!TryMonth(entry.To, out end))
            return null;
        if (end < start)
            return null;
        return new Range(start, end);
    }

    private static bool TryMonth(string? text, out DateOnly month)
    {
        month = default;
        if (string.IsNullOrWhiteSpace(text))
            return false;
        var parts = text.Split('-');
        if (parts.Length != 2 || !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var year) || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var value))
            return false;
        if (value is < 1 or > 12)
            return false;
        month = new DateOnly(year, value, 1);
        return true;
    }

    private static int MonthKey(string? text) => TryMonth(text, out var month) ? month.Year * 12 + month.Month : 0;

    private static string Label(DateOnly month) => month.ToString("MMM yyyy", CultureInfo.InvariantCulture);

    private static bool IsCanada(string country)
    {
        var value = country.Trim();
        return value.Equals("Canada", StringComparison.OrdinalIgnoreCase) || value.Equals("CA", StringComparison.OrdinalIgnoreCase);
    }

    private static int WholeYears(double months) => (int)Math.Floor((months / 12d) + 1e-9);

    private static string? FirstText(string? left, string? right) =>
        !string.IsNullOrWhiteSpace(left) ? left : string.IsNullOrWhiteSpace(right) ? null : right;
}
