using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Tevrin.Infrastructure.Migrations
{
    /// <summary>
    /// FR-605 (M125): an agent run's input tokens read from and written to the prompt cache (null on older runs), and a
    /// nullable cost: null when the model's price is unknown ("cost unknown", FR-602), never 0.
    /// </summary>
    public partial class M125RunUsage : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<decimal>(
                name: "cost_estimate",
                table: "agent_runs",
                type: "numeric(10,4)",
                precision: 10,
                scale: 4,
                nullable: true,
                oldClrType: typeof(decimal),
                oldType: "numeric(10,4)",
                oldPrecision: 10,
                oldScale: 4);

            migrationBuilder.AddColumn<int>(
                name: "cache_write_tokens",
                table: "agent_runs",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "cached_input_tokens",
                table: "agent_runs",
                type: "integer",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "cache_write_tokens",
                table: "agent_runs");

            migrationBuilder.DropColumn(
                name: "cached_input_tokens",
                table: "agent_runs");

            // An unknown cost goes back to 1.0.0's 0.
            migrationBuilder.Sql("UPDATE agent_runs SET cost_estimate = 0 WHERE cost_estimate IS NULL;");

            migrationBuilder.AlterColumn<decimal>(
                name: "cost_estimate",
                table: "agent_runs",
                type: "numeric(10,4)",
                precision: 10,
                scale: 4,
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "numeric(10,4)",
                oldPrecision: 10,
                oldScale: 4,
                oldNullable: true);
        }
    }
}
