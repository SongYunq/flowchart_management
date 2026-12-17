using FlowchartSystem.Application.Abstractions;
using FlowchartSystem.Application.Common;
using FlowchartSystem.Application.DTOs;
using FlowchartSystem.Domain.Constants;
using FlowchartSystem.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FlowchartSystem.Application.Services;

public class AuthAndUserAppService
{
    private static readonly TimeSpan SessionLifetime = TimeSpan.FromHours(24);

    private readonly IAppDbContext _db;
    private readonly IPasswordHasher _passwordHasher;
    private readonly ISessionTokenGenerator _tokenGenerator;
    private readonly IRolePermissionCache _rolePermissionCache;
    private readonly IClock _clock;

    public AuthAndUserAppService(
        IAppDbContext db,
        IPasswordHasher passwordHasher,
        ISessionTokenGenerator tokenGenerator,
        IRolePermissionCache rolePermissionCache,
        IClock clock)
    {
        _db = db;
        _passwordHasher = passwordHasher;
        _tokenGenerator = tokenGenerator;
        _rolePermissionCache = rolePermissionCache;
        _clock = clock;
    }

    public async Task<LoginResponse> LoginAsync(LoginRequest request, CancellationToken ct = default)
    {
        var username = (request.Username ?? string.Empty).Trim().ToLowerInvariant();
        var password = request.Password ?? string.Empty;

        if (string.IsNullOrEmpty(username) || string.IsNullOrEmpty(password))
        {
            throw AppException.BadRequest("请输入登录账号和密码。");
        }

        var user = await _db.Users
            .Include(u => u.UserRoles)
            .FirstOrDefaultAsync(u => u.Username.ToLower() == username, ct);

        if (user is null || !_passwordHasher.VerifyPassword(password, user.PasswordHash, user.PasswordSalt))
        {
            throw AppException.Unauthorized("账号或密码不正确。", ErrorCodes.InvalidCredentials);
        }

        if (!user.IsActive)
        {
            throw AppException.Forbidden("该账号已被停用，请联系系统管理员。", ErrorCodes.AccountDisabled);
        }

        var now = _clock.UtcNow;
        var expiresAt = now.Add(SessionLifetime);
        var (rawToken, tokenHash) = _tokenGenerator.GenerateSessionToken();

        _db.UserSessions.Add(new UserSession
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            TokenHash = tokenHash,
            CreatedAt = now,
            ExpiresAt = expiresAt
        });

        _db.AuditLogs.Add(new AuditLog
        {
            Id = Guid.NewGuid(),
            OperatorId = user.Id,
            OperatorUsername = user.Username,
            OperatorName = user.Name,
            Action = AuditActions.Login,
            Target = $"{user.Name}（@{user.Username}）",
            CreatedAt = now
        });

        await _db.SaveChangesAsync(ct);

        var currentUserDto = await BuildCurrentUserDtoAsync(user, ct);
        return new LoginResponse(rawToken, expiresAt, currentUserDto);
    }

    public async Task LogoutAsync(AuthenticatedUserContext actor, CancellationToken ct = default)
    {
        var now = _clock.UtcNow;
        await _db.UserSessions
            .Where(s => s.Id == actor.SessionId && s.RevokedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.RevokedAt, now), ct);
    }

    public Task<CurrentUserDto> GetCurrentUserAsync(AuthenticatedUserContext actor, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        if (!actor.IsActive)
        {
            throw AppException.Forbidden("该账号已被停用，请联系系统管理员。", ErrorCodes.AccountDisabled);
        }

        var roleCodes = actor.Roles
            .Distinct(StringComparer.Ordinal)
            .OrderBy(r => r == RoleCodes.User ? 0 : 1)
            .ThenBy(r => r, StringComparer.Ordinal)
            .ToList();

        var orderedPermissions = PermissionCodes.Catalog
            .Where(p => actor.EnabledPermissions.Contains(p.Code))
            .Select(p => p.Code)
            .ToList();

        return Task.FromResult(new CurrentUserDto(
            actor.UserId,
            actor.Username,
            actor.Name,
            roleCodes,
            orderedPermissions,
            actor.IsActive,
            new UserPreferencesDto(actor.DefaultShowGrid)));
    }

    public async Task<TokenRefreshResponse> ChangePasswordAsync(
        AuthenticatedUserContext actor,
        ChangePasswordRequest request,
        CancellationToken ct = default)
    {
        var currentPwd = request.CurrentPassword ?? string.Empty;
        var newPwd = request.NewPassword ?? string.Empty;

        if (string.IsNullOrEmpty(currentPwd))
        {
            throw AppException.FieldError("currentPassword", "请输入当前登录密码。");
        }

        if (newPwd.Length is < 8 or > 64)
        {
            throw AppException.FieldError("newPassword", "新密码长度须在 8 至 64 个字符之间。");
        }

        if (newPwd == currentPwd)
        {
            throw AppException.FieldError("newPassword", "新密码不能与当前密码相同。");
        }

        var user = await _db.Users.FirstOrDefaultAsync(u => u.Id == actor.UserId, ct)
                   ?? throw AppException.Unauthorized();

        if (!_passwordHasher.VerifyPassword(currentPwd, user.PasswordHash, user.PasswordSalt))
        {
            throw AppException.Unauthorized("当前密码不正确。", ErrorCodes.InvalidCredentials);
        }

        var now = _clock.UtcNow;
        var (hash, salt) = _passwordHasher.HashPassword(newPwd);
        user.PasswordHash = hash;
        user.PasswordSalt = salt;
        user.UpdatedAt = now;

        // T5：立即吊销该用户此前签发的全部历史令牌
        await _db.UserSessions
            .Where(s => s.UserId == user.Id && s.RevokedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.RevokedAt, now), ct);

        var expiresAt = now.Add(SessionLifetime);
        var (rawToken, tokenHash) = _tokenGenerator.GenerateSessionToken();
        _db.UserSessions.Add(new UserSession
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            TokenHash = tokenHash,
            CreatedAt = now,
            ExpiresAt = expiresAt
        });

        _db.AuditLogs.Add(new AuditLog
        {
            Id = Guid.NewGuid(),
            OperatorId = user.Id,
            OperatorUsername = user.Username,
            OperatorName = user.Name,
            Action = AuditActions.ChangePassword,
            Target = $"{user.Name}（@{user.Username}）",
            CreatedAt = now
        });

        await _db.SaveChangesAsync(ct);
        return new TokenRefreshResponse(rawToken, expiresAt);
    }

    public async Task<UserPreferencesDto> UpdatePreferencesAsync(
        AuthenticatedUserContext actor,
        UpdatePreferencesRequest request,
        CancellationToken ct = default)
    {
        var user = await _db.Users.FirstOrDefaultAsync(u => u.Id == actor.UserId, ct)
                   ?? throw AppException.Unauthorized();

        user.DefaultShowGrid = request.DefaultShowGrid;
        user.UpdatedAt = _clock.UtcNow;
        await _db.SaveChangesAsync(ct);

        return new UserPreferencesDto(user.DefaultShowGrid);
    }

    public async Task<ItemsResponse<UserLookupItemDto>> LookupUsersAsync(
        AuthenticatedUserContext actor,
        string? keyword,
        string? purpose,
        Guid? excludeDiagramId,
        CancellationToken ct = default)
    {
        if (!actor.HasPermission(PermissionCodes.DiagramShare) &&
            !actor.HasPermission(PermissionCodes.DiagramTransfer))
        {
            throw AppException.Forbidden("当前账号没有检索协作候选用户的权限。", ErrorCodes.PermissionDenied);
        }

        var normalizedPurpose = string.Equals(purpose, "transfer", StringComparison.OrdinalIgnoreCase)
            ? "transfer"
            : "collaborator";

        var query = _db.Users
            .AsNoTracking()
            .Where(u => u.IsActive && u.Id != actor.UserId && u.UserRoles.Any(r => r.RoleCode == RoleCodes.User));

        // 协作者与接收他人的普通图均排除持有 Admin 角色的账号，严守管理员内容隔离边界（2.1 / N1）
        if (normalizedPurpose == "collaborator" || !actor.IsAdmin)
        {
            query = query.Where(u => !u.UserRoles.Any(r => r.RoleCode == RoleCodes.Admin));
        }
        else
        {
            query = query.Where(u => !u.UserRoles.Any(r => r.RoleCode == RoleCodes.Admin));
        }

        if (normalizedPurpose == "collaborator" && excludeDiagramId.HasValue)
        {
            var diagramId = excludeDiagramId.Value;
            query = query.Where(u => !_db.DiagramCollaborators.Any(c => c.DiagramId == diagramId && c.UserId == u.Id));
        }

        if (!string.IsNullOrWhiteSpace(keyword))
        {
            var term = keyword.Trim().ToLowerInvariant();
            query = query.Where(u => u.Username.ToLower().Contains(term) || u.Name.ToLower().Contains(term));
        }

        var items = await query
            .OrderBy(u => u.Name)
            .ThenBy(u => u.Username)
            .Take(50)
            .Select(u => new UserLookupItemDto(u.Id, u.Username, u.Name))
            .ToListAsync(ct);

        return new ItemsResponse<UserLookupItemDto>(items);
    }

    private async Task<CurrentUserDto> BuildCurrentUserDtoAsync(User user, CancellationToken ct)
    {
        var roleCodes = user.UserRoles
            .Select(r => r.RoleCode)
            .Distinct()
            .OrderBy(r => r == RoleCodes.User ? 0 : 1)
            .ToList();

        var enabledPermissions = await _rolePermissionCache.GetEnabledPermissionsForRolesAsync(roleCodes, ct);

        var orderedPermissions = PermissionCodes.Catalog
            .Where(p => enabledPermissions.Contains(p.Code))
            .Select(p => p.Code)
            .ToList();

        return new CurrentUserDto(
            user.Id,
            user.Username,
            user.Name,
            roleCodes,
            orderedPermissions,
            user.IsActive,
            new UserPreferencesDto(user.DefaultShowGrid));
    }
}
