namespace FlowchartSystem.Application.DTOs;

public sealed record ShareLinkDto(
    Guid Id,
    string Token,
    string Mode,
    int? FixedVersion,
    string Status,
    long VisitCount,
    DateTimeOffset? ExpiresAt,
    DateTimeOffset? RevokedAt,
    DateTimeOffset CreatedAt);

public sealed record CreateShareLinkRequest(
    string Mode,
    int? FixedVersion,
    DateTimeOffset? ExpiresAt);

public sealed record SharedDiagramViewDto(
    string Title,
    string Theme,
    string Mode,
    int VersionNumber,
    string ReadonlyLabel,
    bool ShowGrid,
    string Xml,
    DateTimeOffset UpdatedAt);

public sealed record CollaboratorDto(
    Guid UserId,
    string Username,
    string Name,
    bool IsActive,
    string AccessLevel,
    DateTimeOffset CreatedAt);

public sealed record AddCollaboratorRequest(Guid UserId, string AccessLevel);

public sealed record UpdateCollaboratorRequest(string AccessLevel);

public sealed record TransferOwnershipRequest(Guid NewOwnerId);

public sealed record TransferOwnershipResponse(
    Guid DiagramId,
    Guid PreviousOwnerId,
    UserSummaryDto NewOwner,
    DateTimeOffset TransferredAt);

public sealed record AdminUserSummaryMetricsDto(
    int TotalCount,
    int ActiveCount,
    int InactiveCount,
    int AdminCount);

public sealed record AdminUserDto(
    Guid Id,
    string Username,
    string Name,
    IReadOnlyList<string> Roles,
    bool IsActive,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

public sealed record AdminUsersPagedResponse(
    AdminUserSummaryMetricsDto Summary,
    IReadOnlyList<AdminUserDto> Items,
    int Total,
    int Page,
    int PageSize,
    int TotalPages);

public sealed record AdminCreateUserRequest(
    string Username,
    string Name,
    string Password,
    IReadOnlyList<string>? Roles);

public sealed record AdminUpdateUserStatusRequest(bool IsActive);

public sealed record AdminResetPasswordRequest(string NewPassword);

public sealed record AdminAssignRolesRequest(IReadOnlyList<string> Roles);

public sealed record RoleConfigDto(
    string Code,
    string Name,
    string Description,
    bool IsBuiltin,
    IReadOnlyList<string> EnabledPermissions);

public sealed record PermissionCatalogItemDto(
    string Key,
    string Name,
    string Group,
    IReadOnlyList<string> AssignableRoles);

public sealed record AdminRolesMatrixResponse(
    IReadOnlyList<RoleConfigDto> Roles,
    IReadOnlyList<PermissionCatalogItemDto> PermissionCatalog);

public sealed record AdminUpdateRolePermissionsRequest(IReadOnlyList<string> EnabledPermissions);

public sealed record AdminUpdateRolePermissionsResponse(
    string Code,
    IReadOnlyList<string> EnabledPermissions);

// 物理隔离红线（N1 & P1）：严禁在此 DTO 中定义 Xml、Thumbnail 或 Token 字段
public sealed record AdminDiagramMetadataDto(
    Guid Id,
    string Title,
    string CreatorName,
    string CreatorUsername,
    string Status,
    int SizeBytes,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

public sealed record AdminAuditLogDto(
    Guid Id,
    Guid? OperatorId,
    string OperatorName,
    string OperatorUsername,
    string Action,
    string Target,
    DateTimeOffset CreatedAt);
