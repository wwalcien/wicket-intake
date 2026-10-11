using System.Diagnostics;
using Intake.Data;
using Intake.Rules;

namespace Intake.Tests;

public class ImmTrvTests
{
    private static readonly DateOnly Day = new(2026, 10, 11);

    [Fact]
    public void The_interview_asks_for_the_fields_on_each_official_form()
    {
        var release = ReleaseCodec.Parse(File.ReadAllText(SeedPath()));
        var empty = new Dictionary<string, string>();
        var none = new HashSet<string>();
        var visitor = CatalogueRules.Compose(release, "visitor", empty, none, Day, true, "5645");
        Assert.Contains(visitor.Questions, question => question.Key == "person.city_of_birth" && question.Required);
        Assert.Contains(visitor.Questions, question => question.Key == "background.tuberculosis" && question.Required);
        Assert.Contains(visitor.Questions, question => question.Key == "address.street_name" && question.Required);
        Assert.DoesNotContain(visitor.Questions, question => question.Key == "background.health_details");
        Assert.DoesNotContain(visitor.Questions, question => question.Key == "employment.job");
        Assert.DoesNotContain(visitor.Questions, question => question.Key == "study.tuition");
        Assert.DoesNotContain(visitor.Questions, question => question.Key == "declaration.convicted");
        Assert.DoesNotContain(visitor.Questions, question => question.Prompt.Contains("IMM", StringComparison.Ordinal));
        Assert.DoesNotContain(visitor.Questions, question => question.Prompt.Contains("Guide", StringComparison.Ordinal));
        Assert.DoesNotContain(visitor.Questions, question => question.Prompt.Contains("the applicant", StringComparison.OrdinalIgnoreCase));

        var study = CatalogueRules.Compose(release, "study", empty, none, Day, true, "5645");
        Assert.Contains(study.Questions, question => question.Key == "study.tuition" && question.Required);
        Assert.Contains(study.Questions, question => question.Key == "employment.job" && question.Required);
        Assert.Contains(study.Questions.Single(question => question.Key == "study.field").Options, option => option == "Computing/IT");
        Assert.DoesNotContain(study.Questions, question => question.Key == "visit.host_address");

        var express = CatalogueRules.Compose(release, "ee", empty, none, Day, true, "5645");
        Assert.Contains(express.Questions, question => question.Key == "declaration.convicted" && question.Required);
        Assert.Contains(express.Questions, question => question.Key == "declaration.organizations" && question.Required);
        Assert.DoesNotContain(express.Questions, question => question.Key == "person.uci");
        Assert.DoesNotContain(express.Questions, question => question.Key == "study.tuition");

        var family = CatalogueRules.Compose(release, "family", empty, none, Day);
        Assert.DoesNotContain(family.Questions, question => question.Key == "person.city_of_birth");
        Assert.DoesNotContain(family.Questions, question => question.Key == "declaration.convicted");

        var education = new AskedQuestion("education.school", "Education", 7, 2, "Name of the school.", AnswerKind.Text, true, null, Array.Empty<string>());
        var board = BoardRules.Build(
            new[] { education },
            Array.Empty<AskedDocument>(),
            Array.Empty<StoredName>(),
            Array.Empty<FormProgress>(),
            Array.Empty<Suggestion>(),
            new Dictionary<string, string>(),
            false,
            "Draft",
            0,
            1);
        Assert.Contains(board.Cards.Single(card => card.Id == "education").Fields, field => field.Key == "education.school");
        Assert.DoesNotContain(board.Cards.Single(card => card.Id == "applicant").Fields, field => field.Key == "education.school");
    }

    [Fact]
    public void Imm5257_maps_the_visitor_and_leaves_spouse_and_consent_blank()
    {
        var form = Imm5257.Build(Visitor());
        Assert.Equal("ZEPHYR", Node(form, "PersonalDetails/Name/FamilyName"));
        Assert.Equal("QUILL", Node(form, "PersonalDetails/Name/GivenName"));
        Assert.Equal("1991", Node(form, "PersonalDetails/DOBYear"));
        Assert.Equal("Female", Node(form, "Sex/Sex"));
        Assert.Equal("Canada", Node(form, "Citizenship/Citizenship"));
        Assert.Equal("VisitorVisa", Node(form, "VisaType/VisaType"));
        Assert.Equal("02", Node(form, "SectionA/MaritalStatus"));
        Assert.Equal("1", Node(form, "Phone/Other"));
        Assert.True(form.Nodes!.Single(item => item.Path.EndsWith("Phone/Other", StringComparison.Ordinal)).Replace);
        Assert.Equal("ON", Node(form, "AddressRow2/ProvinceState/ProvinceState"));
        Assert.Equal("ProvinceAbbrevList", form.Nodes!.Single(item => item.Path.EndsWith("AddressRow2/ProvinceState/ProvinceState", StringComparison.Ordinal)).Lov);
        Assert.Null(Node(form, "SectionA/FamilyName"));
        Assert.DoesNotContain(form.Nodes!, item => item.Path.Contains("Consent", StringComparison.Ordinal));
        Assert.DoesNotContain(form.Nodes!, item => item.Path.Contains("Signature", StringComparison.Ordinal));
        Assert.Empty(form.Text);

        var married = new Dictionary<string, string>(Visitor())
        {
            ["person.marital_status"] = "married",
            ["person.marital_date"] = "2018-06-01",
            ["spouse.family_name"] = "MARLOW",
            ["spouse.given_names"] = "Ada"
        };
        var withSpouse = Imm5257.Build(married);
        Assert.Equal("01", Node(withSpouse, "SectionA/MaritalStatus"));
        Assert.Equal("MARLOW", Node(withSpouse, "SectionA/FamilyName"));
        Assert.Equal("2018", Node(withSpouse, "MarriageDate/FromYr"));
    }

    [Fact]
    public void Imm1294_maps_the_study_permit_and_does_not_set_a_visitor_visa()
    {
        var form = Imm1294.Build(Study());
        Assert.Null(Node(form, "VisaType/VisaType"));
        Assert.Equal("North College", Node(form, "schoolName/SchoolName"));
        Assert.Equal("14", Node(form, "schoolName/Level"));
        var program = form.Nodes!.Single(item => item.Path.EndsWith("schoolName/Program", StringComparison.Ordinal));
        Assert.Equal("Computing/IT", program.Value);
        Assert.Equal("FieldOfStudyList", program.Lov);
        Assert.Equal("15000", Node(form, "tuition/amount"));
        Assert.Equal("Myself", Node(form, "expensesPaidBy"));
        Assert.Equal("Writer", Node(form, "Occupation/Occupation"));
    }

    [Fact]
    public void Imm5669_maps_schedule_a_and_leaves_the_signature_blank()
    {
        var form = Imm5669.Build(Schedule());
        Assert.Equal("1", Field(form, "applicantChoice"));
        Assert.Equal("integer", form.Fields!.Single(item => item.Path.EndsWith("applicantChoice", StringComparison.Ordinal)).Kind);
        Assert.Equal("ZEPHYR", Field(form, "page1/familyName"));
        Assert.Equal("1991-07-22", Field(form, "birthDate3"));
        Assert.Equal("date", form.Fields!.Single(item => item.Path.EndsWith("birthDate3", StringComparison.Ordinal)).Kind);
        Assert.Equal("2", Field(form, "aYesNo"));
        Assert.Equal("Mateo", Field(form, "fathersFamilyName"));
        Assert.Equal("Lien", Field(form, "mothersBirthFamilyName"));
        Assert.Equal("NONE", Field(form, "membershipTable/Row1/Cell3"));
        Assert.Equal("6", Field(form, "page2/elementary"));
        Assert.DoesNotContain(form.Fields!, item => item.Path.Contains("signature", StringComparison.OrdinalIgnoreCase));
        Assert.Empty(form.Text);
    }

    [Fact]
    public void The_official_blanks_receive_the_mapped_answers()
    {
        var visitor = OfficialPdf.Fill("IMM 5257", "imm5257e.pdf", Imm5257.Build(Visitor()));
        Assert.Null(visitor.Reason);
        AssertPacket(visitor.Pdf!, "datasets", "5257");

        var study = OfficialPdf.Fill("IMM 1294", "imm1294e.pdf", Imm1294.Build(Study()));
        Assert.Null(study.Reason);
        AssertPacket(study.Pdf!, "datasets", "1294");

        var schedule = OfficialPdf.Fill("IMM 5669", "imm5669e.pdf", Imm5669.Build(Schedule()));
        Assert.Null(schedule.Reason);
        AssertPacket(schedule.Pdf!, "template", "5669");
    }

    private static void AssertPacket(byte[] pdf, string part, string expect)
    {
        var path = Path.Combine(Path.GetTempPath(), "wicket-trv-" + Guid.NewGuid().ToString("N") + ".pdf");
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
                import pikepdf, re, sys
                pdf = pikepdf.open(sys.argv[1], password="")
                part, expect = sys.argv[2], sys.argv[3]
                xfa = pdf.Root.AcroForm.XFA
                xml = ""
                for index in range(0, len(xfa), 2):
                    if str(xfa[index]) == part:
                        xml = xfa[index + 1].read_bytes().decode("utf-8")
                        break
                problems = []
                def has(name, token):
                    if token not in xml:
                        problems.append(name)
                def has_re(name, pattern):
                    if re.search(pattern, xml) is None:
                        problems.append(name)
                def block(name, pattern):
                    found = re.search(pattern, xml, re.S)
                    return "" if found is None else found.group(1)
                if expect == "5257":
                    has("family", "<FamilyName>ZEPHYR</FamilyName>")
                    has("year", "<DOBYear>1991</DOBYear>")
                    has("citizen", "<Citizenship>511</Citizenship>")
                    has("sex", "<Sex>Female</Sex>")
                    has("visa", "<VisaType>VisitorVisa</VisaType>")
                    has("marital", "<MaritalStatus>02</MaritalStatus>")
                    has("list", 'lic="01"')
                    has_re("phone", r"<Other\s*>\s*1\s*</Other\s*>")
                    has("province", "<ProvinceState>06</ProvinceState>")
                    has("choice", "<Choice>N</Choice>")
                    if "MARLOW" in xml:
                        problems.append("spouse")
                    consent = block("consent", r"<Consent0>(.*?)</Consent0>")
                    if ">N<" in consent:
                        problems.append("consent")
                elif expect == "1294":
                    has("school", "<SchoolName>North College</SchoolName>")
                    has("level", "<Level>14</Level>")
                    has("program", "<Program>04</Program>")
                    has("funds", "<Funds>30000</Funds>")
                    if "VisitorVisa" in xml:
                        problems.append("visa")
                    consent = block("consent", r"<Consent0>(.*?)</Consent0>")
                    if ">N<" in consent:
                        problems.append("consent")
                else:
                    has("name", "<text>ZEPHYR</text>")
                    has("born", "<date>1991-07-22</date>")
                    has("no", "<integer>2</integer>")
                    signed = xml.find('name="signatureApplicant"')
                    window = xml[signed:signed + 800] if signed >= 0 else ""
                    if "ZEPHYR" in window:
                        problems.append("signed")
                print("OK" if not problems else "MISS " + ",".join(problems))
                """);
            start.ArgumentList.Add(path);
            start.ArgumentList.Add(part);
            start.ArgumentList.Add(expect);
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

    private static Dictionary<string, string> Visitor() => new()
    {
        ["person.family_name"] = "ZEPHYR",
        ["person.given_names"] = "QUILL",
        ["person.date_of_birth"] = "1991-07-22",
        ["person.sex"] = "female",
        ["person.citizenship"] = "Canada",
        ["person.country_of_birth"] = "Canada",
        ["person.city_of_birth"] = "Ottawa",
        ["person.marital_status"] = "single",
        ["person.email"] = "quill@example.test",
        ["person.phone"] = "6135550100",
        ["person.alias"] = "no",
        ["correspondence.language"] = "english",
        ["passport.number"] = "ZX884422",
        ["passport.issuing_country"] = "Canada",
        ["passport.issue_date"] = "2020-01-15",
        ["passport.expiry_date"] = "2030-01-14",
        ["passport.taiwan"] = "no",
        ["passport.israeli"] = "no",
        ["language.native"] = "English",
        ["language.able"] = "English",
        ["language.tested"] = "no",
        ["identity.has_document"] = "no",
        ["us_pr.has_card"] = "no",
        ["address.city"] = "Ottawa",
        ["address.country"] = "Canada",
        ["address.street_number"] = "10",
        ["address.street_name"] = "Maple",
        ["address.province"] = "ON",
        ["address.postal_code"] = "K1A0A6",
        ["address.same_as_mailing"] = "yes",
        ["phone.type"] = "Mobile",
        ["residence.country"] = "Canada",
        ["residence.status"] = "Citizen",
        ["residence.from"] = "1991-07-22",
        ["residence.previous"] = "no",
        ["residence.applying_from_home"] = "yes",
        ["visit.purpose"] = "tourism",
        ["visit.arrival_date"] = "2026-11-01",
        ["visit.departure_date"] = "2026-11-20",
        ["visit.funds_cad"] = "4000",
        ["visit.occupation"] = "Writer",
        ["background.tuberculosis"] = "no",
        ["background.health_services"] = "no",
        ["background.overstay"] = "no",
        ["background.visa_refused"] = "no",
        ["background.previous_canada"] = "no",
        ["background.criminal"] = "no",
        ["background.military"] = "no",
        ["background.violent_group"] = "no",
        ["background.ill_treatment"] = "no",
        ["education.post_secondary"] = "no",
        ["employment.employer"] = "North Line Press",
        ["employment.city"] = "Ottawa",
        ["employment.country"] = "Canada",
        ["employment.province"] = "ON",
        ["employment.current_from"] = "2020-03-01"
    };

    private static Dictionary<string, string> Study()
    {
        var answers = Visitor();
        answers["study.school_name"] = "North College";
        answers["study.level"] = "college";
        answers["study.field"] = "Computing/IT";
        answers["study.province"] = "ON";
        answers["study.city"] = "Ottawa";
        answers["study.address"] = "1 College Road";
        answers["study.start_date"] = "2026-09-01";
        answers["study.end_date"] = "2028-04-30";
        answers["study.dli_number"] = "O123456789";
        answers["study.tuition"] = "15000";
        answers["study.room_board"] = "8000";
        answers["study.other_costs"] = "1000";
        answers["study.funds"] = "30000";
        answers["study.expenses_paid_by"] = "Myself";
        answers["employment.job"] = "Writer";
        return answers;
    }

    private static Dictionary<string, string> Schedule() => new()
    {
        ["person.family_name"] = "ZEPHYR",
        ["person.given_names"] = "QUILL",
        ["person.date_of_birth"] = "1991-07-22",
        ["family.father_name"] = "Mateo",
        ["family.mother_name"] = "Lien",
        ["declaration.convicted"] = "no",
        ["declaration.charged"] = "no",
        ["declaration.refugee_claim"] = "no",
        ["declaration.refused_pr"] = "no",
        ["declaration.removed"] = "no",
        ["declaration.war_crime"] = "no",
        ["declaration.violence"] = "no",
        ["declaration.violent_group"] = "no",
        ["declaration.criminal_group"] = "no",
        ["declaration.detained"] = "no",
        ["declaration.health"] = "no",
        ["declaration.organizations"] = "NONE",
        ["declaration.government"] = "NONE",
        ["declaration.military"] = "NONE",
        ["declaration.addresses"] = "10 Maple, Ottawa",
        ["education.years_elementary"] = "6",
        ["education.years_secondary"] = "4",
        ["education.years_university"] = "3",
        ["education.years_trade"] = "0"
    };

    private static string? Node(Imm5476Instruction form, string pathEnding) =>
        form.Nodes?.SingleOrDefault(item => item.Path.EndsWith(pathEnding, StringComparison.Ordinal))?.Value;

    private static string? Field(Imm5476Instruction form, string pathEnding) =>
        form.Fields?.SingleOrDefault(item => item.Path.EndsWith(pathEnding, StringComparison.Ordinal))?.Value;

    private static string SeedPath()
    {
        var candidates = new[]
        {
            Path.Combine(AppContext.BaseDirectory, "catalogue", "ca-mvp.release.json"),
            Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "catalogue", "ca-mvp.release.json"))
        };
        return candidates.First(File.Exists);
    }
}
