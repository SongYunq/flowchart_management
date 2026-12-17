using FlowchartSystem.Application.Abstractions;
using FlowchartSystem.Application.Common;
using FlowchartSystem.Application.DTOs;
using FlowchartSystem.Application.Security;
using FlowchartSystem.Domain.Constants;
using FlowchartSystem.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FlowchartSystem.Application.Services;

public class ShareAppService
{
    private readonly IAppDbContext _db;
    private readonly DiagramAccessGuard _guard;
    private readonly ISessionTokenGenerator _tokenGenerator;
    private readonly IRolePermissionCache _rolePermissionCache;
    private readonly IClock _clock;

    public ShareAppService(
        IAppDbContext db,
        DiagramAccessGuard guard,
        ISessionTokenGenerator tokenGenerator,
        IRolePermissionCache rolePermissionCache,
        IClock clock)
    {
        _db = db;
        _guard = guard;
        _tokenGenerator = tokenGenerator;
        _rolePermissionCache = rolePermissionCache;
        _clock = clock;
    }

    public async Task<ItemsResponse<ShareLinkDto>> ListShareLinksAsync(
        AuthenticatedUserContext actor,
        Guid diagramId,
        CancellationToken ct = default)
    {
        var diagram = await _guard.EnsureActiveOwnerAsync(actor, diagramId, PermissionCodes.DiagramShare, ct);
        var now = _clock.UtcNow;

        var links = await _db.ShareLinks
            .AsNoTracking()
            .Where(l => l.DiagramId == diagram.Id && l.CreatedByOwnerId == actor.UserId)
            .OrderByDescending(l => l.CreatedAt)
            .ToListAsync(ct);

        var items = links
            .Select(l => ToShareLinkDto(l, now))
            .ToList();

        return new ItemsResponse<ShareLinkDto>(items);
    }

    public async Task<ShareLinkDto> CreateShareLinkAsync(
        AuthenticatedUserContext actor,
        Guid diagramId,
        CreateShareLinkRequest request,
        CancellationToken ct = default)
    {
        var diagram = await _guard.EnsureActiveOwnerAsync(actor, diagramId, PermissionCodes.DiagramShare, ct);

        if (diagram.CurrentVersion < 1)
        {
            throw AppException.BadRequest("该流程图尚未保存过任何版本，请先保存后再生成分享链接。", ErrorCodes.DiagramNotSaved);
        }

        var mode = (request.Mode ?? string.Empty).Trim().ToLowerInvariant();
        if (!ShareModes.IsValid(mode))
        {
            throw AppException.FieldError("mode", "不支持所选的分享查看方式。");
        }

        var now = _clock.UtcNow;
        if (request.ExpiresAt.HasValue && request.ExpiresAt.Value <= now)
        {
            throw AppException.FieldError("expiresAt", "分享链接的过期时间必须晚于当前时间。");
        }

        await using var tx = await _db.BeginTransactionAsync(ct);

        int? fixedVersion = null;
        Guid? snapshotId = null;

        if (mode == ShareModes.Fixed)
        {
            if (!request.FixedVersion.HasValue)
            {
                throw AppException.FieldError("fixedVersion", "创建固定版本分享链接时必须指定版本号。");
            }

            fixedVersion = request.FixedVersion.Value;

            // R3.1：同一张图的同一版本复用同一份独立分享副本；不存在时从当前仍保留的 20 版历史复制生成
            var existingSnapshot = await _db.ShareSnapshots
                .FirstOrDefaultAsync(s => s.DiagramId == diagram.Id && s.SourceVersion == fixedVersion.Value, ct);

            if (existingSnapshot is not null)
            {
                snapshotId = existingSnapshot.Id;
            }
            else
            {
                var sourceVer = await _db.DiagramVersions
                    .AsNoTracking()
                    .FirstOrDefaultAsync(v => v.DiagramId == diagram.Id && v.VersionNumber == fixedVersion.Value, ct)
                    ?? throw AppException.NotFound("所选历史版本不存在或已超出保留范围，无法创建分享链接。");

                var newSnapshot = new ShareSnapshot
                {
                    Id = Guid.NewGuid(),
                    DiagramId = diagram.Id,
                    SourceVersion = sourceVer.VersionNumber,
                    SizeBytes = sourceVer.SizeBytes,
                    ShowGrid = sourceVer.ShowGrid,
                    XmlContent = sourceVer.XmlContent,
                    CreatedAt = now
                };
                _db.ShareSnapshots.Add(newSnapshot);
                snapshotId = newSnapshot.Id;
            }
        }

        var link = new ShareLink
        {
            Id = Guid.NewGuid(),
            DiagramId = diagram.Id,
            CreatedByOwnerId = actor.UserId,
            Token = _tokenGenerator.GenerateShareToken(),
            Mode = mode,
            FixedVersion = fixedVersion,
            SnapshotId = snapshotId,
            ExpiresAt = request.ExpiresAt,
            RevokedAt = null,
            VisitCount = 0,
            CreatedAt = now
        };

        _db.ShareLinks.Add(link);
        _db.AuditLogs.Add(new AuditLog
        {
            Id = Guid.NewGuid(),
            OperatorId = actor.UserId,
            OperatorUsername = actor.Username,
            OperatorName = actor.Name,
            Action = AuditActions.CreateShareLink,
            Target = diagram.Title,
            CreatedAt = now
        });

        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        return ToShareLinkDto(link, now);
    }

    public async Task RevokeShareLinkAsync(
        AuthenticatedUserContext actor,
        Guid diagramId,
        Guid linkId,
        CancellationToken ct = default)
    {
        var diagram = await _guard.EnsureActiveOwnerAsync(actor, diagramId, PermissionCodes.DiagramShare, ct);
        var link = await _db.ShareLinks
            .FirstOrDefaultAsync(l => l.Id == linkId && l.DiagramId == diagram.Id, ct)
            ?? throw AppException.NotFound("目标分享链接不存在。");

        await using var tx = await _db.BeginTransactionAsync(ct);
        var now = _clock.UtcNow;

        if (!link.RevokedAt.HasValue)
        {
            link.RevokedAt = now;
        }

        var snapshotId = link.SnapshotId;
        await _db.SaveChangesAsync(ct);

        if (snapshotId.HasValue)
        {
            await CleanupSnapshotIfOrphanAsync(snapshotId.Value, now, ct);
        }

        _db.AuditLogs.Add(new AuditLog
        {
            Id = Guid.NewGuid(),
            OperatorId = actor.UserId,
            OperatorUsername = actor.Username,
            OperatorName = actor.Name,
            Action = AuditActions.RevokeShareLink,
            Target = diagram.Title,
            CreatedAt = now
        });

        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    /// <summary>
    /// T7 第三道安全校验：匿名分享访问五步核验 + E5 原子访问计数 + R3.1 过期孤儿副本即时回收。
    /// 任一校验失败绝不返回图形内容，且绝不增加访问次数。
    /// </summary>
    public async Task<SharedDiagramViewDto> GetSharedDiagramByTokenAsync(
        string? token,
        CancellationToken ct = default)
    {
        // 1. 核验内置 Guest 角色的 diagram.view_shared 权限处于启用态（读取实时同步的角色权限缓存）
        var guestPerms = await _rolePermissionCache.GetEnabledPermissionsForRolesAsync([RoleCodes.Guest], ct);
        if (!guestPerms.Contains(PermissionCodes.DiagramViewShared))
        {
            throw AppException.Forbidden("系统当前已关闭访客查看分享链接的权限。", ErrorCodes.PermissionDenied);
        }

        // 2. 核验令牌存在性
        var cleanToken = (token ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(cleanToken))
        {
            throw AppException.NotFound("分享链接无效、已过期或已被撤销。", ErrorCodes.ShareLinkInvalid);
        }

        var link = await _db.ShareLinks
            .AsNoTracking()
            .Include(l => l.Diagram)
            .Include(l => l.Snapshot)
            .FirstOrDefaultAsync(l => l.Token == cleanToken, ct);

        if (link is null)
        {
            throw AppException.NotFound("分享链接无效、已过期或已被撤销。", ErrorCodes.ShareLinkInvalid);
        }

        var now = _clock.UtcNow;

        // 3. 核验撤销状态
        if (link.RevokedAt.HasValue)
        {
            throw AppException.NotFound("该分享链接已被撤销，无法继续访问。", ErrorCodes.ShareLinkInvalid);
        }

        // 4. 核验有效期（刚过期时顺带触发孤儿固定副本清理）
        if (link.ExpiresAt.HasValue && link.ExpiresAt.Value <= now)
        {
            if (link.SnapshotId.HasValue)
            {
                await CleanupSnapshotIfOrphanAsync(link.SnapshotId.Value, now, ct);
            }
            throw AppException.NotFound("该分享链接已超过有效期。", ErrorCodes.ShareLinkInvalid);
        }

        // 5. 核验所属图未处于回收站且已有保存内容
        if (link.Diagram.DeletedAt.HasValue || link.Diagram.CurrentVersion < 1)
        {
            throw AppException.NotFound("被分享的流程图已不可访问。", ErrorCodes.ShareLinkInvalid);
        }

        string xml;
        int versionNumber;
        string readonlyLabel;
        bool showGrid;
        DateTimeOffset updatedAt;

        if (link.Mode == ShareModes.Fixed)
        {
            if (link.Snapshot is null)
            {
                throw AppException.NotFound("该分享链接已失效。", ErrorCodes.ShareLinkInvalid);
            }
            xml = link.Snapshot.XmlContent;
            versionNumber = link.Snapshot.SourceVersion;
            readonlyLabel = $"固定版本 v{versionNumber}";
            showGrid = link.Snapshot.ShowGrid;
            updatedAt = link.Snapshot.CreatedAt;
        }
        else
        {
            var latestXml = await _db.DiagramContents
                .AsNoTracking()
                .Where(c => c.DiagramId == link.DiagramId)
                .Select(c => c.XmlContent)
                .FirstOrDefaultAsync(ct);

            if (latestXml is null)
            {
                throw AppException.NotFound("被分享的流程图暂无可显示内容。", ErrorCodes.ShareLinkInvalid);
            }

            xml = latestXml;
            versionNumber = link.Diagram.CurrentVersion;
            readonlyLabel = $"最新版本 v{versionNumber}";
            showGrid = link.Diagram.ShowGrid;
            updatedAt = link.Diagram.UpdatedAt;
        }

        // E5：五项校验全部通过并成功取得图内容后，原子递增该链接独立访问次数
        await _db.IncrementShareVisitCountAsync(link.Id, ct);

        return new SharedDiagramViewDto(
            link.Diagram.Title,
            link.Diagram.Theme,
            link.Mode,
            versionNumber,
            readonlyLabel,
            showGrid,
            xml,
            updatedAt);
    }

    public async Task<ItemsResponse<CollaboratorDto>> ListCollaboratorsAsync(
        AuthenticatedUserContext actor,
        Guid diagramId,
        CancellationToken ct = default)
    {
        var diagram = await _guard.EnsureActiveOwnerAsync(actor, diagramId, PermissionCodes.DiagramShare, ct);

        var items = await _db.DiagramCollaborators
            .AsNoTracking()
            .Where(c => c.DiagramId == diagram.Id)
            .OrderBy(c => c.GrantedAt)
            .Select(c => new CollaboratorDto(
                c.UserId,
                c.User.Username,
                c.User.Name,
                c.User.IsActive,
                c.Access,
                c.GrantedAt))
            .ToListAsync(ct);

        return new ItemsResponse<CollaboratorDto>(items);
    }

    public async Task<CollaboratorDto> AddCollaboratorAsync(
        AuthenticatedUserContext actor,
        Guid diagramId,
        AddCollaboratorRequest request,
        CancellationToken ct = default)
    {
        var diagram = await _guard.EnsureActiveOwnerAsync(actor, diagramId, PermissionCodes.DiagramShare, ct);

        var access = (request.AccessLevel ?? string.Empty).Trim().ToLowerInvariant();
        if (!CollaboratorAccessLevels.IsValid(access))
        {
            throw AppException.FieldError("accessLevel", "不支持所选的协作权限类型。");
        }

        if (request.UserId == diagram.OwnerId)
        {
            throw AppException.BadRequest("不能将流程图所有者本人添加为协作者。", ErrorCodes.SelfOperationForbidden);
        }

        var targetUser = await _db.Users
            .Include(u => u.UserRoles)
            .FirstOrDefaultAsync(u => u.Id == request.UserId, ct)
            ?? throw AppException.NotFound("所选用户不存在。");

        if (!targetUser.IsActive)
        {
            throw AppException.BadRequest("该账号已被停用，无法添加为协作者。");
        }

        if (targetUser.UserRoles.Any(r => r.RoleCode == RoleCodes.Admin))
        {
            throw AppException.Unprocessable("暂不支持将系统管理员添加为协作者。");
        }

        if (!targetUser.UserRoles.Any(r => r.RoleCode == RoleCodes.User))
        {
            throw AppException.BadRequest("目标账号不具备普通注册用户身份。");
        }

        var exists = await _db.DiagramCollaborators
            .AnyAsync(c => c.DiagramId == diagram.Id && c.UserId == targetUser.Id, ct);
        if (exists)
        {
            throw AppException.Conflict("该用户已在当前流程图的协作者列表中。");
        }

        var now = _clock.UtcNow;
        var collab = new DiagramCollaborator
        {
            DiagramId = diagram.Id,
            UserId = targetUser.Id,
            Access = access,
            GrantedAt = now,
            UpdatedAt = now
        };

        _db.DiagramCollaborators.Add(collab);
        _db.AuditLogs.Add(new AuditLog
        {
            Id = Guid.NewGuid(),
            OperatorId = actor.UserId,
            OperatorUsername = actor.Username,
            OperatorName = actor.Name,
            Action = AuditActions.AddCollaborator,
            Target = $"{diagram.Title} · {targetUser.Name}",
            CreatedAt = now
        });

        await _db.SaveChangesAsync(ct);

        return new CollaboratorDto(
            targetUser.Id,
            targetUser.Username,
            targetUser.Name,
            targetUser.IsActive,
            collab.Access,
            collab.GrantedAt);
    }

    public async Task<CollaboratorDto> UpdateCollaboratorAsync(
        AuthenticatedUserContext actor,
        Guid diagramId,
        Guid userId,
        UpdateCollaboratorRequest request,
        CancellationToken ct = default)
    {
        var diagram = await _guard.EnsureActiveOwnerAsync(actor, diagramId, PermissionCodes.DiagramShare, ct);

        var access = (request.AccessLevel ?? string.Empty).Trim().ToLowerInvariant();
        if (!CollaboratorAccessLevels.IsValid(access))
        {
            throw AppException.FieldError("accessLevel", "不支持所选的协作权限类型。");
        }

        var collab = await _db.DiagramCollaborators
            .Include(c => c.User)
            .FirstOrDefaultAsync(c => c.DiagramId == diagram.Id && c.UserId == userId, ct)
            ?? throw AppException.NotFound("该协作者不在当前流程图的协作列表中。");

        var now = _clock.UtcNow;
        collab.Access = access;
        collab.UpdatedAt = now;

        _db.AuditLogs.Add(new AuditLog
        {
            Id = Guid.NewGuid(),
            OperatorId = actor.UserId,
            OperatorUsername = actor.Username,
            OperatorName = actor.Name,
            Action = AuditActions.UpdateCollaborator,
            Target = $"{diagram.Title} · {collab.User.Name}",
            CreatedAt = now
        });

        await _db.SaveChangesAsync(ct);

        return new CollaboratorDto(
            collab.UserId,
            collab.User.Username,
            collab.User.Name,
            collab.User.IsActive,
            collab.Access,
            collab.GrantedAt);
    }

    public async Task RemoveCollaboratorAsync(
        AuthenticatedUserContext actor,
        Guid diagramId,
        Guid userId,
        CancellationToken ct = default)
    {
        var diagram = await _guard.EnsureActiveOwnerAsync(actor, diagramId, PermissionCodes.DiagramShare, ct);

        var collab = await _db.DiagramCollaborators
            .Include(c => c.User)
            .FirstOrDefaultAsync(c => c.DiagramId == diagram.Id && c.UserId == userId, ct)
            ?? throw AppException.NotFound("该协作者不在当前流程图的协作列表中。");

        var now = _clock.UtcNow;
        var targetUserName = collab.User.Name;

        _db.DiagramCollaborators.Remove(collab);
        _db.AuditLogs.Add(new AuditLog
        {
            Id = Guid.NewGuid(),
            OperatorId = actor.UserId,
            OperatorUsername = actor.Username,
            OperatorName = actor.Name,
            Action = AuditActions.RemoveCollaborator,
            Target = $"{diagram.Title} · {targetUserName}",
            CreatedAt = now
        });

        await _db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// E4 & R5：所有权转交——新所有者接管、原所有者降级为 edit 协作者、脱离原文件夹、原所有者创建的全部旧分享链接立即永久失效。
    /// </summary>
    public async Task<TransferOwnershipResponse> TransferOwnershipAsync(
        AuthenticatedUserContext actor,
        Guid diagramId,
        TransferOwnershipRequest request,
        CancellationToken ct = default)
    {
        var diagram = await _guard.EnsureActiveOwnerAsync(actor, diagramId, PermissionCodes.DiagramTransfer, ct);

        if (request.NewOwnerId == actor.UserId)
        {
            throw AppException.BadRequest("不能将流程图所有权转交给本人。", ErrorCodes.SelfOperationForbidden);
        }

        var recipient = await _db.Users
            .Include(u => u.UserRoles)
            .FirstOrDefaultAsync(u => u.Id == request.NewOwnerId, ct)
            ?? throw AppException.NotFound("接收所有权的目标用户不存在。");

        if (!recipient.IsActive || !recipient.UserRoles.Any(r => r.RoleCode == RoleCodes.User))
        {
            throw AppException.BadRequest("接收所有权的账号已被停用或不可用。");
        }

        if (recipient.UserRoles.Any(r => r.RoleCode == RoleCodes.Admin))
        {
            throw AppException.Unprocessable("暂不支持将流程图所有权转交给系统管理员。");
        }

        var normalizedTitle = diagram.Title.Trim();
        var recipientHasDuplicate = await _db.Diagrams
            .AsNoTracking()
            .AnyAsync(
                d => d.OwnerId == recipient.Id &&
                     d.DeletedAt == null &&
                     d.Id != diagram.Id &&
                     d.Title.Trim() == normalizedTitle,
                ct);
        if (recipientHasDuplicate)
        {
            throw AppException.Conflict($"接收方名下已存在同名流程图「{diagram.Title}」，请先重命名后再转交。");
        }

        await using var tx = await _db.BeginTransactionAsync(ct);
        var now = _clock.UtcNow;
        var previousOwnerId = diagram.OwnerId;

        diagram.OwnerId = recipient.Id;
        diagram.FolderId = null;
        diagram.UpdatedAt = now;

        // 移除新所有者可能已有的协作者记录，并将原所有者降为 edit 协作者（若原所有者非管理员）
        await _db.DiagramCollaborators
            .Where(c => c.DiagramId == diagram.Id && (c.UserId == recipient.Id || c.UserId == previousOwnerId))
            .ExecuteDeleteAsync(ct);

        if (!actor.IsAdmin)
        {
            _db.DiagramCollaborators.Add(new DiagramCollaborator
            {
                DiagramId = diagram.Id,
                UserId = previousOwnerId,
                Access = CollaboratorAccessLevels.Edit,
                GrantedAt = now,
                UpdatedAt = now
            });
        }

        // R5：原所有者此前创建的全部有效分享链接立即永久失效并清理全部固定版副本
        await _db.ShareLinks
            .Where(l => l.DiagramId == diagram.Id && l.RevokedAt == null)
            .ExecuteUpdateAsync(s => s
                .SetProperty(l => l.RevokedAt, now)
                .SetProperty(l => l.SnapshotId, (Guid?)null), ct);

        await _db.ShareSnapshots
            .Where(s => s.DiagramId == diagram.Id)
            .ExecuteDeleteAsync(ct);

        _db.AuditLogs.Add(new AuditLog
        {
            Id = Guid.NewGuid(),
            OperatorId = actor.UserId,
            OperatorUsername = actor.Username,
            OperatorName = actor.Name,
            Action = AuditActions.TransferOwnership,
            Target = $"{diagram.Title} → {recipient.Name}",
            CreatedAt = now
        });

        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        return new TransferOwnershipResponse(
            diagram.Id,
            previousOwnerId,
            new UserSummaryDto(recipient.Id, recipient.Username, recipient.Name),
            now);
    }

    private async Task CleanupSnapshotIfOrphanAsync(Guid snapshotId, DateTimeOffset now, CancellationToken ct)
    {
        var stillReferenced = await _db.ShareLinks.AnyAsync(
            l => l.SnapshotId == snapshotId &&
                 l.RevokedAt == null &&
                 (l.ExpiresAt == null || l.ExpiresAt > now),
            ct);

        if (!stillReferenced)
        {
            await _db.ShareLinks
                .Where(l => l.SnapshotId == snapshotId)
                .ExecuteUpdateAsync(s => s.SetProperty(l => l.SnapshotId, (Guid?)null), ct);

            await _db.ShareSnapshots
                .Where(s => s.Id == snapshotId)
                .ExecuteDeleteAsync(ct);
        }
    }

    private static ShareLinkDto ToShareLinkDto(ShareLink link, DateTimeOffset now) =>
        new(
            link.Id,
            link.Token,
            link.Mode,
            link.FixedVersion,
            link.GetStatus(now),
            link.VisitCount,
            link.ExpiresAt,
            link.RevokedAt,
            link.CreatedAt);
}
