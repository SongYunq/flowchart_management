namespace FlowchartSystem.Domain.Constants;

public static class RoleCodes
{
    public const string Guest = "Guest";
    public const string User = "User";
    public const string Admin = "Admin";

    public static readonly IReadOnlyList<(string Code, string Name, string Description)> BuiltinRoles =
    [
        (Guest, "访客", "持有效分享链接的匿名访问者"),
        (User, "注册用户", "拥有并管理个人流程图与授权协作"),
        (Admin, "系统管理员", "平台账号、角色授权、元数据与审计管理")
    ];
}

public static class PermissionCodes
{
    public const string DiagramViewShared = "diagram.view_shared";
    public const string DiagramCreate = "diagram.create";
    public const string DiagramEditOwn = "diagram.edit_own";
    public const string DiagramDeleteOwn = "diagram.delete_own";
    public const string DiagramShare = "diagram.share";
    public const string DiagramTransfer = "diagram.transfer";
    public const string DiagramRestore = "diagram.restore";
    public const string DiagramEditShared = "diagram.edit_shared";
    public const string AdminUserManage = "admin.user_manage";
    public const string AdminMetadataView = "admin.metadata_view";
    public const string AdminLogView = "admin.log_view";

    public sealed record PermissionSpec(
        string Code,
        string Name,
        string GroupName,
        short SortOrder,
        IReadOnlyList<string> AssignableRoles);

    public static readonly IReadOnlyList<PermissionSpec> Catalog =
    [
        new(DiagramViewShared, "查看分享链接", "匿名分享", 1, [RoleCodes.Guest]),
        new(DiagramCreate, "新建流程图", "图文档生命周期", 2, [RoleCodes.User, RoleCodes.Admin]),
        new(DiagramEditOwn, "编辑本人流程图", "图文档生命周期", 3, [RoleCodes.User, RoleCodes.Admin]),
        new(DiagramDeleteOwn, "删除本人流程图", "图文档生命周期", 4, [RoleCodes.User, RoleCodes.Admin]),
        new(DiagramShare, "管理分享链接与协作者", "图文档生命周期", 5, [RoleCodes.User]),
        new(DiagramTransfer, "转交所有权", "图文档生命周期", 6, [RoleCodes.User]),
        new(DiagramRestore, "还原已删除的图", "图文档生命周期", 7, [RoleCodes.User]),
        new(DiagramEditShared, "编辑受邀协作的图", "图文档生命周期", 8, [RoleCodes.User]),
        new(AdminUserManage, "管理用户与角色授权", "系统管理", 9, [RoleCodes.Admin]),
        new(AdminMetadataView, "查看全站图文档元数据", "系统管理", 10, [RoleCodes.Admin]),
        new(AdminLogView, "查询操作日志", "系统管理", 11, [RoleCodes.Admin])
    ];

    public static bool IsAssignableToRole(string roleCode, string permissionCode) =>
        Catalog.Any(p => p.Code == permissionCode && p.AssignableRoles.Contains(roleCode));
}

public static class CollaboratorAccessLevels
{
    public const string View = "view";
    public const string Edit = "edit";

    public static bool IsValid(string? value) => value is View or Edit;
}

public static class ShareModes
{
    public const string Latest = "latest";
    public const string Fixed = "fixed";

    public static bool IsValid(string? value) => value is Latest or Fixed;
}

public static class ShareLinkStatuses
{
    public const string Active = "active";
    public const string Expired = "expired";
    public const string Revoked = "revoked";
}

public static class ThemeColors
{
    public static readonly IReadOnlyList<string> All =
    [
        "teal", "cobalt", "amber", "terracotta", "indigo", "slate"
    ];

    public static string NormalizeOrDefault(string? color, string fallback = "teal") =>
        !string.IsNullOrWhiteSpace(color) && All.Contains(color.Trim().ToLowerInvariant())
            ? color.Trim().ToLowerInvariant()
            : fallback;
}

public static class DomainLimits
{
    public const int MaxXmlBytes = 5 * 1024 * 1024; // 5,242,880 B (5 MB)
    public const int MaxThumbnailBytes = 256 * 1024; // 256 KB
    public const int MaxRetainedVersions = 20;
    public const int RecycleRetentionDays = 30;
    public const string DeleteConfirmationPhrase = "彻底删除";
}

public static class AuditActions
{
    public const string Login = "登录系统";
    public const string ChangePassword = "修改密码";

    public const string CreateUser = "新建账号";
    public const string DisableUser = "停用账号";
    public const string EnableUser = "启用账号";
    public const string ResetPassword = "重置密码";
    public const string AssignRoles = "授予角色";

    public const string EnableRolePermission = "启用角色权限";
    public const string DisableRolePermission = "停用角色权限";

    public const string CreateFolder = "新建文件夹";
    public const string RenameFolder = "重命名文件夹";
    public const string DeleteFolder = "删除文件夹";

    public const string CreateDiagram = "新建流程图";
    public const string ImportDiagram = "导入流程图";
    public const string SaveDiagram = "保存流程图";
    public const string RenameDiagram = "重命名流程图";
    public const string MoveDiagram = "移动流程图";
    public const string CopyDiagram = "复制流程图";
    public const string RollbackDiagram = "回滚流程图";

    public const string MoveToRecycleBin = "移入回收站";
    public const string RestoreDiagram = "还原流程图";
    public const string PurgeDiagram = "彻底删除流程图";

    public const string CreateShareLink = "创建分享链接";
    public const string RevokeShareLink = "撤销分享链接";
    public const string AddCollaborator = "添加协作者";
    public const string UpdateCollaborator = "调整协作权限";
    public const string RemoveCollaborator = "移除协作者";
    public const string TransferOwnership = "转交所有权";
}
