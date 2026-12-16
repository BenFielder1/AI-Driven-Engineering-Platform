using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Tevrin.Infrastructure.Migrations
{
    /// <summary>
    /// FR-577, SPEC §4.128, D-1.1.0-7: the 1.1.0 baseline. It replaces the 52 migrations up to 1.0.0 and reuses the id of the
    /// last of them (<c>20261212115240_M109SignInTickets</c>, set in the Designer file), so a database on 1.0.0 already has it
    /// in <c>__ef_migrations_history</c> and nothing runs; the history rows of the deleted migrations stay and are ignored.
    /// On an empty database it builds the 1.0.0 schema: the model's tables, plus the hand-written statements of the old
    /// migrations that still shape the schema or its rows (<see cref="PortedSql"/>). Any other database (older than 1.0.0)
    /// is refused by the first statement, before any change (<see cref="GuardSql"/>). FR-578's CI job
    /// (scripts/ci/check-migration-baseline.sh) proves the result equals a database built with the 1.0.0 migrations.
    /// </summary>
    public partial class Baseline : Migration
    {
        /// <summary>
        /// The id of the last 1.0.0 migration, which this baseline reuses (§4.128). Kept equal to the Designer file's
        /// <c>[Migration]</c> attribute by <c>BaselineMigrationTests</c>.
        /// </summary>
        public const string MigrationId = "20261212115240_M109SignInTickets";

        /// <summary>The message a database older than 1.0.0 fails with (§4.128).</summary>
        public const string UpgradeFirstMessage = "Upgrade this database to Tevrin 1.0.0 first.";

        /// <summary>
        /// The first statement: stop if any table other than the migrations history exists. Only an empty database gets
        /// here (a 1.0.0 one has this id applied already), so a database from before 1.0.0 is never half-built.
        /// </summary>
        public const string GuardSql =
            """
            DO $guard$
            BEGIN
                IF EXISTS (
                    SELECT 1 FROM pg_catalog.pg_tables
                    WHERE schemaname = current_schema() AND tablename <> '__ef_migrations_history') THEN
                    RAISE EXCEPTION 'Upgrade this database to Tevrin 1.0.0 first.';
                END IF;
            END
            $guard$;
            """;

        /// <summary>
        /// The hand-written statements of the old migrations that still matter, in an order that works after the tables
        /// exist. Everything else EF can express comes from the model.
        /// </summary>
        public const string PortedSql =
            """
            -- ReleaseVersions (0.2.0, FR-67): not mapped as an EF relationship. A project and its first version reference
            -- each other and are inserted in one SaveChanges, so the check is deferred to commit.
            ALTER TABLE projects
                ADD CONSTRAINT fk_projects_release_versions_current_release_version_id
                FOREIGN KEY (current_release_version_id) REFERENCES release_versions (id)
                ON DELETE SET NULL DEFERRABLE INITIALLY DEFERRED;

            -- M78OutcomeBranches (0.9.0, FR-396): one current declared score per run, metric and fan-out branch. An
            -- expression index (coalesce(branch, '')), which EF can't model, so it is absent from the model snapshot.
            CREATE UNIQUE INDEX ux_outcome_scores_run_metric_branch_current ON outcome_scores
                (pipeline_run_id, metric, (coalesce(branch, ''))) WHERE metric_declared AND superseded_at IS NULL;

            -- Column defaults the old migrations left in the database (AddColumn's fill value for existing rows; the model
            -- has none, and the app always writes the column). Kept so the schema equals a 1.0.0 database (FR-578).
            ALTER TABLE deployment_env_vars ALTER COLUMN public SET DEFAULT FALSE;
            ALTER TABLE developer_apps ALTER COLUMN run_starts_that_day SET DEFAULT 0;

            -- M86EngineProjects (1.0.0 PR 2, SPEC §5): one official row per official pack, its slug the engine pack id the
            -- pack registers. Fixed ids, so every environment has the same rows; idempotent. No creator: Tevrin ships them.
            INSERT INTO packs (id, kind, slug, title, project_id, created_by, created_at) VALUES
                ('0193c0de-0001-7000-8000-000000000001', 'official', 'coach', 'Impulse coaching', NULL, NULL, now()),
                ('0193c0de-0001-7000-8000-000000000002', 'official', 'careers', 'Job applications', NULL, NULL, now()),
                ('0193c0de-0001-7000-8000-000000000003', 'official', 'studio', 'Content studio', NULL, NULL, now()),
                ('0193c0de-0001-7000-8000-000000000004', 'official', 'forecasting', 'Forecasting desk', NULL, NULL, now()),
                ('0193c0de-0001-7000-8000-000000000005', 'official', 'markets', 'Market research desk', NULL, NULL, now())
            ON CONFLICT DO NOTHING;
            """;

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(GuardSql);

            migrationBuilder.AlterDatabase()
                .Annotation("Npgsql:PostgresExtension:citext", ",,");

            migrationBuilder.CreateTable(
                name: "auth_data_protection_keys",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    friendly_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    xml = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_auth_data_protection_keys", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "github_apps",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    app_id = table.Column<long>(type: "bigint", nullable: false),
                    slug = table.Column<string>(type: "text", nullable: false),
                    owner_login = table.Column<string>(type: "text", nullable: false),
                    owner_type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    client_id = table.Column<string>(type: "text", nullable: false),
                    client_secret_encrypted = table.Column<string>(type: "text", nullable: false),
                    private_key_encrypted = table.Column<string>(type: "text", nullable: false),
                    permissions = table.Column<string>(type: "jsonb", nullable: false),
                    html_url = table.Column<string>(type: "text", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    singleton = table.Column<bool>(type: "boolean", nullable: false, computedColumnSql: "true", stored: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_github_apps", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "openiddict_applications",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    application_type = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    client_id = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    client_secret = table.Column<string>(type: "text", nullable: true),
                    client_type = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    concurrency_token = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    consent_type = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    display_name = table.Column<string>(type: "text", nullable: true),
                    display_names = table.Column<string>(type: "text", nullable: true),
                    json_web_key_set = table.Column<string>(type: "text", nullable: true),
                    permissions = table.Column<string>(type: "text", nullable: true),
                    post_logout_redirect_uris = table.Column<string>(type: "text", nullable: true),
                    properties = table.Column<string>(type: "text", nullable: true),
                    redirect_uris = table.Column<string>(type: "text", nullable: true),
                    requirements = table.Column<string>(type: "text", nullable: true),
                    settings = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_openiddict_applications", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "openiddict_scopes",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    concurrency_token = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    description = table.Column<string>(type: "text", nullable: true),
                    descriptions = table.Column<string>(type: "text", nullable: true),
                    display_name = table.Column<string>(type: "text", nullable: true),
                    display_names = table.Column<string>(type: "text", nullable: true),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    properties = table.Column<string>(type: "text", nullable: true),
                    resources = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_openiddict_scopes", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "pipeline_definitions",
                columns: table => new
                {
                    hash = table.Column<string>(type: "character(64)", fixedLength: true, maxLength: 64, nullable: false),
                    pipeline_id = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false),
                    pack_id = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    canonical_json = table.Column<string>(type: "jsonb", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_pipeline_definitions", x => x.hash);
                });

            migrationBuilder.CreateTable(
                name: "roles",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    normalized_name = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    concurrency_stamp = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_roles", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "sign_in_providers",
                columns: table => new
                {
                    key = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    display_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    start_path = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    enabled = table.Column<bool>(type: "boolean", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_sign_in_providers", x => x.key);
                });

            migrationBuilder.CreateTable(
                name: "users",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    system_role = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    github_id = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    avatar_url = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    commit_credit_opt_out = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    user_name = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    normalized_user_name = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    email = table.Column<string>(type: "citext", maxLength: 256, nullable: true),
                    normalized_email = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    email_confirmed = table.Column<bool>(type: "boolean", nullable: false),
                    password_hash = table.Column<string>(type: "text", nullable: true),
                    security_stamp = table.Column<string>(type: "text", nullable: true),
                    concurrency_stamp = table.Column<string>(type: "text", nullable: true),
                    phone_number = table.Column<string>(type: "text", nullable: true),
                    phone_number_confirmed = table.Column<bool>(type: "boolean", nullable: false),
                    two_factor_enabled = table.Column<bool>(type: "boolean", nullable: false),
                    lockout_end = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    lockout_enabled = table.Column<bool>(type: "boolean", nullable: false),
                    access_failed_count = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_users", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "openiddict_authorizations",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    application_id = table.Column<Guid>(type: "uuid", nullable: true),
                    concurrency_token = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    creation_date = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    properties = table.Column<string>(type: "text", nullable: true),
                    scopes = table.Column<string>(type: "text", nullable: true),
                    status = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    subject = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: true),
                    type = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_openiddict_authorizations", x => x.id);
                    table.ForeignKey(
                        name: "fk_openiddict_authorizations_openiddict_applications_applicati",
                        column: x => x.application_id,
                        principalTable: "openiddict_applications",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "role_claims",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    role_id = table.Column<Guid>(type: "uuid", nullable: false),
                    claim_type = table.Column<string>(type: "text", nullable: true),
                    claim_value = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_role_claims", x => x.id);
                    table.ForeignKey(
                        name: "fk_role_claims_roles_role_id",
                        column: x => x.role_id,
                        principalTable: "roles",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "api_tokens",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    token_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    last_used_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    revoked_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_api_tokens", x => x.id);
                    table.ForeignKey(
                        name: "fk_api_tokens_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "email_verification_links",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    email = table.Column<string>(type: "citext", maxLength: 256, nullable: false),
                    token_hash = table.Column<string>(type: "character(64)", fixedLength: true, maxLength: 64, nullable: false),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    used_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_email_verification_links", x => x.id);
                    table.ForeignKey(
                        name: "fk_email_verification_links_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "git_host_instances",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    base_url = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    oauth_client_id = table.Column<string>(type: "text", nullable: false),
                    oauth_client_secret_encrypted = table.Column<string>(type: "text", nullable: false),
                    allow_insecure_http = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    enabled = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    version = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    created_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_git_host_instances", x => x.id);
                    table.CheckConstraint("ck_git_host_instances_bitbucket_base_url", "kind <> 'bitbucket' OR base_url IS NULL");
                    table.ForeignKey(
                        name: "fk_git_host_instances_users_created_by_user_id",
                        column: x => x.created_by_user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "github_connections",
                columns: table => new
                {
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    github_user_id = table.Column<long>(type: "bigint", nullable: false),
                    login = table.Column<string>(type: "text", nullable: false),
                    access_token_encrypted = table.Column<string>(type: "text", nullable: false),
                    access_expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    refresh_token_encrypted = table.Column<string>(type: "text", nullable: true),
                    refresh_expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_github_connections", x => x.user_id);
                    table.ForeignKey(
                        name: "fk_github_connections_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "initial_access_tokens",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    token_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    used_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_initial_access_tokens", x => x.id);
                    table.ForeignKey(
                        name: "fk_initial_access_tokens_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "llm_credentials",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    provider = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    label = table.Column<string>(type: "text", nullable: false),
                    secret_encrypted = table.Column<string>(type: "text", nullable: false),
                    last4 = table.Column<string>(type: "text", nullable: false),
                    status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    last_validated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_llm_credentials", x => x.id);
                    table.CheckConstraint("ck_llm_credentials_provider", "provider IN ('anthropic', 'openai')");
                    table.ForeignKey(
                        name: "fk_llm_credentials_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "platform_connections",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    provider = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    label = table.Column<string>(type: "text", nullable: false),
                    secret_encrypted = table.Column<string>(type: "text", nullable: false),
                    last4 = table.Column<string>(type: "text", nullable: false),
                    account_id = table.Column<string>(type: "text", nullable: true),
                    account_name = table.Column<string>(type: "text", nullable: true),
                    metadata = table.Column<string>(type: "jsonb", nullable: false, defaultValueSql: "'{}'::jsonb"),
                    scopes = table.Column<string[]>(type: "text[]", nullable: false, defaultValueSql: "'{}'::text[]"),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    last_validated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_platform_connections", x => x.id);
                    table.ForeignKey(
                        name: "fk_platform_connections_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "sign_in_tickets",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    token_hash = table.Column<string>(type: "character(64)", fixedLength: true, maxLength: 64, nullable: false),
                    purpose = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    idp = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    provider_key = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    binding_hash = table.Column<string>(type: "character(64)", fixedLength: true, maxLength: 64, nullable: false),
                    return_url = table.Column<string>(type: "text", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    used_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    confirmed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    password_attempts = table.Column<int>(type: "integer", nullable: false, defaultValue: 0)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_sign_in_tickets", x => x.id);
                    table.ForeignKey(
                        name: "fk_sign_in_tickets_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "user_claims",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    claim_type = table.Column<string>(type: "text", nullable: true),
                    claim_value = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_user_claims", x => x.id);
                    table.ForeignKey(
                        name: "fk_user_claims_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "user_logins",
                columns: table => new
                {
                    login_provider = table.Column<string>(type: "text", nullable: false),
                    provider_key = table.Column<string>(type: "text", nullable: false),
                    provider_display_name = table.Column<string>(type: "text", nullable: true),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_user_logins", x => new { x.login_provider, x.provider_key });
                    table.ForeignKey(
                        name: "fk_user_logins_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "user_notification_preferences",
                columns: table => new
                {
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    muted_types = table.Column<string[]>(type: "text[]", nullable: false, defaultValueSql: "'{}'::text[]"),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_user_notification_preferences", x => x.user_id);
                    table.ForeignKey(
                        name: "fk_user_notification_preferences_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "user_roles",
                columns: table => new
                {
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    role_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_user_roles", x => new { x.user_id, x.role_id });
                    table.ForeignKey(
                        name: "fk_user_roles_roles_role_id",
                        column: x => x.role_id,
                        principalTable: "roles",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_user_roles_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "user_tokens",
                columns: table => new
                {
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    login_provider = table.Column<string>(type: "text", nullable: false),
                    name = table.Column<string>(type: "text", nullable: false),
                    value = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_user_tokens", x => new { x.user_id, x.login_provider, x.name });
                    table.ForeignKey(
                        name: "fk_user_tokens_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "openiddict_tokens",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    application_id = table.Column<Guid>(type: "uuid", nullable: true),
                    authorization_id = table.Column<Guid>(type: "uuid", nullable: true),
                    concurrency_token = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    creation_date = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    expiration_date = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    payload = table.Column<string>(type: "text", nullable: true),
                    properties = table.Column<string>(type: "text", nullable: true),
                    redemption_date = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    reference_id = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    status = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    subject = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: true),
                    type = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_openiddict_tokens", x => x.id);
                    table.ForeignKey(
                        name: "fk_openiddict_tokens_openiddict_applications_application_id",
                        column: x => x.application_id,
                        principalTable: "openiddict_applications",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "fk_openiddict_tokens_openiddict_authorizations_authorization_id",
                        column: x => x.authorization_id,
                        principalTable: "openiddict_authorizations",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "git_connections",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    provider = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    instance_id = table.Column<Guid>(type: "uuid", nullable: false),
                    auth_kind = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    external_user_id = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    login = table.Column<string>(type: "text", nullable: false),
                    access_token_encrypted = table.Column<string>(type: "text", nullable: false),
                    access_expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    refresh_token_encrypted = table.Column<string>(type: "text", nullable: true),
                    token_email_encrypted = table.Column<string>(type: "text", nullable: true),
                    commit_email_encrypted = table.Column<string>(type: "text", nullable: true),
                    scopes = table.Column<string[]>(type: "text[]", nullable: false, defaultValueSql: "'{}'::text[]"),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    last_validated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_git_connections", x => x.id);
                    table.ForeignKey(
                        name: "fk_git_connections_git_host_instances_instance_id",
                        column: x => x.instance_id,
                        principalTable: "git_host_instances",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_git_connections_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "user_external_logins",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    provider = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    instance_id = table.Column<Guid>(type: "uuid", nullable: true),
                    external_user_id = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    login = table.Column<string>(type: "text", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_user_external_logins", x => x.id);
                    table.ForeignKey(
                        name: "fk_user_external_logins_git_host_instances_instance_id",
                        column: x => x.instance_id,
                        principalTable: "git_host_instances",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_user_external_logins_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "developer_apps",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    owner_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "citext", maxLength: 100, nullable: false),
                    description = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    website_url = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    client_id = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    last_used_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    llm_provider = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    llm_model = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    llm_credential_id = table.Column<Guid>(type: "uuid", nullable: true),
                    run_starts_day = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    run_starts_that_day = table.Column<int>(type: "integer", nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_developer_apps", x => x.id);
                    table.ForeignKey(
                        name: "fk_developer_apps_llm_credentials_llm_credential_id",
                        column: x => x.llm_credential_id,
                        principalTable: "llm_credentials",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_developer_apps_users_owner_user_id",
                        column: x => x.owner_user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "app_webhooks",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    app_id = table.Column<Guid>(type: "uuid", nullable: false),
                    url = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    secret_encrypted = table.Column<string>(type: "text", nullable: false),
                    previous_secret_encrypted = table.Column<string>(type: "text", nullable: true),
                    previous_secret_expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    events = table.Column<string>(type: "jsonb", nullable: false, defaultValueSql: "'[]'::jsonb"),
                    paused = table.Column<bool>(type: "boolean", nullable: false),
                    failure_streak = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_app_webhooks", x => x.id);
                    table.ForeignKey(
                        name: "fk_app_webhooks_developer_apps_app_id",
                        column: x => x.app_id,
                        principalTable: "developer_apps",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "app_webhook_deliveries",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    webhook_id = table.Column<Guid>(type: "uuid", nullable: false),
                    event_type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    run_id = table.Column<Guid>(type: "uuid", nullable: true),
                    gate_id = table.Column<Guid>(type: "uuid", nullable: true),
                    run_status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    stage = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    attempts = table.Column<int>(type: "integer", nullable: false),
                    next_attempt_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    last_status_code = table.Column<int>(type: "integer", nullable: true),
                    last_error = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    delivered_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_app_webhook_deliveries", x => x.id);
                    table.CheckConstraint("ck_app_webhook_deliveries_status", "status IN ('pending', 'delivered', 'failed')");
                    table.ForeignKey(
                        name: "fk_app_webhook_deliveries_app_webhooks_webhook_id",
                        column: x => x.webhook_id,
                        principalTable: "app_webhooks",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "agent_feedback",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    pipeline_id = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    agent_key = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    project_id = table.Column<Guid>(type: "uuid", nullable: false),
                    source = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    text = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    run_id = table.Column<Guid>(type: "uuid", nullable: true),
                    agent_run_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    deleted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_agent_feedback", x => x.id);
                    table.ForeignKey(
                        name: "fk_agent_feedback_users_created_by",
                        column: x => x.created_by,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "agent_runs",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    project_id = table.Column<Guid>(type: "uuid", nullable: false),
                    release_version_id = table.Column<Guid>(type: "uuid", nullable: true),
                    pipeline_run_id = table.Column<Guid>(type: "uuid", nullable: true),
                    agent = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    agent_key = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    preset_id = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    preset_version = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    packs = table.Column<string>(type: "jsonb", nullable: true),
                    catalog_version = table.Column<string>(type: "text", nullable: true),
                    credential_id = table.Column<Guid>(type: "uuid", nullable: true),
                    phase = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    step_id = table.Column<Guid>(type: "uuid", nullable: true),
                    provider = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    model = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    prompt_version = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    input_artifacts = table.Column<string>(type: "jsonb", nullable: false),
                    user_feedback = table.Column<string>(type: "text", nullable: true),
                    output = table.Column<string>(type: "jsonb", nullable: true),
                    tool_calls = table.Column<string>(type: "jsonb", nullable: false, defaultValueSql: "'[]'::jsonb"),
                    status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    attempts = table.Column<int>(type: "integer", nullable: false),
                    input_tokens = table.Column<int>(type: "integer", nullable: false),
                    output_tokens = table.Column<int>(type: "integer", nullable: false),
                    cost_estimate = table.Column<decimal>(type: "numeric(10,4)", precision: 10, scale: 4, nullable: false),
                    duration_ms = table.Column<long>(type: "bigint", nullable: false),
                    input = table.Column<string>(type: "text", nullable: true),
                    input_truncated = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    validator_findings = table.Column<string>(type: "jsonb", nullable: true),
                    feedback_ids = table.Column<Guid[]>(type: "uuid[]", nullable: true),
                    item_index = table.Column<int>(type: "integer", nullable: true),
                    turn_index = table.Column<int>(type: "integer", nullable: true),
                    turn_role = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    tool_loop_state = table.Column<string>(type: "jsonb", nullable: true),
                    latency_ms = table.Column<long>(type: "bigint", nullable: true),
                    error = table.Column<string>(type: "text", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    completed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_agent_runs", x => x.id);
                    table.ForeignKey(
                        name: "fk_agent_runs_llm_credentials_credential_id",
                        column: x => x.credential_id,
                        principalTable: "llm_credentials",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "app_pack_access",
                columns: table => new
                {
                    app_id = table.Column<Guid>(type: "uuid", nullable: false),
                    pack_id = table.Column<Guid>(type: "uuid", nullable: false),
                    state = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    granted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    changed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    changed_by = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_app_pack_access", x => new { x.app_id, x.pack_id });
                    table.CheckConstraint("ck_app_pack_access_state", "state IN ('active', 'removed', 'blocked', 'revoked')");
                    table.ForeignKey(
                        name: "fk_app_pack_access_developer_apps_app_id",
                        column: x => x.app_id,
                        principalTable: "developer_apps",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "app_pack_secrets",
                columns: table => new
                {
                    app_id = table.Column<Guid>(type: "uuid", nullable: false),
                    pack_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    value_encrypted = table.Column<string>(type: "text", nullable: false),
                    last4 = table.Column<string>(type: "character varying(4)", maxLength: 4, nullable: false),
                    confirmed_hosts = table.Column<string>(type: "jsonb", nullable: false, defaultValueSql: "'[]'::jsonb"),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_app_pack_secrets", x => new { x.app_id, x.pack_id, x.name });
                    table.ForeignKey(
                        name: "fk_app_pack_secrets_developer_apps_app_id",
                        column: x => x.app_id,
                        principalTable: "developer_apps",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "app_workspaces",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    app_id = table.Column<Guid>(type: "uuid", nullable: false),
                    pack_id = table.Column<Guid>(type: "uuid", nullable: false),
                    subject = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    project_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_app_workspaces", x => x.id);
                    table.ForeignKey(
                        name: "fk_app_workspaces_developer_apps_app_id",
                        column: x => x.app_id,
                        principalTable: "developer_apps",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "approval_gates",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    project_id = table.Column<Guid>(type: "uuid", nullable: false),
                    release_version_id = table.Column<Guid>(type: "uuid", nullable: true),
                    pipeline_run_id = table.Column<Guid>(type: "uuid", nullable: true),
                    type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    artifact_id = table.Column<Guid>(type: "uuid", nullable: true),
                    status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    decision = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    target_checkpoint = table.Column<int>(type: "integer", nullable: true),
                    reviewer_id = table.Column<Guid>(type: "uuid", nullable: true),
                    comment = table.Column<string>(type: "text", nullable: true),
                    decided_by_actor = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    decided_by_label = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    overdue = table.Column<bool>(type: "boolean", nullable: false),
                    reminded_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    decided_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    payload = table.Column<string>(type: "jsonb", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_approval_gates", x => x.id);
                    table.ForeignKey(
                        name: "fk_approval_gates_users_reviewer_id",
                        column: x => x.reviewer_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "approval_links",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    gate_id = table.Column<Guid>(type: "uuid", nullable: false),
                    decision = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    nonce_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    used_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_approval_links", x => x.id);
                    table.ForeignKey(
                        name: "fk_approval_links_approval_gates_gate_id",
                        column: x => x.gate_id,
                        principalTable: "approval_gates",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "artifacts",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    project_id = table.Column<Guid>(type: "uuid", nullable: false),
                    type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false),
                    parent_version = table.Column<int>(type: "integer", nullable: true),
                    content = table.Column<string>(type: "text", nullable: false),
                    content_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    checkpoint_at_creation = table.Column<int>(type: "integer", nullable: false),
                    release_version_id = table.Column<Guid>(type: "uuid", nullable: true),
                    pipeline_run_id = table.Column<Guid>(type: "uuid", nullable: true),
                    scope = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false, defaultValue: "run"),
                    restored_from_version = table.Column<int>(type: "integer", nullable: true),
                    variant = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    item_index = table.Column<int>(type: "integer", nullable: true),
                    created_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    agent_run_id = table.Column<Guid>(type: "uuid", nullable: true),
                    approved_by = table.Column<Guid>(type: "uuid", nullable: true),
                    approved_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    rejection_comment = table.Column<string>(type: "text", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_artifacts", x => x.id);
                    table.ForeignKey(
                        name: "fk_artifacts_agent_runs_agent_run_id",
                        column: x => x.agent_run_id,
                        principalTable: "agent_runs",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "fk_artifacts_users_approved_by",
                        column: x => x.approved_by,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_artifacts_users_created_by_user_id",
                        column: x => x.created_by_user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "build_checks",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    project_id = table.Column<Guid>(type: "uuid", nullable: false),
                    release_version_id = table.Column<Guid>(type: "uuid", nullable: false),
                    review_cycle = table.Column<int>(type: "integer", nullable: false),
                    attempt = table.Column<int>(type: "integer", nullable: false),
                    head_sha = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    sources = table.Column<string>(type: "jsonb", nullable: false),
                    failures = table.Column<string>(type: "jsonb", nullable: false),
                    end_reason = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    started_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    completed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    superseded_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_build_checks", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "compliance_reports",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    project_id = table.Column<Guid>(type: "uuid", nullable: false),
                    release_version_id = table.Column<Guid>(type: "uuid", nullable: false),
                    review_cycle = table.Column<int>(type: "integer", nullable: false),
                    checkpoint = table.Column<int>(type: "integer", nullable: false),
                    score = table.Column<decimal>(type: "numeric(4,3)", precision: 4, scale: 3, nullable: false),
                    category_scores = table.Column<string>(type: "jsonb", nullable: false),
                    violations = table.Column<string>(type: "jsonb", nullable: false),
                    missing_features = table.Column<string>(type: "jsonb", nullable: false),
                    drift_level = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    drift_areas = table.Column<string>(type: "jsonb", nullable: false),
                    decision = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    escalation_reason = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    agent_run_id = table.Column<Guid>(type: "uuid", nullable: false),
                    threshold = table.Column<decimal>(type: "numeric(4,3)", precision: 4, scale: 3, nullable: false),
                    optimization_plan_artifact_id = table.Column<Guid>(type: "uuid", nullable: true),
                    regressions = table.Column<string>(type: "jsonb", nullable: false, defaultValueSql: "'[]'::jsonb"),
                    external_checks = table.Column<string>(type: "jsonb", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_compliance_reports", x => x.id);
                    table.ForeignKey(
                        name: "fk_compliance_reports_agent_runs_agent_run_id",
                        column: x => x.agent_run_id,
                        principalTable: "agent_runs",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "fk_compliance_reports_artifacts_optimization_plan_artifact_id",
                        column: x => x.optimization_plan_artifact_id,
                        principalTable: "artifacts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "database_migration_runs",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    project_id = table.Column<Guid>(type: "uuid", nullable: false),
                    managed_database_id = table.Column<Guid>(type: "uuid", nullable: false),
                    release_id = table.Column<Guid>(type: "uuid", nullable: true),
                    release_version_id = table.Column<Guid>(type: "uuid", nullable: false),
                    git_sha = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    environment = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    applied = table.Column<string>(type: "jsonb", nullable: false, defaultValueSql: "'[]'::jsonb"),
                    advisor_findings = table.Column<string>(type: "jsonb", nullable: false, defaultValueSql: "'[]'::jsonb"),
                    error_code = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    error_message = table.Column<string>(type: "text", nullable: true),
                    started_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    finished_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_database_migration_runs", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "deployment_env_vars",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    project_id = table.Column<Guid>(type: "uuid", nullable: false),
                    key = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    targets = table.Column<string[]>(type: "text[]", nullable: false),
                    value_encrypted = table.Column<string>(type: "text", nullable: false),
                    sensitive = table.Column<bool>(type: "boolean", nullable: false),
                    applies_to = table.Column<string[]>(type: "text[]", nullable: false),
                    @public = table.Column<bool>(name: "public", type: "boolean", nullable: false),
                    source = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    derived_from = table.Column<string>(type: "text", nullable: true),
                    vercel_env_ids = table.Column<string>(type: "jsonb", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    synced_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    sync_error = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_deployment_env_vars", x => x.id);
                    table.CheckConstraint("ck_deployment_env_vars_applies_to", "cardinality(applies_to) > 0 AND applies_to <@ ARRAY['frontend', 'backend']::text[]");
                    table.CheckConstraint("ck_deployment_env_vars_targets", "cardinality(targets) > 0 AND targets <@ ARRAY['preview', 'production']::text[]");
                });

            migrationBuilder.CreateTable(
                name: "deployment_groups",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    project_id = table.Column<Guid>(type: "uuid", nullable: false),
                    provider = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    name = table.Column<string>(type: "text", nullable: false),
                    connection_id = table.Column<Guid>(type: "uuid", nullable: true),
                    bound_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    shared_resource_id = table.Column<string>(type: "text", nullable: true),
                    region = table.Column<string>(type: "text", nullable: true),
                    plan = table.Column<string>(type: "text", nullable: true),
                    status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    status_reason = table.Column<string>(type: "text", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_deployment_groups", x => x.id);
                    table.ForeignKey(
                        name: "fk_deployment_groups_platform_connections_connection_id",
                        column: x => x.connection_id,
                        principalTable: "platform_connections",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_deployment_groups_users_bound_by_user_id",
                        column: x => x.bound_by_user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "deployment_targets",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    project_id = table.Column<Guid>(type: "uuid", nullable: false),
                    component = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    provider = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    connection_id = table.Column<Guid>(type: "uuid", nullable: true),
                    bound_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    resource_id = table.Column<string>(type: "text", nullable: true),
                    preview_resource_id = table.Column<string>(type: "text", nullable: true),
                    name = table.Column<string>(type: "text", nullable: true),
                    root_directory = table.Column<string>(type: "text", nullable: false, defaultValue: "."),
                    build_config = table.Column<string>(type: "jsonb", nullable: false, defaultValueSql: "'{}'::jsonb"),
                    production_url = table.Column<string>(type: "text", nullable: true),
                    preview_url = table.Column<string>(type: "text", nullable: true),
                    status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    status_reason = table.Column<string>(type: "text", nullable: true),
                    platform_project_id = table.Column<string>(type: "text", nullable: true),
                    group_id = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_deployment_targets", x => x.id);
                    table.ForeignKey(
                        name: "fk_deployment_targets_deployment_groups_group_id",
                        column: x => x.group_id,
                        principalTable: "deployment_groups",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_deployment_targets_platform_connections_connection_id",
                        column: x => x.connection_id,
                        principalTable: "platform_connections",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_deployment_targets_users_bound_by_user_id",
                        column: x => x.bound_by_user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "deployments",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    project_id = table.Column<Guid>(type: "uuid", nullable: false),
                    release_version_id = table.Column<Guid>(type: "uuid", nullable: false),
                    release_id = table.Column<Guid>(type: "uuid", nullable: true),
                    provider = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    target_id = table.Column<Guid>(type: "uuid", nullable: true),
                    component = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    environment = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    kind = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    rollout_id = table.Column<Guid>(type: "uuid", nullable: true),
                    provider_deployment_id = table.Column<string>(type: "text", nullable: false),
                    url = table.Column<string>(type: "text", nullable: true),
                    inspector_url = table.Column<string>(type: "text", nullable: true),
                    git_ref = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    git_sha = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    error_code = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    error_message = table.Column<string>(type: "text", nullable: true),
                    build_log_tail = table.Column<string>(type: "character varying(16000)", maxLength: 16000, nullable: true),
                    triggered_by = table.Column<Guid>(type: "uuid", nullable: true),
                    trigger = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    promoted_from_deployment_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ready_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_deployments", x => x.id);
                    table.ForeignKey(
                        name: "fk_deployments_deployment_targets_target_id",
                        column: x => x.target_id,
                        principalTable: "deployment_targets",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_deployments_deployments_promoted_from_deployment_id",
                        column: x => x.promoted_from_deployment_id,
                        principalTable: "deployments",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_deployments_users_triggered_by",
                        column: x => x.triggered_by,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "engine_project_moves",
                columns: table => new
                {
                    source_project_id = table.Column<Guid>(type: "uuid", nullable: false),
                    pack_id = table.Column<Guid>(type: "uuid", nullable: false),
                    engine_project_id = table.Column<Guid>(type: "uuid", nullable: false),
                    moved_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_engine_project_moves", x => new { x.source_project_id, x.pack_id });
                });

            migrationBuilder.CreateTable(
                name: "events",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    project_id = table.Column<Guid>(type: "uuid", nullable: true),
                    type = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    payload = table.Column<string>(type: "jsonb", nullable: false),
                    actor = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_events", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "execution_step_attempts",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    step_id = table.Column<Guid>(type: "uuid", nullable: false),
                    attempt = table.Column<int>(type: "integer", nullable: false),
                    agent_run_id = table.Column<Guid>(type: "uuid", nullable: true),
                    outcome = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    violations = table.Column<string>(type: "jsonb", nullable: false),
                    warnings = table.Column<string>(type: "jsonb", nullable: false),
                    produced_files = table.Column<string>(type: "jsonb", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_execution_step_attempts", x => x.id);
                    table.ForeignKey(
                        name: "fk_execution_step_attempts_agent_runs_agent_run_id",
                        column: x => x.agent_run_id,
                        principalTable: "agent_runs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "execution_steps",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    project_id = table.Column<Guid>(type: "uuid", nullable: false),
                    release_version_id = table.Column<Guid>(type: "uuid", nullable: false),
                    plan_artifact_id = table.Column<Guid>(type: "uuid", nullable: false),
                    step_number = table.Column<int>(type: "integer", nullable: false),
                    title = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    task = table.Column<string>(type: "text", nullable: false),
                    declared_files = table.Column<string>(type: "jsonb", nullable: false),
                    dependencies = table.Column<int[]>(type: "integer[]", nullable: false),
                    user_instructions = table.Column<string>(type: "text", nullable: true),
                    agent_key = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    legacy_agent_key = table.Column<string>(type: "text", nullable: true),
                    covers = table.Column<string[]>(type: "text[]", nullable: false, defaultValueSql: "'{}'::text[]"),
                    status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    attempt = table.Column<int>(type: "integer", nullable: false),
                    violations = table.Column<string>(type: "jsonb", nullable: true),
                    file_manifest = table.Column<string>(type: "jsonb", nullable: true),
                    branch_name = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                    commit_sha = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    origin = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false, defaultValue: "plan"),
                    build_check_id = table.Column<Guid>(type: "uuid", nullable: true),
                    started_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    completed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_execution_steps", x => x.id);
                    table.ForeignKey(
                        name: "fk_execution_steps_artifacts_plan_artifact_id",
                        column: x => x.plan_artifact_id,
                        principalTable: "artifacts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_execution_steps_build_checks_build_check_id",
                        column: x => x.build_check_id,
                        principalTable: "build_checks",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "idempotency_keys",
                columns: table => new
                {
                    app_id = table.Column<Guid>(type: "uuid", nullable: false),
                    key = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    request_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    run_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_idempotency_keys", x => new { x.app_id, x.key });
                    table.ForeignKey(
                        name: "fk_idempotency_keys_developer_apps_app_id",
                        column: x => x.app_id,
                        principalTable: "developer_apps",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "jobs",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    type = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    payload = table.Column<string>(type: "jsonb", nullable: false),
                    project_id = table.Column<Guid>(type: "uuid", nullable: true),
                    status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    attempts = table.Column<int>(type: "integer", nullable: false),
                    run_after = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    locked_by = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    locked_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    last_error = table.Column<string>(type: "text", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    completed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_jobs", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "managed_databases",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    project_id = table.Column<Guid>(type: "uuid", nullable: false),
                    environment = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    provider = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    connection_id = table.Column<Guid>(type: "uuid", nullable: true),
                    resource_id = table.Column<string>(type: "text", nullable: true),
                    region = table.Column<string>(type: "text", nullable: true),
                    plan = table.Column<string>(type: "text", nullable: true),
                    status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    connection_encrypted = table.Column<string>(type: "text", nullable: false),
                    db_password_encrypted = table.Column<string>(type: "text", nullable: true),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    group_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_managed_databases", x => x.id);
                    table.ForeignKey(
                        name: "fk_managed_databases_deployment_groups_group_id",
                        column: x => x.group_id,
                        principalTable: "deployment_groups",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_managed_databases_platform_connections_connection_id",
                        column: x => x.connection_id,
                        principalTable: "platform_connections",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "notification_deliveries",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    project_id = table.Column<Guid>(type: "uuid", nullable: true),
                    notification_key = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    channel = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    attempts = table.Column<int>(type: "integer", nullable: false),
                    last_error = table.Column<string>(type: "text", nullable: true),
                    next_attempt_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    sent_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_notification_deliveries", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "notifications",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    project_id = table.Column<Guid>(type: "uuid", nullable: true),
                    type = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    title = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    body = table.Column<string>(type: "text", nullable: false),
                    link = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    notification_key = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    read_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_notifications", x => x.id);
                    table.ForeignKey(
                        name: "fk_notifications_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "outcome_scores",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    pipeline_run_id = table.Column<Guid>(type: "uuid", nullable: false),
                    agent_run_id = table.Column<Guid>(type: "uuid", nullable: true),
                    artifact_id = table.Column<Guid>(type: "uuid", nullable: true),
                    metric = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    kind = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    value = table.Column<double>(type: "double precision", nullable: false),
                    prediction = table.Column<double>(type: "double precision", nullable: true),
                    score = table.Column<double>(type: "double precision", nullable: false),
                    observed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    source = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    metric_declared = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    superseded_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    note = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    branch = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_outcome_scores", x => x.id);
                    table.CheckConstraint("ck_outcome_scores_one_target", "(agent_run_id IS NULL) <> (artifact_id IS NULL)");
                    table.ForeignKey(
                        name: "fk_outcome_scores_agent_runs_agent_run_id",
                        column: x => x.agent_run_id,
                        principalTable: "agent_runs",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "fk_outcome_scores_artifacts_artifact_id",
                        column: x => x.artifact_id,
                        principalTable: "artifacts",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "fk_outcome_scores_users_created_by",
                        column: x => x.created_by,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "pack_agents",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    pack_id = table.Column<Guid>(type: "uuid", nullable: false),
                    key = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    description = table.Column<string>(type: "text", nullable: false),
                    prompt = table.Column<string>(type: "character varying(60000)", maxLength: 60000, nullable: false),
                    prompt_version = table.Column<int>(type: "integer", nullable: false, defaultValue: 1),
                    model = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    tools = table.Column<string>(type: "jsonb", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_pack_agents", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "pack_artifact_templates",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    pack_id = table.Column<Guid>(type: "uuid", nullable: false),
                    key = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    format = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    schema = table.Column<string>(type: "jsonb", nullable: true),
                    skeleton = table.Column<string>(type: "text", nullable: true),
                    approval = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    cascade = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    input = table.Column<bool>(type: "boolean", nullable: false),
                    scope = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_pack_artifact_templates", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "pack_flows",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    pack_id = table.Column<Guid>(type: "uuid", nullable: false),
                    key = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    kind = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    config = table.Column<string>(type: "jsonb", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_pack_flows", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "pack_invite_notices",
                columns: table => new
                {
                    pack_id = table.Column<Guid>(type: "uuid", nullable: false),
                    email = table.Column<string>(type: "citext", maxLength: 256, nullable: false),
                    queued_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_pack_invite_notices", x => new { x.pack_id, x.email });
                });

            migrationBuilder.CreateTable(
                name: "pack_invites",
                columns: table => new
                {
                    pack_id = table.Column<Guid>(type: "uuid", nullable: false),
                    email = table.Column<string>(type: "citext", maxLength: 256, nullable: false),
                    added_by = table.Column<Guid>(type: "uuid", nullable: true),
                    added_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_pack_invites", x => new { x.pack_id, x.email });
                    table.ForeignKey(
                        name: "fk_pack_invites_users_added_by",
                        column: x => x.added_by,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "pack_listings",
                columns: table => new
                {
                    pack_id = table.Column<Guid>(type: "uuid", nullable: false),
                    visibility = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    summary = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    description = table.Column<string>(type: "character varying(10000)", maxLength: 10000, nullable: false),
                    tags = table.Column<string>(type: "jsonb", nullable: false, defaultValueSql: "'[]'::jsonb"),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_pack_listings", x => x.pack_id);
                    table.CheckConstraint("ck_pack_listings_status", "status IN ('listed', 'unlisted', 'withdrawn')");
                    table.CheckConstraint("ck_pack_listings_visibility", "visibility IN ('public', 'private')");
                });

            migrationBuilder.CreateTable(
                name: "pack_pipelines",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    pack_id = table.Column<Guid>(type: "uuid", nullable: false),
                    key = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    mode = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    canvas = table.Column<string>(type: "jsonb", nullable: true),
                    yaml = table.Column<string>(type: "text", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_pack_pipelines", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "pack_rules",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    pack_id = table.Column<Guid>(type: "uuid", nullable: false),
                    key = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    definition = table.Column<string>(type: "jsonb", nullable: false),
                    examples = table.Column<string>(type: "jsonb", nullable: false, defaultValueSql: "'[]'::jsonb"),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_pack_rules", x => x.id);
                    table.CheckConstraint("ck_pack_rules_type", "type IN ('check', 'compute', 'fetch')");
                });

            migrationBuilder.CreateTable(
                name: "pack_secrets",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    pack_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    description = table.Column<string>(type: "text", nullable: true),
                    provided_by = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    value_encrypted = table.Column<string>(type: "text", nullable: true),
                    last4 = table.Column<string>(type: "text", nullable: true),
                    confirmed_hosts = table.Column<string>(type: "jsonb", nullable: false, defaultValueSql: "'[]'::jsonb"),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_pack_secrets", x => x.id);
                    table.ForeignKey(
                        name: "fk_pack_secrets_users_updated_by",
                        column: x => x.updated_by,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "pack_tools",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    pack_id = table.Column<Guid>(type: "uuid", nullable: false),
                    key = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    description = table.Column<string>(type: "text", nullable: false),
                    input_schema = table.Column<string>(type: "jsonb", nullable: false),
                    method = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    url = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    headers = table.Column<string>(type: "jsonb", nullable: false),
                    tier = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_pack_tools", x => x.id);
                    table.CheckConstraint("ck_pack_tools_method", "method IN ('GET', 'POST', 'PUT', 'PATCH', 'DELETE')");
                });

            migrationBuilder.CreateTable(
                name: "pack_versions",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    pack_id = table.Column<Guid>(type: "uuid", nullable: false),
                    state = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    version = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    content_hash = table.Column<string>(type: "character(64)", fixedLength: true, maxLength: 64, nullable: false),
                    snapshot = table.Column<string>(type: "jsonb", nullable: false),
                    notes = table.Column<string>(type: "text", nullable: true),
                    published_by = table.Column<Guid>(type: "uuid", nullable: true),
                    published_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_pack_versions", x => x.id);
                    table.CheckConstraint("ck_pack_versions_state_version", "(state = 'draft') = (version IS NULL)");
                    table.ForeignKey(
                        name: "fk_pack_versions_users_published_by",
                        column: x => x.published_by,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "packs",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    slug = table.Column<string>(type: "citext", maxLength: 100, nullable: true),
                    title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    project_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_packs", x => x.id);
                    table.ForeignKey(
                        name: "fk_packs_users_created_by",
                        column: x => x.created_by,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "projects",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    slug = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    idea = table.Column<string>(type: "text", nullable: false),
                    kind = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false, defaultValue: "sdlc"),
                    description = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    pack_id = table.Column<Guid>(type: "uuid", nullable: true),
                    current_phase = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    checkpoint = table.Column<int>(type: "integer", nullable: false),
                    current_release_version_id = table.Column<Guid>(type: "uuid", nullable: true),
                    released_version = table.Column<string>(type: "text", nullable: true),
                    development_version = table.Column<string>(type: "text", nullable: true),
                    merge_strategy = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false, defaultValue: "tevrin_merges"),
                    tag_prefix = table.Column<string>(type: "text", nullable: false, defaultValue: "v"),
                    stack_packs = table.Column<string[]>(type: "text[]", nullable: false, defaultValueSql: "'{}'::text[]"),
                    approval_mode = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    compliance_threshold = table.Column<decimal>(type: "numeric(3,2)", precision: 3, scale: 2, nullable: false),
                    max_files_per_step = table.Column<int>(type: "integer", nullable: false),
                    max_review_cycles = table.Column<int>(type: "integer", nullable: false),
                    max_build_fix_attempts = table.Column<int>(type: "integer", nullable: false, defaultValue: 5),
                    review_cycle = table.Column<int>(type: "integer", nullable: false, defaultValue: 0),
                    extra_review_cycles = table.Column<int>(type: "integer", nullable: false, defaultValue: 0),
                    token_budget = table.Column<long>(type: "bigint", nullable: true),
                    tokens_used = table.Column<long>(type: "bigint", nullable: false),
                    execution_paused = table.Column<bool>(type: "boolean", nullable: false),
                    last_rollback_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_projects", x => x.id);
                    table.CheckConstraint("ck_projects_kind_pack_id", "(kind = 'sdlc') = (pack_id IS NULL)");
                    table.ForeignKey(
                        name: "fk_projects_packs_pack_id",
                        column: x => x.pack_id,
                        principalTable: "packs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "pipeline_runs",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    project_id = table.Column<Guid>(type: "uuid", nullable: false),
                    pipeline_id = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    definition_hash = table.Column<string>(type: "character(64)", fixedLength: true, maxLength: 64, nullable: false),
                    subject_id = table.Column<Guid>(type: "uuid", nullable: true),
                    current_stage = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    pack_status = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    checkpoint = table.Column<int>(type: "integer", nullable: false),
                    approval_mode = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    iterations = table.Column<string>(type: "jsonb", nullable: false),
                    pinned_artifacts = table.Column<string>(type: "jsonb", nullable: false, defaultValueSql: "'{}'::jsonb"),
                    revisions = table.Column<int>(type: "integer", nullable: false, defaultValue: 0),
                    outcome = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    started_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    completed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    pack_version_id = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_pipeline_runs", x => x.id);
                    table.ForeignKey(
                        name: "fk_pipeline_runs_pack_versions_pack_version_id",
                        column: x => x.pack_version_id,
                        principalTable: "pack_versions",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "fk_pipeline_runs_pipeline_definitions_definition_hash",
                        column: x => x.definition_hash,
                        principalTable: "pipeline_definitions",
                        principalColumn: "hash",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_pipeline_runs_projects_project_id",
                        column: x => x.project_id,
                        principalTable: "projects",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "pipeline_schedules",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    project_id = table.Column<Guid>(type: "uuid", nullable: false),
                    pipeline_id = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    cron = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    timezone = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    inputs = table.Column<string>(type: "jsonb", nullable: false),
                    paused = table.Column<bool>(type: "boolean", nullable: false),
                    next_fire_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    last_fire_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_pipeline_schedules", x => x.id);
                    table.ForeignKey(
                        name: "fk_pipeline_schedules_projects_project_id",
                        column: x => x.project_id,
                        principalTable: "projects",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_pipeline_schedules_users_created_by",
                        column: x => x.created_by,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "pipeline_webhooks",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    project_id = table.Column<Guid>(type: "uuid", nullable: false),
                    pipeline_id = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    secret = table.Column<string>(type: "text", nullable: false),
                    previous_secret = table.Column<string>(type: "text", nullable: true),
                    previous_secret_expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_pipeline_webhooks", x => x.id);
                    table.ForeignKey(
                        name: "fk_pipeline_webhooks_projects_project_id",
                        column: x => x.project_id,
                        principalTable: "projects",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_pipeline_webhooks_users_created_by",
                        column: x => x.created_by,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "project_git_settings",
                columns: table => new
                {
                    project_id = table.Column<Guid>(type: "uuid", nullable: false),
                    provider = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    repo_url = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    default_branch = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    token_encrypted = table.Column<string>(type: "text", nullable: true),
                    installation_id = table.Column<long>(type: "bigint", nullable: true),
                    repo_id = table.Column<long>(type: "bigint", nullable: true),
                    repo_full_name = table.Column<string>(type: "text", nullable: true),
                    instance_id = table.Column<Guid>(type: "uuid", nullable: true),
                    git_connection_id = table.Column<Guid>(type: "uuid", nullable: true),
                    bound_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    external_repo_id = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    commit_credit_enabled = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_project_git_settings", x => x.project_id);
                    table.CheckConstraint("ck_project_git_settings_git_host_repo", "provider NOT IN ('gitlab', 'bitbucket') OR (instance_id IS NOT NULL AND external_repo_id IS NOT NULL AND repo_full_name IS NOT NULL)");
                    table.CheckConstraint("ck_project_git_settings_github_app_repo", "provider <> 'github_app' OR (installation_id IS NOT NULL AND repo_id IS NOT NULL AND repo_full_name IS NOT NULL)");
                    table.ForeignKey(
                        name: "fk_project_git_settings_git_connections_git_connection_id",
                        column: x => x.git_connection_id,
                        principalTable: "git_connections",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_project_git_settings_git_host_instances_instance_id",
                        column: x => x.instance_id,
                        principalTable: "git_host_instances",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_project_git_settings_projects_project_id",
                        column: x => x.project_id,
                        principalTable: "projects",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_project_git_settings_users_bound_by_user_id",
                        column: x => x.bound_by_user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "project_llm_settings",
                columns: table => new
                {
                    project_id = table.Column<Guid>(type: "uuid", nullable: false),
                    provider = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    default_model = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    models_by_agent = table.Column<string>(type: "jsonb", nullable: false),
                    credential_id = table.Column<Guid>(type: "uuid", nullable: true),
                    bound_by_user_id = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_project_llm_settings", x => x.project_id);
                    table.ForeignKey(
                        name: "fk_project_llm_settings_llm_credentials_credential_id",
                        column: x => x.credential_id,
                        principalTable: "llm_credentials",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_project_llm_settings_projects_project_id",
                        column: x => x.project_id,
                        principalTable: "projects",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_project_llm_settings_users_bound_by_user_id",
                        column: x => x.bound_by_user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "project_members",
                columns: table => new
                {
                    project_id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    role = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_project_members", x => new { x.project_id, x.user_id });
                    table.ForeignKey(
                        name: "fk_project_members_projects_project_id",
                        column: x => x.project_id,
                        principalTable: "projects",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_project_members_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "project_notification_settings",
                columns: table => new
                {
                    project_id = table.Column<Guid>(type: "uuid", nullable: false),
                    channels = table.Column<string>(type: "jsonb", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_project_notification_settings", x => x.project_id);
                    table.ForeignKey(
                        name: "fk_project_notification_settings_projects_project_id",
                        column: x => x.project_id,
                        principalTable: "projects",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "release_versions",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    project_id = table.Column<Guid>(type: "uuid", nullable: false),
                    version = table.Column<string>(type: "text", nullable: false),
                    status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    tag = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    tag_prefix = table.Column<string>(type: "text", nullable: false, defaultValue: "v"),
                    base_tag = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    base_commit_sha = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    merge_commit_sha = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    branch_name = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                    pull_request_url = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    pull_request_number = table.Column<int>(type: "integer", nullable: true),
                    request = table.Column<string>(type: "text", nullable: false),
                    stack_composition = table.Column<string>(type: "jsonb", nullable: true),
                    stack_source = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false, defaultValue: "manual"),
                    catalog_version = table.Column<string>(type: "text", nullable: true),
                    catalog_hash = table.Column<string>(type: "text", nullable: true),
                    preset_id = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    preset_version = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    preset_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    started_by = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    released_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_release_versions", x => x.id);
                    table.ForeignKey(
                        name: "fk_release_versions_projects_project_id",
                        column: x => x.project_id,
                        principalTable: "projects",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_release_versions_users_started_by",
                        column: x => x.started_by,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "stage_executions",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    pipeline_run_id = table.Column<Guid>(type: "uuid", nullable: false),
                    stage_id = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    iteration = table.Column<int>(type: "integer", nullable: false),
                    checkpoint = table.Column<int>(type: "integer", nullable: false),
                    entered_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    exited_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    outcome = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    branch = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    item_index = table.Column<int>(type: "integer", nullable: true),
                    parent_execution_id = table.Column<Guid>(type: "uuid", nullable: true),
                    variant = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    veto_findings = table.Column<string>(type: "jsonb", nullable: true),
                    outcome_notes = table.Column<string>(type: "jsonb", nullable: true),
                    followup = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_stage_executions", x => x.id);
                    table.ForeignKey(
                        name: "fk_stage_executions_pipeline_runs_pipeline_run_id",
                        column: x => x.pipeline_run_id,
                        principalTable: "pipeline_runs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_stage_executions_stage_executions_parent_execution_id",
                        column: x => x.parent_execution_id,
                        principalTable: "stage_executions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "webhook_deliveries",
                columns: table => new
                {
                    delivery_id = table.Column<Guid>(type: "uuid", nullable: false),
                    webhook_id = table.Column<Guid>(type: "uuid", nullable: false),
                    received_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    run_id = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_webhook_deliveries", x => new { x.webhook_id, x.delivery_id });
                    table.ForeignKey(
                        name: "fk_webhook_deliveries_pipeline_runs_run_id",
                        column: x => x.run_id,
                        principalTable: "pipeline_runs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_webhook_deliveries_pipeline_webhooks_webhook_id",
                        column: x => x.webhook_id,
                        principalTable: "pipeline_webhooks",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "releases",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    project_id = table.Column<Guid>(type: "uuid", nullable: false),
                    release_version_id = table.Column<Guid>(type: "uuid", nullable: false),
                    checkpoint = table.Column<int>(type: "integer", nullable: false),
                    tag = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    merge_commit_sha = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    merge_submitted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    pr_url = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    github_release_url = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    attempt = table.Column<int>(type: "integer", nullable: false, defaultValue: 1),
                    error_code = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    error_message = table.Column<string>(type: "text", nullable: true),
                    conflicting_files = table.Column<string[]>(type: "text[]", nullable: false),
                    awaiting_merge_since = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    merge_reasons = table.Column<string>(type: "jsonb", nullable: true),
                    migration_run_id = table.Column<Guid>(type: "uuid", nullable: true),
                    release_notes = table.Column<string>(type: "text", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    completed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_releases", x => x.id);
                    table.ForeignKey(
                        name: "fk_releases_database_migration_runs_migration_run_id",
                        column: x => x.migration_run_id,
                        principalTable: "database_migration_runs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_releases_projects_project_id",
                        column: x => x.project_id,
                        principalTable: "projects",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_releases_release_versions_release_version_id",
                        column: x => x.release_version_id,
                        principalTable: "release_versions",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "rollback_events",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    project_id = table.Column<Guid>(type: "uuid", nullable: false),
                    release_version_id = table.Column<Guid>(type: "uuid", nullable: false),
                    from_checkpoint = table.Column<int>(type: "integer", nullable: false),
                    target_checkpoint = table.Column<int>(type: "integer", nullable: false),
                    restored_phase = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    reason = table.Column<string>(type: "text", nullable: false),
                    invalidated_artifact_ids = table.Column<Guid[]>(type: "uuid[]", nullable: false),
                    reset_step_ids = table.Column<Guid[]>(type: "uuid[]", nullable: false),
                    requeued_step_ids = table.Column<Guid[]>(type: "uuid[]", nullable: false, defaultValueSql: "'{}'::uuid[]"),
                    cancelled_gate_ids = table.Column<Guid[]>(type: "uuid[]", nullable: false, defaultValueSql: "'{}'::uuid[]"),
                    cancelled_job_ids = table.Column<Guid[]>(type: "uuid[]", nullable: false, defaultValueSql: "'{}'::uuid[]"),
                    triggered_by = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_rollback_events", x => x.id);
                    table.ForeignKey(
                        name: "fk_rollback_events_projects_project_id",
                        column: x => x.project_id,
                        principalTable: "projects",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_rollback_events_release_versions_release_version_id",
                        column: x => x.release_version_id,
                        principalTable: "release_versions",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "state_transitions",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    project_id = table.Column<Guid>(type: "uuid", nullable: false),
                    release_version_id = table.Column<Guid>(type: "uuid", nullable: false),
                    pipeline_run_id = table.Column<Guid>(type: "uuid", nullable: true),
                    kind = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    from_phase = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    to_phase = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    actor = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    reason = table.Column<string>(type: "text", nullable: false),
                    checkpoint = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_state_transitions", x => x.id);
                    table.ForeignKey(
                        name: "fk_state_transitions_pipeline_runs_pipeline_run_id",
                        column: x => x.pipeline_run_id,
                        principalTable: "pipeline_runs",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "fk_state_transitions_projects_project_id",
                        column: x => x.project_id,
                        principalTable: "projects",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_state_transitions_release_versions_release_version_id",
                        column: x => x.release_version_id,
                        principalTable: "release_versions",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "tracker_imports",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    project_id = table.Column<Guid>(type: "uuid", nullable: false),
                    release_version_id = table.Column<Guid>(type: "uuid", nullable: false),
                    provider = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    platform_connection_id = table.Column<Guid>(type: "uuid", nullable: true),
                    git_connection_id = table.Column<Guid>(type: "uuid", nullable: true),
                    github_user_id = table.Column<long>(type: "bigint", nullable: true),
                    query = table.Column<string>(type: "jsonb", nullable: false),
                    options = table.Column<string>(type: "jsonb", nullable: false),
                    status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    error_code = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    error_message = table.Column<string>(type: "text", nullable: true),
                    items = table.Column<string>(type: "jsonb", nullable: false, defaultValueSql: "'[]'::jsonb"),
                    item_count = table.Column<int>(type: "integer", nullable: false),
                    rendered_bytes = table.Column<int>(type: "integer", nullable: false),
                    drift = table.Column<string>(type: "jsonb", nullable: true),
                    drift_checked_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    source_artifact_id = table.Column<Guid>(type: "uuid", nullable: true),
                    supersedes_import_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    completed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_tracker_imports", x => x.id);
                    table.ForeignKey(
                        name: "fk_tracker_imports_artifacts_source_artifact_id",
                        column: x => x.source_artifact_id,
                        principalTable: "artifacts",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "fk_tracker_imports_git_connections_git_connection_id",
                        column: x => x.git_connection_id,
                        principalTable: "git_connections",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_tracker_imports_platform_connections_platform_connection_id",
                        column: x => x.platform_connection_id,
                        principalTable: "platform_connections",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_tracker_imports_projects_project_id",
                        column: x => x.project_id,
                        principalTable: "projects",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_tracker_imports_release_versions_release_version_id",
                        column: x => x.release_version_id,
                        principalTable: "release_versions",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "fk_tracker_imports_tracker_imports_supersedes_import_id",
                        column: x => x.supersedes_import_id,
                        principalTable: "tracker_imports",
                        principalColumn: "id");
                });

            migrationBuilder.CreateIndex(
                name: "ix_agent_feedback_agent_run_id",
                table: "agent_feedback",
                column: "agent_run_id");

            migrationBuilder.CreateIndex(
                name: "ix_agent_feedback_created_by",
                table: "agent_feedback",
                column: "created_by");

            migrationBuilder.CreateIndex(
                name: "ix_agent_feedback_project_id_pipeline_id_agent_key_created_at",
                table: "agent_feedback",
                columns: new[] { "project_id", "pipeline_id", "agent_key", "created_at" },
                descending: new[] { false, false, false, true });

            migrationBuilder.CreateIndex(
                name: "ix_agent_feedback_run_id",
                table: "agent_feedback",
                column: "run_id");

            migrationBuilder.CreateIndex(
                name: "ix_agent_runs_created_at_id",
                table: "agent_runs",
                columns: new[] { "created_at", "id" },
                descending: new bool[0]);

            migrationBuilder.CreateIndex(
                name: "ix_agent_runs_credential_id",
                table: "agent_runs",
                column: "credential_id");

            migrationBuilder.CreateIndex(
                name: "ix_agent_runs_pipeline_run_id",
                table: "agent_runs",
                column: "pipeline_run_id");

            migrationBuilder.CreateIndex(
                name: "ix_agent_runs_pipeline_run_id_created_at",
                table: "agent_runs",
                columns: new[] { "pipeline_run_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_agent_runs_project_id_created_at",
                table: "agent_runs",
                columns: new[] { "project_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_agent_runs_project_id_release_version_id",
                table: "agent_runs",
                columns: new[] { "project_id", "release_version_id" });

            migrationBuilder.CreateIndex(
                name: "ix_agent_runs_release_version_id",
                table: "agent_runs",
                column: "release_version_id");

            migrationBuilder.CreateIndex(
                name: "ix_agent_runs_status_created_at",
                table: "agent_runs",
                columns: new[] { "status", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_agent_runs_step_id",
                table: "agent_runs",
                column: "step_id");

            migrationBuilder.CreateIndex(
                name: "ix_api_tokens_token_hash",
                table: "api_tokens",
                column: "token_hash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_api_tokens_user_id",
                table: "api_tokens",
                column: "user_id");

            migrationBuilder.CreateIndex(
                name: "ix_app_pack_access_pack_id",
                table: "app_pack_access",
                column: "pack_id");

            migrationBuilder.CreateIndex(
                name: "ix_app_pack_secrets_pack_id",
                table: "app_pack_secrets",
                column: "pack_id");

            migrationBuilder.CreateIndex(
                name: "ix_app_webhook_deliveries_created_at",
                table: "app_webhook_deliveries",
                column: "created_at");

            migrationBuilder.CreateIndex(
                name: "ix_app_webhook_deliveries_status_next_attempt_at",
                table: "app_webhook_deliveries",
                columns: new[] { "status", "next_attempt_at" });

            migrationBuilder.CreateIndex(
                name: "ix_app_webhook_deliveries_webhook_id_id",
                table: "app_webhook_deliveries",
                columns: new[] { "webhook_id", "id" });

            migrationBuilder.CreateIndex(
                name: "ix_app_webhooks_app_id",
                table: "app_webhooks",
                column: "app_id");

            migrationBuilder.CreateIndex(
                name: "ix_app_workspaces_app_id_pack_id_subject",
                table: "app_workspaces",
                columns: new[] { "app_id", "pack_id", "subject" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_app_workspaces_pack_id",
                table: "app_workspaces",
                column: "pack_id");

            migrationBuilder.CreateIndex(
                name: "ix_app_workspaces_project_id",
                table: "app_workspaces",
                column: "project_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_approval_gates_artifact_id",
                table: "approval_gates",
                column: "artifact_id");

            migrationBuilder.CreateIndex(
                name: "ix_approval_gates_pipeline_run_id",
                table: "approval_gates",
                column: "pipeline_run_id");

            migrationBuilder.CreateIndex(
                name: "ix_approval_gates_pipeline_run_id_created_at",
                table: "approval_gates",
                columns: new[] { "pipeline_run_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_approval_gates_project_id_release_version_id",
                table: "approval_gates",
                columns: new[] { "project_id", "release_version_id" });

            migrationBuilder.CreateIndex(
                name: "ix_approval_gates_project_id_status",
                table: "approval_gates",
                columns: new[] { "project_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_approval_gates_release_version_id",
                table: "approval_gates",
                column: "release_version_id");

            migrationBuilder.CreateIndex(
                name: "ix_approval_gates_reviewer_id",
                table: "approval_gates",
                column: "reviewer_id");

            migrationBuilder.CreateIndex(
                name: "ux_approval_gates_pipeline_run_id_type_pending",
                table: "approval_gates",
                columns: new[] { "pipeline_run_id", "type" },
                unique: true,
                filter: "status = 'pending' AND release_version_id IS NULL");

            migrationBuilder.CreateIndex(
                name: "ux_approval_gates_project_id_type_pending",
                table: "approval_gates",
                columns: new[] { "project_id", "type" },
                unique: true,
                filter: "status = 'pending' AND release_version_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_approval_links_gate_id",
                table: "approval_links",
                column: "gate_id");

            migrationBuilder.CreateIndex(
                name: "ix_approval_links_nonce_hash",
                table: "approval_links",
                column: "nonce_hash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_artifacts_agent_run_id",
                table: "artifacts",
                column: "agent_run_id");

            migrationBuilder.CreateIndex(
                name: "ix_artifacts_approved_by",
                table: "artifacts",
                column: "approved_by");

            migrationBuilder.CreateIndex(
                name: "ix_artifacts_created_by_user_id",
                table: "artifacts",
                column: "created_by_user_id");

            migrationBuilder.CreateIndex(
                name: "ix_artifacts_pipeline_run_id",
                table: "artifacts",
                column: "pipeline_run_id");

            migrationBuilder.CreateIndex(
                name: "ix_artifacts_pipeline_run_id_created_at",
                table: "artifacts",
                columns: new[] { "pipeline_run_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_artifacts_project_id_release_version_id",
                table: "artifacts",
                columns: new[] { "project_id", "release_version_id" });

            migrationBuilder.CreateIndex(
                name: "ix_artifacts_project_id_type_status",
                table: "artifacts",
                columns: new[] { "project_id", "type", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_artifacts_project_id_type_version",
                table: "artifacts",
                columns: new[] { "project_id", "type", "version" },
                unique: true,
                filter: "release_version_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_artifacts_release_version_id",
                table: "artifacts",
                column: "release_version_id");

            migrationBuilder.CreateIndex(
                name: "ux_artifacts_pipeline_run_id_type_version",
                table: "artifacts",
                columns: new[] { "pipeline_run_id", "type", "version", "variant", "item_index" },
                unique: true,
                filter: "release_version_id IS NULL AND scope = 'run'")
                .Annotation("Npgsql:NullsDistinct", false);

            migrationBuilder.CreateIndex(
                name: "ux_artifacts_project_id_type_version_project_scope",
                table: "artifacts",
                columns: new[] { "project_id", "type", "version" },
                unique: true,
                filter: "scope = 'project'");

            migrationBuilder.CreateIndex(
                name: "ix_build_checks_project_id_release_version_id",
                table: "build_checks",
                columns: new[] { "project_id", "release_version_id" });

            migrationBuilder.CreateIndex(
                name: "ix_build_checks_project_id_status",
                table: "build_checks",
                columns: new[] { "project_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_build_checks_release_version_id_review_cycle_attempt",
                table: "build_checks",
                columns: new[] { "release_version_id", "review_cycle", "attempt" },
                unique: true,
                filter: "superseded_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_compliance_reports_agent_run_id",
                table: "compliance_reports",
                column: "agent_run_id");

            migrationBuilder.CreateIndex(
                name: "ix_compliance_reports_optimization_plan_artifact_id",
                table: "compliance_reports",
                column: "optimization_plan_artifact_id");

            migrationBuilder.CreateIndex(
                name: "ix_compliance_reports_project_id_release_version_id",
                table: "compliance_reports",
                columns: new[] { "project_id", "release_version_id" });

            migrationBuilder.CreateIndex(
                name: "ix_compliance_reports_project_id_review_cycle",
                table: "compliance_reports",
                columns: new[] { "project_id", "review_cycle" });

            migrationBuilder.CreateIndex(
                name: "ix_compliance_reports_release_version_id",
                table: "compliance_reports",
                column: "release_version_id");

            migrationBuilder.CreateIndex(
                name: "ix_database_migration_runs_managed_database_id",
                table: "database_migration_runs",
                column: "managed_database_id");

            migrationBuilder.CreateIndex(
                name: "ix_database_migration_runs_project_id_started_at",
                table: "database_migration_runs",
                columns: new[] { "project_id", "started_at" });

            migrationBuilder.CreateIndex(
                name: "ix_database_migration_runs_release_id",
                table: "database_migration_runs",
                column: "release_id");

            migrationBuilder.CreateIndex(
                name: "ix_database_migration_runs_release_version_id",
                table: "database_migration_runs",
                column: "release_version_id");

            migrationBuilder.CreateIndex(
                name: "ix_deployment_env_vars_project_id_key",
                table: "deployment_env_vars",
                columns: new[] { "project_id", "key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_deployment_groups_bound_by_user_id",
                table: "deployment_groups",
                column: "bound_by_user_id");

            migrationBuilder.CreateIndex(
                name: "ix_deployment_groups_connection_id",
                table: "deployment_groups",
                column: "connection_id");

            migrationBuilder.CreateIndex(
                name: "ux_deployment_groups_project_id_provider",
                table: "deployment_groups",
                columns: new[] { "project_id", "provider" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_deployment_targets_bound_by_user_id",
                table: "deployment_targets",
                column: "bound_by_user_id");

            migrationBuilder.CreateIndex(
                name: "ix_deployment_targets_connection_id",
                table: "deployment_targets",
                column: "connection_id");

            migrationBuilder.CreateIndex(
                name: "ix_deployment_targets_group_id",
                table: "deployment_targets",
                column: "group_id");

            migrationBuilder.CreateIndex(
                name: "ux_deployment_targets_project_id_component",
                table: "deployment_targets",
                columns: new[] { "project_id", "component" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_deployments_project_id_created_at",
                table: "deployments",
                columns: new[] { "project_id", "created_at" },
                descending: new[] { false, true });

            migrationBuilder.CreateIndex(
                name: "ix_deployments_project_id_git_sha",
                table: "deployments",
                columns: new[] { "project_id", "git_sha" });

            migrationBuilder.CreateIndex(
                name: "ix_deployments_promoted_from_deployment_id",
                table: "deployments",
                column: "promoted_from_deployment_id");

            migrationBuilder.CreateIndex(
                name: "ix_deployments_release_id",
                table: "deployments",
                column: "release_id");

            migrationBuilder.CreateIndex(
                name: "ix_deployments_release_version_id",
                table: "deployments",
                column: "release_version_id");

            migrationBuilder.CreateIndex(
                name: "ix_deployments_status_active",
                table: "deployments",
                column: "status",
                filter: "status IN ('queued', 'building')");

            migrationBuilder.CreateIndex(
                name: "ix_deployments_target_id",
                table: "deployments",
                column: "target_id");

            migrationBuilder.CreateIndex(
                name: "ix_deployments_triggered_by",
                table: "deployments",
                column: "triggered_by");

            migrationBuilder.CreateIndex(
                name: "ux_deployments_release_id_component_auto_production",
                table: "deployments",
                columns: new[] { "release_id", "component" },
                unique: true,
                filter: "environment = 'production' AND trigger = 'auto'");

            migrationBuilder.CreateIndex(
                name: "ix_developer_apps_client_id",
                table: "developer_apps",
                column: "client_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_developer_apps_llm_credential_id",
                table: "developer_apps",
                column: "llm_credential_id");

            migrationBuilder.CreateIndex(
                name: "ix_developer_apps_owner_user_id_name",
                table: "developer_apps",
                columns: new[] { "owner_user_id", "name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_email_verification_links_token_hash",
                table: "email_verification_links",
                column: "token_hash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_email_verification_links_user_id",
                table: "email_verification_links",
                column: "user_id");

            migrationBuilder.CreateIndex(
                name: "ix_engine_project_moves_engine_project_id",
                table: "engine_project_moves",
                column: "engine_project_id");

            migrationBuilder.CreateIndex(
                name: "ix_engine_project_moves_pack_id",
                table: "engine_project_moves",
                column: "pack_id");

            migrationBuilder.CreateIndex(
                name: "ix_events_created_at_id",
                table: "events",
                columns: new[] { "created_at", "id" },
                descending: new bool[0]);

            migrationBuilder.CreateIndex(
                name: "ix_events_project_id_created_at",
                table: "events",
                columns: new[] { "project_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_events_type",
                table: "events",
                column: "type");

            migrationBuilder.CreateIndex(
                name: "ix_execution_step_attempts_agent_run_id",
                table: "execution_step_attempts",
                column: "agent_run_id");

            migrationBuilder.CreateIndex(
                name: "ix_execution_step_attempts_step_id_attempt",
                table: "execution_step_attempts",
                columns: new[] { "step_id", "attempt" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_execution_steps_build_check_id",
                table: "execution_steps",
                column: "build_check_id");

            migrationBuilder.CreateIndex(
                name: "ix_execution_steps_plan_artifact_id_step_number",
                table: "execution_steps",
                columns: new[] { "plan_artifact_id", "step_number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_execution_steps_project_id_release_version_id",
                table: "execution_steps",
                columns: new[] { "project_id", "release_version_id" });

            migrationBuilder.CreateIndex(
                name: "ix_execution_steps_project_id_status",
                table: "execution_steps",
                columns: new[] { "project_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_execution_steps_release_version_id",
                table: "execution_steps",
                column: "release_version_id");

            migrationBuilder.CreateIndex(
                name: "ix_git_connections_instance_id",
                table: "git_connections",
                column: "instance_id");

            migrationBuilder.CreateIndex(
                name: "ux_git_connections_user_provider_instance_external_user",
                table: "git_connections",
                columns: new[] { "user_id", "provider", "instance_id", "external_user_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_git_host_instances_created_by_user_id",
                table: "git_host_instances",
                column: "created_by_user_id");

            migrationBuilder.CreateIndex(
                name: "ux_git_host_instances_kind_base_url",
                table: "git_host_instances",
                columns: new[] { "kind", "base_url" },
                unique: true)
                .Annotation("Npgsql:NullsDistinct", false);

            migrationBuilder.CreateIndex(
                name: "ux_github_apps_singleton",
                table: "github_apps",
                column: "singleton",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_github_connections_github_user_id",
                table: "github_connections",
                column: "github_user_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_idempotency_keys_created_at",
                table: "idempotency_keys",
                column: "created_at");

            migrationBuilder.CreateIndex(
                name: "ix_idempotency_keys_run_id",
                table: "idempotency_keys",
                column: "run_id");

            migrationBuilder.CreateIndex(
                name: "ix_initial_access_tokens_token_hash",
                table: "initial_access_tokens",
                column: "token_hash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_initial_access_tokens_user_id_expires_at",
                table: "initial_access_tokens",
                columns: new[] { "user_id", "expires_at" });

            migrationBuilder.CreateIndex(
                name: "ix_jobs_project_id",
                table: "jobs",
                column: "project_id");

            migrationBuilder.CreateIndex(
                name: "ix_jobs_status_run_after",
                table: "jobs",
                columns: new[] { "status", "run_after" });

            migrationBuilder.CreateIndex(
                name: "ux_jobs_project_id_active_execution",
                table: "jobs",
                column: "project_id",
                unique: true,
                filter: "type = 'execution' AND status IN ('queued', 'running')");

            migrationBuilder.CreateIndex(
                name: "ix_llm_credentials_user_id",
                table: "llm_credentials",
                column: "user_id");

            migrationBuilder.CreateIndex(
                name: "ix_managed_databases_connection_id",
                table: "managed_databases",
                column: "connection_id");

            migrationBuilder.CreateIndex(
                name: "ix_managed_databases_group_id",
                table: "managed_databases",
                column: "group_id");

            migrationBuilder.CreateIndex(
                name: "ux_managed_databases_project_id_environment",
                table: "managed_databases",
                columns: new[] { "project_id", "environment" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_notification_deliveries_notification_key_channel",
                table: "notification_deliveries",
                columns: new[] { "notification_key", "channel" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_notification_deliveries_project_id",
                table: "notification_deliveries",
                column: "project_id");

            migrationBuilder.CreateIndex(
                name: "ix_notification_deliveries_status_next_attempt_at",
                table: "notification_deliveries",
                columns: new[] { "status", "next_attempt_at" });

            migrationBuilder.CreateIndex(
                name: "ix_notifications_project_id",
                table: "notifications",
                column: "project_id");

            migrationBuilder.CreateIndex(
                name: "ix_notifications_user_id_created_at_id",
                table: "notifications",
                columns: new[] { "user_id", "created_at", "id" },
                descending: new[] { false, true, true });

            migrationBuilder.CreateIndex(
                name: "ix_notifications_user_id_read_at",
                table: "notifications",
                columns: new[] { "user_id", "read_at" });

            migrationBuilder.CreateIndex(
                name: "ux_notifications_user_id_notification_key",
                table: "notifications",
                columns: new[] { "user_id", "notification_key" },
                unique: true,
                filter: "notification_key IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_openiddict_applications_client_id",
                table: "openiddict_applications",
                column: "client_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_openiddict_authorizations_application_id_status_subject_type",
                table: "openiddict_authorizations",
                columns: new[] { "application_id", "status", "subject", "type" });

            migrationBuilder.CreateIndex(
                name: "ix_openiddict_scopes_name",
                table: "openiddict_scopes",
                column: "name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_openiddict_tokens_application_id_status_subject_type",
                table: "openiddict_tokens",
                columns: new[] { "application_id", "status", "subject", "type" });

            migrationBuilder.CreateIndex(
                name: "ix_openiddict_tokens_authorization_id",
                table: "openiddict_tokens",
                column: "authorization_id");

            migrationBuilder.CreateIndex(
                name: "ix_openiddict_tokens_reference_id",
                table: "openiddict_tokens",
                column: "reference_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_outcome_scores_agent_run_id_metric",
                table: "outcome_scores",
                columns: new[] { "agent_run_id", "metric" });

            migrationBuilder.CreateIndex(
                name: "ix_outcome_scores_artifact_id",
                table: "outcome_scores",
                column: "artifact_id");

            migrationBuilder.CreateIndex(
                name: "ix_outcome_scores_created_by",
                table: "outcome_scores",
                column: "created_by");

            migrationBuilder.CreateIndex(
                name: "ix_outcome_scores_pipeline_run_id",
                table: "outcome_scores",
                column: "pipeline_run_id");

            migrationBuilder.CreateIndex(
                name: "ix_outcome_scores_pipeline_run_id_observed_at",
                table: "outcome_scores",
                columns: new[] { "pipeline_run_id", "observed_at" });

            migrationBuilder.CreateIndex(
                name: "ix_pack_agents_pack_id_key",
                table: "pack_agents",
                columns: new[] { "pack_id", "key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_pack_artifact_templates_pack_id_key",
                table: "pack_artifact_templates",
                columns: new[] { "pack_id", "key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_pack_flows_pack_id_key",
                table: "pack_flows",
                columns: new[] { "pack_id", "key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_pack_invites_added_by",
                table: "pack_invites",
                column: "added_by");

            migrationBuilder.CreateIndex(
                name: "ix_pack_pipelines_pack_id_key",
                table: "pack_pipelines",
                columns: new[] { "pack_id", "key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_pack_rules_pack_id_key",
                table: "pack_rules",
                columns: new[] { "pack_id", "key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_pack_secrets_pack_id_name",
                table: "pack_secrets",
                columns: new[] { "pack_id", "name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_pack_secrets_updated_by",
                table: "pack_secrets",
                column: "updated_by");

            migrationBuilder.CreateIndex(
                name: "ix_pack_tools_pack_id_key",
                table: "pack_tools",
                columns: new[] { "pack_id", "key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_pack_versions_pack_id_created_at",
                table: "pack_versions",
                columns: new[] { "pack_id", "created_at" },
                descending: new[] { false, true });

            migrationBuilder.CreateIndex(
                name: "ix_pack_versions_published_by",
                table: "pack_versions",
                column: "published_by");

            migrationBuilder.CreateIndex(
                name: "ux_pack_versions_pack_id_content_hash_draft",
                table: "pack_versions",
                columns: new[] { "pack_id", "content_hash" },
                unique: true,
                filter: "state = 'draft'");

            migrationBuilder.CreateIndex(
                name: "ux_pack_versions_pack_id_version",
                table: "pack_versions",
                columns: new[] { "pack_id", "version" },
                unique: true,
                filter: "version IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_packs_created_by",
                table: "packs",
                column: "created_by");

            migrationBuilder.CreateIndex(
                name: "ix_packs_project_id",
                table: "packs",
                column: "project_id",
                unique: true,
                filter: "project_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_packs_slug",
                table: "packs",
                column: "slug",
                unique: true,
                filter: "slug IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_pipeline_runs_definition_hash",
                table: "pipeline_runs",
                column: "definition_hash");

            migrationBuilder.CreateIndex(
                name: "ix_pipeline_runs_pack_version_id",
                table: "pipeline_runs",
                column: "pack_version_id");

            migrationBuilder.CreateIndex(
                name: "ix_pipeline_runs_project_id",
                table: "pipeline_runs",
                column: "project_id");

            migrationBuilder.CreateIndex(
                name: "ux_pipeline_runs_pipeline_id_subject_id",
                table: "pipeline_runs",
                columns: new[] { "pipeline_id", "subject_id" },
                unique: true,
                filter: "subject_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ux_pipeline_runs_project_id_pipeline_id_open",
                table: "pipeline_runs",
                columns: new[] { "project_id", "pipeline_id" },
                unique: true,
                filter: "status NOT IN ('completed', 'failed', 'cancelled') AND subject_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_pipeline_schedules_created_by",
                table: "pipeline_schedules",
                column: "created_by");

            migrationBuilder.CreateIndex(
                name: "ix_pipeline_schedules_next_fire_at",
                table: "pipeline_schedules",
                column: "next_fire_at",
                filter: "NOT paused");

            migrationBuilder.CreateIndex(
                name: "ix_pipeline_schedules_project_id",
                table: "pipeline_schedules",
                column: "project_id");

            migrationBuilder.CreateIndex(
                name: "ix_pipeline_webhooks_created_by",
                table: "pipeline_webhooks",
                column: "created_by");

            migrationBuilder.CreateIndex(
                name: "ix_pipeline_webhooks_project_id",
                table: "pipeline_webhooks",
                column: "project_id");

            migrationBuilder.CreateIndex(
                name: "ix_platform_connections_user_id_provider",
                table: "platform_connections",
                columns: new[] { "user_id", "provider" });

            migrationBuilder.CreateIndex(
                name: "ix_project_git_settings_bound_by_user_id",
                table: "project_git_settings",
                column: "bound_by_user_id");

            migrationBuilder.CreateIndex(
                name: "ix_project_git_settings_git_connection_id",
                table: "project_git_settings",
                column: "git_connection_id");

            migrationBuilder.CreateIndex(
                name: "ix_project_git_settings_installation_id",
                table: "project_git_settings",
                column: "installation_id");

            migrationBuilder.CreateIndex(
                name: "ix_project_git_settings_instance_id",
                table: "project_git_settings",
                column: "instance_id");

            migrationBuilder.CreateIndex(
                name: "ix_project_llm_settings_bound_by_user_id",
                table: "project_llm_settings",
                column: "bound_by_user_id");

            migrationBuilder.CreateIndex(
                name: "ix_project_llm_settings_credential_id",
                table: "project_llm_settings",
                column: "credential_id");

            migrationBuilder.CreateIndex(
                name: "ix_project_members_user_id",
                table: "project_members",
                column: "user_id");

            migrationBuilder.CreateIndex(
                name: "ix_projects_current_release_version_id",
                table: "projects",
                column: "current_release_version_id");

            migrationBuilder.CreateIndex(
                name: "ix_projects_kind",
                table: "projects",
                column: "kind");

            migrationBuilder.CreateIndex(
                name: "ix_projects_pack_id",
                table: "projects",
                column: "pack_id");

            migrationBuilder.CreateIndex(
                name: "ix_projects_stack_packs",
                table: "projects",
                column: "stack_packs")
                .Annotation("Npgsql:IndexMethod", "gin");

            migrationBuilder.CreateIndex(
                name: "ix_projects_status_current_phase",
                table: "projects",
                columns: new[] { "status", "current_phase" });

            migrationBuilder.CreateIndex(
                name: "ix_release_versions_project_id_version",
                table: "release_versions",
                columns: new[] { "project_id", "version" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_release_versions_started_by",
                table: "release_versions",
                column: "started_by");

            migrationBuilder.CreateIndex(
                name: "ux_release_versions_project_id_open",
                table: "release_versions",
                column: "project_id",
                unique: true,
                filter: "status IN ('in_development', 'awaiting_merge')");

            migrationBuilder.CreateIndex(
                name: "ix_releases_migration_run_id",
                table: "releases",
                column: "migration_run_id");

            migrationBuilder.CreateIndex(
                name: "ix_releases_project_id_release_version_id",
                table: "releases",
                columns: new[] { "project_id", "release_version_id" });

            migrationBuilder.CreateIndex(
                name: "ux_releases_release_version_id_checkpoint_attempt",
                table: "releases",
                columns: new[] { "release_version_id", "checkpoint", "attempt" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_role_claims_role_id",
                table: "role_claims",
                column: "role_id");

            migrationBuilder.CreateIndex(
                name: "ix_roles_normalized_name",
                table: "roles",
                column: "normalized_name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_rollback_events_project_id_created_at",
                table: "rollback_events",
                columns: new[] { "project_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_rollback_events_project_id_release_version_id",
                table: "rollback_events",
                columns: new[] { "project_id", "release_version_id" });

            migrationBuilder.CreateIndex(
                name: "ix_rollback_events_release_version_id",
                table: "rollback_events",
                column: "release_version_id");

            migrationBuilder.CreateIndex(
                name: "ix_sign_in_tickets_created_at",
                table: "sign_in_tickets",
                column: "created_at");

            migrationBuilder.CreateIndex(
                name: "ix_sign_in_tickets_token_hash",
                table: "sign_in_tickets",
                column: "token_hash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_sign_in_tickets_user_id",
                table: "sign_in_tickets",
                column: "user_id");

            migrationBuilder.CreateIndex(
                name: "ix_stage_executions_pipeline_run_id_entered_at",
                table: "stage_executions",
                columns: new[] { "pipeline_run_id", "entered_at" });

            migrationBuilder.CreateIndex(
                name: "ix_stage_executions_pipeline_run_id_stage_id_branch_item_index",
                table: "stage_executions",
                columns: new[] { "pipeline_run_id", "stage_id", "branch", "item_index" });

            migrationBuilder.CreateIndex(
                name: "ux_stage_executions_parent_execution_id_item_index",
                table: "stage_executions",
                columns: new[] { "parent_execution_id", "item_index" },
                unique: true,
                filter: "parent_execution_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_state_transitions_pipeline_run_id",
                table: "state_transitions",
                column: "pipeline_run_id");

            migrationBuilder.CreateIndex(
                name: "ix_state_transitions_pipeline_run_id_created_at",
                table: "state_transitions",
                columns: new[] { "pipeline_run_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_state_transitions_project_id_created_at",
                table: "state_transitions",
                columns: new[] { "project_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_state_transitions_project_id_release_version_id",
                table: "state_transitions",
                columns: new[] { "project_id", "release_version_id" });

            migrationBuilder.CreateIndex(
                name: "ix_state_transitions_release_version_id",
                table: "state_transitions",
                column: "release_version_id");

            migrationBuilder.CreateIndex(
                name: "ix_tracker_imports_git_connection_id",
                table: "tracker_imports",
                column: "git_connection_id");

            migrationBuilder.CreateIndex(
                name: "ix_tracker_imports_platform_connection_id",
                table: "tracker_imports",
                column: "platform_connection_id");

            migrationBuilder.CreateIndex(
                name: "ix_tracker_imports_project_id",
                table: "tracker_imports",
                column: "project_id");

            migrationBuilder.CreateIndex(
                name: "ix_tracker_imports_release_version_id_status",
                table: "tracker_imports",
                columns: new[] { "release_version_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_tracker_imports_source_artifact_id",
                table: "tracker_imports",
                column: "source_artifact_id");

            migrationBuilder.CreateIndex(
                name: "ux_tracker_imports_supersedes_import_id",
                table: "tracker_imports",
                column: "supersedes_import_id",
                unique: true,
                filter: "supersedes_import_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_user_claims_user_id",
                table: "user_claims",
                column: "user_id");

            migrationBuilder.CreateIndex(
                name: "ix_user_external_logins_instance_id",
                table: "user_external_logins",
                column: "instance_id");

            migrationBuilder.CreateIndex(
                name: "ix_user_external_logins_user_id",
                table: "user_external_logins",
                column: "user_id");

            migrationBuilder.CreateIndex(
                name: "ux_user_external_logins_provider_instance_external_user",
                table: "user_external_logins",
                columns: new[] { "provider", "instance_id", "external_user_id" },
                unique: true)
                .Annotation("Npgsql:NullsDistinct", false);

            migrationBuilder.CreateIndex(
                name: "ix_user_logins_user_id",
                table: "user_logins",
                column: "user_id");

            migrationBuilder.CreateIndex(
                name: "ix_user_roles_role_id",
                table: "user_roles",
                column: "role_id");

            migrationBuilder.CreateIndex(
                name: "ix_users_email",
                table: "users",
                column: "email",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_users_github_id",
                table: "users",
                column: "github_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_users_normalized_email",
                table: "users",
                column: "normalized_email");

            migrationBuilder.CreateIndex(
                name: "ix_users_normalized_user_name",
                table: "users",
                column: "normalized_user_name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_webhook_deliveries_received_at",
                table: "webhook_deliveries",
                column: "received_at");

            migrationBuilder.CreateIndex(
                name: "ix_webhook_deliveries_run_id",
                table: "webhook_deliveries",
                column: "run_id");

            migrationBuilder.AddForeignKey(
                name: "fk_agent_feedback_agent_runs_agent_run_id",
                table: "agent_feedback",
                column: "agent_run_id",
                principalTable: "agent_runs",
                principalColumn: "id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "fk_agent_feedback_pipeline_runs_run_id",
                table: "agent_feedback",
                column: "run_id",
                principalTable: "pipeline_runs",
                principalColumn: "id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "fk_agent_feedback_projects_project_id",
                table: "agent_feedback",
                column: "project_id",
                principalTable: "projects",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_agent_runs_execution_steps_step_id",
                table: "agent_runs",
                column: "step_id",
                principalTable: "execution_steps",
                principalColumn: "id");

            migrationBuilder.AddForeignKey(
                name: "fk_agent_runs_pipeline_runs_pipeline_run_id",
                table: "agent_runs",
                column: "pipeline_run_id",
                principalTable: "pipeline_runs",
                principalColumn: "id");

            migrationBuilder.AddForeignKey(
                name: "fk_agent_runs_projects_project_id",
                table: "agent_runs",
                column: "project_id",
                principalTable: "projects",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_agent_runs_release_versions_release_version_id",
                table: "agent_runs",
                column: "release_version_id",
                principalTable: "release_versions",
                principalColumn: "id");

            migrationBuilder.AddForeignKey(
                name: "fk_app_pack_access_packs_pack_id",
                table: "app_pack_access",
                column: "pack_id",
                principalTable: "packs",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_app_pack_secrets_packs_pack_id",
                table: "app_pack_secrets",
                column: "pack_id",
                principalTable: "packs",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_app_workspaces_packs_pack_id",
                table: "app_workspaces",
                column: "pack_id",
                principalTable: "packs",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_app_workspaces_projects_project_id",
                table: "app_workspaces",
                column: "project_id",
                principalTable: "projects",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_approval_gates_artifacts_artifact_id",
                table: "approval_gates",
                column: "artifact_id",
                principalTable: "artifacts",
                principalColumn: "id");

            migrationBuilder.AddForeignKey(
                name: "fk_approval_gates_pipeline_runs_pipeline_run_id",
                table: "approval_gates",
                column: "pipeline_run_id",
                principalTable: "pipeline_runs",
                principalColumn: "id");

            migrationBuilder.AddForeignKey(
                name: "fk_approval_gates_projects_project_id",
                table: "approval_gates",
                column: "project_id",
                principalTable: "projects",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_approval_gates_release_versions_release_version_id",
                table: "approval_gates",
                column: "release_version_id",
                principalTable: "release_versions",
                principalColumn: "id");

            migrationBuilder.AddForeignKey(
                name: "fk_artifacts_pipeline_runs_pipeline_run_id",
                table: "artifacts",
                column: "pipeline_run_id",
                principalTable: "pipeline_runs",
                principalColumn: "id");

            migrationBuilder.AddForeignKey(
                name: "fk_artifacts_projects_project_id",
                table: "artifacts",
                column: "project_id",
                principalTable: "projects",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_artifacts_release_versions_release_version_id",
                table: "artifacts",
                column: "release_version_id",
                principalTable: "release_versions",
                principalColumn: "id");

            migrationBuilder.AddForeignKey(
                name: "fk_build_checks_projects_project_id",
                table: "build_checks",
                column: "project_id",
                principalTable: "projects",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_build_checks_release_versions_release_version_id",
                table: "build_checks",
                column: "release_version_id",
                principalTable: "release_versions",
                principalColumn: "id");

            migrationBuilder.AddForeignKey(
                name: "fk_compliance_reports_projects_project_id",
                table: "compliance_reports",
                column: "project_id",
                principalTable: "projects",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_compliance_reports_release_versions_release_version_id",
                table: "compliance_reports",
                column: "release_version_id",
                principalTable: "release_versions",
                principalColumn: "id");

            migrationBuilder.AddForeignKey(
                name: "fk_database_migration_runs_managed_databases_managed_database_",
                table: "database_migration_runs",
                column: "managed_database_id",
                principalTable: "managed_databases",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_database_migration_runs_projects_project_id",
                table: "database_migration_runs",
                column: "project_id",
                principalTable: "projects",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_database_migration_runs_release_versions_release_version_id",
                table: "database_migration_runs",
                column: "release_version_id",
                principalTable: "release_versions",
                principalColumn: "id");

            migrationBuilder.AddForeignKey(
                name: "fk_database_migration_runs_releases_release_id",
                table: "database_migration_runs",
                column: "release_id",
                principalTable: "releases",
                principalColumn: "id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "fk_deployment_env_vars_projects_project_id",
                table: "deployment_env_vars",
                column: "project_id",
                principalTable: "projects",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_deployment_groups_projects_project_id",
                table: "deployment_groups",
                column: "project_id",
                principalTable: "projects",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_deployment_targets_projects_project_id",
                table: "deployment_targets",
                column: "project_id",
                principalTable: "projects",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_deployments_projects_project_id",
                table: "deployments",
                column: "project_id",
                principalTable: "projects",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_deployments_release_versions_release_version_id",
                table: "deployments",
                column: "release_version_id",
                principalTable: "release_versions",
                principalColumn: "id");

            migrationBuilder.AddForeignKey(
                name: "fk_deployments_releases_release_id",
                table: "deployments",
                column: "release_id",
                principalTable: "releases",
                principalColumn: "id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "fk_engine_project_moves_packs_pack_id",
                table: "engine_project_moves",
                column: "pack_id",
                principalTable: "packs",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_engine_project_moves_projects_engine_project_id",
                table: "engine_project_moves",
                column: "engine_project_id",
                principalTable: "projects",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_engine_project_moves_projects_source_project_id",
                table: "engine_project_moves",
                column: "source_project_id",
                principalTable: "projects",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_events_projects_project_id",
                table: "events",
                column: "project_id",
                principalTable: "projects",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_execution_step_attempts_execution_steps_step_id",
                table: "execution_step_attempts",
                column: "step_id",
                principalTable: "execution_steps",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_execution_steps_projects_project_id",
                table: "execution_steps",
                column: "project_id",
                principalTable: "projects",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_execution_steps_release_versions_release_version_id",
                table: "execution_steps",
                column: "release_version_id",
                principalTable: "release_versions",
                principalColumn: "id");

            migrationBuilder.AddForeignKey(
                name: "fk_idempotency_keys_pipeline_runs_run_id",
                table: "idempotency_keys",
                column: "run_id",
                principalTable: "pipeline_runs",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_jobs_projects_project_id",
                table: "jobs",
                column: "project_id",
                principalTable: "projects",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_managed_databases_projects_project_id",
                table: "managed_databases",
                column: "project_id",
                principalTable: "projects",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_notification_deliveries_projects_project_id",
                table: "notification_deliveries",
                column: "project_id",
                principalTable: "projects",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_notifications_projects_project_id",
                table: "notifications",
                column: "project_id",
                principalTable: "projects",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_outcome_scores_pipeline_runs_pipeline_run_id",
                table: "outcome_scores",
                column: "pipeline_run_id",
                principalTable: "pipeline_runs",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_pack_agents_packs_pack_id",
                table: "pack_agents",
                column: "pack_id",
                principalTable: "packs",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_pack_artifact_templates_packs_pack_id",
                table: "pack_artifact_templates",
                column: "pack_id",
                principalTable: "packs",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_pack_flows_packs_pack_id",
                table: "pack_flows",
                column: "pack_id",
                principalTable: "packs",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_pack_invite_notices_packs_pack_id",
                table: "pack_invite_notices",
                column: "pack_id",
                principalTable: "packs",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_pack_invites_packs_pack_id",
                table: "pack_invites",
                column: "pack_id",
                principalTable: "packs",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_pack_listings_packs_pack_id",
                table: "pack_listings",
                column: "pack_id",
                principalTable: "packs",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_pack_pipelines_packs_pack_id",
                table: "pack_pipelines",
                column: "pack_id",
                principalTable: "packs",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_pack_rules_packs_pack_id",
                table: "pack_rules",
                column: "pack_id",
                principalTable: "packs",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_pack_secrets_packs_pack_id",
                table: "pack_secrets",
                column: "pack_id",
                principalTable: "packs",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_pack_tools_packs_pack_id",
                table: "pack_tools",
                column: "pack_id",
                principalTable: "packs",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_pack_versions_packs_pack_id",
                table: "pack_versions",
                column: "pack_id",
                principalTable: "packs",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_packs_projects_project_id",
                table: "packs",
                column: "project_id",
                principalTable: "projects",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.Sql(PortedSql);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Not in the model, so EF doesn't drop it: it would block dropping release_versions below.
            migrationBuilder.Sql(
                "ALTER TABLE projects DROP CONSTRAINT IF EXISTS fk_projects_release_versions_current_release_version_id;");

            migrationBuilder.DropForeignKey(
                name: "fk_artifacts_agent_runs_agent_run_id",
                table: "artifacts");

            migrationBuilder.DropForeignKey(
                name: "fk_database_migration_runs_projects_project_id",
                table: "database_migration_runs");

            migrationBuilder.DropForeignKey(
                name: "fk_deployment_groups_projects_project_id",
                table: "deployment_groups");

            migrationBuilder.DropForeignKey(
                name: "fk_managed_databases_projects_project_id",
                table: "managed_databases");

            migrationBuilder.DropForeignKey(
                name: "fk_packs_projects_project_id",
                table: "packs");

            migrationBuilder.DropForeignKey(
                name: "fk_release_versions_projects_project_id",
                table: "release_versions");

            migrationBuilder.DropForeignKey(
                name: "fk_releases_projects_project_id",
                table: "releases");

            migrationBuilder.DropForeignKey(
                name: "fk_deployment_groups_users_bound_by_user_id",
                table: "deployment_groups");

            migrationBuilder.DropForeignKey(
                name: "fk_platform_connections_users_user_id",
                table: "platform_connections");

            migrationBuilder.DropForeignKey(
                name: "fk_release_versions_users_started_by",
                table: "release_versions");

            migrationBuilder.DropForeignKey(
                name: "fk_database_migration_runs_release_versions_release_version_id",
                table: "database_migration_runs");

            migrationBuilder.DropForeignKey(
                name: "fk_releases_release_versions_release_version_id",
                table: "releases");

            migrationBuilder.DropForeignKey(
                name: "fk_database_migration_runs_managed_databases_managed_database_",
                table: "database_migration_runs");

            migrationBuilder.DropForeignKey(
                name: "fk_database_migration_runs_releases_release_id",
                table: "database_migration_runs");

            migrationBuilder.DropTable(
                name: "agent_feedback");

            migrationBuilder.DropTable(
                name: "api_tokens");

            migrationBuilder.DropTable(
                name: "app_pack_access");

            migrationBuilder.DropTable(
                name: "app_pack_secrets");

            migrationBuilder.DropTable(
                name: "app_webhook_deliveries");

            migrationBuilder.DropTable(
                name: "app_workspaces");

            migrationBuilder.DropTable(
                name: "approval_links");

            migrationBuilder.DropTable(
                name: "auth_data_protection_keys");

            migrationBuilder.DropTable(
                name: "compliance_reports");

            migrationBuilder.DropTable(
                name: "deployment_env_vars");

            migrationBuilder.DropTable(
                name: "deployments");

            migrationBuilder.DropTable(
                name: "email_verification_links");

            migrationBuilder.DropTable(
                name: "engine_project_moves");

            migrationBuilder.DropTable(
                name: "events");

            migrationBuilder.DropTable(
                name: "execution_step_attempts");

            migrationBuilder.DropTable(
                name: "github_apps");

            migrationBuilder.DropTable(
                name: "github_connections");

            migrationBuilder.DropTable(
                name: "idempotency_keys");

            migrationBuilder.DropTable(
                name: "initial_access_tokens");

            migrationBuilder.DropTable(
                name: "jobs");

            migrationBuilder.DropTable(
                name: "notification_deliveries");

            migrationBuilder.DropTable(
                name: "notifications");

            migrationBuilder.DropTable(
                name: "openiddict_scopes");

            migrationBuilder.DropTable(
                name: "openiddict_tokens");

            migrationBuilder.DropTable(
                name: "outcome_scores");

            migrationBuilder.DropTable(
                name: "pack_agents");

            migrationBuilder.DropTable(
                name: "pack_artifact_templates");

            migrationBuilder.DropTable(
                name: "pack_flows");

            migrationBuilder.DropTable(
                name: "pack_invite_notices");

            migrationBuilder.DropTable(
                name: "pack_invites");

            migrationBuilder.DropTable(
                name: "pack_listings");

            migrationBuilder.DropTable(
                name: "pack_pipelines");

            migrationBuilder.DropTable(
                name: "pack_rules");

            migrationBuilder.DropTable(
                name: "pack_secrets");

            migrationBuilder.DropTable(
                name: "pack_tools");

            migrationBuilder.DropTable(
                name: "pipeline_schedules");

            migrationBuilder.DropTable(
                name: "project_git_settings");

            migrationBuilder.DropTable(
                name: "project_llm_settings");

            migrationBuilder.DropTable(
                name: "project_members");

            migrationBuilder.DropTable(
                name: "project_notification_settings");

            migrationBuilder.DropTable(
                name: "role_claims");

            migrationBuilder.DropTable(
                name: "rollback_events");

            migrationBuilder.DropTable(
                name: "sign_in_providers");

            migrationBuilder.DropTable(
                name: "sign_in_tickets");

            migrationBuilder.DropTable(
                name: "stage_executions");

            migrationBuilder.DropTable(
                name: "state_transitions");

            migrationBuilder.DropTable(
                name: "tracker_imports");

            migrationBuilder.DropTable(
                name: "user_claims");

            migrationBuilder.DropTable(
                name: "user_external_logins");

            migrationBuilder.DropTable(
                name: "user_logins");

            migrationBuilder.DropTable(
                name: "user_notification_preferences");

            migrationBuilder.DropTable(
                name: "user_roles");

            migrationBuilder.DropTable(
                name: "user_tokens");

            migrationBuilder.DropTable(
                name: "webhook_deliveries");

            migrationBuilder.DropTable(
                name: "app_webhooks");

            migrationBuilder.DropTable(
                name: "approval_gates");

            migrationBuilder.DropTable(
                name: "deployment_targets");

            migrationBuilder.DropTable(
                name: "openiddict_authorizations");

            migrationBuilder.DropTable(
                name: "git_connections");

            migrationBuilder.DropTable(
                name: "roles");

            migrationBuilder.DropTable(
                name: "pipeline_webhooks");

            migrationBuilder.DropTable(
                name: "developer_apps");

            migrationBuilder.DropTable(
                name: "openiddict_applications");

            migrationBuilder.DropTable(
                name: "git_host_instances");

            migrationBuilder.DropTable(
                name: "agent_runs");

            migrationBuilder.DropTable(
                name: "execution_steps");

            migrationBuilder.DropTable(
                name: "llm_credentials");

            migrationBuilder.DropTable(
                name: "artifacts");

            migrationBuilder.DropTable(
                name: "build_checks");

            migrationBuilder.DropTable(
                name: "pipeline_runs");

            migrationBuilder.DropTable(
                name: "pack_versions");

            migrationBuilder.DropTable(
                name: "pipeline_definitions");

            migrationBuilder.DropTable(
                name: "projects");

            migrationBuilder.DropTable(
                name: "packs");

            migrationBuilder.DropTable(
                name: "users");

            migrationBuilder.DropTable(
                name: "release_versions");

            migrationBuilder.DropTable(
                name: "managed_databases");

            migrationBuilder.DropTable(
                name: "deployment_groups");

            migrationBuilder.DropTable(
                name: "platform_connections");

            migrationBuilder.DropTable(
                name: "releases");

            migrationBuilder.DropTable(
                name: "database_migration_runs");
        }
    }
}
