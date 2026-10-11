using Intake.Application.Products;
using Intake.Domain.Products;
using Intake.Rules;
using Microsoft.EntityFrameworkCore;

namespace Intake.Data;

public sealed class ClientBook : IClientBook
{
    private readonly AppDbContext _db;
    private readonly TenantContext _tenant;
    private readonly IEntitlementGate _gate;

    public ClientBook(AppDbContext db, TenantContext tenant, IEntitlementGate gate)
    {
        _db = db;
        _tenant = tenant;
        _gate = gate;
    }

    public async Task<IReadOnlyList<ClientCard>> ListAsync(CancellationToken cancellationToken = default)
    {
        RequireStaff();
        if (!await _gate.IsEnabledAsync(ProductId.Crm, cancellationToken))
            throw new DeskDeniedException();
        var clients = await _db.Clients.AsNoTracking().OrderBy(item => item.DisplayName).ToListAsync(cancellationToken);
        var caseClients = await _db.Cases.AsNoTracking()
            .Where(item => item.ClientId != null && item.ErasedAt == null)
            .Select(item => item.ClientId!.Value)
            .ToListAsync(cancellationToken);
        var counts = caseClients.GroupBy(item => item).ToDictionary(group => group.Key, group => group.Count());
        return clients.Select(client => new ClientCard(
            client.Id,
            client.DisplayName,
            client.Email,
            client.Status.ToString(),
            counts.TryGetValue(client.Id, out var count) ? count : 0)).ToArray();
    }

    public async Task<ClientDetail?> GetAsync(Guid id, CancellationToken cancellationToken = default)
    {
        RequireStaff();
        if (!await _gate.IsEnabledAsync(ProductId.Crm, cancellationToken))
            throw new DeskDeniedException();
        var client = await _db.Clients.AsNoTracking().FirstOrDefaultAsync(item => item.Id == id, cancellationToken);
        if (client is null)
            return null;
        var owner = "";
        if (client.OwnerUserId is Guid ownerId)
            owner = await _db.Users.AsNoTracking().Where(item => item.Id == ownerId).Select(item => item.DisplayName).FirstOrDefaultAsync(cancellationToken) ?? "";
        var cases = await _db.Cases.AsNoTracking()
            .Where(item => item.ClientId == id && item.ErasedAt == null)
            .OrderByDescending(item => item.UpdatedAt)
            .ToListAsync(cancellationToken);
        var files = cases.Select(item => new ClientFileLink(
            item.Id,
            ApplicationRules.Summary(ApplicationRules.Read(item.ApplicationsJson), item.Program),
            item.Phase.ToString())).ToArray();
        return new ClientDetail(
            client.Id,
            client.DisplayName,
            client.Email,
            client.Phone,
            client.Status.ToString(),
            client.Notes,
            owner,
            files);
    }

    public async Task<(string? Error, Guid? Id)> CreateAsync(ClientInput input, CancellationToken cancellationToken = default)
    {
        RequireStaff();
        if (!await _gate.IsEnabledAsync(ProductId.Crm, cancellationToken))
            return (EntitlementService.Missing(ProductId.Crm), null);
        if (_tenant.SubscriptionStatus == "Suspended")
            return ("This firm is suspended. New clients are paused.", null);
        var parsed = Parse(input);
        if (parsed.Error is not null)
            return (parsed.Error, null);
        var id = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        _db.Clients.Add(new ClientRecord
        {
            Id = id,
            DisplayName = parsed.Name!,
            Email = parsed.Email!,
            Phone = parsed.Phone!,
            Status = parsed.Status,
            OwnerUserId = _tenant.UserId,
            Notes = parsed.Notes!,
            CreatedAt = now,
            UpdatedAt = now
        });
        await _db.SaveChangesAsync(cancellationToken);
        return (null, id);
    }

    public async Task<string?> UpdateAsync(Guid id, ClientInput input, CancellationToken cancellationToken = default)
    {
        RequireStaff();
        if (!await _gate.IsEnabledAsync(ProductId.Crm, cancellationToken))
            return EntitlementService.Missing(ProductId.Crm);
        var client = await _db.Clients.FirstOrDefaultAsync(item => item.Id == id, cancellationToken);
        if (client is null)
            return "That client was not found.";
        var parsed = Parse(input);
        if (parsed.Error is not null)
            return parsed.Error;
        client.DisplayName = parsed.Name!;
        client.Email = parsed.Email!;
        client.Phone = parsed.Phone!;
        client.Status = parsed.Status;
        client.Notes = parsed.Notes!;
        client.UpdatedAt = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(cancellationToken);
        return null;
    }

    private static (string? Error, string? Name, string? Email, string? Phone, ClientStatus Status, string? Notes) Parse(ClientInput input)
    {
        var name = (input.DisplayName ?? "").Trim();
        var email = (input.Email ?? "").Trim();
        var phone = (input.Phone ?? "").Trim();
        var notes = (input.Notes ?? "").Trim();
        if (name.Length < 2)
            return ("Enter the client's name.", null, null, null, ClientStatus.Lead, null);
        if (!email.Contains('@'))
            return ("Enter an email address.", null, null, null, ClientStatus.Lead, null);
        if (!Enum.TryParse<ClientStatus>(input.Status, true, out var status))
            return ("Choose a status.", null, null, null, ClientStatus.Lead, null);
        if (name.Length > 200)
            name = name[..200];
        if (email.Length > 200)
            email = email[..200];
        if (phone.Length > 40)
            phone = phone[..40];
        if (notes.Length > 4000)
            notes = notes[..4000];
        return (null, name, email, phone, status, notes);
    }

    private void RequireStaff()
    {
        if (!_tenant.IsMember || _tenant.Role is not (FirmRole.Professional or FirmRole.FirmAdmin or FirmRole.Assistant))
            throw new DeskDeniedException();
    }
}
