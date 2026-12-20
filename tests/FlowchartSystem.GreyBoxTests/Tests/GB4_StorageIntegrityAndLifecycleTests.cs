using System.Net.Http.Headers;
using System.Text;
using FlowchartSystem.GreyBoxTests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace FlowchartSystem.GreyBoxTests.Tests;

/// <summary>模块四：5 MB TOAST 无损存储、20 版裁剪与固定快照隔离、回滚元数据、到期清理及同名边界灰盒测试。</summary>
public sealed class GB4_StorageIntegrityAndLifecycleTests : GreyBoxTestBase
{
    public GB4_StorageIntegrityAndLifecycleTests(GreyBoxFactory factory) : base(factory) { }

    [Fact(DisplayName = "GB-STO-01 5 MB XML 经 PostgreSQL TOAST 存储后，输入/主内容/版本快照/导出四方 SHA-256 一致（T4 / N4 / R10）")]
    public async Task GB_STO_01_FiveMbToastLosslessSha256RoundTrip()
    {
        const int targetBytes = 5 * 1024 * 1024;
        var sourceBytes = BuildExactUtf8DrawioBytes(targetBytes);
        var sourceHash = Sha256Hex(sourceBytes);

        var owner = await NewUserAsync();
        using var form = new MultipartFormDataContent();
        var fileContent = new ByteArrayContent(sourceBytes);
        fileContent.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        form.Add(fileContent, "file", "toast-5mb.drawio");

        var imported = await owner.PostMultipart("/api/v1/diagrams/import", form).ShouldBe(HttpStatusCode.Created);
        var diagramId = Guid.Parse(imported.Str("id"));

        await Factory.WithDbAsync(async db =>
        {
            var diagram = await db.Diagrams.AsNoTracking().FirstAsync(d => d.Id == diagramId);
            Assert.Equal(targetBytes, diagram.SizeBytes);

            var content = await db.DiagramContents.AsNoTracking().FirstAsync(c => c.DiagramId == diagramId);
            var version = await db.DiagramVersions.AsNoTracking().FirstAsync(v => v.DiagramId == diagramId && v.VersionNumber == 1);

            Assert.Equal(sourceHash, Sha256Hex(Encoding.UTF8.GetBytes(content.XmlContent)));
            Assert.Equal(sourceHash, Sha256Hex(Encoding.UTF8.GetBytes(version.XmlContent)));
        });

        var exportResp = await owner.Get($"/api/v1/diagrams/{diagramId}/export");
        Assert.Equal(HttpStatusCode.OK, exportResp.StatusCode);
        var exportedBytes = await exportResp.Content.ReadAsByteArrayAsync();
        Assert.Equal(targetBytes, exportedBytes.Length);
        Assert.Equal(sourceHash, Sha256Hex(exportedBytes));
    }

    [Fact(DisplayName = "GB-STO-02 超 20 版滚动淘汰后，diagram_versions 仅留 20 行而 share_snapshots 仍独立保存 v1（R7 / AC-04）")]
    public async Task GB_STO_02_VersionTrimmingIsolatedFromShareSnapshots()
    {
        var owner = await NewUserAsync();
        var diagramId = await CreateDiagramAsync(owner);
        const string v1Xml = "<mxfile><diagram>固定第1版原文</diagram></mxfile>";
        await SaveDiagramAsync(owner, diagramId, 0, v1Xml);
        var (_, token) = await CreateShareAsync(owner, diagramId, "fixed", fixedVersion: 1);

        for (var v = 2; v <= 22; v++)
        {
            await SaveDiagramAsync(owner, diagramId, v - 1, $"<mxfile><diagram>第{v}版</diagram></mxfile>");
        }

        await Factory.WithDbAsync(async db =>
        {
            var nums = await db.DiagramVersions.AsNoTracking()
                .Where(v => v.DiagramId == diagramId)
                .OrderBy(v => v.VersionNumber)
                .Select(v => v.VersionNumber)
                .ToListAsync();
            Assert.Equal(Enumerable.Range(3, 20).ToArray(), nums.ToArray());

            var snap = await db.ShareSnapshots.AsNoTracking().SingleAsync(s => s.DiagramId == diagramId);
            Assert.Equal(1, snap.SourceVersion);
            Assert.Equal(v1Xml, snap.XmlContent);
        });

        var shared = await AnonymousClient().Get($"/api/v1/shares/{token}").ShouldBe(HttpStatusCode.OK);
        Assert.Equal(v1Xml, shared.Str("xml"));
    }

    [Fact(DisplayName = "GB-STO-03 回滚库内元数据验证：is_rollback=true、来源版本号与第 1 版淘汰（D2 / R7）")]
    public async Task GB_STO_03_RollbackDatabaseMetadataAndContent()
    {
        var owner = await NewUserAsync();
        var diagramId = await CreateDiagramAsync(owner);
        for (var v = 1; v <= 20; v++)
        {
            await SaveDiagramAsync(owner, diagramId, v - 1, $"<mxfile><diagram>版本-{v}</diagram></mxfile>");
        }

        await owner.Post($"/api/v1/diagrams/{diagramId}/versions/5/rollback", new { }).ShouldBe(HttpStatusCode.OK);

        await Factory.WithDbAsync(async db =>
        {
            var versions = await db.DiagramVersions.AsNoTracking()
                .Where(v => v.DiagramId == diagramId)
                .OrderBy(v => v.VersionNumber)
                .ToListAsync();
            Assert.Equal(Enumerable.Range(2, 20).ToArray(), versions.Select(v => v.VersionNumber).ToArray());

            var v5 = versions.Single(v => v.VersionNumber == 5);
            var v21 = versions.Single(v => v.VersionNumber == 21);
            Assert.True(v21.IsRollback);
            Assert.Equal(5, v21.RolledBackFromVersion);
            Assert.Equal(v5.XmlContent, v21.XmlContent);

            var content = await db.DiagramContents.AsNoTracking().FirstAsync(c => c.DiagramId == diagramId);
            Assert.Equal(v5.XmlContent, content.XmlContent);
        });
    }

    [Fact(DisplayName = "GB-STO-04 过期副本即时自清理与后台 CleanupWorker 跨表清理验证（R3.1 / R8）")]
    public async Task GB_STO_04_ExpiredSnapshotAndRecycleCleanupWorker()
    {
        var owner = await NewUserAsync();
        var oldTokenHash = Sha256Hex(Encoding.UTF8.GetBytes(owner.Token!));

        var diagramId = await CreateDiagramAsync(owner);
        await SaveDiagramAsync(owner, diagramId, 0, "<mxfile>v1</mxfile>");
        await SaveDiagramAsync(owner, diagramId, 1, "<mxfile>v2</mxfile>");
        var expiry = Factory.Clock.UtcNow.AddMinutes(1);
        var (_, tokenV1) = await CreateShareAsync(owner, diagramId, "fixed", fixedVersion: 1, expiresAt: expiry);
        await CreateShareAsync(owner, diagramId, "fixed", fixedVersion: 2, expiresAt: expiry);

        var rec30 = await CreateDiagramAsync(owner, "第30天待清");
        await owner.Delete($"/api/v1/diagrams/{rec30}").ShouldBe(HttpStatusCode.NoContent);

        try
        {
            // 第 1 天删除第二张图，以便时钟走到第 30 天时它仅处于第 29 天
            Factory.Clock.Offset = TimeSpan.FromDays(1);
            var day1Owner = await LoginAsync(owner.Username, DefaultPassword);
            var rec29 = await CreateDiagramAsync(day1Owner, "第29天保留");
            await day1Owner.Delete($"/api/v1/diagrams/{rec29}").ShouldBe(HttpStatusCode.NoContent);

            // 推进至第 30 天
            Factory.Clock.Offset = TimeSpan.FromDays(30);

            // 1. 访问过期固定版链接 A 触发即时清除 v1 快照，仅剩未访问的 v2 快照
            await AnonymousClient().Get($"/api/v1/shares/{tokenV1}")
                .ShouldFail(HttpStatusCode.NotFound, "SHARE_LINK_INVALID");

            await Factory.WithDbAsync(async db =>
            {
                var remaining = await db.ShareSnapshots.AsNoTracking().Where(s => s.DiagramId == diagramId).ToListAsync();
                Assert.Single(remaining);
                Assert.Equal(2, remaining[0].SourceVersion);
            });

            // 2. 运行后台定时清理任务：清理 v2 孤儿快照、满 30 天回收图、过期超 7 天会话，同时保留第 29 天回收图
            var (purgedDiagrams, purgedSnapshots) = await Factory.RunCleanupOnceAsync();
            Assert.True(purgedDiagrams >= 1);
            Assert.True(purgedSnapshots >= 1);

            await Factory.WithDbAsync(async db =>
            {
                Assert.Equal(0, await db.ShareSnapshots.CountAsync(s => s.DiagramId == diagramId));
                Assert.Null(await db.Diagrams.AsNoTracking().FirstOrDefaultAsync(d => d.Id == rec30));
                Assert.NotNull(await db.Diagrams.AsNoTracking().FirstOrDefaultAsync(d => d.Id == rec29));
                Assert.Null(await db.UserSessions.AsNoTracking().FirstOrDefaultAsync(s => s.TokenHash == oldTokenHash));
            });
        }
        finally
        {
            Factory.Clock.Offset = TimeSpan.Zero;
        }
    }

    [Fact(DisplayName = "GB-STO-05 同名多批次回收站共存与还原时活跃唯一冲突边界（设计文档 §4.4）")]
    public async Task GB_STO_05_MultiBatchRecycledSameTitleAndRestoreConflict()
    {
        var owner = await NewUserAsync();
        const string title = "多批次同名图";

        var id1 = await CreateDiagramAsync(owner, title);
        await owner.Delete($"/api/v1/diagrams/{id1}").ShouldBe(HttpStatusCode.NoContent);

        var id2 = await CreateDiagramAsync(owner, title);
        await owner.Delete($"/api/v1/diagrams/{id2}").ShouldBe(HttpStatusCode.NoContent);

        var id3 = await CreateDiagramAsync(owner, title);

        await Factory.WithDbAsync(async db =>
        {
            var rows = await db.Diagrams.AsNoTracking()
                .Where(d => d.OwnerId == owner.UserId && d.Title == title)
                .ToListAsync();
            Assert.Equal(3, rows.Count);
            Assert.Equal(2, rows.Count(r => r.DeletedAt != null));
            Assert.Equal(1, rows.Count(r => r.DeletedAt == null && r.Id == id3));
        });

        await owner.Post($"/api/v1/recycle-bin/diagrams/{id1}/restore")
            .ShouldFail(HttpStatusCode.Conflict, "DUPLICATE_RESOURCE");

        await Factory.WithDbAsync(async db =>
        {
            var row1 = await db.Diagrams.AsNoTracking().FirstAsync(d => d.Id == id1);
            Assert.NotNull(row1.DeletedAt);
        });
    }
}
