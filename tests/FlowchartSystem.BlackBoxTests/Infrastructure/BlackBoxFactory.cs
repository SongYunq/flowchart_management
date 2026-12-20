using FlowchartSystem.Api.Controllers;
using FlowchartSystem.Application.Abstractions;
using FlowchartSystem.Infrastructure.BackgroundJobs;
using FlowchartSystem.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

namespace FlowchartSystem.BlackBoxTests.Infrastructure;

/// <summary>
/// 可控测试时钟：默认等于真实 UTC 时间，仅 D3-06「30 天到期清理」用例会临时前移。
/// </summary>
public sealed class TestClock : IClock
{
    public TimeSpan Offset { get; set; } = TimeSpan.Zero;

    public DateTimeOffset UtcNow => DateTimeOffset.UtcNow + Offset;
}

/// <summary>
/// 黑盒测试宿主：在进程内启动完整的 ASP.NET Core 服务端（真实 PostgreSQL 测试库），
/// 测试代码只通过 HTTP 调用 /api/v1/* 接口，不直接调用业务类。
/// 每次测试运行前删除并重建独立测试库 flowchart_blackbox_test，不会触碰开发库 flowchart_db。
/// </summary>
public sealed class BlackBoxFactory : WebApplicationFactory<AuthController>, IAsyncLifetime
{
    private const string DefaultConnectionString =
        "Host=127.0.0.1;Port=5432;Database=flowchart_blackbox_test;Username=postgres;Password=postgres";

    public string ConnectionString { get; } =
        Environment.GetEnvironmentVariable("FLOWCHART_TEST_DB") ?? DefaultConnectionString;

    public TestClock Clock { get; } = new();

    public async Task InitializeAsync()
    {
        var builder = new NpgsqlConnectionStringBuilder(ConnectionString);
        var databaseName = builder.Database
            ?? throw new InvalidOperationException("测试连接字符串缺少 Database。");
        if (string.Equals(databaseName, "flowchart_db", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("为保护开发数据，黑盒测试不允许使用 flowchart_db 作为测试库。");
        }

        builder.Database = "postgres";
        await using (var connection = new NpgsqlConnection(builder.ConnectionString))
        {
            await connection.OpenAsync();
            await using var command = new NpgsqlCommand(
                $"DROP DATABASE IF EXISTS \"{databaseName}\" WITH (FORCE)", connection);
            await command.ExecuteNonQueryAsync();
        }

        // Program.cs 在 builder 阶段读取连接字符串，环境变量可确保最早生效
        Environment.SetEnvironmentVariable("ConnectionStrings__DefaultConnection", ConnectionString);

        // 触发宿主启动：自动迁移建库并写入预置账号
        _ = Server;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:DefaultConnection", ConnectionString);
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IClock>();
            services.AddSingleton<IClock>(Clock);

            // 移除每 10 分钟自动运行的后台清理任务，改由 D3-06 用例显式触发，保证结果可重复
            var workers = services
                .Where(d => d.ServiceType == typeof(IHostedService) &&
                            d.ImplementationType == typeof(RecycleAndSnapshotCleanupWorker))
                .ToList();
            foreach (var descriptor in workers)
            {
                services.Remove(descriptor);
            }
        });
    }

    /// <summary>【灰盒辅助】手动执行一次系统的到期清理任务（等价于后台定时任务到点运行）。</summary>
    public async Task RunCleanupOnceAsync()
    {
        var worker = new RecycleAndSnapshotCleanupWorker(
            Services.GetRequiredService<IServiceScopeFactory>(),
            NullLogger<RecycleAndSnapshotCleanupWorker>.Instance);
        await worker.RunCleanupOnceAsync();
    }

    /// <summary>【灰盒辅助】统计某张图仍保留的固定版本分享副本数（AC-04 副本清理核对，接口不暴露该数据）。</summary>
    public async Task<int> CountShareSnapshotsAsync(Guid diagramId)
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await db.ShareSnapshots.CountAsync(s => s.DiagramId == diagramId);
    }

    async Task IAsyncLifetime.DisposeAsync()
    {
        await base.DisposeAsync();
    }
}

[CollectionDefinition(Name)]
public sealed class BlackBoxCollection : ICollectionFixture<BlackBoxFactory>
{
    public const string Name = "黑盒接口测试";
}
