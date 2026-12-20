using FlowchartSystem.BlackBoxTests.Infrastructure;

namespace FlowchartSystem.BlackBoxTests.Tests;

/// <summary>A1 登录、登出、修改密码（含 T5 凭据即时失效、R1 登录边界）。</summary>
public sealed class A1_AuthTests : BlackBoxTestBase
{
    public A1_AuthTests(BlackBoxFactory factory) : base(factory) { }

    [Fact(DisplayName = "BB-A1-01 预置账号使用有效凭据登录成功")]
    public async Task A1_01_ValidCredentials_LoginSucceeds()
    {
        var json = await Anonymous().Post("/api/v1/auth/login", new { username = "lin", password = SeedUserPassword })
            .ShouldBe(Ok);

        Assert.False(string.IsNullOrWhiteSpace(json.Str("accessToken")));
        var user = json["user"]!;
        Assert.Equal("lin", user.Str("username"));
        Assert.Equal(new[] { "User" }, user["roles"]!.AsArray().Select(r => r!.GetValue<string>()).ToArray());
        Assert.Contains("diagram.create", user["permissions"]!.AsArray().Select(p => p!.GetValue<string>()));
    }

    [Fact(DisplayName = "BB-A1-02 密码错误时拒绝登录")]
    public async Task A1_02_WrongPassword_Rejected()
    {
        await Anonymous().Post("/api/v1/auth/login", new { username = "lin", password = "Wrong-Password-1" })
            .ShouldFail(Unauthorized, "INVALID_CREDENTIALS");
    }

    [Fact(DisplayName = "BB-A1-03 账号不存在时拒绝登录，提示与密码错误一致（防账号枚举）")]
    public async Task A1_03_UnknownAccount_SameMessageAsWrongPassword()
    {
        var unknown = await Anonymous().Post("/api/v1/auth/login", new { username = NewUsername(), password = "Whatever-123" })
            .ShouldFail(Unauthorized, "INVALID_CREDENTIALS");
        var wrongPassword = await Anonymous().Post("/api/v1/auth/login", new { username = "lin", password = "Wrong-Password-1" })
            .ShouldFail(Unauthorized, "INVALID_CREDENTIALS");

        Assert.Equal(wrongPassword.Str("message"), unknown.Str("message"));
    }

    [Fact(DisplayName = "BB-A1-04 账号忽略首尾空格且大小写不敏感")]
    public async Task A1_04_UsernameTrimmedAndCaseInsensitive()
    {
        var json = await Anonymous().Post("/api/v1/auth/login", new { username = "  LIN  ", password = SeedUserPassword })
            .ShouldBe(Ok);
        Assert.Equal("lin", json["user"]!.Str("username"));
    }

    [Theory(DisplayName = "BB-A1-05 账号或密码为空时返回参数校验错误")]
    [InlineData("", "User1234!")]
    [InlineData("lin", "")]
    [InlineData("", "")]
    public async Task A1_05_EmptyFields_ValidationError(string username, string password)
    {
        await Anonymous().Post("/api/v1/auth/login", new { username, password })
            .ShouldFail(BadRequest, "VALIDATION_ERROR");
    }

    [Fact(DisplayName = "BB-A1-06 未携带或携带伪造令牌访问受保护接口被拒绝")]
    public async Task A1_06_MissingOrForgedToken_Unauthorized()
    {
        await Anonymous().Get("/api/v1/users/me").ShouldFail(Unauthorized, "UNAUTHORIZED");

        var forged = Anonymous();
        forged.UseToken("forged-token-" + Guid.NewGuid().ToString("N"));
        await forged.Get("/api/v1/users/me").ShouldFail(Unauthorized, "UNAUTHORIZED");
    }

    [Fact(DisplayName = "BB-A1-07 登出后原令牌立即失效（T5 / N2）")]
    public async Task A1_07_Logout_RevokesToken()
    {
        var user = await NewUserAsync();
        await user.Get("/api/v1/users/me").ShouldBe(Ok);

        await user.Post("/api/v1/auth/logout").ShouldBe(NoContent);

        await user.Get("/api/v1/users/me").ShouldFail(Unauthorized, "UNAUTHORIZED");
        await user.Get("/api/v1/diagrams").ShouldFail(Unauthorized, "UNAUTHORIZED");
    }

    [Fact(DisplayName = "BB-A1-08 修改密码后新密码可登录、旧密码与旧令牌失效")]
    public async Task A1_08_ChangePassword_NewWorksOldFails()
    {
        var user = await NewUserAsync();
        const string newPassword = "N3w-Passw0rd!";
        var oldToken = user.Token;

        var json = await user.Put("/api/v1/users/me/password", new { currentPassword = DefaultPassword, newPassword })
            .ShouldBe(Ok);
        var newToken = json.Str("accessToken");
        Assert.NotEqual(oldToken, newToken);

        // 旧令牌立即失效
        await user.Get("/api/v1/users/me").ShouldFail(Unauthorized, "UNAUTHORIZED");

        // 接口返回的新令牌可继续使用
        user.UseToken(newToken);
        await user.Get("/api/v1/users/me").ShouldBe(Ok);

        await LoginAsync(user.Username, newPassword);
        await Anonymous().Post("/api/v1/auth/login", new { username = user.Username, password = DefaultPassword })
            .ShouldFail(Unauthorized, "INVALID_CREDENTIALS");
    }

    [Fact(DisplayName = "BB-A1-09 当前密码输入错误时不能修改密码")]
    public async Task A1_09_ChangePassword_WrongCurrent_Rejected()
    {
        var user = await NewUserAsync();
        await user.Put("/api/v1/users/me/password", new { currentPassword = "Not-My-Password-1", newPassword = "N3w-Passw0rd!" })
            .ShouldFail(Unauthorized, "INVALID_CREDENTIALS");

        // 原密码仍然有效
        await LoginAsync(user.Username, DefaultPassword);
    }

    [Fact(DisplayName = "BB-A1-10 新密码与当前密码相同时拒绝修改")]
    public async Task A1_10_ChangePassword_SameAsCurrent_Rejected()
    {
        var user = await NewUserAsync();
        await user.Put("/api/v1/users/me/password", new { currentPassword = DefaultPassword, newPassword = DefaultPassword })
            .ShouldFail(BadRequest, "VALIDATION_ERROR");
    }

    [Theory(DisplayName = "BB-A1-11 新密码长度边界值（8–64 位）")]
    [InlineData(7, false)]
    [InlineData(8, true)]
    [InlineData(64, true)]
    [InlineData(65, false)]
    public async Task A1_11_NewPasswordLengthBoundary(int length, bool accepted)
    {
        var user = await NewUserAsync();
        var newPassword = ("Aa1!" + new string('x', 70))[..length];

        var response = user.Put("/api/v1/users/me/password", new { currentPassword = DefaultPassword, newPassword });
        if (accepted)
        {
            await response.ShouldBe(Ok);
            await LoginAsync(user.Username, newPassword);
        }
        else
        {
            await response.ShouldFail(BadRequest, "VALIDATION_ERROR");
            await LoginAsync(user.Username, DefaultPassword);
        }
    }
}
