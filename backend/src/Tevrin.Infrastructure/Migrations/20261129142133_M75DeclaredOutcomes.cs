using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Tevrin.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class M75DeclaredOutcomes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "metric_declared",
                table: "outcome_scores",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "note",
                table: "outcome_scores",
                type: "character varying(2000)",
                maxLength: 2000,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "superseded_at",
                table: "outcome_scores",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ux_outcome_scores_pipeline_run_id_metric_current",
                table: "outcome_scores",
                columns: new[] { "pipeline_run_id", "metric" },
                unique: true,
                filter: "metric_declared AND superseded_at IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ux_outcome_scores_pipeline_run_id_metric_current",
                table: "outcome_scores");

            migrationBuilder.DropColumn(
                name: "metric_declared",
                table: "outcome_scores");

            migrationBuilder.DropColumn(
                name: "note",
                table: "outcome_scores");

            migrationBuilder.DropColumn(
                name: "superseded_at",
                table: "outcome_scores");
        }
    }
}
