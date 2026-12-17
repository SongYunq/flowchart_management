using FlowchartSystem.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace FlowchartSystem.Application.Abstractions;

public interface IAppDbContext
{
    DbSet<User> Users { get; }
    DbSet<Role> Roles { get; }
    DbSet<Permission> Permissions { get; }
    DbSet<UserRole> UserRoles { get; }
    DbSet<RolePermission> RolePermissions { get; }
    DbSet<UserSession> UserSessions { get; }
    DbSet<Folder> Folders { get; }
    DbSet<Diagram> Diagrams { get; }
    DbSet<DiagramContent> DiagramContents { get; }
    DbSet<DiagramVersion> DiagramVersions { get; }
    DbSet<DiagramCollaborator> DiagramCollaborators { get; }
    DbSet<ShareSnapshot> ShareSnapshots { get; }
    DbSet<ShareLink> ShareLinks { get; }
    DbSet<AuditLog> AuditLogs { get; }

    Task<IDbContextTransaction> BeginTransactionAsync(CancellationToken ct = default);
    Task<Diagram?> LockDiagramForUpdateAsync(Guid diagramId, CancellationToken ct = default);
    Task<int> IncrementShareVisitCountAsync(Guid linkId, CancellationToken ct = default);
    Task<int> SaveChangesAsync(CancellationToken ct = default);
}

public interface IPasswordHasher
{
    (string Hash, string Salt) HashPassword(string password);
    bool VerifyPassword(string password, string storedHash, string storedSalt);
}

public interface ISessionTokenGenerator
{
    (string RawToken, string TokenHash) GenerateSessionToken();
    string ComputeTokenHash(string rawToken);
    string GenerateShareToken();
}

public interface IClock
{
    DateTimeOffset UtcNow { get; }
}

public interface IRolePermissionCache
{
    Task<IReadOnlyDictionary<string, IReadOnlySet<string>>> GetEnabledPermissionsByRoleAsync(CancellationToken ct = default);
    Task<IReadOnlySet<string>> GetEnabledPermissionsForRolesAsync(IEnumerable<string> roleCodes, CancellationToken ct = default);
    void Invalidate();
}

public sealed record AuthenticatedUserContext(
    Guid UserId,
    string Username,
    string Name,
    bool IsActive,
    bool DefaultShowGrid,
    Guid SessionId,
    IReadOnlySet<string> Roles,
    IReadOnlySet<string> EnabledPermissions)
{
    public bool IsAdmin => Roles.Contains(FlowchartSystem.Domain.Constants.RoleCodes.Admin);
    public bool HasPermission(string permissionCode) => EnabledPermissions.Contains(permissionCode);
}
