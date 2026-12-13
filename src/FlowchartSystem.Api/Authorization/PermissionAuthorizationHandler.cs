using FlowchartSystem.Application.Abstractions;
using Microsoft.AspNetCore.Authorization;

namespace FlowchartSystem.Api.Authorization;

/// <summary>
/// T6 第一道安全校验处理器：核验当前认证账号持有的角色集合中是否开启了目标权限点。
/// </summary>
public sealed class PermissionAuthorizationHandler : AuthorizationHandler<RequirePermissionAttribute>
{
    private readonly IHttpContextAccessor _httpContextAccessor;

    public PermissionAuthorizationHandler(IHttpContextAccessor httpContextAccessor)
    {
        _httpContextAccessor = httpContextAccessor;
    }

    protected override Task HandleRequirementAsync(
        AuthorizationHandlerContext context,
        RequirePermissionAttribute requirement)
    {
        var httpContext = _httpContextAccessor.HttpContext;
        if (httpContext?.Items[nameof(AuthenticatedUserContext)] is not AuthenticatedUserContext actor || !actor.IsActive)
        {
            return Task.CompletedTask;
        }

        if (requirement.AnyOfPermissions.Count == 0 ||
            requirement.AnyOfPermissions.Any(actor.HasPermission))
        {
            context.Succeed(requirement);
        }

        return Task.CompletedTask;
    }
}
