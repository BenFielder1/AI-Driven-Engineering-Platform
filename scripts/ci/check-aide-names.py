#!/usr/bin/env python3
"""FR-329 (0.8.0): no leftover `aide` names.

Scans every tracked file (skipping the frozen `docs/0.*` folders and `docs/history`) for the old product name as a word or
identifier part: `aide`, `Aide` or `AIDE` not preceded by a letter, or `Aide`/`AIDE` after a lowercase letter or digit
(a camelCase part), and not followed by a lowercase letter; plus the plural `AIDEs`. So it matches `aide`, `aide_merges`,
`AideDbContext`, `asAide`, `X-AIDE-Event` and `.aide/`, but not English words such as "aided" or "braided".

Each hit's token (the run of identifier, path and URL characters around it) must be allowed by an entry of
scripts/ci/aide-allowlist.txt. An entry is one line of four tab-separated fields:

    <path regex>  <token regex>  <removal version>  <reason>

Both regexes must match in full (the path is repo-relative, with forward slashes). Lines starting with `#` and blank
lines are ignored. Entries no hit uses are reported too, so the allowlist shrinks with the code.

FR-370 (0.9.0): the removal version is `never`, `next pack version` or a semver `x.y.z`. An entry whose semver removal
version is at or below `<Version>` in backend/Directory.Build.props has expired: the check fails and names the entry, so
a scheduled removal can't be forgotten.

Usage: python3 scripts/ci/check-aide-names.py              (from the repo root)
       python3 scripts/ci/check-aide-names.py --self-test  (tests of the matcher)
"""
import re
import subprocess
import sys

ALLOWLIST = 'scripts/ci/aide-allowlist.txt'
BUILD_PROPS = 'backend/Directory.Build.props'
SEMVER = re.compile(r'^(\d+)\.(\d+)\.(\d+)$')
VERSION = re.compile(r'<Version>\s*([^<\s]+)\s*</Version>')
NAME = re.compile(r'(?<![A-Za-z])(aide|Aide|AIDE)(?![a-z])|(?<=[a-z0-9])(Aide|AIDE)(?![a-z])|(?<![A-Za-z])AIDEs(?![a-z])')
TOKEN_CHARS = re.compile(r'[A-Za-z0-9_.@+/:~$#-]')
SKIP = re.compile(r'^docs/(0\.[^/]+|history)/')


def token_at(line, start, end):
    """The token around line[start:end]: identifier, path and URL characters, without trailing punctuation."""
    left = start
    while left > 0 and TOKEN_CHARS.match(line[left - 1]):
        left -= 1
    right = end
    while right < len(line) and TOKEN_CHARS.match(line[right]):
        right += 1
    return line[left:right].rstrip('.:,#').lstrip(':#')


def hits_in(path, text):
    for number, line in enumerate(text.split('\n'), 1):
        for match in NAME.finditer(line):
            yield path, number, token_at(line, match.start(), match.end()), line.strip()


def parse_allowlist(text):
    entries = []
    for number, raw in enumerate(text.split('\n'), 1):
        if not raw.strip() or raw.lstrip().startswith('#'):
            continue
        fields = raw.split('\t')
        fields = [f for f in fields if f != '']
        if len(fields) != 4:
            raise SystemExit(f'{ALLOWLIST}:{number}: expected 4 tab-separated fields (path, token, removal, reason), got {len(fields)}')
        path, token, removal, reason = fields
        entries.append({'line': number, 'path': re.compile(path), 'token': re.compile(token),
                        'removal': removal, 'reason': reason, 'used': 0})
    return entries


def semver(text):
    """The (major, minor, patch) of `x.y.z`, else None (`never`, `next pack version`)."""
    match = SEMVER.match(text.strip())
    return tuple(int(part) for part in match.groups()) if match else None


def current_version(props_text):
    """The release version in Directory.Build.props (FR-229)."""
    match = VERSION.search(props_text)
    if not match or semver(match.group(1)) is None:
        raise SystemExit(f'{BUILD_PROPS}: no semver <Version>')
    return semver(match.group(1))


def expired(entries, version):
    """FR-370: the entries whose removal version is a semver at or below `version`."""
    return [e for e in entries if semver(e['removal']) is not None and semver(e['removal']) <= version]


def allowed(entries, path, token):
    for entry in entries:
        if entry['path'].fullmatch(path) and entry['token'].fullmatch(token):
            entry['used'] += 1
            return True
    return False


def tracked_files():
    out = subprocess.run(['git', 'ls-files', '-z'], capture_output=True, check=True).stdout.decode('utf-8')
    return [p for p in out.split('\0') if p and not SKIP.match(p)]


def main():
    entries = parse_allowlist(open(ALLOWLIST, encoding='utf-8').read())
    version = current_version(open(BUILD_PROPS, encoding='utf-8').read())
    stale = expired(entries, version)
    bad = []
    for path in tracked_files():
        if path == ALLOWLIST:
            continue
        try:
            text = open(path, encoding='utf-8').read()
        except (UnicodeDecodeError, FileNotFoundError, IsADirectoryError):
            continue  # binary files, and submodule or deleted paths
        for hit in hits_in(path, text):
            if not allowed(entries, hit[0], hit[2]):
                bad.append(hit)
    for path, number, token, line in bad:
        print(f'::error file={path},line={number}::Leftover name "{token}" (FR-329): rename it, or allow it in {ALLOWLIST} with a reason and removal version. {line[:160]}')
    unused = [e for e in entries if e['used'] == 0]
    for entry in unused:
        print(f'::error file={ALLOWLIST},line={entry["line"]}::Allowlist entry matches nothing any more: remove it (FR-329).')
    shown = '.'.join(str(part) for part in version)
    for entry in stale:
        print(f'::error file={ALLOWLIST},line={entry["line"]}::Allowlist entry expired: its removal version {entry["removal"]} is at or below {shown} ({BUILD_PROPS}). Remove the name and the entry, or change the removal to "never" with a reason (FR-370). Entry: {entry["path"].pattern} {entry["token"].pattern}')
    if bad or unused or stale:
        print(f'{len(bad)} leftover aide name(s), {len(unused)} unused allowlist entr(ies), {len(stale)} expired allowlist entr(ies) (FR-329, FR-370).', file=sys.stderr)
        return 1
    print(f'No leftover aide names: every hit is allowed by one of {len(entries)} entries in {ALLOWLIST} (FR-329)')
    return 0


def self_test():
    failures = 0

    def check(name, got, want):
        nonlocal failures
        if got == want:
            print(f'ok    {name}')
        else:
            print(f'FAIL  {name}: got {got!r}, wanted {want!r}')
            failures += 1

    tokens = lambda text: [h[2] for h in hits_in('x', text)]
    check('identifiers and paths match', tokens('aide_merges AideDbContext X-AIDE-Event .aide/rules.md'),
          ['aide_merges', 'AideDbContext', 'X-AIDE-Event', '.aide/rules.md'])
    check('English words don\'t', tokens('aided braided aides Aides'), [])
    check('camelCase parts and the plural match', tokens('asAide useAIDEx AIDEs'), ['asAide', 'AIDEs'])
    check('trailing punctuation is dropped', tokens('see aide-plan. and `AIDE_RUN_MIGRATIONS`,'), ['aide-plan', 'AIDE_RUN_MIGRATIONS'])
    check('urls keep their host', tokens('https://aide.benfielder.com/x'), ['https://aide.benfielder.com/x'])
    entries = parse_allowlist('# c\nbackend/.*\taide_merges\t0.9.0\tread old\n.*\tAIDE_RUN_MIGRATIONS\tnever\tgenerated projects\n')
    check('allowed by path and token', allowed(entries, 'backend/a.cs', 'aide_merges'), True)
    check('token allowed elsewhere only', allowed(entries, 'frontend/a.ts', 'aide_merges'), False)
    check('a token must match in full', allowed(entries, 'backend/a.cs', 'aide_merges_x'), False)
    check('frozen docs are skipped', bool(SKIP.match('docs/0.7.0/SPEC.md')) and bool(SKIP.match('docs/history/0.6.0.md')), True)
    check('live docs are scanned', bool(SKIP.match('docs/guides/a.md')), False)
    dated = parse_allowlist('a\taide_pat_.*\t0.9.0\told tokens\nb\tAIDE-Step-Id\tnever\tcommits\n'
                            'c\t\\+aide\tnext pack version\tcatalog\nd\tx\t0.10.0\tlater\n')
    check('FR-370: an entry with removal 0.9.0 has expired at version 0.9.0, and is named',
          [(e['line'], e['token'].pattern) for e in expired(dated, (0, 9, 0))], [(1, 'aide_pat_.*')])
    check('FR-370: an entry with a removal below the version has expired', [e['line'] for e in expired(dated, (1, 0, 0))], [1, 4])
    check('FR-370: never, next pack version and later versions have not expired', expired(dated, (0, 8, 0)), [])
    check('FR-370: versions compare numerically, not as text', semver('0.10.0') > semver('0.9.0'), True)
    check('FR-370: the version is read from Directory.Build.props',
          current_version('<PropertyGroup>\n  <Version>0.9.0</Version>\n</PropertyGroup>'), (0, 9, 0))
    try:
        current_version('<Version>next</Version>')
        check('FR-370: a non-semver <Version> fails', False, True)
    except SystemExit:
        check('FR-370: a non-semver <Version> fails', True, True)
    try:
        parse_allowlist('only\ttwo\n')
        check('a malformed entry fails', False, True)
    except SystemExit:
        check('a malformed entry fails', True, True)
    if failures:
        print(f'{failures} check-aide-names self-test(s) failed')
        return 1
    print('check-aide-names: all self-tests passed')
    return 0


if __name__ == '__main__':
    sys.stdout.reconfigure(encoding='utf-8', errors='replace')
    sys.exit(self_test() if '--self-test' in sys.argv else main())
