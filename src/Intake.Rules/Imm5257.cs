using System.Globalization;

namespace Intake.Rules;

/// <summary>
/// Maps answers onto IMM 5257 (09-2023) and IMM 1294 (06-2026). Dropdowns store
/// the form's list code. Signature, barcode, and previous-spouse rows stay blank.
/// </summary>
public static class Imm5257
{
    public const string Code = "IMM5257";

    public static Imm5476Instruction Build(IReadOnlyDictionary<string, string> answers) =>
        TrvForm.Build(answers, visit: true);
}

public static class Imm1294
{
    public const string Code = "IMM1294";

    public static Imm5476Instruction Build(IReadOnlyDictionary<string, string> answers) =>
        TrvForm.Build(answers, visit: false);
}

internal static class TrvForm
{
    private const string Birth = "CountryOfBirthList";
    private const string Citizen = "CountryOfCitizenshipList";
    private const string Residence = "CountryOfLastPermanentResidentList";
    private const string Travel = "CountryTravelDocumentList";
    private const string Status = "ImmigrationStatusList";
    private const string Province = "ProvinceAbbrevList";

    public static Imm5476Instruction Build(IReadOnlyDictionary<string, string> answers, bool visit)
    {
        var nodes = new List<ImmNode>();
        var contact = visit ? "form1/Page2/ContactInformation/contact" : "form1/Page2/contact";
        var phone = visit ? contact + "/PhoneNumbers/Phone" : "form1/Page3/PhoneNumbers/Phone";
        var email = visit ? contact + "/FaxEmail/Email" : "form1/Page3/FaxEmail/Email";
        var background = visit ? "form1/Page3" : "form1/Page4";

        void put(string path, string? value, string? lov = null, bool replace = false)
        {
            if (string.IsNullOrWhiteSpace(value))
                return;
            nodes.Add(new ImmNode(path, value.Trim(), lov, replace));
        }

        void yn(string path, string? value)
        {
            var mark = value switch
            {
                "yes" => "Y",
                "no" => "N",
                _ => null
            };
            put(path, mark);
        }

        void parts(string year, string month, string day, string? raw)
        {
            if (!Split(raw, out var y, out var m, out var d))
                return;
            put(year, y);
            put(month, m);
            put(day, d);
        }

        put("form1/Page1/PersonalDetails/ServiceIn/ServiceIn", Service(Take(answers, "correspondence.language")), "PreferenceLanguageList");
        if (visit)
            put("form1/Page1/PersonalDetails/VisaType/VisaType", "VisitorVisa");
        put("form1/Page1/PersonalDetails/UCIClientID", Take(answers, "person.uci"));
        put("form1/Page1/PersonalDetails/Name/FamilyName", Take(answers, "person.family_name"));
        put("form1/Page1/PersonalDetails/Name/GivenName", Take(answers, "person.given_names"));
        yn("form1/Page1/PersonalDetails/AliasName/AliasNameIndicator/AliasNameIndicator", Take(answers, "person.alias"));
        put("form1/Page1/PersonalDetails/AliasName/AliasFamilyName", Take(answers, "person.alias_family_name"));
        put("form1/Page1/PersonalDetails/AliasName/AliasGivenName", Take(answers, "person.alias_given_names"));
        put("form1/Page1/PersonalDetails/Sex/Sex", Sex(Take(answers, "person.sex")), "GenderMelList");
        parts("form1/Page1/PersonalDetails/DOBYear", "form1/Page1/PersonalDetails/DOBMonth", "form1/Page1/PersonalDetails/DOBDay", Take(answers, "person.date_of_birth"));
        put("form1/Page1/PersonalDetails/PlaceBirthCity", Take(answers, "person.city_of_birth"));
        put("form1/Page1/PersonalDetails/PlaceBirthCountry", Take(answers, "person.country_of_birth"), Birth);
        put("form1/Page1/PersonalDetails/Citizenship/Citizenship", Take(answers, "person.citizenship"), Citizen);

        var home = Take(answers, "residence.country") ?? Take(answers, "address.country");
        put("form1/Page1/PersonalDetails/CurrentCOR/Row2/Country", home, Residence);
        put("form1/Page1/PersonalDetails/CurrentCOR/Row2/Status", Immigration(Take(answers, "residence.status")), Status);
        put("form1/Page1/PersonalDetails/CurrentCOR/Row2/Other", Take(answers, "residence.status_other"));
        parts("form1/Page1/PersonalDetails/CORDates/FromYr", "form1/Page1/PersonalDetails/CORDates/FromMM", "form1/Page1/PersonalDetails/CORDates/FromDD", Take(answers, "residence.from"));
        parts("form1/Page1/PersonalDetails/CORDates/ToYr", "form1/Page1/PersonalDetails/CORDates/ToMM", "form1/Page1/PersonalDetails/CORDates/ToDD", Take(answers, "residence.to"));
        yn("form1/Page1/PersonalDetails/PCRIndicator", Take(answers, "residence.previous"));
        if (Take(answers, "residence.previous") == "yes")
        {
            put("form1/Page1/PersonalDetails/PreviousCOR/Row2/Country", Take(answers, "residence.previous_country"), Residence);
            put("form1/Page1/PersonalDetails/PreviousCOR/Row2/Status", Immigration(Take(answers, "residence.previous_status")), Status);
            parts("form1/Page1/PersonalDetails/PCRDatesR1/FromYr", "form1/Page1/PersonalDetails/PCRDatesR1/FromMM", "form1/Page1/PersonalDetails/PCRDatesR1/FromDD", Take(answers, "residence.previous_from"));
            parts("form1/Page1/PersonalDetails/PCRDatesR1/ToYr", "form1/Page1/PersonalDetails/PCRDatesR1/ToMM", "form1/Page1/PersonalDetails/PCRDatesR1/ToDD", Take(answers, "residence.previous_to"));
        }

        yn("form1/Page1/PersonalDetails/SameAsCORIndicator", Take(answers, "residence.applying_from_home"));
        if (Take(answers, "residence.applying_from_home") == "no")
        {
            put("form1/Page1/PersonalDetails/CountryWhereApplying/Row2/Country", Take(answers, "residence.applying_country"), Residence);
            put("form1/Page1/PersonalDetails/CountryWhereApplying/Row2/Status", Immigration(Take(answers, "residence.applying_status")), Status);
            parts("form1/Page1/PersonalDetails/CWADates/FromYr", "form1/Page1/PersonalDetails/CWADates/FromMM", "form1/Page1/PersonalDetails/CWADates/FromDD", Take(answers, "residence.applying_from"));
            parts("form1/Page1/PersonalDetails/CWADates/ToYr", "form1/Page1/PersonalDetails/CWADates/ToMM", "form1/Page1/PersonalDetails/CWADates/ToDD", Take(answers, "residence.applying_to"));
        }

        var marital = Marital(Take(answers, "person.marital_status"));
        put("form1/Page1/MaritalStatus/SectionA/MaritalStatus", marital, "MaritalStatusList");
        if (Take(answers, "person.marital_status") is "married" or "common_law")
        {
            parts("form1/Page1/MaritalStatus/SectionA/MarriageDate/FromYr", "form1/Page1/MaritalStatus/SectionA/MarriageDate/FromMM", "form1/Page1/MaritalStatus/SectionA/MarriageDate/FromDD", Take(answers, "person.marital_date"));
            put("form1/Page1/MaritalStatus/SectionA/FamilyName", Take(answers, "spouse.family_name"));
            put("form1/Page1/MaritalStatus/SectionA/GivenName", Take(answers, "spouse.given_names"));
        }

        const string passport = "form1/Page2/MaritalStatus/SectionA/Passport";
        put(passport + "/PassportNum/PassportNum", Take(answers, "passport.number"));
        put(passport + "/CountryofIssue/CountryofIssue", Take(answers, "passport.issuing_country"), Travel);
        parts(passport + "/IssueYYYY", passport + "/IssueMM", passport + "/IssueDD", Take(answers, "passport.issue_date"));
        parts(passport + "/expiryYYYY", passport + "/expiryMM", passport + "/expiryDD", Take(answers, "passport.expiry_date"));
        yn(passport + "/TaiwanPIN", Take(answers, "passport.taiwan"));
        yn(passport + "/IsraelPassportIndicator", Take(answers, "passport.israeli"));

        const string languages = "form1/Page2/MaritalStatus/SectionA/Languages";
        put(languages + "/languages/nativeLang/nativeLang", Take(answers, "language.native"), "ContactLanguageList");
        put(languages + "/languages/ableToCommunicate/ableToCommunicate", Able(Take(answers, "language.able")), "AbleCommunicateEnglishOrFrenchList");
        put(languages + "/languages/lov", Take(answers, "language.comfortable"), "ContactLanguageList");
        yn(languages + "/LanguageTest", Take(answers, "language.tested"));

        yn("form1/Page2/natID/q1/natIDIndicator", Take(answers, "identity.has_document"));
        put("form1/Page2/natID/natIDdocs/DocNum/DocNum", Take(answers, "identity.number"));
        put("form1/Page2/natID/natIDdocs/CountryofIssue/CountryofIssue", Take(answers, "identity.country"), Travel);
        put("form1/Page2/natID/natIDdocs/IssueDate/IssueDate", Dated(Take(answers, "identity.issue_date")));
        put("form1/Page2/natID/natIDdocs/ExpiryDate", Dated(Take(answers, "identity.expiry_date")));
        yn("form1/Page2/USCard/q1/usCardIndicator", Take(answers, "us_pr.has_card"));
        put("form1/Page2/USCard/usCarddocs/DocNum/DocNum", Take(answers, "us_pr.number"));
        put("form1/Page2/USCard/usCarddocs/ExpiryDate", Dated(Take(answers, "us_pr.expiry")));

        put(contact + "/AddressRow1/POBox/POBox", Take(answers, "address.po_box"));
        put(contact + "/AddressRow1/Apt/AptUnit", Take(answers, "address.unit"));
        put(contact + "/AddressRow1/StreetNum/StreetNum", Take(answers, "address.street_number"));
        put(contact + "/AddressRow1/Streetname/Streetname", Take(answers, "address.street_name"));
        put(contact + "/AddressRow2/CityTow/CityTown", Take(answers, "address.city"));
        put(contact + "/AddressRow2/Country/Country", Take(answers, "address.country"), Birth);
        put(contact + "/AddressRow2/ProvinceState/ProvinceState", Take(answers, "address.province"), Province);
        put(contact + "/AddressRow2/PostalCode/PostalCode", Take(answers, "address.postal_code"));
        put(contact + "/AddressRow2/District", Take(answers, "address.district"));
        yn(contact + "/SameAsMailingIndicator", Take(answers, "address.same_as_mailing"));
        if (Take(answers, "address.same_as_mailing") == "no")
        {
            put(contact + "/ResidentialAddressRow1/AptUnit/AptUnit", Take(answers, "address.home_unit"));
            put(contact + "/ResidentialAddressRow1/StreetNum/StreetNum", Take(answers, "address.home_street_number"));
            put(contact + "/ResidentialAddressRow1/StreetName/Streetname", Take(answers, "address.home_street_name"));
            put(contact + "/ResidentialAddressRow1/CityTown/CityTown", Take(answers, "address.home_city"));
            put(contact + "/ResidentialAddressRow2/Country/Country", Take(answers, "address.home_country"), Birth);
            put(contact + "/ResidentialAddressRow2/ProvinceState/ProvinceState", Take(answers, "address.home_province"), Province);
            put(contact + "/ResidentialAddressRow2/PostalCode/PostalCode", Take(answers, "address.home_postal_code"));
        }

        put(phone + "/Type", Phone(Take(answers, "phone.type")), "PhoneTypeTRVList");
        var number = Take(answers, "person.phone");
        if (number is not null)
        {
            put(phone + "/Other", "1", replace: true);
            put(phone + "/IntlNumber/IntlNumber", number);
            put(phone + "/ActualNumber", number);
        }

        put(email, Take(answers, "person.email"));

        if (visit)
        {
            put("form1/Page3/DetailsOfVisit/PurposeRow1/PurposeOfVisit/PurposeOfVisit", Purpose(Take(answers, "visit.purpose")), "VisitPurposeList");
            put("form1/Page3/DetailsOfVisit/PurposeRow1/Other/Other", Take(answers, "visit.purpose_details"));
            parts("form1/Page3/DetailsOfVisit/PurposeRow1/HowLongStay/StayDates/FromYr", "form1/Page3/DetailsOfVisit/PurposeRow1/HowLongStay/StayDates/FromMM", "form1/Page3/DetailsOfVisit/PurposeRow1/HowLongStay/StayDates/FromDD", Take(answers, "visit.arrival_date"));
            parts("form1/Page3/DetailsOfVisit/PurposeRow1/HowLongStay/StayDates/ToYr", "form1/Page3/DetailsOfVisit/PurposeRow1/HowLongStay/StayDates/ToMM", "form1/Page3/DetailsOfVisit/PurposeRow1/HowLongStay/StayDates/ToDD", Take(answers, "visit.departure_date"));
            put("form1/Page3/DetailsOfVisit/PurposeRow1/Funds/Funds", Take(answers, "visit.funds_cad"));
            put("form1/Page3/DetailsOfVisit/Contacts_Row1/Name/Name", Take(answers, "visit.host_name"));
            put("form1/Page3/DetailsOfVisit/Contacts_Row1/RelationshipToMe/RelationshipToMe", Take(answers, "visit.host_relationship"));
            put("form1/Page3/DetailsOfVisit/Contacts_Row1/AddressInCanada/AddressInCanada", Take(answers, "visit.host_address"));
        }
        else
        {
            const string study = "form1/Page3/DetailsOfStudy/PurposeRow1";
            put(study + "/schoolName/SchoolName", Take(answers, "study.school_name"));
            put(study + "/schoolName/Level", Level(Take(answers, "study.level")), "LevelOfStudyList");
            put(study + "/schoolName/Program", Take(answers, "study.field"), "FieldOfStudyList");
            put(study + "/ProvinceState/Prov", Take(answers, "study.province"), Province);
            put(study + "/CityTown/CityTown", Take(answers, "study.city"));
            put(study + "/Address/Address", Take(answers, "study.address"));
            put(study + "/HowLongStudy/FromDate", Dated(Take(answers, "study.start_date")));
            put(study + "/HowLongStudy/ToDate", Dated(Take(answers, "study.end_date")));
            put(study + "/DLI", Take(answers, "study.dli_number"));
            put(study + "/StudentNo", Take(answers, "study.student_id"));
            put("form1/Page3/Contacts_Row1/tuition/amount", Take(answers, "study.tuition"));
            put("form1/Page3/Contacts_Row1/roomBoard/amount", Take(answers, "study.room_board"));
            put("form1/Page3/Contacts_Row1/other/amount", Take(answers, "study.other_costs"));
            put("form1/Page3/Contacts_Row1/expensesPaid/Funds/Funds", Take(answers, "study.funds"));
            put("form1/Page3/Contacts_Row1/expensesPaid/expensesPaidBy", Payer(Take(answers, "study.expenses_paid_by")), "ExpensesPaidBySPList");
            put("form1/Page3/Contacts_Row1/expensesPaid/Other", Take(answers, "study.expenses_other"));
            put("form1/Page3/Contacts_Row1/CAQ/CertNum", Take(answers, "study.caq_number"));
            put("form1/Page3/Contacts_Row1/CAQ/CertExpiry", Dated(Take(answers, "study.caq_expiry")));
            put("form1/Page3/Contacts_Row1/PAL/DocNum", Take(answers, "study.pal_number"));
            put("form1/Page3/Contacts_Row1/PAL/DocExpiry", Dated(Take(answers, "study.pal_expiry")));
        }

        yn("form1/Page3/Education/EducationIndicator", Take(answers, "education.post_secondary"));
        if (Take(answers, "education.post_secondary") == "yes")
        {
            if (Split(Take(answers, "education.from"), out var fromYear, out var fromMonth, out _))
            {
                put("form1/Page3/Education/Edu_Row1/FromYear", fromYear);
                put("form1/Page3/Education/Edu_Row1/FromMonth", fromMonth);
            }

            if (Split(Take(answers, "education.to"), out var toYear, out var toMonth, out _))
            {
                put("form1/Page3/Education/Edu_Row1/ToYear", toYear);
                put("form1/Page3/Education/Edu_Row1/ToMonth", toMonth);
            }

            put("form1/Page3/Education/Edu_Row1/FieldOfStudy", Take(answers, "education.field"));
            put("form1/Page3/Education/Edu_Row1/School", Take(answers, "education.school"));
            put("form1/Page3/Education/Edu_Row1/CityTown", Take(answers, "education.city"));
            put("form1/Page3/Education/Edu_Row1/Country/Country", Take(answers, "education.country"), Birth);
            put("form1/Page3/Education/Edu_Row1/ProvState", Take(answers, "education.province"), Province);
        }

        var job = Take(answers, "employment.job") ?? Take(answers, "visit.occupation");
        put("form1/Page3/Occupation/OccupationRow1/Occupation/Occupation", job);
        put("form1/Page3/Occupation/OccupationRow1/Employer", Take(answers, "employment.employer"));
        put("form1/Page3/Occupation/OccupationRow1/CityTown/CityTown", Take(answers, "employment.city"));
        put("form1/Page3/Occupation/OccupationRow1/Country/Country", Take(answers, "employment.country"), Birth);
        put("form1/Page3/Occupation/OccupationRow1/ProvState", Take(answers, "employment.province"), Province);
        if (Split(Take(answers, "employment.current_from"), out var jobYear, out var jobMonth, out _))
        {
            put("form1/Page3/Occupation/OccupationRow1/FromYear", jobYear);
            put("form1/Page3/Occupation/OccupationRow1/FromMonth", jobMonth);
        }

        yn(background + "/BackgroundInfo/Choice[0]", Take(answers, "background.tuberculosis"));
        yn(background + "/BackgroundInfo/Choice[1]", Take(answers, "background.health_services"));
        put(background + "/BackgroundInfo/Details/MedicalDetails", Take(answers, "background.health_details"));
        var visaRoot = visit ? background + "/BackgroundInfo2" : background + "/PageWrapper/BackgroundInfo2";
        yn(visaRoot + "/VisaChoice1", Take(answers, "background.overstay"));
        yn(visaRoot + "/VisaChoice2", Take(answers, "background.visa_refused"));
        yn(visit ? visaRoot + "/Details/VisaChoice3" : visaRoot + "/VisaChoice3", Take(answers, "background.previous_canada"));
        put(visaRoot + "/Details/refusedDetails", Take(answers, "background.refusal_details"));
        yn(background + "/PageWrapper/BackgroundInfo3/Choice", Take(answers, "background.criminal"));
        put(background + "/PageWrapper/BackgroundInfo3/" + (visit ? "details" : "Details"), Take(answers, "background.criminal_details"));
        yn(background + "/PageWrapper/Military/Choice", Take(answers, "background.military"));
        put(background + "/PageWrapper/Military/militaryServiceDetails", Take(answers, "background.military_details"));
        yn(background + "/PageWrapper/Occupation/Choice", Take(answers, "background.violent_group"));
        yn(background + "/PageWrapper/GovPosition/Choice", Take(answers, "background.ill_treatment"));

        return new Imm5476Instruction(Array.Empty<Imm5476Text>(), Array.Empty<Imm5476Choice>(), Array.Empty<Imm5476Dataset>(), null, nodes);
    }

    private static string? Take(IReadOnlyDictionary<string, string> answers, string key) =>
        answers.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value) ? value.Trim() : null;

    private static string? Dated(string? raw) => Split(raw, out _, out _, out _) ? raw!.Trim() : null;

    private static bool Split(string? raw, out string year, out string month, out string day)
    {
        year = "";
        month = "";
        day = "";
        if (string.IsNullOrWhiteSpace(raw) || !DateOnly.TryParse(raw.Trim(), CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            return false;
        if (raw.Trim() != date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))
            return false;
        year = date.ToString("yyyy", CultureInfo.InvariantCulture);
        month = date.ToString("MM", CultureInfo.InvariantCulture);
        day = date.ToString("dd", CultureInfo.InvariantCulture);
        return true;
    }

    private static string? Service(string? value) => value switch
    {
        "english" => "01",
        "french" => "02",
        _ => null
    };

    private static string? Sex(string? value) => value switch
    {
        "female" => "Female",
        "male" => "Male",
        "another" => "Unspecified",
        "unknown" => "Unknown",
        _ => null
    };

    private static string? Marital(string? value) => value switch
    {
        "married" => "01",
        "single" => "02",
        "common_law" => "03",
        "divorced" => "04",
        "separated" => "05",
        "widowed" => "06",
        _ => null
    };

    private static string? Immigration(string? value) => value switch
    {
        "Citizen" or "citizen" => "01",
        "Permanent resident" or "permanent_resident" => "02",
        "Visitor" or "visitor" => "03",
        "Worker" or "worker" => "04",
        "Student" or "student" => "05",
        "Other" or "other" => "06",
        "Protected person" or "protected_person" => "07",
        "Refugee claimant" or "refugee_claimant" => "08",
        _ => null
    };

    private static string? Purpose(string? value) => value switch
    {
        "business" => "01",
        "tourism" => "02",
        "other" => "03",
        "family" => "08",
        _ => null
    };

    private static string? Level(string? value) => value switch
    {
        "primary" => "01",
        "secondary" => "02",
        "college" => "14",
        "university" => "04",
        "other" => "08",
        _ => null
    };

    private static string? Phone(string? value) => value switch
    {
        "Home" or "residence" => "01",
        "Mobile" or "cellular" => "02",
        "Work" or "business" => "03",
        _ => null
    };

    private static string? Able(string? value) => value switch
    {
        "English" or "english" => "English",
        "French" or "french" => "French",
        "Both" or "both" => "Both",
        "Neither" or "neither" => "Neither",
        _ => null
    };

    private static string? Payer(string? value) => value switch
    {
        "Myself" or "myself" => "Myself",
        "Parents" or "parents" => "Parents",
        "Other" or "other" => "Other",
        _ => null
    };
}
