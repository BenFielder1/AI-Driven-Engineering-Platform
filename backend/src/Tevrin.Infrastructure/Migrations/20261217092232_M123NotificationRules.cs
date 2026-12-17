using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Tevrin.Infrastructure.Migrations
{
    /// <summary>
    /// FR-591, FR-592 (1.1.0, M123), SPEC §5, §4.142: <c>user_notification_rules</c> (a user's choices that differ from the
    /// defaults, unique per user and event) and <c>user_notification_channels</c> (personal channels). Both go with the user
    /// (cascade). The mute list of 1.0.0 is converted: each muted type becomes a rule that is off in every channel (in app
    /// off, email off), since every notification type is a rule event with the same wire value. Unknown values are left
    /// out. <c>user_notification_preferences</c> is kept, unread from now on, so rolling back to the previous release still
    /// finds the mutes; a later release drops it.
    /// </summary>
    public partial class M123NotificationRules : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "user_notification_channels",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    target = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: false),
                    secret_encrypted = table.Column<string>(type: "text", nullable: true),
                    events = table.Column<string>(type: "jsonb", nullable: false, defaultValueSql: "'[]'::jsonb"),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_user_notification_channels", x => x.id);
                    table.ForeignKey(
                        name: "fk_user_notification_channels_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "user_notification_rules",
                columns: table => new
                {
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    @event = table.Column<string>(name: "event", type: "character varying(32)", maxLength: 32, nullable: false),
                    in_app = table.Column<bool>(type: "boolean", nullable: false),
                    email = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_user_notification_rules", x => new { x.user_id, x.@event });
                    table.ForeignKey(
                        name: "fk_user_notification_rules_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_user_notification_channels_user_id",
                table: "user_notification_channels",
                column: "user_id");

            // §4.142: "choices a user muted in 1.0.0 become off in every channel for that event".
            migrationBuilder.Sql(
                """
                INSERT INTO user_notification_rules (user_id, event, in_app, email)
                SELECT DISTINCT p.user_id, m.type, false, 'off'
                FROM user_notification_preferences AS p
                CROSS JOIN LATERAL unnest(p.muted_types) AS m(type)
                WHERE m.type IN (
                    'gate_required', 'gate_overdue', 'gate_reminder', 'artifact_ready', 'step_blocked', 'run_failed',
                    'budget_exceeded', 'review_completed', 'release_completed', 'release_failed', 'rollback',
                    'release_awaiting_merge', 'deployment_failed', 'preview_ready', 'connection_invalid',
                    'llm_binding_cleared', 'git_binding_cleared', 'database_provisioning_failed', 'database_expiring',
                    'migration_failed', 'deployment_target_attention', 'stack_profile_ready', 'tracker_import_failed')
                ON CONFLICT (user_id, event) DO NOTHING;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "user_notification_channels");

            migrationBuilder.DropTable(
                name: "user_notification_rules");
        }
    }
}
