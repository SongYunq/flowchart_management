using System.Text;
using FlowchartSystem.GreyBoxTests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace FlowchartSystem.GreyBoxTests.Tests;

/// <summary>模块二：密码加盐慢哈希存储、会话吊销落库、权限缓存同步与越权纵深防御灰盒测试。</summary>
public sealed class GB2_SecurityStorageAndSessionTests : GreyBoxTestBase
{
    public GB2_SecurityStorageAndSessionTests(GreyBoxFactory factory) : base(factory) { }

    [Fact(DisplayName = "GB-SEC-01 相同明文密码存入不同的 16 字节随机盐与 32 字节 PBKDF2 哈希（T5）")]
    public async Task GB_SEC_01_PasswordStoredAsSaltedPbkdf2Hash()
    {
        const string samePassword = "Identical#Password2026";
        var u1 = await NewUserAsync(password: samePassword);
        var u2 = await NewUserAsync(password: samePassword);

        await Factory.WithDbAsync(async db =>
        {
            var row1 = await db.Users.AsNoTracking().FirstAsync(u => u.Id == u1.UserId);
            var row2 = await db.Users.AsNoTracking().FirstAsync(u => u.Id == u2.UserId);

            Assert.DoesNotContain(samePassword, row1.PasswordHash);
            Assert.NotEqual(row1.PasswordSalt, row2.PasswordSalt);
            Assert.NotEqual(row1.PasswordHash, row2.PasswordHash);
            Assert.Equal(16, Convert.FromBase64String(row1.PasswordSalt).Length);
            Assert.Equal(32, Convert.FromBase64String(row1.PasswordHash).Length);
        });
    }

    [Fact(DisplayName = "GB-SEC-02 user_sessions 仅存 SHA-256 哈希；登出仅精确吊销当前会话令牌（T5）")]
    public async Task GB_SEC_02_SessionStoresSha256HashAndSingleLogout()
    {
        var user = await NewUserAsync();
        var second = await LoginAsync(user.Username, DefaultPassword);

        var hash1 = Sha256Hex(Encoding.UTF8.GetBytes(user.Token!));
        var hash2 = Sha256Hex(Encoding.UTF8.GetBytes(second.Token!));

        await Factory.WithDbAsync(async db =>
        {
            var sessions = await db.UserSessions.AsNoTracking().Where(s => s.UserId == user.UserId).ToListAsync();
            Assert.Contains(sessions, s => s.TokenHash == hash1 && s.RevokedAt == null);
            Assert.Contains(sessions, s => s.TokenHash == hash2 && s.RevokedAt == null);
            Assert.DoesNotContain(sessions, s => s.TokenHash == user.Token);
        });

        await user.Post("/api/v1/auth/logout").ShouldBe(HttpStatusCode.NoContent);

        await Factory.WithDbAsync(async db =>
        {
            var s1 = await db.UserSessions.AsNoTracking().FirstAsync(s => s.TokenHash == hash1);
            var s2 = await db.UserSessions.AsNoTracking().FirstAsync(s => s.TokenHash == hash2);
            Assert.NotNull(s1.RevokedAt);
            Assert.Null(s2.RevokedAt);
        });

        await user.Get("/api/v1/users/me").ShouldFail(HttpStatusCode.Unauthorized, "UNAUTHORIZED");
        await second.Get("/api/v1/users/me").ShouldBe(HttpStatusCode.OK);
    }

    [Fact(DisplayName = "GB-SEC-03 改密、重置密码、停用账号均在库内批量吊销历史会话（T5 / N2）")]
    public async Task GB_SEC_03_PasswordChangeResetAndDisableRevokeAllSessions()
    {
        var admin = await AdminClientAsync();

        // 1. 修改本人密码：旧会话全部 revoked_at 非空，同时新增新会话
        var userA = await NewUserAsync();
        var userA2 = await LoginAsync(userA.Username, DefaultPassword);
        var aHash1 = Sha256Hex(Encoding.UTF8.GetBytes(userA.Token!));
        var aHash2 = Sha256Hex(Encoding.UTF8.GetBytes(userA2.Token!));

        await userA.Put("/api/v1/users/me/password", new
        {
            currentPassword = DefaultPassword,
            newPassword = "Changed#Pass2026"
        }).ShouldBe(HttpStatusCode.OK);

        await Factory.WithDbAsync(async db =>
        {
            Assert.NotNull((await db.UserSessions.AsNoTracking().FirstAsync(s => s.TokenHash == aHash1)).RevokedAt);
            Assert.NotNull((await db.UserSessions.AsNoTracking().FirstAsync(s => s.TokenHash == aHash2)).RevokedAt);
        });
        await userA2.Get("/api/v1/users/me").ShouldFail(HttpStatusCode.Unauthorized, "UNAUTHORIZED");

        // 2. 管理员重置密码：全会话吊销
        var userB = await NewUserAsync();
        var bHash = Sha256Hex(Encoding.UTF8.GetBytes(userB.Token!));
        await admin.Put($"/api/v1/admin/users/{userB.UserId}/password", new { newPassword = "Reset#Pass2026" })
            .ShouldBe(HttpStatusCode.NoContent);

        await Factory.WithDbAsync(async db =>
        {
            Assert.NotNull((await db.UserSessions.AsNoTracking().FirstAsync(s => s.TokenHash == bHash)).RevokedAt);
        });
        await userB.Get("/api/v1/users/me").ShouldFail(HttpStatusCode.Unauthorized, "UNAUTHORIZED");

        // 3. 管理员停用账号：全会话吊销且返回 403 ACCOUNT_DISABLED
        var userC = await NewUserAsync();
        var cHash = Sha256Hex(Encoding.UTF8.GetBytes(userC.Token!));
        await admin.Patch($"/api/v1/admin/users/{userC.UserId}/status", new { isActive = false })
            .ShouldBe(HttpStatusCode.OK);

        await Factory.WithDbAsync(async db =>
        {
            Assert.NotNull((await db.UserSessions.AsNoTracking().FirstAsync(s => s.TokenHash == cHash)).RevokedAt);
        });
        await userC.Get("/api/v1/users/me").ShouldFail(HttpStatusCode.Forbidden, "ACCOUNT_DISABLED");
    }

    [Fact(DisplayName = "GB-SEC-04 RolePermissionCache 内存缓存命中、主动失效与 SQL 旁路对比（A4 / §1.3）")]
    public async Task GB_SEC_04_RolePermissionCacheLifecycle()
    {
        var admin = await AdminClientAsync();
        var user = await NewUserAsync();
        var diagramId = await CreateDiagramAsync(user);
        await SaveDiagramAsync(user, diagramId, 0, "<mxfile/>");

        await WithRestoredPermissionsAsync("User", async () =>
        {
            // 关闭 User 的分享权限 -> DB 落库 false 且缓存立即失效 -> 用户立即 403
            await admin.Put("/api/v1/admin/roles/User/permissions", new
            {
                enabledPermissions = new[]
                {
                    "diagram.create", "diagram.edit_own", "diagram.delete_own",
                    "diagram.transfer", "diagram.restore", "diagram.edit_shared"
                }
            }).ShouldBe(HttpStatusCode.OK);

            await user.Post($"/api/v1/diagrams/{diagramId}/share-links", new { mode = "latest" })
                .ShouldFail(HttpStatusCode.Forbidden, "PERMISSION_DENIED");
            Assert.True(Factory.GetMemoryCache().TryGetValue("auth:enabled_role_permissions", out _));

            await Factory.WithDbAsync(async db =>
            {
                var row = await db.RolePermissions.AsNoTracking()
                    .FirstAsync(rp => rp.RoleCode == "User" && rp.PermissionCode == "diagram.share");
                Assert.False(row.IsEnabled);
            });

            // 旁路直接改数据库为 true：未失效内存缓存前接口仍受旧缓存控制（403）
            await using (var conn = await Factory.OpenRawConnectionAsync())
            {
                await using var cmd = new NpgsqlCommand(
                    "UPDATE role_permissions SET is_enabled = true WHERE role_code = 'User' AND permission_code = 'diagram.share'",
                    conn);
                await cmd.ExecuteNonQueryAsync();
            }

            await user.Post($"/api/v1/diagrams/{diagramId}/share-links", new { mode = "latest" })
                .ShouldFail(HttpStatusCode.Forbidden, "PERMISSION_DENIED");

            // 触发缓存失效后立即读取新矩阵并放行（201）
            Factory.GetRolePermissionCache().Invalidate();
            await user.Post($"/api/v1/diagrams/{diagramId}/share-links", new { mode = "latest" })
                .ShouldBe(HttpStatusCode.Created);
        });
    }

    [Fact(DisplayName = "GB-SEC-05 纵深防御：向库内注入管理员协作脏数据后仍阻断其读取或导出他人图（N1 / T6）")]
    public async Task GB_SEC_05_DefenseInDepthBlocksAdminEvenWithCollaboratorRow()
    {
        var owner = await NewUserAsync();
        var admin = await AdminClientAsync();
        var diagramId = await CreateDiagramAsync(owner);
        await SaveDiagramAsync(owner, diagramId, 0, "<mxfile><diagram>机密</diagram></mxfile>");

        var adminId = await Factory.WithDbAsync(async db =>
            (await db.Users.AsNoTracking().FirstAsync(u => u.Username == AdminUsername)).Id);

        await using (var conn = await Factory.OpenRawConnectionAsync())
        {
            await using var cmd = new NpgsqlCommand(
                "INSERT INTO diagram_collaborators (diagram_id, user_id, access, granted_at, updated_at) VALUES (@d, @u, 'edit', now(), now())",
                conn);
            cmd.Parameters.AddWithValue("d", diagramId);
            cmd.Parameters.AddWithValue("u", adminId);
            await cmd.ExecuteNonQueryAsync();
        }

        try
        {
            var collabList = await admin.Get("/api/v1/diagrams?scope=collaborated").ShouldBe(HttpStatusCode.OK);
            Assert.Empty(collabList.Items());

            foreach (var resp in new[]
            {
                await admin.Get($"/api/v1/diagrams/{diagramId}"),
                await admin.Get($"/api/v1/diagrams/{diagramId}/versions"),
                await admin.Get($"/api/v1/diagrams/{diagramId}/export"),
                await admin.Post($"/api/v1/diagrams/{diagramId}/copy", new { }),
                await admin.Put($"/api/v1/diagrams/{diagramId}/content", new { baseVersion = 1, forceOverwrite = true, xml = "<mxfile/>" })
            })
            {
                Assert.Equal(HttpStatusCode.Forbidden, resp.StatusCode);
                var body = await resp.Content.ReadAsStringAsync();
                Assert.DoesNotContain("<mxfile", body);
            }
        }
        finally
        {
            await using var conn = await Factory.OpenRawConnectionAsync();
            await using var cmd = new NpgsqlCommand(
                "DELETE FROM diagram_collaborators WHERE diagram_id = @d AND user_id = @u", conn);
            cmd.Parameters.AddWithValue("d", diagramId);
            cmd.Parameters.AddWithValue("u", adminId);
            await cmd.ExecuteNonQueryAsync();
        }
    }

    [Fact(DisplayName = "GB-SEC-06 参数化查询防 SQL 注入验证：注入载荷不破坏库表结构")]
    public async Task GB_SEC_06_SqlInjectionPayloadsAreNeutralized()
    {
        var admin = await AdminClientAsync();
        var user = await NewUserAsync();
        var beforeUsers = await Factory.WithDbAsync(db => db.Users.CountAsync());

        const string payload = "' OR '1'='1'; DROP TABLE users; --";
        await AnonymousClient().Post("/api/v1/auth/login", new { username = payload, password = payload })
            .ShouldFail(HttpStatusCode.Unauthorized, "INVALID_CREDENTIALS");
        await AnonymousClient().Get($"/api/v1/shares/{Uri.EscapeDataString(payload)}")
            .ShouldFail(HttpStatusCode.NotFound, "SHARE_LINK_INVALID");
        Assert.Empty((await user.Get($"/api/v1/diagrams?keyword={Uri.EscapeDataString(payload)}").ShouldBe(HttpStatusCode.OK)).Items());
        Assert.Empty((await admin.Get($"/api/v1/admin/audit-logs?target={Uri.EscapeDataString(payload)}").ShouldBe(HttpStatusCode.OK)).Items());

        var afterUsers = await Factory.WithDbAsync(db => db.Users.CountAsync());
        Assert.Equal(beforeUsers, afterUsers);
    }
}
