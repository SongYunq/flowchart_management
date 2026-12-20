using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FlowchartSystem.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class CleanSchemaAndIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "theme",
                table: "diagrams");

            migrationBuilder.Sql("DROP INDEX IF EXISTS ux_users_username;");
            migrationBuilder.Sql("DROP INDEX IF EXISTS ix_diagrams_owner_active_title;");

            migrationBuilder.Sql(
                """
                CREATE UNIQUE INDEX IF NOT EXISTS ux_users_username_lower ON users (LOWER(username));
                CREATE INDEX IF NOT EXISTS ix_audit_logs_created_desc ON audit_logs (created_at DESC, id DESC);
                CREATE INDEX IF NOT EXISTS ix_diagrams_owner_active_btrim_title ON diagrams (owner_id, btrim(title)) WHERE deleted_at IS NULL;
                CREATE INDEX IF NOT EXISTS ix_diagrams_owner_active_updated ON diagrams (owner_id, updated_at DESC) WHERE deleted_at IS NULL;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP INDEX IF EXISTS ix_diagrams_owner_active_updated;");
            migrationBuilder.Sql("DROP INDEX IF EXISTS ix_diagrams_owner_active_btrim_title;");
            migrationBuilder.Sql("DROP INDEX IF EXISTS ix_audit_logs_created_desc;");
            migrationBuilder.Sql("DROP INDEX IF EXISTS ux_users_username_lower;");

            migrationBuilder.CreateIndex(
                name: "ux_users_username",
                table: "users",
                column: "username",
                unique: true);

            migrationBuilder.AddColumn<string>(
                name: "theme",
                table: "diagrams",
                type: "character varying(16)",
                maxLength: 16,
                nullable: false,
                defaultValue: "teal");
        }
    }
}
