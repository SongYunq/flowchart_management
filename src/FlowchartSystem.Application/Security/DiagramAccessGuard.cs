using FlowchartSystem.Application.Abstractions;
using FlowchartSystem.Application.Common;
using FlowchartSystem.Application.DTOs;
using FlowchartSystem.Domain.Constants;
using FlowchartSystem.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FlowchartSystem.Application.Security;

/// <summary>
/// T6 第二道安全校验（方法体内资源归属、协作者级别与管理员内容隔离守卫）。
/// 严格依赖元数据层判定，绝不解析图形 XML（R10）。
/// </summary>
public class DiagramAccessGuard
{
    private readonly IAppDbContext _db;
    private readonly IClock _clock;

    public DiagramAccessGuard(IAppDbContext db, IClock clock)
    {
        _db = db;
        _clock = clock;
    }

    /// <summary>
    /// 计算账号对活跃流程图的访问级别："owner" | "edit" | "view" | null。
    /// 管理员账号不可借助任何途径读取他人拥有的图形内容（2.1 / N1）。
    /// </summary>
    public async Task<string?> ResolveActiveAccessAsync(
        AuthenticatedUserContext actor,
        Diagram diagram,
        CancellationToken ct = default)
    {
        if (!actor.IsActive || diagram.DeletedAt.HasValue)
        {
            return null;
        }

        if (diagram.OwnerId == actor.UserId)
        {
            return "owner";
        }

        // 管理员内容隔离红线（N1）：持有 Admin 角色的账号严禁访问非本人拥有的图形内容
        if (actor.IsAdmin)
        {
            return null;
        }

        var collab = await _db.DiagramCollaborators
            .AsNoTracking()
            .FirstOrDefaultAsync(c => c.DiagramId == diagram.Id && c.UserId == actor.UserId, ct);

        return collab?.Access;
    }

    /// <summary>
    /// 校验读取/打开活跃图（B2）：所有者，或非管理员的 view/edit 协作者。
    /// </summary>
    public async Task<(Diagram Diagram, string AccessLevel)> EnsureCanReadActiveAsync(
        AuthenticatedUserContext actor,
        Guid diagramId,
        CancellationToken ct = default)
    {
        var diagram = await _db.Diagrams
            .Include(d => d.Owner)
            .Include(d => d.Folder)
            .FirstOrDefaultAsync(d => d.Id == diagramId, ct);

        if (diagram is null || diagram.DeletedAt.HasValue)
        {
            throw AppException.NotFound("目标流程图不存在或已移入回收站。");
        }

        var access = await ResolveActiveAccessAsync(actor, diagram, ct);
        if (access is null)
        {
            throw AppException.Forbidden("当前账号无权访问该流程图的绘制内容。", ErrorCodes.ResourceAccessDenied);
        }

        return (diagram, access);
    }

    /// <summary>
    /// 校验编辑级操作（B3 保存、D2 版本预览与回滚、F1 导出、B5 复制源图）：
    /// - 所有者且当前启用 diagram.edit_own；
    /// - 或非管理员的 edit 协作者且当前启用 diagram.edit_shared。
    /// </summary>
    public async Task<(Diagram Diagram, string AccessLevel)> EnsureCanEditActiveAsync(
        AuthenticatedUserContext actor,
        Guid diagramId,
        CancellationToken ct = default)
    {
        var (diagram, access) = await EnsureCanReadActiveAsync(actor, diagramId, ct);
        EnsureEditPermissionForAccess(actor, access);
        return (diagram, access);
    }

    public void EnsureEditPermissionForAccess(AuthenticatedUserContext actor, string? access)
    {
        if (access == "owner")
        {
            if (!actor.HasPermission(PermissionCodes.DiagramEditOwn))
            {
                throw AppException.Forbidden("当前角色未启用编辑本人流程图的权限。", ErrorCodes.PermissionDenied);
            }
            return;
        }

        if (access == CollaboratorAccessLevels.Edit && !actor.IsAdmin)
        {
            if (!actor.HasPermission(PermissionCodes.DiagramEditShared))
            {
                throw AppException.Forbidden("当前角色未启用编辑协作流程图的权限。", ErrorCodes.PermissionDenied);
            }
            return;
        }

        throw AppException.Forbidden("仅流程图所有者或具有编辑权限的协作者可执行此操作。", ErrorCodes.ResourceAccessDenied);
    }

    /// <summary>
    /// 校验活跃图的所有者专属操作（B4 重命名、C2 移动、B6 移入回收站、E1-E5 分享协作与转交）。
    /// </summary>
    public async Task<Diagram> EnsureActiveOwnerAsync(
        AuthenticatedUserContext actor,
        Guid diagramId,
        string requiredPermission,
        CancellationToken ct = default)
    {
        if (!actor.HasPermission(requiredPermission))
        {
            throw AppException.Forbidden("当前账号角色未启用所需的功能权限。", ErrorCodes.PermissionDenied);
        }

        var diagram = await _db.Diagrams
            .Include(d => d.Owner)
            .Include(d => d.Folder)
            .FirstOrDefaultAsync(d => d.Id == diagramId, ct);

        if (diagram is null || diagram.DeletedAt.HasValue)
        {
            throw AppException.NotFound("目标流程图不存在或已移入回收站。");
        }

        if (diagram.OwnerId != actor.UserId)
        {
            throw AppException.Forbidden("仅流程图唯一所有者可执行此操作。", ErrorCodes.ResourceAccessDenied);
        }

        return diagram;
    }

    /// <summary>
    /// 校验回收站内本人图操作（D3 还原、彻底删除），须处于 30 天保留期内。
    /// </summary>
    public async Task<Diagram> EnsureRecycledOwnerAsync(
        AuthenticatedUserContext actor,
        Guid diagramId,
        string requiredPermission,
        CancellationToken ct = default)
    {
        if (!actor.HasPermission(requiredPermission))
        {
            throw AppException.Forbidden("当前账号角色未启用所需的功能权限。", ErrorCodes.PermissionDenied);
        }

        var now = _clock.UtcNow;
        var diagram = await _db.Diagrams
            .Include(d => d.Owner)
            .Include(d => d.Folder)
            .FirstOrDefaultAsync(d => d.Id == diagramId, ct);

        if (diagram is null || !diagram.DeletedAt.HasValue || diagram.IsExpiredInRecycleBin(now))
        {
            throw AppException.NotFound("回收站中未找到该流程图，可能已还原或超过 30 天自动清理。");
        }

        if (diagram.OwnerId != actor.UserId)
        {
            throw AppException.Forbidden("不能操作他人回收站中的流程图。", ErrorCodes.ResourceAccessDenied);
        }

        return diagram;
    }

    public static DiagramCapabilitiesDto BuildCapabilities(AuthenticatedUserContext actor, string accessLevel, int currentVersion)
    {
        var isOwner = accessLevel == "owner";
        var canEdit = (isOwner && actor.HasPermission(PermissionCodes.DiagramEditOwn))
                      || (accessLevel == CollaboratorAccessLevels.Edit && !actor.IsAdmin && actor.HasPermission(PermissionCodes.DiagramEditShared));
        var hasSavedVersion = currentVersion >= 1;

        return new DiagramCapabilitiesDto(
            CanEdit: canEdit,
            CanSave: canEdit,
            CanCopy: canEdit && actor.HasPermission(PermissionCodes.DiagramCreate),
            CanExport: canEdit && hasSavedVersion,
            CanViewVersions: canEdit,
            CanManageShare: isOwner && actor.HasPermission(PermissionCodes.DiagramShare),
            CanTransfer: isOwner && actor.HasPermission(PermissionCodes.DiagramTransfer),
            CanDelete: isOwner && actor.HasPermission(PermissionCodes.DiagramDeleteOwn));
    }
}
