using System.Text;

namespace Intake.Rules;

public sealed record PagePicture(string MediaType, byte[] Bytes);

public interface IDocumentVision
{
    /// <summary>
    /// Reads a passport or CV when the text layer produced no fields.
    /// Returns null when this reader is not in use, so the text-layer message stays.
    /// </summary>
    Task<DraftRules.Batch?> SeeAsync(string documentKey, string documentName, byte[] content, CancellationToken ct);
}

public sealed class NoDocumentVision : IDocumentVision
{
    public Task<DraftRules.Batch?> SeeAsync(string documentKey, string documentName, byte[] content, CancellationToken ct) =>
        Task.FromResult<DraftRules.Batch?>(null);
}

public static class PagePictures
{
    public const int MaxBytes = 20 * 1024 * 1024;
    public const int MinEmbeddedBytes = 8192;
    public const int MaxCount = 2;

    private static readonly byte[] PngSignature = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };

    public static IReadOnlyList<PagePicture> Collect(ReadOnlySpan<byte> content)
    {
        var sniffed = UploadRules.Sniff(content);
        if (sniffed is "image/jpeg" or "image/png")
        {
            if (content.Length == 0 || content.Length > MaxBytes)
                return Array.Empty<PagePicture>();
            return new[] { new PagePicture(sniffed, content.ToArray()) };
        }

        if (sniffed != "application/pdf")
            return Array.Empty<PagePicture>();

        var found = new List<PagePicture>();
        CollectJpeg(content, found);
        CollectPng(content, found);
        return found
            .Where(item => item.Bytes.Length >= MinEmbeddedBytes && item.Bytes.Length <= MaxBytes)
            .OrderByDescending(item => item.Bytes.Length)
            .Take(MaxCount)
            .ToArray();
    }

    private static void CollectJpeg(ReadOnlySpan<byte> content, List<PagePicture> found)
    {
        for (var i = 0; i + 2 < content.Length; i++)
        {
            if (content[i] != 0xFF || content[i + 1] != 0xD8 || content[i + 2] != 0xFF)
                continue;
            var end = JpegEnd(content, i);
            if (end <= i)
                continue;
            found.Add(new PagePicture("image/jpeg", content[i..end].ToArray()));
            i = end - 1;
        }
    }

    private static int JpegEnd(ReadOnlySpan<byte> content, int start)
    {
        var i = start + 2;
        while (i + 1 < content.Length)
        {
            if (content[i] != 0xFF)
                return -1;
            while (i < content.Length && content[i] == 0xFF)
                i++;
            if (i >= content.Length)
                return -1;
            var marker = content[i++];
            if (marker == 0xD9)
                return i;
            if (marker == 0x00 || marker == 0x01 || (marker >= 0xD0 && marker <= 0xD7))
                continue;
            if (marker == 0xDA)
                return ScanEnd(content, i);
            if (i + 1 >= content.Length)
                return -1;
            var length = (content[i] << 8) | content[i + 1];
            if (length < 2)
                return -1;
            i += length;
        }

        return -1;
    }

    private static int ScanEnd(ReadOnlySpan<byte> content, int i)
    {
        if (i + 1 >= content.Length)
            return -1;
        var length = (content[i] << 8) | content[i + 1];
        if (length < 2)
            return -1;
        i += length;
        while (i + 1 < content.Length)
        {
            if (content[i] != 0xFF)
            {
                i++;
                continue;
            }

            var next = content[i + 1];
            if (next == 0x00 || next == 0xFF)
            {
                i += next == 0x00 ? 2 : 1;
                continue;
            }

            if (next >= 0xD0 && next <= 0xD7)
            {
                i += 2;
                continue;
            }

            if (next == 0xD9)
                return i + 2;
            return -1;
        }

        return -1;
    }

    private static void CollectPng(ReadOnlySpan<byte> content, List<PagePicture> found)
    {
        for (var i = 0; i + PngSignature.Length < content.Length; i++)
        {
            if (!content.Slice(i, PngSignature.Length).SequenceEqual(PngSignature))
                continue;
            var end = PngEnd(content, i + PngSignature.Length);
            if (end <= i)
                continue;
            found.Add(new PagePicture("image/png", content[i..end].ToArray()));
            i = end - 1;
        }
    }

    private static int PngEnd(ReadOnlySpan<byte> content, int i)
    {
        while (i + 12 <= content.Length)
        {
            var length = ((uint)content[i] << 24) | ((uint)content[i + 1] << 16) | ((uint)content[i + 2] << 8) | content[i + 3];
            if (length > MaxBytes)
                return -1;
            var total = 12 + (int)length;
            if (i + total > content.Length)
                return -1;
            var type = Encoding.ASCII.GetString(content.Slice(i + 4, 4));
            i += total;
            if (type == "IEND")
                return i;
        }

        return -1;
    }
}
