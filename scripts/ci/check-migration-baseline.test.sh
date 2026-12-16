#!/usr/bin/env bash
# FR-578: tests for the normalising and comparing of scripts/ci/check-migration-baseline.sh, on pg_dump-shaped fixtures
# (no database). Usage: bash scripts/ci/check-migration-baseline.test.sh (from the repo root; CI runs it in the `scripts` job).
set -euo pipefail

script="$(cd "$(dirname "$0")" && pwd)/check-migration-baseline.sh"
work="$(mktemp -d)"
trap 'rm -rf -- "$work"' EXIT
failures=0

pass() { echo "ok   $1"; }
fail() { echo "FAIL $1" >&2; failures=$((failures + 1)); }

# The 1.0.0 database: columns in the order the migrations added them, pg_dump 18 noise, and a renamed NOT NULL column
# that kept its old constraint name.
cat > "$work/release.sql" <<'EOF'
--
-- PostgreSQL database dump
--

\restrict abc123OldKey

SET statement_timeout = 0;
SELECT pg_catalog.set_config('search_path', '', false);

--
-- Name: developer_apps; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.developer_apps (
    id uuid CONSTRAINT developer_apps_id_not_null NOT NULL,
    name character varying(100) NOT NULL,
    run_starts_that_day integer DEFAULT 0 NOT NULL
);

CREATE TABLE public.projects (
    id uuid NOT NULL,
    checkpoint integer CONSTRAINT projects_project_version_not_null NOT NULL
);

ALTER TABLE ONLY public.developer_apps
    ADD CONSTRAINT pk_developer_apps PRIMARY KEY (id);

CREATE UNIQUE INDEX ix_developer_apps_name ON public.developer_apps USING btree (name);

\unrestrict abc123OldKey
EOF

# The same schema as the baseline builds it: other column order, other \restrict key, default constraint names.
cat > "$work/baseline.sql" <<'EOF'
--
-- PostgreSQL database dump
--

\restrict xyz789NewKey

SET statement_timeout = 0;

CREATE TABLE public.projects (
    checkpoint integer NOT NULL,
    id uuid NOT NULL
);

CREATE TABLE public.developer_apps (
    id uuid NOT NULL,
    run_starts_that_day integer DEFAULT 0 NOT NULL,
    name character varying(100) NOT NULL
);

ALTER TABLE ONLY public.developer_apps
    ADD CONSTRAINT pk_developer_apps PRIMARY KEY (id);

CREATE UNIQUE INDEX ix_developer_apps_name ON public.developer_apps USING btree (name);

\unrestrict xyz789NewKey
EOF

bash "$script" --normalise-schema < "$work/release.sql" > "$work/release.schema"
bash "$script" --normalise-schema < "$work/baseline.sql" > "$work/baseline.schema"

if bash "$script" --compare schema "$work/release.schema" "$work/baseline.schema" > /dev/null 2>&1; then
  pass "column order, pg_dump noise and NOT NULL constraint names don't count"
else
  fail "equal schemas were reported as different:"; diff "$work/release.schema" "$work/baseline.schema" >&2 || true
fi

if grep -q 'TABLE public.developer_apps COLUMN run_starts_that_day integer DEFAULT 0 NOT NULL' "$work/baseline.schema"; then
  pass "each column is a line naming its table"
else
  fail "column lines don't name their table:"; cat "$work/baseline.schema" >&2
fi

# FR-578 acceptance: a column default changed by hand in the baseline fails, and the error names the table.
sed 's/run_starts_that_day integer DEFAULT 0/run_starts_that_day integer DEFAULT 1/' "$work/baseline.sql" \
  | bash "$script" --normalise-schema > "$work/changed.schema"
if bash "$script" --compare schema "$work/release.schema" "$work/changed.schema" > "$work/out" 2>&1; then
  fail "a changed column default passed"
elif grep -q '::error::FR-578: .* in: developer_apps$' "$work/out"; then
  pass "a changed column default fails and names the table"
else
  fail "a changed column default failed without naming the table:"; cat "$work/out" >&2
fi

# A dropped index fails and names the table.
grep -v 'ix_developer_apps_name' "$work/baseline.sql" | bash "$script" --normalise-schema > "$work/noindex.schema"
if ! bash "$script" --compare schema "$work/release.schema" "$work/noindex.schema" > "$work/out" 2>&1 \
  && grep -q 'in: developer_apps$' "$work/out"; then
  pass "a missing index fails and names the table"
else
  fail "a missing index wasn't reported with its table:"; cat "$work/out" >&2
fi

# Rows: one line per row (table, jsonb), compared after sorting; a missing seeded row names its table.
printf '%s\n' 'packs {"id": "0193c0de-0001-7000-8000-000000000001", "slug": "coach", "created_at": "<timestamp>"}' \
  'packs {"id": "0193c0de-0001-7000-8000-000000000002", "slug": "careers", "created_at": "<timestamp>"}' > "$work/release.rows"
head -1 "$work/release.rows" > "$work/baseline.rows"
if ! bash "$script" --compare rows "$work/release.rows" "$work/baseline.rows" > "$work/out" 2>&1 \
  && grep -q 'rows differs from .* in: packs$' "$work/out"; then
  pass "a missing seeded row fails and names the table"
else
  fail "a missing seeded row wasn't reported with its table:"; cat "$work/out" >&2
fi

if [ "$failures" -ne 0 ]; then
  echo "$failures check-migration-baseline test(s) failed" >&2
  exit 1
fi
echo "check-migration-baseline.sh: all tests passed"
