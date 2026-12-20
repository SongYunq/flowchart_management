using FlowchartSystem.BlackBoxTests.Infrastructure;

namespace FlowchartSystem.BlackBoxTests.Tests;

/// <summary>B1–B7 图文档：新建、打开、保存、重命名、复制、删除、我的图列表。</summary>
public sealed class B_DiagramTests : BlackBoxTestBase
{
    public B_DiagramTests(BlackBoxFactory factory) : base(factory) { }

    // ───────────── B1 新建图 ─────────────

    [Fact(DisplayName = "BB-B1-01 在根目录新建图：标题、所有者、归属正确，初始为第 0 版")]
    public async Task B1_01_CreateInRoot()
    {
        var user = await NewUserAsync();
        var title = Uniq("根目录新图");
        var created = await CreateDiagramAsync(user, title);

        Assert.Equal(title, created.Str("title"));
        Assert.Null(created["folderId"]);
        Assert.Equal(user.Username, created["owner"]!.Str("username"));
        Assert.True(created.Bool("isOwner"));
        Assert.Equal("owner", created.Str("accessLevel"));
        Assert.Equal(0, created.Int("currentVersion"));

        var detail = await GetDiagramAsync(user, Id(created));
        Assert.Equal(title, detail.Str("title"));
    }

    [Fact(DisplayName = "BB-B1-02 在本人文件夹中新建图，归属为该文件夹")]
    public async Task B1_02_CreateInOwnFolder()
    {
        var user = await NewUserAsync();
        var folder = await CreateFolderAsync(user);
        var created = await CreateDiagramAsync(user, folderId: Id(folder));

        Assert.Equal(Id(folder), created.Str("folderId"));
        var inFolder = await ListDiagramsAsync(user, $"scope=owned&folderId={Id(folder)}");
        Assert.True(ContainsId(inFolder, Id(created)));
    }

    [Fact(DisplayName = "BB-B1-03 不能在他人的文件夹中新建图")]
    public async Task B1_03_CreateInOthersFolder_Denied()
    {
        var owner = await NewUserAsync();
        var other = await NewUserAsync();
        var folder = await CreateFolderAsync(owner);
        var title = Uniq("越权新建");

        await other.Post("/api/v1/diagrams", new { title, folderId = Id(folder) }).ShouldBeOneOf(Forbidden, NotFound);

        var mine = await ListDiagramsAsync(other, $"scope=owned&keyword={Uri.EscapeDataString(title)}");
        Assert.Empty(mine);
    }

    [Theory(DisplayName = "BB-B1-04 标题长度边界值（去除首尾空白后 1–100 字符）")]
    [InlineData(0, false)]
    [InlineData(-1, false)] // -1 表示纯空白标题
    [InlineData(1, true)]
    [InlineData(100, true)]
    [InlineData(101, false)]
    public async Task B1_04_TitleLengthBoundary(int length, bool accepted)
    {
        var user = await NewUserAsync();
        var title = length switch
        {
            -1 => "     ",
            _ => new string('图', length)
        };

        var response = user.Post("/api/v1/diagrams", new { title });
        if (accepted)
        {
            await response.ShouldBe(Created);
        }
        else
        {
            await response.ShouldFail(BadRequest, "VALIDATION_ERROR");
        }
    }

    [Fact(DisplayName = "BB-B1-05 同一用户活跃图重名（含首尾空格）返回冲突")]
    public async Task B1_05_DuplicateTitle_Conflict()
    {
        var user = await NewUserAsync();
        var title = Uniq("重名图");
        await CreateDiagramAsync(user, title);

        await user.Post("/api/v1/diagrams", new { title }).ShouldFail(Conflict, "DUPLICATE_RESOURCE");
        await user.Post("/api/v1/diagrams", new { title = $"  {title}  " }).ShouldFail(Conflict, "DUPLICATE_RESOURCE");

        // 不同用户可以使用相同标题
        var other = await NewUserAsync();
        await CreateDiagramAsync(other, title);
    }

    [Fact(DisplayName = "BB-B1-06 新图默认私有，其他账号无法读取（R2）")]
    public async Task B1_06_NewDiagramIsPrivate()
    {
        var owner = await NewUserAsync();
        var stranger = await NewUserAsync();
        var (id, _) = await NewSavedDiagramAsync(owner);

        await stranger.Get($"/api/v1/diagrams/{id}").ShouldBeDeniedWithoutContent();
        Assert.False(ContainsId(await ListDiagramsAsync(stranger, "scope=all&pageSize=100"), id));
    }

    // ───────────── B2 打开图 ─────────────

    [Fact(DisplayName = "BB-B2-01 所有者打开图，内容与最近一次保存一致")]
    public async Task B2_01_OwnerOpens_LatestContent()
    {
        var owner = await NewUserAsync();
        var (id, xmls) = await NewSavedDiagramAsync(owner, versions: 2);

        var detail = await GetDiagramAsync(owner, id);
        Assert.Equal(xmls[1], detail.Str("xml"));
        Assert.Equal(2, detail.Int("currentVersion"));
        Assert.Equal("owner", detail.Str("accessLevel"));
        Assert.True(detail["capabilities"]!.Bool("canSave"));
    }

    [Fact(DisplayName = "BB-B2-02 编辑协作者打开图，可进入写入模式")]
    public async Task B2_02_EditCollaboratorOpens()
    {
        var owner = await NewUserAsync();
        var editor = await NewUserAsync();
        var (id, xmls) = await NewSavedDiagramAsync(owner);
        await AddCollaboratorAsync(owner, id, editor.UserId, "edit");

        var detail = await GetDiagramAsync(editor, id);
        Assert.Equal(xmls[0], detail.Str("xml"));
        Assert.Equal("edit", detail.Str("accessLevel"));
        Assert.False(detail.Bool("isOwner"));
        Assert.True(detail.Bool("canEdit"));
    }

    [Fact(DisplayName = "BB-B2-03 查看协作者只能以只读方式打开")]
    public async Task B2_03_ViewCollaboratorOpensReadOnly()
    {
        var owner = await NewUserAsync();
        var viewer = await NewUserAsync();
        var (id, xmls) = await NewSavedDiagramAsync(owner);
        await AddCollaboratorAsync(owner, id, viewer.UserId, "view");

        var detail = await GetDiagramAsync(viewer, id);
        Assert.Equal(xmls[0], detail.Str("xml"));
        Assert.Equal("view", detail.Str("accessLevel"));
        Assert.False(detail.Bool("canEdit"));
        var caps = detail["capabilities"]!;
        foreach (var cap in new[] { "canEdit", "canSave", "canCopy", "canExport", "canViewVersions", "canManageShare", "canTransfer", "canDelete" })
        {
            Assert.False(caps.Bool(cap), $"查看协作者的 {cap} 应为 false");
        }
    }

    [Fact(DisplayName = "BB-B2-04 无访问权限的账号不能读取图内容")]
    public async Task B2_04_StrangerCannotOpen()
    {
        var owner = await NewUserAsync();
        var stranger = await NewUserAsync();
        var (id, _) = await NewSavedDiagramAsync(owner);

        await stranger.Get($"/api/v1/diagrams/{id}").ShouldBeDeniedWithoutContent();
    }

    [Fact(DisplayName = "BB-B2-05 未登录访问图详情被拒绝")]
    public async Task B2_05_AnonymousCannotOpen()
    {
        var owner = await NewUserAsync();
        var (id, _) = await NewSavedDiagramAsync(owner);

        await Anonymous().Get($"/api/v1/diagrams/{id}").ShouldFail(Unauthorized, "UNAUTHORIZED");
    }

    // ───────────── B3 保存图 ─────────────

    [Fact(DisplayName = "BB-B3-01 保存成功后重新打开可见修改，历史新增一版")]
    public async Task B3_01_SaveCreatesVersion()
    {
        var owner = await NewUserAsync();
        var id = Id(await CreateDiagramAsync(owner));

        var xml1 = DrawioSamples.Diagram("第一次保存");
        Assert.Equal(1, await SaveOkAsync(owner, id, 0, xml1));
        var xml2 = DrawioSamples.Diagram("第二次保存");
        Assert.Equal(2, await SaveOkAsync(owner, id, 1, xml2));

        var detail = await GetDiagramAsync(owner, id);
        Assert.Equal(xml2, detail.Str("xml"));
        Assert.Equal(2, (await ListVersionsAsync(owner, id)).Count);
    }

    [Fact(DisplayName = "BB-B3-02 加载版本落后时保存返回冲突，内容和版本数均不变（R6）")]
    public async Task B3_02_StaleBaseVersion_ConflictWithoutWrite()
    {
        var owner = await NewUserAsync();
        var (id, xmls) = await NewSavedDiagramAsync(owner, versions: 2);

        var conflict = await SaveAsync(owner, id, 1, DrawioSamples.Diagram("过期画布"))
            .ShouldFail(Conflict, "VERSION_CONFLICT");
        Assert.Equal(2, conflict["details"]!.Int("currentVersion"));

        var detail = await GetDiagramAsync(owner, id);
        Assert.Equal(xmls[1], detail.Str("xml"));
        Assert.Equal(2, detail.Int("currentVersion"));
        Assert.Equal(2, (await ListVersionsAsync(owner, id)).Count);
    }

    [Fact(DisplayName = "BB-B3-03 明确选择覆盖后保存成功，以覆盖内容新增一版")]
    public async Task B3_03_ForceOverwrite_CreatesNewVersion()
    {
        var owner = await NewUserAsync();
        var (id, _) = await NewSavedDiagramAsync(owner, versions: 2);
        var overwrite = DrawioSamples.Diagram("覆盖保存");

        Assert.Equal(3, await SaveOkAsync(owner, id, 1, overwrite, forceOverwrite: true));

        Assert.Equal(overwrite, (await GetDiagramAsync(owner, id)).Str("xml"));
        Assert.Equal(3, (await ListVersionsAsync(owner, id)).Count);
    }

    [Fact(DisplayName = "BB-B3-04 查看协作者保存被拒绝，内容不变")]
    public async Task B3_04_ViewerCannotSave()
    {
        var owner = await NewUserAsync();
        var viewer = await NewUserAsync();
        var (id, xmls) = await NewSavedDiagramAsync(owner);
        await AddCollaboratorAsync(owner, id, viewer.UserId, "view");

        await SaveAsync(viewer, id, 1, DrawioSamples.Diagram("越权保存")).ShouldBeOneOf(Forbidden);

        var detail = await GetDiagramAsync(owner, id);
        Assert.Equal(xmls[0], detail.Str("xml"));
        Assert.Equal(1, detail.Int("currentVersion"));
    }

    [Fact(DisplayName = "BB-B3-05 无权账号保存他人图被拒绝，内容不变")]
    public async Task B3_05_StrangerCannotSave()
    {
        var owner = await NewUserAsync();
        var stranger = await NewUserAsync();
        var (id, xmls) = await NewSavedDiagramAsync(owner);

        await SaveAsync(stranger, id, 1, DrawioSamples.Diagram("越权保存")).ShouldBeDeniedWithoutContent();

        Assert.Equal(xmls[0], (await GetDiagramAsync(owner, id)).Str("xml"));
    }

    [Fact(DisplayName = "BB-B3-06 保存空内容返回校验错误")]
    public async Task B3_06_EmptyXml_ValidationError()
    {
        var owner = await NewUserAsync();
        var id = Id(await CreateDiagramAsync(owner));

        await SaveAsync(owner, id, 0, string.Empty).ShouldFail(BadRequest, "VALIDATION_ERROR");
        Assert.Equal(0, (await GetDiagramAsync(owner, id)).Int("currentVersion"));
    }

    // ───────────── B4 重命名 ─────────────

    [Fact(DisplayName = "BB-B4-01 所有者重命名后，列表、重新打开和搜索结果一致")]
    public async Task B4_01_OwnerRename_ConsistentEverywhere()
    {
        var owner = await NewUserAsync();
        var oldTitle = Uniq("旧名称");
        var id = Id(await CreateDiagramAsync(owner, oldTitle));
        var newTitle = Uniq("新名称");

        var renamed = await owner.Patch($"/api/v1/diagrams/{id}", new { title = newTitle }).ShouldBe(Ok);
        Assert.Equal(newTitle, renamed.Str("title"));

        Assert.Equal(newTitle, (await GetDiagramAsync(owner, id)).Str("title"));
        Assert.True(ContainsId(await ListDiagramsAsync(owner, $"scope=all&keyword={Uri.EscapeDataString(newTitle)}"), id));
        Assert.False(ContainsId(await ListDiagramsAsync(owner, $"scope=all&keyword={Uri.EscapeDataString(oldTitle)}"), id));
    }

    [Fact(DisplayName = "BB-B4-02 编辑协作者重命名被拒绝，原名称保留")]
    public async Task B4_02_EditorCannotRename()
    {
        var owner = await NewUserAsync();
        var editor = await NewUserAsync();
        var title = Uniq("协作图");
        var (id, _) = await NewSavedDiagramAsync(owner, title: title);
        await AddCollaboratorAsync(owner, id, editor.UserId, "edit");

        await editor.Patch($"/api/v1/diagrams/{id}", new { title = Uniq("偷改") }).ShouldBeOneOf(Forbidden);

        Assert.Equal(title, (await GetDiagramAsync(owner, id)).Str("title"));
    }

    [Fact(DisplayName = "BB-B4-03 重命名为本人其他活跃图的标题返回冲突")]
    public async Task B4_03_RenameToExistingTitle_Conflict()
    {
        var owner = await NewUserAsync();
        var existing = Uniq("已有标题");
        await CreateDiagramAsync(owner, existing);
        var id = Id(await CreateDiagramAsync(owner));

        await owner.Patch($"/api/v1/diagrams/{id}", new { title = existing }).ShouldFail(Conflict, "DUPLICATE_RESOURCE");
    }

    // ───────────── B5 复制 ─────────────

    [Fact(DisplayName = "BB-B5-01 编辑协作者复制原图，副本归本人所有且默认私有")]
    public async Task B5_01_EditorCopies_OwnsPrivateCopy()
    {
        var owner = await NewUserAsync();
        var editor = await NewUserAsync();
        var (id, xmls) = await NewSavedDiagramAsync(owner, versions: 2);
        await AddCollaboratorAsync(owner, id, editor.UserId, "edit");

        var copy = await editor.Post($"/api/v1/diagrams/{id}/copy", new { }).ShouldBe(Created);
        var copyId = Id(copy);

        Assert.NotEqual(id, copyId);
        Assert.Equal(editor.Username, copy["owner"]!.Str("username"));
        Assert.True(copy.Bool("isOwner"));
        Assert.Equal(1, copy.Int("currentVersion"));
        Assert.Equal(xmls[1], (await GetDiagramAsync(editor, copyId)).Str("xml"));

        // 副本同样遵守 R2：原图所有者无法访问编辑协作者的副本
        await owner.Get($"/api/v1/diagrams/{copyId}").ShouldBeDeniedWithoutContent();
        Assert.True(ContainsId(await ListDiagramsAsync(editor), copyId));
    }

    [Fact(DisplayName = "BB-B5-02 修改或删除副本不影响原图")]
    public async Task B5_02_ModifyOrDeleteCopy_DoesNotAffectOriginal()
    {
        var owner = await NewUserAsync();
        var (id, xmls) = await NewSavedDiagramAsync(owner);
        var copyId = Id(await owner.Post($"/api/v1/diagrams/{id}/copy", new { }).ShouldBe(Created));

        await SaveOkAsync(owner, copyId, 1, DrawioSamples.Diagram("只改副本"));
        var original = await GetDiagramAsync(owner, id);
        Assert.Equal(xmls[0], original.Str("xml"));
        Assert.Equal(1, original.Int("currentVersion"));

        await owner.Delete($"/api/v1/diagrams/{copyId}").ShouldBe(NoContent);
        Assert.Equal(xmls[0], (await GetDiagramAsync(owner, id)).Str("xml"));
    }

    [Fact(DisplayName = "BB-B5-03 查看协作者不能复制原图")]
    public async Task B5_03_ViewerCannotCopy()
    {
        var owner = await NewUserAsync();
        var viewer = await NewUserAsync();
        var (id, _) = await NewSavedDiagramAsync(owner);
        await AddCollaboratorAsync(owner, id, viewer.UserId, "view");

        await viewer.Post($"/api/v1/diagrams/{id}/copy", new { }).ShouldBeOneOf(Forbidden);
        Assert.Empty(await ListDiagramsAsync(viewer));
    }

    [Fact(DisplayName = "BB-B5-04 未指定标题时副本自动命名为「原标题 (2)」「原标题 (3)」")]
    public async Task B5_04_AutoCopyTitle()
    {
        var owner = await NewUserAsync();
        var title = Uniq("自动命名");
        var (id, _) = await NewSavedDiagramAsync(owner, title: title);

        var first = await owner.Post($"/api/v1/diagrams/{id}/copy", new { }).ShouldBe(Created);
        Assert.Equal($"{title} (2)", first.Str("title"));

        var second = await owner.Post($"/api/v1/diagrams/{id}/copy", new { }).ShouldBe(Created);
        Assert.Equal($"{title} (3)", second.Str("title"));
    }

    [Fact(DisplayName = "BB-B5-05 显式指定的副本标题与已有图重名时返回冲突")]
    public async Task B5_05_ExplicitDuplicateCopyTitle_Conflict()
    {
        var owner = await NewUserAsync();
        var title = Uniq("源图");
        var (id, _) = await NewSavedDiagramAsync(owner, title: title);

        await owner.Post($"/api/v1/diagrams/{id}/copy", new { title }).ShouldFail(Conflict, "DUPLICATE_RESOURCE");
    }

    // ───────────── B6 删除 ─────────────

    [Fact(DisplayName = "BB-B6-01 所有者删除后图从活跃列表消失并出现在回收站")]
    public async Task B6_01_OwnerDelete_MovesToRecycleBin()
    {
        var owner = await NewUserAsync();
        var (id, _) = await NewSavedDiagramAsync(owner);

        await owner.Delete($"/api/v1/diagrams/{id}").ShouldBe(NoContent);

        Assert.False(ContainsId(await ListDiagramsAsync(owner), id));
        Assert.True(ContainsId(await ListRecycleBinAsync(owner), id));
        await owner.Get($"/api/v1/diagrams/{id}").ShouldFail(NotFound, "RESOURCE_NOT_FOUND");
    }

    [Fact(DisplayName = "BB-B6-02 协作者无权删除原图")]
    public async Task B6_02_CollaboratorCannotDelete()
    {
        var owner = await NewUserAsync();
        var editor = await NewUserAsync();
        var (id, _) = await NewSavedDiagramAsync(owner);
        await AddCollaboratorAsync(owner, id, editor.UserId, "edit");

        await editor.Delete($"/api/v1/diagrams/{id}").ShouldBeOneOf(Forbidden);

        await GetDiagramAsync(owner, id);
        Assert.False(ContainsId(await ListRecycleBinAsync(owner), id));
    }

    // ───────────── B7 我的图列表 ─────────────

    [Fact(DisplayName = "BB-B7-01 超过一页的数据可正确分页")]
    public async Task B7_01_Pagination()
    {
        var owner = await NewUserAsync();
        var ids = new List<string>();
        for (var i = 1; i <= 10; i++)
        {
            ids.Add(Id(await CreateDiagramAsync(owner, $"分页图-{i:00}")));
        }

        var page1 = await owner.Get("/api/v1/diagrams?scope=owned&pageSize=4&page=1").ShouldBe(Ok);
        Assert.Equal(10, page1.Int("total"));
        Assert.Equal(3, page1.Int("totalPages"));
        Assert.Equal(4, page1.Items().Count);

        var page3 = await owner.Get("/api/v1/diagrams?scope=owned&pageSize=4&page=3").ShouldBe(Ok);
        Assert.Equal(2, page3.Items().Count);

        var page2 = await owner.Get("/api/v1/diagrams?scope=owned&pageSize=4&page=2").ShouldBe(Ok);
        var all = page1.Items().Concat(page2.Items()).Concat(page3.Items())
            .Select(i => i!["id"]!.GetValue<string>()).ToList();
        Assert.Equal(10, all.Distinct().Count());
        Assert.True(ids.All(all.Contains));
    }

    [Fact(DisplayName = "BB-B7-02 按标题关键字搜索，大小写不敏感")]
    public async Task B7_02_KeywordSearchCaseInsensitive()
    {
        var owner = await NewUserAsync();
        var marker = Guid.NewGuid().ToString("N")[..6];
        var id = Id(await CreateDiagramAsync(owner, $"AlphaFlow-{marker}"));
        await CreateDiagramAsync(owner, $"其他图-{marker}");

        var items = await ListDiagramsAsync(owner, $"scope=owned&keyword=alphaflow-{marker.ToUpperInvariant()}");
        Assert.Single(items);
        Assert.True(ContainsId(items, id));
    }

    [Fact(DisplayName = "BB-B7-03 按名称升序、按创建时间降序排序")]
    public async Task B7_03_Sorting()
    {
        var owner = await NewUserAsync();
        foreach (var t in new[] { "排序-C", "排序-A", "排序-B" })
        {
            await CreateDiagramAsync(owner, t);
            await Task.Delay(20);
        }

        var byTitle = (await ListDiagramsAsync(owner, "scope=owned&sortBy=title&sortOrder=asc"))
            .Select(i => i!["title"]!.GetValue<string>()).ToArray();
        Assert.Equal(new[] { "排序-A", "排序-B", "排序-C" }, byTitle);

        var byCreated = (await ListDiagramsAsync(owner, "scope=owned&sortBy=createdAt&sortOrder=desc"))
            .Select(i => i!["title"]!.GetValue<string>()).ToArray();
        Assert.Equal(new[] { "排序-B", "排序-A", "排序-C" }, byCreated);
    }

    [Fact(DisplayName = "BB-B7-04 没有匹配结果时返回空列表（供前端显示空态）")]
    public async Task B7_04_NoMatch_EmptyResult()
    {
        var owner = await NewUserAsync();
        await CreateDiagramAsync(owner);

        var json = await owner.Get($"/api/v1/diagrams?scope=owned&keyword={Guid.NewGuid():N}").ShouldBe(Ok);
        Assert.Empty(json.Items());
        Assert.Equal(0, json.Int("total"));
    }

    [Fact(DisplayName = "BB-B7-05 仅有协作权限的图不标为本人拥有，且不泄露所有者的文件夹与分享状态")]
    public async Task B7_05_CollaboratedDiagramNotMarkedOwned()
    {
        var owner = await NewUserAsync();
        var editor = await NewUserAsync();
        var folder = await CreateFolderAsync(owner);
        var (id, _) = await NewSavedDiagramAsync(owner, folderId: Id(folder));
        await AddCollaboratorAsync(owner, id, editor.UserId, "edit");
        await CreateShareAsync(owner, id);

        Assert.False(ContainsId(await ListDiagramsAsync(editor, "scope=owned"), id));

        var item = (await ListDiagramsAsync(editor, "scope=collaborated&pageSize=100"))
            .Single(i => i!["id"]!.GetValue<string>() == id)!;
        Assert.False(item.Bool("isOwner"));
        Assert.Null(item["folderId"]);
        Assert.Null(item["folderName"]);
        Assert.Equal(0, item.Int("activeShareLinkCount"));
        Assert.Equal(0, item.Int("collaboratorCount"));
    }

    [Fact(DisplayName = "BB-B7-06 列表项不携带图的原始 XML")]
    public async Task B7_06_ListItemsHaveNoXml()
    {
        var owner = await NewUserAsync();
        await NewSavedDiagramAsync(owner);

        var response = await owner.Get("/api/v1/diagrams?scope=owned");
        var body = await response.Content.ReadAsStringAsync();
        await response.ShouldBe(Ok);
        HttpAssert.AssertNoDiagramContent(body);
    }
}
