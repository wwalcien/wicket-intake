namespace Intake.Rules;

public sealed record PathwayCandidate(string Id, string Title, string SourceUrl, IReadOnlyList<string> Signals, IReadOnlyList<string> Gaps);

public sealed record PathwayReport(string Notice, IReadOnlyList<PathwayCandidate> Candidates);

public static class PathwayRules
{
    public const string Notice = "These are candidate pathways and the gaps on file. The licensed representative decides what to recommend. This list is not a statement that the client should apply.";

    public static PathwayReport Assess(IReadOnlyDictionary<string, string> answers)
    {
        return new PathwayReport(Notice, new[]
        {
            Federal("ee_fsw", "Express Entry, Federal Skilled Worker", "https://www.canada.ca/en/immigration-refugees-citizenship/services/immigrate-canada/express-entry/who-can-apply/federal-skilled-workers.html", answers, "At least one year of skilled foreign work.", "employment.foreign_years", "Language at the Federal Skilled Worker floor.", "education.level"),
            Federal("ee_cec", "Express Entry, Canadian Experience Class", "https://www.canada.ca/en/immigration-refugees-citizenship/services/immigrate-canada/express-entry/who-can-apply/canadian-experience-class.html", answers, "Canadian skilled work in the last three years.", "employment.canadian_years", "Language for the Canadian Experience Class.", "language.english_speaking"),
            Federal("ee_fst", "Express Entry, Federal Skilled Trades", "https://www.canada.ca/en/immigration-refugees-citizenship/services/immigrate-canada/express-entry/who-can-apply.html", answers, "Trade experience.", "employment.teer", "A certificate of qualification or a job offer for the trade.", "trades.certificate"),
            Federal("pnp", "Provincial Nominee (stream TBC by rep)", "https://www.canada.ca/en/immigration-refugees-citizenship/services/immigrate-canada/provincial-nominees.html", answers, "A province, a job offer, or other provincial ties.", "ties.province", "The representative still has to name the stream.", "pnp.nominated"),
            Federal("family", "Spousal or family sponsorship", "https://www.canada.ca/en/immigration-refugees-citizenship/services/immigrate-canada/family-sponsorship.html", answers, "A spouse, partner, child, or other eligible relative in Canada.", "person.marital_status", "The relationship that would be sponsored.", "family.relationship"),
            Federal("study_to_pr", "Study, then a post-graduation work permit, then Canadian Experience Class", "https://www.canada.ca/en/immigration-refugees-citizenship/services/study-canada/work/after-graduation.html", answers, "A study plan.", "study.level", "Funds and a later work plan are still open.", "finance.settlement_funds"),
            Federal("aip", "Atlantic Immigration Program", "https://www.canada.ca/en/immigration-refugees-citizenship/services/immigrate-canada/atlantic-immigration.html", answers, "An Atlantic job offer from a designated employer.", "aip.job_offer", "The designated employer is not on file yet.", "ties.province"),
            Federal("rural", "Rural and francophone community pilots", "https://www.canada.ca/en/immigration-refugees-citizenship/services/immigrate-canada/rural-community-immigration-pilot.html", answers, "A designated community.", "rural.community", "A community job offer is not on file yet.", "ties.province")
        });
    }

    private static PathwayCandidate Federal(string id, string title, string source, IReadOnlyDictionary<string, string> answers, string signal, string signalKey, string gap, string gapKey)
    {
        var signals = new List<string>();
        var gaps = new List<string>();
        var day = DateOnly.FromDateTime(DateTime.UtcNow);
        var present = HistoryRules.Fact(answers, signalKey, day);
        if (!string.IsNullOrWhiteSpace(present) && present is not "no" and not "0")
            signals.Add(signal);
        else
            gaps.Add(signal);
        var extra = HistoryRules.Fact(answers, gapKey, day);
        if (string.IsNullOrWhiteSpace(extra))
            gaps.Add(gap);
        else if (extra is not "no" and not "0")
            signals.Add(gap);
        return new PathwayCandidate(id, title, source, signals, gaps);
    }
}
