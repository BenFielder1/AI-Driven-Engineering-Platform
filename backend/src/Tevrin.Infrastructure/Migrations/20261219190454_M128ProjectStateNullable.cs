using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Tevrin.Infrastructure.Migrations
{
    /// <summary>
    /// FR-614, FR-615 (1.1.0, PR 4): a Build project's state moves to its pipeline run. The run gets
    /// <c>extra_review_cycles</c>, and the last values of the <c>projects</c> lifecycle columns are copied onto each Build
    /// project's current SDLC run (<see cref="CopyStateToRunsSql"/>). The columns stay, nullable and no longer written, so the
    /// previous release can be rolled back to (<c>deploy/scripts/rollback-1.1.0-state.sql</c>); nothing is dropped (PR 7 drops
    /// them). Down copies the runs' state back (<see cref="CopyStateToProjectsSql"/>) before the columns become required again.
    /// </summary>
    public partial class M128ProjectStateNullable : Migration
    {
        /// <summary>
        /// The project row was the state until now (the runs followed it): its values win wherever a current run differs. The
        /// generic status follows the pack status (released → completed, D-0.7.0-28). No braces, so it runs as raw SQL too.
        /// </summary>
        public const string CopyStateToRunsSql = """
            UPDATE pipeline_runs AS r
            SET current_stage = p.current_phase,
                pack_status = p.status,
                status = CASE WHEN p.status = 'released' THEN 'completed' ELSE 'active' END,
                completed_at = CASE WHEN p.status = 'released' THEN COALESCE(r.completed_at, p.updated_at) ELSE NULL END,
                checkpoint = p.checkpoint,
                approval_mode = p.approval_mode,
                iterations = jsonb_set(r.iterations, ARRAY['review'], to_jsonb(p.review_cycle)),
                extra_review_cycles = p.extra_review_cycles
            FROM projects AS p
            WHERE p.kind = 'sdlc'
              AND r.project_id = p.id
              AND r.pipeline_id = 'sdlc'
              AND r.subject_id = COALESCE(p.current_release_version_id, (SELECT v.id FROM release_versions AS v WHERE v.project_id = p.id ORDER BY v.created_at DESC, v.id DESC LIMIT 1))
              AND p.current_phase IS NOT NULL
              AND p.status IS NOT NULL
              AND p.checkpoint IS NOT NULL
              AND p.approval_mode IS NOT NULL
              AND (r.current_stage, r.pack_status, r.checkpoint, r.approval_mode, COALESCE((r.iterations ->> 'review')::int, 0), r.extra_review_cycles)
                  IS DISTINCT FROM (p.current_phase, p.status, p.checkpoint, p.approval_mode, p.review_cycle, p.extra_review_cycles);
            """;

        /// <summary>The rollback script's copy (each Build project's current run onto its row), then the old defaults for any
        /// value still missing, so the columns can be required again.</summary>
        public const string CopyStateToProjectsSql = """
            UPDATE projects AS p
            SET current_phase = r.current_stage,
                status = r.pack_status,
                checkpoint = r.checkpoint,
                approval_mode = r.approval_mode,
                review_cycle = COALESCE((r.iterations ->> 'review')::int, 0),
                extra_review_cycles = r.extra_review_cycles
            FROM pipeline_runs AS r
            WHERE p.kind = 'sdlc'
              AND r.project_id = p.id
              AND r.pipeline_id = 'sdlc'
              AND r.subject_id = COALESCE(p.current_release_version_id, (SELECT v.id FROM release_versions AS v WHERE v.project_id = p.id ORDER BY v.created_at DESC, v.id DESC LIMIT 1));
            UPDATE projects
            SET current_phase = COALESCE(current_phase, 'refinement'),
                status = COALESCE(status, 'active'),
                checkpoint = COALESCE(checkpoint, 1),
                approval_mode = COALESCE(approval_mode, 'advisory'),
                review_cycle = COALESCE(review_cycle, 0),
                extra_review_cycles = COALESCE(extra_review_cycles, 0)
            WHERE current_phase IS NULL OR status IS NULL OR checkpoint IS NULL OR approval_mode IS NULL
               OR review_cycle IS NULL OR extra_review_cycles IS NULL;
            """;

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "status",
                table: "projects",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(32)",
                oldMaxLength: 32);

            migrationBuilder.AlterColumn<int>(
                name: "review_cycle",
                table: "projects",
                type: "integer",
                nullable: true,
                defaultValue: 0,
                oldClrType: typeof(int),
                oldType: "integer",
                oldDefaultValue: 0);

            migrationBuilder.AlterColumn<int>(
                name: "extra_review_cycles",
                table: "projects",
                type: "integer",
                nullable: true,
                defaultValue: 0,
                oldClrType: typeof(int),
                oldType: "integer",
                oldDefaultValue: 0);

            migrationBuilder.AlterColumn<string>(
                name: "current_phase",
                table: "projects",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(32)",
                oldMaxLength: 32);

            migrationBuilder.AlterColumn<int>(
                name: "checkpoint",
                table: "projects",
                type: "integer",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "integer");

            migrationBuilder.AlterColumn<string>(
                name: "approval_mode",
                table: "projects",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(32)",
                oldMaxLength: 32);

            migrationBuilder.AddColumn<int>(
                name: "extra_review_cycles",
                table: "pipeline_runs",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.Sql(CopyStateToRunsSql);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(CopyStateToProjectsSql);

            migrationBuilder.DropColumn(
                name: "extra_review_cycles",
                table: "pipeline_runs");

            migrationBuilder.AlterColumn<string>(
                name: "status",
                table: "projects",
                type: "character varying(32)",
                maxLength: 32,
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "character varying(32)",
                oldMaxLength: 32,
                oldNullable: true);

            migrationBuilder.AlterColumn<int>(
                name: "review_cycle",
                table: "projects",
                type: "integer",
                nullable: false,
                defaultValue: 0,
                oldClrType: typeof(int),
                oldType: "integer",
                oldNullable: true,
                oldDefaultValue: 0);

            migrationBuilder.AlterColumn<int>(
                name: "extra_review_cycles",
                table: "projects",
                type: "integer",
                nullable: false,
                defaultValue: 0,
                oldClrType: typeof(int),
                oldType: "integer",
                oldNullable: true,
                oldDefaultValue: 0);

            migrationBuilder.AlterColumn<string>(
                name: "current_phase",
                table: "projects",
                type: "character varying(32)",
                maxLength: 32,
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "character varying(32)",
                oldMaxLength: 32,
                oldNullable: true);

            migrationBuilder.AlterColumn<int>(
                name: "checkpoint",
                table: "projects",
                type: "integer",
                nullable: false,
                defaultValue: 0,
                oldClrType: typeof(int),
                oldType: "integer",
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "approval_mode",
                table: "projects",
                type: "character varying(32)",
                maxLength: 32,
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "character varying(32)",
                oldMaxLength: 32,
                oldNullable: true);
        }
    }
}
