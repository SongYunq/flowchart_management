using FlowchartSystem.BlackBoxTests.Infrastructure;

namespace FlowchartSystem.BlackBoxTests.Tests;

/// <summary>D1 版本保留、D2 历史版本与回滚、D3 回收站（R7 / R8）。</summary>
public sealed class D_VersionAndRecycleTests : BlackBoxTestBase
{
    public D_VersionAndRecycleTests(BlackBoxFactory factory) : base(factory) { }

    private static int[] VersionNumbers(JsonArray items) =>
        items.Select(i => i!["versionNumber"]!.GetValue<int>()).OrderBy(v => v).ToArray();

    private Task<HttpResponseMessage> PurgeAsync(ApiSession user, string id, string confirmation) =>
        user.Delete($"/api/v1/recycle-bin/diagrams/{id}", new { confirmation });

    // ───────────── D1 版本保留 ─────────────

    [Fact(DisplayName = "BB-D1-01 连续保存 21 版后仅保留最新 20 版，第 1 版不可再查看")]
    public async Task D1_01_KeepsLatest20Versions()
    {
        var owner = await NewUserAsync();
        var (id, _) = await NewSavedDiagramAsync(owner, versions: 21);

        var json = await owner.Get($"/api/v1/diagrams/{id}/versions").ShouldBe(Ok);
        Assert.Equal(21, json.Int("currentVersion"));
        Assert.Equal(Enumerable.Range(2, 20).ToArray(), VersionNumbers(json.Items()));

        await owner.Get($"/api/v1/diagrams/{id}/versions/1").ShouldFail(NotFound, "RESOURCE_NOT_FOUND");
        await owner.Get($"/api/v1/diagrams/{id}/versions/2").ShouldBe(Ok);
    }

    // ───────────── D2 历史版本 ─────────────

    [Fact(DisplayName = "BB-D2-01 预览历史版本时当前图保持原样")]
    public async Task D2_01_PreviewDoesNotChangeCurrent()
    {
        var owner = await NewUserAsync();
        var (id, xmls) = await NewSavedDiagramAsync(owner, versions: 3);

        var preview = await owner.Get($"/api/v1/diagrams/{id}/versions/1").ShouldBe(Ok);
        Assert.Equal(xmls[0], preview.Str("xml"));
        Assert.False(preview.Bool("isCurrent"));

        var detail = await GetDiagramAsync(owner, id);
        Assert.Equal(3, detail.Int("currentVersion"));
        Assert.Equal(xmls[2], detail.Str("xml"));
    }

    [Fact(DisplayName = "BB-D2-02 回滚到先前版本：内容等于目标版本，生成新版本且保留中间版本")]
    public async Task D2_02_RollbackCreatesNewVersion()
    {
        var owner = await NewUserAsync();
        var (id, xmls) = await NewSavedDiagramAsync(owner, versions: 3);

        var result = await owner.Post($"/api/v1/diagrams/{id}/versions/1/rollback", new { }).ShouldBe(Ok);
        Assert.Equal(4, result.Int("currentVersion"));
        Assert.Equal(1, result.Int("rolledBackFromVersion"));

        var detail = await GetDiagramAsync(owner, id);
        Assert.Equal(4, detail.Int("currentVersion"));
        Assert.Equal(xmls[0], detail.Str("xml"));
        Assert.Equal(new[] { 1, 2, 3, 4 }, VersionNumbers(await ListVersionsAsync(owner, id)));
    }

    [Fact(DisplayName = "BB-D2-03 回滚到当前版本返回校验错误")]
    public async Task D2_03_RollbackToCurrent_ValidationError()
    {
        var owner = await NewUserAsync();
        var (id, _) = await NewSavedDiagramAsync(owner, versions: 2);

        await owner.Post($"/api/v1/diagrams/{id}/versions/2/rollback", new { }).ShouldFail(BadRequest, "VALIDATION_ERROR");
        Assert.Equal(2, (await GetDiagramAsync(owner, id)).Int("currentVersion"));
    }

    [Fact(DisplayName = "BB-D2-04 第 1–20 版时回滚到第 5 版：生成第 21 版，仅淘汰第 1 版（AC-06）")]
    public async Task D2_04_RollbackAt20Versions()
    {
        var owner = await NewUserAsync();
        var (id, xmls) = await NewSavedDiagramAsync(owner, versions: 20);

        var result = await owner.Post($"/api/v1/diagrams/{id}/versions/5/rollback", new { }).ShouldBe(Ok);
        Assert.Equal(21, result.Int("currentVersion"));

        Assert.Equal(Enumerable.Range(2, 20).ToArray(), VersionNumbers(await ListVersionsAsync(owner, id)));
        var v21 = await owner.Get($"/api/v1/diagrams/{id}/versions/21").ShouldBe(Ok);
        Assert.Equal(xmls[4], v21.Str("xml"));
        var v5 = await owner.Get($"/api/v1/diagrams/{id}/versions/5").ShouldBe(Ok);
        Assert.Equal(xmls[4], v5.Str("xml"));
        await owner.Get($"/api/v1/diagrams/{id}/versions/1").ShouldFail(NotFound, "RESOURCE_NOT_FOUND");
    }

    [Fact(DisplayName = "BB-D2-05 查看协作者不能查看版本列表、预览或回滚")]
    public async Task D2_05_ViewerCannotAccessVersions()
    {
        var owner = await NewUserAsync();
        var viewer = await NewUserAsync();
        var (id, _) = await NewSavedDiagramAsync(owner, versions: 2);
        await AddCollaboratorAsync(owner, id, viewer.UserId, "view");

        await viewer.Get($"/api/v1/diagrams/{id}/versions").ShouldBeOneOf(Forbidden);
        await viewer.Get($"/api/v1/diagrams/{id}/versions/1").ShouldBeDeniedWithoutContent();
        await viewer.Post($"/api/v1/diagrams/{id}/versions/1/rollback", new { }).ShouldBeOneOf(Forbidden);

        Assert.Equal(2, (await GetDiagramAsync(owner, id)).Int("currentVersion"));
    }

    [Fact(DisplayName = "BB-D2-06 编辑协作者可以查看历史并回滚")]
    public async Task D2_06_EditorCanRollback()
    {
        var owner = await NewUserAsync();
        var editor = await NewUserAsync();
        var (id, xmls) = await NewSavedDiagramAsync(owner, versions: 2);
        await AddCollaboratorAsync(owner, id, editor.UserId, "edit");

        Assert.Equal(2, (await ListVersionsAsync(editor, id)).Count);
        await editor.Post($"/api/v1/diagrams/{id}/versions/1/rollback", new { }).ShouldBe(Ok);
        Assert.Equal(xmls[0], (await GetDiagramAsync(owner, id)).Str("xml"));
    }

    // ───────────── D3 回收站 ─────────────

    [Fact(DisplayName = "BB-D3-01 保留期内还原后图重新可用")]
    public async Task D3_01_Restore()
    {
        var owner = await NewUserAsync();
        var (id, xmls) = await NewSavedDiagramAsync(owner);
        await owner.Delete($"/api/v1/diagrams/{id}").ShouldBe(NoContent);

        await owner.Post($"/api/v1/recycle-bin/diagrams/{id}/restore").ShouldBe(Ok);

        Assert.True(ContainsId(await ListDiagramsAsync(owner), id));
        Assert.False(ContainsId(await ListRecycleBinAsync(owner), id));
        Assert.Equal(xmls[0], (await GetDiagramAsync(owner, id)).Str("xml"));
    }

    [Fact(DisplayName = "BB-D3-02 彻底删除时确认文字不匹配（取消）则图仍在回收站")]
    public async Task D3_02_PurgeWithWrongConfirmation_Kept()
    {
        var owner = await NewUserAsync();
        var (id, _) = await NewSavedDiagramAsync(owner);
        await owner.Delete($"/api/v1/diagrams/{id}").ShouldBe(NoContent);

        await PurgeAsync(owner, id, "删除").ShouldFail(BadRequest, "VALIDATION_ERROR");
        await PurgeAsync(owner, id, "").ShouldFail(BadRequest, "VALIDATION_ERROR");

        Assert.True(ContainsId(await ListRecycleBinAsync(owner), id));
    }

    [Fact(DisplayName = "BB-D3-03 确认彻底删除后不可还原")]
    public async Task D3_03_PurgeConfirmed_CannotRestore()
    {
        var owner = await NewUserAsync();
        var (id, _) = await NewSavedDiagramAsync(owner);
        await owner.Delete($"/api/v1/diagrams/{id}").ShouldBe(NoContent);

        await PurgeAsync(owner, id, "彻底删除").ShouldBe(NoContent);

        Assert.False(ContainsId(await ListRecycleBinAsync(owner), id));
        await owner.Post($"/api/v1/recycle-bin/diagrams/{id}/restore").ShouldFail(NotFound, "RESOURCE_NOT_FOUND");
        await owner.Get($"/api/v1/diagrams/{id}").ShouldFail(NotFound, "RESOURCE_NOT_FOUND");
    }

    [Fact(DisplayName = "BB-D3-04 其他账号不能还原或彻底删除他人的图")]
    public async Task D3_04_OtherUserCannotRestoreOrPurge()
    {
        var owner = await NewUserAsync();
        var other = await NewUserAsync();
        var (id, _) = await NewSavedDiagramAsync(owner);
        await owner.Delete($"/api/v1/diagrams/{id}").ShouldBe(NoContent);

        await other.Post($"/api/v1/recycle-bin/diagrams/{id}/restore").ShouldBeOneOf(Forbidden, NotFound);
        await PurgeAsync(other, id, "彻底删除").ShouldBeOneOf(Forbidden, NotFound);

        Assert.True(ContainsId(await ListRecycleBinAsync(owner), id));
        Assert.Empty(await ListRecycleBinAsync(other));
    }

    [Fact(DisplayName = "BB-D3-05 不能绕过回收站直接彻底删除活跃图")]
    public async Task D3_05_CannotPurgeActiveDiagram()
    {
        var owner = await NewUserAsync();
        var (id, _) = await NewSavedDiagramAsync(owner);

        var response = await PurgeAsync(owner, id, "彻底删除");
        Assert.False(response.IsSuccessStatusCode, $"活跃图不应被彻底删除，实际 HTTP {(int)response.StatusCode}");
        await GetDiagramAsync(owner, id);
    }

    [Fact(DisplayName = "BB-D3-06 【灰盒】回收站记录满 30 天后由系统清理，未满 30 天仍可还原")]
    public async Task D3_06_ExpiredRecycleRecordsArePurged()
    {
        var owner = await NewUserAsync();
        var (expiring, _) = await NewSavedDiagramAsync(owner);
        var (restorable, _) = await NewSavedDiagramAsync(owner);
        var expiringTitle = (await GetDiagramAsync(owner, expiring)).Str("title");
        await owner.Delete($"/api/v1/diagrams/{expiring}").ShouldBe(NoContent);
        await owner.Delete($"/api/v1/diagrams/{restorable}").ShouldBe(NoContent);

        try
        {
            // 第 29 天：系统清理任务运行后记录仍保留，可以还原
            Factory.Clock.Offset = TimeSpan.FromDays(29);
            await Factory.RunCleanupOnceAsync();
            var day29 = await LoginAsync(owner.Username, DefaultPassword);
            Assert.True(ContainsId(await ListRecycleBinAsync(day29), expiring));
            await day29.Post($"/api/v1/recycle-bin/diagrams/{restorable}/restore").ShouldBe(Ok);

            // 第 31 天：到期记录被系统清理，不再可见、不可还原
            Factory.Clock.Offset = TimeSpan.FromDays(31);
            await Factory.RunCleanupOnceAsync();
            var day31 = await LoginAsync(owner.Username, DefaultPassword);
            Assert.False(ContainsId(await ListRecycleBinAsync(day31), expiring));
            await day31.Post($"/api/v1/recycle-bin/diagrams/{expiring}/restore").ShouldFail(NotFound, "RESOURCE_NOT_FOUND");
            await GetDiagramAsync(day31, restorable);

            var admin = await LoginAsync(AdminUsername, AdminPassword);
            var metadata = await admin.Get($"/api/v1/admin/diagrams?keyword={Uri.EscapeDataString(expiringTitle)}").ShouldBe(Ok);
            Assert.Empty(metadata.Items());
        }
        finally
        {
            Factory.Clock.Offset = TimeSpan.Zero;
        }
    }

    [Fact(DisplayName = "BB-D3-07 工作台已有同名图时还原被拒绝")]
    public async Task D3_07_RestoreWithDuplicateTitle_Conflict()
    {
        var owner = await NewUserAsync();
        var title = Uniq("同名还原");
        var id = Id(await CreateDiagramAsync(owner, title));
        await owner.Delete($"/api/v1/diagrams/{id}").ShouldBe(NoContent);
        await CreateDiagramAsync(owner, title);

        await owner.Post($"/api/v1/recycle-bin/diagrams/{id}/restore").ShouldFail(Conflict, "DUPLICATE_RESOURCE");
        Assert.True(ContainsId(await ListRecycleBinAsync(owner), id));
    }

    [Fact(DisplayName = "BB-D3-08 回收站支持按标题不区分大小写模糊搜索且隔离活跃图与他人图")]
    public async Task D3_08_RecycleBinKeywordSearch()
    {
        var owner = await NewUserAsync();
        var other = await NewUserAsync();
        var targetId = Id(await CreateDiagramAsync(owner, Uniq("季度复盘-Alpha")));
        var otherRecycledId = Id(await CreateDiagramAsync(owner, Uniq("普通归档")));
        var activeId = Id(await CreateDiagramAsync(owner, Uniq("活跃图-Alpha")));
        var foreignId = Id(await CreateDiagramAsync(other, Uniq("他人图-Alpha")));

        await owner.Delete($"/api/v1/diagrams/{targetId}").ShouldBe(NoContent);
        await owner.Delete($"/api/v1/diagrams/{otherRecycledId}").ShouldBe(NoContent);
        await other.Delete($"/api/v1/diagrams/{foreignId}").ShouldBe(NoContent);

        var matched = await owner.Get("/api/v1/recycle-bin/diagrams?keyword=%20alpha%20").ShouldBe(Ok);
        var items = matched.Items();
        Assert.True(ContainsId(items, targetId));
        Assert.False(ContainsId(items, otherRecycledId));
        Assert.False(ContainsId(items, activeId));
        Assert.False(ContainsId(items, foreignId));

        var empty = await owner.Get("/api/v1/recycle-bin/diagrams?keyword=NoSuchDiagramXYZ").ShouldBe(Ok);
        Assert.Empty(empty.Items());
    }
}
