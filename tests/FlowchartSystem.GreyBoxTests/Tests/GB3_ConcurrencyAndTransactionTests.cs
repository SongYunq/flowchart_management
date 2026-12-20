using FlowchartSystem.GreyBoxTests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace FlowchartSystem.GreyBoxTests.Tests;

/// <summary>模块三：PostgreSQL FOR UPDATE 行锁真并发竞争、原子计数与跨表事务一致性灰盒验证。</summary>
public sealed class GB3_ConcurrencyAndTransactionTests : GreyBoxTestBase
{
    public GB3_ConcurrencyAndTransactionTests(GreyBoxFactory factory) : base(factory) { }

    [Fact(DisplayName = "GB-CON-01 FOR UPDATE 行锁并发保存竞争：恰一成功一冲突，版本号与内容严格一致（R6）")]
    public async Task GB_CON_01_ConcurrentSaveRaceCondition()
    {
        var owner = await NewUserAsync();
        var editor = await NewUserAsync();
        var diagramId = await CreateDiagramAsync(owner);
        await SaveDiagramAsync(owner, diagramId, 0, "<mxfile>v1</mxfile>");
        await AddCollaboratorAsync(owner, diagramId, editor.UserId, "edit");

        const string ownerXml = "<mxfile><diagram>所有者并发写入</diagram></mxfile>";
        const string editorXml = "<mxfile><diagram>协作者并发写入</diagram></mxfile>";

        var taskOwner = owner.Put($"/api/v1/diagrams/{diagramId}/content", new
        {
            baseVersion = 1,
            forceOverwrite = false,
            xml = ownerXml
        });
        var taskEditor = editor.Put($"/api/v1/diagrams/{diagramId}/content", new
        {
            baseVersion = 1,
            forceOverwrite = false,
            xml = editorXml
        });

        var responses = await Task.WhenAll(taskOwner, taskEditor);
        var okResponses = responses.Where(r => r.StatusCode == HttpStatusCode.OK).ToArray();
        var conflictResponses = responses.Where(r => r.StatusCode == HttpStatusCode.Conflict).ToArray();

        Assert.Single(okResponses);
        Assert.Single(conflictResponses);

        var conflictJson = await conflictResponses[0].ShouldBe(HttpStatusCode.Conflict);
        Assert.Equal("VERSION_CONFLICT", conflictJson.Str("code"));

        var winnerXml = ReferenceEquals(okResponses[0], responses[0]) ? ownerXml : editorXml;

        await Factory.WithDbAsync(async db =>
        {
            var diagram = await db.Diagrams.AsNoTracking().FirstAsync(d => d.Id == diagramId);
            Assert.Equal(2, diagram.CurrentVersion);

            var versions = await db.DiagramVersions.AsNoTracking()
                .Where(v => v.DiagramId == diagramId)
                .OrderBy(v => v.VersionNumber)
                .ToListAsync();
            Assert.Equal([1, 2], versions.Select(v => v.VersionNumber).ToArray());

            var content = await db.DiagramContents.AsNoTracking().FirstAsync(c => c.DiagramId == diagramId);
            Assert.Equal(winnerXml, content.XmlContent);
            Assert.Equal(winnerXml, versions[1].XmlContent);
        });
    }

    [Fact(DisplayName = "GB-CON-02 20 个匿名请求并发访问同一分享链接，原子计数精确等于 20（E5）")]
    public async Task GB_CON_02_ConcurrentShareVisitsAtomicCount()
    {
        var owner = await NewUserAsync();
        var diagramId = await CreateDiagramAsync(owner);
        await SaveDiagramAsync(owner, diagramId, 0, "<mxfile>并发访问</mxfile>");
        var (linkId, token) = await CreateShareAsync(owner, diagramId);

        var tasks = Enumerable.Range(0, 20)
            .Select(_ => AnonymousClient().Get($"/api/v1/shares/{token}"))
            .ToArray();

        var responses = await Task.WhenAll(tasks);
        Assert.All(responses, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));

        await Factory.WithDbAsync(async db =>
        {
            var link = await db.ShareLinks.AsNoTracking().FirstAsync(l => l.Id == linkId);
            Assert.Equal(20L, link.VisitCount);
        });
    }

    [Fact(DisplayName = "GB-CON-03 多条固定版分享链接共用同一 share_snapshots 行，最后一条撤销后清理（R3.1）")]
    public async Task GB_CON_03_SharedSnapshotReuseAndCleanup()
    {
        var owner = await NewUserAsync();
        var diagramId = await CreateDiagramAsync(owner);
        await SaveDiagramAsync(owner, diagramId, 0, "<mxfile>快照复用</mxfile>");

        var (linkA, _) = await CreateShareAsync(owner, diagramId, "fixed", fixedVersion: 1);
        var (linkB, _) = await CreateShareAsync(owner, diagramId, "fixed", fixedVersion: 1);

        await Factory.WithDbAsync(async db =>
        {
            var snapshots = await db.ShareSnapshots.AsNoTracking().Where(s => s.DiagramId == diagramId).ToListAsync();
            Assert.Single(snapshots);

            var a = await db.ShareLinks.AsNoTracking().FirstAsync(l => l.Id == linkA);
            var b = await db.ShareLinks.AsNoTracking().FirstAsync(l => l.Id == linkB);
            Assert.NotNull(a.SnapshotId);
            Assert.Equal(a.SnapshotId, b.SnapshotId);
        });

        await owner.Delete($"/api/v1/diagrams/{diagramId}/share-links/{linkA}").ShouldBe(HttpStatusCode.NoContent);
        await Factory.WithDbAsync(async db =>
        {
            Assert.Equal(1, await db.ShareSnapshots.CountAsync(s => s.DiagramId == diagramId));
        });

        await owner.Delete($"/api/v1/diagrams/{diagramId}/share-links/{linkB}").ShouldBe(HttpStatusCode.NoContent);
        await Factory.WithDbAsync(async db =>
        {
            Assert.Equal(0, await db.ShareSnapshots.CountAsync(s => s.DiagramId == diagramId));
            var b = await db.ShareLinks.AsNoTracking().FirstAsync(l => l.Id == linkB);
            Assert.NotNull(b.RevokedAt);
            Assert.Null(b.SnapshotId);
        });
    }

    [Fact(DisplayName = "GB-CON-04 转交所有权跨表事务：归属变更、保留初始 creator_id、脱文件夹、降级协作者与撤销旧链接（R5）")]
    public async Task GB_CON_04_TransferOwnershipCrossTableAtomicity()
    {
        var owner = await NewUserAsync();
        var receiver = await NewUserAsync();
        var folderJson = await owner.Post("/api/v1/folders", new { name = "转交夹" }).ShouldBe(HttpStatusCode.Created);
        var folderId = Guid.Parse(folderJson.Str("id"));

        var diagramId = await CreateDiagramAsync(owner, folderId: folderId);
        await SaveDiagramAsync(owner, diagramId, 0, "<mxfile>转交内容</mxfile>");
        await AddCollaboratorAsync(owner, diagramId, receiver.UserId, "view");
        await CreateShareAsync(owner, diagramId, "latest");
        await CreateShareAsync(owner, diagramId, "fixed", fixedVersion: 1);

        await owner.Post($"/api/v1/diagrams/{diagramId}/transfer", new { newOwnerId = receiver.UserId })
            .ShouldBe(HttpStatusCode.OK);

        await Factory.WithDbAsync(async db =>
        {
            var diagram = await db.Diagrams.AsNoTracking().FirstAsync(d => d.Id == diagramId);
            Assert.Equal(receiver.UserId, diagram.OwnerId);
            Assert.Equal(owner.UserId, diagram.CreatorId);
            Assert.Null(diagram.FolderId);

            var collabs = await db.DiagramCollaborators.AsNoTracking()
                .Where(c => c.DiagramId == diagramId).ToListAsync();
            Assert.Single(collabs);
            Assert.Equal(owner.UserId, collabs[0].UserId);
            Assert.Equal("edit", collabs[0].Access);

            var links = await db.ShareLinks.AsNoTracking().Where(l => l.DiagramId == diagramId).ToListAsync();
            Assert.Equal(2, links.Count);
            Assert.All(links, l =>
            {
                Assert.NotNull(l.RevokedAt);
                Assert.Null(l.SnapshotId);
            });
            Assert.Equal(0, await db.ShareSnapshots.CountAsync(s => s.DiagramId == diagramId));
        });
    }

    [Fact(DisplayName = "GB-CON-05 移入回收站与还原跨表状态：旧链接永久作废，协作者记录保留并自动恢复（R8）")]
    public async Task GB_CON_05_RecycleAndRestoreCrossTableConsistency()
    {
        var owner = await NewUserAsync();
        var editor = await NewUserAsync();
        var diagramId = await CreateDiagramAsync(owner);
        await SaveDiagramAsync(owner, diagramId, 0, "<mxfile>回收测试</mxfile>");
        await AddCollaboratorAsync(owner, diagramId, editor.UserId, "edit");
        var (linkId, _) = await CreateShareAsync(owner, diagramId, "fixed", fixedVersion: 1);

        await owner.Delete($"/api/v1/diagrams/{diagramId}").ShouldBe(HttpStatusCode.NoContent);

        await Factory.WithDbAsync(async db =>
        {
            var diagram = await db.Diagrams.AsNoTracking().FirstAsync(d => d.Id == diagramId);
            Assert.NotNull(diagram.DeletedAt);
            var link = await db.ShareLinks.AsNoTracking().FirstAsync(l => l.Id == linkId);
            Assert.NotNull(link.RevokedAt);
            Assert.Equal(0, await db.ShareSnapshots.CountAsync(s => s.DiagramId == diagramId));
            Assert.Equal(1, await db.DiagramCollaborators.CountAsync(c => c.DiagramId == diagramId && c.UserId == editor.UserId));
        });

        await owner.Post($"/api/v1/recycle-bin/diagrams/{diagramId}/restore").ShouldBe(HttpStatusCode.OK);

        await Factory.WithDbAsync(async db =>
        {
            var diagram = await db.Diagrams.AsNoTracking().FirstAsync(d => d.Id == diagramId);
            Assert.Null(diagram.DeletedAt);
            var link = await db.ShareLinks.AsNoTracking().FirstAsync(l => l.Id == linkId);
            Assert.NotNull(link.RevokedAt);
        });

        Assert.Equal(2, await SaveDiagramAsync(editor, diagramId, 1, "<mxfile>还原后协作保存</mxfile>"));
    }
}
