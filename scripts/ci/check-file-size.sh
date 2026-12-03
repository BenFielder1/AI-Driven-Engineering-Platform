#!/usr/bin/env bash
# FR-436 / SPEC §4.116 (1.0.0): the file-size ratchet. Counts the lines of the git-tracked .cs, .ts and .tsx files and
# fails when one grows past the limit (600 lines) or past its count in the allowlist.
#   Counted:  `git ls-files` *.cs *.ts *.tsx that exist in the working tree.
#   Excluded: Migrations/ directories, src/api/generated/, *.Designer.cs, the characterisation snapshots
#             (Characterisation/Snapshots/) and golden files (Golden/).
#   Lines:    newline characters, as `wc -l` counts them (a last line with no trailing newline is not counted). CRLF and
#             LF files count the same.
# The allowlist (scripts/ci/file-size-allowlist.txt, `path count` per line, sorted by path) holds the files over the
# limit at the start of 1.0.0. The check fails when:
#   - a file not on the list has more than 600 lines;
#   - a listed file has more lines than its recorded count;
#   - a listed file has 600 lines or fewer, is gone, or is no longer counted (remove it from the list);
#   - the list is malformed, unsorted or has duplicates;
#   - compared with the base ref's copy (default origin/main), the list adds a path or raises a count: it only shrinks.
#     Skipped when the base has no allowlist (before the 1.0.0 merge). When the base can't be resolved or fetched it is
#     skipped with a ::warning::, except on GitHub Actions with the allowlist committed at HEAD, where it fails.
# Tests: scripts/ci/check-file-size.test.sh.
# Usage: scripts/ci/check-file-size.sh            run the check (from the repo root)
#        scripts/ci/check-file-size.sh --print    print `path count` for every counted file over the limit, sorted
# Env:   FILE_SIZE_ALLOWLIST  allowlist path (default scripts/ci/file-size-allowlist.txt)
#        FILE_SIZE_BASE       base ref for the shrink-only check (default origin/main; empty skips it)
set -euo pipefail

limit=600
allowlist="${FILE_SIZE_ALLOWLIST:-scripts/ci/file-size-allowlist.txt}"
base="${FILE_SIZE_BASE-origin/main}"
allowlist_repo_path=scripts/ci/file-size-allowlist.txt
export LC_ALL=C

excluded='(^|/)Migrations/|(^|/)src/api/generated/|\.Designer\.cs$|(^|/)Characterisation/Snapshots/|(^|/)Golden/'

# counted_files: tracked, existing, not excluded, NUL-separated.
counted_files() {
  local f
  git ls-files -z -- '*.cs' '*.ts' '*.tsx' | while IFS= read -r -d '' f; do
    if [[ ! "$f" =~ $excluded ]] && [ -f "$f" ]; then
      printf '%s\0' "$f"
    fi
  done
}

# Fill `count[path]=lines` for every counted file (one `wc -l` per batch, not per file).
declare -A count=()
while IFS= read -r line; do
  n="${line#"${line%%[![:space:]]*}"}"
  path="${n#* }"
  n="${n%% *}"
  if [ "$path" != total ]; then
    count["$path"]="$n"
  fi
done < <(counted_files | xargs -0 -r wc -l)

if [ "${1:-}" = --print ]; then
  for path in "${!count[@]}"; do
    if [ "${count[$path]}" -gt "$limit" ]; then
      printf '%s %s\n' "$path" "${count[$path]}"
    fi
  done | sort
  exit 0
fi

if [ ! -f "$allowlist" ]; then
  echo "::error::Allowlist $allowlist not found" >&2
  exit 1
fi

bad=0
err() { echo "::error::$1" >&2; bad=1; }

# read_list FILE: the entries (`path count`), comments and blank lines dropped, CRs stripped.
read_list() { sed -e 's/\r$//' -e '/^[[:space:]]*#/d' -e '/^[[:space:]]*$/d' "$1"; }

declare -A listed=()
paths=()
while IFS= read -r entry; do
  if [[ ! "$entry" =~ ^([^[:space:]]+)\ ([0-9]+)$ ]]; then
    err "$allowlist: malformed line '$entry' (expected 'path count')"
    continue
  fi
  path="${BASH_REMATCH[1]}"
  recorded="${BASH_REMATCH[2]}"
  if [ -n "${listed[$path]+x}" ]; then
    err "$allowlist: $path is listed twice"
    continue
  fi
  listed["$path"]="$recorded"
  paths+=("$path")
done < <(read_list "$allowlist")

if [ "${#paths[@]}" -gt 0 ] && [ "$(printf '%s\n' "${paths[@]}")" != "$(printf '%s\n' "${paths[@]}" | sort)" ]; then
  err "$allowlist is not sorted by path (LC_ALL=C sort)"
fi

for path in "${paths[@]}"; do
  recorded="${listed[$path]}"
  if [ -z "${count[$path]+x}" ]; then
    err "$path is in $allowlist but is not a counted file (gone, renamed or excluded): remove it from the allowlist"
  elif [ "${count[$path]}" -le "$limit" ]; then
    err "$path has ${count[$path]} lines, at or under the $limit-line limit: remove it from the allowlist"
  elif [ "${count[$path]}" -gt "$recorded" ]; then
    err "$path has ${count[$path]} lines, over its allowlisted $recorded: split it or shrink it (the allowlist only shrinks)"
  fi
done

over=0
for path in "${!count[@]}"; do
  if [ "${count[$path]}" -gt "$limit" ] && [ -z "${listed[$path]+x}" ]; then
    err "$path has ${count[$path]} lines, over the $limit-line limit: split it by responsibility (new files can't join the allowlist)"
  fi
  if [ "${count[$path]}" -gt "$limit" ]; then
    over=$((over + 1))
  fi
done

# Shrink only: compared with the base ref's allowlist, no path added and no count raised.
if [ -n "$base" ]; then
  fetch_error=""
  if ! git rev-parse --verify --quiet "${base}^{commit}" >/dev/null; then
    if [[ "$base" == origin/* ]]; then
      fetch_error="$(git fetch --quiet --depth=1 origin "${base#origin/}:refs/remotes/${base}" 2>&1)" || true
    else
      fetch_error="$base is not a commit here and is not an origin/ ref to fetch"
    fi
  fi
  if ! git rev-parse --verify --quiet "${base}^{commit}" >/dev/null; then
    reason="base $base could not be resolved or fetched: ${fetch_error:-unknown reason}"
    reason="${reason//$'\n'/ }"
    # On CI, once the allowlist is committed the shrink-only check must run: a fetch failure there fails the check.
    # (Whether the base has an allowlist can't be known without the base, so HEAD having one is the trigger.)
    if [ "${GITHUB_ACTIONS:-}" = true ] && git cat-file -e "HEAD:${allowlist_repo_path}" 2>/dev/null; then
      err "Shrink-only check could not run: $reason"
    else
      echo "::warning::Shrink-only check skipped: $reason"
    fi
  elif ! git cat-file -e "${base}:${allowlist_repo_path}" 2>/dev/null; then
    echo "Shrink-only check skipped: $base has no $allowlist_repo_path yet"
  else
    declare -A base_listed=()
    while IFS= read -r entry; do
      if [[ "$entry" =~ ^([^[:space:]]+)\ ([0-9]+)$ ]]; then
        base_listed["${BASH_REMATCH[1]}"]="${BASH_REMATCH[2]}"
      fi
    done < <(git show "${base}:${allowlist_repo_path}" | sed -e 's/\r$//' -e '/^[[:space:]]*#/d' -e '/^[[:space:]]*$/d')
    for path in "${paths[@]}"; do
      if [ -z "${base_listed[$path]+x}" ]; then
        err "$path is not in $base's allowlist: the allowlist only shrinks (split the file instead)"
      elif [ "${listed[$path]}" -gt "${base_listed[$path]}" ]; then
        err "$path: allowlisted count raised from ${base_listed[$path]} ($base) to ${listed[$path]}: the allowlist only shrinks"
      fi
    done
  fi
fi

if [ "$bad" -ne 0 ]; then
  exit 1
fi
echo "File sizes OK: ${#count[@]} files counted, $over over the $limit-line limit, all within $allowlist"
