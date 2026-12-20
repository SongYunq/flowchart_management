using FlowchartSystem.Application.Abstractions;
using FlowchartSystem.GreyBoxTests.Infrastructure;
using FlowchartSystem.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace FlowchartSystem.GreyBoxTests.Tests;

/// <summary>模块一：PostgreSQL 物理表结构、约束、索引、级联删除与幂等建库灰盒验证。</summary>
public sealed class GB1_DatabaseSchemaAndConstraintsTests : GreyBoxTestBase
{
    public GB1_DatabaseSchemaAndConstraintsTests(GreyBoxFactory factory) : base(factory) { }

    [Fact(DisplayName = "GB-DB-01 验证 14 张规范化表结构及 XML 大字段物理分表策略（T4）")]
    public async Task GB_DB_01_SchemaTablesAndLargeObjectSeparation()
    {
        await using var conn = await Factory.OpenRawConnectionAsync();

        var expectedTables = new[]
        {
            "users", "roles", "permissions", "role_permissions", "user_roles", "user_sessions",
            "folders", "diagrams", "diagram_contents", "diagram_versions",
            "diagram_collaborators", "share_snapshots", "share_links", "audit_logs"
        };

        var actualTables = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        await using (var cmd = new NpgsqlCommand(
            "SELECT table_name FROM information_schema.tables WHERE table_schema = 'public' AND table_type = 'BASE TABLE'", conn))
        await using (var reader = await cmd.ExecuteReaderAsync())
        {
            while (await reader.ReadAsync())
            {
                actualTables.Add(reader.GetString(0));
            }
        }

        foreach (var table in expectedTables)
        {
            Assert.Contains(table, actualTables);
        }

        // diagrams 主表绝不存 xml_content；三个大字段分表 xml_content 必须为 PostgreSQL text (TOAST)
        await using (var cmd = new NpgsqlCommand(
            "SELECT table_name, column_name, data_type FROM information_schema.columns WHERE table_schema = 'public' AND table_name IN ('diagrams', 'diagram_contents', 'diagram_versions', 'share_snapshots')",
            conn))
        await using (var reader = await cmd.ExecuteReaderAsync())
        {
            var cols = new List<(string Table, string Col, string Type)>();
            while (await reader.ReadAsync())
            {
                cols.Add((reader.GetString(0), reader.GetString(1), reader.GetString(2)));
            }

            Assert.DoesNotContain(cols, c => c.Table == "diagrams" && c.Col == "xml_content");
            Assert.DoesNotContain(cols, c => c.Table == "diagrams" && c.Col == "theme");
            Assert.Contains(cols, c => c.Table == "diagram_contents" && c.Col == "xml_content" && c.Type == "text");
            Assert.Contains(cols, c => c.Table == "diagram_versions" && c.Col == "xml_content" && c.Type == "text");
            Assert.Contains(cols, c => c.Table == "share_snapshots" && c.Col == "xml_content" && c.Type == "text");
        }
    }

    [Fact(DisplayName = "GB-DB-02 验证设计文档 §4.3 全部 16 个核心索引已通过迁移建立且无重复索引")]
    public async Task GB_DB_02_AllDesignedIndexesExist()
    {
        var expectedIndexes = new[]
        {
            "ux_users_username_lower",
            "ux_user_sessions_token",
            "ix_user_sessions_user",
            "ux_folders_owner_name",
            "ix_diagrams_owner_list",
            "ix_diagrams_owner_active_updated",
            "ix_diagrams_owner_active_btrim_title",
            "ix_diagrams_folder_active",
            "ix_diagrams_recycle_purge",
            "ux_diagram_versions_num",
            "ix_collaborators_user",
            "ux_share_snapshots_ver",
            "ux_share_links_token",
            "ix_share_links_diagram",
            "ix_audit_logs_query",
            "ix_audit_logs_created_desc"
        };

        await using var conn = await Factory.OpenRawConnectionAsync();
        var actualIndexes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        await using var cmd = new NpgsqlCommand("SELECT indexname FROM pg_indexes WHERE schemaname = 'public'", conn);
        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            actualIndexes.Add(reader.GetString(0));
        }

        foreach (var idx in expectedIndexes)
        {
            Assert.Contains(idx, actualIndexes);
        }

        Assert.DoesNotContain("ux_users_username", actualIndexes);
        Assert.DoesNotContain("ix_diagrams_owner_active_title", actualIndexes);
    }

    [Fact(DisplayName = "GB-DB-03 直接注入违例数据验证 4 条 PostgreSQL CHECK 约束拦截（23514）")]
    public async Task GB_DB_03_DatabaseCheckConstraintsEnforced()
    {
        var user = await NewUserAsync();
        var other = await NewUserAsync();
        var diagramId = await CreateDiagramAsync(user);
        await SaveDiagramAsync(user, diagramId, 0, "<mxfile/>");

        await using var conn = await Factory.OpenRawConnectionAsync();

        async Task ExpectCheckViolationAsync(string sql, params (string Name, object Value)[] parameters)
        {
            await using var cmd = new NpgsqlCommand(sql, conn);
            foreach (var (name, value) in parameters)
            {
                cmd.Parameters.AddWithValue(name, value);
            }
            var ex = await Assert.ThrowsAsync<PostgresException>(() => cmd.ExecuteNonQueryAsync());
            Assert.Equal("23514", ex.SqlState);
        }

        // 1. ck_roles_fixed
        await ExpectCheckViolationAsync(
            "INSERT INTO roles (code, name, description) VALUES ('Auditor', '审计', 'illegal')");

        // 2. ck_diagrams_size_limit (-1 与 5MB+1)
        await ExpectCheckViolationAsync(
            "INSERT INTO diagrams (id, title, owner_id, creator_id, current_version, size_bytes, show_grid, created_at, updated_at) VALUES (@id, 'bad1', @u, @u, 0, -1, true, now(), now())",
            ("id", Guid.NewGuid()), ("u", user.UserId));
        await ExpectCheckViolationAsync(
            "INSERT INTO diagrams (id, title, owner_id, creator_id, current_version, size_bytes, show_grid, created_at, updated_at) VALUES (@id, 'bad2', @u, @u, 0, 5242881, true, now(), now())",
            ("id", Guid.NewGuid()), ("u", user.UserId));

        // 3. ck_collaborators_access
        await ExpectCheckViolationAsync(
            "INSERT INTO diagram_collaborators (diagram_id, user_id, access, granted_at, updated_at) VALUES (@d, @u, 'admin', now(), now())",
            ("d", diagramId), ("u", other.UserId));

        // 4. ck_share_links_mode (latest 带 fixed_version / fixed 缺 fixed_version)
        await ExpectCheckViolationAsync(
            "INSERT INTO share_links (id, diagram_id, created_by_owner_id, token, mode, fixed_version, visit_count, created_at) VALUES (@id, @d, @u, @t, 'latest', 1, 0, now())",
            ("id", Guid.NewGuid()), ("d", diagramId), ("u", user.UserId), ("t", Guid.NewGuid().ToString("N")));
        await ExpectCheckViolationAsync(
            "INSERT INTO share_links (id, diagram_id, created_by_owner_id, token, mode, fixed_version, visit_count, created_at) VALUES (@id, @d, @u, @t, 'fixed', NULL, 0, now())",
            ("id", Guid.NewGuid()), ("d", diagramId), ("u", user.UserId), ("t", Guid.NewGuid().ToString("N")));
    }

    [Fact(DisplayName = "GB-DB-04 直接注入重复键验证 5 个 PostgreSQL 唯一索引拦截（23505）")]
    public async Task GB_DB_04_DatabaseUniqueIndexesEnforced()
    {
        var user = await NewUserAsync();
        var folderJson = await user.Post("/api/v1/folders", new { name = "唯一夹" }).ShouldBe(HttpStatusCode.Created);
        var folderName = folderJson.Str("name");
        var diagramId = await CreateDiagramAsync(user);
        await SaveDiagramAsync(user, diagramId, 0, "<mxfile/>");
        var (_, token) = await CreateShareAsync(user, diagramId, "fixed", fixedVersion: 1);

        await using var conn = await Factory.OpenRawConnectionAsync();

        async Task ExpectUniqueViolationAsync(string sql, params (string Name, object Value)[] parameters)
        {
            await using var cmd = new NpgsqlCommand(sql, conn);
            foreach (var (name, value) in parameters)
            {
                cmd.Parameters.AddWithValue(name, value);
            }
            var ex = await Assert.ThrowsAsync<PostgresException>(() => cmd.ExecuteNonQueryAsync());
            Assert.Equal("23505", ex.SqlState);
        }

        // 1. ux_users_username_lower（大小写不敏感账号唯一）
        await ExpectUniqueViolationAsync(
            "INSERT INTO users (id, username, name, password_hash, password_salt, is_active, default_show_grid, created_at, updated_at) VALUES (@id, @un, '重复', 'h', 's', true, true, now(), now())",
            ("id", Guid.NewGuid()), ("un", user.Username.ToUpperInvariant()));

        // 2. ux_folders_owner_name
        await ExpectUniqueViolationAsync(
            "INSERT INTO folders (id, owner_id, name, theme, created_at, updated_at) VALUES (@id, @u, @n, 'teal', now(), now())",
            ("id", Guid.NewGuid()), ("u", user.UserId), ("n", folderName));

        // 3. ux_diagram_versions_num
        await ExpectUniqueViolationAsync(
            "INSERT INTO diagram_versions (id, diagram_id, version_number, author_id, size_bytes, show_grid, xml_content, is_rollback, created_at) VALUES (@id, @d, 1, @u, 9, true, '<mxfile/>', false, now())",
            ("id", Guid.NewGuid()), ("d", diagramId), ("u", user.UserId));

        // 4. ux_share_snapshots_ver
        await ExpectUniqueViolationAsync(
            "INSERT INTO share_snapshots (id, diagram_id, source_version, size_bytes, show_grid, xml_content, created_at) VALUES (@id, @d, 1, 9, true, '<mxfile/>', now())",
            ("id", Guid.NewGuid()), ("d", diagramId));

        // 5. ux_share_links_token
        await ExpectUniqueViolationAsync(
            "INSERT INTO share_links (id, diagram_id, created_by_owner_id, token, mode, fixed_version, visit_count, created_at) VALUES (@id, @d, @u, @t, 'latest', NULL, 0, now())",
            ("id", Guid.NewGuid()), ("d", diagramId), ("u", user.UserId), ("t", token));
    }

    [Fact(DisplayName = "GB-DB-05 验证数据库级外键级联规则：删夹置空（R9）与彻底删除级联清零（R8）")]
    public async Task GB_DB_05_ForeignKeyCascadeBehaviors()
    {
        var owner = await NewUserAsync();
        var collab = await NewUserAsync();
        var folderJson = await owner.Post("/api/v1/folders", new { name = "级联夹" }).ShouldBe(HttpStatusCode.Created);
        var folderId = Guid.Parse(folderJson.Str("id"));
        var diagramId = await CreateDiagramAsync(owner, folderId: folderId);
        await SaveDiagramAsync(owner, diagramId, 0, "<mxfile/>");
        await AddCollaboratorAsync(owner, diagramId, collab.UserId, "edit");
        await CreateShareAsync(owner, diagramId, "latest");

        // 1. 直接在数据库删除 folders 行验证 ON DELETE SET NULL 兜底保图
        await using (var conn = await Factory.OpenRawConnectionAsync())
        {
            await using var cmd = new NpgsqlCommand("DELETE FROM folders WHERE id = @fid", conn);
            cmd.Parameters.AddWithValue("fid", folderId);
            Assert.Equal(1, await cmd.ExecuteNonQueryAsync());
        }

        await Factory.WithDbAsync(async db =>
        {
            var diagram = await db.Diagrams.AsNoTracking().FirstAsync(d => d.Id == diagramId);
            Assert.Null(diagram.FolderId);
        });

        // 2. 移入回收站并彻底删除后，验证跨 6 张表级联清零
        await owner.Delete($"/api/v1/diagrams/{diagramId}").ShouldBe(HttpStatusCode.NoContent);
        await owner.Delete($"/api/v1/recycle-bin/diagrams/{diagramId}", new { confirmation = "彻底删除" })
            .ShouldBe(HttpStatusCode.NoContent);

        await Factory.WithDbAsync(async db =>
        {
            Assert.Equal(0, await db.Diagrams.CountAsync(d => d.Id == diagramId));
            Assert.Equal(0, await db.DiagramContents.CountAsync(c => c.DiagramId == diagramId));
            Assert.Equal(0, await db.DiagramVersions.CountAsync(v => v.DiagramId == diagramId));
            Assert.Equal(0, await db.DiagramCollaborators.CountAsync(c => c.DiagramId == diagramId));
            Assert.Equal(0, await db.ShareLinks.CountAsync(l => l.DiagramId == diagramId));
            Assert.Equal(0, await db.ShareSnapshots.CountAsync(s => s.DiagramId == diagramId));
        });
    }

    [Fact(DisplayName = "GB-DB-06 验证 role_permissions 物理仅存 14 条合法矩阵项且空白项不入库（A4）")]
    public async Task GB_DB_06_RolePermissionsMatrixIntegrity()
    {
        await Factory.WithDbAsync(async db =>
        {
            Assert.Equal(14, await db.RolePermissions.CountAsync());
        });

        var admin = await AdminClientAsync();
        await admin.Put("/api/v1/admin/roles/User/permissions", new
        {
            enabledPermissions = new[] { "diagram.create", "admin.user_manage" }
        }).ShouldFail(HttpStatusCode.UnprocessableEntity, "PERMISSION_NOT_ASSIGNABLE");

        await Factory.WithDbAsync(async db =>
        {
            Assert.Equal(14, await db.RolePermissions.CountAsync());
        });
    }

    [Fact(DisplayName = "GB-DB-07 重复执行 DatabaseSeeder.InitializeAndSeedAsync 保持数据库完全幂等")]
    public async Task GB_DB_07_DatabaseSeederIsIdempotent()
    {
        var before = await Factory.WithDbAsync(async db => new
        {
            Users = await db.Users.CountAsync(),
            Roles = await db.Roles.CountAsync(),
            Perms = await db.Permissions.CountAsync(),
            RolePerms = await db.RolePermissions.CountAsync(),
            Diagrams = await db.Diagrams.CountAsync(),
            Logs = await db.AuditLogs.CountAsync()
        });

        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var hasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher>();
            var clock = scope.ServiceProvider.GetRequiredService<IClock>();
            await DatabaseSeeder.InitializeAndSeedAsync(db, hasher, clock);
        }

        var after = await Factory.WithDbAsync(async db => new
        {
            Users = await db.Users.CountAsync(),
            Roles = await db.Roles.CountAsync(),
            Perms = await db.Permissions.CountAsync(),
            RolePerms = await db.RolePermissions.CountAsync(),
            Diagrams = await db.Diagrams.CountAsync(),
            Logs = await db.AuditLogs.CountAsync()
        });

        Assert.Equal(before, after);
    }
}
