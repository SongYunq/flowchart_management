using System.Text;
using FlowchartSystem.Application.Abstractions;
using FlowchartSystem.Domain.Constants;
using FlowchartSystem.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FlowchartSystem.Infrastructure.Persistence;

public static class DatabaseSeeder
{
    public static async Task InitializeAndSeedAsync(
        AppDbContext db,
        IPasswordHasher passwordHasher,
        IClock clock,
        CancellationToken ct = default)
    {
        await db.Database.MigrateAsync(ct);

        // PostgreSQL 表达式唯一索引与高频查询复合索引（幂等创建）
        await db.Database.ExecuteSqlRawAsync(
            """
            CREATE UNIQUE INDEX IF NOT EXISTS ux_users_username_lower ON users (LOWER(username));
            CREATE INDEX IF NOT EXISTS ix_audit_logs_created_desc ON audit_logs (created_at DESC, id DESC);
            CREATE INDEX IF NOT EXISTS ix_diagrams_owner_active_title ON diagrams (owner_id, title) WHERE deleted_at IS NULL;
            CREATE INDEX IF NOT EXISTS ix_diagrams_owner_active_btrim_title ON diagrams (owner_id, btrim(title)) WHERE deleted_at IS NULL;
            CREATE INDEX IF NOT EXISTS ix_diagrams_owner_active_updated ON diagrams (owner_id, updated_at DESC) WHERE deleted_at IS NULL;
            """,
            ct);

        var now = clock.UtcNow;

        // 1. 幂等初始化并同步固定的三类内置角色（A3）
        var existingRoles = await db.Roles.ToDictionaryAsync(r => r.Code, ct);
        foreach (var (code, name, desc) in RoleCodes.BuiltinRoles)
        {
            if (!existingRoles.TryGetValue(code, out var role))
            {
                db.Roles.Add(new Role { Code = code, Name = name, Description = desc });
            }
            else
            {
                role.Name = name;
                role.Description = desc;
            }
        }

        // 2. 幂等初始化并同步 11 个标准权限显示名称
        var existingPerms = await db.Permissions.ToDictionaryAsync(p => p.Code, ct);
        foreach (var spec in PermissionCodes.Catalog)
        {
            if (!existingPerms.TryGetValue(spec.Code, out var perm))
            {
                db.Permissions.Add(new Permission
                {
                    Code = spec.Code,
                    Name = spec.Name,
                    GroupName = spec.GroupName,
                    SortOrder = spec.SortOrder
                });
            }
            else
            {
                perm.Name = spec.Name;
                perm.GroupName = spec.GroupName;
                perm.SortOrder = spec.SortOrder;
            }
        }

        await db.SaveChangesAsync(ct);

        // 3. 幂等初始化课程权限矩阵勾选的 14 条合法角色权限关系（空白格绝不入库 A4）
        var existingRolePerms = await db.RolePermissions
            .Select(rp => new { rp.RoleCode, rp.PermissionCode })
            .ToListAsync(ct);

        foreach (var spec in PermissionCodes.Catalog)
        {
            foreach (var roleCode in spec.AssignableRoles)
            {
                if (!existingRolePerms.Any(x => x.RoleCode == roleCode && x.PermissionCode == spec.Code))
                {
                    db.RolePermissions.Add(new RolePermission
                    {
                        RoleCode = roleCode,
                        PermissionCode = spec.Code,
                        IsEnabled = true,
                        UpdatedAt = now
                    });
                }
            }
        }

        await db.SaveChangesAsync(ct);

        // 4. 若首次启动无任何用户，初始化预置验收账号与标准 .drawio 示例流程图
        if (await db.Users.AnyAsync(ct))
        {
            return;
        }

        User CreateSeededUser(string username, string name, string password, string[] roles)
        {
            var (hash, salt) = passwordHasher.HashPassword(password);
            var user = new User
            {
                Id = Guid.NewGuid(),
                Username = username,
                Name = name,
                PasswordHash = hash,
                PasswordSalt = salt,
                IsActive = true,
                DefaultShowGrid = true,
                CreatedAt = now.AddDays(-5),
                UpdatedAt = now.AddDays(-5)
            };
            foreach (var role in roles)
            {
                user.UserRoles.Add(new UserRole
                {
                    UserId = user.Id,
                    RoleCode = role,
                    AssignedAt = now.AddDays(-5)
                });
            }
            return user;
        }

        var admin = CreateSeededUser("admin", "系统管理员", "Admin1234!", [RoleCodes.User, RoleCodes.Admin]);
        var lin = CreateSeededUser("lin", "林晓", "User1234!", [RoleCodes.User]);
        var chen = CreateSeededUser("chen", "陈屿", "User1234!", [RoleCodes.User]);
        var zhou = CreateSeededUser("zhou", "周宁", "User1234!", [RoleCodes.User]);

        db.Users.AddRange(admin, lin, chen, zhou);

        var folderDesign = new Folder
        {
            Id = Guid.NewGuid(),
            OwnerId = lin.Id,
            Name = "产品设计",
            Theme = "teal",
            CreatedAt = now.AddDays(-4),
            UpdatedAt = now.AddDays(-2)
        };
        var folderCourse = new Folder
        {
            Id = Guid.NewGuid(),
            OwnerId = lin.Id,
            Name = "课程作业",
            Theme = "cobalt",
            CreatedAt = now.AddDays(-3),
            UpdatedAt = now.AddDays(-1)
        };
        db.Folders.AddRange(folderDesign, folderCourse);

        var sampleXmlV1 = BuildSampleDrawioXml("用户注册流程", "填写注册信息", "验证账号有效性", "完成账号注册");
        var sampleXmlV2 = BuildSampleDrawioXml("用户注册与登录流程", "输入账号与密码", "校验登录信息", "进入个人工作台");
        var sampleThumb = BuildSampleThumbnailSvg("#0f766e", "#f0fdfa", "输入账号", "身份校验", "进入首页");

        var regDiagramId = Guid.NewGuid();
        var v1Bytes = Encoding.UTF8.GetByteCount(sampleXmlV1);
        var v2Bytes = Encoding.UTF8.GetByteCount(sampleXmlV2);

        var regDiagram = new Diagram
        {
            Id = regDiagramId,
            Title = "用户注册与登录流程",
            OwnerId = lin.Id,
            CreatorId = lin.Id,
            FolderId = folderDesign.Id,
            CurrentVersion = 2,
            SizeBytes = v2Bytes,
            ShowGrid = true,
            Theme = "teal",
            Thumbnail = sampleThumb,
            CreatedAt = now.AddDays(-3),
            UpdatedAt = now.AddHours(-2)
        };

        db.Diagrams.Add(regDiagram);
        db.DiagramContents.Add(new DiagramContent
        {
            DiagramId = regDiagramId,
            XmlContent = sampleXmlV2,
            UpdatedAt = now.AddHours(-2)
        });
        db.DiagramVersions.AddRange(
            new DiagramVersion
            {
                Id = Guid.NewGuid(),
                DiagramId = regDiagramId,
                VersionNumber = 1,
                AuthorId = lin.Id,
                SizeBytes = v1Bytes,
                ShowGrid = true,
                Thumbnail = sampleThumb,
                XmlContent = sampleXmlV1,
                CreatedAt = now.AddDays(-3)
            },
            new DiagramVersion
            {
                Id = Guid.NewGuid(),
                DiagramId = regDiagramId,
                VersionNumber = 2,
                AuthorId = chen.Id,
                SizeBytes = v2Bytes,
                ShowGrid = true,
                Thumbnail = sampleThumb,
                XmlContent = sampleXmlV2,
                CreatedAt = now.AddHours(-2)
            });

        db.DiagramCollaborators.AddRange(
            new DiagramCollaborator
            {
                DiagramId = regDiagramId,
                UserId = chen.Id,
                Access = CollaboratorAccessLevels.Edit,
                GrantedAt = now.AddDays(-2),
                UpdatedAt = now.AddDays(-2)
            },
            new DiagramCollaborator
            {
                DiagramId = regDiagramId,
                UserId = zhou.Id,
                Access = CollaboratorAccessLevels.View,
                GrantedAt = now.AddDays(-2),
                UpdatedAt = now.AddDays(-2)
            });

        var shareXml = BuildSampleDrawioXml("请假申请审批流程", "提交请假申请", "部门主管审批", "归档考勤记录");
        var shareBytes = Encoding.UTF8.GetByteCount(shareXml);
        var shareThumb = BuildSampleThumbnailSvg("#1d4ed8", "#eff6ff", "提交申请", "主管审批", "考勤归档");
        var shareDiagramId = Guid.NewGuid();

        db.Diagrams.Add(new Diagram
        {
            Id = shareDiagramId,
            Title = "请假申请审批流程",
            OwnerId = lin.Id,
            CreatorId = lin.Id,
            FolderId = folderCourse.Id,
            CurrentVersion = 1,
            SizeBytes = shareBytes,
            ShowGrid = true,
            Theme = "cobalt",
            Thumbnail = shareThumb,
            CreatedAt = now.AddDays(-1),
            UpdatedAt = now.AddDays(-1)
        });
        db.DiagramContents.Add(new DiagramContent
        {
            DiagramId = shareDiagramId,
            XmlContent = shareXml,
            UpdatedAt = now.AddDays(-1)
        });
        db.DiagramVersions.Add(new DiagramVersion
        {
            Id = Guid.NewGuid(),
            DiagramId = shareDiagramId,
            VersionNumber = 1,
            AuthorId = lin.Id,
            SizeBytes = shareBytes,
            ShowGrid = true,
            Thumbnail = shareThumb,
            XmlContent = shareXml,
            CreatedAt = now.AddDays(-1)
        });

        db.AuditLogs.AddRange(
            new AuditLog
            {
                Id = Guid.NewGuid(),
                OperatorId = admin.Id,
                OperatorUsername = admin.Username,
                OperatorName = admin.Name,
                Action = AuditActions.CreateUser,
                Target = $"{lin.Name}（@{lin.Username}）",
                CreatedAt = now.AddDays(-5)
            },
            new AuditLog
            {
                Id = Guid.NewGuid(),
                OperatorId = lin.Id,
                OperatorUsername = lin.Username,
                OperatorName = lin.Name,
                Action = AuditActions.CreateDiagram,
                Target = regDiagram.Title,
                CreatedAt = now.AddDays(-3)
            },
            new AuditLog
            {
                Id = Guid.NewGuid(),
                OperatorId = lin.Id,
                OperatorUsername = lin.Username,
                OperatorName = lin.Name,
                Action = AuditActions.AddCollaborator,
                Target = $"{regDiagram.Title} · {chen.Name}",
                CreatedAt = now.AddDays(-2)
            },
            new AuditLog
            {
                Id = Guid.NewGuid(),
                OperatorId = chen.Id,
                OperatorUsername = chen.Username,
                OperatorName = chen.Name,
                Action = AuditActions.SaveDiagram,
                Target = regDiagram.Title,
                CreatedAt = now.AddHours(-2)
            });

        await db.SaveChangesAsync(ct);
    }

    private static string BuildSampleDrawioXml(string pageName, string step1, string step2, string step3) =>
        $"""
        <mxfile host="localhost" modified="2026-12-13T00:00:00.000Z" agent="FlowchartSystem" version="24.0.0" type="embed">
          <diagram id="page-1" name="{pageName}">
            <mxGraphModel dx="1040" dy="640" grid="1" gridSize="10" guides="1" tooltips="1" connect="1" arrows="1" fold="1" page="1" pageScale="1" pageWidth="827" pageHeight="1169" math="0" shadow="0">
              <root>
                <mxCell id="0" />
                <mxCell id="1" parent="0" />
                <mxCell id="n1" value="{step1}" style="rounded=1;whiteSpace=wrap;html=1;arcSize=50;fillColor=#ecfdf5;strokeColor=#10b981;fontColor=#065f46;fontStyle=1;strokeWidth=2;" vertex="1" parent="1">
                  <mxGeometry x="90" y="180" width="160" height="54" as="geometry" />
                </mxCell>
                <mxCell id="n2" value="{step2}" style="rounded=1;whiteSpace=wrap;html=1;fillColor=#eff6ff;strokeColor=#2563eb;fontColor=#1e40af;fontStyle=1;strokeWidth=2;" vertex="1" parent="1">
                  <mxGeometry x="320" y="180" width="180" height="54" as="geometry" />
                </mxCell>
                <mxCell id="n3" value="{step3}" style="rounded=1;whiteSpace=wrap;html=1;arcSize=50;fillColor=#fffbeb;strokeColor=#f59e0b;fontColor=#92400e;fontStyle=1;strokeWidth=2;" vertex="1" parent="1">
                  <mxGeometry x="570" y="180" width="180" height="54" as="geometry" />
                </mxCell>
                <mxCell id="e1" style="edgeStyle=orthogonalEdgeStyle;rounded=1;orthogonalLoop=1;jettySize=auto;html=1;strokeColor=#64748b;strokeWidth=2;" edge="1" parent="1" source="n1" target="n2">
                  <mxGeometry relative="1" as="geometry" />
                </mxCell>
                <mxCell id="e2" style="edgeStyle=orthogonalEdgeStyle;rounded=1;orthogonalLoop=1;jettySize=auto;html=1;strokeColor=#64748b;strokeWidth=2;" edge="1" parent="1" source="n2" target="n3">
                  <mxGeometry relative="1" as="geometry" />
                </mxCell>
              </root>
            </mxGraphModel>
          </diagram>
        </mxfile>
        """;

    private static string BuildSampleThumbnailSvg(string stroke, string fill, string a, string b, string c)
    {
        var svg = $"""<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 360 160" fill="none"><rect width="360" height="160" fill="#fafbfc"/><path d="M98 80h34M228 80h34" stroke="#94a3b8" stroke-width="2" stroke-linecap="round"/><rect x="18" y="58" width="80" height="44" rx="22" fill="{fill}" stroke="{stroke}" stroke-width="1.8"/><rect x="132" y="58" width="96" height="44" rx="10" fill="#ffffff" stroke="{stroke}" stroke-width="1.8"/><rect x="262" y="58" width="80" height="44" rx="22" fill="{fill}" stroke="{stroke}" stroke-width="1.8"/><g font-family="sans-serif" font-size="11" font-weight="600" fill="#121316" text-anchor="middle" dominant-baseline="central"><text x="58" y="80">{a}</text><text x="180" y="80">{b}</text><text x="302" y="80">{c}</text></g></svg>""";
        return "data:image/svg+xml;base64," + Convert.ToBase64String(Encoding.UTF8.GetBytes(svg));
    }
}
