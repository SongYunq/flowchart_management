namespace FlowchartSystem.Application.DTOs;

public sealed record DiagramVersionSummaryDto(
    int VersionNumber,
    bool IsCurrent,
    int SizeBytes,
    UserSummaryDto Author,
    DateTimeOffset CreatedAt);

public sealed record DiagramVersionListResponse(
    Guid DiagramId,
    int CurrentVersion,
    int MaxRetained,
    IReadOnlyList<DiagramVersionSummaryDto> Items);

public sealed record DiagramVersionDetailDto(
    Guid DiagramId,
    int VersionNumber,
    bool IsCurrent,
    int SizeBytes,
    bool ShowGrid,
    string Xml,
    UserSummaryDto Author,
    DateTimeOffset CreatedAt);

public sealed record RollbackVersionRequest(string? Thumbnail);

public sealed record RollbackVersionResponse(
    Guid DiagramId,
    int RolledBackFromVersion,
    int CurrentVersion,
    int SizeBytes,
    bool ShowGrid,
    string Xml,
    DateTimeOffset UpdatedAt);

public sealed record RecycledDiagramDto(
    Guid Id,
    string Title,
    int CurrentVersion,
    int SizeBytes,
    DateTimeOffset DeletedAt,
    DateTimeOffset PurgeAt,
    int RemainingDays);

public sealed record PurgeDiagramRequest(string Confirmation);
