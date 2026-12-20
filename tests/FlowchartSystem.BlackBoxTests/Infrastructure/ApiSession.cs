using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace FlowchartSystem.BlackBoxTests.Infrastructure;

/// <summary>
/// 一个「浏览器会话」：持有独立 HttpClient 与（可选的）登录令牌。
/// 匿名访客使用不带令牌的会话。
/// </summary>
public sealed class ApiSession
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public ApiSession(HttpClient http)
    {
        Http = http;
    }

    public HttpClient Http { get; }
    public string? Token { get; private set; }
    public Guid UserId { get; init; }
    public string Username { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string Password { get; set; } = string.Empty;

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
        var request = new HttpRequestMessage(HttpMethod.Delete, url) { Content = Json(body) };
        return Http.SendAsync(request);
    }

    public Task<HttpResponseMessage> PostMultipart(string url, MultipartFormDataContent content) =>
        Http.PostAsync(url, content);

    private static HttpContent? Json(object? body) =>
        body is null ? null : JsonContent.Create(body, options: JsonOptions);
}

/// <summary>
/// 响应断言工具：失败时把实际状态码与响应体打印出来，便于定位缺陷。
/// </summary>
public static class HttpAssert
{
    public static async Task<JsonNode> ShouldBe(this Task<HttpResponseMessage> responseTask, HttpStatusCode expected)
    {
        var response = await responseTask;
        return await response.ShouldBe(expected);
    }

    public static async Task<JsonNode> ShouldBe(this HttpResponseMessage response, HttpStatusCode expected)
    {
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(
            response.StatusCode == expected,
            $"期望 HTTP {(int)expected}，实际 HTTP {(int)response.StatusCode}。{Describe(response, body)}");
        return Parse(body);
    }

    /// <summary>断言失败响应：状态码 + 业务错误码（code 字段）。</summary>
    public static async Task<JsonNode> ShouldFail(
        this Task<HttpResponseMessage> responseTask, HttpStatusCode expected, string errorCode)
    {
        var response = await responseTask;
        return await response.ShouldFail(expected, errorCode);
    }

    public static async Task<JsonNode> ShouldFail(
        this HttpResponseMessage response, HttpStatusCode expected, string errorCode)
    {
        var json = await response.ShouldBe(expected);
        var actualCode = json["code"]?.GetValue<string>();
        Assert.True(actualCode == errorCode, $"期望错误码 {errorCode}，实际 {actualCode ?? "（无）"}。{json.ToJsonString()}");
        var message = json["message"]?.GetValue<string>() ?? string.Empty;
        Assert.True(ContainsChinese(message), $"错误提示应为中文（UI2），实际：{message}");
        return json;
    }

    /// <summary>断言状态码在允许集合内（接口文档对同一场景允许多个状态码时使用）。</summary>
    public static async Task<JsonNode> ShouldBeOneOf(
        this Task<HttpResponseMessage> responseTask, params HttpStatusCode[] expected)
    {
        var response = await responseTask;
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(
            expected.Contains(response.StatusCode),
            $"期望 HTTP {string.Join("/", expected.Select(s => (int)s))}，实际 HTTP {(int)response.StatusCode}。{Describe(response, body)}");
        return Parse(body);
    }

    /// <summary>
    /// 断言「访问被拒绝」：403 或 404，且响应体不含任何图形内容（N1 / T7）。
    /// </summary>
    public static async Task ShouldBeDeniedWithoutContent(this Task<HttpResponseMessage> responseTask)
    {
        var response = await responseTask;
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(
            response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.NotFound,
            $"期望访问被拒绝（HTTP 403/404），实际 HTTP {(int)response.StatusCode}。{Describe(response, body)}");
        AssertNoDiagramContent(body);
    }

    public static void AssertNoDiagramContent(string body)
    {
        Assert.DoesNotContain("<mxfile", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("mxGraphModel", body, StringComparison.OrdinalIgnoreCase);
    }

    public static JsonArray Items(this JsonNode json) => json["items"]!.AsArray();

    public static string Str(this JsonNode json, string property) => json[property]!.GetValue<string>();

    public static int Int(this JsonNode json, string property) => json[property]!.GetValue<int>();

    public static bool Bool(this JsonNode json, string property) => json[property]!.GetValue<bool>();

    private static JsonNode Parse(string body)
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            return new JsonObject();
        }

        try
        {
            return JsonNode.Parse(body) ?? new JsonObject();
        }
        catch (JsonException)
        {
            return new JsonObject { ["__raw"] = body };
        }
    }

    private static string Describe(HttpResponseMessage response, string body)
    {
        var request = response.RequestMessage;
        var shortBody = body.Length > 600 ? body[..600] + "…" : body;
        return $"请求：{request?.Method} {request?.RequestUri?.PathAndQuery}；响应体：{shortBody}";
    }

    private static bool ContainsChinese(string text) => text.Any(c => c >= 0x4E00 && c <= 0x9FFF);
}

/// <summary>测试用 draw.io XML 样本生成器。</summary>
public static class DrawioSamples
{
    public static string Diagram(string label) =>
        "<mxfile host=\"blackbox-test\"><diagram id=\"p1\" name=\"第 1 页\"><mxGraphModel><root>" +
        "<mxCell id=\"0\"/><mxCell id=\"1\" parent=\"0\"/>" +
        $"<mxCell id=\"n1\" value=\"{label}\" style=\"rounded=1;\" vertex=\"1\" parent=\"1\">" +
        "<mxGeometry x=\"40\" y=\"40\" width=\"160\" height=\"60\" as=\"geometry\"/></mxCell>" +
        "<mxCell id=\"n2\" value=\"结束\" vertex=\"1\" parent=\"1\"><mxGeometry x=\"260\" y=\"40\" width=\"120\" height=\"60\" as=\"geometry\"/></mxCell>" +
        "<mxCell id=\"e1\" edge=\"1\" parent=\"1\" source=\"n1\" target=\"n2\"><mxGeometry relative=\"1\" as=\"geometry\"/></mxCell>" +
        "</root></mxGraphModel></diagram></mxfile>";

    /// <summary>生成 UTF-8 字节数恰好为 <paramref name="byteCount"/> 的 XML 文本（含中文以覆盖多字节字符）。</summary>
    public static string OfExactUtf8Size(int byteCount)
    {
        const string head = "<mxfile host=\"blackbox-test\"><diagram id=\"big\" name=\"大图样本\"><!--";
        const string tail = "--></diagram></mxfile>";
        var fixedBytes = Encoding.UTF8.GetByteCount(head + tail);
        var remaining = byteCount - fixedBytes;
        if (remaining < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(byteCount));
        }

        var sb = new StringBuilder(byteCount);
        sb.Append(head);
        // 先用 3 字节的中文字符填充大部分，再用 ASCII 补齐，保证字节数精确
        const string chunk = "流程图5MB样本-";
        var chunkBytes = Encoding.UTF8.GetByteCount(chunk);
        while (remaining >= chunkBytes + 16)
        {
            sb.Append(chunk);
            remaining -= chunkBytes;
        }

        sb.Append('x', remaining);
        sb.Append(tail);
        var result = sb.ToString();
        if (Encoding.UTF8.GetByteCount(result) != byteCount)
        {
            throw new InvalidOperationException("样本字节数计算错误。");
        }

        return result;
    }
}
