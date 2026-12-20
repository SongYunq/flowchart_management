using System.Security.Claims;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using FlowchartSystem.Api.Authentication;
using FlowchartSystem.Api.Authorization;
using FlowchartSystem.Api.Controllers;
using FlowchartSystem.Api.Middleware;
using FlowchartSystem.Application.Abstractions;
using FlowchartSystem.Application.Common;
using FlowchartSystem.Application.DTOs;
using FlowchartSystem.Domain.Constants;
using FlowchartSystem.WhiteBoxTests.TestDoubles;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace FlowchartSystem.WhiteBoxTests.Tests;

/// <summary>API 层中间件、认证处理器、权限处理器与全部 Controller 白盒单元测试。</summary>
public sealed class ApiComponentsAndControllersTests
{
    private sealed class StubOptionsMonitor : IOptionsMonitor<AuthenticationSchemeOptions>
    {
        public AuthenticationSchemeOptions CurrentValue { get; } = new();
        public AuthenticationSchemeOptions Get(string? name) => CurrentValue;
        public IDisposable? OnChange(Action<AuthenticationSchemeOptions, string?> listener) => null;
    }

    private static DefaultHttpContext NewHttpContext(AuthenticatedUserContext? actor = null)
    {
        var ctx = new DefaultHttpContext();
        ctx.Response.Body = new MemoryStream();
        if (actor is not null)
        {
            ctx.Items[nameof(AuthenticatedUserContext)] = actor;
        }
        return ctx;
    }

    private static async Task<(int StatusCode, string Body)> InvokeMiddlewareAsync(RequestDelegate next, DefaultHttpContext ctx)
    {
        var mw = new GlobalExceptionMiddleware(next, NullLogger<GlobalExceptionMiddleware>.Instance);
        await mw.InvokeAsync(ctx);
        ctx.Response.Body.Position = 0;
        using var reader = new StreamReader(ctx.Response.Body, Encoding.UTF8);
        return (ctx.Response.StatusCode, await reader.ReadToEndAsync());
    }

    [Fact(DisplayName = "WB-API-01 GlobalExceptionMiddleware 覆盖正常/AppException/413/400/Json/取消与500兜底")]
    public async Task GlobalExceptionMiddleware_AllBranches()
    {
        // 1. 正常放行
        var (okStatus, _) = await InvokeMiddlewareAsync(ctx =>
        {
            ctx.Response.StatusCode = 200;
            return Task.CompletedTask;
        }, NewHttpContext());
        Assert.Equal(200, okStatus);

        // 2. AppException
        var (appStatus, appBody) = await InvokeMiddlewareAsync(_ =>
            throw AppException.FieldError("title", "标题错误"), NewHttpContext());
        Assert.Equal(400, appStatus);
        var appJson = System.Text.Json.Nodes.JsonNode.Parse(appBody)!;
        Assert.Equal("标题错误", appJson["message"]!.GetValue<string>());

        // 3. BadHttpRequestException(413)
        var (largeStatus, largeBody) = await InvokeMiddlewareAsync(_ =>
            throw new BadHttpRequestException("too big", StatusCodes.Status413PayloadTooLarge), NewHttpContext());
        Assert.Equal(413, largeStatus);
        Assert.Contains(ErrorCodes.PayloadTooLarge, largeBody);

        // 4. BadHttpRequestException(400) 与 JsonException
        var (badStatus, badBody) = await InvokeMiddlewareAsync(_ =>
            throw new BadHttpRequestException("bad", StatusCodes.Status400BadRequest), NewHttpContext());
        Assert.Equal(400, badStatus);
        Assert.Contains(ErrorCodes.ValidationError, badBody);

        var (jsonStatus, jsonBody) = await InvokeMiddlewareAsync(_ =>
            throw new JsonException("bad json"), NewHttpContext());
        Assert.Equal(400, jsonStatus);
        Assert.Contains(ErrorCodes.ValidationError, jsonBody);

        // 5. 客户端取消请求静默处理
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var cancelCtx = NewHttpContext();
        cancelCtx.RequestAborted = cts.Token;
        var (_, cancelBody) = await InvokeMiddlewareAsync(_ => throw new OperationCanceledException(cts.Token), cancelCtx);
        Assert.Equal(string.Empty, cancelBody);

        // 6. 未预期异常 -> 500 INTERNAL_ERROR，绝不泄露异常原文
        var (errStatus, errBody) = await InvokeMiddlewareAsync(_ =>
            throw new InvalidOperationException("SECRET_DB_CONNECTION_STRING"), NewHttpContext());
        Assert.Equal(500, errStatus);
        Assert.Contains(ErrorCodes.InternalError, errBody);
        Assert.DoesNotContain("SECRET_DB_CONNECTION_STRING", errBody);
    }

    [Fact(DisplayName = "WB-API-02 RequirePermissionAttribute 与 PermissionAuthorizationHandler 全分支")]
    public async Task PermissionAuthorizationHandler_AllBranches()
    {
        var attrAny = new RequirePermissionAttribute(PermissionCodes.DiagramShare, PermissionCodes.DiagramTransfer);
        var attrEmpty = new RequirePermissionAttribute();
        Assert.Single(attrAny.GetRequirements());

        await using var env = new WhiteBoxTestEnv();
        var user = await env.SeedUserAsync("lin");

        // 缺少 actor -> 失败
        var accessor = new HttpContextAccessor();
        var handler = new PermissionAuthorizationHandler(accessor);
        var ctxNoHttp = new AuthorizationHandlerContext([attrAny], new ClaimsPrincipal(), null);
        await handler.HandleAsync(ctxNoHttp);
        Assert.False(ctxNoHttp.HasSucceeded);

        // 停用 actor -> 失败
        accessor.HttpContext = NewHttpContext(env.BuildActor(user, overrideActive: false));
        var ctxDisabled = new AuthorizationHandlerContext([attrAny], new ClaimsPrincipal(), null);
        await handler.HandleAsync(ctxDisabled);
        Assert.False(ctxDisabled.HasSucceeded);

        // 未命中任一权限 -> 失败
        accessor.HttpContext = NewHttpContext(env.BuildActor(user, overridePermissions: [PermissionCodes.DiagramCreate]));
        var ctxDenied = new AuthorizationHandlerContext([attrAny], new ClaimsPrincipal(), null);
        await handler.HandleAsync(ctxDenied);
        Assert.False(ctxDenied.HasSucceeded);

        // 命中其中一个权限 -> 通过
        accessor.HttpContext = NewHttpContext(env.BuildActor(user, overridePermissions: [PermissionCodes.DiagramTransfer]));
        var ctxAllowed = new AuthorizationHandlerContext([attrAny], new ClaimsPrincipal(), null);
        await handler.HandleAsync(ctxAllowed);
        Assert.True(ctxAllowed.HasSucceeded);

        // 空权限要求 -> 通过
        var ctxEmpty = new AuthorizationHandlerContext([attrEmpty], new ClaimsPrincipal(), null);
        await handler.HandleAsync(ctxEmpty);
        Assert.True(ctxEmpty.HasSucceeded);
    }

    [Fact(DisplayName = "WB-API-03 BearerSessionAuthenticationHandler 全认证、质询与禁止分支")]
    public async Task BearerSessionAuthenticationHandler_AllBranches()
    {
        await using var env = new WhiteBoxTestEnv();
        var activeUser = await env.SeedUserAsync("lin", "林晓", roles: [RoleCodes.User]);
        var disabledUser = await env.SeedUserAsync("dis", "停用", isActive: false, roles: [RoleCodes.User]);

        var validSession = await env.SeedSessionAsync(activeUser, "valid-tok");
        var revokedSession = await env.SeedSessionAsync(activeUser, "revoked-tok", revokedAt: env.Clock.UtcNow);
        var expiredSession = await env.SeedSessionAsync(activeUser, "expired-tok", expiresAt: env.Clock.UtcNow.AddSeconds(-1));
        var disabledSession = await env.SeedSessionAsync(disabledUser, "disabled-tok");

        async Task<AuthenticateResult> RunAuthAsync(string? authHeader, DefaultHttpContext? ctxOut = null)
        {
            var http = ctxOut ?? NewHttpContext();
            if (authHeader is not null)
            {
                http.Request.Headers.Authorization = authHeader;
            }
            var handler = new BearerSessionAuthenticationHandler(
                new StubOptionsMonitor(),
                NullLoggerFactory.Instance,
                UrlEncoder.Default,
                env.Db,
                env.TokenGenerator,
                env.PermissionCache,
                env.Clock);
            var scheme = new AuthenticationScheme(
                BearerSessionAuthenticationHandler.SchemeName,
                null,
                typeof(BearerSessionAuthenticationHandler));
            await handler.InitializeAsync(scheme, http);
            return await handler.AuthenticateAsync();
        }

        // 无头 / 非 Bearer -> NoResult
        Assert.True((await RunAuthAsync(null)).None);
        Assert.True((await RunAuthAsync("Basic abc")).None);

        // 空 Bearer 令牌 -> Fail + Challenge 401
        var emptyCtx = NewHttpContext();
        Assert.False((await RunAuthAsync("Bearer   ", emptyCtx)).Succeeded);
        var emptyHandler = new BearerSessionAuthenticationHandler(
            new StubOptionsMonitor(), NullLoggerFactory.Instance, UrlEncoder.Default,
            env.Db, env.TokenGenerator, env.PermissionCache, env.Clock);
        await emptyHandler.InitializeAsync(new AuthenticationScheme(BearerSessionAuthenticationHandler.SchemeName, null, typeof(BearerSessionAuthenticationHandler)), emptyCtx);
        await emptyHandler.ChallengeAsync(null);
        Assert.Equal(401, emptyCtx.Response.StatusCode);

        // 未知令牌 / 已撤销 / 已过期 -> Fail 401
        Assert.False((await RunAuthAsync("Bearer unknown-tok")).Succeeded);
        Assert.False((await RunAuthAsync($"Bearer revoked-tok")).Succeeded);
        Assert.False((await RunAuthAsync($"Bearer expired-tok")).Succeeded);
        Assert.NotNull(revokedSession);
        Assert.NotNull(expiredSession);

        // 停用用户 -> Fail + Challenge 403 ACCOUNT_DISABLED
        var disCtx = NewHttpContext();
        Assert.False((await RunAuthAsync("Bearer disabled-tok", disCtx)).Succeeded);
        var disHandler = new BearerSessionAuthenticationHandler(
            new StubOptionsMonitor(), NullLoggerFactory.Instance, UrlEncoder.Default,
            env.Db, env.TokenGenerator, env.PermissionCache, env.Clock);
        await disHandler.InitializeAsync(new AuthenticationScheme(BearerSessionAuthenticationHandler.SchemeName, null, typeof(BearerSessionAuthenticationHandler)), disCtx);
        await disHandler.ChallengeAsync(null);
        Assert.Equal(403, disCtx.Response.StatusCode);
        disCtx.Response.Body.Position = 0;
        Assert.Contains(ErrorCodes.AccountDisabled, await new StreamReader(disCtx.Response.Body).ReadToEndAsync());
        Assert.NotNull(disabledSession);

        // HandleForbiddenAsync -> 403 PERMISSION_DENIED
        var forbCtx = NewHttpContext();
        await disHandler.InitializeAsync(new AuthenticationScheme(BearerSessionAuthenticationHandler.SchemeName, null, typeof(BearerSessionAuthenticationHandler)), forbCtx);
        await disHandler.ForbidAsync(null);
        Assert.Equal(403, forbCtx.Response.StatusCode);
        forbCtx.Response.Body.Position = 0;
        Assert.Contains(ErrorCodes.PermissionDenied, await new StreamReader(forbCtx.Response.Body).ReadToEndAsync());

        // 有效令牌 -> Success + Context.Items + Claims
        var okCtx = NewHttpContext();
        var okResult = await RunAuthAsync("Bearer valid-tok", okCtx);
        Assert.True(okResult.Succeeded);
        var actor = Assert.IsType<AuthenticatedUserContext>(okCtx.Items[nameof(AuthenticatedUserContext)]);
        Assert.Equal(validSession.Id, actor.SessionId);
        Assert.True(okResult.Principal!.IsInRole(RoleCodes.User));
        Assert.Contains(okResult.Principal.Claims, c => c.Type == "permission" && c.Value == PermissionCodes.DiagramCreate);
    }

    [Fact(DisplayName = "WB-API-04 全部 Controller 动作与 Import/CurrentActor/防缓存响应头覆盖")]
    public async Task AllControllers_ActionsAndGuards()
    {
        await using var env = new WhiteBoxTestEnv();
        var authSvc = env.CreateAuthService();
        var folderSvc = env.CreateFolderService();
        var diagramSvc = env.CreateDiagramService();
        var versionSvc = env.CreateVersionService();
        var shareSvc = env.CreateShareService();
        var adminSvc = env.CreateAdminService();

        var lin = await env.SeedUserAsync("lin", "林晓", "Pass1234!");
        var chen = await env.SeedUserAsync("chen", "陈屿", "Pass1234!");
        var admin = await env.SeedUserAsync("adm", "管理员", "Admin1234!", roles: [RoleCodes.User, RoleCodes.Admin]);

        var linActor = env.BuildActor(lin);
        var adminActor = env.BuildActor(admin);

        ControllerContext Ctx(AuthenticatedUserContext? actor) => new() { HttpContext = NewHttpContext(actor) };

        // 1. AuthController & UsersController (含 CurrentActor 缺失抛 401)
        var authCtrl = new AuthController(authSvc) { ControllerContext = Ctx(null) };
        var loginRes = Assert.IsType<OkObjectResult>((await authCtrl.Login(new LoginRequest("lin", "Pass1234!"), CancellationToken.None)).Result);
        Assert.NotNull(loginRes.Value);
        await Assert.ThrowsAsync<AppException>(() => authCtrl.Logout(CancellationToken.None));

        authCtrl.ControllerContext = Ctx(linActor);
        Assert.IsType<NoContentResult>(await authCtrl.Logout(CancellationToken.None));

        var usersCtrl = new UsersController(authSvc) { ControllerContext = Ctx(linActor) };
        Assert.IsType<OkObjectResult>((await usersCtrl.GetMe(CancellationToken.None)).Result);
        Assert.IsType<OkObjectResult>((await usersCtrl.UpdatePreferences(new UpdatePreferencesRequest(false), CancellationToken.None)).Result);
        Assert.IsType<OkObjectResult>((await usersCtrl.ChangePassword(new ChangePasswordRequest("Pass1234!", "NewPass1234!"), CancellationToken.None)).Result);
        Assert.IsType<OkObjectResult>((await usersCtrl.Lookup(null, "collaborator", null, CancellationToken.None)).Result);

        // 2. FoldersController
        var foldersCtrl = new FoldersController(folderSvc) { ControllerContext = Ctx(linActor) };
        var folderObj = Assert.IsType<ObjectResult>((await foldersCtrl.Create(new CreateFolderRequest("夹1", null), CancellationToken.None)).Result);
        var folderDto = Assert.IsType<FolderDto>(folderObj.Value);
        Assert.IsType<OkObjectResult>((await foldersCtrl.List(CancellationToken.None)).Result);
        Assert.IsType<OkObjectResult>((await foldersCtrl.Update(folderDto.Id, new UpdateFolderRequest("夹1改", null), CancellationToken.None)).Result);

        // 3. DiagramsController (含 Import 的 null/空文件/超5MB/成功分支)
        var diagramsCtrl = new DiagramsController(diagramSvc) { ControllerContext = Ctx(linActor) };
        await Assert.ThrowsAsync<AppException>(() => diagramsCtrl.Import(null, null, null, CancellationToken.None));
        var emptyFile = new FormFile(Stream.Null, 0, 0, "file", "empty.drawio");
        await Assert.ThrowsAsync<AppException>(() => diagramsCtrl.Import(emptyFile, null, null, CancellationToken.None));
        var hugeFile = new FormFile(Stream.Null, 0, DomainLimits.MaxXmlBytes + 1, "file", "big.drawio");
        await Assert.ThrowsAsync<AppException>(() => diagramsCtrl.Import(hugeFile, null, null, CancellationToken.None));

        var validBytes = Encoding.UTF8.GetBytes("<mxfile/>");
        var validFile = new FormFile(new MemoryStream(validBytes), 0, validBytes.Length, "file", "ok.drawio");
        var imported = Assert.IsType<CreatedAtActionResult>((await diagramsCtrl.Import(validFile, folderDto.Id, null, CancellationToken.None)).Result);
        var importedDto = Assert.IsType<DiagramDetailDto>(imported.Value);

        var created = Assert.IsType<CreatedAtActionResult>((await diagramsCtrl.Create(new CreateDiagramRequest("新建", null, null), CancellationToken.None)).Result);
        var createdDto = Assert.IsType<DiagramDetailDto>(created.Value);
        Assert.IsType<OkObjectResult>((await diagramsCtrl.List(ct: CancellationToken.None)).Result);
        Assert.IsType<OkObjectResult>((await diagramsCtrl.GetDetail(importedDto.Id, CancellationToken.None)).Result);
        Assert.IsType<OkObjectResult>((await diagramsCtrl.SaveContent(createdDto.Id, new SaveDiagramContentRequest(0, false, "<mxfile>1</mxfile>", null, null), CancellationToken.None)).Result);
        Assert.IsType<OkObjectResult>((await diagramsCtrl.SaveContent(createdDto.Id, new SaveDiagramContentRequest(1, false, "<mxfile>2</mxfile>", null, null), CancellationToken.None)).Result);
        Assert.IsType<OkObjectResult>((await diagramsCtrl.Rename(createdDto.Id, new RenameDiagramRequest("改名"), CancellationToken.None)).Result);
        Assert.IsType<OkObjectResult>((await diagramsCtrl.MoveFolder(createdDto.Id, new MoveDiagramFolderRequest(folderDto.Id), CancellationToken.None)).Result);
        Assert.IsType<CreatedAtActionResult>((await diagramsCtrl.Copy(createdDto.Id, null, CancellationToken.None)).Result);
        Assert.IsType<FileContentResult>(await diagramsCtrl.Export(createdDto.Id, CancellationToken.None));

        // 4. DiagramVersionsController
        var versionsCtrl = new DiagramVersionsController(versionSvc) { ControllerContext = Ctx(linActor) };
        Assert.IsType<OkObjectResult>((await versionsCtrl.List(createdDto.Id, CancellationToken.None)).Result);
        Assert.IsType<OkObjectResult>((await versionsCtrl.GetDetail(createdDto.Id, 1, CancellationToken.None)).Result);
        Assert.IsType<OkObjectResult>((await versionsCtrl.Rollback(createdDto.Id, 1, null, CancellationToken.None)).Result);

        // 5. DiagramSharesController & SharesController (核对防缓存响应头)
        var dSharesCtrl = new DiagramSharesController(shareSvc) { ControllerContext = Ctx(linActor) };
        var linkRes = Assert.IsType<ObjectResult>((await dSharesCtrl.CreateLink(createdDto.Id, new CreateShareLinkRequest(ShareModes.Latest, null, null), CancellationToken.None)).Result);
        var linkDto = Assert.IsType<ShareLinkDto>(linkRes.Value);
        Assert.IsType<OkObjectResult>((await dSharesCtrl.ListLinks(createdDto.Id, CancellationToken.None)).Result);

        var sharesCtrl = new SharesController(shareSvc) { ControllerContext = Ctx(null) };
        Assert.IsType<OkObjectResult>((await sharesCtrl.GetByToken(linkDto.Token, CancellationToken.None)).Result);
        Assert.Contains("no-store", sharesCtrl.Response.Headers.CacheControl.ToString());
        Assert.Equal("no-cache", sharesCtrl.Response.Headers.Pragma.ToString());
        Assert.Equal("0", sharesCtrl.Response.Headers.Expires.ToString());

        // 已登录普通用户与管理员携带有效凭据请求访客分享接口时必须拒绝（403 PERMISSION_DENIED），且不计数
        sharesCtrl.ControllerContext = Ctx(linActor);
        var userShareEx = await Assert.ThrowsAsync<AppException>(() => sharesCtrl.GetByToken(linkDto.Token, CancellationToken.None));
        Assert.Equal(403, userShareEx.StatusCode);
        Assert.Equal(ErrorCodes.PermissionDenied, userShareEx.Code);

        sharesCtrl.ControllerContext = Ctx(adminActor);
        var adminShareEx = await Assert.ThrowsAsync<AppException>(() => sharesCtrl.GetByToken(linkDto.Token, CancellationToken.None));
        Assert.Equal(403, adminShareEx.StatusCode);
        Assert.Equal(ErrorCodes.PermissionDenied, adminShareEx.Code);

        env.Db.ChangeTracker.Clear();
        var persistedLink = env.Db.ShareLinks.First(l => l.Id == linkDto.Id);
        Assert.Equal(1, persistedLink.VisitCount);

        Assert.IsType<NoContentResult>(await dSharesCtrl.RevokeLink(createdDto.Id, linkDto.Id, CancellationToken.None));
        Assert.IsType<ObjectResult>((await dSharesCtrl.AddCollaborator(createdDto.Id, new AddCollaboratorRequest(chen.Id, "edit"), CancellationToken.None)).Result);
        Assert.IsType<OkObjectResult>((await dSharesCtrl.ListCollaborators(createdDto.Id, CancellationToken.None)).Result);
        Assert.IsType<OkObjectResult>((await dSharesCtrl.UpdateCollaborator(createdDto.Id, chen.Id, new UpdateCollaboratorRequest("view"), CancellationToken.None)).Result);
        Assert.IsType<NoContentResult>(await dSharesCtrl.RemoveCollaborator(createdDto.Id, chen.Id, CancellationToken.None));
        Assert.IsType<OkObjectResult>((await dSharesCtrl.Transfer(importedDto.Id, new TransferOwnershipRequest(chen.Id), CancellationToken.None)).Result);

        // 6. RecycleBinController & FoldersController.Delete
        Assert.IsType<NoContentResult>(await diagramsCtrl.MoveToRecycleBin(createdDto.Id, CancellationToken.None));
        var recycleCtrl = new RecycleBinController(versionSvc) { ControllerContext = Ctx(linActor) };
        Assert.IsType<OkObjectResult>((await recycleCtrl.List(ct: CancellationToken.None)).Result);
        var recycleHit = Assert.IsType<OkObjectResult>((await recycleCtrl.List(keyword: "改名", ct: CancellationToken.None)).Result);
        Assert.Single(Assert.IsType<PagedResult<RecycledDiagramDto>>(recycleHit.Value).Items);
        var recycleMiss = Assert.IsType<OkObjectResult>((await recycleCtrl.List(keyword: "不存在标题", ct: CancellationToken.None)).Result);
        Assert.Empty(Assert.IsType<PagedResult<RecycledDiagramDto>>(recycleMiss.Value).Items);
        Assert.IsType<OkObjectResult>((await recycleCtrl.Restore(createdDto.Id, CancellationToken.None)).Result);
        Assert.IsType<NoContentResult>(await diagramsCtrl.MoveToRecycleBin(createdDto.Id, CancellationToken.None));
        Assert.IsType<NoContentResult>(await recycleCtrl.Purge(createdDto.Id, new PurgeDiagramRequest("彻底删除"), CancellationToken.None));
        Assert.IsType<NoContentResult>(await foldersCtrl.Delete(folderDto.Id, CancellationToken.None));

        // 7. Admin 四个控制器
        var adminUsersCtrl = new AdminUsersController(adminSvc) { ControllerContext = Ctx(adminActor) };
        var createdUserObj = Assert.IsType<ObjectResult>((await adminUsersCtrl.Create(new AdminCreateUserRequest("newu", "新用户", "Pass1234!", null), CancellationToken.None)).Result);
        var createdUser = Assert.IsType<AdminUserDto>(createdUserObj.Value);
        Assert.IsType<OkObjectResult>((await adminUsersCtrl.List(ct: CancellationToken.None)).Result);
        Assert.IsType<OkObjectResult>((await adminUsersCtrl.UpdateStatus(createdUser.Id, new AdminUpdateUserStatusRequest(false), CancellationToken.None)).Result);
        Assert.IsType<NoContentResult>(await adminUsersCtrl.ResetPassword(createdUser.Id, new AdminResetPasswordRequest("Reset1234!"), CancellationToken.None));
        Assert.IsType<OkObjectResult>((await adminUsersCtrl.AssignRoles(createdUser.Id, new AdminAssignRolesRequest([RoleCodes.User, RoleCodes.Admin]), CancellationToken.None)).Result);

        var adminRolesCtrl = new AdminRolesController(adminSvc) { ControllerContext = Ctx(adminActor) };
        Assert.IsType<OkObjectResult>((await adminRolesCtrl.GetMatrix(CancellationToken.None)).Result);
        Assert.IsType<OkObjectResult>((await adminRolesCtrl.UpdatePermissions(RoleCodes.Guest, new AdminUpdateRolePermissionsRequest([PermissionCodes.DiagramViewShared]), CancellationToken.None)).Result);

        var adminDiagramsCtrl = new AdminDiagramsController(adminSvc) { ControllerContext = Ctx(adminActor) };
        Assert.IsType<OkObjectResult>((await adminDiagramsCtrl.ListMetadata(ct: CancellationToken.None)).Result);

        var adminLogsCtrl = new AdminAuditLogsController(adminSvc) { ControllerContext = Ctx(adminActor) };
        Assert.IsType<OkObjectResult>((await adminLogsCtrl.ListLogs(ct: CancellationToken.None)).Result);
    }
}
