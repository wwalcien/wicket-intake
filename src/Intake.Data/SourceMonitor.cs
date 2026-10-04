using Intake.Rules;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Intake.Data;

public sealed class SourceMonitor
{
    private readonly AppDbContext _db;
    private readonly IHttpClientFactory _http;

    public SourceMonitor(AppDbContext db, IHttpClientFactory http)
    {
        _db = db;
        _http = http;
    }

    public async Task RunOnceAsync(CancellationToken cancellationToken = default)
    {
        var watches = await _db.Watches.ToListAsync(cancellationToken);
        var snapshots = new List<SourceSnapshot>();
        foreach (var watch in watches)
        {
            try
            {
                var client = _http.CreateClient("sources");
                var body = await client.GetStringAsync(watch.Url, cancellationToken);
                watch.LastError = null;
                snapshots.Add(new SourceSnapshot(watch.Url, body));
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException)
            {
                watch.LastError = ex.Message;
            }
            watch.LastCheckedAt = DateTimeOffset.UtcNow;
        }

        Apply(watches, ChangeMonitor.Diff(watches.Select(watch => new WatchState(watch.Url, watch.LastHash)), snapshots), baselineOnly: true);
        await _db.SaveChangesAsync(cancellationToken);
    }

    public async Task<bool> RecordSampleAsync(string url, string body, CancellationToken cancellationToken = default)
    {
        var watch = await _db.Watches.FirstOrDefaultAsync(item => item.Url == url, cancellationToken);
        if (watch is null)
            return false;
        var hits = ChangeMonitor.Diff(new[] { new WatchState(watch.Url, watch.LastHash) }, new[] { new SourceSnapshot(url, body) });
        var created = Apply(new[] { watch }, hits, baselineOnly: false);
        await _db.SaveChangesAsync(cancellationToken);
        return created;
    }

    public async Task<bool> ApproveAsync(Guid noticeId, string reviewer, CancellationToken cancellationToken = default)
    {
        var notice = await _db.Notices.FirstOrDefaultAsync(item => item.Id == noticeId, cancellationToken);
        var release = await _db.Releases.OrderByDescending(item => item.PublishedAt).FirstOrDefaultAsync(cancellationToken);
        if (notice is null || release is null)
            return false;
        var before = release.Json;
        var (updated, after) = ChangeMonitor.Approve(
            new ChangeNotice(notice.Url, notice.PreviousHash, notice.NewHash, notice.Status, notice.ReviewedBy),
            before,
            reviewer);
        if (!string.Equals(before, after, StringComparison.Ordinal))
            throw new InvalidOperationException("Approving a notice must not change catalogue text.");
        notice.Status = updated.Status;
        notice.ReviewedBy = updated.ReviewedBy;
        await _db.SaveChangesAsync(cancellationToken);
        return true;
    }

    private bool Apply(IEnumerable<WatchRecord> watches, IReadOnlyList<ChangeHit> hits, bool baselineOnly)
    {
        var created = false;
        foreach (var hit in hits)
        {
            var watch = watches.Single(item => item.Url == hit.Url);
            if (hit.PreviousHash is null)
            {
                watch.LastHash = hit.NewHash;
                continue;
            }

            watch.LastHash = hit.NewHash;
            if (baselineOnly)
            {
                _db.Notices.Add(NewNotice(hit));
                created = true;
                continue;
            }

            _db.Notices.Add(NewNotice(hit));
            created = true;
        }

        return created;
    }

    private static NoticeRecord NewNotice(ChangeHit hit)
    {
        return new NoticeRecord
        {
            Id = Guid.NewGuid(),
            Url = hit.Url,
            PreviousHash = hit.PreviousHash,
            NewHash = hit.NewHash,
            Status = "Pending",
            CreatedAt = DateTimeOffset.UtcNow
        };
    }
}

public sealed class WatchHostedService : BackgroundService
{
    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<WatchHostedService> _log;

    public WatchHostedService(IServiceScopeFactory scopes, ILogger<WatchHostedService> log)
    {
        _scopes = scopes;
        _log = log;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = _scopes.CreateScope();
                await scope.ServiceProvider.GetRequiredService<SourceMonitor>().RunOnceAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _log.LogWarning(ex, "Source check failed.");
            }

            await Task.Delay(TimeSpan.FromHours(6), stoppingToken);
        }
    }
}
