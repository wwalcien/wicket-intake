using System.Diagnostics;
using Intake.Data;
using Intake.Rules;

namespace Intake.Tests;

public class ImmFamilyTests
{
    [Fact]
    public void Imm5645_writes_the_family_and_leaves_married_unpicked()
    {
        var form = Imm5645.Build(Sample(), new[] { "visitor" });
        Assert.Equal("ZEPHYR, QUILL", Value(form, "AppName[0]"));
        Assert.Equal("1991-07-22", Value(form, "AppDOB[0]"));
        Assert.Equal("Manila", Value(form, "AppCOB[0]"));
        Assert.Equal("Vancouver, Canada", Value(form, "AppAddress[0]"));
        Assert.Equal("7", Value(form, "ChildMStatus[0]"));
        Assert.Equal("Single", form.Text.Single(item => item.Path.EndsWith("ChildMStatus[0]", StringComparison.Ordinal)).Label);
        Assert.Equal("Lien", Value(form, "MotherName[0]"));
        Assert.Equal("Mateo", Value(form, "FatherName[0]"));
        Assert.Equal("MARLOW, Ada", Value(form, "SpouseName[0]"));
        Assert.Equal("1", form.Check!.Single(item => item.Path.EndsWith("Visitor[0]", StringComparison.Ordinal)).State);
        Assert.DoesNotContain(form.Check!, item => item.Path.Contains("Student", StringComparison.Ordinal));
        Assert.Equal("1", form.Datasets.Single(item => item.Tag == "Visitor").Value);
        Assert.True(form.Datasets.Single(item => item.Tag == "Visitor").Replace);

        var married = new Dictionary<string, string>(Sample()) { ["person.marital_status"] = "married" };
        var open = Imm5645.Build(married, new[] { "study" });
        Assert.DoesNotContain(open.Text, item => item.Path.Contains("ChildMStatus", StringComparison.Ordinal));
        Assert.Equal("1", open.Check!.Single().State);
        Assert.Contains("Student", open.Check!.Single().Path, StringComparison.Ordinal);
    }

    [Fact]
    public void Imm5707_puts_mother_on_parent_1_and_father_on_parent_2()
    {
        var form = Imm5707.Build(Sample());
        Assert.Equal("ZEPHYR", Data(form, "FamilyName", 0));
        Assert.Equal("QUILL", Data(form, "GivenNames", 0));
        Assert.Equal("1991-07-22", Data(form, "DOB", 0));
        Assert.Equal("Single", Data(form, "MaritalStatus", 0));
        Assert.Equal("MARLOW", Data(form, "FamilyName", 1));
        Assert.Equal("Lien", Data(form, "FamilyName", 2));
        Assert.Equal("Mateo", Data(form, "FamilyName", 3));
        Assert.Empty(form.Text);
    }

    [Fact]
    public void The_family_forms_are_written_into_the_official_pdfs()
    {
        var family = OfficialPdf.Fill("IMM 5645", "imm5645e.pdf", Imm5645.Build(Sample(), new[] { "visitor" }));
        Assert.Null(family.Reason);
        Assert.NotNull(family.Pdf);
        AssertPdf(family.Pdf!, "AppName[0]", "ZEPHYR, QUILL");
        AssertPdf(family.Pdf!, "Visitor[0]", "/1");

        var newer = OfficialPdf.Fill("IMM 5707", "imm5707e.pdf", Imm5707.Build(Sample()));
        Assert.Null(newer.Reason);
        Assert.NotNull(newer.Pdf);
        var xml = Datasets(newer.Pdf!);
        Assert.Contains("<FamilyName>ZEPHYR</FamilyName>", xml);
        Assert.Contains("<FamilyName>Lien</FamilyName>", xml);
        Assert.Contains("<FamilyName>Mateo</FamilyName>", xml);
        var names = System.Text.RegularExpressions.Regex.Matches(xml, "<FamilyName>([^<]*)</FamilyName>");
        Assert.Equal("ZEPHYR", names[0].Groups[1].Value);
        Assert.Equal("MARLOW", names[1].Groups[1].Value);
        Assert.Equal("Lien", names[2].Groups[1].Value);
        Assert.Equal("Mateo", names[3].Groups[1].Value);
    }

    private static Dictionary<string, string> Sample() => new()
    {
        ["person.family_name"] = "ZEPHYR",
        ["person.given_names"] = "QUILL",
        ["person.date_of_birth"] = "1991-07-22",
        ["person.country_of_birth"] = "Manila",
        ["person.marital_status"] = "single",
        ["person.email"] = "quill@example.test",
        ["address.city"] = "Vancouver",
        ["address.country"] = "Canada",
        ["spouse.family_name"] = "MARLOW",
        ["spouse.given_names"] = "Ada",
        ["family.mother_name"] = "Lien",
        ["family.father_name"] = "Mateo"
    };

    private static string? Value(Imm5476Instruction form, string pathEnding) =>
        form.Text.SingleOrDefault(item => item.Path.EndsWith(pathEnding, StringComparison.Ordinal))?.Value;

    private static string Data(Imm5476Instruction form, string tag, int which) =>
        form.Datasets.Single(item => item.Tag == tag && item.Which == which).Value;

    private static void AssertPdf(byte[] pdf, string fieldEnding, string expected)
    {
        var path = Path.Combine(Path.GetTempPath(), "wicket-family-" + Guid.NewGuid().ToString("N") + ".pdf");
        File.WriteAllBytes(path, pdf);
        try
        {
            var start = new ProcessStartInfo("python")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            start.ArgumentList.Add("-c");
            start.ArgumentList.Add("""
                import pikepdf, sys
                pdf = pikepdf.open(sys.argv[1], password="")
                needle, expected = sys.argv[2], sys.argv[3]
                def path(node):
                    chain = []
                    seen = set()
                    while node is not None and id(node) not in seen:
                        seen.add(id(node))
                        name = node.get("/T")
                        if name is not None:
                            chain.append(str(name))
                        node = node.get("/Parent")
                    return ".".join(reversed(chain))
                found = ""
                for page in pdf.pages:
                    for annot in page.get("/Annots", []):
                        key = path(annot)
                        if key.endswith(needle):
                            found = str(annot.get("/V", ""))
                            break
                print("OK" if found == expected else "MISS")
                """);
            start.ArgumentList.Add(path);
            start.ArgumentList.Add(fieldEnding);
            start.ArgumentList.Add(expected);
            using var process = Process.Start(start);
            Assert.NotNull(process);
            var output = process!.StandardOutput.ReadToEnd();
            process.WaitForExit(20_000);
            Assert.Equal("OK", output.Trim());
        }
        finally
        {
            try { File.Delete(path); } catch (IOException) { }
        }
    }

    private static string Datasets(byte[] pdf)
    {
        var path = Path.Combine(Path.GetTempPath(), "wicket-family-" + Guid.NewGuid().ToString("N") + ".pdf");
        File.WriteAllBytes(path, pdf);
        try
        {
            var start = new ProcessStartInfo("python")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            start.ArgumentList.Add("-c");
            start.ArgumentList.Add("""
                import pikepdf, sys
                pdf = pikepdf.open(sys.argv[1], password="")
                xfa = pdf.Root.AcroForm.XFA
                for index in range(0, len(xfa), 2):
                    if str(xfa[index]) == "datasets":
                        sys.stdout.buffer.write(xfa[index + 1].read_bytes())
                        break
                """);
            start.ArgumentList.Add(path);
            using var process = Process.Start(start);
            Assert.NotNull(process);
            var output = process!.StandardOutput.ReadToEnd();
            process.WaitForExit(20_000);
            return output;
        }
        finally
        {
            try { File.Delete(path); } catch (IOException) { }
        }
    }
}
