using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Tevrin.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class M133ParallelSteps : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // FR-636: the index is replaced in this transaction, so no second active job can slip in between. Existing jobs
            // have no step_id, and the old index allowed one per project, so the new one always builds.
            migrationBuilder.DropIndex(
                name: "ux_jobs_project_id_active_execution",
                table: "jobs");

            migrationBuilder.AddColumn<int>(
                name: "max_parallel_steps",
                table: "projects",
                type: "integer",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<Guid>(
                name: "step_id",
                table: "jobs",
                type: "uuid",
                nullable: true);

            // FR-635: null now means "not declared", and no plan could declare these fields before M133, so every existing row
            // becomes null. Dropping and adding the columns does that in the catalog alone. An UPDATE would rewrite each row
            // and change its xmin, failing the next save of a step that is running during the upgrade.
            migrationBuilder.DropColumn(name: "shared", table: "execution_steps");
            migrationBuilder.AddColumn<string>(name: "shared", table: "execution_steps", type: "jsonb", nullable: true);

            migrationBuilder.DropColumn(name: "sections", table: "execution_steps");
            migrationBuilder.AddColumn<string>(name: "sections", table: "execution_steps", type: "jsonb", nullable: true);

            migrationBuilder.DropColumn(name: "reads", table: "execution_steps");
            migrationBuilder.AddColumn<string>(name: "reads", table: "execution_steps", type: "jsonb", nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "join_failures",
                table: "execution_steps",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddCheckConstraint(
                name: "ck_projects_max_parallel_steps",
                table: "projects",
                sql: "max_parallel_steps BETWEEN 1 AND 3");

            migrationBuilder.CreateIndex(
                name: "ux_jobs_project_id_active_execution",
                table: "jobs",
                columns: new[] { "project_id", "step_id" },
                unique: true,
                filter: "type = 'execution' AND status IN ('queued', 'running') AND project_id IS NOT NULL")
                .Annotation("Npgsql:NullsDistinct", false);

            migrationBuilder.AddCheckConstraint(
                name: "ck_execution_steps_join_failures",
                table: "execution_steps",
                sql: "join_failures >= 0");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The old index allows one active execution job per project. Keep one (running first, then the oldest) and cancel the
            // others: one execution job works through all the steps of a project. Stop the hosts before running this.
            migrationBuilder.Sql(
                """
                UPDATE jobs SET status = 'cancelled', completed_at = now(), last_error = 'Cancelled by the rollback of parallel steps.'
                WHERE id IN (
                    SELECT id FROM (
                        SELECT id, row_number() OVER (PARTITION BY project_id ORDER BY (status = 'running') DESC, created_at, id) AS place
                        FROM jobs
                        WHERE type = 'execution' AND status IN ('queued', 'running') AND project_id IS NOT NULL) AS active
                    WHERE place > 1);
                """);

            migrationBuilder.DropCheckConstraint(
                name: "ck_projects_max_parallel_steps",
                table: "projects");

            migrationBuilder.DropIndex(
                name: "ux_jobs_project_id_active_execution",
                table: "jobs");

            migrationBuilder.DropCheckConstraint(
                name: "ck_execution_steps_join_failures",
                table: "execution_steps");

            migrationBuilder.DropColumn(
                name: "max_parallel_steps",
                table: "projects");

            migrationBuilder.DropColumn(
                name: "step_id",
                table: "jobs");

            migrationBuilder.DropColumn(
                name: "join_failures",
                table: "execution_steps");

            migrationBuilder.AlterColumn<string>(
                name: "shared",
                table: "execution_steps",
                type: "jsonb",
                nullable: false,
                defaultValueSql: "'[]'::jsonb",
                oldClrType: typeof(string),
                oldType: "jsonb",
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "sections",
                table: "execution_steps",
                type: "jsonb",
                nullable: false,
                defaultValueSql: "'[]'::jsonb",
                oldClrType: typeof(string),
                oldType: "jsonb",
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "reads",
                table: "execution_steps",
                type: "jsonb",
                nullable: false,
                defaultValueSql: "'[]'::jsonb",
                oldClrType: typeof(string),
                oldType: "jsonb",
                oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "ux_jobs_project_id_active_execution",
                table: "jobs",
                column: "project_id",
                unique: true,
                filter: "type = 'execution' AND status IN ('queued', 'running')");
        }
    }
}
