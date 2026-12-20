using System.IO.Compression;
using System.Net.Http.Headers;
using System.Text;
using FlowchartSystem.GreyBoxTests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace FlowchartSystem.GreyBoxTests.Tests;

/// <summary>模块五：审计日志落库口径、HTTP Brotli/Gzip 压缩、同源静态资源分级缓存与全局中文脱敏灰盒测试。</summary>
public sealed class GB5_AuditLogAndHttpTransportTests : GreyBoxTestBase
{
    public GB5_AuditLogAndHttpTransportTests(GreyBoxFactory factory) : base(factory) { }

    [Fact(DisplayName = "GB-TRN-01 审计日志落库 target 规范口径、动作检索与确定性倒序分页（A6 / §4.4 / §11.2）")]
    public async Task GB_TRN_01_AuditLogFormatAndDeterministicOrder()
    {
        var admin = await AdminClientAsync();
        var user1 = await NewUserAsync(name: "甲测试");
        var user2 = await NewUserAsync(name: "乙测试");

        var title = $"日志图-{Guid.NewGuid():N}"[..14];
        var diagramId = await CreateDiagramAsync(user1, title);
        await SaveDiagramAsync(user1, diagramId, 0, "<mxfile/>");
        await AddCollaboratorAsync(user1, diagramId, user2.UserId, "edit");
        await user1.Post($"/api/v1/diagrams/{diagramId}/transfer", new { newOwnerId = user2.UserId })
            .ShouldBe(HttpStatusCode.OK);
        await admin.Patch($"/api/v1/admin/users/{user1.UserId}/status", new { isActive = false })
            .ShouldBe(HttpStatusCode.OK);

        await Factory.WithDbAsync(async db =>
        {
            var logs = await db.AuditLogs.AsNoTracking()
                .Where(l => l.OperatorId == user1.UserId || l.OperatorId == admin.UserId)
                .ToListAsync();

            Assert.Contains(logs, l => l.Action == "登录系统" && l.Target == $"{user1.Name}（@{user1.Username}）");
            Assert.Contains(logs, l => l.Action == "添加协作者" && l.Target == $"{title} · {user2.Name}");
            Assert.Contains(logs, l => l.Action == "转交所有权" && l.Target == $"{title} → {user2.Name}");
            Assert.Contains(logs, l => l.Action == "停用账号" && l.Target == $"{user1.Name}（@{user1.Username}）");
        });

        // target 参数同时匹配操作行为关键词（如 "停用账号"）与操作对象
        var byActionKeyword = await admin.Get(
            $"/api/v1/admin/audit-logs?target={Uri.EscapeDataString("停用账号")}&operator={admin.Username}&pageSize=15")
            .ShouldBe(HttpStatusCode.OK);
        Assert.Contains(byActionKeyword.Items(), i =>
            i!["action"]!.GetValue<string>() == "停用账号" &&
            i["target"]!.GetValue<string>() == $"{user1.Name}（@{user1.Username}）");

        // 核验确定性倒序（createdAt 降序，同时间按 id 降序）
        var ordered = await admin.Get("/api/v1/admin/audit-logs?pageSize=20").ShouldBe(HttpStatusCode.OK);
        var rows = ordered.Items()
            .Select(i => (Time: DateTimeOffset.Parse(i!["createdAt"]!.GetValue<string>()), Id: Guid.Parse(i["id"]!.GetValue<string>())))
            .ToList();
        for (var idx = 1; idx < rows.Count; idx++)
        {
            Assert.True(
                rows[idx - 1].Time > rows[idx].Time ||
                (rows[idx - 1].Time == rows[idx].Time && rows[idx - 1].Id.CompareTo(rows[idx].Id) > 0),
                "操作日志未按 created_at DESC, id DESC 排序。");
        }
    }

    [Fact(DisplayName = "GB-TRN-02 HTTP Brotli 与 Gzip 响应压缩生效且解压后内容完整无损（设计文档 §1.3）")]
    public async Task GB_TRN_02_BrotliAndGzipResponseCompression()
    {
        var owner = await NewUserAsync();
        var diagramId = await CreateDiagramAsync(owner);
        var bigXml = Encoding.UTF8.GetString(BuildExactUtf8DrawioBytes(32 * 1024));
        await SaveDiagramAsync(owner, diagramId, 0, bigXml);

        async Task<string> FetchCompressedExportAsync(string encoding)
        {
            using var rawClient = Factory.CreateClient();
            using var req = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/diagrams/{diagramId}/export");
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", owner.Token);
            req.Headers.AcceptEncoding.ParseAdd(encoding);

            using var resp = await rawClient.SendAsync(req);
            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
            Assert.Contains(encoding, resp.Content.Headers.ContentEncoding);

            await using var compressedStream = await resp.Content.ReadAsStreamAsync();
            await using Stream decompressor = encoding == "br"
                ? new BrotliStream(compressedStream, CompressionMode.Decompress)
                : new GZipStream(compressedStream, CompressionMode.Decompress);
            using var reader = new StreamReader(decompressor, Encoding.UTF8);
            return await reader.ReadToEndAsync();
        }

        Assert.Equal(bigXml, await FetchCompressedExportAsync("br"));
        Assert.Equal(bigXml, await FetchCompressedExportAsync("gzip"));
    }

    [Fact(DisplayName = "GB-TRN-03 同源静态托管与分级强缓存策略（prototype/ 与离线 draw.io，设计文档 §1.3 / T3）")]
    public async Task GB_TRN_03_StaticHostingAndTieredCacheHeaders()
    {
        using var client = Factory.CreateClient();

        // 1. index.html -> no-cache
        using (var resp = await client.GetAsync("/"))
        {
            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
            Assert.Contains("no-cache", resp.Headers.CacheControl?.ToString() ?? string.Empty);
        }

        // 2. 带 ?v= 的前端模块 -> 30 天强缓存 immutable
        using (var resp = await client.GetAsync("/app.js?v=20261217"))
        {
            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
            var cc = resp.Headers.CacheControl?.ToString() ?? string.Empty;
            Assert.Contains("max-age=2592000", cc);
            Assert.Contains("immutable", cc);
        }

        // 3. 无 ?v= 的前端资源 -> 10 分钟短期缓存
        using (var resp = await client.GetAsync("/app.js"))
        {
            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
            Assert.Contains("max-age=600", resp.Headers.CacheControl?.ToString() ?? string.Empty);
        }

        // 4. draw.io 入口与配置脚本 -> 10 分钟短期缓存
        foreach (var path in new[] { "/vendor/drawio/webapp/index.html", "/vendor/drawio/webapp/js/PreConfig.js" })
        {
            using var resp = await client.GetAsync(path);
            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
            Assert.Contains("max-age=600", resp.Headers.CacheControl?.ToString() ?? string.Empty);
        }

        // 5. draw.io 内核大包（使用 HEAD 校验）-> 30 天强缓存 immutable
        using (var headReq = new HttpRequestMessage(HttpMethod.Head, "/vendor/drawio/webapp/js/app.min.js"))
        using (var resp = await client.SendAsync(headReq))
        {
            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
            var cc = resp.Headers.CacheControl?.ToString() ?? string.Empty;
            Assert.Contains("max-age=2592000", cc);
            Assert.Contains("immutable", cc);
        }
    }

    [Fact(DisplayName = "GB-TRN-04 未知 API 兜底路由、畸形 JSON 与模型绑定错误均返回中文脱敏 JSON（UI2）")]
    public async Task GB_TRN_04_FallbackAndModelBindingChineseSanitization()
    {
        var user = await NewUserAsync();

        static void AssertChineseSanitized(JsonNode json, string rawBody)
        {
            var code = json.Str("code");
            var msg = json.Str("message");
            Assert.False(string.IsNullOrWhiteSpace(code));
            Assert.True(msg.Any(c => c >= 0x4E00 && c <= 0x9FFF), $"错误提示应包含中文，实际：{msg}");
            Assert.False(string.IsNullOrWhiteSpace(json["traceId"]?.GetValue<string>()));
            Assert.DoesNotContain("Npgsql", rawBody, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Exception", rawBody, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("5432", rawBody, StringComparison.OrdinalIgnoreCase);
        }

        // 1. 未知 /api/* 兜底 404 JSON
        var notFoundResp = await user.Get("/api/v1/non-existent-endpoint");
        var notFoundBody = await notFoundResp.Content.ReadAsStringAsync();
        var notFoundJson = await notFoundResp.ShouldFail(HttpStatusCode.NotFound, "RESOURCE_NOT_FOUND");
        AssertChineseSanitized(notFoundJson, notFoundBody);

        // 2. 畸形 JSON -> GlobalExceptionMiddleware 捕获 JsonException 返回中文 400
        using var malformedContent = new StringContent("{ invalid json", Encoding.UTF8, "application/json");
        var badJsonResp = await AnonymousClient().Http.PostAsync("/api/v1/auth/login", malformedContent);
        var badJsonBody = await badJsonResp.Content.ReadAsStringAsync();
        var badJson = await badJsonResp.ShouldFail(HttpStatusCode.BadRequest, "VALIDATION_ERROR");
        AssertChineseSanitized(badJson, badJsonBody);

        // 3. 模型绑定类型错误（pageSize 传字符串）-> InvalidModelStateResponseFactory 返回中文 400
        var invalidQueryResp = await user.Get("/api/v1/diagrams?pageSize=notAnInt");
        var invalidQueryBody = await invalidQueryResp.Content.ReadAsStringAsync();
        var invalidQueryJson = await invalidQueryResp.ShouldFail(HttpStatusCode.BadRequest, "VALIDATION_ERROR");
        AssertChineseSanitized(invalidQueryJson, invalidQueryBody);
    }
}
