using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using FlowchartSystem.Application.Abstractions;
using FlowchartSystem.Application.Common;
using FlowchartSystem.Application.DTOs;
using FlowchartSystem.Application.Security;
using FlowchartSystem.Domain.Constants;
using FlowchartSystem.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FlowchartSystem.Application.Services;

public partial class DiagramAppService
{
    private const int MaxDiagramTitleLength = 100;
    private const string DefaultDuplicateTitleMessage = "已存在同名流程图，请换一个名称。";

    private static readonly Encoding StrictUtf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
    private static readonly TimeSpan ShanghaiOffset = TimeSpan.FromHours(8);

    [GeneratedRegex(@"(?:\s+副本(?:\s+\d+)?|\s+\(\d+\)|\s*（\d+）)$")]
    private static partial Regex TrailingCopySuffixRegex();

    private readonly IAppDbContext _db;
    private readonly DiagramAccessGuard _guard;
    private readonly IClock _clock;

    public DiagramAppService(IAppDbContext db, DiagramAccessGuard guard, IClock clock)
    {
        _db = db;
        _guard = guard;
        _clock = clock;
    }

    public async Task<PagedResult<DiagramSummaryDto>> ListDiagramsAsync(
        AuthenticatedUserContext actor,
        DiagramListQuery query,
        CancellationToken ct = default)
    {
        var page = Math.Max(1, query.Page);
        var pageSize = Math.Clamp(query.PageSize <= 0 ? 8 : query.PageSize, 1, 100);
        var scope = (query.Scope ?? "owned").Trim().ToLowerInvariant();
        var now = _clock.UtcNow;

        DateTimeOffset? fromUtc = null;
        DateTimeOffset? toUtc = null;
        if (!string.IsNullOrWhiteSpace(query.CreatedFrom))
        {
            if (!DateOnly.TryParseExact(query.CreatedFrom.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var dFrom))
            {
                throw AppException.FieldError("createdFrom", "起始日期格式不正确，应为 YYYY-MM-DD。");
            }
            fromUtc = new DateTimeOffset(dFrom.ToDateTime(TimeOnly.MinValue), ShanghaiOffset).ToUniversalTime();
        }
        if (!string.IsNullOrWhiteSpace(query.CreatedTo))
        {
            if (!DateOnly.TryParseExact(query.CreatedTo.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var dTo))
            {
                throw AppException.FieldError("createdTo", "结束日期格式不正确，应为 YYYY-MM-DD。");
            }
            toUtc = new DateTimeOffset(dTo.ToDateTime(TimeOnly.MaxValue), ShanghaiOffset).ToUniversalTime();
        }
        if (fromUtc.HasValue && toUtc.HasValue && fromUtc.Value > toUtc.Value)
        {
            throw AppException.FieldError("createdTo", "结束日期不能早于起始日期。");
        }

        // 管理员在协作视图恒为空（严守 N1 管理员不可读取他人图红线）
        if (scope == "collaborated" && actor.IsAdmin)
        {
            return PagedResult<DiagramSummaryDto>.Create([], 0, page, pageSize);
        }

        var baseQuery = _db.Diagrams
            .AsNoTracking()
            .Where(d => d.DeletedAt == null);

        baseQuery = scope switch
        {
            "collaborated" => baseQuery.Where(d =>
                d.OwnerId != actor.UserId &&
                d.Collaborators.Any(c => c.UserId == actor.UserId)),
            "all" when actor.IsAdmin => baseQuery.Where(d => d.OwnerId == actor.UserId),
            "all" => baseQuery.Where(d =>
                d.OwnerId == actor.UserId ||
                d.Collaborators.Any(c => c.UserId == actor.UserId)),
            _ => baseQuery.Where(d => d.OwnerId == actor.UserId)
        };

        if (!string.IsNullOrWhiteSpace(query.FolderId))
        {
            var folderToken = query.FolderId.Trim();
            if (string.Equals(folderToken, "root", StringComparison.OrdinalIgnoreCase))
            {
                baseQuery = baseQuery.Where(d => d.OwnerId == actor.UserId && d.FolderId == null);
            }
            else if (Guid.TryParse(folderToken, out var fid))
            {
                baseQuery = baseQuery.Where(d => d.OwnerId == actor.UserId && d.FolderId == fid);
            }
            else
            {
                throw AppException.FieldError("folderId", "无效的文件夹筛选参数。");
            }
        }

        if (!string.IsNullOrWhiteSpace(query.Keyword))
        {
            var kw = query.Keyword.Trim().ToLowerInvariant();
            baseQuery = baseQuery.Where(d => d.Title.ToLower().Contains(kw));
        }

        if (fromUtc.HasValue)
        {
            baseQuery = baseQuery.Where(d => d.CreatedAt >= fromUtc.Value);
        }
        if (toUtc.HasValue)
        {
            baseQuery = baseQuery.Where(d => d.CreatedAt <= toUtc.Value);
        }

        var sortBy = (query.SortBy ?? "updatedAt").Trim().ToLowerInvariant();
        var defaultAsc = sortBy == "title";
        var asc = string.IsNullOrWhiteSpace(query.SortOrder)
            ? defaultAsc
            : string.Equals(query.SortOrder.Trim(), "asc", StringComparison.OrdinalIgnoreCase);

        baseQuery = (sortBy, asc) switch
        {
            ("createdat", true) => baseQuery.OrderBy(d => d.CreatedAt),
            ("createdat", false) => baseQuery.OrderByDescending(d => d.CreatedAt),
            ("title", true) => baseQuery.OrderBy(d => d.Title).ThenByDescending(d => d.UpdatedAt),
            ("title", false) => baseQuery.OrderByDescending(d => d.Title).ThenByDescending(d => d.UpdatedAt),
            (_, true) => baseQuery.OrderBy(d => d.UpdatedAt),
            _ => baseQuery.OrderByDescending(d => d.UpdatedAt)
        };

        var pagedQuery = baseQuery
            .Skip((page - 1) * pageSize)
            .Take(pageSize);

        List<DiagramListRow> rows;
        if (query.IncludeThumbnails)
        {
            rows = await pagedQuery
                .Select(d => new DiagramListRow(
                    d.Id,
                    d.Title,
                    d.Theme,
                    d.FolderId,
                    d.Folder != null ? d.Folder.Name : null,
                    d.OwnerId,
                    d.Owner.Username,
                    d.Owner.Name,
                    d.Collaborators
                        .Where(c => c.UserId == actor.UserId)
                        .Select(c => c.Access)
                        .FirstOrDefault(),
                    d.CurrentVersion,
                    d.SizeBytes,
                    d.ShowGrid,
                    d.Thumbnail,
                    d.OwnerId == actor.UserId
                        ? d.ShareLinks.Count(l => l.RevokedAt == null && (l.ExpiresAt == null || l.ExpiresAt > now))
                        : 0,
                    d.OwnerId == actor.UserId ? d.Collaborators.Count : 0,
                    d.CreatedAt,
                    d.UpdatedAt))
                .ToListAsync(ct);
        }
        else
        {
            rows = await pagedQuery
                .Select(d => new DiagramListRow(
                    d.Id,
                    d.Title,
                    d.Theme,
                    d.FolderId,
                    d.Folder != null ? d.Folder.Name : null,
                    d.OwnerId,
                    d.Owner.Username,
                    d.Owner.Name,
                    d.Collaborators
                        .Where(c => c.UserId == actor.UserId)
                        .Select(c => c.Access)
                        .FirstOrDefault(),
                    d.CurrentVersion,
                    d.SizeBytes,
                    d.ShowGrid,
                    null,
                    d.OwnerId == actor.UserId
                        ? d.ShareLinks.Count(l => l.RevokedAt == null && (l.ExpiresAt == null || l.ExpiresAt > now))
                        : 0,
                    d.OwnerId == actor.UserId ? d.Collaborators.Count : 0,
                    d.CreatedAt,
                    d.UpdatedAt))
                .ToListAsync(ct);
        }

        var total = (rows.Count < pageSize && (page == 1 || rows.Count > 0))
            ? (page - 1) * pageSize + rows.Count
            : await baseQuery.CountAsync(ct);

        var items = rows.Select(r =>
        {
            var isOwner = r.OwnerId == actor.UserId;
            var accessLevel = isOwner ? "owner" : (r.CollabAccess ?? CollaboratorAccessLevels.View);
            var canEdit = (isOwner && actor.HasPermission(PermissionCodes.DiagramEditOwn))
                          || (!isOwner && !actor.IsAdmin && accessLevel == CollaboratorAccessLevels.Edit && actor.HasPermission(PermissionCodes.DiagramEditShared));

            return new DiagramSummaryDto(
                Id: r.Id,
                Title: r.Title,
                Theme: r.Theme,
                FolderId: isOwner ? r.FolderId : null,
                FolderName: isOwner ? r.FolderName : null,
                Owner: new UserSummaryDto(r.OwnerId, r.OwnerUsername, r.OwnerName),
                IsOwner: isOwner,
                AccessLevel: accessLevel,
                CanEdit: canEdit,
                CurrentVersion: r.CurrentVersion,
                SizeBytes: r.SizeBytes,
                ShowGrid: r.ShowGrid,
                Thumbnail: r.Thumbnail,
                ActiveShareLinkCount: isOwner ? r.ActiveShareCount : 0,
                CollaboratorCount: isOwner ? r.CollaboratorCount : 0,
                CreatedAt: r.CreatedAt,
                UpdatedAt: r.UpdatedAt);
        }).ToList();

        return PagedResult<DiagramSummaryDto>.Create(items, total, page, pageSize);
    }

    public async Task<DiagramDetailDto> CreateBlankDiagramAsync(
        AuthenticatedUserContext actor,
        CreateDiagramRequest request,
        CancellationToken ct = default)
    {
        var title = ValidateTitle(request.Title);
        var folder = await ValidateOwnedFolderIfPresentAsync(actor.UserId, request.FolderId, ct);
        await EnsureNoDuplicateActiveTitleAsync(actor.UserId, title, excludeDiagramId: null, DefaultDuplicateTitleMessage, ct);

        // P2：实时读取账号当前最新的新建默认网格偏好
        var userDefaultGrid = await _db.Users
            .Where(u => u.Id == actor.UserId)
            .Select(u => u.DefaultShowGrid)
            .FirstAsync(ct);

        var now = _clock.UtcNow;
        var theme = ThemeColors.NormalizeOrDefault(request.Theme, folder?.Theme ?? "teal");

        var diagram = new Diagram
        {
            Id = Guid.NewGuid(),
            Title = title,
            OwnerId = actor.UserId,
            CreatorId = actor.UserId,
            FolderId = folder?.Id,
            CurrentVersion = 0,
            SizeBytes = 0,
            ShowGrid = userDefaultGrid,
            Theme = theme,
            Thumbnail = null,
            CreatedAt = now,
            UpdatedAt = now
        };

        _db.Diagrams.Add(diagram);
        _db.AuditLogs.Add(new AuditLog
        {
            Id = Guid.NewGuid(),
            OperatorId = actor.UserId,
            OperatorUsername = actor.Username,
            OperatorName = actor.Name,
            Action = AuditActions.CreateDiagram,
            Target = title,
            CreatedAt = now
        });

        await _db.SaveChangesAsync(ct);

        var caps = DiagramAccessGuard.BuildCapabilities(actor, "owner", 0);
        return new DiagramDetailDto(
            diagram.Id,
            diagram.Title,
            diagram.Theme,
            folder?.Id,
            folder?.Name,
            new UserSummaryDto(actor.UserId, actor.Username, actor.Name),
            true,
            "owner",
            caps.CanEdit,
            caps,
            0,
            0,
            diagram.ShowGrid,
            null,
            0,
            0,
            null,
            now,
            now);
    }

    /// <summary>
    /// F2 & R10：导入 .drawio 文件，仅校验 UTF-8 字节合法性与 <= 5 MB 体积上限，绝不解析或改写 XML。
    /// </summary>
    public async Task<DiagramDetailDto> ImportDrawioAsync(
        AuthenticatedUserContext actor,
        byte[] rawBytes,
        string originalFileName,
        Guid? folderId,
        string? customTitle,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(originalFileName) ||
            !originalFileName.Trim().EndsWith(".drawio", StringComparison.OrdinalIgnoreCase))
        {
            throw AppException.FieldError("file", "仅支持导入 .drawio 后缀的文件。");
        }

        if (rawBytes.Length == 0)
        {
            throw AppException.FieldError("file", "导入的文件内容不能为空。");
        }

        if (rawBytes.Length > DomainLimits.MaxXmlBytes)
        {
            throw AppException.PayloadTooLarge("导入的 .drawio 文件大小不能超过 5 MB。");
        }

        string rawXml;
        try
        {
            rawXml = StrictUtf8.GetString(rawBytes);
        }
        catch (DecoderFallbackException)
        {
            throw AppException.FieldError("file", "文件内容无法识别，请选择有效的 .drawio 格式文件。");
        }

        var folder = await ValidateOwnedFolderIfPresentAsync(actor.UserId, folderId, ct);

        string title;
        if (!string.IsNullOrWhiteSpace(customTitle))
        {
            title = ValidateTitle(customTitle);
        }
        else
        {
            var baseName = Path.GetFileName(originalFileName.Trim());
            var stripped = baseName.Length > 7 ? baseName[..^7].Trim() : string.Empty;
            if (stripped.Length > MaxDiagramTitleLength) stripped = stripped[..MaxDiagramTitleLength].Trim();
            title = string.IsNullOrEmpty(stripped) ? "导入的流程图" : stripped;
        }

        await EnsureNoDuplicateActiveTitleAsync(actor.UserId, title, excludeDiagramId: null, DefaultDuplicateTitleMessage, ct);

        var now = _clock.UtcNow;
        var theme = folder?.Theme ?? "teal";
        var diagramId = Guid.NewGuid();

        var diagram = new Diagram
        {
            Id = diagramId,
            Title = title,
            OwnerId = actor.UserId,
            CreatorId = actor.UserId,
            FolderId = folder?.Id,
            CurrentVersion = 1,
            SizeBytes = rawBytes.Length,
            ShowGrid = true,
            Theme = theme,
            Thumbnail = null,
            CreatedAt = now,
            UpdatedAt = now
        };

        _db.Diagrams.Add(diagram);
        _db.DiagramContents.Add(new DiagramContent
        {
            DiagramId = diagramId,
            XmlContent = rawXml,
            UpdatedAt = now
        });
        _db.DiagramVersions.Add(new DiagramVersion
        {
            Id = Guid.NewGuid(),
            DiagramId = diagramId,
            VersionNumber = 1,
            AuthorId = actor.UserId,
            SizeBytes = rawBytes.Length,
            ShowGrid = true,
            Thumbnail = null,
            XmlContent = rawXml,
            CreatedAt = now
        });
        _db.AuditLogs.Add(new AuditLog
        {
            Id = Guid.NewGuid(),
            OperatorId = actor.UserId,
            OperatorUsername = actor.Username,
            OperatorName = actor.Name,
            Action = AuditActions.ImportDiagram,
            Target = title,
            CreatedAt = now
        });

        await _db.SaveChangesAsync(ct);

        var caps = DiagramAccessGuard.BuildCapabilities(actor, "owner", 1);
        return new DiagramDetailDto(
            diagram.Id,
            diagram.Title,
            diagram.Theme,
            folder?.Id,
            folder?.Name,
            new UserSummaryDto(actor.UserId, actor.Username, actor.Name),
            true,
            "owner",
            caps.CanEdit,
            caps,
            1,
            rawBytes.Length,
            true,
            null,
            0,
            0,
            rawXml,
            now,
            now);
    }

    public async Task<DiagramDetailDto> GetDiagramDetailAsync(
        AuthenticatedUserContext actor,
        Guid diagramId,
        CancellationToken ct = default)
    {
        var now = _clock.UtcNow;
        var row = await _db.Diagrams
            .AsNoTracking()
            .Where(d => d.Id == diagramId && d.DeletedAt == null)
            .Select(d => new
            {
                d.Id,
                d.Title,
                d.Theme,
                d.FolderId,
                FolderName = d.Folder != null ? d.Folder.Name : null,
                d.OwnerId,
                OwnerUsername = d.Owner.Username,
                OwnerName = d.Owner.Name,
                CollabAccess = d.Collaborators
                    .Where(c => c.UserId == actor.UserId)
                    .Select(c => c.Access)
                    .FirstOrDefault(),
                d.CurrentVersion,
                d.SizeBytes,
                d.ShowGrid,
                d.Thumbnail,
                ActiveShareCount = d.OwnerId == actor.UserId
                    ? d.ShareLinks.Count(l => l.RevokedAt == null && (l.ExpiresAt == null || l.ExpiresAt > now))
                    : 0,
                CollaboratorCount = d.OwnerId == actor.UserId
                    ? d.Collaborators.Count
                    : 0,
                XmlContent = d.CurrentVersion >= 1 &&
                             (d.OwnerId == actor.UserId || (!actor.IsAdmin && d.Collaborators.Any(c => c.UserId == actor.UserId)))
                    ? _db.DiagramContents
                        .Where(c => c.DiagramId == d.Id)
                        .Select(c => c.XmlContent)
                        .FirstOrDefault()
                    : null,
                d.CreatedAt,
                d.UpdatedAt
            })
            .FirstOrDefaultAsync(ct);

        if (row is null)
        {
            throw AppException.NotFound("目标流程图不存在或已移入回收站。");
        }

        string? access = null;
        if (actor.IsActive)
        {
            if (row.OwnerId == actor.UserId)
            {
                access = "owner";
            }
            else if (!actor.IsAdmin)
            {
                access = row.CollabAccess;
            }
        }

        if (access is null)
        {
            throw AppException.Forbidden("当前账号没有访问该流程图的权限。", ErrorCodes.ResourceAccessDenied);
        }

        var isOwner = access == "owner";
        var caps = DiagramAccessGuard.BuildCapabilities(actor, access, row.CurrentVersion);

        return new DiagramDetailDto(
            row.Id,
            row.Title,
            row.Theme,
            isOwner ? row.FolderId : null,
            isOwner ? row.FolderName : null,
            new UserSummaryDto(row.OwnerId, row.OwnerUsername, row.OwnerName),
            isOwner,
            access,
            caps.CanEdit,
            caps,
            row.CurrentVersion,
            row.SizeBytes,
            row.ShowGrid,
            row.Thumbnail,
            isOwner ? row.ActiveShareCount : 0,
            isOwner ? row.CollaboratorCount : 0,
            row.XmlContent,
            row.CreatedAt,
            row.UpdatedAt);
    }

    /// <summary>
    /// B3, D1, P1, R6, R7, R10：行锁下执行并发版本检测、原样存储 XML、更新封面并滚动裁剪最近 20 版。
    /// </summary>
    public async Task<SaveDiagramContentResponse> SaveContentAsync(
        AuthenticatedUserContext actor,
        Guid diagramId,
        SaveDiagramContentRequest request,
        CancellationToken ct = default)
    {
        if (request.BaseVersion < 0)
        {
            throw AppException.FieldError("baseVersion", "基础版本号无效。");
        }

        if (request.Xml is null)
        {
            throw AppException.FieldError("xml", "流程图内容不能为空。");
        }

        var xmlBytes = StrictUtf8.GetByteCount(request.Xml);
        if (xmlBytes == 0)
        {
            throw AppException.FieldError("xml", "流程图内容不能为空。");
        }
        if (xmlBytes > DomainLimits.MaxXmlBytes)
        {
            throw AppException.PayloadTooLarge("流程图内容不能超过 5 MB 上限。");
        }

        ValidateThumbnail(request.Thumbnail);

        await using var tx = await _db.BeginTransactionAsync(ct);

        var locked = await _db.LockDiagramForUpdateAsync(diagramId, ct);
        if (locked is null || locked.DeletedAt.HasValue)
        {
            throw AppException.NotFound("目标流程图不存在或已被移入回收站，无法继续保存。");
        }

        var access = await _guard.ResolveActiveAccessAsync(actor, locked, ct);
        if (access is null)
        {
            throw AppException.Forbidden("当前账号无权编辑或保存该流程图。", ErrorCodes.ResourceAccessDenied);
        }
        _guard.EnsureEditPermissionForAccess(actor, access);

        // R6：并发保存冲突检测（零写入并返回 409 VERSION_CONFLICT）
        if (request.BaseVersion != locked.CurrentVersion && !request.ForceOverwrite)
        {
            var lastAuthorName = await _db.DiagramVersions
                .AsNoTracking()
                .Where(v => v.DiagramId == diagramId && v.VersionNumber == locked.CurrentVersion)
                .Select(v => v.Author.Name)
                .FirstOrDefaultAsync(ct) ?? "其他协作者";

            var details = new VersionConflictDetailsDto(
                request.BaseVersion,
                locked.CurrentVersion,
                locked.UpdatedAt,
                lastAuthorName);

            throw AppException.Conflict(
                $"当前画布基于 v{request.BaseVersion}，系统最新已保存至 v{locked.CurrentVersion}。请选择放弃修改并载入最新版，或确认覆盖保存为新版本。",
                ErrorCodes.VersionConflict,
                details);
        }

        var now = _clock.UtcNow;
        var nextVersion = locked.CurrentVersion + 1;
        var nextShowGrid = request.ShowGrid ?? locked.ShowGrid;
        var nextThumb = request.Thumbnail ?? locked.Thumbnail;

        var existingContent = await _db.DiagramContents.FirstOrDefaultAsync(c => c.DiagramId == diagramId, ct);
        if (existingContent is null)
        {
            _db.DiagramContents.Add(new DiagramContent
            {
                DiagramId = diagramId,
                XmlContent = request.Xml,
                UpdatedAt = now
            });
        }
        else
        {
            existingContent.XmlContent = request.Xml;
            existingContent.UpdatedAt = now;
        }

        _db.DiagramVersions.Add(new DiagramVersion
        {
            Id = Guid.NewGuid(),
            DiagramId = diagramId,
            VersionNumber = nextVersion,
            AuthorId = actor.UserId,
            SizeBytes = xmlBytes,
            ShowGrid = nextShowGrid,
            Thumbnail = nextThumb,
            XmlContent = request.Xml,
            IsRollback = false,
            CreatedAt = now
        });

        locked.CurrentVersion = nextVersion;
        locked.SizeBytes = xmlBytes;
        locked.ShowGrid = nextShowGrid;
        locked.Thumbnail = nextThumb;
        locked.UpdatedAt = now;

        _db.AuditLogs.Add(new AuditLog
        {
            Id = Guid.NewGuid(),
            OperatorId = actor.UserId,
            OperatorUsername = actor.Username,
            OperatorName = actor.Name,
            Action = AuditActions.SaveDiagram,
            Target = locked.Title,
            CreatedAt = now
        });

        await _db.SaveChangesAsync(ct);

        // R7：仅保留最近 20 版快照，按版本号淘汰更早记录（不影响独立表 share_snapshots）
        await TrimHistoryVersionsAsync(diagramId, ct);

        await tx.CommitAsync(ct);

        return new SaveDiagramContentResponse(diagramId, nextVersion, xmlBytes, nextShowGrid, now);
    }

    public async Task<DiagramSummaryDto> RenameDiagramAsync(
        AuthenticatedUserContext actor,
        Guid diagramId,
        RenameDiagramRequest request,
        CancellationToken ct = default)
    {
        var title = ValidateTitle(request.Title);
        var diagram = await _guard.EnsureActiveOwnerAsync(actor, diagramId, PermissionCodes.DiagramEditOwn, ct);
        await EnsureNoDuplicateActiveTitleAsync(actor.UserId, title, excludeDiagramId: diagram.Id, DefaultDuplicateTitleMessage, ct);
        var now = _clock.UtcNow;

        diagram.Title = title;
        diagram.UpdatedAt = now;

        _db.AuditLogs.Add(new AuditLog
        {
            Id = Guid.NewGuid(),
            OperatorId = actor.UserId,
            OperatorUsername = actor.Username,
            OperatorName = actor.Name,
            Action = AuditActions.RenameDiagram,
            Target = title,
            CreatedAt = now
        });

        await _db.SaveChangesAsync(ct);
        return await BuildOwnerSummaryAsync(actor, diagram, ct);
    }

    public async Task<DiagramSummaryDto> MoveDiagramFolderAsync(
        AuthenticatedUserContext actor,
        Guid diagramId,
        MoveDiagramFolderRequest request,
        CancellationToken ct = default)
    {
        var diagram = await _guard.EnsureActiveOwnerAsync(actor, diagramId, PermissionCodes.DiagramEditOwn, ct);
        var folder = await ValidateOwnedFolderIfPresentAsync(actor.UserId, request.FolderId, ct);
        var now = _clock.UtcNow;

        diagram.FolderId = folder?.Id;
        diagram.Folder = folder;
        diagram.UpdatedAt = now;

        _db.AuditLogs.Add(new AuditLog
        {
            Id = Guid.NewGuid(),
            OperatorId = actor.UserId,
            OperatorUsername = actor.Username,
            OperatorName = actor.Name,
            Action = AuditActions.MoveDiagram,
            Target = diagram.Title,
            CreatedAt = now
        });

        await _db.SaveChangesAsync(ct);
        return await BuildOwnerSummaryAsync(actor, diagram, ct);
    }

    public async Task<DiagramDetailDto> CopyDiagramAsync(
        AuthenticatedUserContext actor,
        Guid diagramId,
        CopyDiagramRequest? request,
        CancellationToken ct = default)
    {
        if (!actor.HasPermission(PermissionCodes.DiagramCreate))
        {
            throw AppException.Forbidden("当前角色未启用新建流程图的权限，无法另存副本。", ErrorCodes.PermissionDenied);
        }

        var (source, _) = await _guard.EnsureCanEditActiveAsync(actor, diagramId, ct);
        var targetFolder = await ValidateOwnedFolderIfPresentAsync(actor.UserId, request?.FolderId, ct);

        string title;
        if (!string.IsNullOrWhiteSpace(request?.Title))
        {
            title = ValidateTitle(request.Title);
            await EnsureNoDuplicateActiveTitleAsync(actor.UserId, title, excludeDiagramId: null, DefaultDuplicateTitleMessage, ct);
        }
        else
        {
            var activeOwnedTitles = (await _db.Diagrams
                    .AsNoTracking()
                    .Where(d => d.OwnerId == actor.UserId && d.DeletedAt == null)
                    .Select(d => d.Title)
                    .ToListAsync(ct))
                .Select(t => t.Trim())
                .ToHashSet(StringComparer.Ordinal);

            title = BuildSmartCopyTitle(source.Title, activeOwnedTitles);
        }

        var sourceXml = source.CurrentVersion >= 1
            ? await _db.DiagramContents
                .AsNoTracking()
                .Where(c => c.DiagramId == source.Id)
                .Select(c => c.XmlContent)
                .FirstOrDefaultAsync(ct)
            : null;

        var now = _clock.UtcNow;
        var hasContent = sourceXml is not null;
        var copyBytes = hasContent ? StrictUtf8.GetByteCount(sourceXml!) : 0;
        var copyVersion = hasContent ? 1 : 0;
        var copyId = Guid.NewGuid();

        var copy = new Diagram
        {
            Id = copyId,
            Title = title,
            OwnerId = actor.UserId,
            CreatorId = actor.UserId,
            FolderId = targetFolder?.Id,
            CurrentVersion = copyVersion,
            SizeBytes = copyBytes,
            ShowGrid = source.ShowGrid,
            Theme = targetFolder?.Theme ?? source.Theme,
            Thumbnail = hasContent ? source.Thumbnail : null,
            CreatedAt = now,
            UpdatedAt = now
        };

        _db.Diagrams.Add(copy);
        if (hasContent)
        {
            _db.DiagramContents.Add(new DiagramContent
            {
                DiagramId = copyId,
                XmlContent = sourceXml!,
                UpdatedAt = now
            });
            _db.DiagramVersions.Add(new DiagramVersion
            {
                Id = Guid.NewGuid(),
                DiagramId = copyId,
                VersionNumber = 1,
                AuthorId = actor.UserId,
                SizeBytes = copyBytes,
                ShowGrid = copy.ShowGrid,
                Thumbnail = copy.Thumbnail,
                XmlContent = sourceXml!,
                CreatedAt = now
            });
        }

        _db.AuditLogs.Add(new AuditLog
        {
            Id = Guid.NewGuid(),
            OperatorId = actor.UserId,
            OperatorUsername = actor.Username,
            OperatorName = actor.Name,
            Action = AuditActions.CopyDiagram,
            Target = title,
            CreatedAt = now
        });

        await _db.SaveChangesAsync(ct);

        var caps = DiagramAccessGuard.BuildCapabilities(actor, "owner", copyVersion);
        return new DiagramDetailDto(
            copy.Id,
            copy.Title,
            copy.Theme,
            targetFolder?.Id,
            targetFolder?.Name,
            new UserSummaryDto(actor.UserId, actor.Username, actor.Name),
            true,
            "owner",
            caps.CanEdit,
            caps,
            copyVersion,
            copyBytes,
            copy.ShowGrid,
            copy.Thumbnail,
            0,
            0,
            sourceXml,
            now,
            now);
    }

    public async Task<(string FileName, byte[] RawUtf8Bytes)> ExportRawDrawioAsync(
        AuthenticatedUserContext actor,
        Guid diagramId,
        CancellationToken ct = default)
    {
        var (diagram, _) = await _guard.EnsureCanEditActiveAsync(actor, diagramId, ct);
        if (diagram.CurrentVersion == 0)
        {
            throw AppException.BadRequest("该流程图尚未保存任何版本，请先保存后再导出。", ErrorCodes.DiagramNotSaved);
        }

        var xml = await _db.DiagramContents
            .AsNoTracking()
            .Where(c => c.DiagramId == diagram.Id)
            .Select(c => c.XmlContent)
            .FirstOrDefaultAsync(ct)
            ?? throw AppException.BadRequest("未找到已保存的流程图内容。", ErrorCodes.DiagramNotSaved);

        var safeTitle = string.Concat(diagram.Title.Split(Path.GetInvalidFileNameChars())).Trim();
        if (string.IsNullOrEmpty(safeTitle)) safeTitle = "diagram";

        return ($"{safeTitle}.drawio", StrictUtf8.GetBytes(xml));
    }

    /// <summary>
    /// B6 & R8：移入回收站，原子撤销名下全部分享链接并清理固定分享副本，保留协作者记录以便还原时自动恢复。
    /// </summary>
    public async Task MoveToRecycleBinAsync(
        AuthenticatedUserContext actor,
        Guid diagramId,
        CancellationToken ct = default)
    {
        var diagram = await _guard.EnsureActiveOwnerAsync(actor, diagramId, PermissionCodes.DiagramDeleteOwn, ct);
        await using var tx = await _db.BeginTransactionAsync(ct);
        var now = _clock.UtcNow;

        diagram.DeletedAt = now;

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
            Action = AuditActions.MoveToRecycleBin,
            Target = diagram.Title,
            CreatedAt = now
        });

        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    public async Task TrimHistoryVersionsAsync(Guid diagramId, CancellationToken ct)
    {
        var expiredIds = await _db.DiagramVersions
            .Where(v => v.DiagramId == diagramId)
            .OrderByDescending(v => v.VersionNumber)
            .Skip(DomainLimits.MaxRetainedVersions)
            .Select(v => v.Id)
            .ToListAsync(ct);

        if (expiredIds.Count > 0)
        {
            await _db.DiagramVersions
                .Where(v => expiredIds.Contains(v.Id))
                .ExecuteDeleteAsync(ct);
        }
    }

    public static void ValidateThumbnail(string? thumbnail)
    {
        if (string.IsNullOrEmpty(thumbnail)) return;
        if (!thumbnail.StartsWith("data:image/svg+xml", StringComparison.OrdinalIgnoreCase) &&
            !thumbnail.StartsWith("data:image/png", StringComparison.OrdinalIgnoreCase))
        {
            throw AppException.FieldError("thumbnail", "封面缩略图仅支持 SVG 或 PNG Data URL 格式。");
        }
        if (Encoding.UTF8.GetByteCount(thumbnail) > DomainLimits.MaxThumbnailBytes)
        {
            throw AppException.FieldError("thumbnail", "封面缩略图大小不能超过 256 KB。");
        }
    }

    public async Task EnsureNoDuplicateActiveTitleAsync(
        Guid ownerId,
        string normalizedTitle,
        Guid? excludeDiagramId,
        string conflictMessage,
        CancellationToken ct = default)
    {
        var query = _db.Diagrams
            .AsNoTracking()
            .Where(d => d.OwnerId == ownerId && d.DeletedAt == null);

        if (excludeDiagramId.HasValue)
        {
            var excludeId = excludeDiagramId.Value;
            query = query.Where(d => d.Id != excludeId);
        }

        var exists = await query.AnyAsync(d => d.Title.Trim() == normalizedTitle, ct);
        if (exists)
        {
            throw AppException.Conflict(conflictMessage);
        }
    }

    public static string ExtractCopyBaseTitle(string? sourceTitle)
    {
        var current = (sourceTitle ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(current))
        {
            return "未命名流程图";
        }

        while (true)
        {
            var match = TrailingCopySuffixRegex().Match(current);
            if (!match.Success)
            {
                break;
            }

            var candidate = current[..match.Index].TrimEnd();
            if (string.IsNullOrWhiteSpace(candidate))
            {
                break;
            }

            current = candidate;
        }

        return current;
    }

    public static string BuildSmartCopyTitle(string? sourceTitle, IReadOnlySet<string> activeOwnedTitles)
    {
        var baseTitle = ExtractCopyBaseTitle(sourceTitle);
        for (var n = 2; ; n++)
        {
            var suffix = $" ({n})";
            var maxBaseLength = MaxDiagramTitleLength - suffix.Length;
            var prefix = baseTitle.Length > maxBaseLength
                ? baseTitle[..maxBaseLength].TrimEnd()
                : baseTitle;
            var candidate = $"{prefix}{suffix}";
            if (!activeOwnedTitles.Contains(candidate))
            {
                return candidate;
            }
        }
    }

    private static string ValidateTitle(string? rawTitle)
    {
        var title = (rawTitle ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(title) || title.Length > MaxDiagramTitleLength)
        {
            throw AppException.FieldError("title", "流程图名称不能为空，且长度不能超过 100 个字符。");
        }
        return title;
    }

    private async Task<Folder?> ValidateOwnedFolderIfPresentAsync(Guid ownerId, Guid? folderId, CancellationToken ct)
    {
        if (!folderId.HasValue) return null;
        var folder = await _db.Folders.FirstOrDefaultAsync(f => f.Id == folderId.Value, ct);
        if (folder is null || folder.OwnerId != ownerId)
        {
            throw AppException.NotFound("所选文件夹不存在或不属于当前账号。");
        }
        return folder;
    }

    public async Task<DiagramSummaryDto> BuildOwnerSummaryAsync(
        AuthenticatedUserContext actor,
        Diagram diagram,
        CancellationToken ct)
    {
        var now = _clock.UtcNow;
        var counts = await _db.Diagrams
            .AsNoTracking()
            .Where(d => d.Id == diagram.Id)
            .Select(d => new
            {
                ActiveLinks = d.ShareLinks.Count(l => l.RevokedAt == null && (l.ExpiresAt == null || l.ExpiresAt > now)),
                CollabCount = d.Collaborators.Count,
                FolderName = d.Folder != null ? d.Folder.Name : null
            })
            .FirstOrDefaultAsync(ct);

        var activeLinks = counts?.ActiveLinks ?? 0;
        var collabCount = counts?.CollabCount ?? 0;
        var folderName = diagram.FolderId.HasValue
            ? (diagram.Folder?.Name ?? counts?.FolderName)
            : null;

        return new DiagramSummaryDto(
            diagram.Id,
            diagram.Title,
            diagram.Theme,
            diagram.FolderId,
            folderName,
            new UserSummaryDto(actor.UserId, actor.Username, actor.Name),
            true,
            "owner",
            actor.HasPermission(PermissionCodes.DiagramEditOwn),
            diagram.CurrentVersion,
            diagram.SizeBytes,
            diagram.ShowGrid,
            diagram.Thumbnail,
            activeLinks,
            collabCount,
            diagram.CreatedAt,
            diagram.UpdatedAt);
    }

    private sealed record DiagramListRow(
        Guid Id,
        string Title,
        string Theme,
        Guid? FolderId,
        string? FolderName,
        Guid OwnerId,
        string OwnerUsername,
        string OwnerName,
        string? CollabAccess,
        int CurrentVersion,
        int SizeBytes,
        bool ShowGrid,
        string? Thumbnail,
        int ActiveShareCount,
        int CollaboratorCount,
        DateTimeOffset CreatedAt,
        DateTimeOffset UpdatedAt);
}
