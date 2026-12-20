using FlowchartSystem.Application.Abstractions;
using FlowchartSystem.Application.Common;
using FlowchartSystem.Application.DTOs;
using FlowchartSystem.Application.Security;
using FlowchartSystem.Domain.Constants;
using FlowchartSystem.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FlowchartSystem.Application.Services;

public class VersionAndRecycleAppService
{
    private readonly IAppDbContext _db;
    private readonly DiagramAccessGuard _guard;
    private readonly DiagramAppService _diagramService;
    private readonly IClock _clock;

    public VersionAndRecycleAppService(
        IAppDbContext db,
        DiagramAccessGuard guard,
        DiagramAppService diagramService,
        IClock clock)
    {
        _db = db;
        _guard = guard;
        _diagramService = diagramService;
        _clock = clock;
    }

    public async Task<DiagramVersionListResponse> ListVersionsAsync(
        AuthenticatedUserContext actor,
        Guid diagramId,
        CancellationToken ct = default)
    {
        var (diagram, _) = await _guard.EnsureCanEditActiveAsync(actor, diagramId, ct);

        // 不读取单版 XmlContent 大字段，确保历史版本抽屉秒开
        var items = await _db.DiagramVersions
            .AsNoTracking()
            .Where(v => v.DiagramId == diagram.Id)
            .OrderByDescending(v => v.VersionNumber)
            .Take(DomainLimits.MaxRetainedVersions)
            .Select(v => new DiagramVersionSummaryDto(
                v.VersionNumber,
                v.VersionNumber == diagram.CurrentVersion,
                v.SizeBytes,
                new UserSummaryDto(v.Author.Id, v.Author.Username, v.Author.Name),
                v.CreatedAt))
            .ToListAsync(ct);

        return new DiagramVersionListResponse(
            diagram.Id,
            diagram.CurrentVersion,
            DomainLimits.MaxRetainedVersions,
            items);
    }

    public async Task<DiagramVersionDetailDto> GetVersionDetailAsync(
        AuthenticatedUserContext actor,
        Guid diagramId,
        int versionNumber,
        CancellationToken ct = default)
    {
        var (diagram, _) = await _guard.EnsureCanEditActiveAsync(actor, diagramId, ct);

        var version = await _db.DiagramVersions
            .AsNoTracking()
            .Include(v => v.Author)
            .FirstOrDefaultAsync(v => v.DiagramId == diagram.Id && v.VersionNumber == versionNumber, ct)
            ?? throw AppException.NotFound("该历史版本不存在，或已超出最近 20 个版本的保留范围。");

        return new DiagramVersionDetailDto(
            diagram.Id,
            version.VersionNumber,
            version.VersionNumber == diagram.CurrentVersion,
            version.SizeBytes,
            version.ShowGrid,
            version.XmlContent,
            new UserSummaryDto(version.Author.Id, version.Author.Username, version.Author.Name),
            version.CreatedAt);
    }

    /// <summary>
    /// D2 & R7：非破坏式回滚——将目标历史版本内容生成为 currentVersion + 1 的新版本，绝不抹除中间历史，仅按 20 版窗口淘汰最老一版。
    /// </summary>
    public async Task<RollbackVersionResponse> RollbackAsync(
        AuthenticatedUserContext actor,
        Guid diagramId,
        int versionNumber,
        RollbackVersionRequest? request,
        CancellationToken ct = default)
    {
        DiagramAppService.ValidateThumbnail(request?.Thumbnail);

        await using var tx = await _db.BeginTransactionAsync(ct);

        var locked = await _db.LockDiagramForUpdateAsync(diagramId, ct);
        if (locked is null || locked.DeletedAt.HasValue)
        {
            throw AppException.NotFound("目标流程图不存在或已移入回收站。");
        }

        var access = await _guard.ResolveActiveAccessAsync(actor, locked, ct);
        if (access is null)
        {
            throw AppException.Forbidden("当前账号无权回滚该流程图。", ErrorCodes.ResourceAccessDenied);
        }
        _guard.EnsureEditPermissionForAccess(actor, access);

        if (versionNumber == locked.CurrentVersion)
        {
            throw AppException.BadRequest("所选版本已是当前最新版本，无需回滚。");
        }

        var targetVersion = await _db.DiagramVersions
            .AsNoTracking()
            .FirstOrDefaultAsync(v => v.DiagramId == diagramId && v.VersionNumber == versionNumber, ct)
            ?? throw AppException.NotFound("目标历史版本不存在，或已超出最近 20 个版本的保留范围。");

        var now = _clock.UtcNow;
        var nextVersion = locked.CurrentVersion + 1;
        var nextThumb = request?.Thumbnail ?? targetVersion.Thumbnail ?? locked.Thumbnail;

        var content = await _db.DiagramContents.FirstOrDefaultAsync(c => c.DiagramId == diagramId, ct);
        if (content is null)
        {
            _db.DiagramContents.Add(new DiagramContent
            {
                DiagramId = diagramId,
                XmlContent = targetVersion.XmlContent,
                UpdatedAt = now
            });
        }
        else
        {
            content.XmlContent = targetVersion.XmlContent;
            content.UpdatedAt = now;
        }

        _db.DiagramVersions.Add(new DiagramVersion
        {
            Id = Guid.NewGuid(),
            DiagramId = diagramId,
            VersionNumber = nextVersion,
            AuthorId = actor.UserId,
            SizeBytes = targetVersion.SizeBytes,
            ShowGrid = targetVersion.ShowGrid,
            Thumbnail = nextThumb,
            XmlContent = targetVersion.XmlContent,
            IsRollback = true,
            RolledBackFromVersion = versionNumber,
            CreatedAt = now
        });

        locked.CurrentVersion = nextVersion;
        locked.SizeBytes = targetVersion.SizeBytes;
        locked.ShowGrid = targetVersion.ShowGrid;
        locked.Thumbnail = nextThumb;
        locked.UpdatedAt = now;

        _db.AuditLogs.Add(new AuditLog
        {
            Id = Guid.NewGuid(),
            OperatorId = actor.UserId,
            OperatorUsername = actor.Username,
            OperatorName = actor.Name,
            Action = AuditActions.RollbackDiagram,
            Target = locked.Title,
            CreatedAt = now
        });

        await _db.SaveChangesAsync(ct);
        await _diagramService.TrimHistoryVersionsAsync(diagramId, ct);
        await tx.CommitAsync(ct);

        return new RollbackVersionResponse(
            diagramId,
            versionNumber,
            nextVersion,
            targetVersion.SizeBytes,
            targetVersion.ShowGrid,
            targetVersion.XmlContent,
            now);
    }

    public async Task<PagedResult<RecycledDiagramDto>> ListRecycleBinAsync(
        AuthenticatedUserContext actor,
        int page = 1,
        int pageSize = 8,
        string? keyword = null,
        CancellationToken ct = default)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize <= 0 ? 8 : pageSize, 1, 100);
        var now = _clock.UtcNow;
        var cutoff = now.AddDays(-DomainLimits.RecycleRetentionDays);

        var baseQuery = _db.Diagrams
            .AsNoTracking()
            .Where(d => d.OwnerId == actor.UserId && d.DeletedAt != null && d.DeletedAt > cutoff);

        if (!string.IsNullOrWhiteSpace(keyword))
        {
            var kw = keyword.Trim().ToLowerInvariant();
            baseQuery = baseQuery.Where(d => d.Title.ToLower().Contains(kw));
        }

        var orderedQuery = baseQuery.OrderByDescending(d => d.DeletedAt);
        var total = await orderedQuery.CountAsync(ct);
        var rows = await orderedQuery
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(d => new
            {
                d.Id,
                d.Title,
                d.CurrentVersion,
                d.SizeBytes,
                DeletedAt = d.DeletedAt!.Value
            })
            .ToListAsync(ct);

        var items = rows.Select(r =>
        {
            var purgeAt = r.DeletedAt.AddDays(DomainLimits.RecycleRetentionDays);
            var remainingDays = Math.Max(1, (int)Math.Ceiling((purgeAt - now).TotalDays));
            return new RecycledDiagramDto(r.Id, r.Title, r.CurrentVersion, r.SizeBytes, r.DeletedAt, purgeAt, remainingDays);
        }).ToList();

        return PagedResult<RecycledDiagramDto>.Create(items, total, page, pageSize);
    }

    public async Task<DiagramSummaryDto> RestoreDiagramAsync(
        AuthenticatedUserContext actor,
        Guid diagramId,
        CancellationToken ct = default)
    {
        var diagram = await _guard.EnsureRecycledOwnerAsync(actor, diagramId, PermissionCodes.DiagramRestore, ct);
        await _diagramService.EnsureNoDuplicateActiveTitleAsync(
            actor.UserId,
            diagram.Title.Trim(),
            excludeDiagramId: diagram.Id,
            conflictMessage: $"个人工作台中已存在同名流程图「{diagram.Title}」，请先将现有同名图重命名后再还原。",
            ct);
        var now = _clock.UtcNow;

        // R8：还原后恢复移入回收站前仍存在的协作者访问关系，但旧分享链接保持永久已撤销状态
        diagram.DeletedAt = null;
        diagram.UpdatedAt = now;

        _db.AuditLogs.Add(new AuditLog
        {
            Id = Guid.NewGuid(),
            OperatorId = actor.UserId,
            OperatorUsername = actor.Username,
            OperatorName = actor.Name,
            Action = AuditActions.RestoreDiagram,
            Target = diagram.Title,
            CreatedAt = now
        });

        await _db.SaveChangesAsync(ct);
        return await _diagramService.BuildOwnerSummaryAsync(actor, diagram, ct);
    }

    public async Task PurgeDiagramAsync(
        AuthenticatedUserContext actor,
        Guid diagramId,
        PurgeDiagramRequest? request,
        CancellationToken ct = default)
    {
        var diagram = await _guard.EnsureRecycledOwnerAsync(actor, diagramId, PermissionCodes.DiagramDeleteOwn, ct);

        if (!string.Equals(request?.Confirmation?.Trim(), DomainLimits.DeleteConfirmationPhrase, StringComparison.Ordinal))
        {
            throw AppException.FieldError("confirmation", $"确认文字不匹配，请准确输入『{DomainLimits.DeleteConfirmationPhrase}』。");
        }

        var now = _clock.UtcNow;
        var title = diagram.Title;

        _db.Diagrams.Remove(diagram);
        _db.AuditLogs.Add(new AuditLog
        {
            Id = Guid.NewGuid(),
            OperatorId = actor.UserId,
            OperatorUsername = actor.Username,
            OperatorName = actor.Name,
            Action = AuditActions.PurgeDiagram,
            Target = title,
            CreatedAt = now
        });

        await _db.SaveChangesAsync(ct);
    }
}
