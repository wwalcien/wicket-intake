namespace Intake.Application.Brand;

public sealed record BrandInput(
    string PrimaryColor,
    string AccentColor,
    string LogoPath,
    string ContactEmail,
    string ContactPhone,
    string RepName,
    string RepMembershipId,
    string RepBody,
    string RepEmail,
    string RepPhone,
    string RepFee);

public interface IBrandEditor
{
    Task<BrandInput> GetAsync(CancellationToken cancellationToken = default);

    Task<string?> UpdateAsync(BrandInput input, CancellationToken cancellationToken = default);
}
