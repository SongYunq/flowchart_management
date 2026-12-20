using FlowchartSystem.Application.Abstractions;
using FlowchartSystem.Domain.Constants;
using FlowchartSystem.Domain.Entities;
using FlowchartSystem.Infrastructure.BackgroundJobs;
using FlowchartSystem.Infrastructure.Persistence;
using FlowchartSystem.Infrastructure.Security;
using FlowchartSystem.WhiteBoxTests.TestDoubles;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace FlowchartSystem.WhiteBoxTests.Tests;

/// <summary>基础设施层（SystemClock、Pbkdf2、TokenGenerator、RolePermissionCache、清理Worker、DesignTimeFactory）白盒测试。</summary>
public sealed class InfrastructureTests
{
    [Fact(DisplayName = "WB-INF-01 SystemClock.UtcNow 返回当前 UTC 时间")]
    public void SystemClock_ReturnsUtcNow()
    {
        var clock = new SystemClock();
        var before = DateTimeOffset.UtcNow;
        var actual = clock.UtcNow;
        var after = DateTimeOffset.UtcNow;

        Assert.InRange(actual, before.AddSeconds(-1), after.AddSeconds(1));
    }

    [Fact(DisplayName = "WB-INF-02 Pbkdf2PasswordHasher 覆盖随机盐、正确验证、错误密码与非法 Base64 捕获")]
    public void Pbkdf2PasswordHasher_AllBranches()
    {
        var hasher = new Pbkdf2PasswordHasher();
        var (h1, s1) = hasher.HashPassword("StrongPass123!");
        var (h2, s2) = hasher.HashPassword("StrongPass123!");

        Assert.NotEqual(s1, s2);
        Assert.NotEqual(h1, h2);
        Assert.True(hasher.VerifyPassword("StrongPass123!", h1, s1));
        Assert.False(hasher.VerifyPassword("WrongPass!", h1, s1));
        Assert.False(hasher.VerifyPassword("StrongPass123!", "not-valid-base64!!!", s1));
        Assert.False(hasher.VerifyPassword("StrongPass123!", h1, "not-valid-base64!!!"));
    }

    [Fact(DisplayName = "WB-INF-03 SessionTokenGenerator 覆盖会话令牌、SHA256 哈希与 32 位 URL 安全分享令牌")]
    public void SessionTokenGenerator_AllBranches()
    {
        var gen = new SessionTokenGenerator();
        var (raw1, hash1) = gen.GenerateSessionToken();
        var (raw2, hash2) = gen.GenerateSessionToken();

        Assert.NotEqual(raw1, raw2);
        Assert.Equal(64, hash1.Length);
        Assert.Equal(hash1, gen.ComputeTokenHash(raw1));
        Assert.DoesNotContain('+', raw1);
        Assert.DoesNotContain('/', raw1);
        Assert.DoesNotContain('=', raw1);
        Assert.NotEqual(hash1, hash2);

        var share1 = gen.GenerateShareToken();
        var share2 = gen.GenerateShareToken();
        Assert.Equal(32, share1.Length);
        Assert.NotEqual(share1, share2);
        Assert.DoesNotContain('+', share1);
        Assert.DoesNotContain('/', share1);
        Assert.DoesNotContain('=', share1);
    }

    [Fact(DisplayName = "WB-INF-04 RolePermissionCache 覆盖首次加载、内存命中、多角色合并、Invalidate 与并发双重检查")]
    public async Task RolePermissionCache_AllBranches()
    {
        await using var env = new WhiteBoxTestEnv();

        var services = new ServiceCollection();
        services.AddMemoryCache();
        services.AddScoped<AppDbContext>(_ => env.CreateFreshDb());
        services.AddScoped<IAppDbContext>(sp => sp.GetRequiredService<AppDbContext>());
        await using var provider = services.BuildServiceProvider();

        var cache = new RolePermissionCache(
            provider.GetRequiredService<Microsoft.Extensions.Caching.Memory.IMemoryCache>(),
            provider.GetRequiredService<IServiceScopeFactory>());

        // 首次加载 + 并发命中锁内双检分支
        var t1 = cache.GetEnabledPermissionsByRoleAsync();
        var t2 = cache.GetEnabledPermissionsByRoleAsync();
        var results = await Task.WhenAll(t1, t2);
        Assert.True(results[0][RoleCodes.Guest].Contains(PermissionCodes.DiagramViewShared));
        Assert.True(results[1][RoleCodes.User].Contains(PermissionCodes.DiagramCreate));

        // 修改 DB 后未 Invalidate 前仍返回缓存结果
        await env.Db.RolePermissions
            .Where(rp => rp.RoleCode == RoleCodes.Guest)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.IsEnabled, false));
        var cachedPerms = await cache.GetEnabledPermissionsForRolesAsync([RoleCodes.Guest, "UnknownRole"]);
        Assert.Contains(PermissionCodes.DiagramViewShared, cachedPerms);

        // Invalidate 后重新回源 DB
        cache.Invalidate();
        var refreshedPerms = await cache.GetEnabledPermissionsForRolesAsync([RoleCodes.Guest, RoleCodes.Admin]);
        Assert.DoesNotContain(PermissionCodes.DiagramViewShared, refreshedPerms);
        Assert.Contains(PermissionCodes.AdminUserManage, refreshedPerms);

        // 双角色管理员仅按 Admin 列判定，不借用 User 列留空项
        var dualRolePerms = await cache.GetEnabledPermissionsForRolesAsync([RoleCodes.User, RoleCodes.Admin]);
        Assert.Contains(PermissionCodes.AdminUserManage, dualRolePerms);
        Assert.Contains(PermissionCodes.DiagramCreate, dualRolePerms);
        Assert.DoesNotContain(PermissionCodes.DiagramShare, dualRolePerms);
        Assert.DoesNotContain(PermissionCodes.DiagramTransfer, dualRolePerms);
        Assert.DoesNotContain(PermissionCodes.DiagramRestore, dualRolePerms);
        Assert.DoesNotContain(PermissionCodes.DiagramEditShared, dualRolePerms);

        // 关闭 Admin 列的 diagram.create 后，即使同时持有 User 角色也不再拥有 diagram.create
        await env.Db.RolePermissions
            .Where(rp => rp.RoleCode == RoleCodes.Admin && rp.PermissionCode == PermissionCodes.DiagramCreate)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.IsEnabled, false));
        cache.Invalidate();
        var dualAfterDisable = await cache.GetEnabledPermissionsForRolesAsync([RoleCodes.User, RoleCodes.Admin]);
        Assert.DoesNotContain(PermissionCodes.DiagramCreate, dualAfterDisable);
    }

    [Fact(DisplayName = "WB-INF-05 RecycleAndSnapshotCleanupWorker 覆盖到期清理、孤儿快照、过期会话、零清理与启停取消")]
    public async Task RecycleAndSnapshotCleanupWorker_AllBranches()
    {
        await using var env = new WhiteBoxTestEnv();
        var owner = await env.SeedUserAsync("lin");

        // 1. 无待清理记录分支 -> (0, 0)
        var services = new ServiceCollection();
        services.AddSingleton<IClock>(env.Clock);
        services.AddScoped<AppDbContext>(_ => env.CreateFreshDb());
        await using var provider = services.BuildServiceProvider();

        var worker = new RecycleAndSnapshotCleanupWorker(
            provider.GetRequiredService<IServiceScopeFactory>(),
            NullLogger<RecycleAndSnapshotCleanupWorker>.Instance);

        var (emptyDiagrams, emptySnapshots) = await worker.RunCleanupOnceAsync();
        Assert.Equal(0, emptyDiagrams);
        Assert.Equal(0, emptySnapshots);

        // 2. 构造：1张满30天回收图、1张29天保留图、1份孤儿快照、1份有效引用快照、1条>7天撤销会话、1条新会话
        var expiredDiagram = await env.SeedDiagramAsync(owner, "到期图", deletedAt: env.Clock.UtcNow.AddDays(-30));
        var keptDiagram = await env.SeedDiagramAsync(owner, "保留图", deletedAt: env.Clock.UtcNow.AddDays(-29));
        var activeDiagram = await env.SeedDiagramAsync(owner, "有效图");

        var orphanSnap = new ShareSnapshot
        {
            Id = Guid.NewGuid(),
            DiagramId = activeDiagram.Id,
            SourceVersion = 1,
            SizeBytes = 10,
            XmlContent = "<mxfile/>",
            CreatedAt = env.Clock.UtcNow
        };
        var activeSnap = new ShareSnapshot
        {
            Id = Guid.NewGuid(),
            DiagramId = activeDiagram.Id,
            SourceVersion = 2,
            SizeBytes = 10,
            XmlContent = "<mxfile/>",
            CreatedAt = env.Clock.UtcNow
        };
        env.Db.ShareSnapshots.AddRange(orphanSnap, activeSnap);
        env.Db.ShareLinks.AddRange(
            new ShareLink
            {
                Id = Guid.NewGuid(),
                DiagramId = activeDiagram.Id,
                CreatedByOwnerId = owner.Id,
                Token = "expired-link",
                Mode = ShareModes.Fixed,
                FixedVersion = 1,
                SnapshotId = orphanSnap.Id,
                ExpiresAt = env.Clock.UtcNow.AddMinutes(-1),
                CreatedAt = env.Clock.UtcNow.AddHours(-1)
            },
            new ShareLink
            {
                Id = Guid.NewGuid(),
                DiagramId = activeDiagram.Id,
                CreatedByOwnerId = owner.Id,
                Token = "active-link",
                Mode = ShareModes.Fixed,
                FixedVersion = 2,
                SnapshotId = activeSnap.Id,
                ExpiresAt = null,
                CreatedAt = env.Clock.UtcNow
            });
        await env.Db.SaveChangesAsync();

        var oldRevokedSession = await env.SeedSessionAsync(owner, "old-rev", revokedAt: env.Clock.UtcNow.AddDays(-7));
        var oldExpiredSession = await env.SeedSessionAsync(owner, "old-exp", expiresAt: env.Clock.UtcNow.AddDays(-8));
        var freshSession = await env.SeedSessionAsync(owner, "fresh", expiresAt: env.Clock.UtcNow.AddHours(1));

        var (purgedDiagrams, purgedSnapshots) = await worker.RunCleanupOnceAsync();
        Assert.Equal(1, purgedDiagrams);
        Assert.Equal(1, purgedSnapshots);

        env.Db.ChangeTracker.Clear();
        Assert.Null(await env.Db.Diagrams.FirstOrDefaultAsync(d => d.Id == expiredDiagram.Id));
        Assert.NotNull(await env.Db.Diagrams.FirstOrDefaultAsync(d => d.Id == keptDiagram.Id));
        Assert.Null(await env.Db.ShareSnapshots.FirstOrDefaultAsync(s => s.Id == orphanSnap.Id));
        Assert.NotNull(await env.Db.ShareSnapshots.FirstOrDefaultAsync(s => s.Id == activeSnap.Id));
        Assert.Null(await env.Db.UserSessions.FirstOrDefaultAsync(s => s.Id == oldRevokedSession.Id));
        Assert.Null(await env.Db.UserSessions.FirstOrDefaultAsync(s => s.Id == oldExpiredSession.Id));
        Assert.NotNull(await env.Db.UserSessions.FirstOrDefaultAsync(s => s.Id == freshSession.Id));

        // 3. StartAsync 后立即 StopAsync 覆盖延迟阶段取消退出分支
        using var startCts = new CancellationTokenSource();
        await worker.StartAsync(startCts.Token);
        await worker.StopAsync(CancellationToken.None);
    }

    [Fact(DisplayName = "WB-INF-06 DesignTimeDbContextFactory 可独立构造 AppDbContext")]
    public void DesignTimeDbContextFactory_CreatesContext()
    {
        var factory = new DesignTimeDbContextFactory();
        using var db = factory.CreateDbContext([]);
        Assert.NotNull(db);
    }
}
