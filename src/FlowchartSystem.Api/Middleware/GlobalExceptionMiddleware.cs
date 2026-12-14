using System.Text.Json;
using FlowchartSystem.Application.Common;

namespace FlowchartSystem.Api.Middleware;

/// <summary>
/// UI2 & 8.2.3 全局异常拦截中间件：
/// 将所有业务与系统异常统一转换为用户友好的简体中文提示，彻底屏蔽内部表名、连接串、端口号、异常堆栈或英文框架报错。
/// </summary>
public sealed class GlobalExceptionMiddleware
{
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web);

    private readonly RequestDelegate _next;
    private readonly ILogger<GlobalExceptionMiddleware> _logger;

    public GlobalExceptionMiddleware(RequestDelegate next, ILogger<GlobalExceptionMiddleware> logger)
    {
        _next = next;
        _logger = logger;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await _next(context);
        }
        catch (AppException ex)
        {
            await WriteErrorAsync(context, ex.StatusCode, ex.Code, ex.Message, ex.Errors, ex.Details);
        }
        catch (BadHttpRequestException ex) when (ex.StatusCode == StatusCodes.Status413PayloadTooLarge)
        {
            await WriteErrorAsync(
                context,
                StatusCodes.Status413PayloadTooLarge,
                ErrorCodes.PayloadTooLarge,
                "上传或保存的数据体积超过系统允许的 5 MB 上限。");
        }
        catch (Exception ex) when (ex is BadHttpRequestException or JsonException)
        {
            await WriteErrorAsync(
                context,
                StatusCodes.Status400BadRequest,
                ErrorCodes.ValidationError,
                "请求数据格式无效，请检查输入内容后重试。");
        }
        catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
        {
            // 客户端主动取消连接，无需记录异常
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "处理请求 {Method} {Path} 时发生未预期异常。", context.Request.Method, context.Request.Path);
            if (!context.Response.HasStarted)
            {
                await WriteErrorAsync(
                    context,
                    StatusCodes.Status500InternalServerError,
                    ErrorCodes.InternalError,
                    "系统处理请求时发生异常，请稍后重试。");
            }
        }
    }

    private static async Task WriteErrorAsync(
        HttpContext context,
        int statusCode,
        string code,
        string message,
        IReadOnlyDictionary<string, string[]>? errors = null,
        object? details = null)
    {
        context.Response.StatusCode = statusCode;
        context.Response.ContentType = "application/json; charset=utf-8";

        var body = new
        {
            code,
            message,
            errors,
            details,
            traceId = context.TraceIdentifier
        };

        await context.Response.WriteAsync(JsonSerializer.Serialize(body, JsonOpts));
    }
}
