namespace Intake.Application.Tenancy;

public sealed record FirmListItem(
    Guid Id,
    string Name,
    string Slug,
    string Status,
    bool Intake,
    bool Forms,
    bool Crm);

public sealed record FirmDetail(
    Guid Id,
    string Name,
    string Slug,
    string Status,
    string DataKey,
    string Host,
    string ContactEmail,
    string ContactPhone,
    string PrimaryColor,
    string AccentColor,
    bool Intake,
    bool Forms,
    bool Crm);

public sealed record FirmWrite(
    string Name,
    string Slug,
    string ContactEmail,
    string ContactPhone,
    string PrimaryColor,
    string AccentColor,
    bool Intake,
    bool Forms,
    bool Crm,
    bool Suspended);

public interface IFirmProvisioning
{
    Task<IReadOnlyList<FirmListItem>?> ListAsync(Guid actorId, CancellationToken cancellationToken = default);

    Task<FirmDetail?> GetAsync(Guid actorId, Guid firmId, CancellationToken cancellationToken = default);

    Task<(string? Error, Guid? Id)> CreateAsync(Guid actorId, FirmWrite input, CancellationToken cancellationToken = default);

    Task<string?> UpdateAsync(Guid actorId, Guid firmId, FirmWrite input, CancellationToken cancellationToken = default);

    Task<string?> AssignAdminAsync(Guid actorId, Guid firmId, string email, string displayName, string password, CancellationToken cancellationToken = default);
}
