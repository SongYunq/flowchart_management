namespace FlowchartSystem.Application.DTOs;

public sealed record UserSummaryDto(Guid Id, string Username, string Name);

public sealed record DiagramCapabilitiesDto(
    bool CanEdit,
    bool CanSave,
    bool CanCopy,
    bool CanExport,
    bool CanViewVersions,
    bool CanManageShare,
    bool CanTransfer,
    bool CanDelete);

public sealed record DiagramSummaryDto(
    Guid Id,
    string Title,
    string Theme,
    Guid? FolderId,
    string? FolderName,
    UserSummaryDto Owner,
    bool IsOwner,
    string AccessLevel,
    bool CanEdit,
    int CurrentVersion,
    int SizeBytes,
    bool ShowGrid,
    string? Thumbnail,
    int ActiveShareLinkCount,
    int CollaboratorCount,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

public sealed record DiagramDetailDto(
    Guid Id,
    string Title,
    string Theme,
    Guid? FolderId,
    string? FolderName,
    UserSummaryDto Owner,
    bool IsOwner,
    string AccessLevel,
    bool CanEdit,
    DiagramCapabilitiesDto Capabilities,
    int CurrentVersion,
    int SizeBytes,
    bool ShowGrid,
    string? Thumbnail,
    int ActiveShareLinkCount,
    int CollaboratorCount,
    string? Xml,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

public sealed record DiagramListQuery(
    string Scope = "owned",
    string? Keyword = null,
    string? FolderId = null,
    string? CreatedFrom = null,
    string? CreatedTo = null,
    string SortBy = "updatedAt",
    string? SortOrder = null,
    int Page = 1,
    int PageSize = 8,
    bool IncludeThumbnails = true);

public sealed record CreateDiagramRequest(string Title, Guid? FolderId, string? Theme);

public sealed record SaveDiagramContentRequest(
    int BaseVersion,
    bool ForceOverwrite,
    string Xml,
    bool? ShowGrid,
    string? Thumbnail);

public sealed record SaveDiagramContentResponse(
    Guid DiagramId,
    int CurrentVersion,
    int SizeBytes,
    bool ShowGrid,
    DateTimeOffset UpdatedAt);

public sealed record VersionConflictDetailsDto(
    int BaseVersion,
    int CurrentVersion,
    DateTimeOffset UpdatedAt,
    string LastAuthorName);

public sealed record RenameDiagramRequest(string Title);

public sealed record MoveDiagramFolderRequest(Guid? FolderId);

public sealed record CopyDiagramRequest(string? Title, Guid? FolderId);
