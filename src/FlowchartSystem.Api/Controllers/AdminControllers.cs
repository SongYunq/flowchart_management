using FlowchartSystem.Api.Authorization;
using FlowchartSystem.Application.Common;
using FlowchartSystem.Application.DTOs;
using FlowchartSystem.Application.Services;
using FlowchartSystem.Domain.Constants;
using Microsoft.AspNetCore.Mvc;

namespace FlowchartSystem.Api.Controllers;

[RequirePermission(PermissionCodes.AdminUserManage)]
[Route("api/v1/admin/users")]
public sealed class AdminUsersController : ApiControllerBase
{
    private readonly AdminAppService _adminService;

    public AdminUsersController(AdminAppService adminService)
    {
        _adminService = adminService;
    }

    [HttpGet]
    public async Task<ActionResult<AdminUsersPagedResponse>> List(
        [FromQuery] string? keyword = null,
        [FromQuery] string? status = null,
        [FromQuery] string? role = null,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 8,
        CancellationToken ct = default) =>
        Ok(await _adminService.ListUsersAsync(keyword, status, role, page, pageSize, ct));

    [HttpPost]
    public async Task<ActionResult<AdminUserDto>> Create(
        [FromBody] AdminCreateUserRequest request,
        CancellationToken ct)
    {
        var created = await _adminService.CreateUserAsync(CurrentActor, request, ct);
        return StatusCode(StatusCodes.Status201Created, created);
    }

    [HttpPatch("{userId:guid}/status")]
    public async Task<ActionResult<AdminUserDto>> UpdateStatus(
        Guid userId,
        [FromBody] AdminUpdateUserStatusRequest request,
        CancellationToken ct) =>
        Ok(await _adminService.UpdateUserStatusAsync(CurrentActor, userId, request, ct));

    [HttpPut("{userId:guid}/password")]
    public async Task<IActionResult> ResetPassword(
        Guid userId,
        [FromBody] AdminResetPasswordRequest request,
        CancellationToken ct)
    {
        await _adminService.ResetUserPasswordAsync(CurrentActor, userId, request, ct);
        return NoContent();
    }

    [HttpPut("{userId:guid}/roles")]
    public async Task<ActionResult<AdminUserDto>> AssignRoles(
        Guid userId,
        [FromBody] AdminAssignRolesRequest request,
        CancellationToken ct) =>
        Ok(await _adminService.AssignUserRolesAsync(CurrentActor, userId, request, ct));
}

[RequirePermission(PermissionCodes.AdminUserManage)]
[Route("api/v1/admin/roles")]
public sealed class AdminRolesController : ApiControllerBase
{
    private readonly AdminAppService _adminService;

    public AdminRolesController(AdminAppService adminService)
    {
        _adminService = adminService;
    }

    [HttpGet]
    public async Task<ActionResult<AdminRolesMatrixResponse>> GetMatrix(CancellationToken ct) =>
        Ok(await _adminService.GetRolesMatrixAsync(ct));

    [HttpPut("{roleCode}/permissions")]
    public async Task<ActionResult<AdminUpdateRolePermissionsResponse>> UpdatePermissions(
        string roleCode,
        [FromBody] AdminUpdateRolePermissionsRequest request,
        CancellationToken ct) =>
        Ok(await _adminService.UpdateRolePermissionsAsync(CurrentActor, roleCode, request, ct));
}

[RequirePermission(PermissionCodes.AdminMetadataView)]
[Route("api/v1/admin/diagrams")]
public sealed class AdminDiagramsController : ApiControllerBase
{
    private readonly AdminAppService _adminService;

    public AdminDiagramsController(AdminAppService adminService)
    {
        _adminService = adminService;
    }

    [HttpGet]
    public async Task<ActionResult<PagedResult<AdminDiagramMetadataDto>>> ListMetadata(
        [FromQuery] string? keyword = null,
        [FromQuery] string? status = null,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 8,
        CancellationToken ct = default) =>
        Ok(await _adminService.ListDiagramMetadataAsync(keyword, status, page, pageSize, ct));
}

[RequirePermission(PermissionCodes.AdminLogView)]
[Route("api/v1/admin/audit-logs")]
public sealed class AdminAuditLogsController : ApiControllerBase
{
    private readonly AdminAppService _adminService;

    public AdminAuditLogsController(AdminAppService adminService)
    {
        _adminService = adminService;
    }

    [HttpGet]
    public async Task<ActionResult<PagedResult<AdminAuditLogDto>>> ListLogs(
        [FromQuery(Name = "operator")] string? operatorKeyword = null,
        [FromQuery(Name = "target")] string? targetKeyword = null,
        [FromQuery(Name = "action")] string? actionFilter = null,
        [FromQuery(Name = "from")] string? fromDate = null,
        [FromQuery(Name = "to")] string? toDate = null,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 8,
        CancellationToken ct = default) =>
        Ok(await _adminService.ListAuditLogsAsync(
            operatorKeyword,
            targetKeyword,
            actionFilter,
            fromDate,
            toDate,
            page,
            pageSize,
            ct));
}
