using FlowchartSystem.Application.Common;
using FlowchartSystem.Application.Security;
using FlowchartSystem.Domain.Constants;
using FlowchartSystem.WhiteBoxTests.TestDoubles;

namespace FlowchartSystem.WhiteBoxTests.Tests;

/// <summary>DiagramAccessGuard 第二层资源归属、协作与管理员隔离守卫的白盒测试。</summary>
public sealed class DiagramAccessGuardTests
{
    [Fact(DisplayName = "WB-GRD-01 ResolveActiveAccessAsync 覆盖停用/已删/所有者/管理员隔离/协作者/无关系")]
    public async Task ResolveActiveAccessAsync_AllBranches()
    {
        await using var env = new WhiteBoxTestEnv();
        var guard = env.CreateGuard();

        var owner = await env.SeedUserAsync("owner");
        var editor = await env.SeedUserAsync("editor");
        var viewer = await env.SeedUserAsync("viewer");
        var stranger = await env.SeedUserAsync("stranger");
        var admin = await env.SeedUserAsync("admin2", roles: [RoleCodes.User, RoleCodes.Admin]);

        var activeDiagram = await env.SeedDiagramAsync(owner, "活跃图");
        var recycledDiagram = await env.SeedDiagramAsync(owner, "回收图", deletedAt: env.Clock.UtcNow);
        await env.SeedCollaboratorAsync(activeDiagram, editor, CollaboratorAccessLevels.Edit);
        await env.SeedCollaboratorAsync(activeDiagram, viewer, CollaboratorAccessLevels.View);
        // 即使数据库中存在管理员协作脏数据，守卫也必须阻断管理员读取他人图（N1）
        await env.SeedCollaboratorAsync(activeDiagram, admin, CollaboratorAccessLevels.Edit);

        Assert.Null(await guard.ResolveActiveAccessAsync(env.BuildActor(owner, overrideActive: false), activeDiagram));
        Assert.Null(await guard.ResolveActiveAccessAsync(env.BuildActor(owner), recycledDiagram));
        Assert.Equal("owner", await guard.ResolveActiveAccessAsync(env.BuildActor(owner), activeDiagram));
        Assert.Null(await guard.ResolveActiveAccessAsync(env.BuildActor(admin), activeDiagram));
        Assert.Equal("edit", await guard.ResolveActiveAccessAsync(env.BuildActor(editor), activeDiagram));
        Assert.Equal("view", await guard.ResolveActiveAccessAsync(env.BuildActor(viewer), activeDiagram));
        Assert.Null(await guard.ResolveActiveAccessAsync(env.BuildActor(stranger), activeDiagram));
    }

    [Fact(DisplayName = "WB-GRD-02 EnsureCanReadActiveAsync 覆盖不存在/已回收/无权/有效返回")]
    public async Task EnsureCanReadActiveAsync_AllBranches()
    {
        await using var env = new WhiteBoxTestEnv();
        var guard = env.CreateGuard();
        var owner = await env.SeedUserAsync("owner");
        var stranger = await env.SeedUserAsync("stranger");
        var diagram = await env.SeedDiagramAsync(owner, "图1");
        var deleted = await env.SeedDiagramAsync(owner, "已删图", deletedAt: env.Clock.UtcNow);

        var exMissing = await Assert.ThrowsAsync<AppException>(() =>
            guard.EnsureCanReadActiveAsync(env.BuildActor(owner), Guid.NewGuid()));
        Assert.Equal(404, exMissing.StatusCode);

        var exDeleted = await Assert.ThrowsAsync<AppException>(() =>
            guard.EnsureCanReadActiveAsync(env.BuildActor(owner), deleted.Id));
        Assert.Equal(404, exDeleted.StatusCode);

        var exDenied = await Assert.ThrowsAsync<AppException>(() =>
            guard.EnsureCanReadActiveAsync(env.BuildActor(stranger), diagram.Id));
        Assert.Equal(ErrorCodes.ResourceAccessDenied, exDenied.Code);

        var (loaded, access) = await guard.EnsureCanReadActiveAsync(env.BuildActor(owner), diagram.Id);
        Assert.Equal(diagram.Id, loaded.Id);
        Assert.Equal("owner", access);
    }

    [Fact(DisplayName = "WB-GRD-03 EnsureCanEditActiveAsync 与 EnsureEditPermissionForAccess 全分支")]
    public async Task EnsureEditPermissionForAccess_AllBranches()
    {
        await using var env = new WhiteBoxTestEnv();
        var guard = env.CreateGuard();
        var owner = await env.SeedUserAsync("owner");
        var editor = await env.SeedUserAsync("editor");
        var admin = await env.SeedUserAsync("admin2", roles: [RoleCodes.User, RoleCodes.Admin]);
        var diagram = await env.SeedDiagramAsync(owner, "协作编辑图");
        await env.SeedCollaboratorAsync(diagram, editor, CollaboratorAccessLevels.Edit);

        var (_, accessOwner) = await guard.EnsureCanEditActiveAsync(env.BuildActor(owner), diagram.Id);
        Assert.Equal("owner", accessOwner);

        var (_, accessEditor) = await guard.EnsureCanEditActiveAsync(env.BuildActor(editor), diagram.Id);
        Assert.Equal("edit", accessEditor);

        var exOwnerNoPerm = Assert.Throws<AppException>(() =>
            guard.EnsureEditPermissionForAccess(env.BuildActor(owner, overridePermissions: []), "owner"));
        Assert.Equal(ErrorCodes.PermissionDenied, exOwnerNoPerm.Code);

        var exEditorNoPerm = Assert.Throws<AppException>(() =>
            guard.EnsureEditPermissionForAccess(env.BuildActor(editor, overridePermissions: []), CollaboratorAccessLevels.Edit));
        Assert.Equal(ErrorCodes.PermissionDenied, exEditorNoPerm.Code);

        var exAdminEdit = Assert.Throws<AppException>(() =>
            guard.EnsureEditPermissionForAccess(env.BuildActor(admin), CollaboratorAccessLevels.Edit));
        Assert.Equal(ErrorCodes.ResourceAccessDenied, exAdminEdit.Code);

        var exView = Assert.Throws<AppException>(() =>
            guard.EnsureEditPermissionForAccess(env.BuildActor(editor), CollaboratorAccessLevels.View));
        Assert.Equal(ErrorCodes.ResourceAccessDenied, exView.Code);
    }

    [Fact(DisplayName = "WB-GRD-04 EnsureActiveOwnerAsync 覆盖缺权限/不存在/已回收/非所有者/通过")]
    public async Task EnsureActiveOwnerAsync_AllBranches()
    {
        await using var env = new WhiteBoxTestEnv();
        var guard = env.CreateGuard();
        var owner = await env.SeedUserAsync("owner");
        var other = await env.SeedUserAsync("other");
        var diagram = await env.SeedDiagramAsync(owner, "自有图");
        var deleted = await env.SeedDiagramAsync(owner, "已删图", deletedAt: env.Clock.UtcNow);

        var exPerm = await Assert.ThrowsAsync<AppException>(() =>
            guard.EnsureActiveOwnerAsync(env.BuildActor(owner, overridePermissions: []), diagram.Id, PermissionCodes.DiagramShare));
        Assert.Equal(ErrorCodes.PermissionDenied, exPerm.Code);

        var exMissing = await Assert.ThrowsAsync<AppException>(() =>
            guard.EnsureActiveOwnerAsync(env.BuildActor(owner), Guid.NewGuid(), PermissionCodes.DiagramShare));
        Assert.Equal(404, exMissing.StatusCode);

        var exDeleted = await Assert.ThrowsAsync<AppException>(() =>
            guard.EnsureActiveOwnerAsync(env.BuildActor(owner), deleted.Id, PermissionCodes.DiagramShare));
        Assert.Equal(404, exDeleted.StatusCode);

        var exOther = await Assert.ThrowsAsync<AppException>(() =>
            guard.EnsureActiveOwnerAsync(env.BuildActor(other), diagram.Id, PermissionCodes.DiagramShare));
        Assert.Equal(ErrorCodes.ResourceAccessDenied, exOther.Code);

        var loaded = await guard.EnsureActiveOwnerAsync(env.BuildActor(owner), diagram.Id, PermissionCodes.DiagramShare);
        Assert.Equal(diagram.Id, loaded.Id);
    }

    [Fact(DisplayName = "WB-GRD-05 EnsureRecycledOwnerAsync 覆盖缺权限/不存在/未回收/超30天/非本人/通过")]
    public async Task EnsureRecycledOwnerAsync_AllBranches()
    {
        await using var env = new WhiteBoxTestEnv();
        var guard = env.CreateGuard();
        var owner = await env.SeedUserAsync("owner");
        var other = await env.SeedUserAsync("other");

        var active = await env.SeedDiagramAsync(owner, "活跃图");
        var expired = await env.SeedDiagramAsync(owner, "超期图", deletedAt: env.Clock.UtcNow.AddDays(-30));
        var valid = await env.SeedDiagramAsync(owner, "可还原图", deletedAt: env.Clock.UtcNow.AddDays(-5));

        var exPerm = await Assert.ThrowsAsync<AppException>(() =>
            guard.EnsureRecycledOwnerAsync(env.BuildActor(owner, overridePermissions: []), valid.Id, PermissionCodes.DiagramRestore));
        Assert.Equal(ErrorCodes.PermissionDenied, exPerm.Code);

        await Assert.ThrowsAsync<AppException>(() =>
            guard.EnsureRecycledOwnerAsync(env.BuildActor(owner), Guid.NewGuid(), PermissionCodes.DiagramRestore));
        await Assert.ThrowsAsync<AppException>(() =>
            guard.EnsureRecycledOwnerAsync(env.BuildActor(owner), active.Id, PermissionCodes.DiagramRestore));
        await Assert.ThrowsAsync<AppException>(() =>
            guard.EnsureRecycledOwnerAsync(env.BuildActor(owner), expired.Id, PermissionCodes.DiagramRestore));

        var exOther = await Assert.ThrowsAsync<AppException>(() =>
            guard.EnsureRecycledOwnerAsync(env.BuildActor(other), valid.Id, PermissionCodes.DiagramRestore));
        Assert.Equal(ErrorCodes.ResourceAccessDenied, exOther.Code);

        var loaded = await guard.EnsureRecycledOwnerAsync(env.BuildActor(owner), valid.Id, PermissionCodes.DiagramRestore);
        Assert.Equal(valid.Id, loaded.Id);
    }

    [Fact(DisplayName = "WB-GRD-06 BuildCapabilities 覆盖 owner/edit/view/admin 与 v0/v1 组合")]
    public async Task BuildCapabilities_AllCombinations()
    {
        await using var env = new WhiteBoxTestEnv();
        var owner = await env.SeedUserAsync("owner");
        var admin = await env.SeedUserAsync("admin2", roles: [RoleCodes.User, RoleCodes.Admin]);

        var ownerV0 = DiagramAccessGuard.BuildCapabilities(env.BuildActor(owner), "owner", 0);
        Assert.True(ownerV0.CanEdit);
        Assert.True(ownerV0.CanCopy);
        Assert.False(ownerV0.CanExport);
        Assert.True(ownerV0.CanManageShare);
        Assert.True(ownerV0.CanTransfer);
        Assert.True(ownerV0.CanDelete);

        var ownerV1 = DiagramAccessGuard.BuildCapabilities(env.BuildActor(owner), "owner", 1);
        Assert.True(ownerV1.CanExport);

        var ownerNoPerm = DiagramAccessGuard.BuildCapabilities(env.BuildActor(owner, overridePermissions: []), "owner", 1);
        Assert.False(ownerNoPerm.CanEdit);
        Assert.False(ownerNoPerm.CanCopy);
        Assert.False(ownerNoPerm.CanManageShare);
        Assert.False(ownerNoPerm.CanTransfer);
        Assert.False(ownerNoPerm.CanDelete);

        var editor = DiagramAccessGuard.BuildCapabilities(env.BuildActor(owner), CollaboratorAccessLevels.Edit, 1);
        Assert.True(editor.CanEdit);
        Assert.True(editor.CanCopy);
        Assert.True(editor.CanExport);
        Assert.False(editor.CanManageShare);
        Assert.False(editor.CanTransfer);
        Assert.False(editor.CanDelete);

        var editorNoCreate = DiagramAccessGuard.BuildCapabilities(
            env.BuildActor(owner, overridePermissions: [PermissionCodes.DiagramEditShared]),
            CollaboratorAccessLevels.Edit,
            1);
        Assert.True(editorNoCreate.CanEdit);
        Assert.False(editorNoCreate.CanCopy);

        var adminCollab = DiagramAccessGuard.BuildCapabilities(env.BuildActor(admin), CollaboratorAccessLevels.Edit, 1);
        Assert.False(adminCollab.CanEdit);

        var viewer = DiagramAccessGuard.BuildCapabilities(env.BuildActor(owner), CollaboratorAccessLevels.View, 1);
        Assert.False(viewer.CanEdit);
        Assert.False(viewer.CanExport);
    }
}
