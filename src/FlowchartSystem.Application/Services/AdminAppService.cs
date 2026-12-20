using System.Globalization;
using System.Text.RegularExpressions;
using FlowchartSystem.Application.Abstractions;
using FlowchartSystem.Application.Common;
using FlowchartSystem.Application.DTOs;
using FlowchartSystem.Domain.Constants;
using FlowchartSystem.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FlowchartSystem.Application.Services;

public partial class AdminAppService
{
    private static readonly TimeSpan ShanghaiOffset = TimeSpan.FromHours(8);

    [GeneratedRegex("^[a-z0-9_]{3,24}$")]
    private static partial Regex UsernameRegex();

    private readonly IAppDbContext _db;
    private readonly IPasswordHasher _passwordHasher;
    private readonly IRolePermissionCache _rolePermissionCache;
    private readonly IClock _clock;

    public AdminAppService(
        IAppDbContext db,
        IPasswordHasher passwordHasher,
        IRolePermissionCache rolePermissionCache,
        IClock clock)
    {
        _db = db;
        _passwordHasher = passwordHasher;
        _rolePermissionCache = rolePermissionCache;
        _clock = clock;
    }

    public async Task<AdminUsersPagedResponse> ListUsersAsync(
        string? keyword,
        string? status,
        string? role,
        int page = 1,
        int pageSize = 8,
        CancellationToken ct = default)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize <= 0 ? 8 : pageSize, 1, 100);

        var metrics = await _db.Roles
            .AsNoTracking()
            .Where(r => r.Code == RoleCodes.Admin)
            .Select(_ => new
            {
                TotalCount = _db.Users.Count(),
                ActiveCount = _db.Users.Count(u => u.IsActive),
                AdminCount = _db.Users.Count(u => u.UserRoles.Any(ur => ur.RoleCode == RoleCodes.Admin))
            })
            .FirstOrDefaultAsync(ct);

        var totalCount = metrics?.TotalCount ?? 0;
        var activeCount = metrics?.ActiveCount ?? 0;
        var inactiveCount = totalCount - activeCount;
        var adminCount = metrics?.AdminCount ?? 0;

        var query = _db.Users
            .AsNoTracking()
            .Include(u => u.UserRoles)
            .AsQueryable();

        if (!string.IsNullOrWhiteSpace(keyword))
        {
            var term = keyword.Trim().ToLowerInvariant();
            query = query.Where(u => u.Username.ToLower().Contains(term) || u.Name.ToLower().Contains(term));
        }

        if (!string.IsNullOrWhiteSpace(status))
        {
            var st = status.Trim().ToLowerInvariant();
            if (st == "active") query = query.Where(u => u.IsActive);
            else if (st == "inactive") query = query.Where(u => !u.IsActive);
        }

        if (!string.IsNullOrWhiteSpace(role))
        {
            var rc = role.Trim();
            if (string.Equals(rc, RoleCodes.Admin, StringComparison.OrdinalIgnoreCase))
            {
                query = query.Where(u => u.UserRoles.Any(r => r.RoleCode == RoleCodes.Admin));
            }
            else if (string.Equals(rc, RoleCodes.User, StringComparison.OrdinalIgnoreCase))
            {
                query = query.Where(u => !u.UserRoles.Any(r => r.RoleCode == RoleCodes.Admin));
            }
        }

        var filteredTotal = await query.CountAsync(ct);
        var users = await query
            .OrderBy(u => u.CreatedAt)
            .ThenBy(u => u.Username)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);

        var items = users.Select(ToAdminUserDto).ToList();
        var totalPages = Math.Max(1, (int)Math.Ceiling(filteredTotal / (double)pageSize));

        return new AdminUsersPagedResponse(
            new AdminUserSummaryMetricsDto(totalCount, activeCount, inactiveCount, adminCount),
            items,
            filteredTotal,
            page,
            pageSize,
            totalPages);
    }

    public async Task<AdminUserDto> CreateUserAsync(
        AuthenticatedUserContext actor,
        AdminCreateUserRequest request,
        CancellationToken ct = default)
    {
        var username = (request.Username ?? string.Empty).Trim().ToLowerInvariant();
        if (!UsernameRegex().IsMatch(username))
        {
            throw AppException.FieldError("username", "登录账号须为 3 至 24 位小写英文字母、数字或下划线。");
        }

        var name = (request.Name ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(name) || name.Length > 24)
        {
            throw AppException.FieldError("name", "显示姓名不能为空，且长度不能超过 24 个字符。");
        }

        var password = request.Password ?? string.Empty;
        if (password.Length is < 8 or > 64)
        {
            throw AppException.FieldError("password", "初始登录密码长度须在 8 至 64 个字符之间。");
        }

        var normalizedRoles = NormalizeAssignedUserRoles(request.Roles ?? [RoleCodes.User]);

        var duplicate = await _db.Users.AnyAsync(u => u.Username.ToLower() == username, ct);
        if (duplicate)
        {
            throw AppException.Conflict("该登录账号已存在，请更换其他账号名。");
        }

        var now = _clock.UtcNow;
        var (hash, salt) = _passwordHasher.HashPassword(password);

        var user = new User
        {
            Id = Guid.NewGuid(),
            Username = username,
            Name = name,
            PasswordHash = hash,
            PasswordSalt = salt,
            IsActive = true,
            DefaultShowGrid = true,
            CreatedAt = now,
            UpdatedAt = now
        };

        foreach (var rc in normalizedRoles)
        {
            user.UserRoles.Add(new UserRole
            {
                UserId = user.Id,
                RoleCode = rc,
                AssignedAt = now
            });
        }

        _db.Users.Add(user);
        _db.AuditLogs.Add(new AuditLog
        {
            Id = Guid.NewGuid(),
            OperatorId = actor.UserId,
            OperatorUsername = actor.Username,
            OperatorName = actor.Name,
            Action = AuditActions.CreateUser,
            Target = $"{user.Name}（@{user.Username}）",
            CreatedAt = now
        });

        await _db.SaveChangesAsync(ct);
        return ToAdminUserDto(user);
    }

    public async Task<AdminUserDto> UpdateUserStatusAsync(
        AuthenticatedUserContext actor,
        Guid userId,
        AdminUpdateUserStatusRequest request,
        CancellationToken ct = default)
    {
        if (userId == actor.UserId && !request.IsActive)
        {
            throw AppException.BadRequest("不能停用当前登录的账号。", ErrorCodes.SelfOperationForbidden);
        }

        var user = await _db.Users
            .Include(u => u.UserRoles)
            .FirstOrDefaultAsync(u => u.Id == userId, ct)
            ?? throw AppException.NotFound("目标用户不存在。");

        var now = _clock.UtcNow;
        user.IsActive = request.IsActive;
        user.UpdatedAt = now;

        // T5：停用账号时立即吊销其全部活跃登录令牌
        if (!request.IsActive)
        {
            await _db.UserSessions
                .Where(s => s.UserId == user.Id && s.RevokedAt == null)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.RevokedAt, now), ct);
        }

        _db.AuditLogs.Add(new AuditLog
        {
            Id = Guid.NewGuid(),
            OperatorId = actor.UserId,
            OperatorUsername = actor.Username,
            OperatorName = actor.Name,
            Action = request.IsActive ? AuditActions.EnableUser : AuditActions.DisableUser,
            Target = $"{user.Name}（@{user.Username}）",
            CreatedAt = now
        });

        await _db.SaveChangesAsync(ct);
        return ToAdminUserDto(user);
    }

    public async Task ResetUserPasswordAsync(
        AuthenticatedUserContext actor,
        Guid userId,
        AdminResetPasswordRequest request,
        CancellationToken ct = default)
    {
        var newPwd = request.NewPassword ?? string.Empty;
        if (newPwd.Length is < 8 or > 64)
        {
            throw AppException.FieldError("newPassword", "重置密码长度须在 8 至 64 个字符之间。");
        }

        var user = await _db.Users.FirstOrDefaultAsync(u => u.Id == userId, ct)
                   ?? throw AppException.NotFound("目标用户不存在。");

        var now = _clock.UtcNow;
        var (hash, salt) = _passwordHasher.HashPassword(newPwd);
        user.PasswordHash = hash;
        user.PasswordSalt = salt;
        user.UpdatedAt = now;

        // T5：重置密码后立即吊销该用户全部活跃会话（倘若管理员重置的是自身以外账号立即踢下线）
        if (user.Id != actor.UserId)
        {
            await _db.UserSessions
                .Where(s => s.UserId == user.Id && s.RevokedAt == null)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.RevokedAt, now), ct);
        }

        _db.AuditLogs.Add(new AuditLog
        {
            Id = Guid.NewGuid(),
            OperatorId = actor.UserId,
            OperatorUsername = actor.Username,
            OperatorName = actor.Name,
            Action = AuditActions.ResetPassword,
            Target = $"{user.Name}（@{user.Username}）",
            CreatedAt = now
        });

        await _db.SaveChangesAsync(ct);
    }

    public async Task<AdminUserDto> AssignUserRolesAsync(
        AuthenticatedUserContext actor,
        Guid userId,
        AdminAssignRolesRequest request,
        CancellationToken ct = default)
    {
        var desiredRoles = NormalizeAssignedUserRoles(request.Roles);

        if (userId == actor.UserId && !desiredRoles.Contains(RoleCodes.Admin))
        {
            throw AppException.BadRequest("不能移除当前登录账号的系统管理员权限。", ErrorCodes.SelfOperationForbidden);
        }

        var user = await _db.Users
            .Include(u => u.UserRoles)
            .FirstOrDefaultAsync(u => u.Id == userId, ct)
            ?? throw AppException.NotFound("目标用户不存在。");

        var now = _clock.UtcNow;
        _db.UserRoles.RemoveRange(user.UserRoles);
        user.UserRoles.Clear();

        foreach (var rc in desiredRoles)
        {
            user.UserRoles.Add(new UserRole
            {
                UserId = user.Id,
                RoleCode = rc,
                AssignedAt = now
            });
        }

        user.UpdatedAt = now;

        _db.AuditLogs.Add(new AuditLog
        {
            Id = Guid.NewGuid(),
            OperatorId = actor.UserId,
            OperatorUsername = actor.Username,
            OperatorName = actor.Name,
            Action = AuditActions.AssignRoles,
            Target = $"{user.Name}（@{user.Username}）",
            CreatedAt = now
        });

        await _db.SaveChangesAsync(ct);
        return ToAdminUserDto(user);
    }

    public async Task<AdminRolesMatrixResponse> GetRolesMatrixAsync(CancellationToken ct = default)
    {
        var roles = await _db.Roles.AsNoTracking().ToListAsync(ct);
        var enabledMap = await _db.RolePermissions
            .AsNoTracking()
            .Where(rp => rp.IsEnabled)
            .ToListAsync(ct);

        var roleOrder = new[] { RoleCodes.Guest, RoleCodes.User, RoleCodes.Admin };
        var roleDtos = roleOrder.Select(code =>
        {
            var role = roles.First(r => r.Code == code);
            var enabled = PermissionCodes.Catalog
                .Where(p => enabledMap.Any(rp => rp.RoleCode == code && rp.PermissionCode == p.Code))
                .Select(p => p.Code)
                .ToList();
            return new RoleConfigDto(role.Code, role.Name, role.Description, true, enabled);
        }).ToList();

        var catalogDtos = PermissionCodes.Catalog
            .Select(p => new PermissionCatalogItemDto(p.Code, p.Name, p.GroupName, p.AssignableRoles))
            .ToList();

        return new AdminRolesMatrixResponse(roleDtos, catalogDtos);
    }

    public async Task<AdminUpdateRolePermissionsResponse> UpdateRolePermissionsAsync(
        AuthenticatedUserContext actor,
        string roleCode,
        AdminUpdateRolePermissionsRequest request,
        CancellationToken ct = default)
    {
        var role = await _db.Roles.FirstOrDefaultAsync(r => r.Code == roleCode, ct)
                   ?? throw AppException.NotFound("指定的系统角色不存在。");

        var requested = (request.EnabledPermissions ?? [])
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Select(p => p.Trim())
            .Distinct()
            .ToHashSet();

        // A4 矩阵空白格禁授红线：凡不在该角色勾选范围内的权限点一律 422 拒绝
        foreach (var perm in requested)
        {
            if (!PermissionCodes.IsAssignableToRole(role.Code, perm))
            {
                var permName = PermissionCodes.Catalog.FirstOrDefault(p => p.Code == perm)?.Name;
                throw AppException.Unprocessable(
                    permName is null
                        ? "该角色不支持分配此项功能权限。"
                        : $"该角色不支持分配「{permName}」功能权限。");
            }
        }

        if (role.Code == RoleCodes.Admin && !requested.Contains(PermissionCodes.AdminUserManage))
        {
            throw AppException.BadRequest(
                "不能关闭系统管理员的「用户与角色权限管理」权限。",
                ErrorCodes.SelfOperationForbidden);
        }

        var rolePermRows = await _db.RolePermissions
            .Include(rp => rp.Permission)
            .Where(rp => rp.RoleCode == role.Code)
            .ToListAsync(ct);

        var now = _clock.UtcNow;
        foreach (var row in rolePermRows)
        {
            var shouldEnable = requested.Contains(row.PermissionCode);
            if (row.IsEnabled != shouldEnable)
            {
                row.IsEnabled = shouldEnable;
                row.UpdatedAt = now;

                _db.AuditLogs.Add(new AuditLog
                {
                    Id = Guid.NewGuid(),
                    OperatorId = actor.UserId,
                    OperatorUsername = actor.Username,
                    OperatorName = actor.Name,
                    Action = shouldEnable ? AuditActions.EnableRolePermission : AuditActions.DisableRolePermission,
                    Target = $"{role.Name} · {row.Permission.Name}",
                    CreatedAt = now
                });
            }
        }

        await _db.SaveChangesAsync(ct);
        _rolePermissionCache.Invalidate();

        var orderedEnabled = PermissionCodes.Catalog
            .Where(p => requested.Contains(p.Code))
            .Select(p => p.Code)
            .ToList();

        return new AdminUpdateRolePermissionsResponse(role.Code, orderedEnabled);
    }

    /// <summary>
    /// N1 & P1 物理隔离红线：仅从 diagrams 与 users 投影基础元数据列，绝不读取 XML 或 Thumbnail。
    /// </summary>
    public async Task<PagedResult<AdminDiagramMetadataDto>> ListDiagramMetadataAsync(
        string? keyword,
        string? status,
        int page = 1,
        int pageSize = 8,
        CancellationToken ct = default)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize <= 0 ? 8 : pageSize, 1, 100);
        var recycleCutoff = _clock.UtcNow.AddDays(-DomainLimits.RecycleRetentionDays);

        var query = _db.Diagrams
            .AsNoTracking()
            .Where(d => d.DeletedAt == null || d.DeletedAt > recycleCutoff);

        if (!string.IsNullOrWhiteSpace(keyword))
        {
            var term = keyword.Trim().ToLowerInvariant();
            query = query.Where(d =>
                d.Title.ToLower().Contains(term) ||
                d.Creator.Name.ToLower().Contains(term) ||
                d.Creator.Username.ToLower().Contains(term));
        }

        if (!string.IsNullOrWhiteSpace(status))
        {
            var st = status.Trim().ToLowerInvariant();
            if (st == "active") query = query.Where(d => d.DeletedAt == null);
            else if (st == "recycled") query = query.Where(d => d.DeletedAt != null);
        }

        var total = await query.CountAsync(ct);
        var items = await query
            .OrderByDescending(d => d.UpdatedAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(d => new AdminDiagramMetadataDto(
                d.Id,
                d.Title,
                d.Creator.Name,
                d.Creator.Username,
                d.DeletedAt == null ? "active" : "recycled",
                d.SizeBytes,
                d.CreatedAt,
                d.UpdatedAt))
            .ToListAsync(ct);

        return PagedResult<AdminDiagramMetadataDto>.Create(items, total, page, pageSize);
    }

    public async Task<PagedResult<AdminAuditLogDto>> ListAuditLogsAsync(
        string? operatorKeyword,
        string? targetKeyword,
        string? actionFilter,
        string? fromDate,
        string? toDate,
        int page = 1,
        int pageSize = 8,
        CancellationToken ct = default)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize <= 0 ? 8 : pageSize, 1, 100);

        DateTimeOffset? fromUtc = null;
        DateTimeOffset? toUtc = null;
        if (!string.IsNullOrWhiteSpace(fromDate))
        {
            if (!DateOnly.TryParseExact(fromDate.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var dFrom))
            {
                throw AppException.FieldError("from", "起始日期格式不正确，应为 YYYY-MM-DD。");
            }
            fromUtc = new DateTimeOffset(dFrom.ToDateTime(TimeOnly.MinValue), ShanghaiOffset).ToUniversalTime();
        }
        if (!string.IsNullOrWhiteSpace(toDate))
        {
            if (!DateOnly.TryParseExact(toDate.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var dTo))
            {
                throw AppException.FieldError("to", "结束日期格式不正确，应为 YYYY-MM-DD。");
            }
            toUtc = new DateTimeOffset(dTo.ToDateTime(TimeOnly.MaxValue), ShanghaiOffset).ToUniversalTime();
        }
        if (fromUtc.HasValue && toUtc.HasValue && fromUtc.Value > toUtc.Value)
        {
            throw AppException.FieldError("to", "结束日期不能早于起始日期。");
        }

        var query = _db.AuditLogs.AsNoTracking().AsQueryable();

        if (!string.IsNullOrWhiteSpace(operatorKeyword))
        {
            var op = operatorKeyword.Trim().ToLowerInvariant();
            query = query.Where(l =>
                l.OperatorName.ToLower().Contains(op) ||
                l.OperatorUsername.ToLower().Contains(op));
        }

        if (!string.IsNullOrWhiteSpace(targetKeyword))
        {
            var tg = targetKeyword.Trim().ToLowerInvariant();
            query = query.Where(l => l.Target.ToLower().Contains(tg) || l.Action.ToLower().Contains(tg));
        }

        if (!string.IsNullOrWhiteSpace(actionFilter))
        {
            var act = actionFilter.Trim();
            query = query.Where(l => l.Action == act);
        }

        if (fromUtc.HasValue) query = query.Where(l => l.CreatedAt >= fromUtc.Value);
        if (toUtc.HasValue) query = query.Where(l => l.CreatedAt <= toUtc.Value);

        var total = await query.CountAsync(ct);
        var items = await query
            .OrderByDescending(l => l.CreatedAt)
            .ThenByDescending(l => l.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(l => new AdminAuditLogDto(
                l.Id,
                l.OperatorId,
                l.OperatorName,
                l.OperatorUsername,
                l.Action,
                l.Target,
                l.CreatedAt))
            .ToListAsync(ct);

        return PagedResult<AdminAuditLogDto>.Create(items, total, page, pageSize);
    }

    private static List<string> NormalizeAssignedUserRoles(IReadOnlyList<string>? rawRoles)
    {
        if (rawRoles is null || rawRoles.Count == 0)
        {
            throw AppException.FieldError("roles", "用户账号必须包含注册用户基础角色。");
        }

        var cleaned = rawRoles
            .Where(r => !string.IsNullOrWhiteSpace(r))
            .Select(r => r.Trim())
            .Distinct()
            .ToList();

        if (cleaned.Any(r => r != RoleCodes.User && r != RoleCodes.Admin))
        {
            throw AppException.FieldError("roles", "仅支持为用户账号分配注册用户或系统管理员角色。");
        }

        // 管理员账号必须同时保留 User 与 Admin 双角色（2.1 / A5）
        if (cleaned.Contains(RoleCodes.Admin) && !cleaned.Contains(RoleCodes.User))
        {
            cleaned.Insert(0, RoleCodes.User);
        }

        if (!cleaned.Contains(RoleCodes.User))
        {
            throw AppException.FieldError("roles", "用户账号必须保留注册用户角色。");
        }

        return cleaned.OrderBy(r => r == RoleCodes.User ? 0 : 1).ToList();
    }

    private static AdminUserDto ToAdminUserDto(User u) =>
        new(
            u.Id,
            u.Username,
            u.Name,
            u.UserRoles
                .Select(r => r.RoleCode)
                .Distinct()
                .OrderBy(r => r == RoleCodes.User ? 0 : 1)
                .ToList(),
            u.IsActive,
            u.CreatedAt,
            u.UpdatedAt);
}
