using FlowchartSystem.Application.Abstractions;
using FlowchartSystem.Application.Common;
using FlowchartSystem.Application.DTOs;
using FlowchartSystem.Application.Services;
using FlowchartSystem.Api.Authorization;
using FlowchartSystem.Domain.Constants;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FlowchartSystem.Api.Controllers;

[ApiController]
public abstract class ApiControllerBase : ControllerBase
{
    protected AuthenticatedUserContext CurrentActor =>
        HttpContext.Items[nameof(AuthenticatedUserContext)] as AuthenticatedUserContext
        ?? throw AppException.Unauthorized();
}

[Route("api/v1/auth")]
public sealed class AuthController : ApiControllerBase
{
    private readonly AuthAndUserAppService _authService;

    public AuthController(AuthAndUserAppService authService)
    {
        _authService = authService;
    }

    [AllowAnonymous]
    [HttpPost("login")]
    public async Task<ActionResult<LoginResponse>> Login([FromBody] LoginRequest request, CancellationToken ct)
    {
        var result = await _authService.LoginAsync(request, ct);
        return Ok(result);
    }

    [Authorize]
    [HttpPost("logout")]
    public async Task<IActionResult> Logout(CancellationToken ct)
    {
        await _authService.LogoutAsync(CurrentActor, ct);
        return NoContent();
    }
}

[Authorize]
[Route("api/v1/users")]
public sealed class UsersController : ApiControllerBase
{
    private readonly AuthAndUserAppService _userService;

    public UsersController(AuthAndUserAppService userService)
    {
        _userService = userService;
    }

    [HttpGet("me")]
    public async Task<ActionResult<CurrentUserDto>> GetMe(CancellationToken ct) =>
        Ok(await _userService.GetCurrentUserAsync(CurrentActor, ct));

    [HttpPut("me/password")]
    public async Task<ActionResult<TokenRefreshResponse>> ChangePassword(
        [FromBody] ChangePasswordRequest request,
        CancellationToken ct) =>
        Ok(await _userService.ChangePasswordAsync(CurrentActor, request, ct));

    [HttpPatch("me/preferences")]
    public async Task<ActionResult<UserPreferencesDto>> UpdatePreferences(
        [FromBody] UpdatePreferencesRequest request,
        CancellationToken ct) =>
        Ok(await _userService.UpdatePreferencesAsync(CurrentActor, request, ct));

    [RequirePermission(PermissionCodes.DiagramShare, PermissionCodes.DiagramTransfer)]
    [HttpGet("lookup")]
    public async Task<ActionResult<ItemsResponse<UserLookupItemDto>>> Lookup(
        [FromQuery] string? keyword,
        [FromQuery] string? purpose,
        [FromQuery] Guid? excludeDiagramId,
        CancellationToken ct) =>
        Ok(await _userService.LookupUsersAsync(CurrentActor, keyword, purpose, excludeDiagramId, ct));
}
