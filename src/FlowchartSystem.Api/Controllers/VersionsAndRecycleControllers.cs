using FlowchartSystem.Api.Authorization;
using FlowchartSystem.Application.Common;
using FlowchartSystem.Application.DTOs;
using FlowchartSystem.Application.Services;
using FlowchartSystem.Domain.Constants;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FlowchartSystem.Api.Controllers;

[Authorize]
[Route("api/v1/diagrams/{diagramId:guid}/versions")]
public sealed class DiagramVersionsController : ApiControllerBase
{
    private readonly VersionAndRecycleAppService _versionService;

    public DiagramVersionsController(VersionAndRecycleAppService versionService)
    {
        _versionService = versionService;
    }

    [RequirePermission(PermissionCodes.DiagramEditOwn, PermissionCodes.DiagramEditShared)]
    [HttpGet]
    public async Task<ActionResult<DiagramVersionListResponse>> List(Guid diagramId, CancellationToken ct) =>
        Ok(await _versionService.ListVersionsAsync(CurrentActor, diagramId, ct));

    [RequirePermission(PermissionCodes.DiagramEditOwn, PermissionCodes.DiagramEditShared)]
    [HttpGet("{versionNumber:int}")]
    public async Task<ActionResult<DiagramVersionDetailDto>> GetDetail(
        Guid diagramId,
        int versionNumber,
        CancellationToken ct) =>
        Ok(await _versionService.GetVersionDetailAsync(CurrentActor, diagramId, versionNumber, ct));

    [RequirePermission(PermissionCodes.DiagramEditOwn, PermissionCodes.DiagramEditShared)]
    [HttpPost("{versionNumber:int}/rollback")]
    public async Task<ActionResult<RollbackVersionResponse>> Rollback(
        Guid diagramId,
        int versionNumber,
        [FromBody] RollbackVersionRequest? request,
        CancellationToken ct) =>
        Ok(await _versionService.RollbackAsync(CurrentActor, diagramId, versionNumber, request, ct));
}

[Authorize]
[Route("api/v1/recycle-bin/diagrams")]
public sealed class RecycleBinController : ApiControllerBase
{
    private readonly VersionAndRecycleAppService _recycleService;

    public RecycleBinController(VersionAndRecycleAppService recycleService)
    {
        _recycleService = recycleService;
    }

    [HttpGet]
    public async Task<ActionResult<PagedResult<RecycledDiagramDto>>> List(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 8,
        [FromQuery] string? keyword = null,
        CancellationToken ct = default) =>
        Ok(await _recycleService.ListRecycleBinAsync(CurrentActor, page, pageSize, keyword, ct));

    [RequirePermission(PermissionCodes.DiagramRestore)]
    [HttpPost("{diagramId:guid}/restore")]
    public async Task<ActionResult<DiagramSummaryDto>> Restore(Guid diagramId, CancellationToken ct) =>
        Ok(await _recycleService.RestoreDiagramAsync(CurrentActor, diagramId, ct));

    [RequirePermission(PermissionCodes.DiagramDeleteOwn)]
    [HttpDelete("{diagramId:guid}")]
    public async Task<IActionResult> Purge(
        Guid diagramId,
        [FromBody] PurgeDiagramRequest? request,
        CancellationToken ct)
    {
        await _recycleService.PurgeDiagramAsync(CurrentActor, diagramId, request, ct);
        return NoContent();
    }
}
