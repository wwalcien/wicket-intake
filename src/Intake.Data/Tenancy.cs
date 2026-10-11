namespace Intake.Data;

public sealed class TenantContext
{
    public Guid? TenantId { get; private set; }
    public string Slug { get; private set; } = "";
    public string Name { get; private set; } = "";
    public string PrimaryColor { get; private set; } = "#1C1915";
    public string AccentColor { get; private set; } = "#8A5A44";
    public string ContactEmail { get; private set; } = "";
    public string ContactPhone { get; private set; } = "";
    public string LogoPath { get; private set; } = "";
    public string DataRegion { get; private set; } = "";
    public bool AiReviewEnabled { get; private set; }
    public string SubscriptionStatus { get; private set; } = "Active";
    public string PolicyVersion { get; private set; } = "";
    public Intake.Rules.FirmRole? Role { get; private set; }
    public Guid? UserId { get; private set; }
    public bool IsMember { get; private set; }

    public Guid CaseTenantId => IsMember && TenantId is Guid id ? id : Guid.Empty;

    public void BindPublic(TenantRecord tenant)
    {
        Copy(tenant);
        Role = null;
        UserId = null;
        IsMember = false;
    }

    public void BindMember(TenantRecord tenant, Guid userId, Intake.Rules.FirmRole role)
    {
        Copy(tenant);
        Role = role;
        UserId = userId;
        IsMember = true;
    }

    public void BindForQuery(Guid tenantId, bool member, Intake.Rules.FirmRole? role = null, Guid? userId = null)
    {
        TenantId = tenantId;
        IsMember = member;
        Role = role;
        if (!member)
            UserId = null;
        else if (userId is Guid id)
            UserId = id;
    }

    public void Clear()
    {
        TenantId = null;
        Slug = "";
        Name = "";
        PrimaryColor = "#1C1915";
        AccentColor = "#8A5A44";
        ContactEmail = "";
        ContactPhone = "";
        LogoPath = "";
        DataRegion = "";
        AiReviewEnabled = false;
        SubscriptionStatus = "Active";
        PolicyVersion = "";
        Role = null;
        UserId = null;
        IsMember = false;
    }

    private void Copy(TenantRecord tenant)
    {
        TenantId = tenant.Id;
        Slug = tenant.Slug;
        Name = tenant.Name;
        PrimaryColor = tenant.PrimaryColor;
        AccentColor = tenant.AccentColor;
        ContactEmail = tenant.ContactEmail;
        ContactPhone = tenant.ContactPhone;
        LogoPath = tenant.LogoPath;
        DataRegion = tenant.DataRegion;
        AiReviewEnabled = tenant.AiReviewEnabled;
        SubscriptionStatus = tenant.SubscriptionStatus;
        PolicyVersion = tenant.PolicyVersion;
    }
}

public sealed class DeskDeniedException : Exception
{
    public DeskDeniedException() : base("This account cannot do that.") { }
}
