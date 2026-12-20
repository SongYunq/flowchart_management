using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;
using FlowchartSystem.Application.Abstractions;
using FlowchartSystem.Application.Common;
using Microsoft.AspNetCore.Authentication;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace FlowchartSystem.Api.Authentication;

/// <summary>
/// T5 会话认证处理器：每次请求实时核验服务端 user_sessions 未被撤销、未过期，且关联用户处于启用态。
/// </summary>
public sealed class BearerSessionAuthenticationHandler : AuthenticationHandler<AuthenticationSchemeOptions>
{
    public const string SchemeName = "BearerSession";
    private const string AuthFailCodeKey = "__AuthFailCode";
    private const string AuthFailMsgKey = "__AuthFailMessage";

    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web);

    private readonly IAppDbContext _db;
    private readonly ISessionTokenGenerator _tokenGenerator;
    private readonly IRolePermissionCache _rolePermissionCache;
    private readonly IClock _clock;

    public BearerSessionAuthenticationHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder,
        IAppDbContext db,
        ISessionTokenGenerator tokenGenerator,
        IRolePermissionCache rolePermissionCache,
        IClock clock)
        : base(options, logger, encoder)
    {
        _db = db;
        _tokenGenerator = tokenGenerator;
        _rolePermissionCache = rolePermissionCache;
        _clock = clock;
    }

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Headers.TryGetValue("Authorization", out var authHeaderValues))
        {
            return AuthenticateResult.NoResult();
        }

        var header = authHeaderValues.ToString().Trim();
        if (string.Equals(header, "Bearer", StringComparison.OrdinalIgnoreCase))
        {
            SetFailReason(ErrorCodes.Unauthorized, "未提供有效的登录凭证，请重新登录。");
            return AuthenticateResult.Fail("Empty bearer token");
        }
        if (!header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
        {
            return AuthenticateResult.NoResult();
        }

        var rawToken = header["Bearer ".Length..].Trim();

        var tokenHash = _tokenGenerator.ComputeTokenHash(rawToken);
        var now = _clock.UtcNow;

        var session = await _db.UserSessions
            .AsNoTracking()
            .Where(s => s.TokenHash == tokenHash)
            .Select(s => new
            {
                s.Id,
                s.RevokedAt,
                s.ExpiresAt,
                s.UserId,
                s.User.Username,
                s.User.Name,
                s.User.IsActive,
                s.User.DefaultShowGrid,
                RoleCodes = s.User.UserRoles.Select(r => r.RoleCode).ToList()
            })
            .FirstOrDefaultAsync(Context.RequestAborted);

        if (session is null)
        {
            SetFailReason(ErrorCodes.Unauthorized, "登录状态已失效或已退出，请重新登录。");
            return AuthenticateResult.Fail("Session not found");
        }

        if (!session.IsActive)
        {
            SetFailReason(ErrorCodes.AccountDisabled, "该账号已被停用，请联系系统管理员。");
            return AuthenticateResult.Fail("Account disabled");
        }

        if (session.RevokedAt.HasValue || session.ExpiresAt <= now)
        {
            SetFailReason(ErrorCodes.Unauthorized, "登录状态已失效或已退出，请重新登录。");
            return AuthenticateResult.Fail("Session revoked or expired");
        }

        var roleCodes = session.RoleCodes
            .Distinct(StringComparer.Ordinal)
            .ToHashSet(StringComparer.Ordinal);

        var enabledPermissions = await _rolePermissionCache.GetEnabledPermissionsForRolesAsync(
            roleCodes,
            Context.RequestAborted);

        var userContext = new AuthenticatedUserContext(
            session.UserId,
            session.Username,
            session.Name,
            session.IsActive,
            session.DefaultShowGrid,
            session.Id,
            roleCodes,
            enabledPermissions);

        Context.Items[nameof(AuthenticatedUserContext)] = userContext;

        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, userContext.UserId.ToString()),
            new(ClaimTypes.Name, userContext.Username),
            new("display_name", userContext.Name),
            new("session_id", userContext.SessionId.ToString())
        };

        foreach (var rc in roleCodes)
        {
            claims.Add(new Claim(ClaimTypes.Role, rc));
        }

        foreach (var perm in userContext.EnabledPermissions)
        {
            claims.Add(new Claim("permission", perm));
        }

        var identity = new ClaimsIdentity(claims, SchemeName);
        var principal = new ClaimsPrincipal(identity);
        return AuthenticateResult.Success(new AuthenticationTicket(principal, SchemeName));
    }

    protected override async Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        var code = Context.Items[AuthFailCodeKey] as string ?? ErrorCodes.Unauthorized;
        var message = Context.Items[AuthFailMsgKey] as string ?? "此操作需要登录后访问，请先登录。";
        var statusCode = code == ErrorCodes.AccountDisabled
            ? StatusCodes.Status403Forbidden
            : StatusCodes.Status401Unauthorized;

        Response.StatusCode = statusCode;
        Response.ContentType = "application/json; charset=utf-8";
        var payload = new
        {
            code,
            message,
            errors = (object?)null,
            details = (object?)null,
            traceId = Context.TraceIdentifier
        };
        await Response.WriteAsync(JsonSerializer.Serialize(payload, JsonOpts));
    }

    protected override async Task HandleForbiddenAsync(AuthenticationProperties properties)
    {
        Response.StatusCode = StatusCodes.Status403Forbidden;
        Response.ContentType = "application/json; charset=utf-8";
        var payload = new
        {
            code = ErrorCodes.PermissionDenied,
            message = "当前账号的角色没有执行此操作的权限。",
            errors = (object?)null,
            details = (object?)null,
            traceId = Context.TraceIdentifier
        };
        await Response.WriteAsync(JsonSerializer.Serialize(payload, JsonOpts));
    }

    private void SetFailReason(string code, string message)
    {
        Context.Items[AuthFailCodeKey] = code;
        Context.Items[AuthFailMsgKey] = message;
    }
}
