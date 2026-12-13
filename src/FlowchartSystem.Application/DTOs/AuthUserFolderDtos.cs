namespace FlowchartSystem.Application.DTOs;

public sealed record ItemsResponse<T>(IReadOnlyList<T> Items);

public sealed record UserPreferencesDto(bool DefaultShowGrid);

public sealed record CurrentUserDto(
    Guid Id,
    string Username,
    string Name,
    IReadOnlyList<string> Roles,
    IReadOnlyList<string> Permissions,
    bool IsActive,
    UserPreferencesDto Preferences);

public sealed record LoginRequest(string Username, string Password);

public sealed record LoginResponse(
    string AccessToken,
    DateTimeOffset ExpiresAt,
    CurrentUserDto User);

public sealed record ChangePasswordRequest(string CurrentPassword, string NewPassword);

public sealed record TokenRefreshResponse(string AccessToken, DateTimeOffset ExpiresAt);

public sealed record UpdatePreferencesRequest(bool DefaultShowGrid);

public sealed record UserLookupItemDto(Guid Id, string Username, string Name);

public sealed record FolderDto(
    Guid Id,
    string Name,
    string Color,
    int DiagramCount,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

public sealed record CreateFolderRequest(string Name, string? Color);

public sealed record UpdateFolderRequest(string Name, string? Color);
