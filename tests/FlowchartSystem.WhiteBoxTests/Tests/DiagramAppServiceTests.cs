using System.Text;
using FlowchartSystem.Application.Common;
using FlowchartSystem.Application.DTOs;
using FlowchartSystem.Application.Services;
using FlowchartSystem.Domain.Constants;
using FlowchartSystem.WhiteBoxTests.TestDoubles;
using Microsoft.EntityFrameworkCore;

namespace FlowchartSystem.WhiteBoxTests.Tests;

/// <summary>DiagramAppService 图文档管理、列表查询、导入导出、智能命名与并发控制白盒单元测试。</summary>
public sealed class DiagramAppServiceTests
{
    [Fact(DisplayName = "WB-DGM-01 ValidateThumbnail 覆盖空值/SVG/PNG/大小写/非法前缀/256KB边界")]
    public void ValidateThumbnail_AllBranches()
    {
        DiagramAppService.ValidateThumbnail(null);
        DiagramAppService.ValidateThumbnail(string.Empty);
        DiagramAppService.ValidateThumbnail("DATA:IMAGE/SVG+XML;base64,PHN2Zy8+");
        DiagramAppService.ValidateThumbnail("data:image/png;base64,AAAA");

        var exactLimit = "data:image/png;base64," + new string('A', DomainLimits.MaxThumbnailBytes - 22);
        Assert.Equal(DomainLimits.MaxThumbnailBytes, Encoding.UTF8.GetByteCount(exactLimit));
        DiagramAppService.ValidateThumbnail(exactLimit);

        var exFormat = Assert.Throws<AppException>(() =>
            DiagramAppService.ValidateThumbnail("https://example.com/cover.png"));
        Assert.Equal(ErrorCodes.ValidationError, exFormat.Code);

        var overLimit = "data:image/png;base64," + new string('A', DomainLimits.MaxThumbnailBytes - 21);
        var exSize = Assert.Throws<AppException>(() => DiagramAppService.ValidateThumbnail(overLimit));
        Assert.Equal(ErrorCodes.ValidationError, exSize.Code);
    }

    [Theory(DisplayName = "WB-DGM-02 ExtractCopyBaseTitle 覆盖空串/中英文序号/叠加后缀/前缀退化")]
    [InlineData(null, "未命名流程图")]
    [InlineData("   ", "未命名流程图")]
    [InlineData("流程图", "流程图")]
    [InlineData("流程图 副本", "流程图")]
    [InlineData("流程图 副本 2", "流程图")]
    [InlineData("流程图 (2)", "流程图")]
    [InlineData("流程图（3）", "流程图")]
    [InlineData("流程图 (2) 副本 4（5）", "流程图")]
    [InlineData("（2）", "（2）")]
    public void ExtractCopyBaseTitle_AllBranches(string? source, string expected)
    {
        Assert.Equal(expected, DiagramAppService.ExtractCopyBaseTitle(source));
    }

    [Fact(DisplayName = "WB-DGM-03 BuildSmartCopyTitle 覆盖自增去重与超 100 字符截断")]
    public void BuildSmartCopyTitle_DeduplicationAndTruncation()
    {
        var existing = new HashSet<string>(StringComparer.Ordinal) { "流程 (2)", "流程 (3)" };
        Assert.Equal("流程 (4)", DiagramAppService.BuildSmartCopyTitle("流程 副本", existing));

        var longTitle = new string('图', 100);
        var longCopy = DiagramAppService.BuildSmartCopyTitle(longTitle, new HashSet<string>());
        Assert.True(longCopy.Length <= 100);
        Assert.EndsWith(" (2)", longCopy);
    }

    [Fact(DisplayName = "WB-DGM-04 ListDiagramsAsync 覆盖日期校验/scope/Admin隔离/folderId/排序/缩略图/分页CountAsync")]
    public async Task ListDiagramsAsync_AllFiltersAndBranches()
    {
        await using var env = new WhiteBoxTestEnv();
        var svc = env.CreateDiagramService();
        var owner = await env.SeedUserAsync("lin", "林晓");
        var collabUser = await env.SeedUserAsync("chen", "陈屿");
        var admin = await env.SeedUserAsync("admin2", "管理员", roles: [RoleCodes.User, RoleCodes.Admin]);

        var folder = await env.SeedFolderAsync(owner, "设计夹");
        var d1 = await env.SeedDiagramAsync(owner, "B图", folderId: folder.Id, thumbnail: "data:image/svg+xml;base64,MQ==");
        var d2 = await env.SeedDiagramAsync(owner, "A图", folderId: null, thumbnail: "data:image/svg+xml;base64,Mg==");
        d2.CreatedAt = env.Clock.UtcNow.AddDays(-2);
        d2.UpdatedAt = env.Clock.UtcNow.AddHours(-3);
        var d3 = await env.SeedDiagramAsync(collabUser, "C协作图", thumbnail: "data:image/svg+xml;base64,Mw==");
        await env.SeedCollaboratorAsync(d3, owner, CollaboratorAccessLevels.Edit);
        await env.Db.SaveChangesAsync();

        var ownerActor = env.BuildActor(owner);
        var adminActor = env.BuildActor(admin);

        // 非法日期与日期倒挂
        await Assert.ThrowsAsync<AppException>(() =>
            svc.ListDiagramsAsync(ownerActor, new DiagramListQuery(CreatedFrom: "bad-date")));
        await Assert.ThrowsAsync<AppException>(() =>
            svc.ListDiagramsAsync(ownerActor, new DiagramListQuery(CreatedTo: "2026-13-40")));
        await Assert.ThrowsAsync<AppException>(() =>
            svc.ListDiagramsAsync(ownerActor, new DiagramListQuery(CreatedFrom: "2026-12-20", CreatedTo: "2026-12-10")));

        // 非法 folderId
        await Assert.ThrowsAsync<AppException>(() =>
            svc.ListDiagramsAsync(ownerActor, new DiagramListQuery(FolderId: "not-a-guid")));

        // 管理员查 collaborated 恒空；查 all 只包含自己
        var adminCollab = await svc.ListDiagramsAsync(adminActor, new DiagramListQuery(Scope: "collaborated"));
        Assert.Empty(adminCollab.Items);
        var adminAll = await svc.ListDiagramsAsync(adminActor, new DiagramListQuery(Scope: "all"));
        Assert.Empty(adminAll.Items);

        // owner 查 collaborated 与 all
        var userCollab = await svc.ListDiagramsAsync(ownerActor, new DiagramListQuery(Scope: "collaborated"));
        Assert.Single(userCollab.Items);
        Assert.Null(userCollab.Items[0].FolderId);
        Assert.True(userCollab.Items[0].CanEdit);

        var userAll = await svc.ListDiagramsAsync(ownerActor, new DiagramListQuery(Scope: "all", Keyword: "图"));
        Assert.Equal(3, userAll.Total);

        // root 与 folder 筛选 + 日期闭区间筛选
        var rootOnly = await svc.ListDiagramsAsync(ownerActor, new DiagramListQuery(FolderId: "root"));
        Assert.Equal([d2.Id], rootOnly.Items.Select(x => x.Id).ToArray());

        var inFolder = await svc.ListDiagramsAsync(ownerActor, new DiagramListQuery(
            FolderId: folder.Id.ToString(),
            CreatedFrom: "2026-12-18",
            CreatedTo: "2026-12-18"));
        Assert.Equal([d1.Id], inFolder.Items.Select(x => x.Id).ToArray());

        // 6 种排序分支 + 页码越界归一化 + IncludeThumbnails=false + CountAsync 分支
        var sortTitleAsc = await svc.ListDiagramsAsync(ownerActor, new DiagramListQuery(Scope: "all", SortBy: "title", IncludeThumbnails: false));
        Assert.Equal(["A图", "B图", "C协作图"], sortTitleAsc.Items.Select(x => x.Title).ToArray());
        Assert.All(sortTitleAsc.Items, x => Assert.Null(x.Thumbnail));

        var sortTitleDesc = await svc.ListDiagramsAsync(ownerActor, new DiagramListQuery(Scope: "all", SortBy: "title", SortOrder: "desc"));
        Assert.Equal(["C协作图", "B图", "A图"], sortTitleDesc.Items.Select(x => x.Title).ToArray());

        var sortCreatedAsc = await svc.ListDiagramsAsync(ownerActor, new DiagramListQuery(Scope: "all", SortBy: "createdAt", SortOrder: "asc"));
        Assert.Equal(d2.Id, sortCreatedAsc.Items[0].Id);

        var sortCreatedDesc = await svc.ListDiagramsAsync(ownerActor, new DiagramListQuery(Scope: "all", SortBy: "createdAt", SortOrder: "desc"));
        Assert.Equal(3, sortCreatedDesc.Items.Count);

        var sortUpdatedAsc = await svc.ListDiagramsAsync(ownerActor, new DiagramListQuery(Scope: "all", SortBy: "updatedAt", SortOrder: "asc"));
        Assert.Equal(d2.Id, sortUpdatedAsc.Items[0].Id);

        // pageSize=0/1 触发缺省归一化与 CountAsync 分支；Scope=null/SortBy=null 触发默认回退
        var nullScopeSort = await svc.ListDiagramsAsync(ownerActor, new DiagramListQuery(Scope: null!, SortBy: null!, Page: 1, PageSize: 0));
        Assert.Equal(8, nullScopeSort.PageSize);
        var page1 = await svc.ListDiagramsAsync(ownerActor, new DiagramListQuery(Scope: "all", Page: 0, PageSize: 1));
        Assert.Equal(3, page1.Total);
        var pageEmpty = await svc.ListDiagramsAsync(ownerActor, new DiagramListQuery(Scope: "all", Page: 99, PageSize: 200));
        Assert.Equal(3, pageEmpty.Total);
        Assert.Equal(100, pageEmpty.PageSize);
    }

    [Fact(DisplayName = "WB-DGM-05 CreateBlankDiagramAsync 覆盖标题/文件夹/重名/网格偏好与主题继承")]
    public async Task CreateBlankDiagramAsync_AllBranches()
    {
        await using var env = new WhiteBoxTestEnv();
        var svc = env.CreateDiagramService();
        var owner = await env.SeedUserAsync("lin", defaultShowGrid: false);
        var other = await env.SeedUserAsync("chen");
        var myFolder = await env.SeedFolderAsync(owner, "琥珀夹", "amber");
        var otherFolder = await env.SeedFolderAsync(other, "他人夹");
        var actor = env.BuildActor(owner);

        await Assert.ThrowsAsync<AppException>(() => svc.CreateBlankDiagramAsync(actor, new CreateDiagramRequest("  ", null, null)));
        await Assert.ThrowsAsync<AppException>(() => svc.CreateBlankDiagramAsync(actor, new CreateDiagramRequest(new string('x', 101), null, null)));
        await Assert.ThrowsAsync<AppException>(() => svc.CreateBlankDiagramAsync(actor, new CreateDiagramRequest("越权夹", otherFolder.Id, null)));
        await Assert.ThrowsAsync<AppException>(() => svc.CreateBlankDiagramAsync(actor, new CreateDiagramRequest("不存在夹", Guid.NewGuid(), null)));

        var d1 = await svc.CreateBlankDiagramAsync(actor, new CreateDiagramRequest("新图一", myFolder.Id, null));
        Assert.False(d1.ShowGrid);
        Assert.Equal("amber", d1.Theme);

        var d2 = await svc.CreateBlankDiagramAsync(actor, new CreateDiagramRequest("新图二", null, "slate"));
        Assert.Equal("slate", d2.Theme);

        var exDup = await Assert.ThrowsAsync<AppException>(() =>
            svc.CreateBlankDiagramAsync(actor, new CreateDiagramRequest("新图一", null, null)));
        Assert.Equal(ErrorCodes.DuplicateResource, exDup.Code);
    }

    [Fact(DisplayName = "WB-DGM-06 ImportDrawioAsync 覆盖后缀/大小/UTF8/文件名截断与默认标题/原样存储")]
    public async Task ImportDrawioAsync_AllBranches()
    {
        await using var env = new WhiteBoxTestEnv();
        var svc = env.CreateDiagramService();
        var owner = await env.SeedUserAsync("lin");
        var folder = await env.SeedFolderAsync(owner, "导入夹", "indigo");
        var actor = env.BuildActor(owner);

        await Assert.ThrowsAsync<AppException>(() => svc.ImportDrawioAsync(actor, [1], "bad.txt", null, null));
        await Assert.ThrowsAsync<AppException>(() => svc.ImportDrawioAsync(actor, [1], " ", null, null));
        await Assert.ThrowsAsync<AppException>(() => svc.ImportDrawioAsync(actor, [], "empty.drawio", null, null));
        await Assert.ThrowsAsync<AppException>(() => svc.ImportDrawioAsync(actor, new byte[DomainLimits.MaxXmlBytes + 1], "big.drawio", null, null));
        await Assert.ThrowsAsync<AppException>(() => svc.ImportDrawioAsync(actor, [0xFF, 0xFE, 0xC3, 0x28], "badutf8.drawio", null, null));

        // 文件名仅为 ".drawio" 时兜底为 "导入的流程图"
        var raw = "<mxfile>  原始换行\r\n</mxfile>";
        var fallback = await svc.ImportDrawioAsync(actor, Encoding.UTF8.GetBytes(raw), ".drawio", folder.Id, null);
        Assert.Equal("导入的流程图", fallback.Title);
        Assert.Equal("indigo", fallback.Theme);
        Assert.Equal(raw, fallback.Xml);

        // 超长文件名自动截断至 100 字符
        var longName = new string('a', 120) + ".drawio";
        var truncated = await svc.ImportDrawioAsync(actor, Encoding.UTF8.GetBytes(raw), longName, null, null);
        Assert.Equal(100, truncated.Title.Length);

        // 指定 customTitle
        var custom = await svc.ImportDrawioAsync(actor, Encoding.UTF8.GetBytes(raw), "any.drawio", null, "自定义标题");
        Assert.Equal("自定义标题", custom.Title);
    }

    [Fact(DisplayName = "WB-DGM-07 GetDiagramDetailAsync 覆盖不存在/停用/Admin隔离/陌生人/v0与v1/协作者脱敏")]
    public async Task GetDiagramDetailAsync_AllBranches()
    {
        await using var env = new WhiteBoxTestEnv();
        var svc = env.CreateDiagramService();
        var owner = await env.SeedUserAsync("lin");
        var viewer = await env.SeedUserAsync("zhou");
        var stranger = await env.SeedUserAsync("stranger");
        var admin = await env.SeedUserAsync("admin2", roles: [RoleCodes.User, RoleCodes.Admin]);
        var folder = await env.SeedFolderAsync(owner, "私密夹");

        var v0 = await env.SeedDiagramAsync(owner, "空白图", folderId: folder.Id, versions: 0);
        var v1 = await env.SeedDiagramAsync(owner, "已存图", folderId: folder.Id, versions: 1);
        await env.SeedCollaboratorAsync(v1, viewer, CollaboratorAccessLevels.View);

        await Assert.ThrowsAsync<AppException>(() => svc.GetDiagramDetailAsync(env.BuildActor(owner), Guid.NewGuid()));
        await Assert.ThrowsAsync<AppException>(() => svc.GetDiagramDetailAsync(env.BuildActor(owner, overrideActive: false), v1.Id));
        await Assert.ThrowsAsync<AppException>(() => svc.GetDiagramDetailAsync(env.BuildActor(admin), v1.Id));
        await Assert.ThrowsAsync<AppException>(() => svc.GetDiagramDetailAsync(env.BuildActor(stranger), v1.Id));

        var ownerV0 = await svc.GetDiagramDetailAsync(env.BuildActor(owner), v0.Id);
        Assert.Null(ownerV0.Xml);
        Assert.False(ownerV0.Capabilities.CanExport);

        var viewerV1 = await svc.GetDiagramDetailAsync(env.BuildActor(viewer), v1.Id);
        Assert.NotNull(viewerV1.Xml);
        Assert.Null(viewerV1.FolderId);
        Assert.Equal(0, viewerV1.CollaboratorCount);
        Assert.False(viewerV1.CanEdit);
    }

    [Fact(DisplayName = "WB-DGM-08 SaveContentAsync 覆盖参数/缺失/权限/冲突作者回退/覆盖/20版淘汰")]
    public async Task SaveContentAsync_AllBranches()
    {
        await using var env = new WhiteBoxTestEnv();
        var svc = env.CreateDiagramService();
        var owner = await env.SeedUserAsync("lin", "林晓");
        var viewer = await env.SeedUserAsync("zhou");
        var stranger = await env.SeedUserAsync("stranger");
        var actor = env.BuildActor(owner);

        var v0 = await env.SeedDiagramAsync(owner, "新图", versions: 0);
        await env.SeedCollaboratorAsync(v0, viewer, CollaboratorAccessLevels.View);

        await Assert.ThrowsAsync<AppException>(() => svc.SaveContentAsync(actor, v0.Id, new SaveDiagramContentRequest(-1, false, "<mxfile/>", null, null)));
        await Assert.ThrowsAsync<AppException>(() => svc.SaveContentAsync(actor, v0.Id, new SaveDiagramContentRequest(0, false, null!, null, null)));
        await Assert.ThrowsAsync<AppException>(() => svc.SaveContentAsync(actor, v0.Id, new SaveDiagramContentRequest(0, false, "", null, null)));
        await Assert.ThrowsAsync<AppException>(() => svc.SaveContentAsync(actor, v0.Id, new SaveDiagramContentRequest(0, false, new string('x', DomainLimits.MaxXmlBytes + 1), null, null)));
        await Assert.ThrowsAsync<AppException>(() => svc.SaveContentAsync(actor, v0.Id, new SaveDiagramContentRequest(0, false, "<mxfile/>", null, "bad-thumb")));
        await Assert.ThrowsAsync<AppException>(() => svc.SaveContentAsync(actor, Guid.NewGuid(), new SaveDiagramContentRequest(0, false, "<mxfile/>", null, null)));
        await Assert.ThrowsAsync<AppException>(() => svc.SaveContentAsync(env.BuildActor(stranger), v0.Id, new SaveDiagramContentRequest(0, false, "<mxfile/>", null, null)));
        await Assert.ThrowsAsync<AppException>(() => svc.SaveContentAsync(env.BuildActor(viewer), v0.Id, new SaveDiagramContentRequest(0, false, "<mxfile/>", null, null)));

        // v0 首次保存（新增 DiagramContent）-> v1；二次保存更新已有 DiagramContent
        var s1 = await svc.SaveContentAsync(actor, v0.Id, new SaveDiagramContentRequest(0, false, "<mxfile>v1</mxfile>", false, "data:image/svg+xml;base64,MQ=="));
        Assert.Equal(1, s1.CurrentVersion);
        Assert.False(s1.ShowGrid);

        var s2 = await svc.SaveContentAsync(actor, v0.Id, new SaveDiagramContentRequest(1, false, "<mxfile>v2</mxfile>", null, null));
        Assert.Equal(2, s2.CurrentVersion);

        // 版本冲突返回 lastAuthorName
        var exConflict = await Assert.ThrowsAsync<AppException>(() =>
            svc.SaveContentAsync(actor, v0.Id, new SaveDiagramContentRequest(1, false, "<mxfile>stale</mxfile>", null, null)));
        Assert.Equal(ErrorCodes.VersionConflict, exConflict.Code);
        Assert.Equal("林晓", ((VersionConflictDetailsDto)exConflict.Details!).LastAuthorName);

        // 删除最新历史记录模拟无历史作者行时兜底 "其他协作者"
        await env.Db.DiagramVersions.Where(v => v.DiagramId == v0.Id && v.VersionNumber == 2).ExecuteDeleteAsync();
        var exFallbackAuthor = await Assert.ThrowsAsync<AppException>(() =>
            svc.SaveContentAsync(actor, v0.Id, new SaveDiagramContentRequest(1, false, "<mxfile>stale</mxfile>", null, null)));
        Assert.Equal("其他协作者", ((VersionConflictDetailsDto)exFallbackAuthor.Details!).LastAuthorName);

        // forceOverwrite=true 强制覆盖并继续保存到 22 版验证 TrimHistoryVersionsAsync
        var cur = 2;
        for (var i = 3; i <= 22; i++)
        {
            var resp = await svc.SaveContentAsync(actor, v0.Id, new SaveDiagramContentRequest(cur - 1, true, $"<mxfile>v{i}</mxfile>", null, null));
            cur = resp.CurrentVersion;
        }

        Assert.Equal(22, cur);
        Assert.Equal(20, await env.Db.DiagramVersions.CountAsync(v => v.DiagramId == v0.Id));
    }

    [Fact(DisplayName = "WB-DGM-09 重命名/移动/复制/导出/回收站与摘要构建全分支")]
    public async Task RenameMoveCopyExportRecycleAndSummary_AllBranches()
    {
        await using var env = new WhiteBoxTestEnv();
        var svc = env.CreateDiagramService();
        var owner = await env.SeedUserAsync("lin");
        var folder = await env.SeedFolderAsync(owner, "目标夹", "terracotta");
        var actor = env.BuildActor(owner);

        var blank = await env.SeedDiagramAsync(owner, "空白图", versions: 0);
        // 标题仅含路径分隔符 '/' 时导出文件名兜底 "diagram.drawio"
        var slashDiagram = await env.SeedDiagramAsync(owner, "/", versions: 1);
        var noContent = await env.SeedDiagramAsync(owner, "缺内容", versions: 1, createContent: false);

        // 重命名（含 null 标题校验）与移动文件夹
        await Assert.ThrowsAsync<AppException>(() => svc.RenameDiagramAsync(actor, slashDiagram.Id, new RenameDiagramRequest(null!)));
        var renamed = await svc.RenameDiagramAsync(actor, slashDiagram.Id, new RenameDiagramRequest("/"));
        Assert.Equal("/", renamed.Title);
        var movedIn = await svc.MoveDiagramFolderAsync(actor, blank.Id, new MoveDiagramFolderRequest(folder.Id));
        Assert.Equal(folder.Id, movedIn.FolderId);
        Assert.Equal("目标夹", movedIn.FolderName);
        var movedRoot = await svc.MoveDiagramFolderAsync(actor, blank.Id, new MoveDiagramFolderRequest(null));
        Assert.Null(movedRoot.FolderId);

        // 复制：无 DiagramCreate 权限 403、复制空白图（v0）与已保存图（指定标题与缺省标题）
        await Assert.ThrowsAsync<AppException>(() =>
            svc.CopyDiagramAsync(env.BuildActor(owner, overridePermissions: [PermissionCodes.DiagramEditOwn]), blank.Id, null));
        var blankCopy = await svc.CopyDiagramAsync(actor, blank.Id, new CopyDiagramRequest("空白副本", folder.Id));
        Assert.Equal(0, blankCopy.CurrentVersion);
        Assert.Equal("terracotta", blankCopy.Theme);
        var autoCopy = await svc.CopyDiagramAsync(actor, slashDiagram.Id, null);
        Assert.Equal(1, autoCopy.CurrentVersion);

        // 导出：v0 报 DIAGRAM_NOT_SAVED、缺失 DiagramContent 报 DIAGRAM_NOT_SAVED、文件名全非法字符兜底 diagram.drawio
        var exUnsaved = await Assert.ThrowsAsync<AppException>(() => svc.ExportRawDrawioAsync(actor, blank.Id));
        Assert.Equal(ErrorCodes.DiagramNotSaved, exUnsaved.Code);
        var exNoContent = await Assert.ThrowsAsync<AppException>(() => svc.ExportRawDrawioAsync(actor, noContent.Id));
        Assert.Equal(ErrorCodes.DiagramNotSaved, exNoContent.Code);
        var (fileName, _) = await svc.ExportRawDrawioAsync(actor, slashDiagram.Id);
        Assert.Equal("diagram.drawio", fileName);

        // 移入回收站：撤销活跃分享链接并删除快照
        var link = new Domain.Entities.ShareLink
        {
            Id = Guid.NewGuid(),
            DiagramId = slashDiagram.Id,
            CreatedByOwnerId = owner.Id,
            Token = "tok-to-revoke",
            Mode = ShareModes.Latest,
            CreatedAt = env.Clock.UtcNow
        };
        env.Db.ShareLinks.Add(link);
        await env.Db.SaveChangesAsync();

        await svc.MoveToRecycleBinAsync(actor, slashDiagram.Id);
        env.Db.ChangeTracker.Clear();
        Assert.NotNull((await env.Db.Diagrams.FirstAsync(d => d.Id == slashDiagram.Id)).DeletedAt);
        Assert.NotNull((await env.Db.ShareLinks.FirstAsync(l => l.Id == link.Id)).RevokedAt);

        // BuildOwnerSummaryAsync：Folder 为 null 时从 DB 查目录名；图不存在时 counts == null 兜底
        var loadedWithoutFolder = await env.Db.Diagrams.AsNoTracking().FirstAsync(d => d.Id == blankCopy.Id);
        var summary = await svc.BuildOwnerSummaryAsync(actor, loadedWithoutFolder, CancellationToken.None);
        Assert.Equal("目标夹", summary.FolderName);
        var missingSummary = await svc.BuildOwnerSummaryAsync(actor, new Domain.Entities.Diagram { Id = Guid.NewGuid(), Title = "x" }, CancellationToken.None);
        Assert.Equal(0, missingSummary.ActiveShareLinkCount);
    }
}
