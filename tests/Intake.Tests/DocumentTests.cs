using Intake.Data;
using Intake.Rules;

namespace Intake.Tests;

public class DocumentTests
{
    [Fact]
    public void A_locked_document_stays_until_the_firm_reopens_it_or_asks_for_a_change()
    {
        Assert.False(DocumentRules.ApplicantMayReplace(locked: true, openChange: false, applicant: true));
        Assert.True(DocumentRules.ApplicantMayReplace(locked: true, openChange: true, applicant: true));
        Assert.True(DocumentRules.ApplicantMayReplace(locked: false, openChange: false, applicant: true));
        Assert.True(DocumentRules.ApplicantMayReplace(locked: true, openChange: false, applicant: false));
    }

    [Fact]
    public void Replacing_a_document_drops_the_flag_tied_to_that_file()
    {
        var missing = new Suggestion(Severity.Warning, "Required document is missing", "Missing.", new[] { new Citation("document", "doc.passport", "missing") });
        var mixed = new Suggestion(Severity.Warning, "Check the scan", "Blurry.", new[]
        {
            new Citation("document", "doc.passport", "old"),
            new Citation("answer", "person.family_name", "Nguyen")
        });
        var expiry = new Suggestion(Severity.Risk, "Passport expiry is in the past", "Expired.", new[] { new Citation("answer", "passport.expiry_date", "2020-01-01") });
        var kept = DocumentRules.WithoutDocument(new[] { missing, mixed, expiry }, "doc.passport");
        Assert.Equal(2, kept.Count);
        Assert.DoesNotContain(kept[0].Citations, citation => citation.Source == "document");
        Assert.Equal("person.family_name", kept[0].Citations.Single().Key);
        Assert.Equal("passport.expiry_date", kept[1].Citations.Single().Key);
    }

    [Fact]
    public void Blob_storage_follows_the_connection_string_then_the_account_url()
    {
        Assert.IsType<MemoryBlobStore>(BlobStores.Create(null, null, "intake"));
        Assert.IsType<MemoryBlobStore>(BlobStores.Create("  ", "  ", null));
        Assert.IsType<AzureBlobStore>(BlobStores.Create("UseDevelopmentStorage=true", null, "intake"));
        Assert.IsType<AzureBlobStore>(BlobStores.Create(null, "https://example.blob.core.windows.net", "intake"));
    }

    [Fact]
    public async Task The_memory_store_keeps_an_earlier_blob_when_the_next_name_differs()
    {
        var store = new MemoryBlobStore();
        await store.SaveAsync("a", new byte[] { 1 }, "application/pdf", CancellationToken.None);
        await store.SaveAsync("b", new byte[] { 2 }, "application/pdf", CancellationToken.None);
        Assert.Equal(new byte[] { 1 }, store.Files["a"]);
        Assert.Equal(new byte[] { 2 }, store.Files["b"]);
    }
}
