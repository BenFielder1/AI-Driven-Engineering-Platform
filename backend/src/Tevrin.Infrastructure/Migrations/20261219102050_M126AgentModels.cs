using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Tevrin.Infrastructure.Migrations
{
    /// <summary>
    /// FR-606–FR-609 (M126, SPEC §5): a model per agent from any provider.
    /// <list type="bullet">
    /// <item><c>project_llm_connections</c>: a project's one connection per provider other than its default one (the default
    /// provider's stays on <c>project_llm_settings.credential_id</c>, so today's single binding needs no copy).</item>
    /// <item><c>pack_agents.provider</c>: a pack agent's provider choice (FR-609); null for every existing agent.</item>
    /// <item><c>project_llm_settings.models_by_agent</c> becomes <c>{ agent: { provider, model } }</c>: an old value gets the
    /// project's provider. FR-606: a value equal to the old configured per-agent default is removed, so that agent now
    /// follows the project default: the Idea Refinement default shipped until 1.0.0 (<see cref="OldAnthropicRefinementModel"/>,
    /// <see cref="OldOpenAiRefinementModels"/>), and a Stack Analyst model equal to its provider's configured default model
    /// (<see cref="OldDefaultModels"/>), which 1.0.0 copied from the operator's configuration when the project was
    /// created. D-1.1.0-16: a deliberate identical choice can't be told apart; the
    /// upgrade page says how to set it again. Engine and app projects have no Build agents (FR-608), so theirs are emptied.</item>
    /// </list>
    /// Down turns each choice on the project's provider back into its model and drops choices on other providers (a model
    /// alone would run on the wrong provider); it can't bring back the removed values.
    /// </summary>
    public partial class M126AgentModels : Migration
    {
        /// <summary>FR-606: <c>Llm:Providers:Anthropic:Models:IdeaRefinement</c> as shipped up to 1.0.0.</summary>
        public const string OldAnthropicRefinementModel = "claude-sonnet-5-5";

        /// <summary>FR-606: <c>Llm:Providers:OpenAI:Models:IdeaRefinement</c> as shipped in 1.0.0 (<c>gpt-6.1-sol</c>) and on
        /// the 1.1.0 build branch before this migration (<c>gpt-6.2-sol</c>, M124).</summary>
        public static readonly string[] OldOpenAiRefinementModels = ["gpt-6.1-sol", "gpt-6.2-sol"];

        /// <summary>FR-606: each provider's configured <c>DefaultModel</c> as shipped in 1.0.0 (and, for OpenAI, on the 1.1.0
        /// build branch before this migration, M124), which a 1.0.0 project's <c>stack_analyst</c> model was copied from.</summary>
        public static readonly (string Provider, string Model)[] OldDefaultModels =
        [
            ("anthropic", "claude-opus-5-5"),
            ("openai", "gpt-6-astra"),
            ("openai", "gpt-6.2-sol"),
            ("ollama", "qwen2.5-coder"),
            ("fake", "fake-1"),
        ];

        /// <summary>The <c>Up</c> conversion of <c>models_by_agent</c> (also run by the migration tests).</summary>
        public const string ConvertModelsSql = """
            UPDATE project_llm_settings AS s
            SET models_by_agent = COALESCE((
                SELECT jsonb_object_agg(
                    e.key,
                    CASE WHEN jsonb_typeof(e.value) = 'object' THEN e.value
                         ELSE jsonb_build_object('provider', s.provider, 'model', btrim(e.value #>> '{}')) END)
                FROM jsonb_each(s.models_by_agent) AS e
                WHERE jsonb_typeof(e.value) = 'object'
                   OR (jsonb_typeof(e.value) = 'string'
                       AND btrim(e.value #>> '{}') <> ''
                       AND NOT (e.key = 'idea_refinement' AND (
                            (s.provider = 'anthropic' AND btrim(e.value #>> '{}') = 'claude-sonnet-5-5')
                         OR (s.provider = 'openai' AND btrim(e.value #>> '{}') IN ('gpt-6.1-sol', 'gpt-6.2-sol'))))
                       AND NOT (e.key = 'stack_analyst' AND (
                            (s.provider = 'anthropic' AND btrim(e.value #>> '{}') = 'claude-opus-5-5')
                         OR (s.provider = 'openai' AND btrim(e.value #>> '{}') IN ('gpt-6-astra', 'gpt-6.2-sol'))
                         OR (s.provider = 'ollama' AND btrim(e.value #>> '{}') = 'qwen2.5-coder')
                         OR (s.provider = 'fake' AND btrim(e.value #>> '{}') = 'fake-1'))))
            ), '{}'::jsonb)
            WHERE jsonb_typeof(s.models_by_agent) = 'object';

            UPDATE project_llm_settings AS s
            SET models_by_agent = '{}'::jsonb
            FROM projects AS p
            WHERE p.id = s.project_id AND p.kind <> 'sdlc' AND s.models_by_agent <> '{}'::jsonb;
            """;

        /// <summary>The <c>Down</c> conversion: each choice back to its model.</summary>
        public const string RevertModelsSql = """
            UPDATE project_llm_settings AS s
            SET models_by_agent = COALESCE((
                SELECT jsonb_object_agg(e.key, CASE WHEN jsonb_typeof(e.value) = 'object' THEN e.value -> 'model' ELSE e.value END)
                FROM jsonb_each(s.models_by_agent) AS e
                WHERE jsonb_typeof(e.value) = 'string'
                   OR (jsonb_typeof(e.value) = 'object' AND jsonb_typeof(e.value -> 'model') = 'string'
                       AND e.value ->> 'provider' = s.provider)
            ), '{}'::jsonb)
            WHERE jsonb_typeof(s.models_by_agent) = 'object';
            """;

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "provider",
                table: "pack_agents",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "project_llm_connections",
                columns: table => new
                {
                    project_id = table.Column<Guid>(type: "uuid", nullable: false),
                    provider = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    credential_id = table.Column<Guid>(type: "uuid", nullable: false),
                    bound_by_user_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_project_llm_connections", x => new { x.project_id, x.provider });
                    table.ForeignKey(
                        name: "fk_project_llm_connections_llm_credentials_credential_id",
                        column: x => x.credential_id,
                        principalTable: "llm_credentials",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_project_llm_connections_projects_project_id",
                        column: x => x.project_id,
                        principalTable: "projects",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_project_llm_connections_users_bound_by_user_id",
                        column: x => x.bound_by_user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_project_llm_connections_bound_by_user_id",
                table: "project_llm_connections",
                column: "bound_by_user_id");

            migrationBuilder.CreateIndex(
                name: "ix_project_llm_connections_credential_id",
                table: "project_llm_connections",
                column: "credential_id");

            migrationBuilder.Sql(ConvertModelsSql);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(RevertModelsSql);

            migrationBuilder.DropTable(
                name: "project_llm_connections");

            migrationBuilder.DropColumn(
                name: "provider",
                table: "pack_agents");
        }
    }
}
