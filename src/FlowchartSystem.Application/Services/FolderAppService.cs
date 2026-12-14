using FlowchartSystem.Application.Abstractions;
using FlowchartSystem.Application.Common;
using FlowchartSystem.Application.DTOs;
using FlowchartSystem.Domain.Constants;
using FlowchartSystem.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FlowchartSystem.Application.Services;

public class FolderAppService
{
    private readonly IAppDbContext _db;
    private readonly IClock _clock;

    public FolderAppService(IAppDbContext db, IClock clock)
    {
        _db = db;
        _clock = clock;
    }

    public async Task<ItemsResponse<FolderDto>> ListMyFoldersAsync(
        AuthenticatedUserContext actor,
        CancellationToken ct = default)
    {
        var items = await _db.Folders
            .AsNoTracking()
            .Where(f => f.OwnerId == actor.UserId)
            .OrderBy(f => f.CreatedAt)
            .Select(f => new FolderDto(
                f.Id,
                f.Name,
                f.Theme,
                f.Diagrams.Count(d => d.OwnerId == actor.UserId && d.DeletedAt == null),
                f.CreatedAt,
                f.UpdatedAt))
            .ToListAsync(ct);

        return new ItemsResponse<FolderDto>(items);
    }

    public async Task<FolderDto> CreateFolderAsync(
        AuthenticatedUserContext actor,
        CreateFolderRequest request,
        CancellationToken ct = default)
    {
        var name = ValidateFolderName(request.Name);

        var duplicate = await _db.Folders.AnyAsync(
            f => f.OwnerId == actor.UserId && f.Name == name,
            ct);

        if (duplicate)
        {
            throw AppException.Conflict("已存在同名文件夹，请换一个名称。");
        }

        var existingCount = await _db.Folders.CountAsync(f => f.OwnerId == actor.UserId, ct);
        var defaultTheme = ThemeColors.All[existingCount % ThemeColors.All.Count];
        var theme = ThemeColors.NormalizeOrDefault(request.Color, defaultTheme);
        var now = _clock.UtcNow;

        var folder = new Folder
        {
            Id = Guid.NewGuid(),
            OwnerId = actor.UserId,
            Name = name,
            Theme = theme,
            CreatedAt = now,
            UpdatedAt = now
        };

        _db.Folders.Add(folder);
        _db.AuditLogs.Add(new AuditLog
        {
            Id = Guid.NewGuid(),
            OperatorId = actor.UserId,
            OperatorUsername = actor.Username,
            OperatorName = actor.Name,
            Action = AuditActions.CreateFolder,
            Target = name,
            CreatedAt = now
        });

        await _db.SaveChangesAsync(ct);

        return new FolderDto(folder.Id, folder.Name, folder.Theme, 0, folder.CreatedAt, folder.UpdatedAt);
    }

    public async Task<FolderDto> UpdateFolderAsync(
        AuthenticatedUserContext actor,
        Guid folderId,
        UpdateFolderRequest request,
        CancellationToken ct = default)
    {
        var name = ValidateFolderName(request.Name);

        var folder = await _db.Folders.FirstOrDefaultAsync(f => f.Id == folderId, ct)
                     ?? throw AppException.NotFound("目标文件夹不存在或已被删除。");

        if (folder.OwnerId != actor.UserId)
        {
            throw AppException.Forbidden("无权修改他人的个人文件夹。", ErrorCodes.ResourceAccessDenied);
        }

        var duplicate = await _db.Folders.AnyAsync(
            f => f.OwnerId == actor.UserId && f.Id != folderId && f.Name == name,
            ct);

        if (duplicate)
        {
            throw AppException.Conflict("已存在同名文件夹，请换一个名称。");
        }

        var now = _clock.UtcNow;
        folder.Name = name;
        if (!string.IsNullOrWhiteSpace(request.Color))
        {
            folder.Theme = ThemeColors.NormalizeOrDefault(request.Color, folder.Theme);
        }
        folder.UpdatedAt = now;

        _db.AuditLogs.Add(new AuditLog
        {
            Id = Guid.NewGuid(),
            OperatorId = actor.UserId,
            OperatorUsername = actor.Username,
            OperatorName = actor.Name,
            Action = AuditActions.RenameFolder,
            Target = name,
            CreatedAt = now
        });

        await _db.SaveChangesAsync(ct);

        var count = await _db.Diagrams.CountAsync(
            d => d.FolderId == folder.Id && d.OwnerId == actor.UserId && d.DeletedAt == null,
            ct);

        return new FolderDto(folder.Id, folder.Name, folder.Theme, count, folder.CreatedAt, folder.UpdatedAt);
    }

    public async Task DeleteFolderAsync(
        AuthenticatedUserContext actor,
        Guid folderId,
        CancellationToken ct = default)
    {
        var folder = await _db.Folders.FirstOrDefaultAsync(f => f.Id == folderId, ct)
                     ?? throw AppException.NotFound("目标文件夹不存在或已被删除。");

        if (folder.OwnerId != actor.UserId)
        {
            throw AppException.Forbidden("无权删除他人的个人文件夹。", ErrorCodes.ResourceAccessDenied);
        }

        await using var tx = await _db.BeginTransactionAsync(ct);
        var now = _clock.UtcNow;

        // R9：显式将该文件夹下所有图的 folderId 置空回根目录（含数据库级 ON DELETE SET NULL 双重保障）
        await _db.Diagrams
            .Where(d => d.FolderId == folderId)
            .ExecuteUpdateAsync(s => s.SetProperty(d => d.FolderId, (Guid?)null), ct);

        _db.Folders.Remove(folder);
        _db.AuditLogs.Add(new AuditLog
        {
            Id = Guid.NewGuid(),
            OperatorId = actor.UserId,
            OperatorUsername = actor.Username,
            OperatorName = actor.Name,
            Action = AuditActions.DeleteFolder,
            Target = folder.Name,
            CreatedAt = now
        });

        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    private static string ValidateFolderName(string? rawName)
    {
        var name = (rawName ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(name) || name.Length > 60)
        {
            throw AppException.FieldError("name", "文件夹名称不能为空，且长度不能超过 60 个字符。");
        }
        return name;
    }
}
