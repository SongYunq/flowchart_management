using FlowchartSystem.Api.Authorization;
using FlowchartSystem.Application.Abstractions;
using FlowchartSystem.Application.Common;
using FlowchartSystem.Application.DTOs;
using FlowchartSystem.Application.Services;
using FlowchartSystem.Domain.Constants;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FlowchartSystem.Api.Controllers;

[Authorize]
[Route("api/v1/diagrams/{diagramId:guid}")]
public sealed class DiagramSharesController : ApiControllerBase
{
    private readonly ShareAppService _shareService;

    public DiagramSharesController(ShareAppService shareService)
    {
        _shareService = shareService;
    }

    [RequirePermission(PermissionCodes.DiagramShare)]
    [HttpGet("share-links")]
    public async Task<ActionResult<ItemsResponse<ShareLinkDto>>> ListLinks(Guid diagramId, CancellationToken ct) =>
        Ok(await _shareService.ListShareLinksAsync(CurrentActor, diagramId, ct));

    [RequirePermission(PermissionCodes.DiagramShare)]
    [HttpPost("share-links")]
    public async Task<ActionResult<ShareLinkDto>> CreateLink(
        Guid diagramId,
        [FromBody] CreateShareLinkRequest request,
        CancellationToken ct)
    {
        var created = await _shareService.CreateShareLinkAsync(CurrentActor, diagramId, request, ct);
        return StatusCode(StatusCodes.Status201Created, created);
    }

    [RequirePermission(PermissionCodes.DiagramShare)]
    [HttpDelete("share-links/{linkId:guid}")]
    public async Task<IActionResult> RevokeLink(Guid diagramId, Guid linkId, CancellationToken ct)
    {
        await _shareService.RevokeShareLinkAsync(CurrentActor, diagramId, linkId, ct);
        return NoContent();
    }

    [RequirePermission(PermissionCodes.DiagramShare)]
    [HttpGet("collaborators")]
    public async Task<ActionResult<ItemsResponse<CollaboratorDto>>> ListCollaborators(
        Guid diagramId,
        CancellationToken ct) =>
        Ok(await _shareService.ListCollaboratorsAsync(CurrentActor, diagramId, ct));

    [RequirePermission(PermissionCodes.DiagramShare)]
    [HttpPost("collaborators")]
    public async Task<ActionResult<CollaboratorDto>> AddCollaborator(
        Guid diagramId,
        [FromBody] AddCollaboratorRequest request,
        CancellationToken ct)
    {
        var created = await _shareService.AddCollaboratorAsync(CurrentActor, diagramId, request, ct);
        return StatusCode(StatusCodes.Status201Created, created);
    }

    [RequirePermission(PermissionCodes.DiagramShare)]
    [HttpPatch("collaborators/{userId:guid}")]
    public async Task<ActionResult<CollaboratorDto>> UpdateCollaborator(
        Guid diagramId,
        Guid userId,
        [FromBody] UpdateCollaboratorRequest request,
        CancellationToken ct) =>
        Ok(await _shareService.UpdateCollaboratorAsync(CurrentActor, diagramId, userId, request, ct));

    [RequirePermission(PermissionCodes.DiagramShare)]
    [HttpDelete("collaborators/{userId:guid}")]
    public async Task<IActionResult> RemoveCollaborator(Guid diagramId, Guid userId, CancellationToken ct)
    {
        await _shareService.RemoveCollaboratorAsync(CurrentActor, diagramId, userId, ct);
        return NoContent();
    }

    [RequirePermission(PermissionCodes.DiagramTransfer)]
    [HttpPost("transfer")]
    public async Task<ActionResult<TransferOwnershipResponse>> Transfer(
        Guid diagramId,
        [FromBody] TransferOwnershipRequest request,
        CancellationToken ct) =>
        Ok(await _shareService.TransferOwnershipAsync(CurrentActor, diagramId, request, ct));
}

[Route("api/v1/shares")]
public sealed class SharesController : ApiControllerBase
{
    private readonly ShareAppService _shareService;

    public SharesController(ShareAppService shareService)
    {
        _shareService = shareService;
    }

    /// <summary>
    /// E2, R3, T7：全系统唯一的匿名只读图数据读取端点。
    /// 拒绝携带有效登录凭据的请求，强制下发 no-store 防缓存响应头，并由 ShareAppService 执行五步严格令牌核验。
    /// </summary>
    [AllowAnonymous]
    [HttpGet("{token}")]
    public async Task<ActionResult<SharedDiagramViewDto>> GetByToken(string token, CancellationToken ct)
    {
        Response.Headers.CacheControl = "no-store, no-cache, must-revalidate";
        Response.Headers.Pragma = "no-cache";
        Response.Headers.Expires = "0";

        if (HttpContext.Items[nameof(AuthenticatedUserContext)] is AuthenticatedUserContext ||
            User.Identity?.IsAuthenticated == true)
        {
            throw AppException.Forbidden(
                "当前已登录账号不能通过访客分享链接访问，请退出登录或使用未登录的独立浏览器窗口查看。",
                ErrorCodes.PermissionDenied);
        }

        var view = await _shareService.GetSharedDiagramByTokenAsync(token, ct);
        return Ok(view);
    }
}
