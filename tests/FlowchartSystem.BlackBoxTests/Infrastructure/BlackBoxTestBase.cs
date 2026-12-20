using System.Text;

namespace FlowchartSystem.BlackBoxTests.Infrastructure;

/// <summary>
/// 黑盒测试基类：只封装「像用户一样调用接口」的步骤，不引用任何业务实现类。
/// 每个用例自行创建全新的测试账号与图，用例之间互不依赖。
/// </summary>
[Collection(BlackBoxCollection.Name)]
public abstract class BlackBoxTestBase
{
    protected const string AdminUsername = "admin";
    protected const string AdminPassword = "Admin1234!";
    protected const string SeedUserPassword = "User1234!";
    protected const string DefaultPassword = "Passw0rd!2026";

    protected const HttpStatusCode Ok = HttpStatusCode.OK;
    protected const HttpStatusCode Created = HttpStatusCode.Created;
    protected const HttpStatusCode NoContent = HttpStatusCode.NoContent;
    protected const HttpStatusCode BadRequest = HttpStatusCode.BadRequest;
    protected const HttpStatusCode Unauthorized = HttpStatusCode.Unauthorized;
    protected const HttpStatusCode Forbidden = HttpStatusCode.Forbidden;
    protected const HttpStatusCode NotFound = HttpStatusCode.NotFound;
    protected const HttpStatusCode Conflict = HttpStatusCode.Conflict;
    protected const HttpStatusCode PayloadTooLarge = HttpStatusCode.RequestEntityTooLarge;
    protected const HttpStatusCode Unprocessable = HttpStatusCode.UnprocessableEntity;

    private ApiSession? _admin;

    protected BlackBoxTestBase(BlackBoxFactory factory)
    {
        Factory = factory;
    }

    protected BlackBoxFactory Factory { get; }

    // ───────────────────────── 账号与会话 ─────────────────────────

    protected ApiSession Anonymous() => new(Factory.CreateClient());

    protected async Task<ApiSession> LoginAsync(string username, string password)
    {
        var anonymous = Anonymous();
        var json = await anonymous.Post("/api/v1/auth/login", new { username, password }).ShouldBe(Ok);
        var user = json["user"]!;
        var session = new ApiSession(anonymous.Http)
        {
            UserId = Guid.Parse(user.Str("id")),
            Username = user.Str("username"),
            Name = user.Str("name"),
            Password = password
        };
        session.UseToken(json.Str("accessToken"));
        return session;
    }

    protected async Task<ApiSession> AdminAsync() => _admin ??= await LoginAsync(AdminUsername, AdminPassword);

    protected static string NewUsername() => "t" + Guid.NewGuid().ToString("N")[..15];

    /// <summary>由管理员新建一个账号并登录，返回该账号的会话。</summary>
    protected async Task<ApiSession> NewUserAsync(string[]? roles = null, string? name = null)
    {
        var admin = await AdminAsync();
        var username = NewUsername();
        await admin.Post("/api/v1/admin/users", new
        {
            username,
            name = name ?? "测试" + username[^6..],
            password = DefaultPassword,
            roles = roles ?? new[] { "User" }
        }).ShouldBe(Created);
        return await LoginAsync(username, DefaultPassword);
    }

    protected async Task<JsonNode> GetMeAsync(ApiSession session) =>
        await session.Get("/api/v1/users/me").ShouldBe(Ok);

    // ───────────────────────── 图文档 ─────────────────────────

    protected static string Uniq(string prefix) => $"{prefix}-{Guid.NewGuid().ToString("N")[..8]}";

    protected static string Id(JsonNode node) => node.Str("id");

    protected async Task<JsonNode> CreateDiagramAsync(ApiSession owner, string? title = null, string? folderId = null) =>
        await owner.Post("/api/v1/diagrams", new { title = title ?? Uniq("测试图"), folderId }).ShouldBe(Created);

    protected Task<HttpResponseMessage> SaveAsync(
        ApiSession session, string diagramId, int baseVersion, string xml, bool forceOverwrite = false) =>
        session.Put($"/api/v1/diagrams/{diagramId}/content", new { baseVersion, forceOverwrite, xml });

    protected async Task<int> SaveOkAsync(
        ApiSession session, string diagramId, int baseVersion, string xml, bool forceOverwrite = false)
    {
        var json = await SaveAsync(session, diagramId, baseVersion, xml, forceOverwrite).ShouldBe(Ok);
        return json.Int("currentVersion");
    }

    /// <summary>新建一张图并连续保存 <paramref name="versions"/> 个版本，返回图 ID 与每版 XML（下标 0 对应第 1 版）。</summary>
    protected async Task<(string Id, List<string> Xmls)> NewSavedDiagramAsync(
        ApiSession owner, int versions = 1, string? title = null, string? folderId = null)
    {
        var diagram = await CreateDiagramAsync(owner, title, folderId);
        var id = Id(diagram);
        var xmls = new List<string>();
        for (var v = 1; v <= versions; v++)
        {
            var xml = DrawioSamples.Diagram($"第{v}版-{Guid.NewGuid():N}");
            var current = await SaveOkAsync(owner, id, v - 1, xml);
            Assert.Equal(v, current);
            xmls.Add(xml);
        }

        return (id, xmls);
    }

    protected async Task<JsonNode> GetDiagramAsync(ApiSession session, string diagramId) =>
        await session.Get($"/api/v1/diagrams/{diagramId}").ShouldBe(Ok);

    protected async Task<JsonArray> ListDiagramsAsync(ApiSession session, string query = "scope=owned&pageSize=100") =>
        (await session.Get($"/api/v1/diagrams?{query}").ShouldBe(Ok)).Items();

    protected static bool ContainsId(JsonArray items, string id) =>
        items.Any(i => i!["id"]!.GetValue<string>() == id);

    protected async Task<JsonArray> ListVersionsAsync(ApiSession session, string diagramId) =>
        (await session.Get($"/api/v1/diagrams/{diagramId}/versions").ShouldBe(Ok)).Items();

    protected async Task<JsonNode> CreateFolderAsync(ApiSession owner, string? name = null) =>
        await owner.Post("/api/v1/folders", new { name = name ?? Uniq("文件夹") }).ShouldBe(Created);

    protected async Task<JsonArray> ListRecycleBinAsync(ApiSession owner) =>
        (await owner.Get("/api/v1/recycle-bin/diagrams?pageSize=100").ShouldBe(Ok)).Items();

    // ───────────────────────── 分享与协作 ─────────────────────────

    protected async Task AddCollaboratorAsync(ApiSession owner, string diagramId, Guid userId, string accessLevel) =>
        await owner.Post($"/api/v1/diagrams/{diagramId}/collaborators", new { userId, accessLevel }).ShouldBe(Created);

    protected Task<HttpResponseMessage> CreateShareRawAsync(
        ApiSession owner, string diagramId, string mode = "latest", int? fixedVersion = null, DateTimeOffset? expiresAt = null) =>
        owner.Post($"/api/v1/diagrams/{diagramId}/share-links", new { mode, fixedVersion, expiresAt });

    protected async Task<JsonNode> CreateShareAsync(
        ApiSession owner, string diagramId, string mode = "latest", int? fixedVersion = null, DateTimeOffset? expiresAt = null) =>
        await CreateShareRawAsync(owner, diagramId, mode, fixedVersion, expiresAt).ShouldBe(Created);

    protected Task<HttpResponseMessage> OpenShareAsync(string token) => Anonymous().Get($"/api/v1/shares/{token}");

    protected async Task<JsonArray> ListShareLinksAsync(ApiSession owner, string diagramId) =>
        (await owner.Get($"/api/v1/diagrams/{diagramId}/share-links").ShouldBe(Ok)).Items();

    protected async Task<JsonNode> FindShareLinkAsync(ApiSession owner, string diagramId, string linkId) =>
        (await ListShareLinksAsync(owner, diagramId)).Single(l => l!["id"]!.GetValue<string>() == linkId)!;

    // ───────────────────────── 角色权限矩阵 ─────────────────────────

    protected async Task<string[]> GetRolePermissionsAsync(string roleCode)
    {
        var admin = await AdminAsync();
        var json = await admin.Get("/api/v1/admin/roles").ShouldBe(Ok);
        var role = json["roles"]!.AsArray().Single(r => r!["code"]!.GetValue<string>() == roleCode)!;
        return role["enabledPermissions"]!.AsArray().Select(p => p!.GetValue<string>()).ToArray();
    }

    protected async Task SetRolePermissionsAsync(string roleCode, IEnumerable<string> permissions)
    {
        var admin = await AdminAsync();
        await admin.Put($"/api/v1/admin/roles/{roleCode}/permissions", new { enabledPermissions = permissions.ToArray() })
            .ShouldBe(Ok);
    }

    /// <summary>临时修改某角色的权限集合，执行完用例主体后无论成败都恢复原配置（AC-01「每次检查后恢复授权配置」）。</summary>
    protected async Task WithRolePermissionsAsync(
        string roleCode, Func<string[], IEnumerable<string>> mutate, Func<Task> body)
    {
        var original = await GetRolePermissionsAsync(roleCode);
        try
        {
            await SetRolePermissionsAsync(roleCode, mutate(original));
            await body();
        }
        finally
        {
            await SetRolePermissionsAsync(roleCode, original);
        }
    }

    // ───────────────────────── 其他 ─────────────────────────

    protected static string DateOffset(int days) => DateTime.UtcNow.Date.AddDays(days).ToString("yyyy-MM-dd");

    protected static byte[] Utf8(string text) => Encoding.UTF8.GetBytes(text);

    protected static MultipartFormDataContent DrawioFile(byte[] bytes, string fileName, string? title = null, string? folderId = null)
    {
        var content = new MultipartFormDataContent();
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/octet-stream");
        content.Add(file, "file", fileName);
        if (title is not null)
        {
            content.Add(new StringContent(title, Encoding.UTF8), "title");
        }

        if (folderId is not null)
        {
            content.Add(new StringContent(folderId), "folderId");
        }

        return content;
    }
}
