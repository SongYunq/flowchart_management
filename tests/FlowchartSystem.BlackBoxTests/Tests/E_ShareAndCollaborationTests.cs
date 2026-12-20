using FlowchartSystem.BlackBoxTests.Infrastructure;

namespace FlowchartSystem.BlackBoxTests.Tests;

/// <summary>E1–E5 分享与授权：分享链接、匿名只读、协作者、转交所有权、分享状态（R3 / R4 / R5 / T7）。</summary>
public sealed class E_ShareAndCollaborationTests : BlackBoxTestBase
{
    public E_ShareAndCollaborationTests(BlackBoxFactory factory) : base(factory) { }

    private async Task ExpectShareInvalidAsync(string token)
    {
        var response = await OpenShareAsync(token);
        HttpAssert.AssertNoDiagramContent(await response.Content.ReadAsStringAsync());
        await response.ShouldFail(NotFound, "SHARE_LINK_INVALID");
    }

    // ───────────── E1 生成和撤销链接 ─────────────

    [Fact(DisplayName = "BB-E1-01 同一张图同时创建有期限与无期限的两条链接，均可访问")]
    public async Task E1_01_MultipleLinksWithDifferentSettings()
    {
        var owner = await NewUserAsync();
        var (id, _) = await NewSavedDiagramAsync(owner);

        var limited = await CreateShareAsync(owner, id, "latest", expiresAt: DateTimeOffset.UtcNow.AddDays(1));
        var unlimited = await CreateShareAsync(owner, id, "fixed", fixedVersion: 1);
        Assert.NotNull(limited["expiresAt"]);
        Assert.Null(unlimited["expiresAt"]);

        await OpenShareAsync(limited.Str("token")).ShouldBe(Ok);
        await OpenShareAsync(unlimited.Str("token")).ShouldBe(Ok);
        Assert.Equal(2, (await ListShareLinksAsync(owner, id)).Count(l => l!["status"]!.GetValue<string>() == "active"));
    }

    [Fact(DisplayName = "BB-E1-02 撤销其中一条后该链接失效，另一条仍可访问")]
    public async Task E1_02_RevokeOneLink_OtherStillWorks()
    {
        var owner = await NewUserAsync();
        var (id, _) = await NewSavedDiagramAsync(owner);
        var a = await CreateShareAsync(owner, id);
        var b = await CreateShareAsync(owner, id);

        await owner.Delete($"/api/v1/diagrams/{id}/share-links/{Id(a)}").ShouldBe(NoContent);

        await ExpectShareInvalidAsync(a.Str("token"));
        await OpenShareAsync(b.Str("token")).ShouldBe(Ok);
        Assert.Equal("revoked", (await FindShareLinkAsync(owner, id, Id(a))).Str("status"));
    }

    [Fact(DisplayName = "BB-E1-03 编辑协作者不能生成、查看或撤销分享链接")]
    public async Task E1_03_EditorCannotManageLinks()
    {
        var owner = await NewUserAsync();
        var editor = await NewUserAsync();
        var (id, _) = await NewSavedDiagramAsync(owner);
        await AddCollaboratorAsync(owner, id, editor.UserId, "edit");
        var link = await CreateShareAsync(owner, id);

        await CreateShareRawAsync(editor, id).ShouldBeOneOf(Forbidden);
        await editor.Get($"/api/v1/diagrams/{id}/share-links").ShouldBeOneOf(Forbidden);
        await editor.Delete($"/api/v1/diagrams/{id}/share-links/{Id(link)}").ShouldBeOneOf(Forbidden);

        await OpenShareAsync(link.Str("token")).ShouldBe(Ok);
        Assert.Single(await ListShareLinksAsync(owner, id));
    }

    [Fact(DisplayName = "BB-E1-04 尚未保存过的图不能创建分享链接")]
    public async Task E1_04_UnsavedDiagram_CannotShare()
    {
        var owner = await NewUserAsync();
        var id = Id(await CreateDiagramAsync(owner));

        await CreateShareRawAsync(owner, id).ShouldFail(BadRequest, "DIAGRAM_NOT_SAVED");
    }

    [Fact(DisplayName = "BB-E1-05 有效期早于当前时间时拒绝创建")]
    public async Task E1_05_PastExpiry_ValidationError()
    {
        var owner = await NewUserAsync();
        var (id, _) = await NewSavedDiagramAsync(owner);

        await CreateShareRawAsync(owner, id, expiresAt: DateTimeOffset.UtcNow.AddMinutes(-5))
            .ShouldFail(BadRequest, "VALIDATION_ERROR");
        Assert.Empty(await ListShareLinksAsync(owner, id));
    }

    [Fact(DisplayName = "BB-E1-06 固定版链接缺少版本号或版本不存在时拒绝创建")]
    public async Task E1_06_FixedModeInvalidVersion()
    {
        var owner = await NewUserAsync();
        var (id, _) = await NewSavedDiagramAsync(owner);

        await CreateShareRawAsync(owner, id, "fixed", fixedVersion: null).ShouldFail(BadRequest, "VALIDATION_ERROR");
        await CreateShareRawAsync(owner, id, "fixed", fixedVersion: 99).ShouldFail(NotFound, "RESOURCE_NOT_FOUND");
        await CreateShareRawAsync(owner, id, "unknown-mode").ShouldFail(BadRequest, "VALIDATION_ERROR");
    }

    [Fact(DisplayName = "BB-E1-07 分享令牌为不少于 32 位的随机字符串且互不相同")]
    public async Task E1_07_TokenIsLongAndUnique()
    {
        var owner = await NewUserAsync();
        var (id, _) = await NewSavedDiagramAsync(owner);
        var tokens = new List<string>();
        for (var i = 0; i < 5; i++)
        {
            tokens.Add((await CreateShareAsync(owner, id)).Str("token"));
        }

        Assert.All(tokens, t => Assert.True(t.Length >= 32, $"令牌长度不足 32：{t}"));
        Assert.Equal(tokens.Count, tokens.Distinct().Count());
    }

    // ───────────── E2 匿名只读查看 ─────────────

    [Fact(DisplayName = "BB-E2-01 最新版链接在图保存后返回最新内容")]
    public async Task E2_01_LatestModeFollowsSaves()
    {
        var owner = await NewUserAsync();
        var (id, xmls) = await NewSavedDiagramAsync(owner);
        var token = (await CreateShareAsync(owner, id, "latest")).Str("token");
        Assert.Equal(xmls[0], (await OpenShareAsync(token).ShouldBe(Ok)).Str("xml"));

        var v2 = DrawioSamples.Diagram("分享后修改");
        await SaveOkAsync(owner, id, 1, v2);

        var view = await OpenShareAsync(token).ShouldBe(Ok);
        Assert.Equal(v2, view.Str("xml"));
        Assert.Equal("latest", view.Str("mode"));
    }

    [Fact(DisplayName = "BB-E2-02 固定版链接在图继续保存后仍显示固定版本")]
    public async Task E2_02_FixedModeStaysOnVersion()
    {
        var owner = await NewUserAsync();
        var (id, xmls) = await NewSavedDiagramAsync(owner, versions: 2);
        var token = (await CreateShareAsync(owner, id, "fixed", fixedVersion: 1)).Str("token");

        await SaveOkAsync(owner, id, 2, DrawioSamples.Diagram("第三版"));

        var view = await OpenShareAsync(token).ShouldBe(Ok);
        Assert.Equal(xmls[0], view.Str("xml"));
        Assert.Equal("fixed", view.Str("mode"));
        Assert.Equal(1, view.Int("versionNumber"));
    }

    [Theory(DisplayName = "BB-E2-03 无效令牌不返回任何图内容（T7）")]
    [InlineData("not-a-real-token-0000000000000000000000")]
    [InlineData("x")]
    [InlineData("%27%20OR%201%3D1--")]
    public async Task E2_03_InvalidToken_NoContent(string token)
    {
        await ExpectShareInvalidAsync(token);
    }

    [Fact(DisplayName = "BB-E2-04 链接到期后立即失效，且失败访问不计数")]
    public async Task E2_04_ExpiredLink_Invalid()
    {
        var owner = await NewUserAsync();
        var (id, _) = await NewSavedDiagramAsync(owner);
        var link = await CreateShareAsync(owner, id, expiresAt: DateTimeOffset.UtcNow.AddSeconds(2));
        await OpenShareAsync(link.Str("token")).ShouldBe(Ok);

        await Task.Delay(TimeSpan.FromSeconds(3));

        await ExpectShareInvalidAsync(link.Str("token"));
        var status = await FindShareLinkAsync(owner, id, Id(link));
        Assert.Equal("expired", status.Str("status"));
        Assert.Equal(1, status.Int("visitCount"));
    }

    [Fact(DisplayName = "BB-E2-05 匿名访客的保存、修改、删除、转交等写请求均被拒绝且数据不变")]
    public async Task E2_05_AnonymousWritesRejected()
    {
        var owner = await NewUserAsync();
        var other = await NewUserAsync();
        var title = Uniq("匿名写入");
        var (id, xmls) = await NewSavedDiagramAsync(owner, title: title);
        var guest = Anonymous();

        await SaveAsync(guest, id, 1, DrawioSamples.Diagram("匿名改写"), forceOverwrite: true).ShouldFail(Unauthorized, "UNAUTHORIZED");
        await guest.Patch($"/api/v1/diagrams/{id}", new { title = "匿名改名" }).ShouldFail(Unauthorized, "UNAUTHORIZED");
        await guest.Delete($"/api/v1/diagrams/{id}").ShouldFail(Unauthorized, "UNAUTHORIZED");
        await guest.Post($"/api/v1/diagrams/{id}/transfer", new { newOwnerId = other.UserId }).ShouldFail(Unauthorized, "UNAUTHORIZED");
        await CreateShareRawAsync(guest, id).ShouldFail(Unauthorized, "UNAUTHORIZED");

        var detail = await GetDiagramAsync(owner, id);
        Assert.Equal(xmls[0], detail.Str("xml"));
        Assert.Equal(title, detail.Str("title"));
        Assert.Equal(1, detail.Int("currentVersion"));
        Assert.True(detail.Bool("isOwner"));
    }

    [Fact(DisplayName = "BB-E2-06 匿名分享响应带有禁止缓存的响应头（R3 防缓存回放）")]
    public async Task E2_06_NoCacheHeaders()
    {
        var owner = await NewUserAsync();
        var (id, _) = await NewSavedDiagramAsync(owner);
        var token = (await CreateShareAsync(owner, id)).Str("token");

        var response = await OpenShareAsync(token);
        await response.ShouldBe(Ok);
        var cacheControl = response.Headers.CacheControl?.ToString() ?? string.Join(",", response.Headers.GetValues("Cache-Control"));
        Assert.Contains("no-store", cacheControl);
        Assert.Contains("no-cache", response.Headers.Pragma.ToString());
    }

    [Fact(DisplayName = "BB-E2-07 已登录普通用户与管理员携带有效凭据访问访客分享接口均被拒绝且不计数")]
    public async Task E2_07_AuthenticatedUsersRejectedOnPublicShare()
    {
        var owner = await NewUserAsync();
        var admin = await AdminAsync();
        var (id, _) = await NewSavedDiagramAsync(owner);
        var link = await CreateShareAsync(owner, id);
        var linkId = Id(link);
        var token = link.Str("token");

        foreach (var session in new[] { owner, admin })
        {
            var response = await session.Get($"/api/v1/shares/{token}");
            var body = await response.Content.ReadAsStringAsync();
            HttpAssert.AssertNoDiagramContent(body);
            await response.ShouldFail(Forbidden, "PERMISSION_DENIED");
        }

        var status = await FindShareLinkAsync(owner, id, linkId);
        Assert.Equal(0, status.Int("visitCount"));
    }

    // ───────────── E3 协作者管理 ─────────────

    [Fact(DisplayName = "BB-E3-01 查看协作者可以读取，不能保存")]
    public async Task E3_01_ViewCollaborator_ReadOnly()
    {
        var owner = await NewUserAsync();
        var viewer = await NewUserAsync();
        var (id, xmls) = await NewSavedDiagramAsync(owner);
        await AddCollaboratorAsync(owner, id, viewer.UserId, "view");

        Assert.Equal(xmls[0], (await GetDiagramAsync(viewer, id)).Str("xml"));
        await SaveAsync(viewer, id, 1, DrawioSamples.Diagram("只读改写")).ShouldBeOneOf(Forbidden);
    }

    [Fact(DisplayName = "BB-E3-02 升级为编辑协作者后可以保存")]
    public async Task E3_02_UpgradeToEdit_CanSave()
    {
        var owner = await NewUserAsync();
        var collaborator = await NewUserAsync();
        var (id, _) = await NewSavedDiagramAsync(owner);
        await AddCollaboratorAsync(owner, id, collaborator.UserId, "view");

        var updated = await owner.Patch($"/api/v1/diagrams/{id}/collaborators/{collaborator.UserId}", new { accessLevel = "edit" })
            .ShouldBe(Ok);
        Assert.Equal("edit", updated.Str("accessLevel"));

        Assert.Equal(2, await SaveOkAsync(collaborator, id, 1, DrawioSamples.Diagram("升级后保存")));
    }

    [Fact(DisplayName = "BB-E3-03 降级为查看后，已打开编辑器发出的下一次保存立即被拒绝（R4）")]
    public async Task E3_03_DowngradeToView_NextSaveRejected()
    {
        var owner = await NewUserAsync();
        var collaborator = await NewUserAsync();
        var (id, _) = await NewSavedDiagramAsync(owner);
        await AddCollaboratorAsync(owner, id, collaborator.UserId, "edit");
        var opened = await GetDiagramAsync(collaborator, id); // 模拟协作者已打开编辑器

        await owner.Patch($"/api/v1/diagrams/{id}/collaborators/{collaborator.UserId}", new { accessLevel = "view" }).ShouldBe(Ok);

        await SaveAsync(collaborator, id, opened.Int("currentVersion"), DrawioSamples.Diagram("降级后保存")).ShouldBeOneOf(Forbidden);
        Assert.Equal(1, (await GetDiagramAsync(owner, id)).Int("currentVersion"));
    }

    [Fact(DisplayName = "BB-E3-04 移除协作者后无法再通过协作入口访问")]
    public async Task E3_04_RemoveCollaborator_LosesAccess()
    {
        var owner = await NewUserAsync();
        var collaborator = await NewUserAsync();
        var (id, _) = await NewSavedDiagramAsync(owner);
        await AddCollaboratorAsync(owner, id, collaborator.UserId, "edit");

        await owner.Delete($"/api/v1/diagrams/{id}/collaborators/{collaborator.UserId}").ShouldBe(NoContent);

        await collaborator.Get($"/api/v1/diagrams/{id}").ShouldBeDeniedWithoutContent();
        await SaveAsync(collaborator, id, 1, DrawioSamples.Diagram("移除后保存")).ShouldBeDeniedWithoutContent();
        Assert.False(ContainsId(await ListDiagramsAsync(collaborator, "scope=collaborated"), id));
    }

    [Fact(DisplayName = "BB-E3-05 不能把自己添加为协作者")]
    public async Task E3_05_CannotAddSelf()
    {
        var owner = await NewUserAsync();
        var (id, _) = await NewSavedDiagramAsync(owner);

        await owner.Post($"/api/v1/diagrams/{id}/collaborators", new { userId = owner.UserId, accessLevel = "edit" })
            .ShouldFail(BadRequest, "SELF_OPERATION_FORBIDDEN");
    }

    [Fact(DisplayName = "BB-E3-06 不能把管理员账号添加为协作者（管理员不得借此查看他人图）")]
    public async Task E3_06_CannotAddAdmin()
    {
        var owner = await NewUserAsync();
        var admin = await AdminAsync();
        var (id, _) = await NewSavedDiagramAsync(owner);

        await owner.Post($"/api/v1/diagrams/{id}/collaborators", new { userId = admin.UserId, accessLevel = "view" })
            .ShouldFail(Unprocessable, "PERMISSION_NOT_ASSIGNABLE");
        await admin.Get($"/api/v1/diagrams/{id}").ShouldBeDeniedWithoutContent();
    }

    [Fact(DisplayName = "BB-E3-07 重复添加同一协作者返回冲突")]
    public async Task E3_07_DuplicateCollaborator_Conflict()
    {
        var owner = await NewUserAsync();
        var collaborator = await NewUserAsync();
        var (id, _) = await NewSavedDiagramAsync(owner);
        await AddCollaboratorAsync(owner, id, collaborator.UserId, "view");

        await owner.Post($"/api/v1/diagrams/{id}/collaborators", new { userId = collaborator.UserId, accessLevel = "edit" })
            .ShouldFail(Conflict, "DUPLICATE_RESOURCE");
    }

    [Fact(DisplayName = "BB-E3-08 候选协作者检索排除本人和管理员")]
    public async Task E3_08_LookupExcludesSelfAndAdmins()
    {
        var owner = await NewUserAsync();
        var candidate = await NewUserAsync();

        var all = (await owner.Get("/api/v1/users/lookup?purpose=collaborator").ShouldBe(Ok)).Items()
            .Select(i => i!["username"]!.GetValue<string>()).ToArray();
        Assert.DoesNotContain(owner.Username, all);
        Assert.DoesNotContain(AdminUsername, all);

        var found = (await owner.Get($"/api/v1/users/lookup?purpose=collaborator&keyword={candidate.Username}").ShouldBe(Ok)).Items();
        Assert.Contains(found, i => i!["username"]!.GetValue<string>() == candidate.Username);
    }

    [Fact(DisplayName = "BB-E3-09 编辑协作者不能管理其他协作者")]
    public async Task E3_09_EditorCannotManageCollaborators()
    {
        var owner = await NewUserAsync();
        var editor = await NewUserAsync();
        var third = await NewUserAsync();
        var (id, _) = await NewSavedDiagramAsync(owner);
        await AddCollaboratorAsync(owner, id, editor.UserId, "edit");

        await editor.Post($"/api/v1/diagrams/{id}/collaborators", new { userId = third.UserId, accessLevel = "edit" })
            .ShouldBeOneOf(Forbidden);
        await editor.Get($"/api/v1/diagrams/{id}/collaborators").ShouldBeOneOf(Forbidden);
        await third.Get($"/api/v1/diagrams/{id}").ShouldBeDeniedWithoutContent();
    }

    // ───────────── E4 转交所有权 ─────────────

    [Fact(DisplayName = "BB-E4-01 转交后接收者成为唯一所有者，原所有者降为编辑协作者")]
    public async Task E4_01_Transfer_RolesSwap()
    {
        var owner = await NewUserAsync();
        var receiver = await NewUserAsync();
        var folder = await CreateFolderAsync(owner);
        var (id, _) = await NewSavedDiagramAsync(owner, folderId: Id(folder));

        var result = await owner.Post($"/api/v1/diagrams/{id}/transfer", new { newOwnerId = receiver.UserId }).ShouldBe(Ok);
        Assert.Equal(receiver.UserId.ToString(), result["newOwner"]!.Str("id"));

        var asReceiver = await GetDiagramAsync(receiver, id);
        Assert.True(asReceiver.Bool("isOwner"));
        Assert.Equal("owner", asReceiver.Str("accessLevel"));
        Assert.Null(asReceiver["folderId"]);
        Assert.True(ContainsId(await ListDiagramsAsync(receiver, "scope=owned"), id));

        var asOldOwner = await GetDiagramAsync(owner, id);
        Assert.False(asOldOwner.Bool("isOwner"));
        Assert.Equal("edit", asOldOwner.Str("accessLevel"));
        Assert.False(ContainsId(await ListDiagramsAsync(owner, "scope=owned"), id));
        Assert.True(ContainsId(await ListDiagramsAsync(owner, "scope=collaborated"), id));
    }

    [Fact(DisplayName = "BB-E4-02 转交后原所有者创建的全部链接失效，新所有者可重新分享（R5）")]
    public async Task E4_02_Transfer_InvalidatesOldLinks()
    {
        var owner = await NewUserAsync();
        var receiver = await NewUserAsync();
        var (id, _) = await NewSavedDiagramAsync(owner);
        var latest = await CreateShareAsync(owner, id, "latest");
        var fixedLink = await CreateShareAsync(owner, id, "fixed", fixedVersion: 1);

        await owner.Post($"/api/v1/diagrams/{id}/transfer", new { newOwnerId = receiver.UserId }).ShouldBe(Ok);

        await ExpectShareInvalidAsync(latest.Str("token"));
        await ExpectShareInvalidAsync(fixedLink.Str("token"));

        var fresh = await CreateShareAsync(receiver, id);
        await OpenShareAsync(fresh.Str("token")).ShouldBe(Ok);
    }

    [Fact(DisplayName = "BB-E4-03 原所有者转交后只能按编辑协作者操作")]
    public async Task E4_03_OldOwnerOnlyHasEditRights()
    {
        var owner = await NewUserAsync();
        var receiver = await NewUserAsync();
        var third = await NewUserAsync();
        var (id, _) = await NewSavedDiagramAsync(owner);
        await owner.Post($"/api/v1/diagrams/{id}/transfer", new { newOwnerId = receiver.UserId }).ShouldBe(Ok);

        await owner.Patch($"/api/v1/diagrams/{id}", new { title = Uniq("原主改名") }).ShouldBeOneOf(Forbidden);
        await owner.Delete($"/api/v1/diagrams/{id}").ShouldBeOneOf(Forbidden);
        await CreateShareRawAsync(owner, id).ShouldBeOneOf(Forbidden);
        await owner.Post($"/api/v1/diagrams/{id}/transfer", new { newOwnerId = third.UserId }).ShouldBeOneOf(Forbidden);

        Assert.Equal(2, await SaveOkAsync(owner, id, 1, DrawioSamples.Diagram("原主以编辑身份保存")));
        Assert.True((await GetDiagramAsync(receiver, id)).Bool("isOwner"));
    }

    [Fact(DisplayName = "BB-E4-04 不能转交给自己；接收方已有同名图时拒绝转交")]
    public async Task E4_04_TransferInvalidTargets()
    {
        var owner = await NewUserAsync();
        var receiver = await NewUserAsync();
        var title = Uniq("转交同名");
        var (id, _) = await NewSavedDiagramAsync(owner, title: title);
        await CreateDiagramAsync(receiver, title);

        await owner.Post($"/api/v1/diagrams/{id}/transfer", new { newOwnerId = owner.UserId })
            .ShouldFail(BadRequest, "SELF_OPERATION_FORBIDDEN");
        await owner.Post($"/api/v1/diagrams/{id}/transfer", new { newOwnerId = receiver.UserId })
            .ShouldFail(Conflict, "DUPLICATE_RESOURCE");

        Assert.True((await GetDiagramAsync(owner, id)).Bool("isOwner"));
    }

    [Fact(DisplayName = "BB-E4-05 编辑协作者不能转交所有权")]
    public async Task E4_05_EditorCannotTransfer()
    {
        var owner = await NewUserAsync();
        var editor = await NewUserAsync();
        var (id, _) = await NewSavedDiagramAsync(owner);
        await AddCollaboratorAsync(owner, id, editor.UserId, "edit");

        await editor.Post($"/api/v1/diagrams/{id}/transfer", new { newOwnerId = editor.UserId }).ShouldBeOneOf(Forbidden, BadRequest);
        Assert.True((await GetDiagramAsync(owner, id)).Bool("isOwner"));
    }

    // ───────────── E5 查看分享状态 ─────────────

    [Fact(DisplayName = "BB-E5-01 每次成功打开或刷新链接，仅对应链接访问次数加 1")]
    public async Task E5_01_VisitCountPerLink()
    {
        var owner = await NewUserAsync();
        var (id, _) = await NewSavedDiagramAsync(owner);
        var a = await CreateShareAsync(owner, id);
        var b = await CreateShareAsync(owner, id);

        await OpenShareAsync(a.Str("token")).ShouldBe(Ok);
        await OpenShareAsync(a.Str("token")).ShouldBe(Ok); // 同一访客刷新

        Assert.Equal(2, (await FindShareLinkAsync(owner, id, Id(a))).Int("visitCount"));
        Assert.Equal(0, (await FindShareLinkAsync(owner, id, Id(b))).Int("visitCount"));
    }

    [Fact(DisplayName = "BB-E5-02 撤销后的失败访问不增加计数")]
    public async Task E5_02_FailedVisitsNotCounted()
    {
        var owner = await NewUserAsync();
        var (id, _) = await NewSavedDiagramAsync(owner);
        var link = await CreateShareAsync(owner, id);
        await OpenShareAsync(link.Str("token")).ShouldBe(Ok);
        await owner.Delete($"/api/v1/diagrams/{id}/share-links/{Id(link)}").ShouldBe(NoContent);

        await ExpectShareInvalidAsync(link.Str("token"));
        await ExpectShareInvalidAsync(link.Str("token"));

        Assert.Equal(1, (await FindShareLinkAsync(owner, id, Id(link))).Int("visitCount"));
    }

    [Fact(DisplayName = "BB-E5-03 个人工作台访问和协作访问不增加链接计数")]
    public async Task E5_03_WorkspaceAndCollaboratorVisitsNotCounted()
    {
        var owner = await NewUserAsync();
        var editor = await NewUserAsync();
        var (id, _) = await NewSavedDiagramAsync(owner);
        await AddCollaboratorAsync(owner, id, editor.UserId, "edit");
        var link = await CreateShareAsync(owner, id);

        await GetDiagramAsync(owner, id);
        await GetDiagramAsync(editor, id);
        await owner.Get($"/api/v1/diagrams/{id}/export").ShouldBe(Ok);

        Assert.Equal(0, (await FindShareLinkAsync(owner, id, Id(link))).Int("visitCount"));
    }

    [Fact(DisplayName = "BB-E5-04 所有者可查看各链接状态与协作者清单")]
    public async Task E5_04_OwnerSeesLinkStatusAndCollaborators()
    {
        var owner = await NewUserAsync();
        var editor = await NewUserAsync();
        var viewer = await NewUserAsync();
        var (id, _) = await NewSavedDiagramAsync(owner);
        await AddCollaboratorAsync(owner, id, editor.UserId, "edit");
        await AddCollaboratorAsync(owner, id, viewer.UserId, "view");
        var active = await CreateShareAsync(owner, id);
        var revoked = await CreateShareAsync(owner, id, "fixed", fixedVersion: 1);
        await owner.Delete($"/api/v1/diagrams/{id}/share-links/{Id(revoked)}").ShouldBe(NoContent);

        Assert.Equal("active", (await FindShareLinkAsync(owner, id, Id(active))).Str("status"));
        Assert.Equal("revoked", (await FindShareLinkAsync(owner, id, Id(revoked))).Str("status"));

        var collaborators = (await owner.Get($"/api/v1/diagrams/{id}/collaborators").ShouldBe(Ok)).Items();
        Assert.Equal("edit", collaborators.Single(c => c!["username"]!.GetValue<string>() == editor.Username)!.Str("accessLevel"));
        Assert.Equal("view", collaborators.Single(c => c!["username"]!.GetValue<string>() == viewer.Username)!.Str("accessLevel"));
    }
}
