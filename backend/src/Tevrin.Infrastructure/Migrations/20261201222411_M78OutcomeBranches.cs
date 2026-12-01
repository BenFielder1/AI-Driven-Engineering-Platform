using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Tevrin.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class M78OutcomeBranches : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ux_outcome_scores_pipeline_run_id_metric_current",
                table: "outcome_scores");

            migrationBuilder.AddColumn<string>(
                name: "outcome_notes",
                table: "stage_executions",
                type: "jsonb",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "branch",
                table: "outcome_scores",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            // FR-396, §5 (0.9.0): one current declared score per run, metric and fan-out branch. The index is on an
            // expression (coalesce(branch, '')), which EF can't model, so it is SQL here and absent from the model snapshot.
            migrationBuilder.Sql(
                "CREATE UNIQUE INDEX ux_outcome_scores_run_metric_branch_current ON outcome_scores "
                + "(pipeline_run_id, metric, (coalesce(branch, ''))) WHERE metric_declared AND superseded_at IS NULL;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP INDEX IF EXISTS ux_outcome_scores_run_metric_branch_current;");

            // The old index allows one current declared score per run and metric: per-branch rows beyond the newest are
            // superseded first (newest by created_at, then id), so recreating it can't fail.
            migrationBuilder.Sql(
                "UPDATE outcome_scores o SET superseded_at = now() "
                + "WHERE o.metric_declared AND o.superseded_at IS NULL AND EXISTS ("
                + "SELECT 1 FROM outcome_scores n WHERE n.pipeline_run_id = o.pipeline_run_id AND n.metric = o.metric "
                + "AND n.metric_declared AND n.superseded_at IS NULL "
                + "AND (n.created_at > o.created_at OR (n.created_at = o.created_at AND n.id > o.id)));");

            migrationBuilder.DropColumn(
                name: "outcome_notes",
                table: "stage_executions");

            migrationBuilder.DropColumn(
                name: "branch",
                table: "outcome_scores");

            migrationBuilder.CreateIndex(
                name: "ux_outcome_scores_pipeline_run_id_metric_current",
                table: "outcome_scores",
                columns: new[] { "pipeline_run_id", "metric" },
                unique: true,
                filter: "metric_declared AND superseded_at IS NULL");
        }
    }
}
