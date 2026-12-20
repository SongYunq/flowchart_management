using FlowchartSystem.Application.Abstractions;
using FlowchartSystem.Application.Common;
using FlowchartSystem.Domain.Constants;
using FlowchartSystem.Domain.Entities;

namespace FlowchartSystem.WhiteBoxTests.Tests;

/// <summary>领域常量、实体行为、异常工厂、分页模型与认证上下文的白盒单元测试。</summary>
public sealed class DomainAndCommonTests
{
    [Fact(DisplayName = "WB-DOM-01 BuiltinRoles 与 PermissionCodes.Catalog 结构及数量校验")]
    public void BuiltinRolesAndPermissionCatalog_MatchSpecification()
    {
        Assert.Equal(3, RoleCodes.BuiltinRoles.Count);
        Assert.Equal(["Guest", "User", "Admin"], RoleCodes.BuiltinRoles.Select(r => r.Code).ToArray());
        Assert.Equal(11, PermissionCodes.Catalog.Count);

        Assert.True(PermissionCodes.IsAssignableToRole(RoleCodes.Guest, PermissionCodes.DiagramViewShared));
        Assert.False(PermissionCodes.IsAssignableToRole(RoleCodes.Guest, PermissionCodes.DiagramCreate));
        Assert.True(PermissionCodes.IsAssignableToRole(RoleCodes.User, PermissionCodes.DiagramShare));
        Assert.False(PermissionCodes.IsAssignableToRole(RoleCodes.User, PermissionCodes.AdminUserManage));
        Assert.True(PermissionCodes.IsAssignableToRole(RoleCodes.Admin, PermissionCodes.DiagramCreate));
        Assert.False(PermissionCodes.IsAssignableToRole(RoleCodes.Admin, PermissionCodes.DiagramShare));
        Assert.False(PermissionCodes.IsAssignableToRole(RoleCodes.Admin, "unknown.perm"));
    }

    [Theory(DisplayName = "WB-DOM-02 CollaboratorAccessLevels 与 ShareModes.IsValid 全分支判定")]
    [InlineData("view", true)]
    [InlineData("edit", true)]
    [InlineData("owner", false)]
    [InlineData(null, false)]
    public void CollaboratorAccessLevels_IsValid_AllBranches(string? value, bool expected)
    {
        Assert.Equal(expected, CollaboratorAccessLevels.IsValid(value));
    }

    [Theory(DisplayName = "WB-DOM-03 ShareModes.IsValid 全分支判定")]
    [InlineData("latest", true)]
    [InlineData("fixed", true)]
    [InlineData("snapshot", false)]
    [InlineData(null, false)]
    public void ShareModes_IsValid_AllBranches(string? value, bool expected)
    {
        Assert.Equal(expected, ShareModes.IsValid(value));
    }

    [Theory(DisplayName = "WB-DOM-04 ThemeColors.NormalizeOrDefault 空值/大小写/非法色标回退分支")]
    [InlineData(null, "cobalt", "cobalt")]
    [InlineData("   ", "amber", "amber")]
    [InlineData("  COBALT  ", "teal", "cobalt")]
    [InlineData("pink", "slate", "slate")]
    [InlineData("indigo", "teal", "indigo")]
    public void ThemeColors_NormalizeOrDefault_AllBranches(string? color, string fallback, string expected)
    {
        Assert.Equal(expected, ThemeColors.NormalizeOrDefault(color, fallback));
    }

    [Fact(DisplayName = "WB-DOM-05 DomainLimits 与 AuditActions 常量核验")]
    public void DomainLimitsAndAuditActions_AreConsistent()
    {
        Assert.Equal(5 * 1024 * 1024, DomainLimits.MaxXmlBytes);
        Assert.Equal(256 * 1024, DomainLimits.MaxThumbnailBytes);
        Assert.Equal(20, DomainLimits.MaxRetainedVersions);
        Assert.Equal(30, DomainLimits.RecycleRetentionDays);
        Assert.Equal("彻底删除", DomainLimits.DeleteConfirmationPhrase);
        Assert.Equal("登录系统", AuditActions.Login);
        Assert.Equal("转交所有权", AuditActions.TransferOwnership);
    }

    [Fact(DisplayName = "WB-DOM-06 UserSession.IsValid 覆盖未撤销/已撤销/恰好到期/已过期边界")]
    public void UserSession_IsValid_AllBranches()
    {
        var now = new DateTimeOffset(2026, 12, 18, 8, 0, 0, TimeSpan.Zero);

        var active = new UserSession { ExpiresAt = now.AddMinutes(1), RevokedAt = null };
        var revoked = new UserSession { ExpiresAt = now.AddMinutes(10), RevokedAt = now.AddMinutes(-1) };
        var exactExpiry = new UserSession { ExpiresAt = now, RevokedAt = null };
        var expired = new UserSession { ExpiresAt = now.AddSeconds(-1), RevokedAt = null };

        Assert.True(active.IsValid(now));
        Assert.False(revoked.IsValid(now));
        Assert.False(exactExpiry.IsValid(now));
        Assert.False(expired.IsValid(now));
    }

    [Fact(DisplayName = "WB-DOM-07 Diagram.IsRecycled 与 IsExpiredInRecycleBin 覆盖未删与 29/30/31 天边界")]
    public void Diagram_RecycleStateAndExpiry_AllBranches()
    {
        var now = new DateTimeOffset(2026, 12, 18, 8, 0, 0, TimeSpan.Zero);

        var active = new Diagram { DeletedAt = null };
        var day29 = new Diagram { DeletedAt = now.AddDays(-29) };
        var day30Exact = new Diagram { DeletedAt = now.AddDays(-30) };
        var day31 = new Diagram { DeletedAt = now.AddDays(-31) };

        Assert.False(active.IsRecycled);
        Assert.False(active.IsExpiredInRecycleBin(now));

        Assert.True(day29.IsRecycled);
        Assert.False(day29.IsExpiredInRecycleBin(now));

        Assert.True(day30Exact.IsExpiredInRecycleBin(now));
        Assert.True(day31.IsExpiredInRecycleBin(now));
    }

    [Fact(DisplayName = "WB-DOM-08 ShareLink.GetStatus 与 IsActive 覆盖永久/未过期/到期边界/撤销状态")]
    public void ShareLink_StatusAndActive_AllBranches()
    {
        var now = new DateTimeOffset(2026, 12, 18, 8, 0, 0, TimeSpan.Zero);

        var permanent = new ShareLink { ExpiresAt = null, RevokedAt = null };
        var validTimed = new ShareLink { ExpiresAt = now.AddSeconds(1), RevokedAt = null };
        var exactExpired = new ShareLink { ExpiresAt = now, RevokedAt = null };
        var expired = new ShareLink { ExpiresAt = now.AddSeconds(-1), RevokedAt = null };
        var revoked = new ShareLink { ExpiresAt = now.AddDays(1), RevokedAt = now.AddMinutes(-1) };

        Assert.Equal(ShareLinkStatuses.Active, permanent.GetStatus(now));
        Assert.True(permanent.IsActive(now));
        Assert.Equal(ShareLinkStatuses.Active, validTimed.GetStatus(now));
        Assert.Equal(ShareLinkStatuses.Expired, exactExpired.GetStatus(now));
        Assert.False(exactExpired.IsActive(now));
        Assert.Equal(ShareLinkStatuses.Expired, expired.GetStatus(now));
        Assert.Equal(ShareLinkStatuses.Revoked, revoked.GetStatus(now));
        Assert.False(revoked.IsActive(now));
    }

    [Fact(DisplayName = "WB-DOM-09 AppException 全工厂方法与 PagedResult.Create 边界计算")]
    public void AppExceptionAndPagedResult_AllFactoriesAndBoundaries()
    {
        var bad = AppException.BadRequest("bad");
        var field = AppException.FieldError("name", "err");
        var unauth = AppException.Unauthorized();
        var forb = AppException.Forbidden("no");
        var notFound = AppException.NotFound();
        var conflict = AppException.Conflict("dup", ErrorCodes.VersionConflict, new { v = 1 });
        var large = AppException.PayloadTooLarge();
        var unproc = AppException.Unprocessable("no");

        Assert.Equal(400, bad.StatusCode);
        Assert.Equal(ErrorCodes.ValidationError, bad.Code);
        Assert.Equal(["err"], field.Errors!["name"]);
        Assert.Equal(401, unauth.StatusCode);
        Assert.Equal(403, forb.StatusCode);
        Assert.Equal(404, notFound.StatusCode);
        Assert.Equal(409, conflict.StatusCode);
        Assert.NotNull(conflict.Details);
        Assert.Equal(413, large.StatusCode);
        Assert.Equal(422, unproc.StatusCode);

        var emptyPage = PagedResult<int>.Create([], 0, 1, 8);
        var exactPage = PagedResult<int>.Create([1, 2], 16, 1, 8);
        var remainderPage = PagedResult<int>.Create([1], 17, 3, 8);
        Assert.Equal(1, emptyPage.TotalPages);
        Assert.Equal(2, exactPage.TotalPages);
        Assert.Equal(3, remainderPage.TotalPages);
    }

    [Fact(DisplayName = "WB-DOM-10 AuthenticatedUserContext 角色与权限判定")]
    public void AuthenticatedUserContext_RoleAndPermissionChecks()
    {
        var admin = new AuthenticatedUserContext(
            Guid.NewGuid(),
            "admin",
            "管理员",
            true,
            true,
            Guid.NewGuid(),
            new HashSet<string> { RoleCodes.User, RoleCodes.Admin },
            new HashSet<string> { PermissionCodes.AdminUserManage });

        Assert.True(admin.IsAdmin);
        Assert.True(admin.HasPermission(PermissionCodes.AdminUserManage));
        Assert.False(admin.HasPermission(PermissionCodes.DiagramShare));

        var diag = new Diagram { Content = new DiagramContent { DiagramId = Guid.NewGuid() } };
        var log = new AuditLog { Operator = new User { Id = Guid.NewGuid() } };
        Assert.NotNull(diag.Content);
        Assert.NotNull(log.Operator);
    }
}
