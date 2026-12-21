using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Tevrin.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class M129RenderRules : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_pack_rules_type",
                table: "pack_rules");

            migrationBuilder.AddCheckConstraint(
                name: "ck_pack_rules_type",
                table: "pack_rules",
                sql: "type IN ('check', 'compute', 'fetch', 'render')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Lossy: 1.0.0 has no template rules, so rolling back deletes every 'render' rule before the narrower
            // constraint is restored (it would fail with them in place).
            migrationBuilder.Sql("DELETE FROM pack_rules WHERE type = 'render';");

            migrationBuilder.DropCheckConstraint(
                name: "ck_pack_rules_type",
                table: "pack_rules");

            migrationBuilder.AddCheckConstraint(
                name: "ck_pack_rules_type",
                table: "pack_rules",
                sql: "type IN ('check', 'compute', 'fetch')");
        }
    }
}
