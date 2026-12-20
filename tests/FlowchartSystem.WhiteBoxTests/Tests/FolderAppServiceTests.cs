using FlowchartSystem.Application.Common;
using FlowchartSystem.Application.DTOs;
using FlowchartSystem.Domain.Constants;
using FlowchartSystem.WhiteBoxTests.TestDoubles;
using Microsoft.EntityFrameworkCore;

namespace FlowchartSystem.WhiteBoxTests.Tests;

/// <summary>FolderAppService 个人文件夹管理全分支白盒单元测试。</summary>
public sealed class FolderAppServiceTests
{
    [Fact(DisplayName = "WB-FLD-01 ListMyFoldersAsync 仅统计本人且未进回收站的流程图")]
    public async Task ListMyFoldersAsync_CountsOnlyActiveOwnedDiagrams()
    {
        await using var env = new WhiteBoxTestEnv();
        var svc = env.CreateFolderService();
        var owner = await env.SeedUserAsync("lin");
        var other = await env.SeedUserAsync("chen");

        var myFolder = await env.SeedFolderAsync(owner, "设计");
        await env.SeedFolderAsync(other, "他人夹");
        await env.SeedDiagramAsync(owner, "活跃图", folderId: myFolder.Id);
        await env.SeedDiagramAsync(owner, "回收图", folderId: myFolder.Id, deletedAt: env.Clock.UtcNow);

        var result = await svc.ListMyFoldersAsync(env.BuildActor(owner));
        Assert.Single(result.Items);
        Assert.Equal(1, result.Items[0].DiagramCount);
    }

    [Fact(DisplayName = "WB-FLD-02 CreateFolderAsync 覆盖名称校验/重名冲突/色标轮询与回退")]
    public async Task CreateFolderAsync_ValidationDuplicateAndColorRotation()
    {
        await using var env = new WhiteBoxTestEnv();
        var svc = env.CreateFolderService();
        var owner = await env.SeedUserAsync("lin");
        var actor = env.BuildActor(owner);

        await Assert.ThrowsAsync<AppException>(() => svc.CreateFolderAsync(actor, new CreateFolderRequest(null!, null)));
        await Assert.ThrowsAsync<AppException>(() => svc.CreateFolderAsync(actor, new CreateFolderRequest("   ", null)));
        await Assert.ThrowsAsync<AppException>(() => svc.CreateFolderAsync(actor, new CreateFolderRequest(new string('夹', 61), null)));

        var f1 = await svc.CreateFolderAsync(actor, new CreateFolderRequest(" 文件夹一 ", null));
        Assert.Equal("文件夹一", f1.Name);
        Assert.Equal(ThemeColors.All[0], f1.Color);

        var f2 = await svc.CreateFolderAsync(actor, new CreateFolderRequest("文件夹二", "invalid-color"));
        Assert.Equal(ThemeColors.All[1], f2.Color);

        var f3 = await svc.CreateFolderAsync(actor, new CreateFolderRequest("文件夹三", "AMBER"));
        Assert.Equal("amber", f3.Color);

        var exDup = await Assert.ThrowsAsync<AppException>(() =>
            svc.CreateFolderAsync(actor, new CreateFolderRequest("文件夹一", null)));
        Assert.Equal(ErrorCodes.DuplicateResource, exDup.Code);
    }

    [Fact(DisplayName = "WB-FLD-03 UpdateFolderAsync 覆盖不存在/他人/重名/改回自身/色标条件更新")]
    public async Task UpdateFolderAsync_AllBranches()
    {
        await using var env = new WhiteBoxTestEnv();
        var svc = env.CreateFolderService();
        var owner = await env.SeedUserAsync("lin");
        var other = await env.SeedUserAsync("chen");
        var f1 = await env.SeedFolderAsync(owner, "一", "teal");
        var f2 = await env.SeedFolderAsync(owner, "二", "cobalt");
        await env.SeedDiagramAsync(owner, "图1", folderId: f1.Id);

        var exMissing = await Assert.ThrowsAsync<AppException>(() =>
            svc.UpdateFolderAsync(env.BuildActor(owner), Guid.NewGuid(), new UpdateFolderRequest("新名", null)));
        Assert.Equal(404, exMissing.StatusCode);

        var exOther = await Assert.ThrowsAsync<AppException>(() =>
            svc.UpdateFolderAsync(env.BuildActor(other), f1.Id, new UpdateFolderRequest("偷改", null)));
        Assert.Equal(ErrorCodes.ResourceAccessDenied, exOther.Code);

        var exDup = await Assert.ThrowsAsync<AppException>(() =>
            svc.UpdateFolderAsync(env.BuildActor(owner), f1.Id, new UpdateFolderRequest("二", null)));
        Assert.Equal(ErrorCodes.DuplicateResource, exDup.Code);

        // 不传 color 保持原色标，且允许保留原名改色标
        var keptColor = await svc.UpdateFolderAsync(env.BuildActor(owner), f1.Id, new UpdateFolderRequest("一", " "));
        Assert.Equal("teal", keptColor.Color);
        Assert.Equal(1, keptColor.DiagramCount);

        var updated = await svc.UpdateFolderAsync(env.BuildActor(owner), f1.Id, new UpdateFolderRequest("一改", "indigo"));
        Assert.Equal("一改", updated.Name);
        Assert.Equal("indigo", updated.Color);
        Assert.Equal(2, await env.Db.AuditLogs.CountAsync(l => l.Action == AuditActions.RenameFolder));
    }

    [Fact(DisplayName = "WB-FLD-04 DeleteFolderAsync 覆盖不存在/他人/删夹保图（含回收站图归零）")]
    public async Task DeleteFolderAsync_AllBranches()
    {
        await using var env = new WhiteBoxTestEnv();
        var svc = env.CreateFolderService();
        var owner = await env.SeedUserAsync("lin");
        var other = await env.SeedUserAsync("chen");
        var folder = await env.SeedFolderAsync(owner, "待删夹");
        var active = await env.SeedDiagramAsync(owner, "活跃图", folderId: folder.Id);
        var recycled = await env.SeedDiagramAsync(owner, "回收图", folderId: folder.Id, deletedAt: env.Clock.UtcNow);

        await Assert.ThrowsAsync<AppException>(() =>
            svc.DeleteFolderAsync(env.BuildActor(owner), Guid.NewGuid()));

        var exOther = await Assert.ThrowsAsync<AppException>(() =>
            svc.DeleteFolderAsync(env.BuildActor(other), folder.Id));
        Assert.Equal(ErrorCodes.ResourceAccessDenied, exOther.Code);

        await svc.DeleteFolderAsync(env.BuildActor(owner), folder.Id);

        env.Db.ChangeTracker.Clear();
        Assert.Null(await env.Db.Folders.FirstOrDefaultAsync(f => f.Id == folder.Id));
        Assert.Null((await env.Db.Diagrams.FirstAsync(d => d.Id == active.Id)).FolderId);
        Assert.Null((await env.Db.Diagrams.FirstAsync(d => d.Id == recycled.Id)).FolderId);
        Assert.Equal(1, await env.Db.AuditLogs.CountAsync(l => l.Action == AuditActions.DeleteFolder));
    }
}
