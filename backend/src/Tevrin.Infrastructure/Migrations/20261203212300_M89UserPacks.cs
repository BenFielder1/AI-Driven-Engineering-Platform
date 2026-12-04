using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Tevrin.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class M89UserPacks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_packs_projects_project_id",
                table: "packs");

            migrationBuilder.AddColumn<Guid>(
                name: "pack_version_id",
                table: "pipeline_runs",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "pack_agents",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    pack_id = table.Column<Guid>(type: "uuid", nullable: false),
                    key = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    description = table.Column<string>(type: "text", nullable: false),
                    prompt = table.Column<string>(type: "character varying(60000)", maxLength: 60000, nullable: false),
                    prompt_version = table.Column<int>(type: "integer", nullable: false, defaultValue: 1),
                    model = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    tools = table.Column<string>(type: "jsonb", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_pack_agents", x => x.id);
                    table.ForeignKey(
                        name: "fk_pack_agents_packs_pack_id",
                        column: x => x.pack_id,
                        principalTable: "packs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "pack_artifact_templates",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    pack_id = table.Column<Guid>(type: "uuid", nullable: false),
                    key = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    format = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    schema = table.Column<string>(type: "jsonb", nullable: true),
                    skeleton = table.Column<string>(type: "text", nullable: true),
                    approval = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    cascade = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    input = table.Column<bool>(type: "boolean", nullable: false),
                    scope = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_pack_artifact_templates", x => x.id);
                    table.ForeignKey(
                        name: "fk_pack_artifact_templates_packs_pack_id",
                        column: x => x.pack_id,
                        principalTable: "packs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "pack_flows",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    pack_id = table.Column<Guid>(type: "uuid", nullable: false),
                    key = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    kind = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    config = table.Column<string>(type: "jsonb", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_pack_flows", x => x.id);
                    table.ForeignKey(
                        name: "fk_pack_flows_packs_pack_id",
                        column: x => x.pack_id,
                        principalTable: "packs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "pack_pipelines",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    pack_id = table.Column<Guid>(type: "uuid", nullable: false),
                    key = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    mode = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    canvas = table.Column<string>(type: "jsonb", nullable: true),
                    yaml = table.Column<string>(type: "text", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_pack_pipelines", x => x.id);
                    table.ForeignKey(
                        name: "fk_pack_pipelines_packs_pack_id",
                        column: x => x.pack_id,
                        principalTable: "packs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "pack_secrets",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    pack_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    description = table.Column<string>(type: "text", nullable: true),
                    provided_by = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    value_encrypted = table.Column<string>(type: "text", nullable: true),
                    last4 = table.Column<string>(type: "text", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_pack_secrets", x => x.id);
                    table.ForeignKey(
                        name: "fk_pack_secrets_packs_pack_id",
                        column: x => x.pack_id,
                        principalTable: "packs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_pack_secrets_users_updated_by",
                        column: x => x.updated_by,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "pack_tools",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    pack_id = table.Column<Guid>(type: "uuid", nullable: false),
                    key = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    description = table.Column<string>(type: "text", nullable: false),
                    input_schema = table.Column<string>(type: "jsonb", nullable: false),
                    method = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    url = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    headers = table.Column<string>(type: "jsonb", nullable: false),
                    tier = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_pack_tools", x => x.id);
                    table.CheckConstraint("ck_pack_tools_method", "method IN ('GET', 'POST', 'PUT', 'PATCH', 'DELETE')");
                    table.ForeignKey(
                        name: "fk_pack_tools_packs_pack_id",
                        column: x => x.pack_id,
                        principalTable: "packs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "pack_versions",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    pack_id = table.Column<Guid>(type: "uuid", nullable: false),
                    state = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    version = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    content_hash = table.Column<string>(type: "character(64)", fixedLength: true, maxLength: 64, nullable: false),
                    snapshot = table.Column<string>(type: "jsonb", nullable: false),
                    notes = table.Column<string>(type: "text", nullable: true),
                    published_by = table.Column<Guid>(type: "uuid", nullable: true),
                    published_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_pack_versions", x => x.id);
                    table.CheckConstraint("ck_pack_versions_state_version", "(state = 'draft') = (version IS NULL)");
                    table.ForeignKey(
                        name: "fk_pack_versions_packs_pack_id",
                        column: x => x.pack_id,
                        principalTable: "packs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_pack_versions_users_published_by",
                        column: x => x.published_by,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateIndex(
                name: "ix_pipeline_runs_pack_version_id",
                table: "pipeline_runs",
                column: "pack_version_id");

            migrationBuilder.CreateIndex(
                name: "ix_pack_agents_pack_id_key",
                table: "pack_agents",
                columns: new[] { "pack_id", "key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_pack_artifact_templates_pack_id_key",
                table: "pack_artifact_templates",
                columns: new[] { "pack_id", "key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_pack_flows_pack_id_key",
                table: "pack_flows",
                columns: new[] { "pack_id", "key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_pack_pipelines_pack_id_key",
                table: "pack_pipelines",
                columns: new[] { "pack_id", "key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_pack_secrets_pack_id_name",
                table: "pack_secrets",
                columns: new[] { "pack_id", "name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_pack_secrets_updated_by",
                table: "pack_secrets",
                column: "updated_by");

            migrationBuilder.CreateIndex(
                name: "ix_pack_tools_pack_id_key",
                table: "pack_tools",
                columns: new[] { "pack_id", "key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_pack_versions_pack_id_created_at",
                table: "pack_versions",
                columns: new[] { "pack_id", "created_at" },
                descending: new[] { false, true });

            migrationBuilder.CreateIndex(
                name: "ix_pack_versions_published_by",
                table: "pack_versions",
                column: "published_by");

            migrationBuilder.CreateIndex(
                name: "ux_pack_versions_pack_id_content_hash_draft",
                table: "pack_versions",
                columns: new[] { "pack_id", "content_hash" },
                unique: true,
                filter: "state = 'draft'");

            migrationBuilder.CreateIndex(
                name: "ux_pack_versions_pack_id_version",
                table: "pack_versions",
                columns: new[] { "pack_id", "version" },
                unique: true,
                filter: "version IS NOT NULL");

            migrationBuilder.AddForeignKey(
                name: "fk_packs_projects_project_id",
                table: "packs",
                column: "project_id",
                principalTable: "projects",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_pipeline_runs_pack_versions_pack_version_id",
                table: "pipeline_runs",
                column: "pack_version_id",
                principalTable: "pack_versions",
                principalColumn: "id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_packs_projects_project_id",
                table: "packs");

            migrationBuilder.DropForeignKey(
                name: "fk_pipeline_runs_pack_versions_pack_version_id",
                table: "pipeline_runs");

            migrationBuilder.DropTable(
                name: "pack_agents");

            migrationBuilder.DropTable(
                name: "pack_artifact_templates");

            migrationBuilder.DropTable(
                name: "pack_flows");

            migrationBuilder.DropTable(
                name: "pack_pipelines");

            migrationBuilder.DropTable(
                name: "pack_secrets");

            migrationBuilder.DropTable(
                name: "pack_tools");

            migrationBuilder.DropTable(
                name: "pack_versions");

            migrationBuilder.DropIndex(
                name: "ix_pipeline_runs_pack_version_id",
                table: "pipeline_runs");

            migrationBuilder.DropColumn(
                name: "pack_version_id",
                table: "pipeline_runs");

            migrationBuilder.AddForeignKey(
                name: "fk_packs_projects_project_id",
                table: "packs",
                column: "project_id",
                principalTable: "projects",
                principalColumn: "id",
                onDelete: ReferentialAction.SetNull);
        }
    }
}
