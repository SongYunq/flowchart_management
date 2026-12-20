using FlowchartSystem.BlackBoxTests.Infrastructure;

namespace FlowchartSystem.BlackBoxTests.Tests;

/// <summary>A3 角色查看、A4 角色授权（权限矩阵即时生效、空白项不可授予）。</summary>
public sealed class A3A4_RolePermissionTests : BlackBoxTestBase
{
    public A3A4_RolePermissionTests(BlackBoxFactory factory) : base(factory) { }

    private static readonly string[] DefaultUserPermissions =
    {
        "diagram.create", "diagram.edit_own", "diagram.delete_own", "diagram.share",
        "diagram.transfer", "diagram.restore", "diagram.edit_shared"
    };

    private static readonly string[] DefaultAdminPermissions =
    {
        "diagram.create", "diagram.edit_own", "diagram.delete_own",
        "admin.user_manage", "admin.metadata_view", "admin.log_view"
    };

    // ───────────── A3 角色查看 ─────────────

    [Fact(DisplayName = "BB-A3-01 只显示 Guest、User、Admin 三个内置角色，默认矩阵与课程一致")]
    public async Task A3_01_ThreeBuiltinRolesWithDefaultMatrix()
    {
        var json = await (await AdminAsync()).Get("/api/v1/admin/roles").ShouldBe(Ok);
        var roles = json["roles"]!.AsArray();

        Assert.Equal(new[] { "Admin", "Guest", "User" },
            roles.Select(r => r!["code"]!.GetValue<string>()).OrderBy(c => c, StringComparer.Ordinal).ToArray());

        Assert.Equal(new[] { "diagram.view_shared" }, await GetRolePermissionsAsync("Guest"));
        Assert.Equal(DefaultUserPermissions.OrderBy(p => p), (await GetRolePermissionsAsync("User")).OrderBy(p => p));
        Assert.Equal(DefaultAdminPermissions.OrderBy(p => p), (await GetRolePermissionsAsync("Admin")).OrderBy(p => p));
        Assert.Equal(11, json["permissionCatalog"]!.AsArray().Count);
    }

    [Fact(DisplayName = "BB-A3-02 新增、删除、改名角色的请求均无法改变角色定义")]
    public async Task A3_02_CannotCreateDeleteOrRenameRoles()
    {
        var admin = await AdminAsync();
        var before = (await admin.Get("/api/v1/admin/roles").ShouldBe(Ok))["roles"]!.ToJsonString();

        var attempts = new[]
        {
            await admin.Post("/api/v1/admin/roles", new { code = "Auditor", name = "审计员" }),
            await admin.Delete("/api/v1/admin/roles/User"),
            await admin.Patch("/api/v1/admin/roles/User", new { name = "改名后的角色" }),
            await admin.Put("/api/v1/admin/roles/User", new { code = "User", name = "改名后的角色" })
        };
        foreach (var response in attempts)
        {
            Assert.False(response.IsSuccessStatusCode,
                $"{response.RequestMessage!.Method} {response.RequestMessage.RequestUri} 不应成功，实际 HTTP {(int)response.StatusCode}");
        }

        var after = (await admin.Get("/api/v1/admin/roles").ShouldBe(Ok))["roles"]!.ToJsonString();
        Assert.Equal(before, after);
    }

    [Fact(DisplayName = "BB-A3-03 更新不存在角色的权限返回 404")]
    public async Task A3_03_UnknownRoleCode_NotFound()
    {
        await (await AdminAsync()).Put("/api/v1/admin/roles/Auditor/permissions", new { enabledPermissions = Array.Empty<string>() })
            .ShouldFail(NotFound, "RESOURCE_NOT_FOUND");
    }

    // ───────────── A4 角色授权 ─────────────

    [Fact(DisplayName = "BB-A4-01 关闭 User 的分享权限后普通用户不能新建分享链接，重新启用后恢复")]
    public async Task A4_01_ToggleUserSharePermission()
    {
        var owner = await NewUserAsync();
        var (id, _) = await NewSavedDiagramAsync(owner);

        await WithRolePermissionsAsync("User", p => p.Where(x => x != "diagram.share"), async () =>
        {
            await CreateShareRawAsync(owner, id).ShouldFail(Forbidden, "PERMISSION_DENIED");
            var me = await GetMeAsync(owner);
            Assert.DoesNotContain("diagram.share", me["permissions"]!.AsArray().Select(p => p!.GetValue<string>()));
        });

        await CreateShareAsync(owner, id);
        var meAfter = await GetMeAsync(owner);
        Assert.Contains("diagram.share", meAfter["permissions"]!.AsArray().Select(p => p!.GetValue<string>()));
    }

    [Theory(DisplayName = "BB-A4-02 授予矩阵空白项被拒绝，矩阵保持不变")]
    [InlineData("User", "admin.user_manage")]
    [InlineData("User", "diagram.view_shared")]
    [InlineData("Admin", "diagram.share")]
    [InlineData("Guest", "diagram.create")]
    public async Task A4_02_GrantBlankCell_Rejected(string roleCode, string permission)
    {
        var before = await GetRolePermissionsAsync(roleCode);

        await (await AdminAsync()).Put($"/api/v1/admin/roles/{roleCode}/permissions",
                new { enabledPermissions = before.Append(permission).ToArray() })
            .ShouldFail(Unprocessable, "PERMISSION_NOT_ASSIGNABLE");

        Assert.Equal(before.OrderBy(p => p), (await GetRolePermissionsAsync(roleCode)).OrderBy(p => p));
    }

    [Fact(DisplayName = "BB-A4-03 关闭 User 与 Admin 的新建权限互不影响，管理员不借用 User 列（AC-01）")]
    public async Task A4_03_DisableUserCreate_AdminStillCanCreate()
    {
        var user = await NewUserAsync();
        var admin = await AdminAsync();

        await WithRolePermissionsAsync("User", p => p.Where(x => x != "diagram.create"), async () =>
        {
            await user.Post("/api/v1/diagrams", new { title = Uniq("无权新建") }).ShouldFail(Forbidden, "PERMISSION_DENIED");
            await CreateDiagramAsync(admin);
        });

        await WithRolePermissionsAsync("Admin", p => p.Where(x => x != "diagram.create"), async () =>
        {
            await admin.Post("/api/v1/diagrams", new { title = Uniq("管理员禁建") }).ShouldFail(Forbidden, "PERMISSION_DENIED");
            await CreateDiagramAsync(user);
        });

        await CreateDiagramAsync(user);
        await CreateDiagramAsync(admin);
    }

    [Fact(DisplayName = "BB-A4-04 关闭 Guest 的查看分享权限后匿名访问被拒绝，恢复后可访问")]
    public async Task A4_04_ToggleGuestViewShared()
    {
        var owner = await NewUserAsync();
        var (id, _) = await NewSavedDiagramAsync(owner);
        var token = (await CreateShareAsync(owner, id)).Str("token");

        await WithRolePermissionsAsync("Guest", _ => Array.Empty<string>(), async () =>
        {
            var response = await OpenShareAsync(token);
            var body = await response.Content.ReadAsStringAsync();
            HttpAssert.AssertNoDiagramContent(body);
            await response.ShouldFail(Forbidden, "PERMISSION_DENIED");
        });

        await OpenShareAsync(token).ShouldBe(Ok);
    }

    [Fact(DisplayName = "BB-A4-05 不能关闭 Admin 角色的 admin.user_manage 权限（防止后台自锁）")]
    public async Task A4_05_CannotDisableAdminUserManage()
    {
        var admin = await AdminAsync();
        var current = await GetRolePermissionsAsync("Admin");
        var withoutManage = current.Where(p => p != "admin.user_manage").ToArray();

        await admin.Put("/api/v1/admin/roles/Admin/permissions", new { enabledPermissions = withoutManage })
            .ShouldFail(BadRequest, "SELF_OPERATION_FORBIDDEN");

        Assert.Contains("admin.user_manage", await GetRolePermissionsAsync("Admin"));
    }
}

/// <summary>A6 操作日志（按操作人、对象、时间查询）。</summary>
public sealed class A6_AuditLogTests : BlackBoxTestBase
{
    public A6_AuditLogTests(BlackBoxFactory factory) : base(factory) { }

    [Fact(DisplayName = "BB-A6-01 按操作人筛选日志，结果均属于该操作人")]
    public async Task A6_01_FilterByOperator()
    {
        var user = await NewUserAsync();
        var title = Uniq("日志图");
        await CreateDiagramAsync(user, title);

        var json = await (await AdminAsync()).Get($"/api/v1/admin/audit-logs?operator={user.Username}&pageSize=100").ShouldBe(Ok);
        var items = json.Items();
        Assert.NotEmpty(items);
        Assert.All(items, i => Assert.Equal(user.Username, i!["operatorUsername"]!.GetValue<string>()));
        Assert.Contains(items, i => i!["action"]!.GetValue<string>() == "新建流程图" && i["target"]!.GetValue<string>() == title);
    }

    [Fact(DisplayName = "BB-A6-02 按操作对象筛选日志，结果均匹配该对象")]
    public async Task A6_02_FilterByTarget()
    {
        var user = await NewUserAsync();
        var title = Uniq("对象筛选图");
        var id = Id(await CreateDiagramAsync(user, title));
        await SaveOkAsync(user, id, 0, DrawioSamples.Diagram("日志"));

        var json = await (await AdminAsync()).Get($"/api/v1/admin/audit-logs?target={Uri.EscapeDataString(title)}&pageSize=100").ShouldBe(Ok);
        var items = json.Items();
        Assert.All(items, i => Assert.Contains(title, i!["target"]!.GetValue<string>(), StringComparison.OrdinalIgnoreCase));
        var actions = items.Select(i => i!["action"]!.GetValue<string>()).ToArray();
        Assert.Contains("新建流程图", actions);
        Assert.Contains("保存流程图", actions);
    }

    [Fact(DisplayName = "BB-A6-03 按时间范围筛选日志")]
    public async Task A6_03_FilterByDateRange()
    {
        var user = await NewUserAsync();
        var title = Uniq("时间筛选图");
        await CreateDiagramAsync(user, title);
        var admin = await AdminAsync();
        var target = Uri.EscapeDataString(title);

        var inRange = await admin.Get($"/api/v1/admin/audit-logs?target={target}&from={DateOffset(-1)}&to={DateOffset(1)}").ShouldBe(Ok);
        Assert.NotEmpty(inRange.Items());

        var future = await admin.Get($"/api/v1/admin/audit-logs?target={target}&from={DateOffset(2)}").ShouldBe(Ok);
        Assert.Empty(future.Items());

        var past = await admin.Get($"/api/v1/admin/audit-logs?target={target}&to={DateOffset(-2)}").ShouldBe(Ok);
        Assert.Empty(past.Items());
    }

    [Fact(DisplayName = "BB-A6-04 结束日期早于起始日期时返回校验错误")]
    public async Task A6_04_ReversedDateRange_ValidationError()
    {
        await (await AdminAsync()).Get($"/api/v1/admin/audit-logs?from={DateOffset(0)}&to={DateOffset(-3)}")
            .ShouldFail(BadRequest, "VALIDATION_ERROR");
    }

    [Fact(DisplayName = "BB-A6-05 无日志查看权限的账号查询日志被拒绝")]
    public async Task A6_05_NormalUser_Denied()
    {
        var user = await NewUserAsync();
        await user.Get("/api/v1/admin/audit-logs").ShouldFail(Forbidden, "PERMISSION_DENIED");
    }
}
