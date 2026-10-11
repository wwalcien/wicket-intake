using Intake.Domain.Products;
using Intake.Domain.Tenancy;
using Intake.Rules;
using Microsoft.AspNetCore.Identity;

namespace Intake.Data;

public interface ITenantOwned
{
    Guid TenantId { get; set; }
}

public sealed class TenantRecord
{
    public Guid Id { get; set; }
    public TenantKind Type { get; set; } = TenantKind.Firm;
    public Guid? ParentTenantId { get; set; }
    public string DataKey { get; set; } = "";
    public string Slug { get; set; } = "";
    public string Name { get; set; } = "";
    public string PrimaryColor { get; set; } = "#1C1915";
    public string AccentColor { get; set; } = "#8A5A44";
    public string ContactEmail { get; set; } = "";
    public string ContactPhone { get; set; } = "";
    public string DataRegion { get; set; } = "CanadaCentral";
    public bool AiReviewEnabled { get; set; }
    public string SubscriptionStatus { get; set; } = "Active";
    public int RetentionMonths { get; set; } = 24;
    public string PolicyVersion { get; set; } = "2026-10";
    public string LogoPath { get; set; } = "";
    public bool RepresentsApplicants { get; set; } = true;
    public string RepName { get; set; } = "";
    public string RepMembershipId { get; set; } = "";
    public string RepBody { get; set; } = "";
    public string RepEmail { get; set; } = "";
    public string RepPhone { get; set; } = "";
    public string RepFee { get; set; } = "";
}

public sealed class TenantDomainRecord
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public string Host { get; set; } = "";
    public bool IsPrimary { get; set; }
}

public sealed class FirmProductRecord : ITenantOwned
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public ProductId Product { get; set; }
    public bool Enabled { get; set; }
}

public sealed class ClientRecord : ITenantOwned
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public string DisplayName { get; set; } = "";
    public string Email { get; set; } = "";
    public string Phone { get; set; } = "";
    public ClientStatus Status { get; set; } = ClientStatus.Lead;
    public Guid? OwnerUserId { get; set; }
    public string Notes { get; set; } = "";
    public Guid? LinkedUserId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

public sealed class AppUser : IdentityUser<Guid>
{
    public string DisplayName { get; set; } = "";
    public string? TotpSecret { get; set; }
    public bool TotpConfirmed { get; set; }
    public bool IsPlatformAdmin { get; set; }
    public string? EmailCodeHash { get; set; }
    public DateTimeOffset? EmailCodeExpiresAt { get; set; }
    public int EmailCodeAttempts { get; set; }
}

public sealed class MembershipRecord : ITenantOwned
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid UserId { get; set; }
    public FirmRole Role { get; set; }
}

public sealed class CaseRecord : ITenantOwned
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public string Program { get; set; } = "";
    public string FamilyForm { get; set; } = "5645";
    public string CaseMode { get; set; } = "targeted";
    public string ApplicationsJson { get; set; } = "[]";
    public string ReleaseHash { get; set; } = "";
    public CasePhase Phase { get; set; }
    public Guid? ClientId { get; set; }
    public string? CarryNote { get; set; }
    public Guid ApplicantUserId { get; set; }
    public string ApplicantEmail { get; set; } = "";
    public string ApplicantName { get; set; } = "";
    public DateTimeOffset? ErasedAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

public sealed class AnswerRecord : ITenantOwned
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid CaseId { get; set; }
    public string Key { get; set; } = "";
    public string Value { get; set; } = "";
    public string Origin { get; set; } = "applicant";
    public bool Confirmed { get; set; } = true;
    public DateTimeOffset UpdatedAt { get; set; }
}

public sealed class DraftRecord : ITenantOwned
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid CaseId { get; set; }
    public string DocumentKey { get; set; } = "";
    public string Status { get; set; } = "open";
    public string Json { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
}

public sealed class DocumentRecord : ITenantOwned
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid CaseId { get; set; }
    public string RequirementKey { get; set; } = "";
    public string BlobName { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public string ContentType { get; set; } = "";
    public long Size { get; set; }
    public bool Locked { get; set; }
    public DateTimeOffset UploadedAt { get; set; }
}

public sealed class DocumentVersionRecord : ITenantOwned
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid CaseId { get; set; }
    public Guid DocumentId { get; set; }
    public string RequirementKey { get; set; } = "";
    public string BlobName { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public string ContentType { get; set; } = "";
    public long Size { get; set; }
    public Guid UploadedByUserId { get; set; }
    public string UploadedByName { get; set; } = "";
    public DateTimeOffset UploadedAt { get; set; }
    public bool IsCurrent { get; set; }
}

public sealed class ChangeRequestRecord : ITenantOwned
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid CaseId { get; set; }
    public string TargetKey { get; set; } = "";
    public string Note { get; set; } = "";
    public string Status { get; set; } = "Open";
    public string? Response { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

public sealed class MessageRecord : ITenantOwned
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid CaseId { get; set; }
    public Guid AuthorUserId { get; set; }
    public string AuthorName { get; set; } = "";
    public string Body { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
}

public sealed class AiRunRecord : ITenantOwned
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid CaseId { get; set; }
    public string PromptVersion { get; set; } = "";
    public string Model { get; set; } = "";
    public string InputsHash { get; set; } = "";
    public string OutputJson { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
}

public sealed class AccessEventRecord : ITenantOwned
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid? ActorUserId { get; set; }
    public Guid CaseId { get; set; }
    public string Action { get; set; } = "";
    public DateTimeOffset At { get; set; }
}

public sealed class ConsentRecord : ITenantOwned
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid UserId { get; set; }
    public string Purpose { get; set; } = "";
    public string PolicyVersion { get; set; } = "";
    public DateTimeOffset At { get; set; }
}

public sealed class InviteRecord : ITenantOwned
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public string Email { get; set; } = "";
    public string Token { get; set; } = "";
    public string Program { get; set; } = "";
    public string FamilyForm { get; set; } = "5645";
    public string CaseMode { get; set; } = "targeted";
    public string ApplicationsJson { get; set; } = "[]";
    public Guid? ClientId { get; set; }
    public Guid? PendingUserId { get; set; }
    public string? VerificationHash { get; set; }
    public DateTimeOffset? VerificationExpiresAt { get; set; }
    public int VerificationAttempts { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? AcceptedAt { get; set; }
}

public sealed class ReleaseRecord
{
    public string Hash { get; set; } = "";
    public string Json { get; set; } = "";
    public DateTimeOffset PublishedAt { get; set; }
}

public sealed class WatchRecord
{
    public Guid Id { get; set; }
    public string Jurisdiction { get; set; } = "";
    public string Url { get; set; } = "";
    public string? LastHash { get; set; }
    public string? LastError { get; set; }
    public DateTimeOffset? LastCheckedAt { get; set; }
}

public sealed class NoticeRecord
{
    public Guid Id { get; set; }
    public string Url { get; set; } = "";
    public string? PreviousHash { get; set; }
    public string NewHash { get; set; } = "";
    public string Status { get; set; } = "Pending";
    public string? ReviewedBy { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}
