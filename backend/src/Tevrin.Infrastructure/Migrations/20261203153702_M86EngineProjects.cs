using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Tevrin.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class M86EngineProjects : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "description",
                table: "projects",
                type: "character varying(2000)",
                maxLength: 2000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "kind",
                table: "projects",
                type: "character varying(32)",
                maxLength: 32,
                nullable: false,
                defaultValue: "sdlc");

            migrationBuilder.AddColumn<Guid>(
                name: "pack_id",
                table: "projects",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "packs",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    slug = table.Column<string>(type: "citext", maxLength: 100, nullable: true),
                    title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    project_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_packs", x => x.id);
                    table.ForeignKey(
                        name: "fk_packs_projects_project_id",
                        column: x => x.project_id,
                        principalTable: "projects",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_packs_users_created_by",
                        column: x => x.created_by,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "engine_project_moves",
                columns: table => new
                {
                    source_project_id = table.Column<Guid>(type: "uuid", nullable: false),
                    pack_id = table.Column<Guid>(type: "uuid", nullable: false),
                    engine_project_id = table.Column<Guid>(type: "uuid", nullable: false),
                    moved_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_engine_project_moves", x => new { x.source_project_id, x.pack_id });
                    table.ForeignKey(
                        name: "fk_engine_project_moves_packs_pack_id",
                        column: x => x.pack_id,
                        principalTable: "packs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_engine_project_moves_projects_engine_project_id",
                        column: x => x.engine_project_id,
                        principalTable: "projects",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_engine_project_moves_projects_source_project_id",
                        column: x => x.source_project_id,
                        principalTable: "projects",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_projects_kind",
                table: "projects",
                column: "kind");

            migrationBuilder.CreateIndex(
                name: "ix_projects_pack_id",
                table: "projects",
                column: "pack_id");

            migrationBuilder.AddCheckConstraint(
                name: "ck_projects_kind_pack_id",
                table: "projects",
                sql: "(kind = 'sdlc') = (pack_id IS NULL)");

            migrationBuilder.CreateIndex(
                name: "ix_engine_project_moves_engine_project_id",
                table: "engine_project_moves",
                column: "engine_project_id");

            migrationBuilder.CreateIndex(
                name: "ix_engine_project_moves_pack_id",
                table: "engine_project_moves",
                column: "pack_id");

            migrationBuilder.CreateIndex(
                name: "ix_packs_created_by",
                table: "packs",
                column: "created_by");

            migrationBuilder.CreateIndex(
                name: "ix_packs_project_id",
                table: "packs",
                column: "project_id",
                unique: true,
                filter: "project_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_packs_slug",
                table: "packs",
                column: "slug",
                unique: true,
                filter: "slug IS NOT NULL");

            migrationBuilder.AddForeignKey(
                name: "fk_projects_packs_pack_id",
                table: "projects",
                column: "pack_id",
                principalTable: "packs",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            // PR 2 decision (SPEC §5): one official row per official pack, its slug the engine pack id the pack registers.
            // Fixed ids, so every environment has the same rows; idempotent. No creator: Tevrin ships them.
            migrationBuilder.Sql(
                """
                INSERT INTO packs (id, kind, slug, title, project_id, created_by, created_at) VALUES
                    ('0193c0de-0001-7000-8000-000000000001', 'official', 'coach', 'Impulse coaching', NULL, NULL, now()),
                    ('0193c0de-0001-7000-8000-000000000002', 'official', 'careers', 'Job applications', NULL, NULL, now()),
                    ('0193c0de-0001-7000-8000-000000000003', 'official', 'studio', 'Content studio', NULL, NULL, now()),
                    ('0193c0de-0001-7000-8000-000000000004', 'official', 'forecasting', 'Forecasting desk', NULL, NULL, now()),
                    ('0193c0de-0001-7000-8000-000000000005', 'official', 'markets', 'Market research desk', NULL, NULL, now())
                ON CONFLICT DO NOTHING;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_projects_packs_pack_id",
                table: "projects");

            migrationBuilder.DropTable(
                name: "engine_project_moves");

            migrationBuilder.DropTable(
                name: "packs");

            migrationBuilder.DropIndex(
                name: "ix_projects_kind",
                table: "projects");

            migrationBuilder.DropIndex(
                name: "ix_projects_pack_id",
                table: "projects");

            migrationBuilder.DropCheckConstraint(
                name: "ck_projects_kind_pack_id",
                table: "projects");

            migrationBuilder.DropColumn(
                name: "description",
                table: "projects");

            migrationBuilder.DropColumn(
                name: "kind",
                table: "projects");

            migrationBuilder.DropColumn(
                name: "pack_id",
                table: "projects");
        }
    }
}
