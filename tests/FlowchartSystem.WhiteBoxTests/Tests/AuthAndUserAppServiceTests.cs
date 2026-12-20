using FlowchartSystem.Application.Common;
using FlowchartSystem.Application.DTOs;
using FlowchartSystem.Domain.Constants;
using FlowchartSystem.WhiteBoxTests.TestDoubles;
using Microsoft.EntityFrameworkCore;

namespace FlowchartSystem.WhiteBoxTests.Tests;

/// <summary>AuthAndUserAppService 认证、会话、密码、偏好与候选人检索白盒测试。</summary>
public sealed class AuthAndUserAppServiceTests
{
    [Theory(DisplayName = "WB-AUTH-01 LoginAsync 空账号或空密码校验")]
    [InlineData(null, "User1234!")]
    [InlineData("   ", "User1234!")]
    [InlineData("lin", null)]
    [InlineData("lin", "")]
    public async Task LoginAsync_EmptyInputs_ThrowsBadRequest(string? username, string? password)
    {
        await using var env = new WhiteBoxTestEnv();
        var svc = env.CreateAuthService();

        var ex = await Assert.ThrowsAsync<AppException>(() => svc.LoginAsync(new LoginRequest(username!, password!)));
        Assert.Equal(400, ex.StatusCode);
        Assert.Equal(ErrorCodes.ValidationError, ex.Code);
    }

    [Fact(DisplayName = "WB-AUTH-02 LoginAsync 覆盖不存在/密码错/停用/成功（含大小写空格规范化与日志）")]
    public async Task LoginAsync_CredentialAndStatusBranches()
    {
        await using var env = new WhiteBoxTestEnv();
        var svc = env.CreateAuthService();
        var active = await env.SeedUserAsync("lin", "林晓", "Pass1234!");
        await env.SeedUserAsync("disabled", "停用", "Pass1234!", isActive: false);

        var exUnknown = await Assert.ThrowsAsync<AppException>(() => svc.LoginAsync(new LoginRequest("nobody", "Pass1234!")));
        Assert.Equal(ErrorCodes.InvalidCredentials, exUnknown.Code);

        var exWrongPwd = await Assert.ThrowsAsync<AppException>(() => svc.LoginAsync(new LoginRequest("lin", "Wrong1234!")));
        Assert.Equal(ErrorCodes.InvalidCredentials, exWrongPwd.Code);

        var exDisabled = await Assert.ThrowsAsync<AppException>(() => svc.LoginAsync(new LoginRequest("disabled", "Pass1234!")));
        Assert.Equal(ErrorCodes.AccountDisabled, exDisabled.Code);

        var result = await svc.LoginAsync(new LoginRequest("  LIN  ", "Pass1234!"));
        Assert.Equal(active.Id, result.User.Id);
        Assert.Equal("lin", result.User.Username);
        Assert.False(string.IsNullOrEmpty(result.AccessToken));
        Assert.Equal(1, await env.Db.UserSessions.CountAsync());
        Assert.Equal(1, await env.Db.AuditLogs.CountAsync(l => l.Action == AuditActions.Login));
    }

    [Fact(DisplayName = "WB-AUTH-03 LogoutAsync 撤销指定活跃会话且重复登出保持幂等")]
    public async Task LogoutAsync_RevokesSessionIdempotently()
    {
        await using var env = new WhiteBoxTestEnv();
        var svc = env.CreateAuthService();
        var user = await env.SeedUserAsync("lin");
        var session = await env.SeedSessionAsync(user);
        var actor = env.BuildActor(user, sessionId: session.Id);

        await svc.LogoutAsync(actor);
        var firstRevoked = env.Clock.UtcNow;

        env.Clock.Advance(TimeSpan.FromMinutes(10));
        await svc.LogoutAsync(actor);

        env.Db.ChangeTracker.Clear();
        var reloaded = await env.Db.UserSessions.FirstAsync(s => s.Id == session.Id);
        Assert.Equal(firstRevoked, reloaded.RevokedAt);
    }

    [Fact(DisplayName = "WB-AUTH-04 GetCurrentUserAsync 覆盖取消/停用/双角色与权限目录排序")]
    public async Task GetCurrentUserAsync_AllBranches()
    {
        await using var env = new WhiteBoxTestEnv();
        var svc = env.CreateAuthService();
        var admin = await env.SeedUserAsync("admin2", "管理员", roles: [RoleCodes.Admin, RoleCodes.User]);

        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            svc.GetCurrentUserAsync(env.BuildActor(admin), cts.Token));

        var exDisabled = await Assert.ThrowsAsync<AppException>(() =>
            svc.GetCurrentUserAsync(env.BuildActor(admin, overrideActive: false)));
        Assert.Equal(ErrorCodes.AccountDisabled, exDisabled.Code);

        var dto = await svc.GetCurrentUserAsync(env.BuildActor(admin));
        Assert.Equal([RoleCodes.User, RoleCodes.Admin], dto.Roles);
        Assert.Equal(PermissionCodes.Catalog[1].Code, dto.Permissions[0]);
        Assert.Contains(PermissionCodes.AdminUserManage, dto.Permissions);
        Assert.Contains(PermissionCodes.DiagramCreate, dto.Permissions);
        Assert.DoesNotContain(PermissionCodes.DiagramShare, dto.Permissions);
        Assert.DoesNotContain(PermissionCodes.DiagramTransfer, dto.Permissions);
        Assert.DoesNotContain(PermissionCodes.DiagramRestore, dto.Permissions);
        Assert.DoesNotContain(PermissionCodes.DiagramEditShared, dto.Permissions);
    }

    [Fact(DisplayName = "WB-AUTH-05 ChangePasswordAsync 覆盖校验/用户缺失/原密码错/吊销全会话")]
    public async Task ChangePasswordAsync_AllBranches()
    {
        await using var env = new WhiteBoxTestEnv();
        var svc = env.CreateAuthService();
        var user = await env.SeedUserAsync("lin", password: "OldPass123!");
        var s1 = await env.SeedSessionAsync(user, "tok-1");
        var s2 = await env.SeedSessionAsync(user, "tok-2");
        var actor = env.BuildActor(user, sessionId: s1.Id);

        await Assert.ThrowsAsync<AppException>(() =>
            svc.ChangePasswordAsync(actor, new ChangePasswordRequest("", "NewPass123!")));
        await Assert.ThrowsAsync<AppException>(() =>
            svc.ChangePasswordAsync(actor, new ChangePasswordRequest(null!, "NewPass123!")));
        await Assert.ThrowsAsync<AppException>(() =>
            svc.ChangePasswordAsync(actor, new ChangePasswordRequest("OldPass123!", null!)));
        await Assert.ThrowsAsync<AppException>(() =>
            svc.ChangePasswordAsync(actor, new ChangePasswordRequest("OldPass123!", "short")));
        await Assert.ThrowsAsync<AppException>(() =>
            svc.ChangePasswordAsync(actor, new ChangePasswordRequest("OldPass123!", new string('a', 65))));
        await Assert.ThrowsAsync<AppException>(() =>
            svc.ChangePasswordAsync(actor, new ChangePasswordRequest("OldPass123!", "OldPass123!")));

        var ghost = new Domain.Entities.User { Id = Guid.NewGuid(), Username = "ghost", Name = "幽灵" };
        var exMissing = await Assert.ThrowsAsync<AppException>(() =>
            svc.ChangePasswordAsync(env.BuildActor(ghost), new ChangePasswordRequest("OldPass123!", "NewPass123!")));
        Assert.Equal(401, exMissing.StatusCode);

        var exWrong = await Assert.ThrowsAsync<AppException>(() =>
            svc.ChangePasswordAsync(actor, new ChangePasswordRequest("WrongPass!", "NewPass123!")));
        Assert.Equal(ErrorCodes.InvalidCredentials, exWrong.Code);

        var refreshed = await svc.ChangePasswordAsync(actor, new ChangePasswordRequest("OldPass123!", "NewPass123!"));
        Assert.False(string.IsNullOrEmpty(refreshed.AccessToken));

        env.Db.ChangeTracker.Clear();
        Assert.NotNull((await env.Db.UserSessions.FirstAsync(s => s.Id == s1.Id)).RevokedAt);
        Assert.NotNull((await env.Db.UserSessions.FirstAsync(s => s.Id == s2.Id)).RevokedAt);
        Assert.Equal(3, await env.Db.UserSessions.CountAsync(s => s.UserId == user.Id));
        Assert.Equal(1, await env.Db.AuditLogs.CountAsync(l => l.Action == AuditActions.ChangePassword));
    }

    [Fact(DisplayName = "WB-AUTH-06 UpdatePreferencesAsync 覆盖找不到用户与更新默认网格")]
    public async Task UpdatePreferencesAsync_AllBranches()
    {
        await using var env = new WhiteBoxTestEnv();
        var svc = env.CreateAuthService();
        var user = await env.SeedUserAsync("lin");

        var ghost = new Domain.Entities.User { Id = Guid.NewGuid(), Username = "ghost", Name = "幽灵" };
        var exMissing = await Assert.ThrowsAsync<AppException>(() =>
            svc.UpdatePreferencesAsync(env.BuildActor(ghost), new UpdatePreferencesRequest(false)));
        Assert.Equal(401, exMissing.StatusCode);

        var pref = await svc.UpdatePreferencesAsync(env.BuildActor(user), new UpdatePreferencesRequest(false));
        Assert.False(pref.DefaultShowGrid);
        Assert.False((await env.Db.Users.FirstAsync(u => u.Id == user.Id)).DefaultShowGrid);
    }

    [Fact(DisplayName = "WB-AUTH-07 LookupUsersAsync 覆盖无权/collaborator与transfer/Admin操作者/排除协作者/关键字")]
    public async Task LookupUsersAsync_AllBranches()
    {
        await using var env = new WhiteBoxTestEnv();
        var svc = env.CreateAuthService();
        var owner = await env.SeedUserAsync("lin", "林晓");
        var chen = await env.SeedUserAsync("chen", "陈屿");
        var zhou = await env.SeedUserAsync("zhou", "周宁");
        await env.SeedUserAsync("disabled", "已停用", isActive: false);
        var admin = await env.SeedUserAsync("admin2", "管理员", roles: [RoleCodes.User, RoleCodes.Admin]);

        var diagram = await env.SeedDiagramAsync(owner, "共享图");
        await env.SeedCollaboratorAsync(diagram, chen, CollaboratorAccessLevels.Edit);

        var exNoPerm = await Assert.ThrowsAsync<AppException>(() =>
            svc.LookupUsersAsync(env.BuildActor(owner, overridePermissions: []), null, null, null));
        Assert.Equal(ErrorCodes.PermissionDenied, exNoPerm.Code);

        var excl = await svc.LookupUsersAsync(env.BuildActor(owner), null, "collaborator", diagram.Id);
        Assert.Equal(["zhou"], excl.Items.Select(x => x.Username).ToArray());

        var byTransfer = await svc.LookupUsersAsync(env.BuildActor(owner), "CH", "transfer", diagram.Id);
        Assert.Equal(["chen"], byTransfer.Items.Select(x => x.Username).ToArray());

        // Admin 持有 transfer 权限时（即使自定义赋予），仍须排除所有其他管理员
        var adminActor = env.BuildActor(admin, overridePermissions: [PermissionCodes.DiagramTransfer]);
        var adminLookup = await svc.LookupUsersAsync(adminActor, null, "transfer", null);
        Assert.DoesNotContain(adminLookup.Items, x => x.Username == "admin2");
        Assert.Contains(adminLookup.Items, x => x.Username == "zhou");
    }
}
