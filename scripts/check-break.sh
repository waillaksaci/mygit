#!/usr/bin/env bash
#
# check-break.sh - proves that a check can fail. Applies one deliberate break to one source
# file, rebuilds, runs the suite against the broken build, and restores the file.
#
# Usage, from any directory:
#   scripts/check-break.sh [--suite tests|verify] --expect <name> [--expect <name>]... <file> <perl>
#
#   <file>    source file to break, relative to the repository root
#   <perl>    a perl substitution, applied with `perl -0pi -e` (the whole file is one string)
#   --expect  a substring of a test name (tests) or check line (verify) that must fail;
#             at least one is required, so "the suite went red somewhere" is never enough
#   --suite   tests: dotnet test (default); verify: scripts/verify-against-git.sh
#
# Exit status - every outcome is one of three, and only CAUGHT means the check works:
#   0  CAUGHT      the broken build ran and every expected failure happened
#   1  NOT CAUGHT  the broken build ran and an expected failure did not happen
#   2  INVALID     the run proves nothing, so the suite is not even run against the break:
#                  the baseline does not build or is not green, the substitution matched
#                  nothing, the break does not compile, or the binary the tests load did not
#                  change
#
# Why this exists: a break harness has repeatedly reported results that meant nothing - most
# recently a break that did not compile, after which `dotnet test --no-build` quietly ran the
# previous binary. Every such case is a state this script now refuses to run tests in. The file
# is restored, and the build refreshed, in an EXIT trap - however the script ends.

set -euo pipefail

ROOT=$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)
SUITE=tests
EXPECT=()

usage() {
    sed -n '6,13p' "${BASH_SOURCE[0]}" | sed 's/^# \{0,1\}//' >&2
    exit 2
}

while [ $# -gt 0 ]; do
    case "$1" in
        --suite) SUITE=${2:-}; shift 2 ;;
        --expect) EXPECT+=("${2:-}"); shift 2 ;;
        -*) usage ;;
        *) break ;;
    esac
done

[ $# -eq 2 ] || usage
[ ${#EXPECT[@]} -gt 0 ] || usage
[ "$SUITE" = tests ] || [ "$SUITE" = verify ] || usage

FILE=$1
EXPR=$2
TARGET="$ROOT/$FILE"
# The copy of mygit.dll the test assembly actually loads.
UNDER_TEST="$ROOT/MyGit.Tests/bin/Debug/net10.0/mygit.dll"

[ -f "$TARGET" ] || { echo "INVALID  no such file: $FILE"; exit 2; }

WORK=$(mktemp -d "${TMPDIR:-/tmp}/check-break.XXXXXX")
BACKUP="$WORK/original"
cp "$TARGET" "$BACKUP"
BROKEN=0

restore() {
    local status=$?

    if [ "$BROKEN" -eq 1 ]; then
        cp "$BACKUP" "$TARGET"
        if cmp -s "$BACKUP" "$TARGET"; then
            echo "restored $FILE"
        else
            echo "RESTORE FAILED: $FILE differs from its backup in $BACKUP" >&2
            exit 3
        fi

        # Leave no broken binary behind for a later --no-build run to pick up.
        if ! dotnet build "$ROOT" -v q -nologo > "$WORK/rebuild.log" 2>&1; then
            echo "REBUILD FAILED after restore - see $WORK/rebuild.log" >&2
            exit 3
        fi
    fi

    rm -rf "$WORK"
    exit "$status"
}
trap restore EXIT
trap 'exit 130' INT TERM

invalid() {
    echo "INVALID  $1"
    exit 2
}

build() {
    dotnet build "$ROOT" -v q -nologo > "$WORK/build.log" 2>&1
}

build_errors() {
    grep -aoE '[A-Za-z0-9_/.]+\.cs\([0-9]+,[0-9]+\): error [A-Z0-9]+: [^[]*' "$WORK/build.log" | sort -u | sed 's/^/           /' || true
}

binary_hash() {
    shasum "$UNDER_TEST" | cut -d ' ' -f 1
}

# run_suite <log>: runs the chosen suite, writing its output to <log>; returns its exit status.
run_suite() {
    if [ "$SUITE" = tests ]; then
        dotnet test "$ROOT" --no-build -nologo > "$1" 2>&1
    else
        MYGIT="$ROOT/src/MyGit/bin/Debug/net10.0/mygit" "$ROOT/scripts/verify-against-git.sh" > "$1" 2>&1
    fi
}

# failures <log>: the names of whatever failed, one per line.
failures() {
    if [ "$SUITE" = tests ]; then
        grep -aE '^\s+Failed MyGit\.Tests\.' "$1" | sed -E 's/^ +Failed MyGit\.Tests\.//; s/ \[[^]]*\]$//' | sort -u || true
    else
        grep -a '^FAIL  ' "$1" | sed 's/^FAIL  //' || true
    fi
}

# ran_something <log>: whether the log shows the suite actually executed, not an empty pass.
ran_something() {
    if [ "$SUITE" = tests ]; then
        grep -aqE 'Total: +[1-9][0-9]*' "$1"
    else
        grep -aqE '^(all [1-9][0-9]* checks passed|[0-9]+ of [1-9][0-9]* checks FAILED)$' "$1"
    fi
}

# ---- baseline: the unbroken tree must build, and the suite must pass on it ----------------

if ! build; then
    echo "INVALID  the unbroken tree does not build:"
    build_errors
    exit 2
fi
baseline_hash=$(binary_hash)

if ! run_suite "$WORK/baseline.log"; then
    invalid "the suite is not green on the unbroken tree, so a failure would prove nothing"
fi
ran_something "$WORK/baseline.log" || invalid "the baseline run executed nothing"

# ---- the break ----------------------------------------------------------------------------

BROKEN=1
perl -0pi -e "$EXPR" "$TARGET"
cmp -s "$BACKUP" "$TARGET" && invalid "the substitution matched nothing in $FILE"

if ! build; then
    echo "INVALID  the break does not compile, so no test ran against it:"
    build_errors
    exit 2
fi

[ "$(binary_hash)" != "$baseline_hash" ] ||
    invalid "the binary the tests load is unchanged, so the suite would run the unbroken build"

# ---- the verdict --------------------------------------------------------------------------

suite_status=0
run_suite "$WORK/broken.log" || suite_status=$?
ran_something "$WORK/broken.log" || invalid "the run against the break executed nothing"
failed=$(failures "$WORK/broken.log")

if [ "$suite_status" -eq 0 ]; then
    echo "NOT CAUGHT  the suite passed against the break"
    exit 1
fi

missing=()
for name in "${EXPECT[@]}"; do
    # A here-string, not a pipe: grep -q closing early could SIGPIPE the writer, and under
    # pipefail that would read as "not found".
    grep -aqF -- "$name" <<< "$failed" || missing+=("$name")
done

echo "failed:"
printf '%s\n' "$failed" | sed 's/^/  /'

if [ ${#missing[@]} -gt 0 ]; then
    echo "NOT CAUGHT  expected to fail but did not:"
    printf '  %s\n' "${missing[@]}"
    exit 1
fi

echo "CAUGHT"
