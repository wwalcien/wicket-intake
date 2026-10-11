using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Intake.Rules;

public readonly record struct CanonicalKey(string Value)
{
    public static bool IsValid(string? value)
    {
        if (string.IsNullOrEmpty(value))
            return false;
        var parts = value.Split('.');
        if (parts.Length < 2)
            return false;
        foreach (var part in parts)
        {
            if (part.Length == 0 || part[0] is < 'a' or > 'z')
                return false;
            for (var i = 1; i < part.Length; i++)
            {
                var c = part[i];
                if (c is not (>= 'a' and <= 'z' or >= '0' and <= '9' or '_'))
                    return false;
            }
        }
        return true;
    }

    public static CanonicalKey Parse(string value)
    {
        if (!IsValid(value))
            throw new ArgumentException("A question key is lowercase segments separated by dots.", nameof(value));
        return new CanonicalKey(value);
    }

    public override string ToString() => Value;
}

public enum AnswerKind
{
    Text,
    LongText,
    Date,
    Choice,
    YesNo,
    Number,
    Email
}

public abstract record Expr
{
    private Expr() { }
    public sealed record Always : Expr;
    public sealed record Equal(string Key, string Expected) : Expr;
    public sealed record AnyOf(string Key, IReadOnlyList<string> Expected) : Expr;
    public sealed record All(IReadOnlyList<Expr> Rules) : Expr;
    public sealed record Any(IReadOnlyList<Expr> Rules) : Expr;
    public sealed record Not(Expr Rule) : Expr;
    public sealed record AgeAtLeast(string Key, int Years) : Expr;
}

public sealed record QuestionDef(string Key, AnswerKind Kind, string Prompt, IReadOnlyList<string> Options);

public sealed record QuestionPlacement(
    string Key,
    string Section,
    int SectionOrder,
    int Order,
    Expr VisibleWhen,
    Expr RequiredWhen,
    string LegalLabel,
    string CsvColumn,
    string? PdfField,
    string Source = "answer",
    int? LookbackYears = null,
    string DetailLevel = "summary");

public sealed record DocumentPlacement(
    string Key,
    string Section,
    int Order,
    Expr VisibleWhen,
    Expr RequiredWhen,
    string Prompt);

public sealed record FormDef(
    string Code,
    string Program,
    string Title,
    IReadOnlyList<QuestionPlacement> Questions,
    IReadOnlyList<DocumentPlacement> Documents,
    string Edition = "",
    string? PdfUrl = null,
    Expr? IncludeWhen = null,
    bool Representative = false,
    string PdfKind = "unknown");

public sealed record ReleaseBody(
    string Jurisdiction,
    string Label,
    bool Provisional,
    string Disclaimer,
    IReadOnlyList<QuestionDef> Questions,
    IReadOnlyList<FormDef> Forms);

public sealed record AskedQuestion(
    string Key,
    string Section,
    int SectionOrder,
    int Order,
    string Prompt,
    AnswerKind Kind,
    bool Required,
    string? Value,
    IReadOnlyList<string> Options,
    int? LookbackYears = null,
    string DetailLevel = "summary",
    IReadOnlyList<string>? Apps = null);

public sealed record AskedDocument(
    string Key,
    string Section,
    int Order,
    string Prompt,
    bool Required,
    bool Uploaded,
    IReadOnlyList<string>? Apps = null);

public sealed record Interview(
    string Program,
    bool Provisional,
    string Disclaimer,
    IReadOnlyList<AskedQuestion> Questions,
    IReadOnlyList<AskedDocument> Documents);

public sealed record ExportField(string Key, string LegalLabel, string CsvColumn, string? PdfField, string? Value);

public sealed record ExportDocument(string Key, string Prompt, bool Required, bool Uploaded);

public sealed record FormExport(
    string FormCode,
    string Program,
    string Title,
    bool Provisional,
    IReadOnlyList<ExportField> Fields,
    IReadOnlyList<ExportDocument> Documents);

public sealed class CatalogueException : Exception
{
    public CatalogueException(string message) : base(message) { }
}

public static class FamilyForms
{
    public const string Key = "family.package";
    public const string Standard = "5645";
    public const string Package = "5707";

    public static string? NormalizeOrNull(string? value)
    {
        var trimmed = value?.Trim();
        return trimmed is Standard or Package ? trimmed : null;
    }

    public static string Normalize(string? value) => NormalizeOrNull(value) ?? Standard;

    public static Dictionary<string, string> Apply(IReadOnlyDictionary<string, string> answers, string? familyForm)
    {
        var copy = new Dictionary<string, string>(answers, StringComparer.Ordinal);
        copy[Key] = Normalize(familyForm);
        return copy;
    }
}

public static class CatalogueRules
{
    public static bool IsTrue(Expr expr, IReadOnlyDictionary<string, string> answers, DateOnly? asOf = null)
    {
        var day = asOf ?? DateOnly.FromDateTime(DateTime.UtcNow);
        return expr switch
        {
            Expr.Always => true,
            Expr.Equal eq => answers.TryGetValue(eq.Key, out var value) && value == eq.Expected,
            Expr.AnyOf any => answers.TryGetValue(any.Key, out var value) && any.Expected.Contains(value),
            Expr.All all => all.Rules.All(rule => IsTrue(rule, answers, day)),
            Expr.Any any => any.Rules.Any(rule => IsTrue(rule, answers, day)),
            Expr.Not not => !IsTrue(not.Rule, answers, day),
            Expr.AgeAtLeast age => AgeIs(answers, age.Key, age.Years, day),
            _ => false
        };
    }

    public static bool AgeIs(IReadOnlyDictionary<string, string> answers, string key, int years, DateOnly day)
    {
        if (!answers.TryGetValue(key, out var raw) || !DateOnly.TryParse(raw, out var born))
            return true;
        var age = day.Year - born.Year;
        if (born > day.AddYears(-age))
            age--;
        return age >= years;
    }

    public static IEnumerable<FormDef> FormsFor(
        ReleaseBody release,
        string program,
        IReadOnlyDictionary<string, string> answers,
        DateOnly? asOf = null,
        bool represented = true,
        string? familyForm = null)
        => FormsFor(release, new[] { program }, answers, asOf, represented, familyForm);

    public static IEnumerable<FormDef> FormsFor(
        ReleaseBody release,
        IReadOnlyList<string> programs,
        IReadOnlyDictionary<string, string> answers,
        DateOnly? asOf = null,
        bool represented = true,
        string? familyForm = null)
    {
        var configured = FamilyForms.Apply(answers, familyForm);
        var selected = new HashSet<string>(programs, StringComparer.Ordinal);
        var matches = release.Forms.Where(form =>
            (selected.Contains(form.Program) || form.Program == "shared")
            && (!form.Representative || represented)
            && IsTrue(form.IncludeWhen ?? new Expr.Always(), configured, asOf)).ToList();
        // IDENTITY is the shared passport block. Visitor, study, and pathway already
        // place doc.passport, so those interviews keep their own card.
        if (matches.Any(form => form.Code != CarryRules.IdentityForm && form.Documents.Any(doc => doc.Key == CarryRules.PassportSlot)))
            matches.RemoveAll(form => form.Code == CarryRules.IdentityForm);
        return matches;
    }

    public static Interview Compose(
        ReleaseBody release,
        string program,
        IReadOnlyDictionary<string, string> answers,
        IReadOnlySet<string> uploadedDocuments,
        DateOnly? asOf = null,
        bool represented = true,
        string? familyForm = null)
        => Compose(release, new[] { new AppRef(program, program) }, answers, uploadedDocuments, asOf, represented, familyForm);

    public static Interview Compose(
        ReleaseBody release,
        IReadOnlyList<AppRef> apps,
        IReadOnlyDictionary<string, string> answers,
        IReadOnlySet<string> uploadedDocuments,
        DateOnly? asOf = null,
        bool represented = true,
        string? familyForm = null)
    {
        var configured = FamilyForms.Apply(answers, familyForm);
        var defs = IndexQuestions(release);
        var questions = new Dictionary<string, AskedQuestion>(StringComparer.Ordinal);
        var documents = new Dictionary<string, AskedDocument>(StringComparer.Ordinal);
        var programs = apps.Select(app => app.Program).Distinct(StringComparer.Ordinal).ToArray();
        var label = string.Join(",", programs);
        foreach (var form in FormsFor(release, programs, configured, asOf, represented, familyForm))
        {
            var contributors = (form.Program == "shared"
                ? apps.Select(app => app.Code)
                : apps.Where(app => app.Program == form.Program).Select(app => app.Code)).Distinct(StringComparer.Ordinal).ToArray();
            foreach (var placement in form.Questions)
            {
                if (placement.Source == "representative" || placement.Key == FamilyForms.Key)
                    continue;
                if (!IsTrue(placement.VisibleWhen, configured, asOf))
                    continue;
                var definition = defs[placement.Key];
                var required = IsTrue(placement.RequiredWhen, configured, asOf);
                answers.TryGetValue(placement.Key, out var value);
                if (questions.TryGetValue(placement.Key, out var existing))
                {
                    var years = MaxLookback(existing.LookbackYears, placement.LookbackYears);
                    var detail = Richer(existing.DetailLevel, placement.DetailLevel);
                    questions[placement.Key] = existing with
                    {
                        Required = existing.Required || required,
                        SectionOrder = Math.Min(existing.SectionOrder, placement.SectionOrder),
                        Order = Math.Min(existing.Order, placement.Order),
                        LookbackYears = years,
                        DetailLevel = detail,
                        Prompt = Window(definition.Prompt, years, detail),
                        Apps = MergeApps(existing.Apps, contributors)
                    };
                }
                else
                {
                    questions[placement.Key] = new AskedQuestion(
                        placement.Key,
                        placement.Section,
                        placement.SectionOrder,
                        placement.Order,
                        Window(definition.Prompt, placement.LookbackYears, placement.DetailLevel),
                        definition.Kind,
                        required,
                        string.IsNullOrEmpty(value) ? null : value,
                        definition.Options,
                        placement.LookbackYears,
                        placement.DetailLevel,
                        contributors);
                }
            }

            foreach (var placement in form.Documents)
            {
                if (!IsTrue(placement.VisibleWhen, configured, asOf))
                    continue;
                var required = IsTrue(placement.RequiredWhen, configured, asOf);
                var uploaded = uploadedDocuments.Contains(placement.Key);
                if (documents.TryGetValue(placement.Key, out var existing))
                {
                    documents[placement.Key] = existing with
                    {
                        Required = existing.Required || required,
                        Uploaded = existing.Uploaded || uploaded,
                        Apps = MergeApps(existing.Apps, contributors)
                    };
                }
                else
                {
                    documents[placement.Key] = new AskedDocument(
                        placement.Key, placement.Section, placement.Order, placement.Prompt, required, uploaded, contributors);
                }
            }
        }

        return new Interview(
            label,
            release.Provisional,
            release.Disclaimer,
            questions.Values.OrderBy(q => q.SectionOrder).ThenBy(q => q.Order).ThenBy(q => q.Key, StringComparer.Ordinal).ToArray(),
            documents.Values.OrderBy(d => d.Order).ThenBy(d => d.Key, StringComparer.Ordinal).ToArray());
    }

    private static int? MaxLookback(int? left, int? right)
    {
        if (left is null) return right;
        if (right is null) return left;
        return Math.Max(left.Value, right.Value);
    }

    private static string Richer(string left, string right) =>
        left == "full" || right == "full" ? "full" : "summary";

    private static string Window(string prompt, int? years, string detail)
    {
        if (years is null or 0)
            return prompt;
        var window = detail == "full"
            ? "Cover the last " + years + " years, with no gaps."
            : "Cover the last " + years + " years.";
        return prompt.TrimEnd().TrimEnd('.') + ". " + window;
    }

    private static IReadOnlyList<string> MergeApps(IReadOnlyList<string>? left, IReadOnlyList<string> right)
    {
        var set = new List<string>();
        foreach (var code in left ?? Array.Empty<string>())
        {
            if (!set.Contains(code, StringComparer.Ordinal))
                set.Add(code);
        }

        foreach (var code in right)
        {
            if (!set.Contains(code, StringComparer.Ordinal))
                set.Add(code);
        }

        return set;
    }

    public static IReadOnlyList<FormExport> Project(
        ReleaseBody release,
        string program,
        IReadOnlyDictionary<string, string> answers,
        IReadOnlySet<string> uploadedDocuments,
        DateOnly? asOf = null,
        bool represented = true,
        IReadOnlyDictionary<string, string>? representative = null,
        string? familyForm = null)
        => Project(release, new[] { program }, answers, uploadedDocuments, asOf, represented, representative, familyForm);

    public static IReadOnlyList<FormExport> Project(
        ReleaseBody release,
        IReadOnlyList<string> programs,
        IReadOnlyDictionary<string, string> answers,
        IReadOnlySet<string> uploadedDocuments,
        DateOnly? asOf = null,
        bool represented = true,
        IReadOnlyDictionary<string, string>? representative = null,
        string? familyForm = null)
    {
        var configured = FamilyForms.Apply(answers, familyForm);
        var exports = new List<FormExport>();
        foreach (var form in FormsFor(release, programs, configured, asOf, represented, familyForm))
        {
            var fields = new List<ExportField>();
            foreach (var placement in form.Questions.OrderBy(q => q.SectionOrder).ThenBy(q => q.Order))
            {
                if (placement.Key == FamilyForms.Key || !IsTrue(placement.VisibleWhen, configured, asOf))
                    continue;
                var bag = placement.Source == "representative" ? representative : answers;
                string? value = null;
                if (bag is not null && bag.TryGetValue(placement.Key, out var stored) && stored.Length > 0)
                    value = placement.Key == HistoryRules.Key ? HistoryRules.Plain(stored) : stored;
                fields.Add(new ExportField(
                    placement.Key,
                    placement.LegalLabel,
                    placement.CsvColumn,
                    placement.PdfField,
                    value));
            }

            var docs = new List<ExportDocument>();
            foreach (var placement in form.Documents.OrderBy(d => d.Order))
            {
                if (!IsTrue(placement.VisibleWhen, configured, asOf))
                    continue;
                docs.Add(new ExportDocument(
                    placement.Key,
                    placement.Prompt,
                    IsTrue(placement.RequiredWhen, configured, asOf),
                    uploadedDocuments.Contains(placement.Key)));
            }

            exports.Add(new FormExport(form.Code, form.Program, form.Title, release.Provisional, fields, docs));
        }

        return exports;
    }

    public static IReadOnlyList<string> Missing(Interview interview)
    {
        var missing = new List<string>();
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        foreach (var question in interview.Questions.Where(q => q.Required))
        {
            var open = question.Key == HistoryRules.Key
                ? !HistoryRules.IsComplete(question.Value, question.LookbackYears, today)
                : string.IsNullOrWhiteSpace(question.Value);
            if (open)
                missing.Add(question.Key);
        }
        foreach (var document in interview.Documents.Where(d => d.Required && !d.Uploaded))
            missing.Add(document.Key);
        return missing;
    }

    public static string Csv(FormExport form)
    {
        var builder = new StringBuilder();
        builder.AppendLine(string.Join(",", form.Fields.Select(field => Escape(field.CsvColumn))));
        builder.AppendLine(string.Join(",", form.Fields.Select(field => Escape(field.Value ?? ""))));
        return builder.ToString();
    }

    public static string Json(FormExport form)
    {
        var payload = new
        {
            form = form.FormCode,
            program = form.Program,
            title = form.Title,
            provisional = form.Provisional,
            fields = form.Fields.Select(field => new
            {
                key = field.Key,
                legalLabel = field.LegalLabel,
                csvColumn = field.CsvColumn,
                pdfField = field.PdfField,
                value = field.Value
            }),
            documents = form.Documents.Select(doc => new
            {
                key = doc.Key,
                prompt = doc.Prompt,
                required = doc.Required,
                uploaded = doc.Uploaded
            })
        };
        return System.Text.Json.JsonSerializer.Serialize(payload, JsonOptions);
    }

    private static string Escape(string value)
    {
        if (value.Contains('"') || value.Contains(',') || value.Contains('\n'))
            return "\"" + value.Replace("\"", "\"\"") + "\"";
        return value;
    }

    private static Dictionary<string, QuestionDef> IndexQuestions(ReleaseBody release)
    {
        var defs = new Dictionary<string, QuestionDef>(StringComparer.Ordinal);
        foreach (var question in release.Questions)
            defs[question.Key] = question;
        return defs;
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };
}

public static class ReleaseCodec
{
    public static string Hash(string json)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(json));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }

    public static ReleaseBody Parse(string json)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json);
        }
        catch (JsonException ex)
        {
            throw new CatalogueException("The catalogue JSON could not be read. " + ex.Message);
        }

        using (document)
        {
            var root = document.RootElement;
            var jurisdiction = RequiredString(root, "jurisdiction");
            var label = RequiredString(root, "label");
            var disclaimer = RequiredString(root, "disclaimer");
            if (!root.TryGetProperty("provisional", out var provisionalNode) || provisionalNode.ValueKind != JsonValueKind.True && provisionalNode.ValueKind != JsonValueKind.False)
                throw new CatalogueException("The catalogue needs a provisional true or false flag.");
            var questions = new List<QuestionDef>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var node in Array(root, "questions"))
            {
                var key = RequiredString(node, "key");
                if (!CanonicalKey.IsValid(key))
                    throw new CatalogueException("Question key is not dotted lowercase. " + key);
                if (!seen.Add(key))
                    throw new CatalogueException("Question key is repeated. " + key);
                var kind = Enum.Parse<AnswerKind>(RequiredString(node, "kind"), ignoreCase: true);
                var prompt = RequiredString(node, "prompt");
                var options = node.TryGetProperty("options", out var optionNode)
                    ? optionNode.EnumerateArray().Select(item => item.GetString() ?? "").ToArray()
                    : System.Array.Empty<string>();
                if (kind == AnswerKind.Choice && options.Length == 0)
                    throw new CatalogueException("A choice question needs options. " + key);
                questions.Add(new QuestionDef(key, kind, prompt, options));
            }

            var forms = new List<FormDef>();
            foreach (var node in Array(root, "forms"))
            {
                var code = RequiredString(node, "code");
                var program = RequiredString(node, "program");
                var title = RequiredString(node, "title");
                var edition = OptionalString(node, "edition");
                var pdfUrl = OptionalString(node, "pdfUrl");
                var pdfKind = OptionalString(node, "pdfKind");
                if (pdfKind.Length == 0)
                    pdfKind = "unknown";
                var representative = node.TryGetProperty("representative", out var representativeNode) && representativeNode.ValueKind == JsonValueKind.True;
                Expr? includeWhen = node.TryGetProperty("includeWhen", out var includeNode) ? ReadExpr(includeNode) : null;
                var placements = new List<QuestionPlacement>();
                foreach (var placement in Array(node, "questions"))
                {
                    var key = RequiredString(placement, "key");
                    if (!seen.Contains(key))
                        throw new CatalogueException("A form names a question that is not in the catalogue. " + key);
                    placements.Add(new QuestionPlacement(
                        key,
                        RequiredString(placement, "section"),
                        RequiredInt(placement, "sectionOrder"),
                        RequiredInt(placement, "order"),
                        ReadExpr(placement.GetProperty("visibleWhen")),
                        ReadExpr(placement.GetProperty("requiredWhen")),
                        RequiredString(placement, "legalLabel"),
                        RequiredString(placement, "csvColumn"),
                        placement.TryGetProperty("pdfField", out var pdf) && pdf.ValueKind == JsonValueKind.String ? pdf.GetString() : null,
                        OptionalString(placement, "source") == "representative" ? "representative" : "answer",
                        placement.TryGetProperty("lookbackYears", out var years) && years.ValueKind == JsonValueKind.Number ? years.GetInt32() : null,
                        OptionalString(placement, "detailLevel") == "full" ? "full" : "summary"));
                }

                var documents = new List<DocumentPlacement>();
                foreach (var placement in Array(node, "documents"))
                {
                    var key = RequiredString(placement, "key");
                    if (!CanonicalKey.IsValid(key))
                        throw new CatalogueException("Document key is not dotted lowercase. " + key);
                    documents.Add(new DocumentPlacement(
                        key,
                        RequiredString(placement, "section"),
                        RequiredInt(placement, "order"),
                        ReadExpr(placement.GetProperty("visibleWhen")),
                        ReadExpr(placement.GetProperty("requiredWhen")),
                        RequiredString(placement, "prompt")));
                }

                forms.Add(new FormDef(code, program, title, placements, documents, edition, pdfUrl.Length == 0 ? null : pdfUrl, includeWhen, representative, pdfKind));
            }

            if (forms.Count == 0)
                throw new CatalogueException("A catalogue needs at least one form.");
            return new ReleaseBody(jurisdiction, label, provisionalNode.GetBoolean(), disclaimer, questions, forms);
        }
    }

    private static Expr ReadExpr(JsonElement node)
    {
        var op = RequiredString(node, "op");
        return op switch
        {
            "always" => new Expr.Always(),
            "eq" => new Expr.Equal(RequiredString(node, "key"), RequiredString(node, "value")),
            "anyOf" => new Expr.AnyOf(RequiredString(node, "key"), node.GetProperty("values").EnumerateArray().Select(item => item.GetString() ?? "").ToArray()),
            "all" => new Expr.All(node.GetProperty("rules").EnumerateArray().Select(ReadExpr).ToArray()),
            "any" => new Expr.Any(node.GetProperty("rules").EnumerateArray().Select(ReadExpr).ToArray()),
            "not" => new Expr.Not(ReadExpr(node.GetProperty("rule"))),
            "ageAtLeast" => new Expr.AgeAtLeast(RequiredString(node, "key"), RequiredInt(node, "years")),
            _ => throw new CatalogueException("Unknown rule op. " + op)
        };
    }

    private static IEnumerable<JsonElement> Array(JsonElement node, string name)
    {
        if (!node.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.Array)
            throw new CatalogueException("The catalogue needs an array named " + name + ".");
        return value.EnumerateArray().ToArray();
    }

    private static string OptionalString(JsonElement node, string name)
    {
        if (!node.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.String)
            return "";
        return value.GetString() ?? "";
    }

    private static string RequiredString(JsonElement node, string name)
    {
        if (!node.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(value.GetString()))
            throw new CatalogueException("The catalogue needs a string named " + name + ".");
        return value.GetString()!;
    }

    private static int RequiredInt(JsonElement node, string name)
    {
        if (!node.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out var number))
            throw new CatalogueException("The catalogue needs a number named " + name + ".");
        return number;
    }
}

public static class UploadRules
{
    public const int MaxBytes = 10 * 1024 * 1024;

    public abstract record Decision
    {
        private Decision() { }
        public sealed record Accept(string ContentType, string DisplayName) : Decision;
        public sealed record Reject(string Reason) : Decision;
    }

    public static Decision Check(string originalName, ReadOnlySpan<byte> content)
    {
        if (content.Length == 0)
            return new Decision.Reject("The file is empty.");
        if (content.Length > MaxBytes)
            return new Decision.Reject("The file is larger than 10 MB.");
        var type = Sniff(content);
        if (type is null)
            return new Decision.Reject("Upload a PDF, JPEG, or PNG.");
        return new Decision.Accept(type, DisplayName(originalName));
    }

    public static string? Sniff(ReadOnlySpan<byte> content)
    {
        if (content.Length >= 4 && content[0] == 0x25 && content[1] == 0x50 && content[2] == 0x44 && content[3] == 0x46)
            return "application/pdf";
        if (content.Length >= 3 && content[0] == 0xFF && content[1] == 0xD8 && content[2] == 0xFF)
            return "image/jpeg";
        if (content.Length >= 8 && content[0] == 0x89 && content[1] == 0x50 && content[2] == 0x4E && content[3] == 0x47)
            return "image/png";
        return null;
    }

    public static string DisplayName(string originalName)
    {
        var name = originalName.Replace('\\', '/');
        var slash = name.LastIndexOf('/');
        if (slash >= 0)
            name = name[(slash + 1)..];
        var cleaned = new string(name.Where(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_').ToArray());
        if (string.IsNullOrWhiteSpace(cleaned))
            cleaned = "upload";
        return cleaned.Length <= 80 ? cleaned : cleaned[..80];
    }
}

public static class Clock
{
    public static string Format(DateOnly value) => value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
