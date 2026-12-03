#!/usr/bin/env bash
# FR-436 / §4.116: tests for scripts/ci/check-file-size.sh in a throwaway git repo with small fixture files.
# Usage: bash scripts/ci/check-file-size.test.sh (from the repo root; CI runs it in the `scripts` job).
set -euo pipefail

script="$(cd "$(dirname "$0")" && pwd)/check-file-size.sh"
work="$(mktemp -d)"
trap 'rm -rf -- "$work"' EXIT
failures=0
list=scripts/ci/file-size-allowlist.txt

# lines FILE N: writes N newline-terminated lines to FILE (in the fixture repo).
lines() {
  mkdir -p "$(dirname "$1")"
  awk -v n="$2" 'BEGIN { for (i = 1; i <= n; i++) print "// line " i }' > "$1"
}

# allow ENTRY...: writes the allowlist (a header comment, then the entries as given).
allow() {
  mkdir -p scripts/ci
  { echo "# fixture allowlist"; printf '%s\n' "$@"; } > "$list"
}

# expect pass|fail NAME [OUTPUT_SUBSTRING] [ENV=VALUE...]: runs the check in the fixture repo; on a fail it must print the
# substring too (the file it names, and the advice). FILE_SIZE_BASE defaults to empty (shrink-only check off).
expect() {
  local want="$1" name="$2" needle="${3:-}" got out
  shift 3 || shift $#
  if out="$(env FILE_SIZE_BASE= GITHUB_ACTIONS= "$@" bash "$script" 2>&1)"; then got=pass; else got=fail; fi
  if [ "$got" = "$want" ] && { [ -z "$needle" ] || [[ "$out" == *"$needle"* ]]; }; then
    echo "ok    $name"
  else
    echo "FAIL  $name (expected $want${needle:+ with '$needle'}, got $got)"
    printf '%s\n' "$out" | sed 's/^/      /'
    failures=$((failures + 1))
  fi
}

cd "$work"
git init --quiet -b main repo
cd repo
git config user.email test@example.invalid
git config user.name test
git config core.autocrlf false

# Base tree: one big listed file, one small file, an excluded big migration and generated client, and a golden file.
lines src/Big.cs 700
lines src/Small.ts 100
lines src/Infra/Migrations/20260101_Init.Designer.cs 900
lines src/Infra/Migrations/20260101_Init.cs 900
lines frontend/src/api/generated/schema.ts 900
lines tests/Golden/render.ts 900
lines src/Model.Designer.cs 900
allow "src/Big.cs 700"
git add -A
git commit --quiet -m base
base="$(git rev-parse HEAD)"

expect pass FR436_baseline_within_limits_and_allowlist ""
expect pass FR436_excluded_paths_not_counted "" FILE_SIZE_BASE="$base"

# A new 700-line .cs file (tracked) fails and is named.
lines src/New.cs 700
git add src/New.cs
expect fail FR436_new_700_line_file_fails "src/New.cs has 700 lines, over the 600-line limit"
git rm --quiet --cached src/New.cs && rm src/New.cs

# Untracked files aren't counted.
lines src/Untracked.cs 700
expect pass FR436_untracked_file_not_counted ""
rm src/Untracked.cs

# A file at exactly 600 lines is allowed.
lines src/Small.ts 600
expect pass FR436_600_lines_allowed ""

# A listed file grown past its count fails, naming both numbers; at its count it passes.
lines src/Big.cs 701
expect fail FR436_listed_file_grown_past_count_fails "src/Big.cs has 701 lines, over its allowlisted 700"
lines src/Big.cs 700
expect pass FR436_listed_file_at_count_passes ""

# A listed file at 600 lines or fewer must be removed from the list.
lines src/Big.cs 580
expect fail FR436_listed_file_under_limit_fails "src/Big.cs has 580 lines, at or under the 600-line limit: remove it from the allowlist"
lines src/Big.cs 700

# A listed file that no longer exists must be removed from the list.
allow "src/Big.cs 700" "src/Gone.cs 900"
expect fail FR436_missing_listed_file_fails "src/Gone.cs is in $list but is not a counted file"

# An excluded file on the list must be removed too.
allow "frontend/src/api/generated/schema.ts 900" "src/Big.cs 700"
expect fail FR436_excluded_listed_file_fails "frontend/src/api/generated/schema.ts is in $list but is not a counted file"

# Unsorted, duplicate and malformed lists fail.
lines src/Other.cs 650
git add src/Other.cs
allow "src/Other.cs 650" "src/Big.cs 700"
expect fail FR436_unsorted_list_fails "is not sorted by path"
allow "src/Big.cs 700" "src/Big.cs 700"
expect fail FR436_duplicate_entry_fails "src/Big.cs is listed twice"
allow "src/Big.cs"
expect fail FR436_malformed_entry_fails "malformed line 'src/Big.cs'"
git rm --quiet --cached src/Other.cs && rm src/Other.cs

# Shrink only, against the base commit's allowlist.
allow "src/Big.cs 700"
expect pass FR436_identical_to_base_passes "" FILE_SIZE_BASE="$base"
lines src/Big.cs 690
allow "src/Big.cs 690"
expect pass FR436_lowered_count_passes "" FILE_SIZE_BASE="$base"
lines src/Big.cs 750
allow "src/Big.cs 750"
expect fail FR436_raised_count_vs_base_fails "src/Big.cs: allowlisted count raised from 700" FILE_SIZE_BASE="$base"
lines src/Big.cs 700
lines src/Added.cs 650
git add src/Added.cs
allow "src/Added.cs 650" "src/Big.cs 700"
expect fail FR436_added_path_vs_base_fails "src/Added.cs is not in $base's allowlist" FILE_SIZE_BASE="$base"
git rm --quiet --cached src/Added.cs && rm src/Added.cs
allow "src/Big.cs 700"

# A base with no allowlist (before the 1.0.0 merge) skips the shrink-only check.
git rm --quiet --cached "$list"
git commit --quiet -m "no allowlist"
nolist="$(git rev-parse HEAD)"
expect pass FR436_base_without_allowlist_skips "has no $list yet" FILE_SIZE_BASE="$nolist"
git add "$list"
git commit --quiet -m "allowlist back"

# An unreachable base warns locally, and fails on GitHub Actions once the allowlist is committed at HEAD.
expect pass FR436_unfetchable_base_warns_locally "::warning::Shrink-only check skipped" FILE_SIZE_BASE=origin/main
expect fail FR436_unfetchable_base_fails_on_ci "Shrink-only check could not run" FILE_SIZE_BASE=origin/main GITHUB_ACTIONS=true

[ "$failures" = 0 ] || { echo "$failures check-file-size test(s) failed"; exit 1; }
echo "check-file-size: all tests passed"
