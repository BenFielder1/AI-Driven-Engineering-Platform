using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Tevrin.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class M132StepContext : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "max_step_tool_calls",
                table: "projects",
                type: "integer",
                nullable: false,
                defaultValue: 80);

            migrationBuilder.AddColumn<string>(
                name: "base_commit",
                table: "execution_steps",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "checkpoint_ref",
                table: "execution_steps",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "continuations",
                table: "execution_steps",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "hand_off",
                table: "execution_steps",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "reads",
                table: "execution_steps",
                type: "jsonb",
                nullable: false,
                defaultValueSql: "'[]'::jsonb");

            migrationBuilder.AddColumn<string>(
                name: "sections",
                table: "execution_steps",
                type: "jsonb",
                nullable: false,
                defaultValueSql: "'[]'::jsonb");

            migrationBuilder.AddColumn<string>(
                name: "shared",
                table: "execution_steps",
                type: "jsonb",
                nullable: false,
                defaultValueSql: "'[]'::jsonb");

            migrationBuilder.AddColumn<Guid>(
                name: "continuation_of",
                table: "agent_runs",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_projects_max_step_tool_calls",
                table: "projects",
                sql: "max_step_tool_calls BETWEEN 40 AND 200");

            migrationBuilder.CreateIndex(
                name: "ix_agent_runs_continuation_of",
                table: "agent_runs",
                column: "continuation_of");

            migrationBuilder.AddForeignKey(
                name: "fk_agent_runs_agent_runs_continuation_of",
                table: "agent_runs",
                column: "continuation_of",
                principalTable: "agent_runs",
                principalColumn: "id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_agent_runs_agent_runs_continuation_of",
                table: "agent_runs");

            migrationBuilder.DropCheckConstraint(
                name: "ck_projects_max_step_tool_calls",
                table: "projects");

            migrationBuilder.DropIndex(
                name: "ix_agent_runs_continuation_of",
                table: "agent_runs");

            migrationBuilder.DropColumn(
                name: "max_step_tool_calls",
                table: "projects");

            migrationBuilder.DropColumn(
                name: "base_commit",
                table: "execution_steps");

            migrationBuilder.DropColumn(
                name: "checkpoint_ref",
                table: "execution_steps");

            migrationBuilder.DropColumn(
                name: "continuations",
                table: "execution_steps");

            migrationBuilder.DropColumn(
                name: "hand_off",
                table: "execution_steps");

            migrationBuilder.DropColumn(
                name: "reads",
                table: "execution_steps");

            migrationBuilder.DropColumn(
                name: "sections",
                table: "execution_steps");

            migrationBuilder.DropColumn(
                name: "shared",
                table: "execution_steps");

            migrationBuilder.DropColumn(
                name: "continuation_of",
                table: "agent_runs");
        }
    }
}
