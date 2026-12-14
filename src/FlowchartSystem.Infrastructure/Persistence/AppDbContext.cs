using FlowchartSystem.Application.Abstractions;
using FlowchartSystem.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace FlowchartSystem.Infrastructure.Persistence;

public class AppDbContext : DbContext, IAppDbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options)
    {
    }

    public DbSet<User> Users => Set<User>();
    public DbSet<Role> Roles => Set<Role>();
    public DbSet<Permission> Permissions => Set<Permission>();
    public DbSet<UserRole> UserRoles => Set<UserRole>();
    public DbSet<RolePermission> RolePermissions => Set<RolePermission>();
    public DbSet<UserSession> UserSessions => Set<UserSession>();
    public DbSet<Folder> Folders => Set<Folder>();
    public DbSet<Diagram> Diagrams => Set<Diagram>();
    public DbSet<DiagramContent> DiagramContents => Set<DiagramContent>();
    public DbSet<DiagramVersion> DiagramVersions => Set<DiagramVersion>();
    public DbSet<DiagramCollaborator> DiagramCollaborators => Set<DiagramCollaborator>();
    public DbSet<ShareSnapshot> ShareSnapshots => Set<ShareSnapshot>();
    public DbSet<ShareLink> ShareLinks => Set<ShareLink>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();

    public Task<IDbContextTransaction> BeginTransactionAsync(CancellationToken ct = default) =>
        Database.BeginTransactionAsync(ct);

    public Task<Diagram?> LockDiagramForUpdateAsync(Guid diagramId, CancellationToken ct = default) =>
        Diagrams
            .FromSqlInterpolated($"SELECT * FROM diagrams WHERE id = {diagramId} FOR UPDATE")
            .FirstOrDefaultAsync(ct);

    public Task<int> IncrementShareVisitCountAsync(Guid linkId, CancellationToken ct = default) =>
        ShareLinks
            .Where(l => l.Id == linkId)
            .ExecuteUpdateAsync(s => s.SetProperty(l => l.VisitCount, l => l.VisitCount + 1), ct);

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        // 1. users
        modelBuilder.Entity<User>(b =>
        {
            b.ToTable("users");
            b.HasKey(x => x.Id);
            b.Property(x => x.Id).HasColumnName("id");
            b.Property(x => x.Username).HasColumnName("username").HasMaxLength(24).IsRequired();
            b.Property(x => x.Name).HasColumnName("name").HasMaxLength(24).IsRequired();
            b.Property(x => x.PasswordHash).HasColumnName("password_hash").HasMaxLength(128).IsRequired();
            b.Property(x => x.PasswordSalt).HasColumnName("password_salt").HasMaxLength(64).IsRequired();
            b.Property(x => x.IsActive).HasColumnName("is_active").HasDefaultValue(true);
            b.Property(x => x.DefaultShowGrid).HasColumnName("default_show_grid").HasDefaultValue(true);
            b.Property(x => x.CreatedAt).HasColumnName("created_at").IsRequired();
            b.Property(x => x.UpdatedAt).HasColumnName("updated_at").IsRequired();

            b.HasIndex(x => x.Username).IsUnique().HasDatabaseName("ux_users_username");
        });

        // 2. roles
        modelBuilder.Entity<Role>(b =>
        {
            b.ToTable("roles", t => t.HasCheckConstraint("ck_roles_fixed", "code IN ('Guest', 'User', 'Admin')"));
            b.HasKey(x => x.Code);
            b.Property(x => x.Code).HasColumnName("code").HasMaxLength(16);
            b.Property(x => x.Name).HasColumnName("name").HasMaxLength(32).IsRequired();
            b.Property(x => x.Description).HasColumnName("description").HasMaxLength(200).IsRequired();
        });

        // 3. permissions
        modelBuilder.Entity<Permission>(b =>
        {
            b.ToTable("permissions");
            b.HasKey(x => x.Code);
            b.Property(x => x.Code).HasColumnName("code").HasMaxLength(48);
            b.Property(x => x.Name).HasColumnName("name").HasMaxLength(64).IsRequired();
            b.Property(x => x.GroupName).HasColumnName("group_name").HasMaxLength(32).IsRequired();
            b.Property(x => x.SortOrder).HasColumnName("sort_order").IsRequired();
        });

        // 4. role_permissions (仅存 14 条合法矩阵项)
        modelBuilder.Entity<RolePermission>(b =>
        {
            b.ToTable("role_permissions");
            b.HasKey(x => new { x.RoleCode, x.PermissionCode });
            b.Property(x => x.RoleCode).HasColumnName("role_code").HasMaxLength(16);
            b.Property(x => x.PermissionCode).HasColumnName("permission_code").HasMaxLength(48);
            b.Property(x => x.IsEnabled).HasColumnName("is_enabled").HasDefaultValue(true);
            b.Property(x => x.UpdatedAt).HasColumnName("updated_at").IsRequired();

            b.HasOne(x => x.Role)
                .WithMany(r => r.RolePermissions)
                .HasForeignKey(x => x.RoleCode)
                .OnDelete(DeleteBehavior.Restrict);

            b.HasOne(x => x.Permission)
                .WithMany(p => p.RolePermissions)
                .HasForeignKey(x => x.PermissionCode)
                .OnDelete(DeleteBehavior.Restrict);
        });

        // 5. user_roles
        modelBuilder.Entity<UserRole>(b =>
        {
            b.ToTable("user_roles");
            b.HasKey(x => new { x.UserId, x.RoleCode });
            b.Property(x => x.UserId).HasColumnName("user_id");
            b.Property(x => x.RoleCode).HasColumnName("role_code").HasMaxLength(16);
            b.Property(x => x.AssignedAt).HasColumnName("assigned_at").IsRequired();

            b.HasOne(x => x.User)
                .WithMany(u => u.UserRoles)
                .HasForeignKey(x => x.UserId)
                .OnDelete(DeleteBehavior.Cascade);

            b.HasOne(x => x.Role)
                .WithMany(r => r.UserRoles)
                .HasForeignKey(x => x.RoleCode)
                .OnDelete(DeleteBehavior.Restrict);
        });

        // 6. user_sessions
        modelBuilder.Entity<UserSession>(b =>
        {
            b.ToTable("user_sessions");
            b.HasKey(x => x.Id);
            b.Property(x => x.Id).HasColumnName("id");
            b.Property(x => x.UserId).HasColumnName("user_id").IsRequired();
            b.Property(x => x.TokenHash).HasColumnName("token_hash").HasMaxLength(64).IsFixedLength().IsRequired();
            b.Property(x => x.CreatedAt).HasColumnName("created_at").IsRequired();
            b.Property(x => x.ExpiresAt).HasColumnName("expires_at").IsRequired();
            b.Property(x => x.RevokedAt).HasColumnName("revoked_at");

            b.HasIndex(x => x.TokenHash).IsUnique().HasDatabaseName("ux_user_sessions_token");
            b.HasIndex(x => x.UserId).HasDatabaseName("ix_user_sessions_user");

            b.HasOne(x => x.User)
                .WithMany(u => u.Sessions)
                .HasForeignKey(x => x.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // 7. folders
        modelBuilder.Entity<Folder>(b =>
        {
            b.ToTable("folders");
            b.HasKey(x => x.Id);
            b.Property(x => x.Id).HasColumnName("id");
            b.Property(x => x.OwnerId).HasColumnName("owner_id").IsRequired();
            b.Property(x => x.Name).HasColumnName("name").HasMaxLength(60).IsRequired();
            b.Property(x => x.Theme).HasColumnName("theme").HasMaxLength(16).HasDefaultValue("teal").IsRequired();
            b.Property(x => x.CreatedAt).HasColumnName("created_at").IsRequired();
            b.Property(x => x.UpdatedAt).HasColumnName("updated_at").IsRequired();

            b.HasIndex(x => new { x.OwnerId, x.Name }).IsUnique().HasDatabaseName("ux_folders_owner_name");

            b.HasOne(x => x.Owner)
                .WithMany(u => u.Folders)
                .HasForeignKey(x => x.OwnerId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        // 8. diagrams (轻量元数据表，与 5 MB XML 大字段物理分表)
        modelBuilder.Entity<Diagram>(b =>
        {
            b.ToTable("diagrams", t => t.HasCheckConstraint("ck_diagrams_size_limit", "size_bytes >= 0 AND size_bytes <= 5242880"));
            b.HasKey(x => x.Id);
            b.Property(x => x.Id).HasColumnName("id");
            b.Property(x => x.Title).HasColumnName("title").HasMaxLength(100).IsRequired();
            b.Property(x => x.OwnerId).HasColumnName("owner_id").IsRequired();
            b.Property(x => x.CreatorId).HasColumnName("creator_id").IsRequired();
            b.Property(x => x.FolderId).HasColumnName("folder_id");
            b.Property(x => x.CurrentVersion).HasColumnName("current_version").HasDefaultValue(0);
            b.Property(x => x.SizeBytes).HasColumnName("size_bytes").HasDefaultValue(0);
            b.Property(x => x.ShowGrid).HasColumnName("show_grid").HasDefaultValue(true);
            b.Property(x => x.Theme).HasColumnName("theme").HasMaxLength(16).HasDefaultValue("teal").IsRequired();
            b.Property(x => x.Thumbnail).HasColumnName("thumbnail").HasColumnType("text");
            b.Property(x => x.CreatedAt).HasColumnName("created_at").IsRequired();
            b.Property(x => x.UpdatedAt).HasColumnName("updated_at").IsRequired();
            b.Property(x => x.DeletedAt).HasColumnName("deleted_at");

            b.HasIndex(x => new { x.OwnerId, x.DeletedAt, x.UpdatedAt }).HasDatabaseName("ix_diagrams_owner_list");
            b.HasIndex(x => new { x.OwnerId, x.FolderId })
                .HasFilter("deleted_at IS NULL")
                .HasDatabaseName("ix_diagrams_folder_active");
            b.HasIndex(x => x.DeletedAt)
                .HasFilter("deleted_at IS NOT NULL")
                .HasDatabaseName("ix_diagrams_recycle_purge");

            b.HasOne(x => x.Owner)
                .WithMany(u => u.OwnedDiagrams)
                .HasForeignKey(x => x.OwnerId)
                .OnDelete(DeleteBehavior.Restrict);

            b.HasOne(x => x.Creator)
                .WithMany()
                .HasForeignKey(x => x.CreatorId)
                .OnDelete(DeleteBehavior.Restrict);

            // R9 数据库级兜底：删除文件夹时自动将其下图移回根目录
            b.HasOne(x => x.Folder)
                .WithMany(f => f.Diagrams)
                .HasForeignKey(x => x.FolderId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        // 9. diagram_contents (5 MB 原始 XML TOAST 大字段表)
        modelBuilder.Entity<DiagramContent>(b =>
        {
            b.ToTable("diagram_contents");
            b.HasKey(x => x.DiagramId);
            b.Property(x => x.DiagramId).HasColumnName("diagram_id");
            b.Property(x => x.XmlContent).HasColumnName("xml_content").HasColumnType("text").IsRequired();
            b.Property(x => x.UpdatedAt).HasColumnName("updated_at").IsRequired();

            b.HasOne(x => x.Diagram)
                .WithOne(d => d.Content)
                .HasForeignKey<DiagramContent>(x => x.DiagramId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // 10. diagram_versions (最近 20 版快照表)
        modelBuilder.Entity<DiagramVersion>(b =>
        {
            b.ToTable("diagram_versions");
            b.HasKey(x => x.Id);
            b.Property(x => x.Id).HasColumnName("id");
            b.Property(x => x.DiagramId).HasColumnName("diagram_id").IsRequired();
            b.Property(x => x.VersionNumber).HasColumnName("version_number").IsRequired();
            b.Property(x => x.AuthorId).HasColumnName("author_id").IsRequired();
            b.Property(x => x.SizeBytes).HasColumnName("size_bytes").IsRequired();
            b.Property(x => x.ShowGrid).HasColumnName("show_grid").HasDefaultValue(true);
            b.Property(x => x.Thumbnail).HasColumnName("thumbnail").HasColumnType("text");
            b.Property(x => x.XmlContent).HasColumnName("xml_content").HasColumnType("text").IsRequired();
            b.Property(x => x.IsRollback).HasColumnName("is_rollback").HasDefaultValue(false);
            b.Property(x => x.RolledBackFromVersion).HasColumnName("rolled_back_from_version");
            b.Property(x => x.CreatedAt).HasColumnName("created_at").IsRequired();

            b.HasIndex(x => new { x.DiagramId, x.VersionNumber }).IsUnique().HasDatabaseName("ux_diagram_versions_num");

            b.HasOne(x => x.Diagram)
                .WithMany(d => d.Versions)
                .HasForeignKey(x => x.DiagramId)
                .OnDelete(DeleteBehavior.Cascade);

            b.HasOne(x => x.Author)
                .WithMany()
                .HasForeignKey(x => x.AuthorId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        // 11. diagram_collaborators
        modelBuilder.Entity<DiagramCollaborator>(b =>
        {
            b.ToTable("diagram_collaborators", t => t.HasCheckConstraint("ck_collaborators_access", "access IN ('view', 'edit')"));
            b.HasKey(x => new { x.DiagramId, x.UserId });
            b.Property(x => x.DiagramId).HasColumnName("diagram_id");
            b.Property(x => x.UserId).HasColumnName("user_id");
            b.Property(x => x.Access).HasColumnName("access").HasMaxLength(8).IsRequired();
            b.Property(x => x.GrantedAt).HasColumnName("granted_at").IsRequired();
            b.Property(x => x.UpdatedAt).HasColumnName("updated_at").IsRequired();

            b.HasIndex(x => new { x.UserId, x.DiagramId }).HasDatabaseName("ix_collaborators_user");

            b.HasOne(x => x.Diagram)
                .WithMany(d => d.Collaborators)
                .HasForeignKey(x => x.DiagramId)
                .OnDelete(DeleteBehavior.Cascade);

            b.HasOne(x => x.User)
                .WithMany(u => u.Collaborations)
                .HasForeignKey(x => x.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // 12. share_snapshots (固定版本独立分享副本，与 20 版历史淘汰解耦)
        modelBuilder.Entity<ShareSnapshot>(b =>
        {
            b.ToTable("share_snapshots");
            b.HasKey(x => x.Id);
            b.Property(x => x.Id).HasColumnName("id");
            b.Property(x => x.DiagramId).HasColumnName("diagram_id").IsRequired();
            b.Property(x => x.SourceVersion).HasColumnName("source_version").IsRequired();
            b.Property(x => x.SizeBytes).HasColumnName("size_bytes").IsRequired();
            b.Property(x => x.ShowGrid).HasColumnName("show_grid").HasDefaultValue(true);
            b.Property(x => x.XmlContent).HasColumnName("xml_content").HasColumnType("text").IsRequired();
            b.Property(x => x.CreatedAt).HasColumnName("created_at").IsRequired();

            b.HasIndex(x => new { x.DiagramId, x.SourceVersion }).IsUnique().HasDatabaseName("ux_share_snapshots_ver");

            b.HasOne(x => x.Diagram)
                .WithMany(d => d.ShareSnapshots)
                .HasForeignKey(x => x.DiagramId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // 13. share_links
        modelBuilder.Entity<ShareLink>(b =>
        {
            b.ToTable("share_links", t => t.HasCheckConstraint(
                "ck_share_links_mode",
                "(mode = 'latest' AND fixed_version IS NULL) OR (mode = 'fixed' AND fixed_version IS NOT NULL)"));
            b.HasKey(x => x.Id);
            b.Property(x => x.Id).HasColumnName("id");
            b.Property(x => x.DiagramId).HasColumnName("diagram_id").IsRequired();
            b.Property(x => x.CreatedByOwnerId).HasColumnName("created_by_owner_id").IsRequired();
            b.Property(x => x.Token).HasColumnName("token").HasMaxLength(64).IsRequired();
            b.Property(x => x.Mode).HasColumnName("mode").HasMaxLength(8).IsRequired();
            b.Property(x => x.FixedVersion).HasColumnName("fixed_version");
            b.Property(x => x.SnapshotId).HasColumnName("snapshot_id");
            b.Property(x => x.ExpiresAt).HasColumnName("expires_at");
            b.Property(x => x.RevokedAt).HasColumnName("revoked_at");
            b.Property(x => x.VisitCount).HasColumnName("visit_count").HasDefaultValue(0L);
            b.Property(x => x.CreatedAt).HasColumnName("created_at").IsRequired();

            b.HasIndex(x => x.Token).IsUnique().HasDatabaseName("ux_share_links_token");
            b.HasIndex(x => x.DiagramId).HasDatabaseName("ix_share_links_diagram");

            b.HasOne(x => x.Diagram)
                .WithMany(d => d.ShareLinks)
                .HasForeignKey(x => x.DiagramId)
                .OnDelete(DeleteBehavior.Cascade);

            b.HasOne(x => x.CreatedByOwner)
                .WithMany()
                .HasForeignKey(x => x.CreatedByOwnerId)
                .OnDelete(DeleteBehavior.Restrict);

            b.HasOne(x => x.Snapshot)
                .WithMany(s => s.ShareLinks)
                .HasForeignKey(x => x.SnapshotId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        // 14. audit_logs
        modelBuilder.Entity<AuditLog>(b =>
        {
            b.ToTable("audit_logs");
            b.HasKey(x => x.Id);
            b.Property(x => x.Id).HasColumnName("id");
            b.Property(x => x.OperatorId).HasColumnName("operator_id");
            b.Property(x => x.OperatorUsername).HasColumnName("operator_username").HasMaxLength(24).IsRequired();
            b.Property(x => x.OperatorName).HasColumnName("operator_name").HasMaxLength(24).IsRequired();
            b.Property(x => x.Action).HasColumnName("action").HasMaxLength(48).IsRequired();
            b.Property(x => x.Target).HasColumnName("target").HasMaxLength(160).IsRequired();
            b.Property(x => x.CreatedAt).HasColumnName("created_at").IsRequired();

            b.HasIndex(x => new { x.CreatedAt, x.OperatorUsername, x.Action }).HasDatabaseName("ix_audit_logs_query");

            b.HasOne(x => x.Operator)
                .WithMany()
                .HasForeignKey(x => x.OperatorId)
                .OnDelete(DeleteBehavior.SetNull);
        });
    }
}
