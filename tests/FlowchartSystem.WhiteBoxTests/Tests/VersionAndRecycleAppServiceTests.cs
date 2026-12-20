using FlowchartSystem.Application.Common;
using FlowchartSystem.Application.DTOs;
using FlowchartSystem.Domain.Constants;
using FlowchartSystem.WhiteBoxTests.TestDoubles;
using Microsoft.EntityFrameworkCore;

namespace FlowchartSystem.WhiteBoxTests.Tests;

/// <summary>VersionAndRecycleAppService 历史版本预览、非破坏式回滚、回收站列表与清理白盒单元测试。</summary>
public sealed class VersionAndRecycleAppServiceTests
{
    [Fact(DisplayName = "WB-VER-01 ListVersionsAsync 与 GetVersionDetailAsync 覆盖存在/不存在与 isCurrent 标记")]
    public async Task ListAndGetVersionDetail_AllBranches()
    {
        await using var env = new WhiteBoxTestEnv();
        var svc = env.CreateVersionService();
        var owner = await env.SeedUserAsync("lin");
        var diagram = await env.SeedDiagramAsync(owner, "版本图", versions: 3);
        var actor = env.BuildActor(owner);

        var list = await svc.ListVersionsAsync(actor, diagram.Id);
        Assert.Equal(3, list.CurrentVersion);
        Assert.Equal([3, 2, 1], list.Items.Select(x => x.VersionNumber).ToArray());
        Assert.True(list.Items[0].IsCurrent);
        Assert.False(list.Items[1].IsCurrent);

        var v1 = await svc.GetVersionDetailAsync(actor, diagram.Id, 1);
        Assert.False(v1.IsCurrent);
        Assert.Contains("-v1", v1.Xml);

        await Assert.ThrowsAsync<AppException>(() => svc.GetVersionDetailAsync(actor, diagram.Id, 99));
    }

    [Fact(DisplayName = "WB-VER-02 RollbackAsync 覆盖校验/权限/缺少DiagramContent补建/20版窗口裁剪")]
    public async Task RollbackAsync_AllBranches()
    {
        await using var env = new WhiteBoxTestEnv();
        var svc = env.CreateVersionService();
        var owner = await env.SeedUserAsync("lin");
        var viewer = await env.SeedUserAsync("zhou");
        var stranger = await env.SeedUserAsync("stranger");
        var actor = env.BuildActor(owner);

        var diagram = await env.SeedDiagramAsync(owner, "回滚图", versions: 20, createContent: false);
        await env.SeedCollaboratorAsync(diagram, viewer, CollaboratorAccessLevels.View);

        // 非法缩略图 / 图不存在 / 无权 / 查看协作者 / 目标等于当前版 / 目标版不存在
        await Assert.ThrowsAsync<AppException>(() =>
            svc.RollbackAsync(actor, diagram.Id, 5, new RollbackVersionRequest("https://bad.png")));
        await Assert.ThrowsAsync<AppException>(() =>
            svc.RollbackAsync(actor, Guid.NewGuid(), 5, null));
        await Assert.ThrowsAsync<AppException>(() =>
            svc.RollbackAsync(env.BuildActor(stranger), diagram.Id, 5, null));
        await Assert.ThrowsAsync<AppException>(() =>
            svc.RollbackAsync(env.BuildActor(viewer), diagram.Id, 5, null));
        await Assert.ThrowsAsync<AppException>(() =>
            svc.RollbackAsync(actor, diagram.Id, 20, null));
        await Assert.ThrowsAsync<AppException>(() =>
            svc.RollbackAsync(actor, diagram.Id, 99, null));

        // 首次回滚：DiagramContent 原本缺失 -> 自动 Add；第 21 版生成并淘汰第 1 版
        var r1 = await svc.RollbackAsync(actor, diagram.Id, 5, new RollbackVersionRequest("data:image/svg+xml;base64,MQ=="));
        Assert.Equal(21, r1.CurrentVersion);
        Assert.Equal(5, r1.RolledBackFromVersion);
        Assert.Contains("-v5", r1.Xml);
        Assert.Equal(20, await env.Db.DiagramVersions.CountAsync(v => v.DiagramId == diagram.Id));
        Assert.Null(await env.Db.DiagramVersions.FirstOrDefaultAsync(v => v.DiagramId == diagram.Id && v.VersionNumber == 1));

        var v21 = await env.Db.DiagramVersions.FirstAsync(v => v.DiagramId == diagram.Id && v.VersionNumber == 21);
        Assert.True(v21.IsRollback);
        Assert.Equal(5, v21.RolledBackFromVersion);

        // 二次回滚：DiagramContent 已存在 -> 更新分支；request=null 回退 targetVersion 缩略图
        var r2 = await svc.RollbackAsync(actor, diagram.Id, 6, null);
        Assert.Equal(22, r2.CurrentVersion);
        Assert.Contains("-v6", (await env.Db.DiagramContents.FirstAsync(c => c.DiagramId == diagram.Id)).XmlContent);
    }

    [Fact(DisplayName = "WB-VER-03 ListRecycleBinAsync 覆盖分页归一化、关键字搜索、30 天过滤与剩余天数下限")]
    public async Task ListRecycleBinAsync_PaginationAndRetentionBoundary()
    {
        await using var env = new WhiteBoxTestEnv();
        var svc = env.CreateVersionService();
        var owner = await env.SeedUserAsync("lin");
        var other = await env.SeedUserAsync("chen");

        await env.SeedDiagramAsync(owner, "刚删除 Demo 图", deletedAt: env.Clock.UtcNow.AddHours(-1));
        await env.SeedDiagramAsync(owner, "最后1天", deletedAt: env.Clock.UtcNow.AddDays(-29).AddHours(-12));
        await env.SeedDiagramAsync(owner, "刚好到期 Demo", deletedAt: env.Clock.UtcNow.AddDays(-30));
        await env.SeedDiagramAsync(other, "他人回收 Demo", deletedAt: env.Clock.UtcNow);

        var page = await svc.ListRecycleBinAsync(env.BuildActor(owner), page: 0, pageSize: 0);
        Assert.Equal(2, page.Total);
        Assert.Equal(1, page.Page);
        Assert.Equal(8, page.PageSize);
        Assert.Equal("刚删除 Demo 图", page.Items[0].Title);
        Assert.Equal(1, page.Items[1].RemainingDays);

        // 关键字模糊搜索：自动 trim、不区分大小写，且仍隔离他人与已满 30 天记录
        var matched = await svc.ListRecycleBinAsync(env.BuildActor(owner), page: 1, pageSize: 8, keyword: "  demo  ");
        Assert.Equal(1, matched.Total);
        Assert.Equal("刚删除 Demo 图", matched.Items[0].Title);

        var empty = await svc.ListRecycleBinAsync(env.BuildActor(owner), page: 1, pageSize: 8, keyword: "不存在的关键字");
        Assert.Equal(0, empty.Total);
        Assert.Empty(empty.Items);
    }

    [Fact(DisplayName = "WB-VER-04 RestoreDiagramAsync 与 PurgeDiagramAsync 全分支")]
    public async Task RestoreAndPurge_AllBranches()
    {
        await using var env = new WhiteBoxTestEnv();
        var svc = env.CreateVersionService();
        var owner = await env.SeedUserAsync("lin");
        var actor = env.BuildActor(owner);

        var active = await env.SeedDiagramAsync(owner, "同名图");
        var recycledDup = await env.SeedDiagramAsync(owner, "同名图", deletedAt: env.Clock.UtcNow.AddDays(-1));
        var recycledOk = await env.SeedDiagramAsync(owner, "可还原", deletedAt: env.Clock.UtcNow.AddDays(-1));
        var toPurge = await env.SeedDiagramAsync(owner, "待彻底删除", deletedAt: env.Clock.UtcNow.AddDays(-1));

        // 同名冲突拒绝还原
        var exDup = await Assert.ThrowsAsync<AppException>(() => svc.RestoreDiagramAsync(actor, recycledDup.Id));
        Assert.Equal(ErrorCodes.DuplicateResource, exDup.Code);

        // 正常还原
        var restored = await svc.RestoreDiagramAsync(actor, recycledOk.Id);
        Assert.Equal(recycledOk.Id, restored.Id);
        Assert.Null((await env.Db.Diagrams.FirstAsync(d => d.Id == recycledOk.Id)).DeletedAt);

        // 彻底删除：null 请求、null 确认语与错误口令拒绝，带前后空格的精确口令通过
        await Assert.ThrowsAsync<AppException>(() => svc.PurgeDiagramAsync(actor, toPurge.Id, null));
        await Assert.ThrowsAsync<AppException>(() => svc.PurgeDiagramAsync(actor, toPurge.Id, new PurgeDiagramRequest(null!)));
        await Assert.ThrowsAsync<AppException>(() => svc.PurgeDiagramAsync(actor, toPurge.Id, new PurgeDiagramRequest("删除")));

        await svc.PurgeDiagramAsync(actor, toPurge.Id, new PurgeDiagramRequest("  彻底删除  "));
        Assert.Null(await env.Db.Diagrams.FirstOrDefaultAsync(d => d.Id == toPurge.Id));
        Assert.Equal(1, await env.Db.AuditLogs.CountAsync(l => l.Action == AuditActions.PurgeDiagram));
        Assert.NotNull(await env.Db.Diagrams.FirstOrDefaultAsync(d => d.Id == active.Id));
    }
}
