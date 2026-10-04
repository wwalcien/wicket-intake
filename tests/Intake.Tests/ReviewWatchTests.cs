using Intake.Rules;

namespace Intake.Tests;

public class ReviewWatchTests
{
    [Fact]
    public void Fake_review_cites_the_expired_passport_and_drops_an_unknown_key()
    {
        var packet = new ReviewPacket(
            "case-1",
            "visitor",
            "abc",
            new DateTimeOffset(2026, 10, 4, 0, 0, 0, TimeSpan.Zero),
            new[]
            {
                new PacketQuestion("person.family_name", true, "Nguyen"),
                new PacketQuestion("passport.expiry_date", true, "2020-01-01"),
                new PacketQuestion("visit.arrival_date", true, "2026-12-01"),
                new PacketQuestion("visit.departure_date", true, "2026-11-01")
            },
            new[] { new PacketDocument("doc.passport", true, false) });

        var reviewer = new FakeCaseReviewer();
        var result = reviewer.Review(packet);
        var passport = result.Suggestions.Single(s => s.Title == "Passport expiry is in the past");
        Assert.Equal(Severity.Risk, passport.Severity);
        Assert.Equal("passport.expiry_date", passport.Citations.Single().Key);
        Assert.Equal("answer", passport.Citations.Single().Source);
        Assert.Contains(result.Suggestions, s => s.Title == "Dates are in an impossible order" && s.Citations.Any(c => c.Key == "visit.departure_date"));
        Assert.Contains(result.Suggestions, s => s.Citations.Any(c => c.Source == "document" && c.Key == "doc.passport"));

        var poisoned = new ReviewResult(result.Suggestions.Append(new Suggestion(
            Severity.Info,
            "Invented",
            "This citation is not in the file.",
            new[] { new Citation("answer", "not.a.real.key", "nope") })).ToArray());
        var kept = ReviewRules.KeepCited(packet, poisoned);
        Assert.DoesNotContain(kept.Suggestions, s => s.Title == "Invented");
        var changed = packet with { Questions = packet.Questions.Select(q => q.Key == "person.family_name" ? q with { Value = "Tran" } : q).ToArray() };
        Assert.NotEqual(ReviewRules.Hash(packet), ReviewRules.Hash(changed));
    }

    [Fact]
    public void A_source_change_is_flagged_and_approval_does_not_edit_the_release()
    {
        var release = "{\"label\":\"pinned\"}";
        var watches = new[] { new WatchState("https://example.test/imm5257", ChangeMonitor.Hash("version-a")) };
        var same = ChangeMonitor.Diff(watches, new[] { new SourceSnapshot("https://example.test/imm5257", "version-a") });
        Assert.Empty(same);
        var changed = ChangeMonitor.Diff(watches, new[] { new SourceSnapshot("https://example.test/imm5257", "version-b") });
        var hit = Assert.Single(changed);
        Assert.Equal(ChangeMonitor.Hash("version-b"), hit.NewHash);
        var notice = new ChangeNotice(hit.Url, hit.PreviousHash, hit.NewHash, "Pending", null);
        var (approved, after) = ChangeMonitor.Approve(notice, release, "ada");
        Assert.Equal("Approved", approved.Status);
        Assert.Equal("ada", approved.ReviewedBy);
        Assert.Equal(release, after);
    }

    [Fact]
    public void Upload_accepts_a_pdf_and_rejects_a_renamed_executable()
    {
        var pdf = new byte[] { 0x25, 0x50, 0x44, 0x46, 0x2D, 0x31, 0x2E, 0x34 };
        var exe = new byte[] { 0x4D, 0x5A, 0x90, 0x00 };
        var accepted = Assert.IsType<UploadRules.Decision.Accept>(UploadRules.Check(@"..\..\evil.pdf", pdf));
        Assert.Equal("application/pdf", accepted.ContentType);
        Assert.Equal("evil.pdf", accepted.DisplayName);
        Assert.IsType<UploadRules.Decision.Reject>(UploadRules.Check("photo.jpg", exe));
        Assert.IsType<UploadRules.Decision.Reject>(UploadRules.Check("big.pdf", new byte[UploadRules.MaxBytes + 1]));
    }

    [Fact]
    public void Submit_twice_stays_submitted_and_an_applicant_cannot_accept()
    {
        var first = CaseRules.Admit(CasePhase.Draft, FirmRole.Applicant, Commands.Submit);
        var moved = Assert.IsType<Admission.Move>(first);
        Assert.Equal(CasePhase.Submitted, moved.To);
        var second = CaseRules.Admit(CasePhase.Submitted, FirmRole.Applicant, Commands.Submit);
        Assert.IsType<Admission.Stay>(second);
        Assert.Equal(CasePhase.Submitted, CaseRules.Next(second, CasePhase.Submitted));
        Assert.IsType<Admission.Deny>(CaseRules.Admit(CasePhase.Submitted, FirmRole.Applicant, Commands.Accept));
        var asked = Assert.IsType<Admission.Move>(CaseRules.Admit(CasePhase.Submitted, FirmRole.Professional, Commands.RequestChanges));
        Assert.Equal(CasePhase.ChangesRequested, asked.To);
        var again = CaseRules.Admit(CasePhase.ChangesRequested, FirmRole.Applicant, Commands.Submit);
        Assert.Equal(CasePhase.Submitted, Assert.IsType<Admission.Move>(again).To);
    }
}
