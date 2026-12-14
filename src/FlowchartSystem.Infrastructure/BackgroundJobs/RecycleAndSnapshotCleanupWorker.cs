using FlowchartSystem.Application.Abstractions;
using FlowchartSystem.Domain.Constants;
using FlowchartSystem.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace FlowchartSystem.Infrastructure.BackgroundJobs;

/// <summary>
/// R8 & R3.1 后台定时清理服务：
/// 1. 物理删除移入回收站满 30 天的到期流程图（级联清除内容、版本、协作者、快照与链接）；
/// 2. 物理删除已无任何有效（未撤销且未过期）分享链接引用的孤儿固定版本副本；
/// 3. 清理过期或撤销超过 7 天的历史会话记录。
/// </summary>
public sealed class RecycleAndSnapshotCleanupWorker : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(10);
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<RecycleAndSnapshotCleanupWorker> _logger;

    public RecycleAndSnapshotCleanupWorker(
        IServiceScopeFactory scopeFactory,
        ILogger<RecycleAndSnapshotCleanupWorker> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // 启动后延迟 5 秒首次执行清理，之后每 10 分钟巡检一次
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await RunCleanupOnceAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "执行回收站与孤儿分享副本定时清理时发生异常。");
            }

            try
            {
                await Task.Delay(Interval, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    public async Task<(int PurgedDiagrams, int PurgedSnapshots)> RunCleanupOnceAsync(CancellationToken ct = default)
    {
        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var clock = scope.ServiceProvider.GetRequiredService<IClock>();
        var now = clock.UtcNow;

        var recycleDeadline = now.AddDays(-DomainLimits.RecycleRetentionDays);
        var purgedDiagrams = await db.Diagrams
            .Where(d => d.DeletedAt != null && d.DeletedAt <= recycleDeadline)
            .ExecuteDeleteAsync(ct);

        var purgedSnapshots = await db.ShareSnapshots
            .Where(s => !db.ShareLinks.Any(l =>
                l.SnapshotId == s.Id &&
                l.RevokedAt == null &&
                (l.ExpiresAt == null || l.ExpiresAt > now)))
            .ExecuteDeleteAsync(ct);

        var sessionCutoff = now.AddDays(-7);
        await db.UserSessions
            .Where(s => (s.RevokedAt != null && s.RevokedAt <= sessionCutoff) || s.ExpiresAt <= sessionCutoff)
            .ExecuteDeleteAsync(ct);

        if (purgedDiagrams > 0 || purgedSnapshots > 0)
        {
            _logger.LogInformation(
                "定时清理完成：清理到期回收站流程图 {PurgedDiagrams} 张，清理失效固定分享副本 {PurgedSnapshots} 份。",
                purgedDiagrams,
                purgedSnapshots);
        }

        return (purgedDiagrams, purgedSnapshots);
    }
}
