using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Tevrin.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class M103AppRuns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "llm_credential_id",
                table: "developer_apps",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "llm_model",
                table: "developer_apps",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "llm_provider",
                table: "developer_apps",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "decided_by_actor",
                table: "approval_gates",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "decided_by_label",
                table: "approval_gates",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "app_workspaces",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    app_id = table.Column<Guid>(type: "uuid", nullable: false),
                    pack_id = table.Column<Guid>(type: "uuid", nullable: false),
                    subject = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    project_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_app_workspaces", x => x.id);
                    table.ForeignKey(
                        name: "fk_app_workspaces_developer_apps_app_id",
                        column: x => x.app_id,
                        principalTable: "developer_apps",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_app_workspaces_packs_pack_id",
                        column: x => x.pack_id,
                        principalTable: "packs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_app_workspaces_projects_project_id",
                        column: x => x.project_id,
                        principalTable: "projects",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "idempotency_keys",
                columns: table => new
                {
                    app_id = table.Column<Guid>(type: "uuid", nullable: false),
                    key = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    request_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    run_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_idempotency_keys", x => new { x.app_id, x.key });
                    table.ForeignKey(
                        name: "fk_idempotency_keys_developer_apps_app_id",
                        column: x => x.app_id,
                        principalTable: "developer_apps",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_idempotency_keys_pipeline_runs_run_id",
                        column: x => x.run_id,
                        principalTable: "pipeline_runs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_developer_apps_llm_credential_id",
                table: "developer_apps",
                column: "llm_credential_id");

            migrationBuilder.CreateIndex(
                name: "ix_app_workspaces_app_id_pack_id_subject",
                table: "app_workspaces",
                columns: new[] { "app_id", "pack_id", "subject" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_app_workspaces_pack_id",
                table: "app_workspaces",
                column: "pack_id");

            migrationBuilder.CreateIndex(
                name: "ix_app_workspaces_project_id",
                table: "app_workspaces",
                column: "project_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_idempotency_keys_created_at",
                table: "idempotency_keys",
                column: "created_at");

            migrationBuilder.CreateIndex(
                name: "ix_idempotency_keys_run_id",
                table: "idempotency_keys",
                column: "run_id");

            migrationBuilder.AddForeignKey(
                name: "fk_developer_apps_llm_credentials_llm_credential_id",
                table: "developer_apps",
                column: "llm_credential_id",
                principalTable: "llm_credentials",
                principalColumn: "id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_developer_apps_llm_credentials_llm_credential_id",
                table: "developer_apps");

            migrationBuilder.DropTable(
                name: "app_workspaces");

            migrationBuilder.DropTable(
                name: "idempotency_keys");

            migrationBuilder.DropIndex(
                name: "ix_developer_apps_llm_credential_id",
                table: "developer_apps");

            migrationBuilder.DropColumn(
                name: "llm_credential_id",
                table: "developer_apps");

            migrationBuilder.DropColumn(
                name: "llm_model",
                table: "developer_apps");

            migrationBuilder.DropColumn(
                name: "llm_provider",
                table: "developer_apps");

            migrationBuilder.DropColumn(
                name: "decided_by_actor",
                table: "approval_gates");

            migrationBuilder.DropColumn(
                name: "decided_by_label",
                table: "approval_gates");
        }
    }
}
