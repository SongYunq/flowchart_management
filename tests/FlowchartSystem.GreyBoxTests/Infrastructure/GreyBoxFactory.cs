using FlowchartSystem.Api.Controllers;
using FlowchartSystem.Application.Abstractions;
using FlowchartSystem.Infrastructure.BackgroundJobs;
using FlowchartSystem.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

namespace FlowchartSystem.GreyBoxTests.Infrastructure;

public sealed class GreyBoxClock : IClock
{
    public TimeSpan Offset { get; set; } = TimeSpan.Zero;

    public DateTimeOffset UtcNow => DateTimeOffset.UtcNow + Offset;
}

/// <summary>
/// 灰盒测试宿主：连接独立 PostgreSQL 测试库 flowchart_greybox_test，
/// 对外走完整 HTTP 请求管道，对内开放数据库直连、EF Core 上下文、内存缓存与后台任务探针。
/// </summary>
public sealed class GreyBoxFactory : WebApplicationFactory<AuthController>, IAsyncLifetime
{
    private const string DefaultConnectionString =
        "Host=127.0.0.1;Port=5432;Database=flowchart_greybox_test;Username=postgres;Password=postgres";

    public string ConnectionString { get; } =
        Environment.GetEnvironmentVariable("FLOWCHART_GREYBOX_DB") ?? DefaultConnectionString;

    public GreyBoxClock Clock { get; } = new();

    public async Task InitializeAsync()
    {
        var builder = new NpgsqlConnectionStringBuilder(ConnectionString);
        var databaseName = builder.Database
            ?? throw new InvalidOperationException("测试连接字符串缺少 Database。");

        if (string.Equals(databaseName, "flowchart_db", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(databaseName, "flowchart_blackbox_test", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("灰盒测试必须使用独立的测试库，禁止使用开发库或黑盒测试库。");
        }

        builder.Database = "postgres";
        await using (var conn = new NpgsqlConnection(builder.ConnectionString))
        {
            await conn.OpenAsync();
            await using var cmd = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{databaseName}\" WITH (FORCE)", conn);
            await cmd.ExecuteNonQueryAsync();
        }

        Environment.SetEnvironmentVariable("ConnectionStrings__DefaultConnection", ConnectionString);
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

    public async Task<NpgsqlConnection> OpenRawConnectionAsync()
    {
        var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();
        return conn;
    }

    public async Task<T> WithDbAsync<T>(Func<AppDbContext, Task<T>> action)
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await action(db);
    }

    public async Task WithDbAsync(Func<AppDbContext, Task> action)
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await action(db);
    }

    public IMemoryCache GetMemoryCache() => Services.GetRequiredService<IMemoryCache>();

    public IRolePermissionCache GetRolePermissionCache() => Services.GetRequiredService<IRolePermissionCache>();

    public async Task<(int PurgedDiagrams, int PurgedSnapshots)> RunCleanupOnceAsync()
    {
        var worker = new RecycleAndSnapshotCleanupWorker(
            Services.GetRequiredService<IServiceScopeFactory>(),
            NullLogger<RecycleAndSnapshotCleanupWorker>.Instance);
        return await worker.RunCleanupOnceAsync();
    }

    async Task IAsyncLifetime.DisposeAsync() => await base.DisposeAsync();
}

[CollectionDefinition(Name)]
public sealed class GreyBoxCollection : ICollectionFixture<GreyBoxFactory>
{
    public const string Name = "灰盒测试集合";
}
