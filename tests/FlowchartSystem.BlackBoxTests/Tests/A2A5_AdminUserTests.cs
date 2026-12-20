using FlowchartSystem.BlackBoxTests.Infrastructure;

namespace FlowchartSystem.BlackBoxTests.Tests;

/// <summary>A2 用户管理、A5 给用户授予角色（含双角色管理员 AC-01）。</summary>
public sealed class A2A5_AdminUserTests : BlackBoxTestBase
{
    public A2A5_AdminUserTests(BlackBoxFactory factory) : base(factory) { }

    private async Task<JsonNode> CreateUserRawAsync(string username, string? password = null) =>
        await (await AdminAsync()).Post("/api/v1/admin/users", new
        {
            username,
            name = "新用户",
            password = password ?? DefaultPassword,
            roles = new[] { "User" }
        }).ShouldBe(Created);

    // ───────────── A2 用户管理 ─────────────

    [Fact(DisplayName = "BB-A2-01 管理员新增用户后可在列表中检索到，且新账号可登录")]
    public async Task A2_01_CreateUser_SearchableAndCanLogin()
    {
        var admin = await AdminAsync();
        var username = NewUsername();
        var created = await CreateUserRawAsync(username);
        Assert.Equal(username, created.Str("username"));
        Assert.Contains("User", created["roles"]!.AsArray().Select(r => r!.GetValue<string>()));

        var list = await admin.Get($"/api/v1/admin/users?keyword={username}").ShouldBe(Ok);
        Assert.Contains(list.Items(), u => u!["username"]!.GetValue<string>() == username);

        await LoginAsync(username, DefaultPassword);
    }

    [Fact(DisplayName = "BB-A2-02 新增已存在的登录账号返回重复冲突")]
    public async Task A2_02_DuplicateUsername_Conflict()
    {
        var username = NewUsername();
        await CreateUserRawAsync(username);

        await (await AdminAsync()).Post("/api/v1/admin/users", new
        {
            username,
            name = "重复账号",
            password = DefaultPassword
        }).ShouldFail(Conflict, "DUPLICATE_RESOURCE");
    }

    [Theory(DisplayName = "BB-A2-03 登录账号长度边界值（3–24 位）")]
    [InlineData(2, false)]
    [InlineData(3, true)]
    [InlineData(24, true)]
    [InlineData(25, false)]
    public async Task A2_03_UsernameLengthBoundary(int length, bool accepted)
    {
        var username = ("u" + Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N"))[..length];
        var response = (await AdminAsync()).Post("/api/v1/admin/users", new
        {
            username,
            name = "边界测试",
            password = DefaultPassword
        });

        if (accepted)
        {
            await response.ShouldBe(Created);
        }
        else
        {
            await response.ShouldFail(BadRequest, "VALIDATION_ERROR");
        }
    }

    [Theory(DisplayName = "BB-A2-04 登录账号含非法字符时拒绝创建")]
    [InlineData("bad-name")]
    [InlineData("bad name")]
    [InlineData("中文账号")]
    [InlineData("bad.name!")]
    public async Task A2_04_UsernameIllegalCharacters_Rejected(string username)
    {
        await (await AdminAsync()).Post("/api/v1/admin/users", new
        {
            username,
            name = "非法字符",
            password = DefaultPassword
        }).ShouldFail(BadRequest, "VALIDATION_ERROR");
    }

    [Fact(DisplayName = "BB-A2-05 停用账号后不能登录，已登录令牌立即失效")]
    public async Task A2_05_DisableUser_BlocksLoginAndExistingToken()
    {
        var admin = await AdminAsync();
        var user = await NewUserAsync();

        var updated = await admin.Patch($"/api/v1/admin/users/{user.UserId}/status", new { isActive = false }).ShouldBe(Ok);
        Assert.False(updated.Bool("isActive"));

        await user.Get("/api/v1/users/me").ShouldFail(Forbidden, "ACCOUNT_DISABLED");
        await Anonymous().Post("/api/v1/auth/login", new { username = user.Username, password = DefaultPassword })
            .ShouldFail(Forbidden, "ACCOUNT_DISABLED");
    }

    [Fact(DisplayName = "BB-A2-06 重新启用账号后可再次登录")]
    public async Task A2_06_ReEnableUser_CanLoginAgain()
    {
        var admin = await AdminAsync();
        var user = await NewUserAsync();
        await admin.Patch($"/api/v1/admin/users/{user.UserId}/status", new { isActive = false }).ShouldBe(Ok);
        await admin.Patch($"/api/v1/admin/users/{user.UserId}/status", new { isActive = true }).ShouldBe(Ok);

        await LoginAsync(user.Username, DefaultPassword);
    }

    [Fact(DisplayName = "BB-A2-07 重置密码后新密码可登录，旧密码和旧令牌失效")]
    public async Task A2_07_ResetPassword_NewWorksOldFails()
    {
        var admin = await AdminAsync();
        var user = await NewUserAsync();
        const string resetPassword = "Reset-Passw0rd!";

        await admin.Put($"/api/v1/admin/users/{user.UserId}/password", new { newPassword = resetPassword }).ShouldBe(NoContent);

        await user.Get("/api/v1/users/me").ShouldFail(Unauthorized, "UNAUTHORIZED");
        await LoginAsync(user.Username, resetPassword);
        await Anonymous().Post("/api/v1/auth/login", new { username = user.Username, password = DefaultPassword })
            .ShouldFail(Unauthorized, "INVALID_CREDENTIALS");
    }

    [Fact(DisplayName = "BB-A2-08 无管理权限的普通用户调用全部管理接口均被拒绝（T6 第一层）")]
    public async Task A2_08_NormalUser_CannotCallAdminEndpoints()
    {
        var user = await NewUserAsync();
        var victim = await NewUserAsync();

        await user.Get("/api/v1/admin/users").ShouldFail(Forbidden, "PERMISSION_DENIED");
        await user.Post("/api/v1/admin/users", new { username = NewUsername(), name = "越权", password = DefaultPassword })
            .ShouldFail(Forbidden, "PERMISSION_DENIED");
        await user.Patch($"/api/v1/admin/users/{victim.UserId}/status", new { isActive = false })
            .ShouldFail(Forbidden, "PERMISSION_DENIED");
        await user.Put($"/api/v1/admin/users/{victim.UserId}/password", new { newPassword = "Hacked-Passw0rd" })
            .ShouldFail(Forbidden, "PERMISSION_DENIED");
        await user.Put($"/api/v1/admin/users/{user.UserId}/roles", new { roles = new[] { "User", "Admin" } })
            .ShouldFail(Forbidden, "PERMISSION_DENIED");

        // 越权请求未产生任何效果
        await LoginAsync(victim.Username, DefaultPassword);
        var me = await GetMeAsync(user);
        Assert.DoesNotContain("Admin", me["roles"]!.AsArray().Select(r => r!.GetValue<string>()));
    }

    [Fact(DisplayName = "BB-A2-09 管理员不能停用自己的账号")]
    public async Task A2_09_AdminCannotDisableSelf()
    {
        var admin = await AdminAsync();
        await admin.Patch($"/api/v1/admin/users/{admin.UserId}/status", new { isActive = false })
            .ShouldFail(BadRequest, "SELF_OPERATION_FORBIDDEN");
        await admin.Get("/api/v1/users/me").ShouldBe(Ok);
    }

    [Fact(DisplayName = "BB-A2-10 用户列表按状态筛选")]
    public async Task A2_10_FilterByStatus()
    {
        var admin = await AdminAsync();
        var user = await NewUserAsync();
        await admin.Patch($"/api/v1/admin/users/{user.UserId}/status", new { isActive = false }).ShouldBe(Ok);

        var inactive = await admin.Get($"/api/v1/admin/users?status=inactive&keyword={user.Username}").ShouldBe(Ok);
        Assert.Contains(inactive.Items(), u => u!["username"]!.GetValue<string>() == user.Username);

        var active = await admin.Get($"/api/v1/admin/users?status=active&keyword={user.Username}").ShouldBe(Ok);
        Assert.DoesNotContain(active.Items(), u => u!["username"]!.GetValue<string>() == user.Username);
    }

    // ───────────── A5 给用户授予角色 ─────────────

    [Fact(DisplayName = "BB-A5-01 授予 User+Admin 后账号可访问管理后台，角色信息可查")]
    public async Task A5_01_GrantAdmin_CanAccessAdmin()
    {
        var admin = await AdminAsync();
        var user = await NewUserAsync();

        var updated = await admin.Put($"/api/v1/admin/users/{user.UserId}/roles", new { roles = new[] { "User", "Admin" } })
            .ShouldBe(Ok);
        var roles = updated["roles"]!.AsArray().Select(r => r!.GetValue<string>()).ToArray();
        Assert.Contains("User", roles);
        Assert.Contains("Admin", roles);

        var relogin = await LoginAsync(user.Username, DefaultPassword);
        await relogin.Get("/api/v1/admin/users").ShouldBe(Ok);
        var me = await GetMeAsync(relogin);
        Assert.Contains("Admin", me["roles"]!.AsArray().Select(r => r!.GetValue<string>()));
    }

    [Fact(DisplayName = "BB-A5-02 收回 Admin 角色后账号无法再使用管理员功能")]
    public async Task A5_02_RevokeAdmin_LosesAdminAccess()
    {
        var admin = await AdminAsync();
        var user = await NewUserAsync(roles: new[] { "User", "Admin" });
        await user.Get("/api/v1/admin/users").ShouldBe(Ok);

        await admin.Put($"/api/v1/admin/users/{user.UserId}/roles", new { roles = new[] { "User" } }).ShouldBe(Ok);

        var relogin = await LoginAsync(user.Username, DefaultPassword);
        await relogin.Get("/api/v1/admin/users").ShouldFail(Forbidden, "PERMISSION_DENIED");
    }

    [Theory(DisplayName = "BB-A5-03 非法角色组合被拒绝（Guest 不可授予、Admin 必须同时保留 User）")]
    [InlineData("Guest")]
    [InlineData("Admin")]
    [InlineData("User,Guest")]
    [InlineData("")]
    public async Task A5_03_InvalidRoleCombination_Rejected(string rolesCsv)
    {
        var admin = await AdminAsync();
        var user = await NewUserAsync();
        var roles = rolesCsv.Split(',', StringSplitOptions.RemoveEmptyEntries);

        await admin.Put($"/api/v1/admin/users/{user.UserId}/roles", new { roles })
            .ShouldBeOneOf(BadRequest, Unprocessable);

        var me = await GetMeAsync(user);
        Assert.Equal(new[] { "User" }, me["roles"]!.AsArray().Select(r => r!.GetValue<string>()).ToArray());
    }

    [Fact(DisplayName = "BB-A5-04 管理员不能移除自己的 Admin 角色")]
    public async Task A5_04_AdminCannotRemoveOwnAdminRole()
    {
        var admin = await AdminAsync();
        await admin.Put($"/api/v1/admin/users/{admin.UserId}/roles", new { roles = new[] { "User" } })
            .ShouldFail(BadRequest, "SELF_OPERATION_FORBIDDEN");
        await admin.Get("/api/v1/admin/users").ShouldBe(Ok);
    }

    [Fact(DisplayName = "BB-A5-05 双角色管理员仅按 Admin 列授权：可增改删本人图，禁分享、协作者、转交与还原（AC-01）")]
    public async Task A5_05_DualRoleAdmin_ManagesOwnDiagrams()
    {
        var admin = await AdminAsync();
        var normalUser = await NewUserAsync();
        var (id, xmls) = await NewSavedDiagramAsync(admin, versions: 1);

        var detail = await GetDiagramAsync(admin, id);
        Assert.Equal(xmls[0], detail.Str("xml"));

        await CreateShareRawAsync(admin, id).ShouldFail(Forbidden, "PERMISSION_DENIED");
        await admin.Post($"/api/v1/diagrams/{id}/collaborators", new { userId = normalUser.UserId, accessLevel = "view" })
            .ShouldFail(Forbidden, "PERMISSION_DENIED");
        await admin.Post($"/api/v1/diagrams/{id}/transfer", new { newOwnerId = normalUser.UserId })
            .ShouldFail(Forbidden, "PERMISSION_DENIED");

        await admin.Delete($"/api/v1/diagrams/{id}").ShouldBe(NoContent);
        await admin.Post($"/api/v1/recycle-bin/diagrams/{id}/restore").ShouldFail(Forbidden, "PERMISSION_DENIED");
        await admin.Delete($"/api/v1/recycle-bin/diagrams/{id}", new { confirmation = "彻底删除" }).ShouldBe(NoContent);
    }
}
