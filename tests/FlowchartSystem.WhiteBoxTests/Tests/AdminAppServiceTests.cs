using FlowchartSystem.Application.Common;
using FlowchartSystem.Application.DTOs;
using FlowchartSystem.Domain.Constants;
using FlowchartSystem.WhiteBoxTests.TestDoubles;
using Microsoft.EntityFrameworkCore;

namespace FlowchartSystem.WhiteBoxTests.Tests;

/// <summary>AdminAppService 用户管理、角色权限矩阵、全站元数据隔离与审计日志检索白盒测试。</summary>
public sealed class AdminAppServiceTests
{
    [Fact(DisplayName = "WB-ADM-01 ListUsersAsync 覆盖关键字/状态/角色筛选与空角色兜底指标")]
    public async Task ListUsersAsync_AllFiltersAndEmptyMetricsFallback()
    {
        await using var env = new WhiteBoxTestEnv();
        var svc = env.CreateAdminService();
        await env.SeedUserAsync("lin", "林晓", isActive: true, roles: [RoleCodes.User]);
        await env.SeedUserAsync("dis", "停用员", isActive: false, roles: [RoleCodes.User]);
        await env.SeedUserAsync("adm", "管理员", isActive: true, roles: [RoleCodes.User, RoleCodes.Admin]);

        var all = await svc.ListUsersAsync(null, null, null, page: 0, pageSize: 0);
        Assert.Equal(3, all.Summary.TotalCount);
        Assert.Equal(2, all.Summary.ActiveCount);
        Assert.Equal(1, all.Summary.InactiveCount);
        Assert.Equal(1, all.Summary.AdminCount);
        Assert.Equal(8, all.PageSize);

        Assert.Single((await svc.ListUsersAsync("林", "active", "User")).Items);
        Assert.Single((await svc.ListUsersAsync(null, "inactive", null)).Items);
        Assert.Single((await svc.ListUsersAsync(null, null, "Admin")).Items);
        Assert.Equal(3, (await svc.ListUsersAsync(null, "unknown", "Guest")).Items.Count);

        // 删除 Admin 角色行触发 metrics == null 兜底分支
        await env.Db.RolePermissions.Where(rp => rp.RoleCode == RoleCodes.Admin).ExecuteDeleteAsync();
        await env.Db.UserRoles.Where(ur => ur.RoleCode == RoleCodes.Admin).ExecuteDeleteAsync();
        await env.Db.Roles.Where(r => r.Code == RoleCodes.Admin).ExecuteDeleteAsync();
        var noMetrics = await svc.ListUsersAsync(null, null, null);
        Assert.Equal(0, noMetrics.Summary.TotalCount);
    }

    [Fact(DisplayName = "WB-ADM-02 CreateUserAsync 覆盖账号/姓名/密码/角色归一化与重名冲突")]
    public async Task CreateUserAsync_AllBranches()
    {
        await using var env = new WhiteBoxTestEnv();
        var svc = env.CreateAdminService();
        var admin = await env.SeedUserAsync("adm", roles: [RoleCodes.User, RoleCodes.Admin]);
        var actor = env.BuildActor(admin);

        // 非法账号 / 姓名 / 密码（含 null 分支）
        await Assert.ThrowsAsync<AppException>(() => svc.CreateUserAsync(actor, new AdminCreateUserRequest(null!, "名", "Pass1234!", null)));
        await Assert.ThrowsAsync<AppException>(() => svc.CreateUserAsync(actor, new AdminCreateUserRequest("valid1", null!, "Pass1234!", null)));
        await Assert.ThrowsAsync<AppException>(() => svc.CreateUserAsync(actor, new AdminCreateUserRequest("valid1", "名", null!, null)));
        await Assert.ThrowsAsync<AppException>(() => svc.CreateUserAsync(actor, new AdminCreateUserRequest("ab", "名", "Pass1234!", null)));
        await Assert.ThrowsAsync<AppException>(() => svc.CreateUserAsync(actor, new AdminCreateUserRequest("bad-name", "名", "Pass1234!", null)));
        await Assert.ThrowsAsync<AppException>(() => svc.CreateUserAsync(actor, new AdminCreateUserRequest("valid1", " ", "Pass1234!", null)));
        await Assert.ThrowsAsync<AppException>(() => svc.CreateUserAsync(actor, new AdminCreateUserRequest("valid1", new string('名', 25), "Pass1234!", null)));
        await Assert.ThrowsAsync<AppException>(() => svc.CreateUserAsync(actor, new AdminCreateUserRequest("valid1", "名", "1234567", null)));
        await Assert.ThrowsAsync<AppException>(() => svc.CreateUserAsync(actor, new AdminCreateUserRequest("valid1", "名", new string('p', 65), null)));

        // 角色归一化全分支：空集合、含空白集合（不触发非User/Admin，触发 !Contains(User)）、含Guest
        await Assert.ThrowsAsync<AppException>(() => svc.CreateUserAsync(actor, new AdminCreateUserRequest("valid1", "名", "Pass1234!", [])));
        await Assert.ThrowsAsync<AppException>(() => svc.CreateUserAsync(actor, new AdminCreateUserRequest("valid1", "名", "Pass1234!", ["   "])));
        await Assert.ThrowsAsync<AppException>(() => svc.CreateUserAsync(actor, new AdminCreateUserRequest("valid1", "名", "Pass1234!", [RoleCodes.Guest])));

        // null roles 默认 User；仅传 ["Admin"] 自动补齐 User
        var u1 = await svc.CreateUserAsync(actor, new AdminCreateUserRequest(" USER_ONE ", "用户一", "Pass1234!", null));
        Assert.Equal("user_one", u1.Username);
        Assert.Equal([RoleCodes.User], u1.Roles);

        var u2 = await svc.CreateUserAsync(actor, new AdminCreateUserRequest("admin_two", "管理二", "Pass1234!", [RoleCodes.Admin]));
        Assert.Equal([RoleCodes.User, RoleCodes.Admin], u2.Roles);

        // 重名冲突
        var exDup = await Assert.ThrowsAsync<AppException>(() =>
            svc.CreateUserAsync(actor, new AdminCreateUserRequest("user_one", "重名", "Pass1234!", null)));
        Assert.Equal(ErrorCodes.DuplicateResource, exDup.Code);
    }

    [Fact(DisplayName = "WB-ADM-03 UpdateUserStatusAsync、ResetUserPasswordAsync 与 AssignUserRolesAsync 全分支")]
    public async Task UserStatusPasswordAndRoles_AllBranches()
    {
        await using var env = new WhiteBoxTestEnv();
        var svc = env.CreateAdminService();
        var admin = await env.SeedUserAsync("adm", roles: [RoleCodes.User, RoleCodes.Admin]);
        var target = await env.SeedUserAsync("lin", password: "OldPass123!");
        var adminSession = await env.SeedSessionAsync(admin, "adm-tok");
        var targetSession = await env.SeedSessionAsync(target, "lin-tok");
        var actor = env.BuildActor(admin, sessionId: adminSession.Id);

        // 停用本人拒绝、不存在 404、停用他人吊销会话、启用他人恢复
        Assert.Equal(ErrorCodes.SelfOperationForbidden,
            (await Assert.ThrowsAsync<AppException>(() => svc.UpdateUserStatusAsync(actor, admin.Id, new AdminUpdateUserStatusRequest(false)))).Code);
        await Assert.ThrowsAsync<AppException>(() => svc.UpdateUserStatusAsync(actor, Guid.NewGuid(), new AdminUpdateUserStatusRequest(false)));

        var disabled = await svc.UpdateUserStatusAsync(actor, target.Id, new AdminUpdateUserStatusRequest(false));
        Assert.False(disabled.IsActive);
        env.Db.ChangeTracker.Clear();
        Assert.NotNull((await env.Db.UserSessions.FirstAsync(s => s.Id == targetSession.Id)).RevokedAt);

        var enabled = await svc.UpdateUserStatusAsync(actor, target.Id, new AdminUpdateUserStatusRequest(true));
        Assert.True(enabled.IsActive);

        // 重置密码：null / 长度越界 / 不存在 / 重置他人踢下线 / 重置自身保留会话
        await Assert.ThrowsAsync<AppException>(() => svc.ResetUserPasswordAsync(actor, target.Id, new AdminResetPasswordRequest(null!)));
        await Assert.ThrowsAsync<AppException>(() => svc.ResetUserPasswordAsync(actor, target.Id, new AdminResetPasswordRequest("short")));
        await Assert.ThrowsAsync<AppException>(() => svc.ResetUserPasswordAsync(actor, Guid.NewGuid(), new AdminResetPasswordRequest("ValidPass1!")));
        var targetSession2 = await env.SeedSessionAsync(target, "lin-tok-2");
        await svc.ResetUserPasswordAsync(actor, target.Id, new AdminResetPasswordRequest("ResetPass1!"));
        await svc.ResetUserPasswordAsync(actor, admin.Id, new AdminResetPasswordRequest("AdminReset1!"));
        env.Db.ChangeTracker.Clear();
        Assert.NotNull((await env.Db.UserSessions.FirstAsync(s => s.Id == targetSession2.Id)).RevokedAt);
        Assert.Null((await env.Db.UserSessions.FirstAsync(s => s.Id == adminSession.Id)).RevokedAt);

        // 分配角色：不可移除本人 Admin / 不存在 404 / 成功授予与收回
        Assert.Equal(ErrorCodes.SelfOperationForbidden,
            (await Assert.ThrowsAsync<AppException>(() => svc.AssignUserRolesAsync(actor, admin.Id, new AdminAssignRolesRequest([RoleCodes.User])))).Code);
        await Assert.ThrowsAsync<AppException>(() => svc.AssignUserRolesAsync(actor, Guid.NewGuid(), new AdminAssignRolesRequest([RoleCodes.User])));
        var promoted = await svc.AssignUserRolesAsync(actor, target.Id, new AdminAssignRolesRequest([RoleCodes.User, RoleCodes.Admin]));
        Assert.Equal([RoleCodes.User, RoleCodes.Admin], promoted.Roles);
    }

    [Fact(DisplayName = "WB-ADM-04 GetRolesMatrixAsync 与 UpdateRolePermissionsAsync 全分支与缓存失效")]
    public async Task RolePermissions_AllBranches()
    {
        await using var env = new WhiteBoxTestEnv();
        var svc = env.CreateAdminService();
        var admin = await env.SeedUserAsync("adm", roles: [RoleCodes.User, RoleCodes.Admin]);
        var actor = env.BuildActor(admin);

        var matrix = await svc.GetRolesMatrixAsync();
        Assert.Equal(3, matrix.Roles.Count);
        Assert.Equal(11, matrix.PermissionCatalog.Count);

        await Assert.ThrowsAsync<AppException>(() =>
            svc.UpdateRolePermissionsAsync(actor, "Ghost", new AdminUpdateRolePermissionsRequest([])));
        await Assert.ThrowsAsync<AppException>(() =>
            svc.UpdateRolePermissionsAsync(actor, RoleCodes.User, new AdminUpdateRolePermissionsRequest([PermissionCodes.AdminUserManage])));
        Assert.Equal(ErrorCodes.SelfOperationForbidden,
            (await Assert.ThrowsAsync<AppException>(() =>
                svc.UpdateRolePermissionsAsync(actor, RoleCodes.Admin, new AdminUpdateRolePermissionsRequest([PermissionCodes.DiagramCreate])))).Code);

        // 关闭 Guest 权限再恢复，核验日志写入与缓存失效次数
        var off = await svc.UpdateRolePermissionsAsync(actor, RoleCodes.Guest, new AdminUpdateRolePermissionsRequest(null!));
        Assert.Empty(off.EnabledPermissions);
        // 再次传空列表（无变化）不新增日志
        await svc.UpdateRolePermissionsAsync(actor, RoleCodes.Guest, new AdminUpdateRolePermissionsRequest([]));
        var on = await svc.UpdateRolePermissionsAsync(actor, RoleCodes.Guest, new AdminUpdateRolePermissionsRequest([PermissionCodes.DiagramViewShared]));
        Assert.Single(on.EnabledPermissions);

        Assert.Equal(3, env.PermissionCache.InvalidateCount);
        Assert.Equal(1, await env.Db.AuditLogs.CountAsync(l => l.Action == AuditActions.DisableRolePermission));
        Assert.Equal(1, await env.Db.AuditLogs.CountAsync(l => l.Action == AuditActions.EnableRolePermission));
    }

    [Fact(DisplayName = "WB-ADM-05 ListDiagramMetadataAsync 与 ListAuditLogsAsync 筛选与边界全分支")]
    public async Task MetadataAndAuditLogs_AllFilters()
    {
        await using var env = new WhiteBoxTestEnv();
        var svc = env.CreateAdminService();
        var lin = await env.SeedUserAsync("lin", "林晓");
        var admin = await env.SeedUserAsync("adm", "管理员", roles: [RoleCodes.User, RoleCodes.Admin]);

        await env.SeedDiagramAsync(lin, "活跃图");
        await env.SeedDiagramAsync(lin, "回收中", deletedAt: env.Clock.UtcNow.AddDays(-2));
        await env.SeedDiagramAsync(lin, "已超期", deletedAt: env.Clock.UtcNow.AddDays(-30));

        Assert.Equal(2, (await svc.ListDiagramMetadataAsync(null, null, page: 0, pageSize: 0)).Total);
        Assert.Single((await svc.ListDiagramMetadataAsync("林", "active")).Items);
        Assert.Single((await svc.ListDiagramMetadataAsync("lin", "recycled")).Items);

        env.Db.AuditLogs.Add(new Domain.Entities.AuditLog
        {
            Id = Guid.NewGuid(),
            OperatorId = lin.Id,
            OperatorUsername = lin.Username,
            OperatorName = lin.Name,
            Action = AuditActions.SaveDiagram,
            Target = "活跃图",
            CreatedAt = env.Clock.UtcNow
        });
        await env.Db.SaveChangesAsync();

        await Assert.ThrowsAsync<AppException>(() => svc.ListAuditLogsAsync(null, null, null, "bad", null));
        await Assert.ThrowsAsync<AppException>(() => svc.ListAuditLogsAsync(null, null, null, null, "bad"));
        await Assert.ThrowsAsync<AppException>(() => svc.ListAuditLogsAsync(null, null, null, "2026-12-20", "2026-12-10"));

        var logs = await svc.ListAuditLogsAsync("lin", "保存", AuditActions.SaveDiagram, "2026-12-18", "2026-12-18", page: 0, pageSize: 0);
        Assert.Single(logs.Items);
        Assert.Equal(8, logs.PageSize);
    }
}
