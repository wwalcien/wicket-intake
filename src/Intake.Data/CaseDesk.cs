using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Intake.Application.Products;
using Intake.Domain.Products;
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
    IReadOnlyDictionary<string, DraftRules.AnswerState>? AnswerStates = null,
    string? CarryNote = null);

public sealed record ReviewOutcome(bool Ran, string Message, IReadOnlyList<Suggestion> Suggestions);

public sealed record PackField(string Key, string Label, string? Value, string? PdfField);

public sealed record PackForm(string Code, string Title, IReadOnlyList<PackField> Fields);

public sealed record PackView(Guid Id, string ClientName, string Program, string Phase, bool CanEdit, IReadOnlyList<PackForm> Forms, string? CarryNote = null);

public sealed record FormPdf(string Code, byte[]? Bytes, string? Reason, bool Official);

public sealed class CaseDesk
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly AppDbContext _db;
    private readonly TenantContext _tenant;
    private readonly UserManager<AppUser> _users;
    private readonly IBlobStore _blobs;
    private readonly ICaseReviewer _reviewer;
    private readonly IEntitlementGate _gate;
    private readonly IDocumentVision _vision;

    public CaseDesk(AppDbContext db, TenantContext tenant, UserManager<AppUser> users, IBlobStore blobs, ICaseReviewer reviewer, IEntitlementGate gate, IDocumentVision vision)
    {
        _db = db;
        _tenant = tenant;
        _users = users;
        _blobs = blobs;
        _reviewer = reviewer;
        _gate = gate;
        _vision = vision;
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

    public async Task<IReadOnlyList<string>> SavePackAsync(Guid caseId, IReadOnlyDictionary<string, string> posted, CancellationToken ct = default)
    {
        Require(FirmRole.Professional, FirmRole.FirmAdmin, FirmRole.Assistant);
        var row = await FindCase(caseId, ct);
        if (row is null || row.ErasedAt is not null)
            return new[] { "This file cannot be edited." };
        if (row.Phase is not (CasePhase.Draft or CasePhase.ChangesRequested or CasePhase.Submitted))
            return new[] { "Answers on a form pack can be saved while the file is with the applicant, waiting on them, or ready for you." };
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
            return "Those answers are already confirmed. Tick Replace to change them. Nothing else was read in.";
        if (written == 0)
            return "Nothing was read into the form. Low confidence lines stay blank unless you select them.";
        return decision.Blocked.Count > 0
            ? "Read " + written + " answers into the form. Confirmed answers were left as they were. Check the fields and change anything that is wrong."
            : "Read " + written + " answers into the form. Check them and change anything that is wrong.";
    }

    public async Task<string> ReadIntoFieldsAsync(Guid caseId, string documentKey, CancellationToken ct = default)
    {
        var draft = await _db.Drafts.FirstOrDefaultAsync(item => item.CaseId == caseId && item.DocumentKey == documentKey && item.Status == "open", ct);
        if (draft is null)
            return "That file was saved. Nothing on it could be read into the form.";
        var batch = DraftRules.Unpack(draft.Json);
        if (batch is null || batch.Proposals.Count == 0)
            return string.IsNullOrWhiteSpace(batch?.Failure) ? DraftRules.BlankFile : batch.Failure;
        return await AcceptDraftAsync(caseId, documentKey, true, null, null, ct);
    }

    public async Task<string> RereadAsync(Guid caseId, string documentKey, CancellationToken ct = default)
    {
        if (Suspended())
            return "This firm is suspended. New answers are paused. Export is still available.";
        var row = await EditableCase(caseId, ct);
        if (row is null)
            return "This file cannot take answers right now.";
        if (!DraftRules.Reads(documentKey))
            return "That document does not draft answers.";
        var doc = await _db.Documents.FirstOrDefaultAsync(item => item.CaseId == caseId && item.RequirementKey == documentKey, ct);
        if (doc is null)
            return "Upload that document before reading it into the form.";
        var bytes = await _blobs.ReadAsync(doc.BlobName, ct);
        if (bytes is null || bytes.Length == 0)
            return "That file could not be read. Fields were left blank.";
        await StoreDraftAsync(row, documentKey, doc.DisplayName, bytes, ct);
        return await ReadIntoFieldsAsync(caseId, documentKey, ct);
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
        await PurgeCaseContentsAsync(caseId, ct);
        row.ApplicantName = "Erased";
        row.ApplicantEmail = "";
        row.ErasedAt = DateTimeOffset.UtcNow;
        row.UpdatedAt = row.ErasedAt.Value;
        await LogAsync(caseId, "erase", ct);
        await _db.SaveChangesAsync(ct);
        return null;
    }

    public async Task<string?> ArchiveAsync(Guid clientId, Guid caseId, CancellationToken ct = default)
    {
        Require(FirmRole.Professional, FirmRole.FirmAdmin);
        var row = await FindCase(caseId, ct);
        if (row is null || row.ErasedAt is not null)
            return "That file was not found.";
        if (row.ClientId != clientId)
            return "That file is not on this client.";
        await PurgeCaseContentsAsync(caseId, ct);
        row.ApplicantName = "Archived";
        row.ApplicantEmail = "";
        row.ErasedAt = DateTimeOffset.UtcNow;
        row.UpdatedAt = row.ErasedAt.Value;
        await LogAsync(caseId, "archive", ct);
        await _db.SaveChangesAsync(ct);
        return null;
    }

    private async Task PurgeCaseContentsAsync(Guid caseId, CancellationToken ct)
    {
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
        _db.Drafts.RemoveRange(await _db.Drafts.Where(item => item.CaseId == caseId).ToListAsync(ct));
        _db.Answers.RemoveRange(await _db.Answers.Where(a => a.CaseId == caseId).ToListAsync(ct));
        _db.Messages.RemoveRange(await _db.Messages.Where(m => m.CaseId == caseId).ToListAsync(ct));
        _db.ChangeRequests.RemoveRange(await _db.ChangeRequests.Where(c => c.CaseId == caseId).ToListAsync(ct));
        _db.AiRuns.RemoveRange(await _db.AiRuns.Where(a => a.CaseId == caseId).ToListAsync(ct));
    }

    public Task<(string? Error, string? Token)> InviteAsync(string email, string program, string familyForm, CancellationToken ct = default)
    {
        var code = program == "study" ? "study_permit" : program == "visitor" ? "visitor_trv" : program;
        return InviteAsync(email, new[] { code }, familyForm, true, ct);
    }

    public Task<(string? Error, string? Token)> InviteAsync(string email, IReadOnlyList<string> codes, string familyForm, bool acknowledgeWarnings, CancellationToken ct = default)
        => InviteAsync(email, codes, familyForm, acknowledgeWarnings, null, ct);

    public async Task<(string? Error, string? Token)> InviteAsync(string email, IReadOnlyList<string> codes, string familyForm, bool acknowledgeWarnings, Guid? clientId, CancellationToken ct = default)
    {
        Require(FirmRole.Professional, FirmRole.FirmAdmin);
        if (Suspended())
            return ("This firm is suspended.", null);
        if (!await _gate.IsEnabledAsync(ProductId.Intake, ct))
            return (EntitlementService.Missing(ProductId.Intake), null);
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
        Guid? linked = clientId;
        if (linked is Guid requested)
        {
            var client = await _db.Clients.FirstOrDefaultAsync(item => item.Id == requested, ct);
            if (client is null)
                return ("That client was not found.", null);
            if (string.IsNullOrWhiteSpace(client.Email) || !client.Email.Contains('@'))
                return ("Add an email on the client before sending an invite.", null);
            email = client.Email.Trim();
        }
        else if (string.IsNullOrWhiteSpace(email) || !email.Contains('@'))
        {
            return ("Enter an email address.", null);
        }
        else
        {
            email = email.Trim();
            linked = await AttachClientAsync(email, ct);
        }

        var apps = chosen.Select(code => new CaseApp(code, ApplicationRules.Active, DateTimeOffset.UtcNow)).ToArray();
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
        _db.Invites.Add(new InviteRecord
        {
            Id = Guid.NewGuid(),
            Email = email,
            Token = token,
            Program = ApplicationRules.PrimaryProgram(apps, chosen[0]),
            FamilyForm = form,
            CaseMode = ApplicationRules.ModeOf(apps),
            ApplicationsJson = ApplicationRules.Write(apps),
            ClientId = linked,
            ExpiresAt = DateTimeOffset.UtcNow.AddDays(14)
        });
        await _db.SaveChangesAsync(ct);
        return (null, token);
    }

    public async Task<bool> HasConfirmedAccountAsync(string email, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(email))
            return false;
        var user = await _users.FindByEmailAsync(email.Trim());
        return user is not null && user.EmailConfirmed;
    }

    public async Task<bool> HasOpenInviteAsync(string email, CancellationToken ct = default)
    {
        if (!_tenant.TenantId.HasValue || string.IsNullOrWhiteSpace(email))
            return false;
        var lowered = email.Trim().ToLowerInvariant();
        var now = DateTimeOffset.UtcNow;
        return await _db.Invites.AnyAsync(item =>
            item.TenantId == _tenant.TenantId.Value
            && item.AcceptedAt == null
            && item.ExpiresAt > now
            && item.Email.ToLower() == lowered, ct);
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
        var caseId = await OpenCaseAsync(created.UserId!.Value, invite.Email, displayName, invite.Program, invite.FamilyForm, invite.CaseMode, invite.ApplicationsJson, invite.ClientId, ct);
        if (invite.ClientId is Guid linked)
            await LinkClientAsync(linked, created.UserId!.Value, displayName, ct);
        invite.AcceptedAt = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(ct);
        return (null, caseId, created.UserId);
    }

    public async Task<(string? Error, string? Code)> BeginJoinAsync(string token, string password, bool consent, string? displayName = null, CancellationToken ct = default)
    {
        if (!_tenant.TenantId.HasValue)
            return ("Open the link from the firm.", null);
        if (!consent)
            return ("Consent is required before a file can be started.", null);
        var invite = await OpenInviteAsync(token, ct);
        if (invite is null)
            return ("This invite is no longer valid.", null);
        AllowFirmWrite();
        var name = string.IsNullOrWhiteSpace(displayName) ? await NameForInviteAsync(invite, ct) : displayName.Trim();
        var existing = await _users.FindByEmailAsync(invite.Email);
        AppUser user;
        if (existing is not null && existing.EmailConfirmed)
            return ("That email already has an account. Sign in instead.", null);
        if (existing is not null)
        {
            if (await _users.HasPasswordAsync(existing))
                await _users.RemovePasswordAsync(existing);
            var reset = await _users.AddPasswordAsync(existing, password ?? "");
            if (!reset.Succeeded)
                return (string.Join(" ", reset.Errors.Select(error => error.Description)), null);
            existing.DisplayName = name;
            existing.EmailConfirmed = false;
            existing.TotpSecret = null;
            existing.TotpConfirmed = false;
            await _users.UpdateAsync(existing);
            user = existing;
        }
        else
        {
            var created = await CreateApplicantAsync(invite.Email, name, password, ct, emailConfirmed: false);
            if (created.Error is not null || created.UserId is null)
                return (created.Error ?? "The account could not be created.", null);
            user = (await _users.FindByIdAsync(created.UserId.Value.ToString()))!;
        }

        invite.PendingUserId = user.Id;
        var code = IssueCode(invite);
        AllowFirmWrite(user.Id);
        await _db.SaveChangesAsync(ct);
        return (null, code);
    }

    public async Task<(string? Error, string? Code)> ResendCodeAsync(string token, CancellationToken ct = default)
    {
        var invite = await OpenInviteAsync(token, ct);
        if (invite?.PendingUserId is null)
            return ("Choose a password first.", null);
        var user = await _users.FindByIdAsync(invite.PendingUserId.Value.ToString());
        if (user is null || user.EmailConfirmed)
            return ("This invite is no longer valid.", null);
        var code = IssueCode(invite);
        AllowFirmWrite(user.Id);
        await _db.SaveChangesAsync(ct);
        return (null, code);
    }

    public async Task<(string? Error, Guid? CaseId, Guid? UserId)> ConfirmJoinAsync(string token, string code, CancellationToken ct = default)
    {
        if (!_tenant.TenantId.HasValue)
            return ("Open the link from the firm.", null, null);
        var invite = await OpenInviteAsync(token, ct);
        if (invite?.PendingUserId is null || invite.VerificationHash is null || invite.VerificationExpiresAt is null)
            return ("Choose a password first.", null, null);
        AllowFirmWrite(invite.PendingUserId);
        if (invite.VerificationExpiresAt < DateTimeOffset.UtcNow || invite.VerificationAttempts >= 5)
        {
            invite.VerificationHash = null;
            await _db.SaveChangesAsync(ct);
            return ("That code has expired. Email a new one.", null, null);
        }

        if (!string.Equals(invite.VerificationHash, HashCode(invite.Id, code ?? ""), StringComparison.Ordinal))
        {
            invite.VerificationAttempts += 1;
            await _db.SaveChangesAsync(ct);
            return (invite.VerificationAttempts >= 5 ? "That code has expired. Email a new one." : "That code does not match.", null, null);
        }

        var user = await _users.FindByIdAsync(invite.PendingUserId.Value.ToString());
        if (user is null)
            return ("This invite is no longer valid.", null, null);
        user.EmailConfirmed = true;
        user.TotpSecret = null;
        user.TotpConfirmed = false;
        var updated = await _users.UpdateAsync(user);
        if (!updated.Succeeded)
            return (string.Join(" ", updated.Errors.Select(error => error.Description)), null, null);
        _tenant.BindForQuery(_tenant.TenantId.Value, true, FirmRole.Applicant, user.Id);
        var caseId = await OpenCaseAsync(user.Id, invite.Email, user.DisplayName, invite.Program, invite.FamilyForm, invite.CaseMode, invite.ApplicationsJson, invite.ClientId, ct);
        if (invite.ClientId is Guid linked)
            await LinkClientAsync(linked, user.Id, user.DisplayName, ct);
        invite.AcceptedAt = DateTimeOffset.UtcNow;
        invite.VerificationHash = null;
        invite.VerificationExpiresAt = null;
        await _db.SaveChangesAsync(ct);
        return (null, caseId, user.Id);
    }

    public async Task<(string? Error, string? Code)> BeginSignInCodeAsync(Guid userId, CancellationToken ct = default)
    {
        var user = await _users.FindByIdAsync(userId.ToString());
        if (user is null || string.IsNullOrWhiteSpace(user.Email))
            return ("Sign in again.", null);
        var code = RandomNumberGenerator.GetInt32(0, 1000000).ToString("D6");
        user.EmailCodeHash = HashLoginCode(user.Id, code);
        user.EmailCodeExpiresAt = DateTimeOffset.UtcNow.AddMinutes(15);
        user.EmailCodeAttempts = 0;
        var updated = await _users.UpdateAsync(user);
        if (!updated.Succeeded)
            return (string.Join(" ", updated.Errors.Select(error => error.Description)), null);
        return (null, code);
    }

    public async Task<(string? Error, Guid? CaseId)> ConfirmSignInCodeAsync(Guid userId, string code, CancellationToken ct = default)
    {
        var user = await _users.FindByIdAsync(userId.ToString());
        if (user?.EmailCodeHash is null || user.EmailCodeExpiresAt is null)
            return ("Sign in again.", null);
        if (user.EmailCodeExpiresAt < DateTimeOffset.UtcNow || user.EmailCodeAttempts >= 5)
        {
            user.EmailCodeHash = null;
            user.EmailCodeExpiresAt = null;
            await _users.UpdateAsync(user);
            return ("That code has expired. Email a new one.", null);
        }

        if (!string.Equals(user.EmailCodeHash, HashLoginCode(user.Id, code ?? ""), StringComparison.Ordinal))
        {
            user.EmailCodeAttempts += 1;
            if (user.EmailCodeAttempts >= 5)
                user.EmailCodeHash = null;
            await _users.UpdateAsync(user);
            return (user.EmailCodeAttempts >= 5 ? "That code has expired. Email a new one." : "That code does not match.", null);
        }

        user.EmailCodeHash = null;
        user.EmailCodeExpiresAt = null;
        user.EmailCodeAttempts = 0;
        var updated = await _users.UpdateAsync(user);
        if (!updated.Succeeded)
            return (string.Join(" ", updated.Errors.Select(error => error.Description)), null);
        var caseId = await ClaimOpenInvitesAsync(user, ct);
        return (null, caseId);
    }

    public async Task<(string? Error, Guid? CaseId, Guid? UserId)> StartAsync(string email, string displayName, string password, string program, bool consent, CancellationToken ct = default)
    {
        if (!_tenant.TenantId.HasValue)
            return ("Choose a firm first.", null, null);
        if (Suspended())
            return ("This firm is not taking new files.", null, null);
        if (!await _gate.IsEnabledAsync(ProductId.Intake, ct))
            return (EntitlementService.Missing(ProductId.Intake), null, null);
        if (!consent)
            return ("Consent is required before a file can be started.", null, null);
        if (program is not ("visitor" or "study"))
            return ("Choose a visitor visa or a study permit.", null, null);
        var created = await CreateApplicantAsync(email, displayName, password, ct);
        if (created.Error is not null)
            return (created.Error, null, null);
        _tenant.BindForQuery(_tenant.TenantId!.Value, true, FirmRole.Applicant, created.UserId);
        var clientId = await AttachClientAsync(email.Trim(), ct);
        var caseId = await OpenCaseAsync(created.UserId!.Value, email.Trim(), displayName.Trim(), program, FamilyForms.Standard, clientId: clientId, ct: ct);
        if (clientId is Guid linked)
            await LinkClientAsync(linked, created.UserId!.Value, displayName, ct);
        await _db.SaveChangesAsync(ct);
        return (null, caseId, created.UserId);
    }

    public async Task<(string? Error, string? Token, string? Code)> BeginStartAsync(string email, string displayName, string password, string program, bool consent, CancellationToken ct = default)
    {
        if (!_tenant.TenantId.HasValue)
            return ("Choose a firm first.", null, null);
        if (Suspended())
            return ("This firm is not taking new files.", null, null);
        if (!await _gate.IsEnabledAsync(ProductId.Intake, ct))
            return (EntitlementService.Missing(ProductId.Intake), null, null);
        if (!consent)
            return ("Consent is required before a file can be started.", null, null);
        if (program is not ("visitor" or "study"))
            return ("Choose a visitor visa or a study permit.", null, null);
        if (string.IsNullOrWhiteSpace(displayName))
            return ("Enter your name.", null, null);
        if (string.IsNullOrWhiteSpace(email) || !email.Contains('@'))
            return ("Enter an email address.", null, null);
        var codeName = program == "study" ? "study_permit" : "visitor_trv";
        var trimmed = email.Trim();
        var clientId = await AttachClientAsync(trimmed, ct);
        if (clientId is Guid id)
        {
            var client = _db.Clients.Local.FirstOrDefault(item => item.Id == id);
            if (client is not null)
                client.DisplayName = displayName.Trim();
        }

        var apps = new[] { new CaseApp(codeName, ApplicationRules.Active, DateTimeOffset.UtcNow) };
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
        _db.Invites.Add(new InviteRecord
        {
            Id = Guid.NewGuid(),
            Email = trimmed,
            Token = token,
            Program = program,
            FamilyForm = FamilyForms.Standard,
            CaseMode = ApplicationRules.ModeOf(apps),
            ApplicationsJson = ApplicationRules.Write(apps),
            ClientId = clientId,
            ExpiresAt = DateTimeOffset.UtcNow.AddDays(14)
        });
        await _db.SaveChangesAsync(ct);
        var started = await BeginJoinAsync(token, password, true, displayName.Trim(), ct);
        return (started.Error, token, started.Code);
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

    private async Task CarryIntoAsync(CaseRecord row, IReadOnlyList<CaseApp> apps, CancellationToken ct)
    {
        if (row.ClientId is not Guid clientId)
            return;
        var siblings = await SiblingCasesAsync(clientId, row.Id, ct);
        if (siblings.Count == 0)
            return;
        var releaseRow = await _db.Releases.AsNoTracking().FirstOrDefaultAsync(item => item.Hash == row.ReleaseHash, ct);
        if (releaseRow is null)
            return;
        ReleaseBody release;
        try
        {
            release = ReleaseCodec.Parse(releaseRow.Json);
        }
        catch (CatalogueException)
        {
            return;
        }

        var programs = apps.Select(app => ApplicationRules.ProgramOf(app.Code) ?? row.Program).Distinct(StringComparer.Ordinal).ToArray();
        var forms = CatalogueRules.FormsFor(release, programs, new Dictionary<string, string>(), represented: true, familyForm: row.FamilyForm).ToArray();
        var questionKeys = forms.SelectMany(form => form.Questions).Select(item => item.Key)
            .Where(key => !CarryRules.StaysOnTheFile(key))
            .ToHashSet(StringComparer.Ordinal);
        var documentKeys = forms.SelectMany(form => form.Documents).Select(item => item.Key)
            .Where(key => !CarryRules.StaysOnTheFile(key))
            .ToHashSet(StringComparer.Ordinal);
        if (questionKeys.Count == 0 && documentKeys.Count == 0)
            return;

        var siblingIds = siblings.Select(item => item.Id).ToHashSet();
        var now = DateTimeOffset.UtcNow;
        var contributed = new HashSet<Guid>();
        if (questionKeys.Count > 0)
        {
            var answers = await _db.Answers.Where(item => siblingIds.Contains(item.CaseId) && questionKeys.Contains(item.Key)).ToListAsync(ct);
            foreach (var local in _db.Answers.Local)
            {
                if (siblingIds.Contains(local.CaseId) && questionKeys.Contains(local.Key) && answers.All(item => item.Id != local.Id))
                    answers.Add(local);
            }

            var held = _db.Answers.Local
                .Where(item => item.CaseId == row.Id && !string.IsNullOrWhiteSpace(item.Value))
                .Select(item => item.Key)
                .ToHashSet(StringComparer.Ordinal);
            foreach (var key in questionKeys)
            {
                if (held.Contains(key))
                    continue;
                var chosen = answers
                    .Where(item => item.Key == key && !string.IsNullOrWhiteSpace(item.Value))
                    .OrderByDescending(item => item.UpdatedAt)
                    .FirstOrDefault();
                if (chosen is null)
                    continue;
                contributed.Add(chosen.CaseId);
                _db.Answers.Add(new AnswerRecord
                {
                    Id = Guid.NewGuid(),
                    CaseId = row.Id,
                    Key = key,
                    Value = chosen.Value.Trim(),
                    Origin = CarryRules.Origin,
                    Confirmed = chosen.Confirmed,
                    UpdatedAt = now
                });
            }
        }

        if (documentKeys.Count > 0)
        {
            var documents = await _db.Documents.Where(item => siblingIds.Contains(item.CaseId) && documentKeys.Contains(item.RequirementKey)).ToListAsync(ct);
            foreach (var local in _db.Documents.Local)
            {
                if (siblingIds.Contains(local.CaseId) && documentKeys.Contains(local.RequirementKey) && documents.All(item => item.Id != local.Id))
                    documents.Add(local);
            }

            var versions = await _db.DocumentVersions.Where(item => siblingIds.Contains(item.CaseId) && item.IsCurrent).ToListAsync(ct);
            foreach (var local in _db.DocumentVersions.Local)
            {
                if (siblingIds.Contains(local.CaseId) && local.IsCurrent && versions.All(item => item.Id != local.Id))
                    versions.Add(local);
            }

            var heldDocs = _db.Documents.Local
                .Where(item => item.CaseId == row.Id)
                .Select(item => item.RequirementKey)
                .ToHashSet(StringComparer.Ordinal);
            foreach (var key in documentKeys)
            {
                if (heldDocs.Contains(key))
                    continue;
                var chosen = documents
                    .Where(item => item.RequirementKey == key && !string.IsNullOrWhiteSpace(item.BlobName))
                    .OrderByDescending(item => item.UploadedAt)
                    .FirstOrDefault();
                if (chosen is null)
                    continue;
                var bytes = await _blobs.ReadAsync(chosen.BlobName, ct);
                if (bytes is null || bytes.Length == 0)
                    continue;
                var versionId = Guid.NewGuid();
                var blobName = _tenant.CaseTenantId.ToString("N") + "/" + row.Id.ToString("N") + "/" + versionId.ToString("N");
                var contentType = Clip(string.IsNullOrWhiteSpace(chosen.ContentType) ? "application/octet-stream" : chosen.ContentType.Trim(), 100);
                var display = Clip(string.IsNullOrWhiteSpace(chosen.DisplayName) ? "document" : chosen.DisplayName.Trim(), 200);
                await _blobs.SaveAsync(blobName, bytes, contentType, ct);
                var prior = versions.FirstOrDefault(item => item.DocumentId == chosen.Id && item.IsCurrent)
                    ?? versions.FirstOrDefault(item => item.CaseId == chosen.CaseId && item.RequirementKey == key && item.IsCurrent);
                var owner = siblings.First(item => item.Id == chosen.CaseId);
                var uploadedBy = Clip(string.IsNullOrWhiteSpace(prior?.UploadedByName) ? owner.ApplicantName : prior!.UploadedByName.Trim(), 200);
                var documentId = Guid.NewGuid();
                _db.Documents.Add(new DocumentRecord
                {
                    Id = documentId,
                    CaseId = row.Id,
                    RequirementKey = key,
                    BlobName = blobName,
                    DisplayName = display,
                    ContentType = contentType,
                    Size = bytes.Length,
                    Locked = false,
                    UploadedAt = now
                });
                _db.DocumentVersions.Add(new DocumentVersionRecord
                {
                    Id = versionId,
                    CaseId = row.Id,
                    DocumentId = documentId,
                    RequirementKey = key,
                    BlobName = blobName,
                    DisplayName = display,
                    ContentType = contentType,
                    Size = bytes.Length,
                    UploadedByUserId = prior?.UploadedByUserId ?? owner.ApplicantUserId,
                    UploadedByName = string.IsNullOrWhiteSpace(uploadedBy) ? "Member" : uploadedBy,
                    UploadedAt = now,
                    IsCurrent = true
                });
                contributed.Add(chosen.CaseId);
            }
        }

        var names = siblings
            .Where(item => contributed.Contains(item.Id))
            .OrderByDescending(item => item.UpdatedAt)
            .Select(item => CarryRules.SourceName(item.ApplicationsJson, item.Program));
        row.CarryNote = CarryRules.Note(names);
    }

    private async Task<List<CaseRecord>> SiblingCasesAsync(Guid clientId, Guid caseId, CancellationToken ct)
    {
        var saved = await _db.Cases
            .Where(item => item.ClientId == clientId && item.Id != caseId && item.ErasedAt == null)
            .ToListAsync(ct);
        foreach (var local in _db.Cases.Local)
        {
            if (local.ClientId == clientId && local.Id != caseId && local.ErasedAt == null && saved.All(item => item.Id != local.Id))
                saved.Add(local);
        }

        return saved;
    }

    private static string Clip(string value, int max) => value.Length <= max ? value : value[..max];

    public async Task<(string? Error, Guid? Id)> OpenPackAsync(Guid clientId, string program, CancellationToken ct = default)
    {
        Require(FirmRole.Professional, FirmRole.FirmAdmin, FirmRole.Assistant);
        if (!await _gate.IsEnabledAsync(ProductId.Forms, ct))
            return (EntitlementService.Missing(ProductId.Forms), null);
        if (Suspended())
            return ("This firm is suspended. New form packs are paused. Export is still available.", null);
        if (program is not ("visitor" or "study"))
            return ("Choose a visitor visa or a study permit.", null);
        var client = await _db.Clients.FirstOrDefaultAsync(item => item.Id == clientId, ct);
        if (client is null)
            return ("That client was not found.", null);
        if (!await _db.Releases.AnyAsync(ct))
            return ("A catalogue release is required before a form pack can be opened.", null);
        var apps = ApplicationRules.FromProgram(program);
        var release = await _db.Releases.OrderByDescending(item => item.PublishedAt).FirstAsync(ct);
        var id = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        var opened = new CaseRecord
        {
            Id = id,
            Program = ApplicationRules.PrimaryProgram(apps, program),
            FamilyForm = FamilyForms.Standard,
            CaseMode = ApplicationRules.Targeted,
            ApplicationsJson = ApplicationRules.Write(apps),
            ReleaseHash = release.Hash,
            Phase = CasePhase.Draft,
            ApplicantUserId = client.LinkedUserId ?? Guid.Empty,
            ApplicantEmail = client.Email,
            ApplicantName = client.DisplayName,
            ClientId = client.Id,
            CreatedAt = now,
            UpdatedAt = now
        };
        _db.Cases.Add(opened);
        await CarryIntoAsync(opened, apps, ct);
        await LogAsync(id, "open-pack", ct);
        await _db.SaveChangesAsync(ct);
        return (null, id);
    }

    public async Task<PackView?> PackAsync(Guid caseId, CancellationToken ct = default)
    {
        Require(FirmRole.Professional, FirmRole.FirmAdmin, FirmRole.Assistant);
        if (!await _gate.IsEnabledAsync(ProductId.Forms, ct))
            return null;
        var row = await FindCase(caseId, ct);
        if (row is null || row.ErasedAt is not null)
            return null;
        var release = await ReleaseAsync(row.ReleaseHash, ct);
        if (release is null)
            return null;
        var answers = await WithAccountEmail(row, ct);
        var docs = await DocKeys(caseId, ct);
        var programs = ApplicationRules.ActiveRefs(row.ApplicationsJson, row.Program).Select(item => item.Program).Distinct(StringComparer.Ordinal).ToArray();
        var exports = CatalogueRules.Project(
            release, programs, answers, docs, DateOnly.FromDateTime(DateTime.UtcNow), await Represents(ct), await RepresentativeMap(ct), row.FamilyForm);
        var clientName = row.ApplicantName;
        if (row.ClientId is Guid clientId)
        {
            var client = await _db.Clients.AsNoTracking().FirstOrDefaultAsync(item => item.Id == clientId, ct);
            if (client is not null)
                clientName = client.DisplayName;
        }

        var canEdit = !Suspended()
            && row.Phase is CasePhase.Draft or CasePhase.ChangesRequested or CasePhase.Submitted;
        var forms = exports.Select(export => new PackForm(
            export.FormCode,
            export.Title,
            export.Fields.Select(field => new PackField(field.Key, field.LegalLabel, field.Value, field.PdfField)).ToArray())).ToArray();
        return new PackView(
            row.Id,
            clientName,
            ApplicationRules.Summary(ApplicationRules.Read(row.ApplicationsJson), row.Program),
            row.Phase.ToString(),
            canEdit,
            forms,
            row.CarryNote);
    }

    private async Task<Guid?> AttachClientAsync(string email, CancellationToken ct)
    {
        if (!await _gate.IsEnabledAsync(ProductId.Crm, ct))
            return null;
        var lowered = email.ToLowerInvariant();
        var existing = await _db.Clients.FirstOrDefaultAsync(item => item.Email.ToLower() == lowered, ct);
        if (existing is not null)
            return existing.Id;
        var now = DateTimeOffset.UtcNow;
        var client = new ClientRecord
        {
            Id = Guid.NewGuid(),
            DisplayName = email,
            Email = email,
            Phone = "",
            Status = ClientStatus.Lead,
            OwnerUserId = _tenant.UserId,
            Notes = "",
            CreatedAt = now,
            UpdatedAt = now
        };
        _db.Clients.Add(client);
        return client.Id;
    }

    private async Task LinkClientAsync(Guid clientId, Guid userId, string displayName, CancellationToken ct)
    {
        var client = await _db.Clients.FirstOrDefaultAsync(item => item.Id == clientId, ct);
        if (client is null)
            return;
        client.LinkedUserId ??= userId;
        if (client.Status == ClientStatus.Lead)
            client.Status = ClientStatus.Active;
        if (!string.IsNullOrWhiteSpace(displayName))
            client.DisplayName = displayName.Trim();
        client.UpdatedAt = DateTimeOffset.UtcNow;
    }

    private async Task<Guid> OpenCaseAsync(Guid userId, string email, string name, string program, string familyForm, string? mode = null, string? applicationsJson = null, Guid? clientId = null, CancellationToken ct = default)
    {
        var release = await _db.Releases.OrderByDescending(item => item.PublishedAt).FirstAsync(ct);
        var id = Guid.NewGuid();
        var apps = string.IsNullOrWhiteSpace(applicationsJson) || applicationsJson.Trim() == "[]"
            ? ApplicationRules.FromProgram(program)
            : ApplicationRules.Read(applicationsJson);
        var firmId = _tenant.CaseTenantId;
        var member = _db.Memberships.Local.Any(item => item.UserId == userId && (item.TenantId == Guid.Empty || item.TenantId == firmId))
            || await _db.Memberships.AnyAsync(item => item.UserId == userId, ct);
        if (!member)
        {
            _db.Memberships.Add(new MembershipRecord
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                Role = FirmRole.Applicant
            });
        }
        var opened = new CaseRecord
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
            ClientId = clientId,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        _db.Cases.Add(opened);
        _db.Consents.Add(new ConsentRecord
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            Purpose = "intake",
            PolicyVersion = _tenant.PolicyVersion,
            At = DateTimeOffset.UtcNow
        });
        await CarryIntoAsync(opened, apps, ct);
        return id;
    }

    private void AllowFirmWrite(Guid? userId = null)
    {
        if (_tenant.TenantId is not Guid firmId)
            return;
        if (_tenant.IsMember)
        {
            if (userId is Guid id && _tenant.UserId is null && _tenant.Role == FirmRole.Applicant)
                _tenant.BindForQuery(firmId, true, FirmRole.Applicant, id);
            return;
        }

        _tenant.BindForQuery(firmId, true, FirmRole.Applicant, userId);
    }

    private async Task<InviteRecord?> OpenInviteAsync(string token, CancellationToken ct)
    {
        if (!_tenant.TenantId.HasValue || string.IsNullOrWhiteSpace(token))
            return null;
        var invite = await _db.Invites.FirstOrDefaultAsync(item => item.Token == token && item.TenantId == _tenant.TenantId.Value, ct);
        if (invite is null || invite.AcceptedAt is not null || invite.ExpiresAt < DateTimeOffset.UtcNow)
            return null;
        return invite;
    }

    private async Task<string> NameForInviteAsync(InviteRecord invite, CancellationToken ct)
    {
        if (invite.ClientId is Guid id)
        {
            var client = await _db.Clients.FirstOrDefaultAsync(item => item.Id == id, ct);
            if (!string.IsNullOrWhiteSpace(client?.DisplayName))
                return client.DisplayName.Trim();
        }

        var local = invite.Email.Split('@')[0];
        return string.IsNullOrWhiteSpace(local) ? "Applicant" : local;
    }

    private static string IssueCode(InviteRecord invite)
    {
        var code = RandomNumberGenerator.GetInt32(0, 1000000).ToString("D6");
        invite.VerificationHash = HashCode(invite.Id, code);
        invite.VerificationExpiresAt = DateTimeOffset.UtcNow.AddMinutes(15);
        invite.VerificationAttempts = 0;
        return code;
    }

    private static string HashCode(Guid inviteId, string code)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(inviteId.ToString("N") + ":" + (code ?? "").Trim()));
        return Convert.ToHexString(bytes);
    }

    private static string HashLoginCode(Guid userId, string code)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes("login:" + userId.ToString("N") + ":" + (code ?? "").Trim()));
        return Convert.ToHexString(bytes);
    }

    private async Task<Guid?> ClaimOpenInvitesAsync(AppUser user, CancellationToken ct)
    {
        if (_tenant.TenantId is not Guid tenantId || string.IsNullOrWhiteSpace(user.Email))
            return null;
        _tenant.BindForQuery(tenantId, true, FirmRole.Applicant, user.Id);
        var lowered = user.Email.Trim().ToLowerInvariant();
        var now = DateTimeOffset.UtcNow;
        var invites = await _db.Invites.Where(item =>
            item.TenantId == tenantId
            && item.AcceptedAt == null
            && item.ExpiresAt > now
            && item.Email.ToLower() == lowered).ToListAsync(ct);
        var opened = new List<Guid>();
        foreach (var invite in invites)
        {
            var name = string.IsNullOrWhiteSpace(user.DisplayName) ? await NameForInviteAsync(invite, ct) : user.DisplayName.Trim();
            var caseId = await OpenCaseAsync(user.Id, invite.Email, name, invite.Program, invite.FamilyForm, invite.CaseMode, invite.ApplicationsJson, invite.ClientId, ct);
            if (invite.ClientId is Guid linked)
                await LinkClientAsync(linked, user.Id, name, ct);
            invite.AcceptedAt = now;
            invite.VerificationHash = null;
            invite.VerificationExpiresAt = null;
            opened.Add(caseId);
        }

        if (opened.Count > 0)
            await _db.SaveChangesAsync(ct);
        return opened.Count == 1 ? opened[0] : null;
    }

    private async Task<(string? Error, Guid? UserId)> CreateApplicantAsync(string email, string displayName, string password, CancellationToken ct = default, bool emailConfirmed = true)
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
            EmailConfirmed = emailConfirmed,
            TotpConfirmed = false
        };
        var result = await _users.CreateAsync(user, password);
        if (!result.Succeeded)
            return (string.Join(" ", result.Errors.Select(error => error.Description)), null);
        return (null, user.Id);
    }

    private async Task StoreDraftAsync(CaseRecord row, string requirementKey, string documentName, byte[] content, CancellationToken ct)
    {
        var batch = DraftRules.Read(requirementKey, documentName, DraftRules.TextOf(content));
        if (batch.Proposals.Count == 0 && DraftRules.Reads(requirementKey))
        {
            var seen = await _vision.SeeAsync(requirementKey, documentName, content, ct);
            if (seen is not null)
                batch = seen;
        }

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

    private static string Clean(string? value) => value?.Trim() ?? "";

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
                map[pair.Key] = Clean(pair.Value);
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
                ? HistoryRules.MergePrevious(rows.FirstOrDefault(item => item.Key == key)?.Value, Clean(posted[key]))
                : Clean(posted[key]);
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
                var same = string.Equals(current.Value, value, StringComparison.Ordinal);
                current.Value = value;
                if (!same)
                {
                    current.Origin = "applicant";
                    current.Confirmed = true;
                }
                current.UpdatedAt = DateTimeOffset.UtcNow;
            }
        }
    }

    private async Task<CaseFile> BuildFile(CaseRecord row, CancellationToken ct)
    {
        var release = await ReleaseAsync(row.ReleaseHash, ct) ?? throw new InvalidOperationException("The pinned catalogue is missing.");
        var answers = await WithAccountEmail(row, ct);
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
            answerStates,
            row.CarryNote);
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
        var answers = await WithAccountEmail(row, ct);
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

    public async Task<Imm5476Instruction?> Imm5476Async(Guid caseId, CancellationToken ct = default)
    {
        Require(FirmRole.Professional, FirmRole.FirmAdmin, FirmRole.Assistant);
        var row = await FindCase(caseId, ct);
        if (row is null)
            return null;
        return Imm5476.Build(await WithAccountEmail(row, ct), await RepresentativeMap(ct));
    }

    public async Task<FillAttempt?> TryOfficialAsync(Guid caseId, string formCode, CancellationToken ct = default)
    {
        Require(FirmRole.Professional, FirmRole.FirmAdmin, FirmRole.Assistant);
        if (!OfficialForms.HasBlank(formCode))
            return null;
        var row = await FindCase(caseId, ct);
        if (row is null)
            return null;
        var answers = await WithAccountEmail(row, ct);
        var programs = ApplicationRules.ActiveRefs(row.ApplicationsJson, row.Program).Select(item => item.Program).Distinct(StringComparer.Ordinal).ToArray();
        return FillOfficial(formCode, answers, await RepresentativeMap(ct), programs);
    }

    public async Task<FormPdf?> PdfAsync(Guid caseId, string formCode, CancellationToken ct = default)
    {
        Require(FirmRole.Professional, FirmRole.FirmAdmin, FirmRole.Assistant);
        if (string.IsNullOrWhiteSpace(formCode))
            return null;
        var row = await FindCase(caseId, ct);
        if (row is null)
            return null;
        var release = await ReleaseAsync(row.ReleaseHash, ct);
        if (release is null)
            return null;
        var day = DateOnly.FromDateTime(DateTime.UtcNow);
        var answers = await WithAccountEmail(row, ct);
        var representative = await RepresentativeMap(ct);
        var represented = await Represents(ct);
        var programs = ApplicationRules.ActiveRefs(row.ApplicationsJson, row.Program).Select(item => item.Program).Distinct(StringComparer.Ordinal).ToArray();
        var plan = FormRules.Plan(release, programs, formCode, answers, representative, represented, day, row.FamilyForm);
        if (plan is null)
            return null;

        var official = OfficialForms.HasBlank(plan.FormCode);
        byte[]? bytes;
        string? reason = null;
        if (official)
        {
            var filled = FillOfficial(plan.FormCode, answers, representative, programs);
            bytes = filled.Pdf;
            reason = filled.Reason;
        }
        else
        {
            bytes = DataSheet.Pdf(plan);
        }

        if (bytes is null)
            return new FormPdf(plan.FormCode, null, reason, official);

        await LogAsync(caseId, "export", ct);
        await _db.SaveChangesAsync(ct);
        return new FormPdf(plan.FormCode, bytes, null, official);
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

    private FillAttempt FillOfficial(
        string code,
        IReadOnlyDictionary<string, string> answers,
        IReadOnlyDictionary<string, string> representative,
        IReadOnlyList<string> programs)
    {
        return code switch
        {
            Imm5476.Code => OfficialPdf.FillImm5476(Imm5476.Build(answers, representative)),
            Imm5645.Code => OfficialPdf.Fill("IMM 5645", "imm5645e.pdf", Imm5645.Build(answers, programs)),
            Imm5707.Code => OfficialPdf.Fill("IMM 5707", "imm5707e.pdf", Imm5707.Build(answers)),
            Imm5257.Code => OfficialPdf.Fill("IMM 5257", "imm5257e.pdf", Imm5257.Build(answers)),
            Imm1294.Code => OfficialPdf.Fill("IMM 1294", "imm1294e.pdf", Imm1294.Build(answers)),
            Imm5669.Code => OfficialPdf.Fill("IMM 5669", "imm5669e.pdf", Imm5669.Build(answers)),
            _ => new FillAttempt(null, "The official form could not be filled on this computer.")
        };
    }

    private async Task<Dictionary<string, string>> WithAccountEmail(CaseRecord row, CancellationToken ct)
    {
        var answers = await AnswerMap(row.Id, ct);
        var email = row.ApplicantEmail;
        if (string.IsNullOrWhiteSpace(email) && row.ClientId is Guid clientId)
        {
            var client = await _db.Clients.AsNoTracking().FirstOrDefaultAsync(item => item.Id == clientId, ct);
            email = client?.Email;
        }

        if (!string.IsNullOrWhiteSpace(email)
            && (!answers.TryGetValue("person.email", out var current) || string.IsNullOrWhiteSpace(current)))
            answers["person.email"] = email.Trim();
        return answers;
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
