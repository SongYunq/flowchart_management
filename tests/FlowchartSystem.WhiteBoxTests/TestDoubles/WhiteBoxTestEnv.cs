using System.Security.Cryptography;
using System.Text;
using FlowchartSystem.Application.Abstractions;
using FlowchartSystem.Application.Security;
using FlowchartSystem.Application.Services;
using FlowchartSystem.Domain.Constants;
using FlowchartSystem.Domain.Entities;
using FlowchartSystem.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace FlowchartSystem.WhiteBoxTests.TestDoubles;

public sealed class FakeClock : IClock
{
    public FakeClock(DateTimeOffset? initial = null)
    {
        UtcNow = initial ?? new DateTimeOffset(2026, 12, 18, 8, 0, 0, TimeSpan.Zero);
    }

    public DateTimeOffset UtcNow { get; set; }

    public void Advance(TimeSpan delta) => UtcNow += delta;
}

public sealed class FastPasswordHasher : IPasswordHasher
{
    public (string Hash, string Salt) HashPassword(string password) =>
        ($"fast:{password}", "fixed-salt");

    public bool VerifyPassword(string password, string storedHash, string storedSalt) =>
        storedSalt == "fixed-salt" && storedHash == $"fast:{password}";
}

public sealed class SequentialTokenGenerator : ISessionTokenGenerator
{
    private int _seq;

    public (string RawToken, string TokenHash) GenerateSessionToken()
    {
        var id = Interlocked.Increment(ref _seq);
        var raw = $"sess-token-{id:D6}";
        return (raw, ComputeTokenHash(raw));
    }

    public string ComputeTokenHash(string rawToken)
    {
        var digest = SHA256.HashData(Encoding.UTF8.GetBytes(rawToken));
        return Convert.ToHexString(digest).ToLowerInvariant();
    }

    public string GenerateShareToken()
    {
        var id = Interlocked.Increment(ref _seq);
        return $"share-token-{id:D20}";
    }
}

public sealed class StubRolePermissionCache : IRolePermissionCache
{
    private readonly Dictionary<string, HashSet<string>> _map = new(StringComparer.Ordinal);

    public StubRolePermissionCache()
    {
        foreach (var (code, _, _) in RoleCodes.BuiltinRoles)
        {
            _map[code] = [];
        }

        foreach (var spec in PermissionCodes.Catalog)
        {
            foreach (var roleCode in spec.AssignableRoles)
            {
                _map[roleCode].Add(spec.Code);
            }
        }
    }

    public int InvalidateCount { get; private set; }

    public void SetRolePermissions(string roleCode, params string[] permissions) =>
        _map[roleCode] = new HashSet<string>(permissions, StringComparer.Ordinal);

    public Task<IReadOnlyDictionary<string, IReadOnlySet<string>>> GetEnabledPermissionsByRoleAsync(
        CancellationToken ct = default)
    {
        IReadOnlyDictionary<string, IReadOnlySet<string>> snapshot = _map.ToDictionary(
            kv => kv.Key,
            kv => (IReadOnlySet<string>)new HashSet<string>(kv.Value, StringComparer.Ordinal),
            StringComparer.Ordinal);
        return Task.FromResult(snapshot);
    }

    public Task<IReadOnlySet<string>> GetEnabledPermissionsForRolesAsync(
        IEnumerable<string> roleCodes,
        CancellationToken ct = default)
    {
        var effectiveRoles = RoleCodes.ResolveEffectivePermissionRoles(roleCodes);
        var merged = new HashSet<string>(StringComparer.Ordinal);
        foreach (var rc in effectiveRoles)
        {
            if (_map.TryGetValue(rc, out var perms))
            {
                merged.UnionWith(perms);
            }
        }

        return Task.FromResult<IReadOnlySet<string>>(merged);
    }

    public void Invalidate() => InvalidateCount++;
}

public sealed class WhiteBoxTestEnv : IAsyncDisposable
{
    private readonly SqliteConnection _connection;
    private readonly DbContextOptions<AppDbContext> _dbOptions;

    public WhiteBoxTestEnv()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        _connection.Open();

        _dbOptions = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(_connection)
            .Options;

        Db = new SqliteTestDbContext(_dbOptions);
        Db.Database.EnsureCreated();
        SeedStaticCatalog();
    }

    public SqliteTestDbContext Db { get; private set; }
    public FakeClock Clock { get; } = new();
    public FastPasswordHasher PasswordHasher { get; } = new();
    public SequentialTokenGenerator TokenGenerator { get; } = new();
    public StubRolePermissionCache PermissionCache { get; } = new();

    public SqliteTestDbContext CreateFreshDb() => new(_dbOptions);

    public SqliteTestDbContext ReloadDb()
    {
        Db.Dispose();
        Db = new SqliteTestDbContext(_dbOptions);
        return Db;
    }

    public DiagramAccessGuard CreateGuard(IAppDbContext? db = null) => new(db ?? Db, Clock);

    public AuthAndUserAppService CreateAuthService(IAppDbContext? db = null) =>
        new(db ?? Db, PasswordHasher, TokenGenerator, PermissionCache, Clock);

    public FolderAppService CreateFolderService(IAppDbContext? db = null) =>
        new(db ?? Db, Clock);

    public DiagramAppService CreateDiagramService(IAppDbContext? db = null)
    {
        var ctx = db ?? Db;
        return new(ctx, CreateGuard(ctx), Clock);
    }

    public VersionAndRecycleAppService CreateVersionService(IAppDbContext? db = null)
    {
        var ctx = db ?? Db;
        var guard = CreateGuard(ctx);
        return new(ctx, guard, new DiagramAppService(ctx, guard, Clock), Clock);
    }

    public ShareAppService CreateShareService(IAppDbContext? db = null)
    {
        var ctx = db ?? Db;
        return new(ctx, CreateGuard(ctx), TokenGenerator, PermissionCache, Clock);
    }

    public AdminAppService CreateAdminService(IAppDbContext? db = null) =>
        new(db ?? Db, PasswordHasher, PermissionCache, Clock);

    public async Task<User> SeedUserAsync(
        string username,
        string name = "测试用户",
        string password = "User1234!",
        bool isActive = true,
        bool defaultShowGrid = true,
        params string[] roles)
    {
        var roleList = roles.Length > 0 ? roles : [RoleCodes.User];
        var (hash, salt) = PasswordHasher.HashPassword(password);
        var now = Clock.UtcNow;
        var user = new User
        {
            Id = Guid.NewGuid(),
            Username = username,
            Name = name,
            PasswordHash = hash,
            PasswordSalt = salt,
            IsActive = isActive,
            DefaultShowGrid = defaultShowGrid,
            CreatedAt = now,
            UpdatedAt = now
        };

        foreach (var rc in roleList)
        {
            user.UserRoles.Add(new UserRole
            {
                UserId = user.Id,
                RoleCode = rc,
                AssignedAt = now
            });
        }

        Db.Users.Add(user);
        await Db.SaveChangesAsync();
        return user;
    }

    public AuthenticatedUserContext BuildActor(
        User user,
        Guid? sessionId = null,
        IEnumerable<string>? overridePermissions = null,
        bool? overrideActive = null)
    {
        var roles = user.UserRoles.Select(r => r.RoleCode).ToHashSet(StringComparer.Ordinal);
        if (roles.Count == 0)
        {
            roles.Add(RoleCodes.User);
        }

        IReadOnlySet<string> perms = overridePermissions is not null
            ? new HashSet<string>(overridePermissions, StringComparer.Ordinal)
            : PermissionCache.GetEnabledPermissionsForRolesAsync(roles).GetAwaiter().GetResult();

        return new AuthenticatedUserContext(
            user.Id,
            user.Username,
            user.Name,
            overrideActive ?? user.IsActive,
            user.DefaultShowGrid,
            sessionId ?? Guid.NewGuid(),
            roles,
            perms);
    }

    public async Task<Folder> SeedFolderAsync(User owner, string name, string theme = "teal")
    {
        var now = Clock.UtcNow;
        var folder = new Folder
        {
            Id = Guid.NewGuid(),
            OwnerId = owner.Id,
            Name = name,
            Theme = theme,
            CreatedAt = now,
            UpdatedAt = now
        };
        Db.Folders.Add(folder);
        await Db.SaveChangesAsync();
        return folder;
    }

    public async Task<Diagram> SeedDiagramAsync(
        User owner,
        string title = "测试流程图",
        Guid? folderId = null,
        int versions = 1,
        DateTimeOffset? deletedAt = null,
        bool showGrid = true,
        string theme = "teal",
        string? thumbnail = null,
        bool createContent = true)
    {
        var now = Clock.UtcNow;
        var xml = $"<mxfile><diagram>{title}-v{versions}</diagram></mxfile>";
        var size = versions > 0 ? Encoding.UTF8.GetByteCount(xml) : 0;

        var diagram = new Diagram
        {
            Id = Guid.NewGuid(),
            Title = title,
            OwnerId = owner.Id,
            CreatorId = owner.Id,
            FolderId = folderId,
            CurrentVersion = versions,
            SizeBytes = size,
            ShowGrid = showGrid,
            Theme = theme,
            Thumbnail = thumbnail,
            CreatedAt = now,
            UpdatedAt = now,
            DeletedAt = deletedAt
        };
        Db.Diagrams.Add(diagram);

        if (versions > 0)
        {
            if (createContent)
            {
                Db.DiagramContents.Add(new DiagramContent
                {
                    DiagramId = diagram.Id,
                    XmlContent = xml,
                    UpdatedAt = now
                });
            }

            for (var v = 1; v <= versions; v++)
            {
                var vXml = v == versions ? xml : $"<mxfile><diagram>{title}-v{v}</diagram></mxfile>";
                Db.DiagramVersions.Add(new DiagramVersion
                {
                    Id = Guid.NewGuid(),
                    DiagramId = diagram.Id,
                    VersionNumber = v,
                    AuthorId = owner.Id,
                    SizeBytes = Encoding.UTF8.GetByteCount(vXml),
                    ShowGrid = showGrid,
                    Thumbnail = thumbnail,
                    XmlContent = vXml,
                    CreatedAt = now.AddMinutes(v - versions)
                });
            }
        }

        await Db.SaveChangesAsync();
        return diagram;
    }

    public async Task<DiagramCollaborator> SeedCollaboratorAsync(
        Diagram diagram,
        User user,
        string access = CollaboratorAccessLevels.View)
    {
        var now = Clock.UtcNow;
        var collab = new DiagramCollaborator
        {
            DiagramId = diagram.Id,
            UserId = user.Id,
            Access = access,
            GrantedAt = now,
            UpdatedAt = now
        };
        Db.DiagramCollaborators.Add(collab);
        await Db.SaveChangesAsync();
        return collab;
    }

    public async Task<UserSession> SeedSessionAsync(
        User user,
        string? rawToken = null,
        DateTimeOffset? expiresAt = null,
        DateTimeOffset? revokedAt = null)
    {
        var now = Clock.UtcNow;
        var token = rawToken ?? TokenGenerator.GenerateSessionToken().RawToken;
        var session = new UserSession
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            TokenHash = TokenGenerator.ComputeTokenHash(token),
            CreatedAt = now,
            ExpiresAt = expiresAt ?? now.AddHours(24),
            RevokedAt = revokedAt
        };
        Db.UserSessions.Add(session);
        await Db.SaveChangesAsync();
        return session;
    }

    private void SeedStaticCatalog()
    {
        var now = Clock.UtcNow;
        foreach (var (code, name, desc) in RoleCodes.BuiltinRoles)
        {
            Db.Roles.Add(new Role { Code = code, Name = name, Description = desc });
        }

        foreach (var spec in PermissionCodes.Catalog)
        {
            Db.Permissions.Add(new Permission
            {
                Code = spec.Code,
                Name = spec.Name,
                GroupName = spec.GroupName,
                SortOrder = spec.SortOrder
            });
        }

        Db.SaveChanges();

        foreach (var spec in PermissionCodes.Catalog)
        {
            foreach (var roleCode in spec.AssignableRoles)
            {
                Db.RolePermissions.Add(new RolePermission
                {
                    RoleCode = roleCode,
                    PermissionCode = spec.Code,
                    IsEnabled = true,
                    UpdatedAt = now
                });
            }
        }

        Db.SaveChanges();
    }

    public async ValueTask DisposeAsync()
    {
        await Db.DisposeAsync();
        await _connection.DisposeAsync();
    }
}
