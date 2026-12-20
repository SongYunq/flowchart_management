using FlowchartSystem.BlackBoxTests.Infrastructure;

namespace FlowchartSystem.BlackBoxTests.Tests;

/// <summary>C1 文件夹管理、C2 移动图、C3 全局搜索（含 R9 文件夹归属）。</summary>
public sealed class C_FolderAndSearchTests : BlackBoxTestBase
{
    public C_FolderAndSearchTests(BlackBoxFactory factory) : base(factory) { }

    private async Task<JsonArray> ListFoldersAsync(ApiSession user) =>
        (await user.Get("/api/v1/folders").ShouldBe(Ok)).Items();

    private Task<HttpResponseMessage> MoveAsync(ApiSession user, string diagramId, string? folderId) =>
        user.Put($"/api/v1/diagrams/{diagramId}/folder", new { folderId });

    // ───────────── C1 文件夹管理 ─────────────

    [Fact(DisplayName = "BB-C1-01 新建文件夹后出现在列表中并可用于归档图")]
    public async Task C1_01_CreateFolder()
    {
        var user = await NewUserAsync();
        var name = Uniq("新文件夹");
        var folder = await CreateFolderAsync(user, name);
        Assert.Equal(name, folder.Str("name"));
        Assert.Equal(0, folder.Int("diagramCount"));

        Assert.Contains(await ListFoldersAsync(user), f => f!["id"]!.GetValue<string>() == Id(folder));
        await CreateDiagramAsync(user, folderId: Id(folder));
        var refreshed = (await ListFoldersAsync(user)).Single(f => f!["id"]!.GetValue<string>() == Id(folder))!;
        Assert.Equal(1, refreshed.Int("diagramCount"));
    }

    [Fact(DisplayName = "BB-C1-02 同一用户下文件夹重名返回冲突")]
    public async Task C1_02_DuplicateFolderName_Conflict()
    {
        var user = await NewUserAsync();
        var name = Uniq("重名夹");
        await CreateFolderAsync(user, name);

        await user.Post("/api/v1/folders", new { name }).ShouldFail(Conflict, "DUPLICATE_RESOURCE");
    }

    [Theory(DisplayName = "BB-C1-03 文件夹名称长度边界值（1–60 字符）")]
    [InlineData(-1, false)] // 纯空白
    [InlineData(1, true)]
    [InlineData(60, true)]
    [InlineData(61, false)]
    public async Task C1_03_FolderNameLengthBoundary(int length, bool accepted)
    {
        var user = await NewUserAsync();
        var name = length == -1 ? "   " : new string('夹', length);

        var response = user.Post("/api/v1/folders", new { name });
        if (accepted)
        {
            await response.ShouldBe(Created);
        }
        else
        {
            await response.ShouldFail(BadRequest, "VALIDATION_ERROR");
        }
    }

    [Fact(DisplayName = "BB-C1-04 重命名文件夹不改变其中的图")]
    public async Task C1_04_RenameFolder_KeepsDiagrams()
    {
        var user = await NewUserAsync();
        var folder = await CreateFolderAsync(user);
        var (id, xmls) = await NewSavedDiagramAsync(user, folderId: Id(folder));
        var newName = Uniq("改名夹");

        var renamed = await user.Patch($"/api/v1/folders/{Id(folder)}", new { name = newName }).ShouldBe(Ok);
        Assert.Equal(newName, renamed.Str("name"));
        Assert.Equal(1, renamed.Int("diagramCount"));

        var detail = await GetDiagramAsync(user, id);
        Assert.Equal(Id(folder), detail.Str("folderId"));
        Assert.Equal(newName, detail.Str("folderName"));
        Assert.Equal(xmls[0], detail.Str("xml"));
    }

    [Fact(DisplayName = "BB-C1-05 删除含图的文件夹后，图移至根目录且仍能打开（R9）")]
    public async Task C1_05_DeleteFolder_DiagramsMoveToRoot()
    {
        var user = await NewUserAsync();
        var folder = await CreateFolderAsync(user);
        var (id, xmls) = await NewSavedDiagramAsync(user, versions: 2, folderId: Id(folder));

        await user.Delete($"/api/v1/folders/{Id(folder)}").ShouldBe(NoContent);

        Assert.DoesNotContain(await ListFoldersAsync(user), f => f!["id"]!.GetValue<string>() == Id(folder));
        var detail = await GetDiagramAsync(user, id);
        Assert.Null(detail["folderId"]);
        Assert.Equal(xmls[1], detail.Str("xml"));
        Assert.Equal(2, (await ListVersionsAsync(user, id)).Count);
        Assert.True(ContainsId(await ListDiagramsAsync(user, "scope=owned&folderId=root"), id));
        Assert.False(ContainsId(await ListRecycleBinAsync(user), id));
    }

    [Fact(DisplayName = "BB-C1-06 其他用户不能重命名或删除我的文件夹")]
    public async Task C1_06_OtherUserCannotManageMyFolder()
    {
        var owner = await NewUserAsync();
        var other = await NewUserAsync();
        var folder = await CreateFolderAsync(owner);

        await other.Patch($"/api/v1/folders/{Id(folder)}", new { name = Uniq("偷改") }).ShouldBeOneOf(Forbidden, NotFound);
        await other.Delete($"/api/v1/folders/{Id(folder)}").ShouldBeOneOf(Forbidden, NotFound);

        var still = (await ListFoldersAsync(owner)).Single(f => f!["id"]!.GetValue<string>() == Id(folder))!;
        Assert.Equal(folder.Str("name"), still.Str("name"));
        Assert.Empty(await ListFoldersAsync(other));
    }

    // ───────────── C2 移动图 ─────────────

    [Fact(DisplayName = "BB-C2-01 将根目录的图移入文件夹，仅出现在目标归属")]
    public async Task C2_01_MoveIntoFolder()
    {
        var user = await NewUserAsync();
        var folder = await CreateFolderAsync(user);
        var (id, xmls) = await NewSavedDiagramAsync(user);

        var moved = await MoveAsync(user, id, Id(folder)).ShouldBe(Ok);
        Assert.Equal(Id(folder), moved.Str("folderId"));

        Assert.True(ContainsId(await ListDiagramsAsync(user, $"scope=owned&folderId={Id(folder)}"), id));
        Assert.False(ContainsId(await ListDiagramsAsync(user, "scope=owned&folderId=root"), id));
        Assert.Equal(xmls[0], (await GetDiagramAsync(user, id)).Str("xml"));
    }

    [Fact(DisplayName = "BB-C2-02 将图从一个文件夹换到另一个文件夹")]
    public async Task C2_02_MoveBetweenFolders()
    {
        var user = await NewUserAsync();
        var a = await CreateFolderAsync(user);
        var b = await CreateFolderAsync(user);
        var id = Id(await CreateDiagramAsync(user, folderId: Id(a)));

        await MoveAsync(user, id, Id(b)).ShouldBe(Ok);

        Assert.False(ContainsId(await ListDiagramsAsync(user, $"scope=owned&folderId={Id(a)}"), id));
        Assert.True(ContainsId(await ListDiagramsAsync(user, $"scope=owned&folderId={Id(b)}"), id));
    }

    [Fact(DisplayName = "BB-C2-03 将图移回根目录后不再属于原文件夹")]
    public async Task C2_03_MoveBackToRoot()
    {
        var user = await NewUserAsync();
        var folder = await CreateFolderAsync(user);
        var id = Id(await CreateDiagramAsync(user, folderId: Id(folder)));

        var moved = await MoveAsync(user, id, null).ShouldBe(Ok);
        Assert.Null(moved["folderId"]);

        Assert.False(ContainsId(await ListDiagramsAsync(user, $"scope=owned&folderId={Id(folder)}"), id));
        Assert.True(ContainsId(await ListDiagramsAsync(user, "scope=owned&folderId=root"), id));
    }

    [Fact(DisplayName = "BB-C2-04 编辑协作者无权移动原图")]
    public async Task C2_04_EditorCannotMove()
    {
        var owner = await NewUserAsync();
        var editor = await NewUserAsync();
        var (id, _) = await NewSavedDiagramAsync(owner);
        await AddCollaboratorAsync(owner, id, editor.UserId, "edit");
        var editorFolder = await CreateFolderAsync(editor);

        await MoveAsync(editor, id, Id(editorFolder)).ShouldBeOneOf(Forbidden, NotFound);
        await MoveAsync(editor, id, null).ShouldBeOneOf(Forbidden, NotFound);

        Assert.Null((await GetDiagramAsync(owner, id))["folderId"]);
    }

    [Fact(DisplayName = "BB-C2-05 不能把图移入他人的文件夹")]
    public async Task C2_05_CannotMoveIntoOthersFolder()
    {
        var owner = await NewUserAsync();
        var other = await NewUserAsync();
        var othersFolder = await CreateFolderAsync(other);
        var id = Id(await CreateDiagramAsync(owner));

        await MoveAsync(owner, id, Id(othersFolder)).ShouldBeOneOf(Forbidden, NotFound);
        Assert.Null((await GetDiagramAsync(owner, id))["folderId"]);
    }

    // ───────────── C3 全局搜索 ─────────────

    [Fact(DisplayName = "BB-C3-01 按标题搜索覆盖本人图与已授权协作图，不含无权访问的图")]
    public async Task C3_01_SearchByTitle_IncludesCollaboratedExcludesUnauthorized()
    {
        var me = await NewUserAsync();
        var owner = await NewUserAsync();
        var stranger = await NewUserAsync();
        var keyword = Uniq("检索词");

        var mine = Id(await CreateDiagramAsync(me, $"{keyword}-本人"));
        var (shared, _) = await NewSavedDiagramAsync(owner, title: $"{keyword}-协作");
        await AddCollaboratorAsync(owner, shared, me.UserId, "view");
        var hidden = Id(await CreateDiagramAsync(stranger, $"{keyword}-无权"));

        var items = await ListDiagramsAsync(me, $"scope=all&keyword={Uri.EscapeDataString(keyword)}");
        Assert.True(ContainsId(items, mine));
        Assert.True(ContainsId(items, shared));
        Assert.False(ContainsId(items, hidden));
        Assert.False(items.Single(i => i!["id"]!.GetValue<string>() == shared)!.Bool("isOwner"));
    }

    [Fact(DisplayName = "BB-C3-02 按创建时间范围搜索")]
    public async Task C3_02_SearchByCreatedDateRange()
    {
        var user = await NewUserAsync();
        var id = Id(await CreateDiagramAsync(user));

        Assert.True(ContainsId(await ListDiagramsAsync(user, $"scope=all&createdFrom={DateOffset(-1)}&createdTo={DateOffset(1)}"), id));
        Assert.False(ContainsId(await ListDiagramsAsync(user, $"scope=all&createdFrom={DateOffset(2)}"), id));
        Assert.False(ContainsId(await ListDiagramsAsync(user, $"scope=all&createdTo={DateOffset(-2)}"), id));
    }

    [Fact(DisplayName = "BB-C3-03 按所属文件夹搜索")]
    public async Task C3_03_SearchByFolder()
    {
        var user = await NewUserAsync();
        var folder = await CreateFolderAsync(user);
        var inFolder = Id(await CreateDiagramAsync(user, folderId: Id(folder)));
        var inRoot = Id(await CreateDiagramAsync(user));

        var items = await ListDiagramsAsync(user, $"scope=all&folderId={Id(folder)}");
        Assert.True(ContainsId(items, inFolder));
        Assert.False(ContainsId(items, inRoot));
    }

    [Fact(DisplayName = "BB-C3-04 已移入回收站的图不出现在搜索结果")]
    public async Task C3_04_RecycledDiagramsExcluded()
    {
        var user = await NewUserAsync();
        var keyword = Uniq("回收检索");
        var id = Id(await CreateDiagramAsync(user, keyword));
        await user.Delete($"/api/v1/diagrams/{id}").ShouldBe(NoContent);

        Assert.False(ContainsId(await ListDiagramsAsync(user, $"scope=all&keyword={Uri.EscapeDataString(keyword)}"), id));
    }

    [Fact(DisplayName = "BB-C3-05 结束日期早于起始日期时返回校验错误")]
    public async Task C3_05_ReversedDateRange_ValidationError()
    {
        var user = await NewUserAsync();
        await user.Get($"/api/v1/diagrams?scope=all&createdFrom={DateOffset(0)}&createdTo={DateOffset(-1)}")
            .ShouldFail(BadRequest, "VALIDATION_ERROR");
    }
}
