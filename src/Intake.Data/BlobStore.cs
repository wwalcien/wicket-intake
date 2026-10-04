using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Azure.Storage.Sas;

namespace Intake.Data;

public interface IBlobStore
{
    Task SaveAsync(string blobName, byte[] content, string contentType, CancellationToken cancellationToken);
    Uri ReadLink(string blobName, TimeSpan lifetime);
    Task DeleteAsync(string blobName, CancellationToken cancellationToken);
}

public sealed class AzureBlobStore : IBlobStore
{
    private readonly BlobContainerClient _container;

    public AzureBlobStore(BlobContainerClient container)
    {
        _container = container;
    }

    public async Task SaveAsync(string blobName, byte[] content, string contentType, CancellationToken cancellationToken)
    {
        await _container.CreateIfNotExistsAsync(PublicAccessType.None, cancellationToken: cancellationToken);
        var blob = _container.GetBlobClient(blobName);
        await using var stream = new MemoryStream(content);
        await blob.UploadAsync(stream, new BlobHttpHeaders { ContentType = contentType }, cancellationToken: cancellationToken);
    }

    public Uri ReadLink(string blobName, TimeSpan lifetime)
    {
        var blob = _container.GetBlobClient(blobName);
        var builder = new BlobSasBuilder
        {
            BlobContainerName = _container.Name,
            BlobName = blobName,
            Resource = "b",
            ExpiresOn = DateTimeOffset.UtcNow.Add(lifetime)
        };
        builder.SetPermissions(BlobSasPermissions.Read);
        return blob.GenerateSasUri(builder);
    }

    public async Task DeleteAsync(string blobName, CancellationToken cancellationToken)
    {
        await _container.GetBlobClient(blobName).DeleteIfExistsAsync(cancellationToken: cancellationToken);
    }
}

public sealed class MemoryBlobStore : IBlobStore
{
    public Dictionary<string, byte[]> Files { get; } = new(StringComparer.Ordinal);

    public Task SaveAsync(string blobName, byte[] content, string contentType, CancellationToken cancellationToken)
    {
        Files[blobName] = content;
        return Task.CompletedTask;
    }

    public Uri ReadLink(string blobName, TimeSpan lifetime) => new("https://blobs.invalid/" + blobName);

    public Task DeleteAsync(string blobName, CancellationToken cancellationToken)
    {
        Files.Remove(blobName);
        return Task.CompletedTask;
    }
}
