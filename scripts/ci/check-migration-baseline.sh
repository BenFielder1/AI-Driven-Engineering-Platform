#!/usr/bin/env bash
# FR-578 (SPEC §4.128, D-1.1.0-7): proof of the 1.1.0 baseline migration. Builds one database with the 1.0.0 tag's
# migrations (a `git worktree` of the tag, its own `dotnet tool restore` + `dotnet ef database update`) and one with this
# checkout's baseline, then compares them:
#   schema  `pg_dump --schema-only --no-owner --no-privileges --no-comments`, normalised: pg_dump's comments, SET lines and
#           \restrict keys dropped, one line per statement, each table column on its own line prefixed with its table
#           (column order differs: the old migrations appended columns), and PostgreSQL 18's NOT NULL constraint names
#           dropped (a renamed column keeps its old <table>_<column>_not_null name; NOT NULL itself is still compared).
#   rows    every row of every table but __ef_migrations_history, as jsonb (independent of column order), sorted.
#           Timestamp values are reduced to null / not null: the migrations insert now(), which differs per build.
#   history the baseline database has exactly one history row, the reused id; the 1.0.0 database ends with that id.
# Any difference fails, and the error names the tables that differ.
#
# Usage: scripts/ci/check-migration-baseline.sh            (from the repo root; needs dotnet and a PostgreSQL 18 server)
#   Env: PGHOST, PGPORT, PGUSER, PGPASSWORD (optional)     the server; two databases are created and dropped on it
#        PG_CONTAINER   run psql/pg_dump inside this container (the CI service), so they match the server's major version
#        BASELINE_TAG   the release whose migrations are the reference (default 1.0.0)
#        MIGRATION_ID   the id the baseline reuses (default 20261212115240_M109SignInTickets)
# Test modes (check-migration-baseline.test.sh): --normalise-schema < dump, --compare <what> <old file> <new file>
set -euo pipefail

tag="${BASELINE_TAG:-1.0.0}"
migration_id="${MIGRATION_ID:-20261212115240_M109SignInTickets}"
old_db=tevrin_fr578_release
new_db=tevrin_fr578_baseline

# normalise_schema: plain pg_dump --schema-only output on stdin, sorted comparable lines on stdout.
normalise_schema() {
  awk '
    function flush() { if (stmt != "") { print stmt; stmt = "" } }
    function no_notnull_name(s) {
      sub(/^CONSTRAINT [^ ]+_not_null NOT NULL/, "NOT NULL", s)
      gsub(/ CONSTRAINT [^ ]+_not_null NOT NULL/, " NOT NULL", s)
      return s
    }
    { sub(/\r$/, "") }
    intable {
      if ($0 ~ /^\)/) { intable = 0; rest = $0; sub(/^\)/, "", rest); sub(/;$/, "", rest); if (rest != "") print "TABLE " table " OPTIONS" rest; next }
      line = $0; sub(/^[ \t]+/, "", line); sub(/,$/, "", line)
      print "TABLE " table " COLUMN " no_notnull_name(line)
      next
    }
    /^--/ || /^[ \t]*$/ || /^\\(un)?restrict / || /^SET / || /^SELECT pg_catalog\.set_config/ { next }
    /^CREATE TABLE / && /\($/ { flush(); table = $3; intable = 1; print "TABLE " table; next }
    {
      line = $0; sub(/^[ \t]+/, "", line)
      stmt = (stmt == "" ? line : stmt " " line)
      if (line ~ /;$/) flush()
    }
    END { flush() }
  ' | LC_ALL=C sort
}

# compare <what> <old> <new>: fails with the differing tables named, and the diff.
compare() {
  local what="$1" old="$2" new="$3" tables
  if diff -u "$old" "$new" > "$new.diff"; then
    echo "$what: the baseline equals $tag ($(wc -l < "$new") lines)"
    return 0
  fi
  # The table of each changed line: the first public.<name> in a schema line, or the first word of a row line.
  tables="$(grep -E '^[-+][^-+]' "$new.diff" | cut -c2- | while IFS= read -r line; do
    if [[ "$line" =~ public\.([a-z_][a-z0-9_]*) ]]; then echo "${BASH_REMATCH[1]}"; else echo "${line%% *}"; fi
  done | LC_ALL=C sort -u | paste -sd ' ' -)"
  echo "::error::FR-578: the baseline's $what differs from $tag in: ${tables:-(see the diff)}" >&2
  echo "--- $tag  +++ baseline" >&2
  head -200 "$new.diff" >&2
  return 1
}

case "${1:-}" in
  --normalise-schema) normalise_schema; exit 0 ;;
  --compare) compare "$2" "$3" "$4"; exit $? ;;
  "") ;;
  *) echo "Unknown argument: $1" >&2; exit 2 ;;
esac

: "${PGHOST:?PGHOST is required}" "${PGPORT:?PGPORT is required}" "${PGUSER:?PGUSER is required}"

# pg: run a PostgreSQL client tool on the host, or in PG_CONTAINER (local socket, same user).
pg() {
  if [ -n "${PG_CONTAINER:-}" ]; then
    docker exec -i -e PGUSER -e PGPASSWORD "$PG_CONTAINER" "$@"
  else
    "$@"
  fi
}

connection() {
  local cs="Host=$PGHOST;Port=$PGPORT;Database=$1;Username=$PGUSER"
  if [ -n "${PGPASSWORD:-}" ]; then cs="$cs;Password=$PGPASSWORD"; fi
  printf '%s' "$cs"
}

dump_rows() {
  pg psql -X -At -v ON_ERROR_STOP=1 -d "$1" <<'SQL' | LC_ALL=C sort
SELECT format('SELECT %L || '' '' || (to_jsonb(r)%s)::text FROM public.%I AS r',
              t.tablename,
              coalesce((SELECT ' || jsonb_build_object(' || string_agg(
                                 format('%L, CASE WHEN r.%I IS NULL THEN NULL ELSE ''<timestamp>'' END', c.column_name, c.column_name),
                                 ', ' ORDER BY c.column_name) || ')'
                        FROM information_schema.columns AS c
                        WHERE c.table_schema = 'public' AND c.table_name = t.tablename AND c.data_type LIKE 'timestamp%'), ''),
              t.tablename)
FROM pg_tables AS t
WHERE t.schemaname = 'public' AND t.tablename <> '__ef_migrations_history'
ORDER BY t.tablename
\gexec
SQL
}

history_rows() {
  pg psql -X -At -v ON_ERROR_STOP=1 -d "$1" -c 'SELECT migration_id FROM __ef_migrations_history ORDER BY migration_id'
}

repo="$(pwd)"
work="$(mktemp -d)"
cleanup() {
  git -C "$repo" worktree remove --force "$work/release" > /dev/null 2>&1 || true
  rm -rf -- "$work"
  for db in "$old_db" "$new_db"; do pg dropdb --if-exists "$db" > /dev/null 2>&1 || true; done
}
trap cleanup EXIT

for db in "$old_db" "$new_db"; do
  pg dropdb --if-exists "$db"
  pg createdb "$db"
done

# The reference: the tag's own tree, tools and migrations (a shallow CI checkout has no tags).
if ! git rev-parse -q --verify "refs/tags/$tag^{commit}" > /dev/null; then
  git fetch --quiet --depth=1 origin "refs/tags/$tag:refs/tags/$tag"
fi
git worktree add --quiet --detach "$work/release" "$tag"

echo "::group::Migrate $old_db with the $tag migrations"
(
  cd "$work/release/backend"
  dotnet tool restore
  # The tag's code as released: a newer analyzer must not turn its warnings into errors here.
  dotnet build src/Tevrin.Api -p:TreatWarningsAsErrors=false
  dotnet ef database update --no-build --project src/Tevrin.Infrastructure --startup-project src/Tevrin.Api \
    --connection "$(connection "$old_db")"
)
echo "::endgroup::"

echo "::group::Migrate $new_db with the baseline"
(
  cd backend
  dotnet tool restore
  # dotnet ef needs the project's restore output before it can read the project, as the tag's build gives it above.
  dotnet build src/Tevrin.Api
  # Stop at the baseline: later 1.1.0 migrations are compared by nothing here, so they must not fail this check.
  dotnet ef database update "$migration_id" --no-build --project src/Tevrin.Infrastructure --startup-project src/Tevrin.Api --connection "$(connection "$new_db")"
)
echo "::endgroup::"

for db in "$old_db" "$new_db"; do
  pg pg_dump --schema-only --no-owner --no-privileges --no-comments -d "$db" | normalise_schema > "$work/$db.schema"
  dump_rows "$db" > "$work/$db.rows"
  history_rows "$db" > "$work/$db.history"
done

failures=0
compare schema "$work/$old_db.schema" "$work/$new_db.schema" || failures=$((failures + 1))
compare rows "$work/$old_db.rows" "$work/$new_db.rows" || failures=$((failures + 1))

if [ "$(cat "$work/$new_db.history")" != "$migration_id" ]; then
  echo "::error::FR-577: the baseline database's history is not exactly $migration_id:" >&2
  cat "$work/$new_db.history" >&2
  failures=$((failures + 1))
fi
if [ "$(tail -n 1 "$work/$old_db.history")" != "$migration_id" ]; then
  echo "::error::FR-577: the last $tag migration is $(tail -n 1 "$work/$old_db.history"), not the reused id $migration_id" >&2
  failures=$((failures + 1))
fi

if [ "$failures" -ne 0 ]; then
  exit 1
fi
echo "The baseline builds the same schema and rows as the $tag migrations ($(wc -l < "$work/$old_db.history") history rows at $tag, 1 now) (FR-578)"
