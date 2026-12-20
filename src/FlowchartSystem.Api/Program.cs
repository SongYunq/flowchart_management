using System.IO.Compression;
using FlowchartSystem.Api.Authentication;
using FlowchartSystem.Api.Authorization;
using FlowchartSystem.Api.Middleware;
using FlowchartSystem.Application.Abstractions;
using FlowchartSystem.Application.Common;
using FlowchartSystem.Application.Security;
using FlowchartSystem.Application.Services;
using FlowchartSystem.Infrastructure.BackgroundJobs;
using FlowchartSystem.Infrastructure.Persistence;
using FlowchartSystem.Infrastructure.Security;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.ResponseCompression;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.FileProviders;

var builder = WebApplication.CreateBuilder(args);

// T4 & N4：允许最高 12 MB HTTP 请求体（保障 5 MB 原始 XML 在 JSON 封装或 Multipart 下完整抵达业务层）
builder.WebHost.ConfigureKestrel(options =>
{
    options.Limits.MaxRequestBodySize = 12 * 1024 * 1024;
});

var connectionString = builder.Configuration.GetConnectionString("DefaultConnection")
    ?? "Host=127.0.0.1;Port=5432;Database=flowchart_db;Username=postgres;Password=postgres";

builder.Services.AddHttpContextAccessor();
builder.Services.AddMemoryCache();

// 全站 Brotli + Gzip 传输压缩（Fastest 兼顾高压缩率与云服务器低 CPU 开销）
builder.Services.AddResponseCompression(options =>
{
    options.EnableForHttps = true;
    options.Providers.Add<BrotliCompressionProvider>();
    options.Providers.Add<GzipCompressionProvider>();
    options.MimeTypes = ResponseCompressionDefaults.MimeTypes
        .Concat([
            "application/javascript",
            "text/javascript",
            "application/json",
            "image/svg+xml",
            "application/xml",
            "text/xml",
            "text/plain",
            "text/css",
            "font/woff2"
        ])
        .Distinct(StringComparer.OrdinalIgnoreCase);
});
builder.Services.Configure<BrotliCompressionProviderOptions>(options =>
{
    options.Level = CompressionLevel.Fastest;
});
builder.Services.Configure<GzipCompressionProviderOptions>(options =>
{
    options.Level = CompressionLevel.Fastest;
});

// 基础设施层服务注册
builder.Services.AddSingleton<IClock, FlowchartSystem.Infrastructure.Security.SystemClock>();
builder.Services.AddSingleton<IPasswordHasher, Pbkdf2PasswordHasher>();
builder.Services.AddSingleton<ISessionTokenGenerator, SessionTokenGenerator>();
builder.Services.AddSingleton<IRolePermissionCache, RolePermissionCache>();

builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseNpgsql(connectionString));
builder.Services.AddScoped<IAppDbContext>(sp => sp.GetRequiredService<AppDbContext>());

builder.Services.AddHostedService<RecycleAndSnapshotCleanupWorker>();

// 应用业务层与第二道资源授权守卫注册
builder.Services.AddScoped<DiagramAccessGuard>();
builder.Services.AddScoped<AuthAndUserAppService>();
builder.Services.AddScoped<FolderAppService>();
builder.Services.AddScoped<DiagramAppService>();
builder.Services.AddScoped<VersionAndRecycleAppService>();
builder.Services.AddScoped<ShareAppService>();
builder.Services.AddScoped<AdminAppService>();

// T5 & T6-L1：认证与端点级权限点校验注册
builder.Services
    // 注册认证服务，并指定默认的身份认证方案
    .AddAuthentication(BearerSessionAuthenticationHandler.SchemeName)
    // 注册自定义认证方案，指定由 BearerSessionAuthenticationHandler 负责验证 Token
    .AddScheme<AuthenticationSchemeOptions, BearerSessionAuthenticationHandler>(
        BearerSessionAuthenticationHandler.SchemeName,
        _ => { });
// 以单例模式注册自定义授权处理器，负责校验用户是否具有接口要求的权限
builder.Services.AddSingleton<IAuthorizationHandler, PermissionAuthorizationHandler>();
// 注册 ASP.NET Core 内置的授权服务
builder.Services.AddAuthorization();

builder.Services
    .AddControllers()
    .ConfigureApiBehaviorOptions(options =>
    {
        // UI2 & 8.2.3：将框架模型绑定失败统一转换为简体中文错误响应，彻底杜绝英文原生报错泄露
        options.InvalidModelStateResponseFactory = context =>
        {
            var errors = context.ModelState
                .Where(kv => kv.Value?.Errors.Count > 0)
                .ToDictionary(
                    kv => kv.Key,
                    kv => new[] { "输入参数格式不正确，请检查后重试。" });

            var payload = new
            {
                code = ErrorCodes.ValidationError,
                message = "请求参数未通过校验，请检查输入内容。",
                errors = errors.Count > 0 ? errors : null,
                details = (object?)null,
                traceId = context.HttpContext.TraceIdentifier
            };

            return new BadRequestObjectResult(payload);
        };
    });

var app = builder.Build();

// 启动时自动应用 PostgreSQL 数据库迁移并幂等初始化内置角色、权限矩阵与预置账号
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    var hasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher>();
    var clock = scope.ServiceProvider.GetRequiredService<IClock>();
    await DatabaseSeeder.InitializeAndSeedAsync(db, hasher, clock);
}

app.UseResponseCompression();
app.UseMiddleware<GlobalExceptionMiddleware>();

// 同源静态托管：挂载现有前端工作台（prototype/）与裁剪版离线 draw.io 内核（vendor/drawio/）
var repoRoot = ResolveRepositoryRoot(app.Environment.ContentRootPath);
var contentTypeProvider = BuildStaticContentTypeProvider();

var frontendRoot = Path.Combine(repoRoot, "prototype");
if (Directory.Exists(frontendRoot))
{
    var frontendProvider = new PhysicalFileProvider(frontendRoot);
    app.UseDefaultFiles(new DefaultFilesOptions
    {
        FileProvider = frontendProvider,
        RequestPath = ""
    });
    app.UseStaticFiles(new StaticFileOptions
    {
        FileProvider = frontendProvider,
        RequestPath = "",
        ContentTypeProvider = contentTypeProvider,
        OnPrepareResponse = ctx =>
        {
            if (string.Equals(ctx.File.Name, "index.html", StringComparison.OrdinalIgnoreCase))
            {
                ctx.Context.Response.Headers.CacheControl = "no-cache";
            }
            else if (ctx.Context.Request.Query.ContainsKey("v"))
            {
                ctx.Context.Response.Headers.CacheControl = "public, max-age=2592000, immutable";
            }
            else
            {
                ctx.Context.Response.Headers.CacheControl = "public, max-age=600";
            }
        }
    });
}
else
{
    app.UseDefaultFiles();
    app.UseStaticFiles();
}

var drawioRoot = Path.Combine(repoRoot, "vendor", "drawio");
if (Directory.Exists(drawioRoot))
{
    app.UseStaticFiles(new StaticFileOptions
    {
        FileProvider = new PhysicalFileProvider(drawioRoot),
        RequestPath = "/vendor/drawio",
        ContentTypeProvider = contentTypeProvider,
        ServeUnknownFileTypes = true,
        DefaultContentType = "application/octet-stream",
        OnPrepareResponse = ctx =>
        {
            var name = ctx.File.Name;
            if (name is "PreConfig.js" or "PostConfig.js" or "index.html")
            {
                ctx.Context.Response.Headers.CacheControl = "public, max-age=600";
            }
            else
            {
                ctx.Context.Response.Headers.CacheControl = "public, max-age=2592000, immutable";
            }
        }
    });
}

app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();

// 处理未知的 /api/* 请求，统一返回简体中文 404 JSON 而非空白页
app.Map("/api/{**catchAll}", (HttpContext ctx) =>
{
    ctx.Response.StatusCode = StatusCodes.Status404NotFound;
    return Results.Json(new
    {
        code = ErrorCodes.ResourceNotFound,
        message = "请求的接口地址不存在。",
        errors = (object?)null,
        details = (object?)null,
        traceId = ctx.TraceIdentifier
    }, statusCode: StatusCodes.Status404NotFound);
});

app.Run();

static string ResolveRepositoryRoot(string contentRoot)
{
    var dir = new DirectoryInfo(contentRoot);
    while (dir is not null)
    {
        if (Directory.Exists(Path.Combine(dir.FullName, "prototype")) ||
            Directory.Exists(Path.Combine(dir.FullName, "docs")))
        {
            return dir.FullName;
        }
        dir = dir.Parent;
    }
    return contentRoot;
}

static FileExtensionContentTypeProvider BuildStaticContentTypeProvider()
{
    var provider = new FileExtensionContentTypeProvider();
    provider.Mappings[".drawio"] = "application/xml; charset=utf-8";
    provider.Mappings[".xml"] = "application/xml; charset=utf-8";
    provider.Mappings[".properties"] = "text/plain; charset=utf-8";
    provider.Mappings[".txt"] = "text/plain; charset=utf-8";
    provider.Mappings[".svg"] = "image/svg+xml";
    provider.Mappings[".mjs"] = "text/javascript; charset=utf-8";
    return provider;
}
