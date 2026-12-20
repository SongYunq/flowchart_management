using FlowchartSystem.Application.Common;
using FlowchartSystem.Application.DTOs;
using FlowchartSystem.Domain.Constants;
using FlowchartSystem.Domain.Entities;
using FlowchartSystem.WhiteBoxTests.TestDoubles;
using Microsoft.EntityFrameworkCore;

namespace FlowchartSystem.WhiteBoxTests.Tests;

/// <summary>ShareAppService 分享链接、T7五步防线、共享副本清理、协作者管理与所有权转交白盒测试。</summary>
public sealed class ShareAppServiceTests
{
    [Fact(DisplayName = "WB-SHR-01 CreateShareLinkAsync 与 ListShareLinksAsync 覆盖全校验与固定副本复用")]
    public async Task CreateAndListShareLinks_AllBranches()
    {
        await using var env = new WhiteBoxTestEnv();
        var svc = env.CreateShareService();
        var owner = await env.SeedUserAsync("lin");
        var other = await env.SeedUserAsync("chen");
        var actor = env.BuildActor(owner);

        var blank = await env.SeedDiagramAsync(owner, "空白图", versions: 0);
        var saved = await env.SeedDiagramAsync(owner, "已存图", versions: 2);

        // v0 禁止分享
        var exUnsaved = await Assert.ThrowsAsync<AppException>(() =>
            svc.CreateShareLinkAsync(actor, blank.Id, new CreateShareLinkRequest(ShareModes.Latest, null, null)));
        Assert.Equal(ErrorCodes.DiagramNotSaved, exUnsaved.Code);

        // 非法 mode / null mode / 过期时间 <= now / fixed 缺版本号 / fixed 版本不存在
        await Assert.ThrowsAsync<AppException>(() =>
            svc.CreateShareLinkAsync(actor, saved.Id, new CreateShareLinkRequest(null!, null, null)));
        await Assert.ThrowsAsync<AppException>(() =>
            svc.CreateShareLinkAsync(actor, saved.Id, new CreateShareLinkRequest("bad", null, null)));
        await Assert.ThrowsAsync<AppException>(() =>
            svc.CreateShareLinkAsync(actor, saved.Id, new CreateShareLinkRequest(ShareModes.Latest, null, env.Clock.UtcNow)));
        await Assert.ThrowsAsync<AppException>(() =>
            svc.CreateShareLinkAsync(actor, saved.Id, new CreateShareLinkRequest(ShareModes.Fixed, null, null)));
        await Assert.ThrowsAsync<AppException>(() =>
            svc.CreateShareLinkAsync(actor, saved.Id, new CreateShareLinkRequest(ShareModes.Fixed, 99, null)));

        // fixed 首次建副本 + 第二次复用同一副本 + latest + 已过期链接状态展示
        var f1 = await svc.CreateShareLinkAsync(actor, saved.Id, new CreateShareLinkRequest(ShareModes.Fixed, 1, null));
        var f2 = await svc.CreateShareLinkAsync(actor, saved.Id, new CreateShareLinkRequest(ShareModes.Fixed, 1, env.Clock.UtcNow.AddDays(1)));
        var latest = await svc.CreateShareLinkAsync(actor, saved.Id, new CreateShareLinkRequest(ShareModes.Latest, null, null));
        Assert.Equal(ShareLinkStatuses.Active, f1.Status);
        Assert.Equal(ShareLinkStatuses.Active, f2.Status);
        Assert.Equal(ShareLinkStatuses.Active, latest.Status);
        Assert.Equal(1, await env.Db.ShareSnapshots.CountAsync(s => s.DiagramId == saved.Id));

        // 模拟一条他人历史遗留链接（CreatedByOwnerId != owner.Id）不被当前所有者列出
        env.Db.ShareLinks.Add(new ShareLink
        {
            Id = Guid.NewGuid(),
            DiagramId = saved.Id,
            CreatedByOwnerId = other.Id,
            Token = "prev-owner-link",
            Mode = ShareModes.Latest,
            CreatedAt = env.Clock.UtcNow
        });
        await env.Db.SaveChangesAsync();

        var listed = await svc.ListShareLinksAsync(actor, saved.Id);
        Assert.Equal(3, listed.Items.Count);
    }

    [Fact(DisplayName = "WB-SHR-02 RevokeShareLinkAsync 覆盖不存在/幂等撤销/共享副本保留与最后引用清理")]
    public async Task RevokeShareLinkAsync_AllBranches()
    {
        await using var env = new WhiteBoxTestEnv();
        var svc = env.CreateShareService();
        var owner = await env.SeedUserAsync("lin");
        var actor = env.BuildActor(owner);
        var diagram = await env.SeedDiagramAsync(owner, "分享图", versions: 1);

        await Assert.ThrowsAsync<AppException>(() => svc.RevokeShareLinkAsync(actor, diagram.Id, Guid.NewGuid()));

        var l1 = await svc.CreateShareLinkAsync(actor, diagram.Id, new CreateShareLinkRequest(ShareModes.Fixed, 1, null));
        var l2 = await svc.CreateShareLinkAsync(actor, diagram.Id, new CreateShareLinkRequest(ShareModes.Fixed, 1, null));

        // 撤销第一条：l2 仍有效，共享副本保留
        await svc.RevokeShareLinkAsync(actor, diagram.Id, l1.Id);
        Assert.Equal(1, await env.Db.ShareSnapshots.CountAsync(s => s.DiagramId == diagram.Id));

        // 重复撤销 l1 不改写原 RevokedAt
        var firstRevoked = (await env.Db.ShareLinks.AsNoTracking().FirstAsync(x => x.Id == l1.Id)).RevokedAt;
        env.Clock.Advance(TimeSpan.FromMinutes(5));
        await svc.RevokeShareLinkAsync(actor, diagram.Id, l1.Id);
        Assert.Equal(firstRevoked, (await env.Db.ShareLinks.AsNoTracking().FirstAsync(x => x.Id == l1.Id)).RevokedAt);

        // 撤销最后一条 l2：孤儿共享副本立即清理
        await svc.RevokeShareLinkAsync(actor, diagram.Id, l2.Id);
        Assert.Equal(0, await env.Db.ShareSnapshots.CountAsync(s => s.DiagramId == diagram.Id));
    }

    [Fact(DisplayName = "WB-SHR-03 GetSharedDiagramByTokenAsync 覆盖 T7 全部失败分支与成功计数")]
    public async Task GetSharedDiagramByTokenAsync_AllBranches()
    {
        await using var env = new WhiteBoxTestEnv();
        var svc = env.CreateShareService();
        var owner = await env.SeedUserAsync("lin");
        var actor = env.BuildActor(owner);

        var diagram = await env.SeedDiagramAsync(owner, "公开分享图", versions: 2);
        var fixedLink = await svc.CreateShareLinkAsync(actor, diagram.Id, new CreateShareLinkRequest(ShareModes.Fixed, 1, env.Clock.UtcNow.AddMinutes(10)));
        var latestLink = await svc.CreateShareLinkAsync(actor, diagram.Id, new CreateShareLinkRequest(ShareModes.Latest, null, env.Clock.UtcNow.AddMinutes(10)));
        var revokedLink = await svc.CreateShareLinkAsync(actor, diagram.Id, new CreateShareLinkRequest(ShareModes.Latest, null, null));
        await svc.RevokeShareLinkAsync(actor, diagram.Id, revokedLink.Id);

        // 1. 正常 fixed 与 latest 读取并递增访问次数
        var fixedView = await svc.GetSharedDiagramByTokenAsync(fixedLink.Token);
        Assert.Equal(1, fixedView.VersionNumber);
        Assert.Contains("-v1", fixedView.Xml);

        var latestView = await svc.GetSharedDiagramByTokenAsync(latestLink.Token);
        Assert.Equal(2, latestView.VersionNumber);
        Assert.Contains("-v2", latestView.Xml);
        Assert.Equal(1, (await env.Db.ShareLinks.AsNoTracking().FirstAsync(l => l.Id == latestLink.Id)).VisitCount);

        // 2. Guest 权限关闭 -> 403
        env.PermissionCache.SetRolePermissions(RoleCodes.Guest);
        var exGuestOff = await Assert.ThrowsAsync<AppException>(() => svc.GetSharedDiagramByTokenAsync(latestLink.Token));
        Assert.Equal(ErrorCodes.PermissionDenied, exGuestOff.Code);
        env.PermissionCache.SetRolePermissions(RoleCodes.Guest, PermissionCodes.DiagramViewShared);

        // 3. 空/未知/已撤销令牌 -> 404 SHARE_LINK_INVALID
        Assert.Equal(ErrorCodes.ShareLinkInvalid, (await Assert.ThrowsAsync<AppException>(() => svc.GetSharedDiagramByTokenAsync(null))).Code);
        Assert.Equal(ErrorCodes.ShareLinkInvalid, (await Assert.ThrowsAsync<AppException>(() => svc.GetSharedDiagramByTokenAsync("   "))).Code);
        Assert.Equal(ErrorCodes.ShareLinkInvalid, (await Assert.ThrowsAsync<AppException>(() => svc.GetSharedDiagramByTokenAsync("missing"))).Code);
        Assert.Equal(ErrorCodes.ShareLinkInvalid, (await Assert.ThrowsAsync<AppException>(() => svc.GetSharedDiagramByTokenAsync(revokedLink.Token))).Code);

        // 4. 构造 fixed 模式但 Snapshot 丢失的异常链接 -> 404
        var brokenFixed = new ShareLink
        {
            Id = Guid.NewGuid(),
            DiagramId = diagram.Id,
            CreatedByOwnerId = owner.Id,
            Token = "broken-fixed-token",
            Mode = ShareModes.Fixed,
            FixedVersion = 1,
            SnapshotId = null,
            CreatedAt = env.Clock.UtcNow
        };
        env.Db.ShareLinks.Add(brokenFixed);
        await env.Db.SaveChangesAsync();
        Assert.Equal(ErrorCodes.ShareLinkInvalid, (await Assert.ThrowsAsync<AppException>(() => svc.GetSharedDiagramByTokenAsync(brokenFixed.Token))).Code);

        // 5. latest 模式但 DiagramContent 缺失 -> 404
        var noContentDiagram = await env.SeedDiagramAsync(owner, "无内容图", versions: 1, createContent: false);
        var noContentLink = await svc.CreateShareLinkAsync(actor, noContentDiagram.Id, new CreateShareLinkRequest(ShareModes.Latest, null, null));
        Assert.Equal(ErrorCodes.ShareLinkInvalid, (await Assert.ThrowsAsync<AppException>(() => svc.GetSharedDiagramByTokenAsync(noContentLink.Token))).Code);

        // 6. 所属图进入回收站 -> 404
        noContentDiagram.DeletedAt = env.Clock.UtcNow;
        await env.Db.SaveChangesAsync();
        Assert.Equal(ErrorCodes.ShareLinkInvalid, (await Assert.ThrowsAsync<AppException>(() => svc.GetSharedDiagramByTokenAsync(noContentLink.Token))).Code);

        // 7. 链接刚过期时触发 fixed 孤儿副本即时清理并 404
        env.Clock.Advance(TimeSpan.FromMinutes(20));
        Assert.Equal(ErrorCodes.ShareLinkInvalid, (await Assert.ThrowsAsync<AppException>(() => svc.GetSharedDiagramByTokenAsync(fixedLink.Token))).Code);
        Assert.Equal(0, await env.Db.ShareSnapshots.CountAsync(s => s.DiagramId == diagram.Id));
        Assert.Equal(ErrorCodes.ShareLinkInvalid, (await Assert.ThrowsAsync<AppException>(() => svc.GetSharedDiagramByTokenAsync(latestLink.Token))).Code);
    }

    [Fact(DisplayName = "WB-SHR-04 协作者列表/添加/修改/移除全校验与边界")]
    public async Task CollaboratorsCrud_AllBranches()
    {
        await using var env = new WhiteBoxTestEnv();
        var svc = env.CreateShareService();
        var owner = await env.SeedUserAsync("lin");
        var chen = await env.SeedUserAsync("chen");
        var disabled = await env.SeedUserAsync("dis", isActive: false);
        var admin = await env.SeedUserAsync("admin2", roles: [RoleCodes.User, RoleCodes.Admin]);
        // 手动构造仅带 Guest 角色的异常账号测试无 User 角色分支
        var guestOnly = await env.SeedUserAsync("guestonly", roles: [RoleCodes.Guest]);

        var diagram = await env.SeedDiagramAsync(owner, "协作图");
        var actor = env.BuildActor(owner);

        await Assert.ThrowsAsync<AppException>(() =>
            svc.AddCollaboratorAsync(actor, diagram.Id, new AddCollaboratorRequest(chen.Id, null!)));
        await Assert.ThrowsAsync<AppException>(() =>
            svc.AddCollaboratorAsync(actor, diagram.Id, new AddCollaboratorRequest(chen.Id, "owner")));
        await Assert.ThrowsAsync<AppException>(() =>
            svc.AddCollaboratorAsync(actor, diagram.Id, new AddCollaboratorRequest(owner.Id, "view")));
        await Assert.ThrowsAsync<AppException>(() =>
            svc.AddCollaboratorAsync(actor, diagram.Id, new AddCollaboratorRequest(Guid.NewGuid(), "view")));
        await Assert.ThrowsAsync<AppException>(() =>
            svc.AddCollaboratorAsync(actor, diagram.Id, new AddCollaboratorRequest(disabled.Id, "view")));
        await Assert.ThrowsAsync<AppException>(() =>
            svc.AddCollaboratorAsync(actor, diagram.Id, new AddCollaboratorRequest(admin.Id, "view")));
        await Assert.ThrowsAsync<AppException>(() =>
            svc.AddCollaboratorAsync(actor, diagram.Id, new AddCollaboratorRequest(guestOnly.Id, "view")));

        var added = await svc.AddCollaboratorAsync(actor, diagram.Id, new AddCollaboratorRequest(chen.Id, " VIEW "));
        Assert.Equal("view", added.AccessLevel);

        await Assert.ThrowsAsync<AppException>(() =>
            svc.AddCollaboratorAsync(actor, diagram.Id, new AddCollaboratorRequest(chen.Id, "edit")));

        Assert.Single((await svc.ListCollaboratorsAsync(actor, diagram.Id)).Items);

        await Assert.ThrowsAsync<AppException>(() =>
            svc.UpdateCollaboratorAsync(actor, diagram.Id, chen.Id, new UpdateCollaboratorRequest(null!)));
        await Assert.ThrowsAsync<AppException>(() =>
            svc.UpdateCollaboratorAsync(actor, diagram.Id, chen.Id, new UpdateCollaboratorRequest("bad")));
        await Assert.ThrowsAsync<AppException>(() =>
            svc.UpdateCollaboratorAsync(actor, diagram.Id, Guid.NewGuid(), new UpdateCollaboratorRequest("edit")));
        var updated = await svc.UpdateCollaboratorAsync(actor, diagram.Id, chen.Id, new UpdateCollaboratorRequest("edit"));
        Assert.Equal("edit", updated.AccessLevel);

        await Assert.ThrowsAsync<AppException>(() => svc.RemoveCollaboratorAsync(actor, diagram.Id, Guid.NewGuid()));
        await svc.RemoveCollaboratorAsync(actor, diagram.Id, chen.Id);
        Assert.Empty((await svc.ListCollaboratorsAsync(actor, diagram.Id)).Items);
    }

    [Fact(DisplayName = "WB-SHR-05 TransferOwnershipAsync 覆盖校验/普通转交/双角色管理员转交不留协作者")]
    public async Task TransferOwnershipAsync_AllBranches()
    {
        await using var env = new WhiteBoxTestEnv();
        var svc = env.CreateShareService();
        var owner = await env.SeedUserAsync("lin");
        var receiver = await env.SeedUserAsync("chen");
        var disabled = await env.SeedUserAsync("dis", isActive: false);
        var admin = await env.SeedUserAsync("admin2", roles: [RoleCodes.User, RoleCodes.Admin]);

        var folder = await env.SeedFolderAsync(owner, "原夹");
        var diagram = await env.SeedDiagramAsync(owner, "转交图", folderId: folder.Id, versions: 1);
        await env.SeedDiagramAsync(receiver, "冲突图");
        var dupDiagram = await env.SeedDiagramAsync(owner, "冲突图");
        await env.SeedCollaboratorAsync(diagram, receiver, CollaboratorAccessLevels.View);
        await svc.CreateShareLinkAsync(env.BuildActor(owner), diagram.Id, new CreateShareLinkRequest(ShareModes.Fixed, 1, null));

        var ownerActor = env.BuildActor(owner);
        await Assert.ThrowsAsync<AppException>(() => svc.TransferOwnershipAsync(ownerActor, diagram.Id, new TransferOwnershipRequest(owner.Id)));
        await Assert.ThrowsAsync<AppException>(() => svc.TransferOwnershipAsync(ownerActor, diagram.Id, new TransferOwnershipRequest(Guid.NewGuid())));
        await Assert.ThrowsAsync<AppException>(() => svc.TransferOwnershipAsync(ownerActor, diagram.Id, new TransferOwnershipRequest(disabled.Id)));
        await Assert.ThrowsAsync<AppException>(() => svc.TransferOwnershipAsync(ownerActor, diagram.Id, new TransferOwnershipRequest(admin.Id)));
        await Assert.ThrowsAsync<AppException>(() => svc.TransferOwnershipAsync(ownerActor, dupDiagram.Id, new TransferOwnershipRequest(receiver.Id)));

        // 普通所有者转交：脱离原文件夹、接收方移出协作者、原主变为 edit、撤销全部链接与快照
        var transferred = await svc.TransferOwnershipAsync(ownerActor, diagram.Id, new TransferOwnershipRequest(receiver.Id));
        Assert.Equal(receiver.Id, transferred.NewOwner.Id);

        env.Db.ChangeTracker.Clear();
        var reloaded = await env.Db.Diagrams.FirstAsync(d => d.Id == diagram.Id);
        Assert.Equal(receiver.Id, reloaded.OwnerId);
        Assert.Null(reloaded.FolderId);
        Assert.Equal(0, await env.Db.ShareSnapshots.CountAsync(s => s.DiagramId == diagram.Id));
        Assert.All(await env.Db.ShareLinks.Where(l => l.DiagramId == diagram.Id).ToListAsync(), l => Assert.NotNull(l.RevokedAt));
        var collabs = await env.Db.DiagramCollaborators.Where(c => c.DiagramId == diagram.Id).ToListAsync();
        Assert.Single(collabs);
        Assert.Equal(owner.Id, collabs[0].UserId);
        Assert.Equal(CollaboratorAccessLevels.Edit, collabs[0].Access);

        // 双角色管理员转交本人图（需临时具备 transfer 权限点）：严禁将管理员加回协作者（!actor.IsAdmin）
        var adminDiagram = await env.SeedDiagramAsync(admin, "管理员自制图");
        var adminActor = env.BuildActor(admin, overridePermissions: [PermissionCodes.DiagramTransfer]);
        await svc.TransferOwnershipAsync(adminActor, adminDiagram.Id, new TransferOwnershipRequest(receiver.Id));
        Assert.Empty(await env.Db.DiagramCollaborators.Where(c => c.DiagramId == adminDiagram.Id).ToListAsync());
    }
}
