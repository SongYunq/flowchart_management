using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace FlowchartSystem.GreyBoxTests.Infrastructure;

public sealed class GreyBoxSession
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public GreyBoxSession(HttpClient http)
    {
        Http = http;
    }

    public HttpClient Http { get; }
    public string? Token { get; private set; }
    public Guid UserId { get; init; }
    public string Username { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;

    public void UseToken(string? token)
    {
        Token = token;
        Http.DefaultRequestHeaders.Authorization =
            token is null ? null : new AuthenticationHeaderValue("Bearer", token);
    }

    public Task<HttpResponseMessage> Get(string url) => Http.GetAsync(url);
    public Task<HttpResponseMessage> Post(string url, object? body = null) => Http.PostAsync(url, Json(body));
    public Task<HttpResponseMessage> Put(string url, object? body) => Http.PutAsync(url, Json(body));
    public Task<HttpResponseMessage> Patch(string url, object? body) => Http.PatchAsync(url, Json(body));

    public Task<HttpResponseMessage> Delete(string url, object? body = null)
    {
        var req = new HttpRequestMessage(HttpMethod.Delete, url) { Content = Json(body) };
        return Http.SendAsync(req);
    }

    public Task<HttpResponseMessage> PostMultipart(string url, MultipartFormDataContent content) =>
        Http.PostAsync(url, content);

    private static HttpContent? Json(object? body) =>
        body is null ? null : JsonContent.Create(body, options: JsonOptions);
}

public static class GreyBoxAssert
{
    public static async Task<JsonNode> ShouldBe(this Task<HttpResponseMessage> responseTask, HttpStatusCode expected) =>
        await (await responseTask).ShouldBe(expected);

    public static async Task<JsonNode> ShouldBe(this HttpResponseMessage response, HttpStatusCode expected)
    {
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(
            response.StatusCode == expected,
            $"期望 HTTP {(int)expected}，实际 HTTP {(int)response.StatusCode}。响应：{body}");
        return string.IsNullOrWhiteSpace(body) ? new JsonObject() : (JsonNode.Parse(body) ?? new JsonObject());
    }

    public static async Task<JsonNode> ShouldFail(
        this Task<HttpResponseMessage> responseTask, HttpStatusCode expected, string errorCode) =>
        await (await responseTask).ShouldFail(expected, errorCode);

    public static async Task<JsonNode> ShouldFail(
        this HttpResponseMessage response, HttpStatusCode expected, string errorCode)
    {
        var json = await response.ShouldBe(expected);
        Assert.Equal(errorCode, json["code"]?.GetValue<string>());
        return json;
    }

    public static string Str(this JsonNode json, string prop) => json[prop]!.GetValue<string>();
    public static int Int(this JsonNode json, string prop) => json[prop]!.GetValue<int>();
    public static JsonArray Items(this JsonNode json) => json["items"]!.AsArray();
}

[Collection(GreyBoxCollection.Name)]
public abstract class GreyBoxTestBase
{
    protected const string AdminUsername = "admin";
    protected const string AdminPassword = "Admin1234!";
    protected const string DefaultPassword = "Passw0rd!2026";

    protected GreyBoxTestBase(GreyBoxFactory factory)
    {
        Factory = factory;
    }

    protected GreyBoxFactory Factory { get; }

    protected GreyBoxSession AnonymousClient() => new(Factory.CreateClient());

    protected async Task<GreyBoxSession> LoginAsync(string username, string password)
    {
        var anon = AnonymousClient();
        var json = await anon.Post("/api/v1/auth/login", new { username, password }).ShouldBe(HttpStatusCode.OK);
        var user = json["user"]!;
        var session = new GreyBoxSession(anon.Http)
        {
            UserId = Guid.Parse(user.Str("id")),
            Username = user.Str("username"),
            Name = user.Str("name")
        };
        session.UseToken(json.Str("accessToken"));
        return session;
    }

    protected Task<GreyBoxSession> AdminClientAsync() => LoginAsync(AdminUsername, AdminPassword);

    protected static string NewUsername() => "gb" + Guid.NewGuid().ToString("N")[..14];

    protected async Task<GreyBoxSession> NewUserAsync(string[]? roles = null, string? password = null, string? name = null)
    {
        var admin = await AdminClientAsync();
        var username = NewUsername();
        var pwd = password ?? DefaultPassword;
        await admin.Post("/api/v1/admin/users", new
        {
            username,
            name = name ?? "灰盒" + username[^4..],
            password = pwd,
            roles = roles ?? new[] { "User" }
        }).ShouldBe(HttpStatusCode.Created);
        return await LoginAsync(username, pwd);
    }

    protected async Task<Guid> CreateDiagramAsync(GreyBoxSession owner, string? title = null, Guid? folderId = null)
    {
        var json = await owner.Post("/api/v1/diagrams", new
        {
            title = title ?? $"灰盒图-{Guid.NewGuid():N}"[..16],
            folderId
        }).ShouldBe(HttpStatusCode.Created);
        return Guid.Parse(json.Str("id"));
    }

    protected async Task<int> SaveDiagramAsync(GreyBoxSession user, Guid diagramId, int baseVersion, string xml, bool forceOverwrite = false)
    {
        var json = await user.Put($"/api/v1/diagrams/{diagramId}/content", new
        {
            baseVersion,
            forceOverwrite,
            xml
        }).ShouldBe(HttpStatusCode.OK);
        return json.Int("currentVersion");
    }

    protected async Task<(Guid LinkId, string Token)> CreateShareAsync(
        GreyBoxSession owner, Guid diagramId, string mode = "latest", int? fixedVersion = null, DateTimeOffset? expiresAt = null)
    {
        var json = await owner.Post($"/api/v1/diagrams/{diagramId}/share-links", new
        {
            mode,
            fixedVersion,
            expiresAt
        }).ShouldBe(HttpStatusCode.Created);
        return (Guid.Parse(json.Str("id")), json.Str("token"));
    }

    protected async Task AddCollaboratorAsync(GreyBoxSession owner, Guid diagramId, Guid userId, string accessLevel) =>
        await owner.Post($"/api/v1/diagrams/{diagramId}/collaborators", new { userId, accessLevel })
            .ShouldBe(HttpStatusCode.Created);

    protected async Task WithRestoredPermissionsAsync(string roleCode, Func<Task> body)
    {
        var admin = await AdminClientAsync();
        var matrix = await admin.Get("/api/v1/admin/roles").ShouldBe(HttpStatusCode.OK);
        var original = matrix["roles"]!.AsArray()
            .Single(r => r!["code"]!.GetValue<string>() == roleCode)!["enabledPermissions"]!
            .AsArray().Select(p => p!.GetValue<string>()).ToArray();
        try
        {
            await body();
        }
        finally
        {
            await admin.Put($"/api/v1/admin/roles/{roleCode}/permissions", new { enabledPermissions = original })
                .ShouldBe(HttpStatusCode.OK);
        }
    }

    protected static string Sha256Hex(byte[] bytes) =>
        Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    protected static byte[] BuildExactUtf8DrawioBytes(int targetByteCount)
    {
        const string head = "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\r\n<mxfile host=\"greybox\"><!--";
        const string tail = "--></mxfile>\r\n";
        var fixedBytes = Encoding.UTF8.GetByteCount(head + tail);
        var remaining = targetByteCount - fixedBytes;
        var sb = new StringBuilder(targetByteCount);
        sb.Append(head);
        const string chunk = "灰盒TOAST无损样本-";
        var chunkBytes = Encoding.UTF8.GetByteCount(chunk);
        while (remaining >= chunkBytes + 16)
        {
            sb.Append(chunk);
            remaining -= chunkBytes;
        }
        sb.Append('a', remaining);
        sb.Append(tail);
        var result = Encoding.UTF8.GetBytes(sb.ToString());
        Assert.Equal(targetByteCount, result.Length);
        return result;
    }
}
