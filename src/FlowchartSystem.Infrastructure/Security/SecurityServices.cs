using System.Security.Cryptography;
using System.Text;
using FlowchartSystem.Application.Abstractions;
using FlowchartSystem.Domain.Constants;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;

namespace FlowchartSystem.Infrastructure.Security;

public sealed class SystemClock : IClock
{
    public DateTimeOffset UtcNow => DateTimeOffset.UtcNow;
}

/// <summary>
/// T5 认证安全：使用 PBKDF2-HMAC-SHA256 + 16 字节加密级随机盐与常量时间比对。
/// </summary>
public sealed class Pbkdf2PasswordHasher : IPasswordHasher
{
    private const int SaltBytes = 16;
    private const int KeyBytes = 32;
    private const int Iterations = 100_000;

    public (string Hash, string Salt) HashPassword(string password)
    {
        var salt = RandomNumberGenerator.GetBytes(SaltBytes);
        var hash = Rfc2898DeriveBytes.Pbkdf2(
            Encoding.UTF8.GetBytes(password),
            salt,
            Iterations,
            HashAlgorithmName.SHA256,
            KeyBytes);

        return (Convert.ToBase64String(hash), Convert.ToBase64String(salt));
    }

    public bool VerifyPassword(string password, string storedHash, string storedSalt)
    {
        try
        {
            var salt = Convert.FromBase64String(storedSalt);
            var expected = Convert.FromBase64String(storedHash);
            var actual = Rfc2898DeriveBytes.Pbkdf2(
                Encoding.UTF8.GetBytes(password),
                salt,
                Iterations,
                HashAlgorithmName.SHA256,
                expected.Length);

            return CryptographicOperations.FixedTimeEquals(actual, expected);
        }
        catch (FormatException)
        {
            return false;
        }
    }
}

public sealed class SessionTokenGenerator : ISessionTokenGenerator
{
    public (string RawToken, string TokenHash) GenerateSessionToken()
    {
        var bytes = RandomNumberGenerator.GetBytes(32);
        var raw = Base64UrlEncode(bytes);
        return (raw, ComputeTokenHash(raw));
    }

    public string ComputeTokenHash(string rawToken)
    {
        var digest = SHA256.HashData(Encoding.UTF8.GetBytes(rawToken));
        return Convert.ToHexString(digest).ToLowerInvariant();
    }

    public string GenerateShareToken()
    {
        // 24 字节随机熵 -> 32 位 URL 安全随机令牌（无填充符）
        var bytes = RandomNumberGenerator.GetBytes(24);
        return Base64UrlEncode(bytes);
    }

    private static string Base64UrlEncode(byte[] bytes) =>
        Convert.ToBase64String(bytes)
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
}

/// <summary>
/// 角色权限内存缓存服务：缓存启用态角色权限字典（60 秒兜底过期），并在后台更新权限矩阵后立即主动失效。
/// </summary>
public sealed class RolePermissionCache : IRolePermissionCache
{
    private const string CacheKey = "auth:enabled_role_permissions";
    private static readonly TimeSpan FallbackTtl = TimeSpan.FromSeconds(60);

    private readonly IMemoryCache _cache;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly SemaphoreSlim _loadLock = new(1, 1);
    private long _generation;

    public RolePermissionCache(IMemoryCache cache, IServiceScopeFactory scopeFactory)
    {
        _cache = cache;
        _scopeFactory = scopeFactory;
    }

    public async Task<IReadOnlyDictionary<string, IReadOnlySet<string>>> GetEnabledPermissionsByRoleAsync(
        CancellationToken ct = default)
    {
        if (_cache.TryGetValue<IReadOnlyDictionary<string, IReadOnlySet<string>>>(CacheKey, out var cached) &&
            cached is not null)
        {
            return cached;
        }

        await _loadLock.WaitAsync(ct);
        try
        {
            if (_cache.TryGetValue<IReadOnlyDictionary<string, IReadOnlySet<string>>>(CacheKey, out cached) &&
                cached is not null)
            {
                return cached;
            }

            var genBeforeLoad = Interlocked.Read(ref _generation);

            using var scope = _scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<IAppDbContext>();

            var rows = await db.RolePermissions
                .AsNoTracking()
                .Where(rp => rp.IsEnabled)
                .Select(rp => new { rp.RoleCode, rp.PermissionCode })
                .ToListAsync(ct);

            var map = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
            foreach (var row in rows)
            {
                if (!map.TryGetValue(row.RoleCode, out var set))
                {
                    set = new HashSet<string>(StringComparer.Ordinal);
                    map[row.RoleCode] = set;
                }
                set.Add(row.PermissionCode);
            }

            IReadOnlyDictionary<string, IReadOnlySet<string>> immutable = map.ToDictionary(
                kv => kv.Key,
                kv => (IReadOnlySet<string>)kv.Value,
                StringComparer.Ordinal);

            if (Interlocked.Read(ref _generation) == genBeforeLoad)
            {
                _cache.Set(CacheKey, immutable, FallbackTtl);
            }

            return immutable;
        }
        finally
        {
            _loadLock.Release();
        }
    }

    public async Task<IReadOnlySet<string>> GetEnabledPermissionsForRolesAsync(
        IEnumerable<string> roleCodes,
        CancellationToken ct = default)
    {
        var byRole = await GetEnabledPermissionsByRoleAsync(ct);
        var effectiveRoles = RoleCodes.ResolveEffectivePermissionRoles(roleCodes);
        var merged = new HashSet<string>(StringComparer.Ordinal);
        foreach (var rc in effectiveRoles)
        {
            if (byRole.TryGetValue(rc, out var perms))
            {
                merged.UnionWith(perms);
            }
        }
        return merged;
    }

    public void Invalidate()
    {
        Interlocked.Increment(ref _generation);
        _cache.Remove(CacheKey);
    }
}
