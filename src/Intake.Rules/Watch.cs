using System.Security.Cryptography;
using System.Text;

namespace Intake.Rules;

public sealed record WatchState(string Url, string? LastHash);

public sealed record SourceSnapshot(string Url, string Body);

public sealed record ChangeHit(string Url, string? PreviousHash, string NewHash);

public sealed record ChangeNotice(string Url, string? PreviousHash, string NewHash, string Status, string? ReviewedBy);

public static class ChangeMonitor
{
    public static string Hash(string body)
    {
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(body))).ToLowerInvariant();
    }

    public static IReadOnlyList<ChangeHit> Diff(IEnumerable<WatchState> watches, IEnumerable<SourceSnapshot> fetched)
    {
        var bodies = fetched.ToDictionary(item => item.Url, item => item.Body, StringComparer.Ordinal);
        var hits = new List<ChangeHit>();
        foreach (var watch in watches)
        {
            if (!bodies.TryGetValue(watch.Url, out var body))
                continue;
            var next = Hash(body);
            if (watch.LastHash == next)
                continue;
            hits.Add(new ChangeHit(watch.Url, watch.LastHash, next));
        }

        return hits;
    }

    public static (ChangeNotice Notice, string ReleaseJson) Approve(ChangeNotice notice, string releaseJson, string reviewer)
    {
        var updated = notice with { Status = "Approved", ReviewedBy = reviewer };
        return (updated, releaseJson);
    }
}
