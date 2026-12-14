using Microsoft.AspNetCore.Authorization;

namespace FlowchartSystem.Api.Authorization;

/// <summary>
/// T6 第一道安全校验（端点级角色与权限点校验特性）。
/// 传入多个权限点时表示满足其中任一已启用权限点即可通过端点第一层校验；
/// 在同一动作上叠加多个 [RequirePermission] 特性时表示必须同时满足。
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true)]
public sealed class RequirePermissionAttribute : AuthorizeAttribute, IAuthorizationRequirement, IAuthorizationRequirementData
{
    public IReadOnlyList<string> AnyOfPermissions { get; }

    public RequirePermissionAttribute(params string[] anyOfPermissions)
    {
        AnyOfPermissions = anyOfPermissions;
    }

    public IEnumerable<IAuthorizationRequirement> GetRequirements()
    {
        yield return this;
    }
}
