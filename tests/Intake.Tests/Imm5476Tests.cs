using System.Diagnostics;
using System.Text;
using Intake.Data;
using Intake.Rules;

namespace Intake.Tests;

public class Imm5476Tests
{
    [Fact]
    public void A_paid_consultant_appoints_Rita_and_dates_section_E()
    {
        var form = Imm5476.Build(Applicant(), Representative("paid", "CICC", "Mary Ann Chen"));
        Assert.Equal("ZEPHYR", Value(form, "SectionA[0].familyName[0]"));
        Assert.True(form.Text.Single(item => item.Path.EndsWith("SectionA[0].familyName[0]", StringComparison.Ordinal)).Rich);
        Assert.Equal("QUILL", Value(form, "SectionA[0].givenName[0]"));
        Assert.Equal("1991-07-22", Value(form, "SectionA[0].DOB[0]"));
        Assert.Equal("quill@example.test", Value(form, "SectionA[0].office[0]"));
        Assert.Equal("Mary Ann", Value(form, "SectionB[0].givenName[0]"));
        Assert.Equal("Chen", Value(form, "SectionB[0].familyName[0]"));
        Assert.Equal("ZX-8841", Value(form, "ICCRCMember[0]"));
        Assert.Equal("rita@northline.example", Value(form, "question7[0].email[0]"));
        Assert.Equal("+1 604 555 0148", Value(form, "phoneNumber[0]"));
        Assert.Equal("2026-10-10", Value(form, "sectionE[0].dateApplicantSigned[0]"));
        Assert.DoesNotContain(form.Text, item => item.Path.Contains("sectionD", StringComparison.Ordinal));
        Assert.Equal("0", State(form, "RadioButtonList[0]"));
        Assert.Equal("0", State(form, "compensated[0]"));
        Assert.DoesNotContain(form.Choice, item => item.Path.Contains("uncompensated", StringComparison.Ordinal));
        Assert.Equal("1", Data(form, "RadioButtonList", 0));
        Assert.Equal("1", Data(form, "compensated", 0));
        Assert.Equal("ZEPHYR", Data(form, "familyName", 0));
        Assert.Equal("Chen", Data(form, "familyName", 1));
        Assert.Equal("2026-10-10", Data(form, "dateApplicantSigned", 1));
        Assert.DoesNotContain(form.Datasets, item => item.Tag == "dateApplicantSigned" && item.Which == 0);
    }

    [Fact]
    public void Unpaid_bodies_pick_the_matching_circle_and_membership_box()
    {
        var cicc = Imm5476.Build(Empty(), Representative("unpaid", "CICC"));
        Assert.Equal("1", State(cicc, "uncompensated[0]"));
        Assert.Equal("2", Data(cicc, "uncompensated", 0));
        Assert.Equal("ZX-8841", Value(cicc, "questionI[0].membership[0]"));
        Assert.Equal("ZX-8841", Data(cicc, "membership", 0));

        var friend = Imm5476.Build(Empty(), Representative("unpaid", ""));
        Assert.Equal("0", State(friend, "uncompensated[0]"));
        Assert.Equal("1", Data(friend, "uncompensated", 0));
        Assert.DoesNotContain(friend.Text, item => item.Path.Contains("membership", StringComparison.Ordinal));

        var law = Imm5476.Build(Empty(), Representative("unpaid", "Law Society"));
        Assert.Equal("3", State(law, "uncompensated[0]"));
        Assert.Equal("ZX-8841", Value(law, "membership2[0]"));

        var quebec = Imm5476.Build(Empty(), Representative("unpaid", "Chambre des notaires du Québec"));
        Assert.Equal("4", State(quebec, "uncompensated[0]"));
        Assert.Equal("5", Data(quebec, "uncompensated", 0));
        Assert.Equal("ZX-8841", Value(quebec, "questionI[0].membership[1]"));

        var other = Imm5476.Build(Empty(), Representative("unpaid", "Neighbour"));
        Assert.Equal("2", State(other, "uncompensated[0]"));
        Assert.Equal("Neighbour", Value(other, "otherRep[0]"));
    }

    [Fact]
    public void Paid_law_and_quebec_use_the_compensated_boxes()
    {
        var law = Imm5476.Build(Empty(), Representative("paid", "a Canadian law society"));
        Assert.Equal("1", State(law, "compensated[0]"));
        Assert.Equal("2", Data(law, "compensated", 0));
        Assert.Equal("ZX-8841", Value(law, "questionII[0].membership[0]"));
        Assert.Equal("ZX-8841", Data(law, "membership", 2));

        var quebec = Imm5476.Build(Empty(), Representative("paid", "Chambre des notaires"));
        Assert.Equal("2", State(quebec, "compensated[0]"));
        Assert.Equal("3", Data(quebec, "compensated", 0));
        Assert.Equal("ZX-8841", Value(quebec, "quebecLaw[0]"));
    }

    [Fact]
    public void An_unknown_paid_body_does_not_guess_a_circle()
    {
        var form = Imm5476.Build(Applicant(), Representative("paid", "Guild"));
        Assert.DoesNotContain(form.Choice, item => item.Path.Contains("compensated", StringComparison.Ordinal) || item.Path.Contains("uncompensated", StringComparison.Ordinal));
        Assert.Equal("Chen", Value(form, "SectionB[0].familyName[0]"));
        Assert.Equal("0", State(form, "RadioButtonList[0]"));
    }

    [Fact]
    public void Missing_consent_and_a_bad_date_leave_those_fields_alone()
    {
        var answers = Applicant();
        answers["representation.consent"] = "no";
        answers["representation.signature_date"] = "10/10/2026";
        var form = Imm5476.Build(answers, Representative("paid", "CICC"));
        Assert.DoesNotContain(form.Choice, item => item.Path.Contains("RadioButtonList", StringComparison.Ordinal));
        Assert.DoesNotContain(form.Text, item => item.Path.Contains("dateApplicantSigned", StringComparison.Ordinal));
    }

    [Fact]
    public void A_single_name_is_the_family_name()
    {
        var form = Imm5476.Build(Empty(), Representative("paid", "CICC", "Cher"));
        Assert.Equal("Cher", Value(form, "SectionB[0].familyName[0]"));
        Assert.Null(Value(form, "SectionB[0].givenName[0]"));
    }

    [Fact]
    public void The_filler_writes_Zephyr_into_the_official_form()
    {
        var filled = OfficialPdf.FillImm5476(Imm5476.Build(Applicant(), Representative("paid", "CICC", "Ada Marlow")));
        Assert.Null(filled.Reason);
        Assert.NotNull(filled.Pdf);
        Assert.StartsWith("%PDF", Encoding.ASCII.GetString(filled.Pdf!, 0, 5));
        var path = Path.Combine(Path.GetTempPath(), "wicket-imm5476-" + Guid.NewGuid().ToString("N") + ".pdf");
        File.WriteAllBytes(path, filled.Pdf);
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
            start.ArgumentList.Add(Checker);
            start.ArgumentList.Add(path);
            using var process = Process.Start(start);
            Assert.NotNull(process);
            var output = process!.StandardOutput.ReadToEnd();
            var error = process.StandardError.ReadToEnd();
            process.WaitForExit(20_000);
            Assert.True(process.ExitCode == 0, error);
            Assert.Equal("OK", output.Trim());
        }
        finally
        {
            try { File.Delete(path); } catch (IOException) { }
        }
    }

    private static Dictionary<string, string> Applicant()
    {
        return new Dictionary<string, string>
        {
            ["person.family_name"] = "ZEPHYR",
            ["person.given_names"] = "QUILL",
            ["person.date_of_birth"] = "1991-07-22",
            ["person.email"] = "quill@example.test",
            ["representation.consent"] = "yes",
            ["representation.signature_date"] = "2026-10-10"
        };
    }

    private static Dictionary<string, string> Representative(string fee, string body, string name = "Rita Chen")
    {
        var map = new Dictionary<string, string>
        {
            ["representative.name"] = name,
            ["representative.membership_id"] = "ZX-8841",
            ["representative.email"] = "rita@northline.example",
            ["representative.phone"] = "+1 604 555 0148",
            ["representative.fee"] = fee
        };
        if (body.Length > 0)
            map["representative.body"] = body;
        return map;
    }

    private static Dictionary<string, string> Empty()
    {
        return new Dictionary<string, string>();
    }

    private static string? Value(Imm5476Instruction form, string pathEnding)
    {
        return form.Text.SingleOrDefault(item => item.Path.EndsWith(pathEnding, StringComparison.Ordinal))?.Value;
    }

    private static string State(Imm5476Instruction form, string pathEnding)
    {
        return form.Choice.Single(item => item.Path.EndsWith(pathEnding, StringComparison.Ordinal)).State;
    }

    private static string Data(Imm5476Instruction form, string tag, int which)
    {
        return form.Datasets.Single(item => item.Tag == tag && item.Which == which).Value;
    }

    private const string Checker = """
        import pikepdf, sys
        pdf = pikepdf.open(sys.argv[1], password="")
        def path(annot):
            chain = []
            node = annot
            seen = set()
            while node is not None and id(node) not in seen:
                seen.add(id(node))
                name = node.get("/T")
                if name is not None:
                    chain.append(str(name))
                node = node.get("/Parent")
            return ".".join(reversed(chain))
        found = {}
        for page in pdf.pages:
            for annot in page.get("/Annots", []):
                key = path(annot)
                found.setdefault(key, annot)
        def text(key):
            return str(found[key].get("/V", ""))
        misses = []
        expect = {
            "IMM_5476[0].Page1[0].SectionA[0].familyName[0]": "ZEPHYR",
            "IMM_5476[0].Page1[0].SectionA[0].givenName[0]": "QUILL",
            "IMM_5476[0].Page1[0].SectionA[0].DOB[0]": "1991-07-22",
            "IMM_5476[0].Page1[0].SectionA[0].office[0]": "quill@example.test",
            "IMM_5476[0].Page1[0].SectionB[0].familyName[0]": "Marlow",
            "IMM_5476[0].Page1[0].SectionB[0].givenName[0]": "Ada",
            "IMM_5476[0].Page1[0].SectionB[0].question6[0].questionII[0].ICCRCMember[0]": "ZX-8841",
            "IMM_5476[0].Page1[0].sectionE[0].dateApplicantSigned[0]": "2026-10-10",
        }
        for key, value in expect.items():
            if key not in found or text(key) != value or "/N" not in found[key].get("/AP", {}):
                misses.append(key)
        radio = found["IMM_5476[0].Page1[0].RadioButtonList[0]"]
        if str(radio.get("/Parent", {}).get("/V", "")) != "/0" or str(radio.get("/AS", "")) != "/0":
            misses.append("appoint")
        paid = found["IMM_5476[0].Page1[0].SectionB[0].question6[0].questionII[0].compensated[0]"]
        if str(paid.get("/Parent", {}).get("/V", "")) != "/0":
            misses.append("paid")
        if "/NeedAppearances" in pdf.Root.AcroForm:
            misses.append("NeedAppearances")
        xml = ""
        xfa = pdf.Root.AcroForm.XFA
        for index in range(0, len(xfa), 2):
            if str(xfa[index]) == "datasets":
                xml = xfa[index + 1].read_bytes().decode("utf-8")
        for needle in ("ZEPHYR", "QUILL", "<RadioButtonList>1</RadioButtonList>", "<compensated>1</compensated>", "<dateApplicantSigned>2026-10-10</dateApplicantSigned>"):
            if needle not in xml:
                misses.append("datasets")
        import re
        dates = re.findall(r"<dateApplicantSigned(?:\s[^>]*)?\s*/>|<dateApplicantSigned(?:\s[^>]*)?>.*?</dateApplicantSigned\s*>", xml, re.S)
        if len(dates) < 2 or "2026-10-10" in dates[0] or "2026-10-10" not in dates[1]:
            misses.append("sectionD")
        print("OK" if not misses else "MISS " + " ".join(misses))
        """;
}
