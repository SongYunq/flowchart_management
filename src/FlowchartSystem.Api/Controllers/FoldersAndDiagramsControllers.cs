using FlowchartSystem.Api.Authorization;
using FlowchartSystem.Application.Common;
using FlowchartSystem.Application.DTOs;
using FlowchartSystem.Application.Services;
using FlowchartSystem.Domain.Constants;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FlowchartSystem.Api.Controllers;

[Authorize]
[Route("api/v1/folders")]
public sealed class FoldersController : ApiControllerBase
{
    private readonly FolderAppService _folderService;

    public FoldersController(FolderAppService folderService)
    {
        _folderService = folderService;
    }

    [HttpGet]
    public async Task<ActionResult<ItemsResponse<FolderDto>>> List(CancellationToken ct) =>
        Ok(await _folderService.ListMyFoldersAsync(CurrentActor, ct));

    [HttpPost]
    public async Task<ActionResult<FolderDto>> Create([FromBody] CreateFolderRequest request, CancellationToken ct)
    {
        var created = await _folderService.CreateFolderAsync(CurrentActor, request, ct);
        return StatusCode(StatusCodes.Status201Created, created);
    }

    [HttpPatch("{folderId:guid}")]
    public async Task<ActionResult<FolderDto>> Update(
        Guid folderId,
        [FromBody] UpdateFolderRequest request,
        CancellationToken ct) =>
        Ok(await _folderService.UpdateFolderAsync(CurrentActor, folderId, request, ct));

    [HttpDelete("{folderId:guid}")]
    public async Task<IActionResult> Delete(Guid folderId, CancellationToken ct)
    {
        await _folderService.DeleteFolderAsync(CurrentActor, folderId, ct);
        return NoContent();
    }
}

[Authorize]
[Route("api/v1/diagrams")]
public sealed class DiagramsController : ApiControllerBase
{
    private readonly DiagramAppService _diagramService;

    public DiagramsController(DiagramAppService diagramService)
    {
        _diagramService = diagramService;
    }

    [HttpGet]
    public async Task<ActionResult<PagedResult<DiagramSummaryDto>>> List(
        [FromQuery] string scope = "owned",
        [FromQuery] string? keyword = null,
        [FromQuery] string? folderId = null,
        [FromQuery] string? createdFrom = null,
        [FromQuery] string? createdTo = null,
        [FromQuery] string sortBy = "updatedAt",
        [FromQuery] string? sortOrder = null,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 8,
        [FromQuery] bool includeThumbnails = true,
        CancellationToken ct = default)
    {
        var query = new DiagramListQuery(scope, keyword, folderId, createdFrom, createdTo, sortBy, sortOrder, page, pageSize, includeThumbnails);
        return Ok(await _diagramService.ListDiagramsAsync(CurrentActor, query, ct));
    }

    [RequirePermission(PermissionCodes.DiagramCreate)]
    [HttpPost]
    public async Task<ActionResult<DiagramDetailDto>> Create(
        [FromBody] CreateDiagramRequest request,
        CancellationToken ct)
    {
        var created = await _diagramService.CreateBlankDiagramAsync(CurrentActor, request, ct);
        return CreatedAtAction(nameof(GetDetail), new { diagramId = created.Id }, created);
    }

    [RequirePermission(PermissionCodes.DiagramCreate)]
    [RequestSizeLimit(12 * 1024 * 1024)]
    [RequestFormLimits(MultipartBodyLengthLimit = 12 * 1024 * 1024)]
    [HttpPost("import")]
    public async Task<ActionResult<DiagramDetailDto>> Import(
        [FromForm] IFormFile? file,
        [FromForm] Guid? folderId,
        [FromForm] string? title,
        CancellationToken ct)
    {
        if (file is null)
        {
            throw AppException.FieldError("file", "请选择要导入的 .drawio 文件。");
        }

        if (file.Length == 0)
        {
            throw AppException.FieldError("file", "导入的文件内容不能为空。");
        }

        if (file.Length > DomainLimits.MaxXmlBytes)
        {
            throw AppException.PayloadTooLarge("导入的 .drawio 文件大小不能超过 5 MB。");
        }

        using var ms = new MemoryStream((int)file.Length);
        await file.CopyToAsync(ms, ct);

        var created = await _diagramService.ImportDrawioAsync(
            CurrentActor,
            ms.ToArray(),
            file.FileName,
            folderId,
            customTitle: title,
            ct);

        return CreatedAtAction(nameof(GetDetail), new { diagramId = created.Id }, created);
    }

    [HttpGet("{diagramId:guid}")]
    public async Task<ActionResult<DiagramDetailDto>> GetDetail(Guid diagramId, CancellationToken ct) =>
        Ok(await _diagramService.GetDiagramDetailAsync(CurrentActor, diagramId, ct));

    [RequirePermission(PermissionCodes.DiagramEditOwn, PermissionCodes.DiagramEditShared)]
    [RequestSizeLimit(12 * 1024 * 1024)]
    [HttpPut("{diagramId:guid}/content")]
    public async Task<ActionResult<SaveDiagramContentResponse>> SaveContent(
        Guid diagramId,
        [FromBody] SaveDiagramContentRequest request,
        CancellationToken ct) =>
        Ok(await _diagramService.SaveContentAsync(CurrentActor, diagramId, request, ct));

    [RequirePermission(PermissionCodes.DiagramEditOwn)]
    [HttpPatch("{diagramId:guid}")]
    public async Task<ActionResult<DiagramSummaryDto>> Rename(
        Guid diagramId,
        [FromBody] RenameDiagramRequest request,
        CancellationToken ct) =>
        Ok(await _diagramService.RenameDiagramAsync(CurrentActor, diagramId, request, ct));

    [RequirePermission(PermissionCodes.DiagramEditOwn)]
    [HttpPut("{diagramId:guid}/folder")]
    public async Task<ActionResult<DiagramSummaryDto>> MoveFolder(
        Guid diagramId,
        [FromBody] MoveDiagramFolderRequest request,
        CancellationToken ct) =>
        Ok(await _diagramService.MoveDiagramFolderAsync(CurrentActor, diagramId, request, ct));

    [RequirePermission(PermissionCodes.DiagramCreate)]
    [RequirePermission(PermissionCodes.DiagramEditOwn, PermissionCodes.DiagramEditShared)]
    [HttpPost("{diagramId:guid}/copy")]
    public async Task<ActionResult<DiagramDetailDto>> Copy(
        Guid diagramId,
        [FromBody] CopyDiagramRequest? request,
        CancellationToken ct)
    {
        var copy = await _diagramService.CopyDiagramAsync(CurrentActor, diagramId, request, ct);
        return CreatedAtAction(nameof(GetDetail), new { diagramId = copy.Id }, copy);
    }

    [RequirePermission(PermissionCodes.DiagramEditOwn, PermissionCodes.DiagramEditShared)]
    [HttpGet("{diagramId:guid}/export")]
    public async Task<IActionResult> Export(Guid diagramId, CancellationToken ct)
    {
        var (fileName, rawBytes) = await _diagramService.ExportRawDrawioAsync(CurrentActor, diagramId, ct);
        return File(rawBytes, "application/xml; charset=utf-8", fileName);
    }

    [RequirePermission(PermissionCodes.DiagramDeleteOwn)]
    [HttpDelete("{diagramId:guid}")]
    public async Task<IActionResult> MoveToRecycleBin(Guid diagramId, CancellationToken ct)
    {
        await _diagramService.MoveToRecycleBinAsync(CurrentActor, diagramId, ct);
        return NoContent();
    }
}
