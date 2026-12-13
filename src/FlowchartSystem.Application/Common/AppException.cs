namespace FlowchartSystem.Application.Common;

public static class ErrorCodes
{
    public const string ValidationError = "VALIDATION_ERROR";
    public const string DiagramNotSaved = "DIAGRAM_NOT_SAVED";
    public const string SelfOperationForbidden = "SELF_OPERATION_FORBIDDEN";
    public const string Unauthorized = "UNAUTHORIZED";
    public const string InvalidCredentials = "INVALID_CREDENTIALS";
    public const string AccountDisabled = "ACCOUNT_DISABLED";
    public const string PermissionDenied = "PERMISSION_DENIED";
    public const string ResourceAccessDenied = "RESOURCE_ACCESS_DENIED";
    public const string ResourceNotFound = "RESOURCE_NOT_FOUND";
    public const string ShareLinkInvalid = "SHARE_LINK_INVALID";
    public const string VersionConflict = "VERSION_CONFLICT";
    public const string DuplicateResource = "DUPLICATE_RESOURCE";
    public const string PayloadTooLarge = "PAYLOAD_TOO_LARGE";
    public const string PermissionNotAssignable = "PERMISSION_NOT_ASSIGNABLE";
    public const string InternalError = "INTERNAL_ERROR";
}

public class AppException : Exception
{
    public int StatusCode { get; }
    public string Code { get; }
    public IReadOnlyDictionary<string, string[]>? Errors { get; }
    public object? Details { get; }

    public AppException(
        int statusCode,
        string code,
        string message,
        IReadOnlyDictionary<string, string[]>? errors = null,
        object? details = null)
        : base(message)
    {
        StatusCode = statusCode;
        Code = code;
        Errors = errors;
        Details = details;
    }

    public static AppException BadRequest(string message, string code = ErrorCodes.ValidationError, IReadOnlyDictionary<string, string[]>? errors = null) =>
        new(400, code, message, errors);

    public static AppException FieldError(string field, string message) =>
        new(400, ErrorCodes.ValidationError, message, new Dictionary<string, string[]> { [field] = [message] });

    public static AppException Unauthorized(string message = "登录状态已失效，请重新登录。", string code = ErrorCodes.Unauthorized) =>
        new(401, code, message);

    public static AppException Forbidden(string message, string code = ErrorCodes.ResourceAccessDenied) =>
        new(403, code, message);

    public static AppException NotFound(string message = "请求的资源不存在或已被移除。", string code = ErrorCodes.ResourceNotFound) =>
        new(404, code, message);

    public static AppException Conflict(string message, string code = ErrorCodes.DuplicateResource, object? details = null) =>
        new(409, code, message, null, details);

    public static AppException PayloadTooLarge(string message = "流程图文件体积不能超过 5 MB。") =>
        new(413, ErrorCodes.PayloadTooLarge, message);

    public static AppException Unprocessable(string message, string code = ErrorCodes.PermissionNotAssignable) =>
        new(422, code, message);
}

public sealed record PagedResult<T>(
    IReadOnlyList<T> Items,
    int Total,
    int Page,
    int PageSize,
    int TotalPages)
{
    public static PagedResult<T> Create(IReadOnlyList<T> items, int total, int page, int pageSize)
    {
        var totalPages = Math.Max(1, (int)Math.Ceiling(total / (double)pageSize));
        return new PagedResult<T>(items, total, page, pageSize, totalPages);
    }
}
