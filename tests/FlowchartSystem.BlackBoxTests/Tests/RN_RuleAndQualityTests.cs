using FlowchartSystem.BlackBoxTests.Infrastructure;

namespace FlowchartSystem.BlackBoxTests.Tests;

/// <summary>跨功能业务规则（R1 / R3 / R8 / R10）、非功能需求（N1–N4）与补充功能 P2。</summary>
public sealed class RN_RuleAndQualityTests : BlackBoxTestBase
{
    public RN_RuleAndQualityTests(BlackBoxFactory factory) : base(factory) { }

    // ───────────── R1 登录边界 ─────────────

    [Fact(DisplayName = "BB-R1-01 除分享只读接口外，所有业务接口未登录访问均返回 401")]
    public async Task R1_01_AllBusinessEndpointsRequireLogin()
    {
        var owner = await NewUserAsync();
        var (id, _) = await NewSavedDiagramAsync(owner);
        var guest = Anonymous();
        var fakeId = Guid.NewGuid();

        var requests = new (string Name, Func<Task<HttpResponseMessage>> Send)[]
        {
            ("GET /users/me", () => guest.Get("/api/v1/users/me")),
            ("PUT /users/me/password", () => guest.Put("/api/v1/users/me/password", new { currentPassword = "a", newPassword = "b" })),
            ("PATCH /users/me/preferences", () => guest.Patch("/api/v1/users/me/preferences", new { defaultShowGrid = false })),
            ("GET /users/lookup", () => guest.Get("/api/v1/users/lookup")),
            ("GET /folders", () => guest.Get("/api/v1/folders")),
            ("POST /folders", () => guest.Post("/api/v1/folders", new { name = "匿名" })),
            ("GET /diagrams", () => guest.Get("/api/v1/diagrams")),
            ("POST /diagrams", () => guest.Post("/api/v1/diagrams", new { title = "匿名" })),
            ("GET /diagrams/{id}", () => guest.Get($"/api/v1/diagrams/{id}")),
            ("GET /diagrams/{id}/versions", () => guest.Get($"/api/v1/diagrams/{id}/versions")),
            ("POST /diagrams/{id}/copy", () => guest.Post($"/api/v1/diagrams/{id}/copy", new { })),
            ("GET /diagrams/{id}/share-links", () => guest.Get($"/api/v1/diagrams/{id}/share-links")),
            ("GET /diagrams/{id}/collaborators", () => guest.Get($"/api/v1/diagrams/{id}/collaborators")),
            ("GET /recycle-bin/diagrams", () => guest.Get("/api/v1/recycle-bin/diagrams")),
            ("POST /recycle-bin/.../restore", () => guest.Post($"/api/v1/recycle-bin/diagrams/{fakeId}/restore")),
            ("GET /admin/users", () => guest.Get("/api/v1/admin/users")),
            ("GET /admin/roles", () => guest.Get("/api/v1/admin/roles")),
            ("GET /admin/diagrams", () => guest.Get("/api/v1/admin/diagrams")),
            ("GET /admin/audit-logs", () => guest.Get("/api/v1/admin/audit-logs")),
            ("POST /auth/logout", () => guest.Post("/api/v1/auth/logout"))
        };

        var failures = new List<string>();
        foreach (var (name, send) in requests)
        {
            var response = await send();
            var body = await response.Content.ReadAsStringAsync();
            if (response.StatusCode != Unauthorized)
            {
                failures.Add($"{name} → HTTP {(int)response.StatusCode}");
            }

            HttpAssert.AssertNoDiagramContent(body);
        }

        Assert.True(failures.Count == 0, "以下接口未拒绝匿名访问：" + string.Join("；", failures));
    }

    // ───────────── R3 / AC-04 固定版本退出历史 ─────────────

    [Fact(DisplayName = "BB-R3-01 固定版本被历史淘汰后，固定版链接仍可查看；最后一条失效后副本被清理（AC-04）")]
    public async Task R3_01_FixedSnapshotSurvivesHistoryEviction()
    {
        var owner = await NewUserAsync();
        var (id, xmls) = await NewSavedDiagramAsync(owner, versions: 1);
        var linkA = await CreateShareAsync(owner, id, "fixed", fixedVersion: 1);
        var linkB = await CreateShareAsync(owner, id, "fixed", fixedVersion: 1);

        // 继续保存 20 次，使第 1 版被「最近 20 版」策略淘汰
        for (var v = 1; v <= 20; v++)
        {
            await SaveOkAsync(owner, id, v, DrawioSamples.Diagram($"后续第{v + 1}版"));
        }

        await owner.Get($"/api/v1/diagrams/{id}/versions/1").ShouldFail(NotFound, "RESOURCE_NOT_FOUND");
        await owner.Post($"/api/v1/diagrams/{id}/versions/1/rollback", new { }).ShouldFail(NotFound, "RESOURCE_NOT_FOUND");

        Assert.Equal(xmls[0], (await OpenShareAsync(linkA.Str("token")).ShouldBe(Ok)).Str("xml"));
        Assert.Equal(xmls[0], (await OpenShareAsync(linkB.Str("token")).ShouldBe(Ok)).Str("xml"));

        await owner.Delete($"/api/v1/diagrams/{id}/share-links/{Id(linkA)}").ShouldBe(NoContent);
        Assert.Equal(xmls[0], (await OpenShareAsync(linkB.Str("token")).ShouldBe(Ok)).Str("xml"));

        await owner.Delete($"/api/v1/diagrams/{id}/share-links/{Id(linkB)}").ShouldBe(NoContent);
        await OpenShareAsync(linkB.Str("token")).ShouldFail(NotFound, "SHARE_LINK_INVALID");

        // 【灰盒核对】分享副本不在接口中暴露，直接查询测试库确认已清理
        Assert.Equal(0, await Factory.CountShareSnapshotsAsync(Guid.Parse(id)));
    }

    // ───────────── R8 / AC-07 回收与还原 ─────────────

    [Fact(DisplayName = "BB-R8-01 移入回收站后链接失效、协作者无法访问和保存；还原后协作恢复、旧链接仍失效（AC-07）")]
    public async Task R8_01_RecycleFreezesSharingAndCollaboration()
    {
        var owner = await NewUserAsync();
        var editor = await NewUserAsync();
        var (id, _) = await NewSavedDiagramAsync(owner);
        await AddCollaboratorAsync(owner, id, editor.UserId, "edit");
        var token = (await CreateShareAsync(owner, id)).Str("token");
        var opened = await GetDiagramAsync(editor, id); // 协作者已打开编辑器

        await owner.Delete($"/api/v1/diagrams/{id}").ShouldBe(NoContent);

        await OpenShareAsync(token).ShouldFail(NotFound, "SHARE_LINK_INVALID");
        await editor.Get($"/api/v1/diagrams/{id}").ShouldBeDeniedWithoutContent();
        await SaveAsync(editor, id, opened.Int("currentVersion"), DrawioSamples.Diagram("回收后保存")).ShouldBeDeniedWithoutContent();
        Assert.False(ContainsId(await ListDiagramsAsync(editor, "scope=collaborated"), id));

        await owner.Post($"/api/v1/recycle-bin/diagrams/{id}/restore").ShouldBe(Ok);

        Assert.Equal("edit", (await GetDiagramAsync(editor, id)).Str("accessLevel"));
        Assert.Equal(2, await SaveOkAsync(editor, id, 1, DrawioSamples.Diagram("还原后保存")));
        await OpenShareAsync(token).ShouldFail(NotFound, "SHARE_LINK_INVALID");

        var fresh = await CreateShareAsync(owner, id);
        await OpenShareAsync(fresh.Str("token")).ShouldBe(Ok);
    }

    // ───────────── R10 原始图内容 ─────────────

    [Fact(DisplayName = "BB-R10-01 服务端不解析不改写 XML：非规范内容也原样往返")]
    public async Task R10_01_RawContentRoundTrip()
    {
        var owner = await NewUserAsync();
        var id = Id(await CreateDiagramAsync(owner));
        // 刻意构造「不合法的 XML」+ 特殊字符 + 多种换行，服务端若解析或格式化必然改变内容
        var raw = "  <mxfile>\t<diagram name=\"未闭合\">\r\n<<不是合法XML>> & &amp; 😀 中文 \n\r\n  ";

        await SaveOkAsync(owner, id, 0, raw);

        Assert.Equal(raw, (await GetDiagramAsync(owner, id)).Str("xml"));
        var exported = await owner.Get($"/api/v1/diagrams/{id}/export");
        Assert.Equal(Utf8(raw), await exported.Content.ReadAsByteArrayAsync());
        Assert.Equal(raw, (await owner.Get($"/api/v1/diagrams/{id}/versions/1").ShouldBe(Ok)).Str("xml"));
    }

    // ───────────── N1 管理员内容隔离 ─────────────

    [Fact(DisplayName = "BB-N1-01 管理员可获取他人图的元数据，但响应不含图形内容、预览或令牌")]
    public async Task N1_01_AdminMetadataHasNoContent()
    {
        var owner = await NewUserAsync();
        var title = Uniq("元数据图");
        var (id, _) = await NewSavedDiagramAsync(owner, title: title);
        await CreateShareAsync(owner, id);

        var response = await (await AdminAsync()).Get($"/api/v1/admin/diagrams?keyword={Uri.EscapeDataString(title)}");
        var body = await response.Content.ReadAsStringAsync();
        var json = await response.ShouldBe(Ok);

        var item = json.Items().Single()!;
        Assert.Equal(title, item.Str("title"));
        Assert.Equal(owner.Username, item.Str("creatorUsername"));
        foreach (var forbidden in new[] { "xml", "thumbnail", "token" })
        {
            Assert.Null(item[forbidden]);
        }

        HttpAssert.AssertNoDiagramContent(body);
        Assert.DoesNotContain("data:image", body);
    }

    [Fact(DisplayName = "BB-N1-02 管理员直接请求他人图的编辑、预览、历史、导出、保存均被拒绝")]
    public async Task N1_02_AdminCannotReadOthersContent()
    {
        var owner = await NewUserAsync();
        var admin = await AdminAsync();
        var (id, xmls) = await NewSavedDiagramAsync(owner, versions: 2);

        await admin.Get($"/api/v1/diagrams/{id}").ShouldBeDeniedWithoutContent();
        await admin.Get($"/api/v1/diagrams/{id}/versions").ShouldBeDeniedWithoutContent();
        await admin.Get($"/api/v1/diagrams/{id}/versions/1").ShouldBeDeniedWithoutContent();
        await admin.Get($"/api/v1/diagrams/{id}/export").ShouldBeDeniedWithoutContent();
        await admin.Post($"/api/v1/diagrams/{id}/versions/1/rollback", new { }).ShouldBeDeniedWithoutContent();
        await admin.Post($"/api/v1/diagrams/{id}/copy", new { }).ShouldBeDeniedWithoutContent();
        await SaveAsync(admin, id, 2, DrawioSamples.Diagram("管理员改写"), forceOverwrite: true).ShouldBeDeniedWithoutContent();

        var detail = await GetDiagramAsync(owner, id);
        Assert.Equal(xmls[1], detail.Str("xml"));
        Assert.Equal(2, detail.Int("currentVersion"));
        Assert.False(ContainsId(await ListDiagramsAsync(admin, "scope=all&pageSize=100"), id));
    }

    // ───────────── N3 并发保存 ─────────────

    [Fact(DisplayName = "BB-N3-01 两个编辑者加载同一版本：后提交者冲突，放弃时保持原样，覆盖时新增一版")]
    public async Task N3_01_TwoEditorsConcurrentSave()
    {
        var owner = await NewUserAsync();   // 甲
        var editor = await NewUserAsync();  // 乙
        var (id, _) = await NewSavedDiagramAsync(owner);
        await AddCollaboratorAsync(owner, id, editor.UserId, "edit");

        var baseForEditor = (await GetDiagramAsync(editor, id)).Int("currentVersion");
        var baseForOwner = (await GetDiagramAsync(owner, id)).Int("currentVersion");
        Assert.Equal(baseForOwner, baseForEditor);

        var ownerXml = DrawioSamples.Diagram("甲先保存");
        Assert.Equal(2, await SaveOkAsync(owner, id, baseForOwner, ownerXml));

        // 乙基于旧版本提交 → 冲突
        var editorXml = DrawioSamples.Diagram("乙后保存");
        await SaveAsync(editor, id, baseForEditor, editorXml).ShouldFail(Conflict, "VERSION_CONFLICT");

        // 乙选择「放弃」：不再提交，甲的内容与历史保持原样
        var afterDiscard = await GetDiagramAsync(owner, id);
        Assert.Equal(ownerXml, afterDiscard.Str("xml"));
        Assert.Equal(2, (await ListVersionsAsync(owner, id)).Count);

        // 乙选择「覆盖」：以乙的内容新增一版，甲的第 2 版仍可在历史中找回
        Assert.Equal(3, await SaveOkAsync(editor, id, baseForEditor, editorXml, forceOverwrite: true));
        Assert.Equal(editorXml, (await GetDiagramAsync(owner, id)).Str("xml"));
        Assert.Equal(ownerXml, (await owner.Get($"/api/v1/diagrams/{id}/versions/2").ShouldBe(Ok)).Str("xml"));
    }

    // ───────────── N4 5 MB 往返 ─────────────

    [Fact(DisplayName = "BB-N4-01 恰好 5 MB（5,242,880 字节）的 XML 保存并回读后逐字节一致")]
    public async Task N4_01_FiveMegabyteRoundTrip()
    {
        const int size = 5 * 1024 * 1024;
        var owner = await NewUserAsync();
        var id = Id(await CreateDiagramAsync(owner));
        var xml = DrawioSamples.OfExactUtf8Size(size);

        var saved = await SaveAsync(owner, id, 0, xml).ShouldBe(Ok);
        Assert.Equal(size, saved.Int("sizeBytes"));

        Assert.Equal(xml, (await GetDiagramAsync(owner, id)).Str("xml"));
        var exported = await owner.Get($"/api/v1/diagrams/{id}/export");
        var bytes = await exported.Content.ReadAsByteArrayAsync();
        Assert.Equal(size, bytes.Length);
        Assert.Equal(Utf8(xml), bytes);
    }

    [Fact(DisplayName = "BB-N4-02 超过 5 MB 一个字节的 XML 被拒绝且不生成版本")]
    public async Task N4_02_OverFiveMegabyteRejected()
    {
        var owner = await NewUserAsync();
        var id = Id(await CreateDiagramAsync(owner));
        var xml = DrawioSamples.OfExactUtf8Size(5 * 1024 * 1024 + 1);

        await SaveAsync(owner, id, 0, xml).ShouldFail(PayloadTooLarge, "PAYLOAD_TOO_LARGE");
        Assert.Equal(0, (await GetDiagramAsync(owner, id)).Int("currentVersion"));
    }

    // ───────────── P1 自动封面 ─────────────

    [Fact(DisplayName = "BB-P1-01 保存时更新封面缩略图，列表默认返回最新封面，includeThumbnails=false 时省略（P1）")]
    public async Task P1_01_SaveUpdatesThumbnailAndSupportsOmit()
    {
        var owner = await NewUserAsync();
        var id = Id(await CreateDiagramAsync(owner));

        var thumb1 = "data:image/svg+xml;base64," + Convert.ToBase64String(Utf8("<svg xmlns=\"http://www.w3.org/2000/svg\"/>"));
        var thumb2 = "data:image/svg+xml;base64," + Convert.ToBase64String(Utf8("<svg xmlns=\"http://www.w3.org/2000/svg\"><rect width=\"10\" height=\"10\"/></svg>"));

        await owner.Put($"/api/v1/diagrams/{id}/content", new
        {
            baseVersion = 0,
            forceOverwrite = false,
            xml = DrawioSamples.Diagram("封面1"),
            thumbnail = thumb1
        }).ShouldBe(Ok);

        await owner.Put($"/api/v1/diagrams/{id}/content", new
        {
            baseVersion = 1,
            forceOverwrite = false,
            xml = DrawioSamples.Diagram("封面2"),
            thumbnail = thumb2
        }).ShouldBe(Ok);

        var withThumb = (await ListDiagramsAsync(owner, "scope=owned&pageSize=100"))
            .Single(i => i!["id"]!.GetValue<string>() == id)!;
        Assert.Equal(thumb2, withThumb.Str("thumbnail"));

        var withoutThumb = (await ListDiagramsAsync(owner, "scope=owned&pageSize=100&includeThumbnails=false"))
            .Single(i => i!["id"]!.GetValue<string>() == id)!;
        Assert.Null(withoutThumb["thumbnail"]);
    }

    [Fact(DisplayName = "BB-P1-02 非法格式或超过 256 KB 的封面缩略图被拒绝（P1 边界）")]
    public async Task P1_02_InvalidOrOversizedThumbnailRejected()
    {
        var owner = await NewUserAsync();
        var id = Id(await CreateDiagramAsync(owner));

        await owner.Put($"/api/v1/diagrams/{id}/content", new
        {
            baseVersion = 0,
            forceOverwrite = false,
            xml = DrawioSamples.Diagram("非法封面"),
            thumbnail = "https://example.com/a.png"
        }).ShouldFail(BadRequest, "VALIDATION_ERROR");

        await owner.Put($"/api/v1/diagrams/{id}/content", new
        {
            baseVersion = 0,
            forceOverwrite = false,
            xml = DrawioSamples.Diagram("超大封面"),
            thumbnail = "data:image/png;base64," + new string('A', 256 * 1024)
        }).ShouldFail(BadRequest, "VALIDATION_ERROR");

        Assert.Equal(0, (await GetDiagramAsync(owner, id)).Int("currentVersion"));
    }

    // ───────────── P2 网格默认设置 ─────────────

    [Fact(DisplayName = "BB-P2-01 网格偏好只影响之后新建的图，已有图保持原设置")]
    public async Task P2_01_GridPreferenceAffectsOnlyNewDiagrams()
    {
        var user = await NewUserAsync();
        var existing = await CreateDiagramAsync(user);
        Assert.True(existing.Bool("showGrid"));

        var pref = await user.Patch("/api/v1/users/me/preferences", new { defaultShowGrid = false }).ShouldBe(Ok);
        Assert.False(pref.Bool("defaultShowGrid"));

        Assert.False((await CreateDiagramAsync(user)).Bool("showGrid"));
        Assert.True((await GetDiagramAsync(user, Id(existing))).Bool("showGrid"));

        await user.Patch("/api/v1/users/me/preferences", new { defaultShowGrid = true }).ShouldBe(Ok);
        Assert.True((await CreateDiagramAsync(user)).Bool("showGrid"));
    }
}
