using FlowchartSystem.Application.Abstractions;
using FlowchartSystem.Domain.Entities;
using FlowchartSystem.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace FlowchartSystem.WhiteBoxTests.TestDoubles;

/// <summary>
/// 基于 SQLite 内存库的测试上下文：复用生产 AppDbContext 的实体映射与约束，
/// 为 DateTimeOffset 附加 UTC Ticks 转换以支持 SQLite 排序/比较/批量更新，
/// 并覆写 LockDiagramForUpdateAsync 以替代 PostgreSQL 专属的 FOR UPDATE 语句。
/// </summary>
public sealed class SqliteTestDbContext : AppDbContext, IAppDbContext
{
    public SqliteTestDbContext(DbContextOptions<AppDbContext> options) : base(options)
    {
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        var dtoConverter = new ValueConverter<DateTimeOffset, long>(
            v => v.UtcTicks,
            v => new DateTimeOffset(v, TimeSpan.Zero));

        var nullableDtoConverter = new ValueConverter<DateTimeOffset?, long?>(
            v => v.HasValue ? v.Value.UtcTicks : null,
            v => v.HasValue ? new DateTimeOffset(v.Value, TimeSpan.Zero) : null);

        foreach (var entityType in modelBuilder.Model.GetEntityTypes())
        {
            foreach (var property in entityType.GetProperties())
            {
                if (property.ClrType == typeof(DateTimeOffset))
                {
                    property.SetValueConverter(dtoConverter);
                }
                else if (property.ClrType == typeof(DateTimeOffset?))
                {
                    property.SetValueConverter(nullableDtoConverter);
                }
            }
        }
    }

    Task<Diagram?> IAppDbContext.LockDiagramForUpdateAsync(Guid diagramId, CancellationToken ct) =>
        Diagrams.FirstOrDefaultAsync(d => d.Id == diagramId, ct);
}
