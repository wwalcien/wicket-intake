using System.Security.Cryptography;
using System.Text.Json;
using Intake.Rules;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Intake.Data;

public sealed record CaseCard(Guid Id, string Program, string Phase, string ApplicantName, int Missing, string? TopSeverity, int OpenRequests);

public sealed record StoredDoc(Guid Id, string Key, string DisplayName, bool Locked);

public sealed record DocumentCopy(Guid Id, string Key, string DisplayName, long Size, string UploadedBy, DateTimeOffset UploadedAt, bool Current);

public sealed record ChangeItem(Guid Id, string TargetKey, string Note, string Status, string? Response);

public sealed record MessageItem(string AuthorName, string Body, DateTimeOffset At, bool Mine);

public sealed record CaseFile(
    Guid Id,
    string Program,
    string Phase,
    string ApplicantName,
    string ApplicantEmail,
    string ReleaseHash,
    bool Provisional,
    string Disclaimer,
    int RequiredFilled,
    int RequiredTotal,
    bool AiEnabled,
    bool CanEdit,
    bool CanReview,
    bool CanRequestChanges,
    bool CanAccept,
    bool CanErase,
    IReadOnlyList<AskedQuestion> Questions,
    IReadOnlyList<AskedDocument> Documents,
    IReadOnlyList<StoredDoc> Files,
    IReadOnlyList<DocumentCopy> History,
    IReadOnlyList<ChangeItem> Changes,
    IReadOnlyList<MessageItem> Messages,
    IReadOnlyList<Suggestion> Suggestions,
    ClientGist Gist,
    ClientGist? ReviewerGist,
    IReadOnlyList<FormProgress> Forms,
    string FamilyForm,
    bool CanSetFamilyForm,
    bool CanLockDocuments,
    CaseBoard Board,
    string CaseMode = "targeted",
    IReadOnlyList<CaseApp>? Applications = null,
    CrsEstimate? Crs = null,
    PathwayReport? Pathways = null,
    IReadOnlyDictionary<string, string>? Origins = null,
    IReadOnlyList<DraftRules.Batch>? Drafts = null,
    IReadOnlyDictionary<string, DraftRules.AnswerState>? AnswerStates = null);

public sealed record ReviewOutcome(bool Ran, string Message, IReadOnlyList<Suggestion> Suggestions);

public sealed class CaseDesk
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly AppDbContext _db;
    private readonly TenantContext _tenant;
    private readonly UserManager<AppUser> _users;
    private readonly IBlobStore _blobs;
    private readonly ICaseReviewer _reviewer;

    public CaseDesk(AppDbContext db, TenantContext tenant, UserManager<AppUser> users, IBlobStore blobs, ICaseReviewer reviewer)
    {
        _db = db;
        _tenant = tenant;
        _users = users;
        _blobs = blobs;
        _reviewer = reviewer;
    }

    public async Task<IReadOnlyList<CaseCard>> ListFirmAsync(CancellationToken ct = default)
    {
        Require(FirmRole.Professional, FirmRole.Assistant, FirmRole.FirmAdmin);
        return await CardsAsync(null, ct);
    }

    public async Task<IReadOnlyList<CaseCard>> ListMineAsync(CancellationToken ct = default)
    {
        Require(FirmRole.Applicant);
        return await CardsAsync(_tenant.UserId, ct);
    }

    public async Task<CaseFile?> OpenAsync(Guid caseId, CancellationToken ct = default)
    {
        RequireMember();
        var row = await FindCase(caseId, ct);
        if (row is null)
            return null;
        await LogAsync(caseId, "view", ct);
        await _db.SaveChangesAsync(ct);
        return await BuildFile(row, ct);
    }

    public async Task<IReadOnlyList<string>> SaveAsync(Guid caseId, IReadOnlyDictionary<string, string> posted, CancellationToken ct = default)
    {
        var row = await EditableCase(caseId, ct);
        if (row is null)
            return new[] { "This file cannot be edited." };
        if (Suspended())
            return new[] { "This firm is suspended. New answers are paused. Export is still available." };
        await WriteAnswers(row, posted, ct);
        row.UpdatedAt = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(ct);
        return Array.Empty<string>();
    }

    public async Task<IReadOnlyList<string>> SubmitAsync(Guid caseId, CancellationToken ct = default)
    {
        var row = await FindCase(caseId, ct);
        if (row is null)
            return new[] { "That file was not found." };
        Require(FirmRole.Applicant, FirmRole.Professional, FirmRole.FirmAdmin);
        if (row.ErasedAt is not null)
            return new[] { "This file has been erased." };
        if (Suspended() && row.Phase != CasePhase.Submitted)
            return new[] { "This firm is suspended." };
        var file = await BuildFile(row, ct);
        var missing = CatalogueRules.Missing(new Interview(row.Program, file.Provisional, file.Disclaimer, file.Questions, file.Documents));
        if (missing.Count > 0)
            return missing.Select(key => "Still needed: " + key).ToArray();
        var admission = CaseRules.Admit(row.Phase, _tenant.Role!.Value, Commands.Submit);
        if (admission is Admission.Deny deny)
            return new[] { deny.Reason };
        row.Phase = CaseRules.Next(admission, row.Phase);
        row.UpdatedAt = DateTimeOffset.UtcNow;
        await LogAsync(caseId, "submit", ct);
        await _db.SaveChangesAsync(ct);
        return Array.Empty<string>();
    }

    public async Task<string?> RequestChangeAsync(Guid caseId, string targetKey, string note, CancellationToken ct = default)
    {
        Require(FirmRole.Professional, FirmRole.FirmAdmin);
        var row = await FindCase(caseId, ct);
        if (row is null)
            return "That file was not found.";
        var admission = CaseRules.Admit(row.Phase, _tenant.Role!.Value, Commands.RequestChanges);
        if (admission is Admission.Deny deny)
            return deny.Reason;
        if (string.IsNullOrWhiteSpace(note))
            return "Write what the applicant should change.";
        var file = await BuildFile(row, ct);
        var known = file.Questions.Select(q => q.Key).Concat(file.Documents.Select(d => d.Key)).ToHashSet(StringComparer.Ordinal);
        if (!known.Contains(targetKey))
            return "Choose a question or document on this file.";
        row.Phase = CaseRules.Next(admission, row.Phase);
        row.UpdatedAt = DateTimeOffset.UtcNow;
        _db.ChangeRequests.Add(new ChangeRequestRecord
        {
            Id = Guid.NewGuid(),
            CaseId = caseId,
            TargetKey = targetKey,
            Note = note.Trim()[..Math.Min(note.Trim().Length, 2000)],
            Status = "Open",
            CreatedAt = DateTimeOffset.UtcNow
        });
        await LogAsync(caseId, "request-changes", ct);
        await _db.SaveChangesAsync(ct);
        return null;
    }

    public async Task<IReadOnlyList<string>> AnswerChangeAsync(Guid caseId, Guid requestId, string response, IReadOnlyDictionary<string, string> posted, CancellationToken ct = default)
    {
        Require(FirmRole.Applicant);
        var row = await FindCase(caseId, ct);
        if (row is null)
            return new[] { "That file was not found." };
        var request = await _db.ChangeRequests.FirstOrDefaultAsync(item => item.Id == requestId && item.CaseId == caseId, ct);
        if (request is null || request.Status != "Open")
            return new[] { "That request is already closed." };
        if (string.IsNullOrWhiteSpace(response))
            return new[] { "Write a reply to the professional." };
        await WriteAnswers(row, posted, ct);
        request.Response = response.Trim()[..Math.Min(response.Trim().Length, 2000)];
        request.Status = "Answered";
        row.UpdatedAt = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(ct);
        return await SubmitAsync(caseId, ct);
    }

    public async Task<ReviewOutcome> ReviewAsync(Guid caseId, CancellationToken ct = default)
    {
        Require(FirmRole.Professional, FirmRole.FirmAdmin, FirmRole.Assistant);
        var row = await FindCase(caseId, ct);
        if (row is null)
            return new ReviewOutcome(false, "That file was not found.", Array.Empty<Suggestion>());
        if (!_tenant.AiReviewEnabled)
            return new ReviewOutcome(false, "Automated review is off for this firm.", Array.Empty<Suggestion>());
        var file = await BuildFile(row, ct);
        var packet = Packet(row, file);
        ReviewResult result;
        try
        {
            result = _reviewer.Review(packet);
        }
        catch (InvalidOperationException ex)
        {
            return new ReviewOutcome(false, ex.Message, Array.Empty<Suggestion>());
        }
        var kept = ReviewRules.KeepCited(packet, result);
        var packetAnswers = packet.Questions
            .Where(question => !string.IsNullOrWhiteSpace(question.Value))
            .ToDictionary(question => question.Key, question => question.Value!, StringComparer.Ordinal);
        var missingKeys = packet.Questions.Where(question => question.Required && string.IsNullOrWhiteSpace(question.Value)).Select(question => question.Key).ToArray();
        var gist = kept.Gist is null
            ? null
            : GistRules.KeepGrounded(kept.Gist, packetAnswers, DateOnly.FromDateTime(packet.AsOf.UtcDateTime), missingKeys, kept.Suggestions, packet.Program, packet.Phase);
        _db.AiRuns.Add(new AiRunRecord
        {
            Id = Guid.NewGuid(),
            CaseId = caseId,
            PromptVersion = _reviewer.PromptVersion,
            Model = _reviewer.ModelName,
            InputsHash = ReviewRules.Hash(packet),
            OutputJson = JsonSerializer.Serialize(new ReviewLog { Suggestions = kept.Suggestions.ToArray(), Gist = gist }, JsonOptions),
            CreatedAt = DateTimeOffset.UtcNow
        });
        await LogAsync(caseId, "ai-review", ct);
        await _db.SaveChangesAsync(ct);
        return new ReviewOutcome(true, kept.Suggestions.Count + " suggestions.", kept.Suggestions);
    }

    public async Task<(string FileName, string ContentType, string Body)?> ExportAsync(Guid caseId, string formCode, string format, CancellationToken ct = default)
    {
        RequireMember();
        var row = await FindCase(caseId, ct);
        if (row is null)
            return null;
        var release = await ReleaseAsync(row.ReleaseHash, ct);
        if (release is null)
            return null;
        var answers = await AnswerMap(caseId, ct);
        var docs = await DocKeys(caseId, ct);
        var day = DateOnly.FromDateTime(DateTime.UtcNow);
        var programs = ApplicationRules.ActiveRefs(row.ApplicationsJson, row.Program).Select(item => item.Program).Distinct(StringComparer.Ordinal).ToArray();
        var export = CatalogueRules.Project(
            release, programs, answers, docs, day, await Represents(ct), await RepresentativeMap(ct), row.FamilyForm)
            .FirstOrDefault(item => item.FormCode == formCode);
        if (export is null)
            return null;
        await LogAsync(caseId, "export", ct);
        await _db.SaveChangesAsync(ct);
        if (format == "csv")
            return (formCode + ".csv", "text/csv", CatalogueRules.Csv(export));
        return (formCode + ".json", "application/json", CatalogueRules.Json(export));
    }

    public async Task<string?> UploadAsync(Guid caseId, string requirementKey, string originalName, byte[] content, CancellationToken ct = default)
    {
        var row = await EditableCase(caseId, ct);
        if (row is null)
            return "This file cannot take documents right now.";
        if (Suspended())
            return "This firm is suspended.";
        var decision = UploadRules.Check(originalName, content);
        if (decision is UploadRules.Decision.Reject reject)
            return reject.Reason;
        var accepted = (UploadRules.Decision.Accept)decision;
        var file = await BuildFile(row, ct);
        if (file.Documents.All(doc => doc.Key != requirementKey))
            return "That document is not on the checklist.";
        var existing = await _db.Documents.FirstOrDefaultAsync(doc => doc.CaseId == caseId && doc.RequirementKey == requirementKey, ct);
        var applicant = _tenant.Role == FirmRole.Applicant;
        if (existing is not null)
        {
            var openChange = await _db.ChangeRequests.AnyAsync(
                item => item.CaseId == caseId && item.TargetKey == requirementKey && item.Status == "Open", ct);
            if (!DocumentRules.ApplicantMayReplace(existing.Locked, openChange, applicant))
                return "The firm has accepted this document. They can reopen it, or ask for a change.";
        }

        var actorId = _tenant.UserId ?? Guid.Empty;
        var actor = await _users.FindByIdAsync(actorId.ToString());
        var actorName = string.IsNullOrWhiteSpace(actor?.DisplayName) ? "Member" : actor!.DisplayName.Trim();
        var now = DateTimeOffset.UtcNow;
        var versionId = Guid.NewGuid();
        var blobName = _tenant.CaseTenantId.ToString("N") + "/" + caseId.ToString("N") + "/" + versionId.ToString("N");
        await _blobs.SaveAsync(blobName, content, accepted.ContentType, ct);
        var documentId = existing?.Id ?? Guid.NewGuid();
        if (existing is null)
        {
            _db.Documents.Add(new DocumentRecord
            {
                Id = documentId,
                CaseId = caseId,
                RequirementKey = requirementKey,
                BlobName = blobName,
                DisplayName = accepted.DisplayName,
                ContentType = accepted.ContentType,
                Size = content.Length,
                UploadedAt = now
            });
        }
        else
        {
            var prior = await _db.DocumentVersions.Where(item => item.DocumentId == existing.Id && item.IsCurrent).ToListAsync(ct);
            foreach (var item in prior)
                item.IsCurrent = false;
            existing.BlobName = blobName;
            existing.DisplayName = accepted.DisplayName;
            existing.ContentType = accepted.ContentType;
            existing.Size = content.Length;
            existing.UploadedAt = now;
        }

        _db.DocumentVersions.Add(new DocumentVersionRecord
        {
            Id = versionId,
            CaseId = caseId,
            DocumentId = documentId,
            RequirementKey = requirementKey,
            BlobName = blobName,
            DisplayName = accepted.DisplayName,
            ContentType = accepted.ContentType,
            Size = content.Length,
            UploadedByUserId = actorId,
            UploadedByName = actorName,
            UploadedAt = now,
            IsCurrent = true
        });
        row.UpdatedAt = now;
        await ClearDocumentFlagsAsync(caseId, requirementKey, ct);
        await LogAsync(caseId, existing is null ? "upload" : "replace:" + requirementKey, ct);
        await _db.SaveChangesAsync(ct);
        if (DraftRules.Reads(requirementKey))
            await StoreDraftAsync(row, requirementKey, accepted.DisplayName, content, ct);
        return null;
    }

    public async Task<string> AcceptDraftAsync(Guid caseId, string documentKey, bool acceptAllSafe, IReadOnlyCollection<string>? selected, IReadOnlyCollection<string>? replace, CancellationToken ct = default)
    {
        var row = await EditableCase(caseId, ct);
        if (row is null)
            return "This file cannot take answers right now.";
        var draft = await _db.Drafts.FirstOrDefaultAsync(item => item.CaseId == caseId && item.DocumentKey == documentKey && item.Status == "open", ct);
        if (draft is null)
            return "There is no draft to accept.";
        var batch = DraftRules.Unpack(draft.Json);
        if (batch is null)
            return "That draft could not be read. Nothing was saved.";
        var rows = await _db.Answers.Where(item => item.CaseId == caseId).ToListAsync(ct);
        var states = rows.ToDictionary(
            item => item.Key,
            item => new DraftRules.AnswerState(item.Value, item.Confirmed, string.IsNullOrWhiteSpace(item.Origin) ? "applicant" : item.Origin),
            StringComparer.Ordinal);
        var decision = DraftRules.Resolve(batch.Proposals, states, selected, replace, acceptAllSafe);
        var release = await ReleaseAsync(row.ReleaseHash, ct) ?? throw new InvalidOperationException("The pinned catalogue is missing.");
        var answers = rows.ToDictionary(item => item.Key, item => item.Value, StringComparer.Ordinal);
        var visible = CatalogueRules.Compose(
            release,
            ApplicationRules.ActiveRefs(row.ApplicationsJson, row.Program),
            answers,
            await DocKeys(caseId, ct),
            DateOnly.FromDateTime(DateTime.UtcNow),
            await Represents(ct),
            row.FamilyForm).Questions.Select(item => item.Key).ToHashSet(StringComparer.Ordinal);
        var written = 0;
        var savedKeys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var proposal in decision.Saved)
        {
            if (!visible.Contains(proposal.Key))
                continue;
            var value = proposal.Key == HistoryRules.Key
                ? HistoryRules.MergePrevious(rows.FirstOrDefault(item => item.Key == proposal.Key)?.Value, proposal.Value)
                : proposal.Value;
            var current = rows.FirstOrDefault(item => item.Key == proposal.Key);
            if (current is null)
            {
                current = new AnswerRecord
                {
                    Id = Guid.NewGuid(),
                    CaseId = caseId,
                    Key = proposal.Key,
                    Value = value,
                    Origin = "document",
                    Confirmed = true,
                    UpdatedAt = DateTimeOffset.UtcNow
                };
                _db.Answers.Add(current);
                rows.Add(current);
            }
            else
            {
                current.Value = value;
                current.Origin = "document";
                current.Confirmed = true;
                current.UpdatedAt = DateTimeOffset.UtcNow;
            }

            savedKeys.Add(proposal.Key);
            written++;
        }

        var remaining = batch.Proposals.Where(item => !savedKeys.Contains(item.Key)).ToArray();
        if (remaining.Length == 0)
            draft.Status = "accepted";
        else
            draft.Json = DraftRules.Pack(batch with { Proposals = remaining });
        row.UpdatedAt = DateTimeOffset.UtcNow;
        await LogAsync(caseId, "accept:" + documentKey, ct);
        await _db.SaveChangesAsync(ct);
        if (written == 0 && decision.Blocked.Count > 0)
            return "Those answers are already confirmed. Tick Replace to change them. Nothing else was saved.";
        if (written == 0)
            return "Nothing was saved. Low confidence lines stay blank unless you select them.";
        return decision.Blocked.Count > 0
            ? "Saved " + written + " from the document. Confirmed answers were left as they were. This is a draft you accepted, not a verified record."
            : "Saved " + written + " from the document. This is a draft you accepted, not a verified record.";
    }

    public async Task<string> DiscardDraftAsync(Guid caseId, string documentKey, CancellationToken ct = default)
    {
        var row = await EditableCase(caseId, ct);
        if (row is null)
            return "This file cannot take answers right now.";
        var draft = await _db.Drafts.FirstOrDefaultAsync(item => item.CaseId == caseId && item.DocumentKey == documentKey && item.Status == "open", ct);
        if (draft is null)
            return "There is no draft to discard.";
        draft.Status = "discarded";
        await LogAsync(caseId, "discard:" + documentKey, ct);
        await _db.SaveChangesAsync(ct);
        return "Discarded. Nothing was written to the file.";
    }

    public async Task<string> ExtractAsync(Guid caseId, string requirementKey, CancellationToken ct = default)
    {
        Require(FirmRole.Professional, FirmRole.FirmAdmin, FirmRole.Assistant);
        if (!DraftRules.Reads(requirementKey))
            return "That document does not draft answers.";
        var row = await FindCase(caseId, ct);
        if (row is null)
            return "That file was not found.";
        var doc = await _db.Documents.FirstOrDefaultAsync(item => item.CaseId == caseId && item.RequirementKey == requirementKey, ct);
        if (doc is null)
            return "Upload that document before running extraction.";
        var bytes = await _blobs.ReadAsync(doc.BlobName, ct);
        if (bytes is null || bytes.Length == 0)
            return "That file could not be read. Fields were left blank.";
        await StoreDraftAsync(row, requirementKey, doc.DisplayName, bytes, ct);
        await LogAsync(caseId, "extract:" + requirementKey, ct);
        await _db.SaveChangesAsync(ct);
        return "Extraction ran again. Nothing is saved until the applicant accepts it.";
    }

    public async Task<string> ClearDraftsAsync(Guid caseId, CancellationToken ct = default)
    {
        Require(FirmRole.Professional, FirmRole.FirmAdmin, FirmRole.Assistant);
        var row = await FindCase(caseId, ct);
        if (row is null)
            return "That file was not found.";
        var open = await _db.Drafts.Where(item => item.CaseId == caseId && item.Status == "open").ToListAsync(ct);
        foreach (var item in open)
            item.Status = "cleared";
        await LogAsync(caseId, "clear-drafts", ct);
        await _db.SaveChangesAsync(ct);
        return open.Count == 0
            ? "There were no open suggestions."
            : "Open suggestions were cleared. Saved answers were left as they are.";
    }

    public async Task<Uri?> DownloadAsync(Guid caseId, Guid documentId, CancellationToken ct = default)
    {
        RequireMember();
        var row = await FindCase(caseId, ct);
        if (row is null)
            return null;
        var doc = await _db.Documents.FirstOrDefaultAsync(item => item.Id == documentId && item.CaseId == caseId, ct);
        if (doc is null)
            return null;
        await LogAsync(caseId, "download", ct);
        await _db.SaveChangesAsync(ct);
        return await _blobs.ReadLinkAsync(doc.BlobName, TimeSpan.FromMinutes(5), ct);
    }

    public async Task<Uri?> DownloadVersionAsync(Guid caseId, Guid versionId, CancellationToken ct = default)
    {
        RequireMember();
        var row = await FindCase(caseId, ct);
        if (row is null)
            return null;
        var version = await _db.DocumentVersions.FirstOrDefaultAsync(item => item.Id == versionId && item.CaseId == caseId, ct);
        if (version is null)
            return null;
        if (_tenant.Role == FirmRole.Applicant && !version.IsCurrent)
            return null;
        await LogAsync(caseId, "download", ct);
        await _db.SaveChangesAsync(ct);
        return await _blobs.ReadLinkAsync(version.BlobName, TimeSpan.FromMinutes(5), ct);
    }

    public async Task<string?> SetDocumentLockAsync(Guid caseId, string requirementKey, bool locked, CancellationToken ct = default)
    {
        Require(FirmRole.Professional, FirmRole.FirmAdmin);
        var row = await FindCase(caseId, ct);
        if (row is null)
            return "That file was not found.";
        var doc = await _db.Documents.FirstOrDefaultAsync(item => item.CaseId == caseId && item.RequirementKey == requirementKey, ct);
        if (doc is null)
            return "Upload a file before locking it.";
        if (doc.Locked == locked)
            return null;
        doc.Locked = locked;
        row.UpdatedAt = DateTimeOffset.UtcNow;
        await LogAsync(caseId, (locked ? "lock-document:" : "reopen-document:") + requirementKey, ct);
        await _db.SaveChangesAsync(ct);
        return null;
    }

    public async Task<string?> MessageAsync(Guid caseId, string body, CancellationToken ct = default)
    {
        RequireMember();
        var row = await FindCase(caseId, ct);
        if (row is null || row.ErasedAt is not null)
            return "That file was not found.";
        if (string.IsNullOrWhiteSpace(body))
            return "Write a message.";
        var user = await _users.FindByIdAsync(_tenant.UserId!.Value.ToString());
        _db.Messages.Add(new MessageRecord
        {
            Id = Guid.NewGuid(),
            CaseId = caseId,
            AuthorUserId = _tenant.UserId!.Value,
            AuthorName = user?.DisplayName ?? "Member",
            Body = body.Trim()[..Math.Min(body.Trim().Length, 2000)],
            CreatedAt = DateTimeOffset.UtcNow
        });
        await _db.SaveChangesAsync(ct);
        return null;
    }

    public async Task<string?> AcceptAsync(Guid caseId, CancellationToken ct = default)
    {
        Require(FirmRole.Professional, FirmRole.FirmAdmin);
        var row = await FindCase(caseId, ct);
        if (row is null)
            return "That file was not found.";
        var admission = CaseRules.Admit(row.Phase, _tenant.Role!.Value, Commands.Accept);
        if (admission is Admission.Deny deny)
            return deny.Reason;
        row.Phase = CaseRules.Next(admission, row.Phase);
        row.UpdatedAt = DateTimeOffset.UtcNow;
        await LogAsync(caseId, "accept", ct);
        await _db.SaveChangesAsync(ct);
        return null;
    }

    public async Task<string?> WithdrawAsync(Guid caseId, CancellationToken ct = default)
    {
        Require(FirmRole.Applicant, FirmRole.Professional, FirmRole.FirmAdmin);
        var row = await FindCase(caseId, ct);
        if (row is null)
            return "That file was not found.";
        var admission = CaseRules.Admit(row.Phase, _tenant.Role!.Value, Commands.Withdraw);
        if (admission is Admission.Deny deny)
            return deny.Reason;
        row.Phase = CaseRules.Next(admission, row.Phase);
        row.UpdatedAt = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(ct);
        return null;
    }

    public async Task<string?> EraseAsync(Guid caseId, CancellationToken ct = default)
    {
        Require(FirmRole.FirmAdmin);
        var row = await FindCase(caseId, ct);
        if (row is null)
            return "That file was not found.";
        if (row.Phase is not (CasePhase.Accepted or CasePhase.Withdrawn))
            return "Erase a file after it is accepted or withdrawn.";
        var docs = await _db.Documents.Where(doc => doc.CaseId == caseId).ToListAsync(ct);
        var versions = await _db.DocumentVersions.Where(item => item.CaseId == caseId).ToListAsync(ct);
        var removed = new HashSet<string>(StringComparer.Ordinal);
        foreach (var version in versions)
        {
            if (removed.Add(version.BlobName))
                await _blobs.DeleteAsync(version.BlobName, ct);
        }
        foreach (var doc in docs)
        {
            if (removed.Add(doc.BlobName))
                await _blobs.DeleteAsync(doc.BlobName, ct);
        }
        _db.DocumentVersions.RemoveRange(versions);
        _db.Documents.RemoveRange(docs);
        _db.Answers.RemoveRange(await _db.Answers.Where(a => a.CaseId == caseId).ToListAsync(ct));
        _db.Messages.RemoveRange(await _db.Messages.Where(m => m.CaseId == caseId).ToListAsync(ct));
        _db.ChangeRequests.RemoveRange(await _db.ChangeRequests.Where(c => c.CaseId == caseId).ToListAsync(ct));
        _db.AiRuns.RemoveRange(await _db.AiRuns.Where(a => a.CaseId == caseId).ToListAsync(ct));
        row.ApplicantName = "Erased";
        row.ApplicantEmail = "";
        row.ErasedAt = DateTimeOffset.UtcNow;
        row.UpdatedAt = row.ErasedAt.Value;
        await LogAsync(caseId, "erase", ct);
        await _db.SaveChangesAsync(ct);
        return null;
    }

    public Task<(string? Error, string? Token)> InviteAsync(string email, string program, string familyForm, CancellationToken ct = default)
    {
        var code = program == "study" ? "study_permit" : program == "visitor" ? "visitor_trv" : program;
        return InviteAsync(email, new[] { code }, familyForm, true, ct);
    }

    public async Task<(string? Error, string? Token)> InviteAsync(string email, IReadOnlyList<string> codes, string familyForm, bool acknowledgeWarnings, CancellationToken ct = default)
    {
        Require(FirmRole.Professional, FirmRole.FirmAdmin);
        if (Suspended())
            return ("This firm is suspended.", null);
        var chosen = (codes ?? Array.Empty<string>()).Where(code => !string.IsNullOrWhiteSpace(code)).Distinct(StringComparer.Ordinal).ToArray();
        if (chosen.Length == 0)
            return ("Tick at least one application.", null);
        if (chosen.Any(code => ApplicationRules.Find(code) is null))
            return ("One of those applications is not in this catalogue.", null);
        if (chosen.Contains("exploratory_pr") && chosen.Length > 1)
            return ("Best PR pathway is sent on its own. Clear the other applications first.", null);
        var hits = CompatibilityRules.Evaluate(chosen);
        if (hits.Any(hit => hit.Severity == CompatibilityRules.Block))
            return (hits.First(hit => hit.Severity == CompatibilityRules.Block).Message, null);
        if (hits.Any(hit => hit.Severity == CompatibilityRules.Warn) && !acknowledgeWarnings)
            return ("Read the warning and confirm it before creating the link.", null);
        var form = FamilyForms.NormalizeOrNull(familyForm);
        if (form is null)
            return ("Choose IMM 5645 or IMM 5707 for the family information form.", null);
        if (string.IsNullOrWhiteSpace(email) || !email.Contains('@'))
            return ("Enter an email address.", null);
        var apps = chosen.Select(code => new CaseApp(code, ApplicationRules.Active, DateTimeOffset.UtcNow)).ToArray();
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
        _db.Invites.Add(new InviteRecord
        {
            Id = Guid.NewGuid(),
            Email = email.Trim(),
            Token = token,
            Program = ApplicationRules.PrimaryProgram(apps, chosen[0]),
            FamilyForm = form,
            CaseMode = ApplicationRules.ModeOf(apps),
            ApplicationsJson = ApplicationRules.Write(apps),
            ExpiresAt = DateTimeOffset.UtcNow.AddDays(14)
        });
        await _db.SaveChangesAsync(ct);
        return (null, token);
    }

    public async Task<InvitePreview> PreviewInviteAsync(IReadOnlyList<string> codes, string familyForm, CancellationToken ct = default)
    {
        Require(FirmRole.Professional, FirmRole.FirmAdmin);
        var chosen = (codes ?? Array.Empty<string>()).Where(code => ApplicationRules.Find(code) is not null).Distinct(StringComparer.Ordinal).ToArray();
        var release = await _db.Releases.OrderByDescending(item => item.PublishedAt).FirstAsync(ct);
        var body = ReleaseCodec.Parse(release.Json);
        return InvitePreview.Build(body, chosen, familyForm, DateOnly.FromDateTime(DateTime.UtcNow));
    }

    public async Task<(string? Error, Guid? CaseId, Guid? UserId)> AcceptInviteAsync(string token, string displayName, string password, bool consent, CancellationToken ct = default)
    {
        if (!_tenant.TenantId.HasValue)
            return ("Open the link from the firm.", null, null);
        if (!consent)
            return ("Consent is required before a file can be started.", null, null);
        var invite = await _db.Invites.FirstOrDefaultAsync(item => item.Token == token && item.TenantId == _tenant.TenantId.Value, ct);
        if (invite is null || invite.AcceptedAt is not null || invite.ExpiresAt < DateTimeOffset.UtcNow)
            return ("This invite is no longer valid.", null, null);
        var created = await CreateApplicantAsync(invite.Email, displayName, password, ct);
        if (created.Error is not null)
            return (created.Error, null, null);
        _tenant.BindForQuery(_tenant.TenantId.Value, true, FirmRole.Applicant, created.UserId);
        var caseId = await OpenCaseAsync(created.UserId!.Value, invite.Email, displayName, invite.Program, invite.FamilyForm, invite.CaseMode, invite.ApplicationsJson, ct);
        invite.AcceptedAt = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(ct);
        return (null, caseId, created.UserId);
    }

    public async Task<(string? Error, Guid? CaseId, Guid? UserId)> StartAsync(string email, string displayName, string password, string program, bool consent, CancellationToken ct = default)
    {
        if (!_tenant.TenantId.HasValue)
            return ("Choose a firm first.", null, null);
        if (Suspended())
            return ("This firm is not taking new files.", null, null);
        if (!consent)
            return ("Consent is required before a file can be started.", null, null);
        if (program is not ("visitor" or "study"))
            return ("Choose a visitor visa or a study permit.", null, null);
        var created = await CreateApplicantAsync(email, displayName, password, ct);
        if (created.Error is not null)
            return (created.Error, null, null);
        _tenant.BindForQuery(_tenant.TenantId!.Value, true, FirmRole.Applicant, created.UserId);
        var caseId = await OpenCaseAsync(created.UserId!.Value, email.Trim(), displayName.Trim(), program, FamilyForms.Standard, ct: ct);
        await _db.SaveChangesAsync(ct);
        return (null, caseId, created.UserId);
    }

    public async Task<PacketRebuild?> RebuildPacketAsync(Guid caseId, CancellationToken ct = default)
    {
        var row = await _db.Cases.IgnoreQueryFilters().FirstOrDefaultAsync(item => item.Id == caseId, ct);
        if (row is null)
            return null;
        _tenant.BindForQuery(row.TenantId, true, FirmRole.Professional);
        var file = await BuildFile(row, ct);
        return new PacketRebuild(Packet(row, file), _tenant.AiReviewEnabled);
    }

    public async Task<string?> SetFamilyFormAsync(Guid caseId, string familyForm, CancellationToken ct = default)
    {
        Require(FirmRole.Professional, FirmRole.FirmAdmin);
        var code = FamilyForms.NormalizeOrNull(familyForm);
        if (code is null)
            return "Choose IMM 5645 or IMM 5707.";
        var row = await FindCase(caseId, ct);
        if (row is null)
            return "That file was not found.";
        if (row.FamilyForm == code)
            return null;
        row.FamilyForm = code;
        row.UpdatedAt = DateTimeOffset.UtcNow;
        await LogAsync(caseId, "family-form:" + code, ct);
        await _db.SaveChangesAsync(ct);
        return null;
    }

    public async Task<string?> SetApplicationStatusAsync(Guid caseId, string code, string status, CancellationToken ct = default)
    {
        Require(FirmRole.Professional, FirmRole.FirmAdmin);
        if (status is not (ApplicationRules.Active or ApplicationRules.Narrowed))
            return "Choose narrow or restore.";
        if (ApplicationRules.Find(code) is null)
            return "That application is not on this catalogue.";
        var row = await FindCase(caseId, ct);
        if (row is null)
            return "That file was not found.";
        var apps = ApplicationRules.Read(row.ApplicationsJson);
        if (apps.Count == 0)
            apps = ApplicationRules.FromProgram(row.Program);
        if (apps.All(app => app.Code != code))
            return "That application is not on this file.";
        var next = ApplicationRules.WithStatus(apps, code, status);
        if (!next.Any(app => app.Status == ApplicationRules.Active))
            return "Leave at least one application active.";
        row.ApplicationsJson = ApplicationRules.Write(next);
        row.Program = ApplicationRules.PrimaryProgram(next, row.Program);
        row.CaseMode = ApplicationRules.ModeOf(next);
        row.UpdatedAt = DateTimeOffset.UtcNow;
        await LogAsync(caseId, (status == ApplicationRules.Narrowed ? "narrow:" : "restore:") + code, ct);
        await _db.SaveChangesAsync(ct);
        return null;
    }

    public async Task<string?> ConvertExploratoryAsync(Guid caseId, IReadOnlyList<string> codes, CancellationToken ct = default)
    {
        Require(FirmRole.Professional, FirmRole.FirmAdmin);
        var row = await FindCase(caseId, ct);
        if (row is null)
            return "That file was not found.";
        if (!ApplicationRules.IsExploratory(row.CaseMode, row.ApplicationsJson))
            return "Only a Best PR pathway file can be converted.";
        var chosen = (codes ?? Array.Empty<string>()).Where(code => !string.IsNullOrWhiteSpace(code)).Distinct(StringComparer.Ordinal).ToArray();
        if (chosen.Length == 0 || chosen.Contains("exploratory_pr"))
            return "Pick one or more concrete applications.";
        if (chosen.Any(code => ApplicationRules.Find(code) is null || ApplicationRules.Find(code)!.Exploratory))
            return "One of those applications is not available.";
        var hits = CompatibilityRules.Evaluate(chosen);
        if (hits.Any(hit => hit.Severity == CompatibilityRules.Block))
            return hits.First(hit => hit.Severity == CompatibilityRules.Block).Message;
        var apps = chosen.Select(code => new CaseApp(code, ApplicationRules.Active, DateTimeOffset.UtcNow)).ToArray();
        row.ApplicationsJson = ApplicationRules.Write(apps);
        row.Program = ApplicationRules.PrimaryProgram(apps, row.Program);
        row.CaseMode = ApplicationRules.Targeted;
        row.UpdatedAt = DateTimeOffset.UtcNow;
        await LogAsync(caseId, "convert:" + string.Join(",", chosen), ct);
        await _db.SaveChangesAsync(ct);
        return null;
    }

    private async Task<Guid> OpenCaseAsync(Guid userId, string email, string name, string program, string familyForm, string? mode = null, string? applicationsJson = null, CancellationToken ct = default)
    {
        var release = await _db.Releases.OrderByDescending(item => item.PublishedAt).FirstAsync(ct);
        var id = Guid.NewGuid();
        var apps = string.IsNullOrWhiteSpace(applicationsJson) || applicationsJson.Trim() == "[]"
            ? ApplicationRules.FromProgram(program)
            : ApplicationRules.Read(applicationsJson);
        _db.Memberships.Add(new MembershipRecord
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            Role = FirmRole.Applicant
        });
        _db.Cases.Add(new CaseRecord
        {
            Id = id,
            Program = ApplicationRules.PrimaryProgram(apps, program),
            FamilyForm = FamilyForms.Normalize(familyForm),
            CaseMode = string.IsNullOrWhiteSpace(mode) ? ApplicationRules.ModeOf(apps) : mode,
            ApplicationsJson = ApplicationRules.Write(apps),
            ReleaseHash = release.Hash,
            Phase = CasePhase.Draft,
            ApplicantUserId = userId,
            ApplicantEmail = email,
            ApplicantName = name.Trim(),
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        });
        _db.Consents.Add(new ConsentRecord
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            Purpose = "intake",
            PolicyVersion = _tenant.PolicyVersion,
            At = DateTimeOffset.UtcNow
        });
        return id;
    }

    private async Task<(string? Error, Guid? UserId)> CreateApplicantAsync(string email, string displayName, string password, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(displayName))
            return ("Enter your name.", null);
        var existing = await _users.FindByEmailAsync(email.Trim());
        if (existing is not null)
            return ("That email already has an account. Sign in instead.", null);
        var user = new AppUser
        {
            Id = Guid.NewGuid(),
            UserName = email.Trim(),
            Email = email.Trim(),
            DisplayName = displayName.Trim(),
            EmailConfirmed = true
        };
        var result = await _users.CreateAsync(user, password);
        if (!result.Succeeded)
            return (string.Join(" ", result.Errors.Select(error => error.Description)), null);
        return (null, user.Id);
    }

    private async Task StoreDraftAsync(CaseRecord row, string requirementKey, string documentName, byte[] content, CancellationToken ct)
    {
        var batch = DraftRules.Read(requirementKey, documentName, DraftRules.TextOf(content));
        var release = await ReleaseAsync(row.ReleaseHash, ct);
        if (release is not null)
        {
            var keys = CatalogueRules.Compose(
                release,
                ApplicationRules.ActiveRefs(row.ApplicationsJson, row.Program),
                await AnswerMap(row.Id, ct),
                await DocKeys(row.Id, ct),
                DateOnly.FromDateTime(DateTime.UtcNow),
                await Represents(ct),
                row.FamilyForm).Questions.Select(item => item.Key).ToHashSet(StringComparer.Ordinal);
            batch = DraftRules.ForCase(batch, keys);
        }

        var open = await _db.Drafts.Where(item => item.CaseId == row.Id && item.DocumentKey == requirementKey && item.Status == "open").ToListAsync(ct);
        foreach (var item in open)
            item.Status = "superseded";
        _db.Drafts.Add(new DraftRecord
        {
            Id = Guid.NewGuid(),
            CaseId = row.Id,
            DocumentKey = requirementKey,
            Status = "open",
            Json = DraftRules.Pack(batch),
            CreatedAt = DateTimeOffset.UtcNow
        });
        await _db.SaveChangesAsync(ct);
    }

    private async Task WriteAnswers(CaseRecord row, IReadOnlyDictionary<string, string> posted, CancellationToken ct)
    {
        var release = await ReleaseAsync(row.ReleaseHash, ct) ?? throw new InvalidOperationException("The pinned catalogue is missing.");
        var answers = await AnswerMap(row.Id, ct);
        var map = new Dictionary<string, string>(answers, StringComparer.Ordinal);
        var known = release.Questions.Select(q => q.Key).ToHashSet(StringComparer.Ordinal);
        foreach (var pair in posted)
        {
            if (pair.Key == FamilyForms.Key)
                continue;
            if (known.Contains(pair.Key))
                map[pair.Key] = pair.Value.Trim();
        }
        var visible = CatalogueRules.Compose(
            release, row.Program, map, await DocKeys(row.Id, ct), DateOnly.FromDateTime(DateTime.UtcNow), await Represents(ct), row.FamilyForm)
            .Questions.Select(q => q.Key).ToHashSet(StringComparer.Ordinal);
        var rows = await _db.Answers.Where(a => a.CaseId == row.Id).ToListAsync(ct);
        foreach (var key in visible)
        {
            if (!posted.ContainsKey(key))
                continue;
            var value = key == HistoryRules.Key
                ? HistoryRules.MergePrevious(rows.FirstOrDefault(item => item.Key == key)?.Value, posted[key])
                : posted[key].Trim();
            var current = rows.FirstOrDefault(item => item.Key == key);
            if (current is null)
            {
                if (value.Length == 0)
                    continue;
                _db.Answers.Add(new AnswerRecord
                {
                    Id = Guid.NewGuid(),
                    CaseId = row.Id,
                    Key = key,
                    Value = value,
                    Origin = "applicant",
                    Confirmed = true,
                    UpdatedAt = DateTimeOffset.UtcNow
                });
            }
            else
            {
                current.Value = value;
                current.Origin = "applicant";
                current.Confirmed = true;
                current.UpdatedAt = DateTimeOffset.UtcNow;
            }
        }
    }

    private async Task<CaseFile> BuildFile(CaseRecord row, CancellationToken ct)
    {
        var release = await ReleaseAsync(row.ReleaseHash, ct) ?? throw new InvalidOperationException("The pinned catalogue is missing.");
        var answers = await AnswerMap(row.Id, ct);
        var docs = await DocKeys(row.Id, ct);
        var stored = await _db.Documents.AsNoTracking().Where(d => d.CaseId == row.Id).ToListAsync(ct);
        var versions = await _db.DocumentVersions.AsNoTracking().Where(v => v.CaseId == row.Id).OrderByDescending(v => v.UploadedAt).ToListAsync(ct);
        var represented = await Represents(ct);
        var representative = await RepresentativeMap(ct);
        var day = DateOnly.FromDateTime(DateTime.UtcNow);
        var refs = ApplicationRules.ActiveRefs(row.ApplicationsJson, row.Program);
        var programs = refs.Select(item => item.Program).Distinct(StringComparer.Ordinal).ToArray();
        var interview = CatalogueRules.Compose(release, refs, answers, docs, day, represented, row.FamilyForm);
        var changes = await _db.ChangeRequests.Where(item => item.CaseId == row.Id).OrderBy(item => item.CreatedAt).ToListAsync(ct);
        var messages = await _db.Messages.Where(item => item.CaseId == row.Id).OrderBy(item => item.CreatedAt).ToListAsync(ct);
        var runs = await _db.AiRuns.Where(item => item.CaseId == row.Id).OrderByDescending(item => item.CreatedAt).Take(1).ToListAsync(ct);
        var (suggestions, reviewerGist) = runs.Count == 0
            ? (Array.Empty<Suggestion>(), (ClientGist?)null)
            : ReadRun(runs[0].OutputJson);
        var missingKeys = CatalogueRules.Missing(interview);
        if (reviewerGist is not null)
            reviewerGist = GistRules.KeepGrounded(reviewerGist, answers, day, missingKeys, suggestions, row.Program, row.Phase.ToString());
        var required = interview.Questions.Where(q => q.Required).ToList();
        var requiredDocs = interview.Documents.Where(d => d.Required).ToList();
        var filled = required.Count(q => !string.IsNullOrWhiteSpace(q.Value)) + requiredDocs.Count(d => d.Uploaded);
        var role = _tenant.Role;
        var phase = row.Phase;
        var forms = FormRules.Progress(release, programs, answers, representative, represented, day, row.FamilyForm);
        var staff = role is FirmRole.Professional or FirmRole.FirmAdmin or FirmRole.Assistant;
        var answerRows = await _db.Answers.AsNoTracking().Where(item => item.CaseId == row.Id).ToListAsync(ct);
        var origins = answerRows.ToDictionary(item => item.Key, item => string.IsNullOrWhiteSpace(item.Origin) ? "applicant" : item.Origin, StringComparer.Ordinal);
        var answerStates = answerRows.ToDictionary(
            item => item.Key,
            item => new DraftRules.AnswerState(item.Value, item.Confirmed, string.IsNullOrWhiteSpace(item.Origin) ? "applicant" : item.Origin),
            StringComparer.Ordinal);
        var draftRows = await _db.Drafts.AsNoTracking().Where(item => item.CaseId == row.Id && item.Status == "open").OrderBy(item => item.CreatedAt).ToListAsync(ct);
        var openDrafts = draftRows.Select(item => DraftRules.Unpack(item.Json)).Where(item => item is not null).Select(item => item!).ToArray();
        var applications = ApplicationRules.Read(row.ApplicationsJson);
        if (applications.Count == 0)
            applications = ApplicationRules.FromProgram(row.Program);
        return new CaseFile(
            row.Id,
            row.Program,
            phase.ToString(),
            row.ApplicantName,
            row.ApplicantEmail,
            row.ReleaseHash,
            interview.Provisional,
            interview.Disclaimer,
            filled,
            required.Count + requiredDocs.Count,
            _tenant.AiReviewEnabled,
            row.ErasedAt is null && phase is CasePhase.Draft or CasePhase.ChangesRequested,
            _tenant.AiReviewEnabled && role is FirmRole.Professional or FirmRole.FirmAdmin or FirmRole.Assistant,
            role is FirmRole.Professional or FirmRole.FirmAdmin && phase == CasePhase.Submitted,
            role is FirmRole.Professional or FirmRole.FirmAdmin && phase == CasePhase.Submitted,
            role == FirmRole.FirmAdmin && phase is CasePhase.Accepted or CasePhase.Withdrawn && row.ErasedAt is null,
            interview.Questions,
            interview.Documents,
            stored.Select(doc => new StoredDoc(doc.Id, doc.RequirementKey, doc.DisplayName, doc.Locked)).ToArray(),
            versions.Select(item => new DocumentCopy(item.Id, item.RequirementKey, item.DisplayName, item.Size, item.UploadedByName, item.UploadedAt, item.IsCurrent)).ToArray(),
            changes.Select(item => new ChangeItem(item.Id, item.TargetKey, item.Note, item.Status, item.Response)).ToArray(),
            messages.Select(item => new MessageItem(item.AuthorName, item.Body, item.CreatedAt, item.AuthorUserId == _tenant.UserId)).ToArray(),
            suggestions,
            GistRules.FromAnswers(row.Program, answers, day, phase.ToString(), missingKeys, suggestions, BriefingVoice.Template, _tenant.AiReviewEnabled),
            reviewerGist,
            forms,
            FamilyForms.Normalize(row.FamilyForm),
            role is FirmRole.Professional or FirmRole.FirmAdmin,
            role is FirmRole.Professional or FirmRole.FirmAdmin,
            BoardRules.Build(
                interview.Questions,
                interview.Documents,
                stored.Select(doc => new StoredName(doc.RequirementKey, doc.DisplayName)).ToArray(),
                forms,
                suggestions,
                representative,
                _tenant.AiReviewEnabled,
                phase.ToString(),
                filled,
                required.Count + requiredDocs.Count),
            string.IsNullOrWhiteSpace(row.CaseMode) ? ApplicationRules.Targeted : row.CaseMode,
            applications,
            staff ? CrsRules.Score(answers, day) : null,
            staff && ApplicationRules.IsExploratory(row.CaseMode, row.ApplicationsJson) ? PathwayRules.Assess(answers) : null,
            origins,
            openDrafts,
            answerStates);
    }

    public async Task<IReadOnlyList<FieldPlan>?> PlansAsync(Guid caseId, CancellationToken ct = default)
    {
        Require(FirmRole.Professional, FirmRole.FirmAdmin, FirmRole.Assistant);
        var row = await FindCase(caseId, ct);
        if (row is null)
            return null;
        var release = await ReleaseAsync(row.ReleaseHash, ct);
        if (release is null)
            return null;
        var day = DateOnly.FromDateTime(DateTime.UtcNow);
        var answers = await AnswerMap(caseId, ct);
        var representative = await RepresentativeMap(ct);
        var represented = await Represents(ct);
        var programs = ApplicationRules.ActiveRefs(row.ApplicationsJson, row.Program).Select(item => item.Program).Distinct(StringComparer.Ordinal).ToArray();
        var plans = new List<FieldPlan>();
        foreach (var form in FormRules.Progress(release, programs, answers, representative, represented, day, row.FamilyForm))
        {
            var plan = FormRules.Plan(release, programs, form.Code, answers, representative, represented, day, row.FamilyForm);
            if (plan is not null)
                plans.Add(plan);
        }

        await LogAsync(caseId, "field-plan", ct);
        await _db.SaveChangesAsync(ct);
        return plans;
    }

    private async Task<Dictionary<string, string>> RepresentativeMap(CancellationToken ct)
    {
        var tenant = await _db.Tenants.AsNoTracking().FirstAsync(item => item.Id == _tenant.TenantId, ct);
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        void put(string key, string? value)
        {
            if (!string.IsNullOrWhiteSpace(value))
                map[key] = value.Trim();
        }

        put("representative.name", tenant.RepName);
        put("representative.membership_id", tenant.RepMembershipId);
        put("representative.body", tenant.RepBody);
        put("representative.email", tenant.RepEmail);
        put("representative.phone", tenant.RepPhone);
        put("representative.fee", tenant.RepFee);
        return map;
    }

    private async Task<bool> Represents(CancellationToken ct)
    {
        var tenant = await _db.Tenants.AsNoTracking().FirstAsync(item => item.Id == _tenant.TenantId, ct);
        return tenant.RepresentsApplicants;
    }

    private (Suggestion[] Suggestions, ClientGist? Gist) ReadRun(string json)
    {
        if (json.TrimStart().StartsWith('['))
            return (JsonSerializer.Deserialize<Suggestion[]>(json, JsonOptions) ?? Array.Empty<Suggestion>(), null);
        var log = JsonSerializer.Deserialize<ReviewLog>(json, JsonOptions);
        return (log?.Suggestions ?? Array.Empty<Suggestion>(), log?.Gist);
    }

    private sealed class ReviewLog
    {
        public Suggestion[]? Suggestions { get; set; }
        public ClientGist? Gist { get; set; }
    }

    private static ReviewPacket Packet(CaseRecord row, CaseFile file)
    {
        return new ReviewPacket(
            row.Id.ToString(),
            row.Program,
            row.ReleaseHash,
            DateTimeOffset.UtcNow,
            file.Questions.Select(q => new PacketQuestion(q.Key, q.Required, q.Value)).ToArray(),
            file.Documents.Select(d => new PacketDocument(d.Key, d.Required, d.Uploaded)).ToArray(),
            row.Phase.ToString());
    }

    private async Task<IReadOnlyList<CaseCard>> CardsAsync(Guid? applicantId, CancellationToken ct)
    {
        var query = _db.Cases.AsNoTracking().Where(item => item.ErasedAt == null);
        if (applicantId is Guid id)
            query = query.Where(item => item.ApplicantUserId == id);
        var cases = await query.OrderByDescending(item => item.UpdatedAt).ToListAsync(ct);
        var cards = new List<CaseCard>();
        foreach (var row in cases)
        {
            var file = await BuildFile(row, ct);
            var missing = CatalogueRules.Missing(new Interview(row.Program, file.Provisional, file.Disclaimer, file.Questions, file.Documents)).Count;
            var top = file.Suggestions.Select(s => s.Severity).Cast<Severity?>().OrderByDescending(s => s).FirstOrDefault();
            cards.Add(new CaseCard(row.Id, ApplicationRules.Summary(file.Applications, row.Program), row.Phase.ToString(), row.ApplicantName, missing, top?.ToString(), file.Changes.Count(c => c.Status == "Open")));
        }
        return cards;
    }

    private async Task<CaseRecord?> EditableCase(Guid caseId, CancellationToken ct)
    {
        Require(FirmRole.Applicant, FirmRole.Professional, FirmRole.Assistant, FirmRole.FirmAdmin);
        var row = await FindCase(caseId, ct);
        if (row is null || row.ErasedAt is not null)
            return null;
        var admission = CaseRules.Admit(row.Phase, _tenant.Role!.Value, Commands.Save);
        return admission is Admission.Deny ? null : row;
    }

    private async Task<CaseRecord?> FindCase(Guid caseId, CancellationToken ct)
    {
        var row = await _db.Cases.FirstOrDefaultAsync(item => item.Id == caseId, ct);
        if (row is null)
            return null;
        if (_tenant.Role == FirmRole.Applicant && row.ApplicantUserId != _tenant.UserId)
            return null;
        return row;
    }

    private async Task<Dictionary<string, string>> AnswerMap(Guid caseId, CancellationToken ct)
    {
        var rows = await _db.Answers.AsNoTracking().Where(a => a.CaseId == caseId).ToListAsync(ct);
        return rows.ToDictionary(a => a.Key, a => a.Value, StringComparer.Ordinal);
    }

    private async Task<HashSet<string>> DocKeys(Guid caseId, CancellationToken ct)
    {
        var keys = await _db.Documents.AsNoTracking().Where(d => d.CaseId == caseId).Select(d => d.RequirementKey).ToListAsync(ct);
        return keys.ToHashSet(StringComparer.Ordinal);
    }

    private async Task<ReleaseBody?> ReleaseAsync(string hash, CancellationToken ct)
    {
        var row = await _db.Releases.AsNoTracking().FirstOrDefaultAsync(item => item.Hash == hash, ct);
        return row is null ? null : ReleaseCodec.Parse(row.Json);
    }

    private async Task ClearDocumentFlagsAsync(Guid caseId, string key, CancellationToken ct)
    {
        var run = await _db.AiRuns.Where(item => item.CaseId == caseId).OrderByDescending(item => item.CreatedAt).FirstOrDefaultAsync(ct);
        if (run is null)
            return;
        var (suggestions, gist) = ReadRun(run.OutputJson);
        var cleared = DocumentRules.WithoutDocument(suggestions, key);
        if (cleared.Sum(item => item.Citations.Count) == suggestions.Sum(item => item.Citations.Count))
            return;
        run.OutputJson = JsonSerializer.Serialize(new ReviewLog { Suggestions = cleared.ToArray(), Gist = gist }, JsonOptions);
    }

    private async Task LogAsync(Guid caseId, string action, CancellationToken ct)
    {
        _db.AccessEvents.Add(new AccessEventRecord
        {
            Id = Guid.NewGuid(),
            ActorUserId = _tenant.UserId,
            CaseId = caseId,
            Action = action,
            At = DateTimeOffset.UtcNow
        });
        await Task.CompletedTask;
        ct.ThrowIfCancellationRequested();
    }

    private bool Suspended() => _tenant.SubscriptionStatus == "Suspended";

    private void RequireMember()
    {
        if (!_tenant.IsMember || _tenant.Role is null)
            throw new DeskDeniedException();
    }

    private void Require(params FirmRole[] roles)
    {
        RequireMember();
        if (!roles.Contains(_tenant.Role!.Value))
            throw new DeskDeniedException();
    }
}

public sealed record PacketRebuild(ReviewPacket Packet, bool AiEnabled);
