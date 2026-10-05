using System.IO.Compression;
using System.Text;
using System.Text.Json;

namespace Intake.Rules;

public sealed record FormGap(string Key, string Label);

public sealed record FormProgress(
    string Code,
    string Title,
    string Edition,
    string? PdfUrl,
    string PdfKind,
    int Filled,
    int Total,
    IReadOnlyList<FormGap> Missing);

public sealed record FieldStep(
    int Order,
    string Key,
    string Question,
    string LegalLabel,
    string? PdfField,
    string? Value,
    string Source);

public sealed record FieldPlan(
    string FormCode,
    string Title,
    string Edition,
    string? OfficialUrl,
    string PdfKind,
    string FillMode,
    string Instruction,
    IReadOnlyList<FieldStep> Steps);

public static class PdfKinds
{
    public static string Classify(ReadOnlySpan<byte> pdf)
    {
        if (Contains(pdf, "/XFA"u8))
            return "xfa";
        if (Contains(pdf, "/AcroForm"u8))
            return "acroform";
        return "other";
    }

    private static bool Contains(ReadOnlySpan<byte> haystack, ReadOnlySpan<byte> needle)
    {
        return haystack.IndexOf(needle) >= 0;
    }
}

public static class FormRules
{
    public const string AgentInstruction = "Type only these values. The professional reviews every field, validates the barcode in Acrobat, and signs. Do not submit the form.";

    public static IReadOnlyList<FormProgress> Progress(
        ReleaseBody release,
        string program,
        IReadOnlyDictionary<string, string> answers,
        IReadOnlyDictionary<string, string> representative,
        bool represented,
        DateOnly asOf,
        string? familyForm = null)
        => Progress(release, new[] { program }, answers, representative, represented, asOf, familyForm);

    public static IReadOnlyList<FormProgress> Progress(
        ReleaseBody release,
        IReadOnlyList<string> programs,
        IReadOnlyDictionary<string, string> answers,
        IReadOnlyDictionary<string, string> representative,
        bool represented,
        DateOnly asOf,
        string? familyForm = null)
    {
        var configured = FamilyForms.Apply(answers, familyForm);
        var defs = release.Questions.ToDictionary(q => q.Key, StringComparer.Ordinal);
        var rows = new List<FormProgress>();
        foreach (var form in CatalogueRules.FormsFor(release, programs, configured, asOf, represented, familyForm))
        {
            var gaps = new List<FormGap>();
            var filled = 0;
            var total = 0;
            foreach (var placement in Visible(form, configured, asOf))
            {
                if (!CatalogueRules.IsTrue(placement.RequiredWhen, configured, asOf))
                    continue;
                total++;
                if (Value(placement, configured, representative, asOf) is null)
                    gaps.Add(new FormGap(placement.Key, defs.TryGetValue(placement.Key, out var def) ? def.Prompt : placement.LegalLabel));
                else
                    filled++;
            }

            rows.Add(new FormProgress(form.Code, form.Title, form.Edition, form.PdfUrl, form.PdfKind, filled, total, gaps));
        }

        return rows;
    }

    public static FieldPlan? Plan(
        ReleaseBody release,
        string program,
        string code,
        IReadOnlyDictionary<string, string> answers,
        IReadOnlyDictionary<string, string> representative,
        bool represented,
        DateOnly asOf,
        string? familyForm = null)
        => Plan(release, new[] { program }, code, answers, representative, represented, asOf, familyForm);

    public static FieldPlan? Plan(
        ReleaseBody release,
        IReadOnlyList<string> programs,
        string code,
        IReadOnlyDictionary<string, string> answers,
        IReadOnlyDictionary<string, string> representative,
        bool represented,
        DateOnly asOf,
        string? familyForm = null)
    {
        var configured = FamilyForms.Apply(answers, familyForm);
        var form = CatalogueRules.FormsFor(release, programs, configured, asOf, represented, familyForm).FirstOrDefault(item => item.Code == code);
        if (form is null)
            return null;
        var defs = release.Questions.ToDictionary(q => q.Key, StringComparer.Ordinal);
        var steps = new List<FieldStep>();
        var order = 1;
        foreach (var placement in Visible(form, configured, asOf))
        {
            var question = defs.TryGetValue(placement.Key, out var def) ? def.Prompt : placement.LegalLabel;
            var stored = Value(placement, answers, representative, asOf);
            if (placement.Key == HistoryRules.Key && answers.TryGetValue(placement.Key, out var history) && !string.IsNullOrWhiteSpace(history))
                stored = HistoryRules.Plain(history);
            steps.Add(new FieldStep(order++, placement.Key, question, placement.LegalLabel, placement.PdfField, stored, placement.Source));
        }

        var mode = form.PdfKind == "acroform" ? "library" : "desktop-agent";
        return new FieldPlan(form.Code, form.Title, form.Edition, form.PdfUrl, form.PdfKind, mode, AgentInstruction, steps);
    }

    public static string PlanJson(FieldPlan plan)
    {
        return JsonSerializer.Serialize(plan, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = true });
    }

    private static IEnumerable<QuestionPlacement> Visible(FormDef form, IReadOnlyDictionary<string, string> answers, DateOnly asOf)
    {
        return form.Questions
            .Where(placement => placement.Key != FamilyForms.Key && CatalogueRules.IsTrue(placement.VisibleWhen, answers, asOf))
            .OrderBy(placement => placement.SectionOrder)
            .ThenBy(placement => placement.Order);
    }

    private static string? Value(QuestionPlacement placement, IReadOnlyDictionary<string, string> answers, IReadOnlyDictionary<string, string> representative, DateOnly asOf)
    {
        var bag = placement.Source == "representative" ? representative : answers;
        if (!bag.TryGetValue(placement.Key, out var value) || string.IsNullOrWhiteSpace(value))
            return null;
        if (placement.Key == HistoryRules.Key && !HistoryRules.IsComplete(value, placement.LookbackYears, asOf))
            return null;
        return value.Trim();
    }
}

public static class DataSheet
{
    public static byte[] Pdf(FieldPlan plan)
    {
        var lines = new List<string>
        {
            plan.FormCode + " " + plan.Title,
            "Edition " + (string.IsNullOrWhiteSpace(plan.Edition) ? "not recorded" : plan.Edition),
            "This is not the official IMM PDF. The official file is " + plan.PdfKind + ".",
            "Copy these values into Acrobat. Then review, validate, and sign.",
            "The software does not submit the form."
        };
        if (!string.IsNullOrWhiteSpace(plan.OfficialUrl))
            lines.Add("Official file: " + plan.OfficialUrl);
        lines.Add("");
        foreach (var step in plan.Steps)
        {
            lines.Add(step.Order + ". " + step.LegalLabel);
            lines.Add("   " + step.Question);
            lines.Add("   " + (step.PdfField ?? step.Key) + ": " + (step.Value ?? "Not answered"));
        }

        return Pages(lines);
    }

    public static byte[] Zip(IReadOnlyList<(string Name, byte[] Bytes)> files)
    {
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, true))
        {
            foreach (var file in files)
            {
                var entry = zip.CreateEntry(file.Name);
                using var writer = entry.Open();
                writer.Write(file.Bytes);
            }
        }

        return stream.ToArray();
    }

    private static byte[] Pages(IReadOnlyList<string> lines)
    {
        const int perPage = 42;
        var pageCount = Math.Max(1, (lines.Count + perPage - 1) / perPage);
        var objects = new List<string> { "", "" };
        var kids = new StringBuilder();
        var fontId = 3 + pageCount * 2;
        for (var page = 0; page < pageCount; page++)
        {
            var contentId = 4 + page * 2;
            var pageId = 3 + page * 2;
            var slice = lines.Skip(page * perPage).Take(perPage);
            var commands = new StringBuilder();
            commands.Append("BT /F1 10 Tf 48 760 Td 14 TL\n");
            foreach (var line in slice)
            {
                commands.Append('(');
                commands.Append(Escape(Ascii(line)));
                commands.Append(") '\n");
            }

            commands.Append("ET");
            var content = commands.ToString();
            objects.Add("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Contents " + contentId + " 0 R /Resources << /Font << /F1 " + fontId + " 0 R >> >> >>");
            objects.Add("<< /Length " + Encoding.ASCII.GetByteCount(content) + " >>\nstream\n" + content + "\nendstream");
            if (kids.Length > 0)
                kids.Append(' ');
            kids.Append(pageId);
            kids.Append(" 0 R");
        }

        objects.Add("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>");
        objects[0] = "<< /Type /Catalog /Pages 2 0 R >>";
        objects[1] = "<< /Type /Pages /Count " + pageCount + " /Kids [" + kids + "] >>";
        var builder = new StringBuilder();
        builder.Append("%PDF-1.4\n");
        var offsets = new List<int> { 0 };
        for (var i = 0; i < objects.Count; i++)
        {
            offsets.Add(Encoding.ASCII.GetByteCount(builder.ToString()));
            builder.Append(i + 1);
            builder.Append(" 0 obj\n");
            builder.Append(objects[i]);
            builder.Append("\nendobj\n");
        }

        var startxref = Encoding.ASCII.GetByteCount(builder.ToString());
        builder.Append("xref\n0 ");
        builder.Append(objects.Count + 1);
        builder.Append("\n0000000000 65535 f \n");
        foreach (var offset in offsets.Skip(1))
            builder.Append(offset.ToString("D10") + " 00000 n \n");
        builder.Append("trailer << /Size ");
        builder.Append(objects.Count + 1);
        builder.Append(" /Root 1 0 R >>\nstartxref\n");
        builder.Append(startxref);
        builder.Append("\n%%EOF");
        return Encoding.ASCII.GetBytes(builder.ToString());
    }

    private static string Ascii(string value)
    {
        var chars = value.Select(ch => ch <= 126 && ch >= 32 ? ch : '?').ToArray();
        return new string(chars);
    }

    private static string Escape(string value)
    {
        return value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("(", "\\(", StringComparison.Ordinal).Replace(")", "\\)", StringComparison.Ordinal);
    }
}
