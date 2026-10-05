using Azure.Identity;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Azure.Storage.Sas;

namespace Intake.Data;

public interface IBlobStore
{
    Task EnsureAsync(CancellationToken cancellationToken);
    Task SaveAsync(string blobName, byte[] content, string contentType, CancellationToken cancellationToken);
    Task<byte[]?> ReadAsync(string blobName, CancellationToken cancellationToken);
    Task<Uri> ReadLinkAsync(string blobName, TimeSpan lifetime, CancellationToken cancellationToken);
    Task DeleteAsync(string blobName, CancellationToken cancellationToken);
}

public static class BlobStores
{
    public static IBlobStore Create(string? connectionString, string? accountUrl, string? container)
    {
        var name = string.IsNullOrWhiteSpace(container) ? "intake" : container.Trim();
        if (!string.IsNullOrWhiteSpace(connectionString))
            return new AzureBlobStore(new BlobServiceClient(connectionString.Trim()), name);
        if (!string.IsNullOrWhiteSpace(accountUrl))
            return new AzureBlobStore(new BlobServiceClient(new Uri(accountUrl.Trim()), new DefaultAzureCredential()), name);
        return new MemoryBlobStore();
    }
}

public sealed class AzureBlobStore : IBlobStore
{
    private readonly BlobServiceClient _service;
    private readonly BlobContainerClient _container;

    public AzureBlobStore(BlobServiceClient service, string container)
    {
        _service = service;
        _container = service.GetBlobContainerClient(container);
    }

    public async Task EnsureAsync(CancellationToken cancellationToken)
    {
        await _container.CreateIfNotExistsAsync(PublicAccessType.None, cancellationToken: cancellationToken);
    }

    public async Task SaveAsync(string blobName, byte[] content, string contentType, CancellationToken cancellationToken)
    {
        await EnsureAsync(cancellationToken);
        var blob = _container.GetBlobClient(blobName);
        await using var stream = new MemoryStream(content);
        await blob.UploadAsync(stream, new BlobUploadOptions
        {
            HttpHeaders = new BlobHttpHeaders { ContentType = contentType }
        }, cancellationToken);
    }

    public async Task<byte[]?> ReadAsync(string blobName, CancellationToken cancellationToken)
    {
        var blob = _container.GetBlobClient(blobName);
        if (!await blob.ExistsAsync(cancellationToken))
            return null;
        var downloaded = await blob.DownloadContentAsync(cancellationToken);
        return downloaded.Value.Content.ToArray();
    }

    public async Task<Uri> ReadLinkAsync(string blobName, TimeSpan lifetime, CancellationToken cancellationToken)
    {
        var blob = _container.GetBlobClient(blobName);
        var expires = DateTimeOffset.UtcNow.Add(lifetime);
        if (blob.CanGenerateSasUri)
        {
            var builder = new BlobSasBuilder
            {
                BlobContainerName = _container.Name,
                BlobName = blobName,
                Resource = "b",
                ExpiresOn = expires
            };
            builder.SetPermissions(BlobSasPermissions.Read);
            return blob.GenerateSasUri(builder);
        }

        var key = await _service.GetUserDelegationKeyAsync(DateTimeOffset.UtcNow.AddMinutes(-5), expires, cancellationToken);
        var user = new BlobSasBuilder
        {
            BlobContainerName = _container.Name,
            BlobName = blobName,
            Resource = "b",
            StartsOn = DateTimeOffset.UtcNow.AddMinutes(-5),
            ExpiresOn = expires
        };
        user.SetPermissions(BlobSasPermissions.Read);
        var sas = user.ToSasQueryParameters(key, _service.AccountName);
        return new UriBuilder(blob.Uri) { Query = sas.ToString() }.Uri;
    }

    public async Task DeleteAsync(string blobName, CancellationToken cancellationToken)
    {
        await _container.GetBlobClient(blobName).DeleteIfExistsAsync(cancellationToken: cancellationToken);
    }
}

public sealed class MemoryBlobStore : IBlobStore
{
    public Dictionary<string, byte[]> Files { get; } = new(StringComparer.Ordinal);

    public Task EnsureAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task SaveAsync(string blobName, byte[] content, string contentType, CancellationToken cancellationToken)
    {
        Files[blobName] = content;
        return Task.CompletedTask;
    }

    public Task<byte[]?> ReadAsync(string blobName, CancellationToken cancellationToken)
    {
        return Task.FromResult(Files.TryGetValue(blobName, out var content) ? content : null);
    }

    public Task<Uri> ReadLinkAsync(string blobName, TimeSpan lifetime, CancellationToken cancellationToken)
    {
        return Task.FromResult(new Uri("https://blobs.invalid/" + blobName));
    }

    public Task DeleteAsync(string blobName, CancellationToken cancellationToken)
    {
        Files.Remove(blobName);
        return Task.CompletedTask;
    }
}
