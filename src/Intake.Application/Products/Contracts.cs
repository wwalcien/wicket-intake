using Intake.Domain.Products;

namespace Intake.Application.Products;

public interface IEntitlementGate
{
    Task<bool> IsEnabledAsync(ProductId product, CancellationToken cancellationToken = default);
}

public sealed record ClientCard(Guid Id, string DisplayName, string Email, string Status, int Files);

public sealed record ClientFileLink(Guid Id, string Summary, string Phase);

public sealed record ClientDetail(
    Guid Id,
    string DisplayName,
    string Email,
    string Phone,
    string Status,
    string Notes,
    string OwnerName,
    IReadOnlyList<ClientFileLink> Files);

public sealed record ClientInput(string DisplayName, string Email, string Phone, string Status, string Notes);

public interface IClientBook
{
    Task<IReadOnlyList<ClientCard>> ListAsync(CancellationToken cancellationToken = default);

    Task<ClientDetail?> GetAsync(Guid id, CancellationToken cancellationToken = default);

    Task<(string? Error, Guid? Id)> CreateAsync(ClientInput input, CancellationToken cancellationToken = default);

    Task<string?> UpdateAsync(Guid id, ClientInput input, CancellationToken cancellationToken = default);
}
