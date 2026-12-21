using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Tevrin.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class M131PackCopies : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "origin_content",
                table: "packs",
                type: "jsonb",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "origin_content_hash",
                table: "packs",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "origin_pack_id",
                table: "packs",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "origin_version_id",
                table: "packs",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_packs_origin_pack_id",
                table: "packs",
                column: "origin_pack_id");

            migrationBuilder.CreateIndex(
                name: "ix_packs_origin_version_id",
                table: "packs",
                column: "origin_version_id");

            migrationBuilder.AddForeignKey(
                name: "fk_packs_pack_versions_origin_version_id",
                table: "packs",
                column: "origin_version_id",
                principalTable: "pack_versions",
                principalColumn: "id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "fk_packs_packs_origin_pack_id",
                table: "packs",
                column: "origin_pack_id",
                principalTable: "packs",
                principalColumn: "id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // FR-624: before the origin is forgotten, a project on a copy of an official pack follows that pack again (as
            // 1.0.0 had it), so it keeps running under the official pipeline ids. The copy's rows and pinned versions stay,
            // so its runs and history are kept; only its edits stop being used.
            migrationBuilder.Sql(
                """
                UPDATE projects p SET pack_id = k.origin_pack_id
                FROM packs k, packs o
                WHERE p.pack_id = k.id AND k.origin_pack_id = o.id AND o.kind = 'official';
                """);

            migrationBuilder.DropForeignKey(
                name: "fk_packs_pack_versions_origin_version_id",
                table: "packs");

            migrationBuilder.DropForeignKey(
                name: "fk_packs_packs_origin_pack_id",
                table: "packs");

            migrationBuilder.DropIndex(
                name: "ix_packs_origin_pack_id",
                table: "packs");

            migrationBuilder.DropIndex(
                name: "ix_packs_origin_version_id",
                table: "packs");

            migrationBuilder.DropColumn(
                name: "origin_content",
                table: "packs");

            migrationBuilder.DropColumn(
                name: "origin_content_hash",
                table: "packs");

            migrationBuilder.DropColumn(
                name: "origin_pack_id",
                table: "packs");

            migrationBuilder.DropColumn(
                name: "origin_version_id",
                table: "packs");
        }
    }
}
