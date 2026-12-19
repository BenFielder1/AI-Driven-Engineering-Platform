using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Tevrin.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class M124LlmProviders : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_llm_credentials_provider",
                table: "llm_credentials");

            migrationBuilder.AddCheckConstraint(
                name: "ck_llm_credentials_provider",
                table: "llm_credentials",
                sql: "provider IN ('anthropic', 'openai', 'gemini', 'xai', 'mistral', 'openrouter')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_llm_credentials_provider",
                table: "llm_credentials");

            migrationBuilder.AddCheckConstraint(
                name: "ck_llm_credentials_provider",
                table: "llm_credentials",
                sql: "provider IN ('anthropic', 'openai')");
        }
    }
}
