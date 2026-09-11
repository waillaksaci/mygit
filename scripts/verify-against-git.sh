#!/usr/bin/env bash
#
# verify-against-git.sh - checks MyGit's output against real Git, byte for byte.
#
#   blobs    mygit hash-object     vs  git hash-object
#   trees    mygit write-tree      vs  git write-tree, on identical staging
#   commits  .mygit/refs/heads/*   vs  git rev-parse HEAD, with a fixed identity and date
#   export   every object mygit wrote, read by git cat-file, then git fsck --strict
#   import   every object git wrote, read by mygit cat-file
#   diff     ten unified-diff cases vs git diff --no-index
#
# Prerequisite: real git on PATH. mygit is built from this checkout with the .NET SDK, unless
# MYGIT names an already-built binary.
#
# Usage, from any directory:
#   scripts/verify-against-git.sh
#   MYGIT=/path/to/mygit scripts/verify-against-git.sh
#
# Prints one PASS or FAIL line per check. Exits 0 only if every check passed.
#
# Exit statuses are never piped away here - no `cmd | tail`, no `cmd | head` on anything whose
# status matters. Output that is compared goes to a file and is compared with cmp.

set -euo pipefail

# Without errtrace the ERR trap below is not inherited by functions, so a command failing inside
# one would end the run without saying which.
set -o errtrace

ROOT=$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)
WORK=$(mktemp -d "${TMPDIR:-/tmp}/verify-against-git.XXXXXX")
trap 'rm -rf "$WORK"' EXIT

# A command that fails outside a comparison is a failure too, not a reason to stop quietly:
# name the section it happened in, then let set -e end the run.
SECTION=setup
trap 'printf "FAIL  %s: command exited %s at line %s: %s\n" "$SECTION" "$?" "$LINENO" "$BASH_COMMAND"' ERR

PASSED=0
FAILED=0

pass() {
    printf 'PASS  %s\n' "$1"
    PASSED=$((PASSED + 1))
}

fail() {
    printf 'FAIL  %s\n' "$1"
    shift
    for detail in "$@"; do
        printf '%s\n' "$detail" | sed 's/^/        /'
    done
    FAILED=$((FAILED + 1))
}

# same <check> <expected> <actual>
same() {
    if [ "$2" = "$3" ]; then
        pass "$1  $2"
    else
        fail "$1" "git:   $2" "mygit: $3"
    fi
}

# same_file <check> <expected-file> <actual-file>
same_file() {
    if cmp -s "$2" "$3"; then
        pass "$1"
    else
        diff -u "$2" "$3" > "$WORK/mismatch" || true
        fail "$1" "git and mygit output differ (diff -u git mygit):"
        sed -n '1,40p' "$WORK/mismatch" | sed 's/^/        /'
    fi
}

command -v git > /dev/null || { echo "FAIL  setup: git is not on PATH" >&2; exit 1; }

# Nothing from the machine's own configuration may reach the comparison: commit.gpgsign alone
# would change every commit hash, and diff.noprefix every diff header.
export GIT_CONFIG_GLOBAL=/dev/null
export GIT_CONFIG_NOSYSTEM=1

DATE="1788692601 +0300"
export GIT_AUTHOR_NAME=Wail GIT_AUTHOR_EMAIL=wail@example.com GIT_AUTHOR_DATE="$DATE"
export GIT_COMMITTER_NAME=Wail GIT_COMMITTER_EMAIL=wail@example.com GIT_COMMITTER_DATE="$DATE"
export MYGIT_AUTHOR_NAME=Wail MYGIT_AUTHOR_EMAIL=wail@example.com MYGIT_AUTHOR_DATE="$DATE"

if [ -z "${MYGIT:-}" ]; then
    if ! dotnet build "$ROOT/src/MyGit/MyGit.csproj" -c Release -nologo -v q -o "$WORK/bin" > "$WORK/build.log" 2>&1; then
        cat "$WORK/build.log"
        echo "FAIL  setup: mygit did not build" >&2
        exit 1
    fi
    MYGIT="$WORK/bin/mygit"
else
    # The checks run from several directories, so a relative path would stop resolving.
    MYGIT="$(cd "$(dirname "$MYGIT")" && pwd)/$(basename "$MYGIT")"
fi

echo "git:   $(git --version)"
echo "mygit: $MYGIT"
echo

# ---- one working directory, both repositories side by side ------------------------------

REPO="$WORK/repo"
mkdir "$REPO"
cd "$REPO"
git init -q
"$MYGIT" init > /dev/null

printf 'hello world' > hw.txt
: > empty.txt
printf 'line one\nline two\n' > lines.txt
printf '\000\001\377binary\n' > binary.bin
printf 'accented name\n' > café.txt
mkdir -p sub/deeper
printf 'inner\n' > sub/inner.txt
printf 'deep\n' > sub/deeper/x.txt
# The tree-ordering trap: a directory sorts as if its name ended in '/', so sub.txt comes
# before sub/ - comparing bare names gets it backwards and changes the tree hash.
printf 'beside the directory\n' > sub.txt

FILES=(hw.txt empty.txt lines.txt binary.bin café.txt sub.txt sub/inner.txt sub/deeper/x.txt)

SECTION=blob
for file in "${FILES[@]}"; do
    expected=$(git hash-object "$file")
    actual=$("$MYGIT" hash-object "$file")
    same "blob    $file" "$expected" "$actual"
done

SECTION=tree
git add -- "${FILES[@]}"
"$MYGIT" add "${FILES[@]}"
expected=$(git write-tree)
actual=$("$MYGIT" write-tree)
same "tree    ${#FILES[@]} files, nested, sub.txt beside sub/" "$expected" "$actual"

SECTION=commit
git commit -q -m "first"
"$MYGIT" commit -m "first" > /dev/null
expected=$(git rev-parse HEAD)
actual=$(cat .mygit/refs/heads/main)
same "commit  root commit" "$expected" "$actual"

# A second commit adds the parent line.
printf 'line one\nline two, changed\n' > lines.txt
git add lines.txt
"$MYGIT" add lines.txt
git commit -q -m "second"
"$MYGIT" commit -m "second" > /dev/null
expected=$(git rev-parse HEAD)
actual=$(cat .mygit/refs/heads/main)
same "commit  with a parent" "$expected" "$actual"

# ---- export: git reads every object mygit wrote ------------------------------------------

SECTION=export
READER="$WORK/git-reader"
git init -q "$READER"
cp -R .mygit/objects/. "$READER/.git/objects/"

for path in .mygit/objects/*/*; do
    relative=${path#.mygit/objects/}
    hash=${relative%/*}${relative#*/}

    if ! type=$(git -C "$READER" cat-file -t "$hash" 2> "$WORK/err"); then
        fail "export  git cat-file -t $hash" "$(cat "$WORK/err")"
        continue
    fi

    if ! git -C "$READER" cat-file -p "$hash" > /dev/null 2> "$WORK/err"; then
        fail "export  git cat-file -p $hash ($type)" "$(cat "$WORK/err")"
        continue
    fi

    git -C "$READER" cat-file "$type" "$hash" > "$WORK/git.bin"
    "$MYGIT" cat-file -p "$hash" > "$WORK/mygit.bin"
    same_file "export  git cat-file reads $hash ($type) as mygit wrote it" "$WORK/git.bin" "$WORK/mygit.bin"
done

# HEAD, not a named branch: whatever the initial branch is called, fsck then walks from it.
git -C "$READER" update-ref HEAD "$(cat .mygit/refs/heads/main)"
if git -C "$READER" fsck --strict --no-dangling > "$WORK/fsck" 2>&1; then
    pass "export  git fsck --strict over mygit's objects"
else
    fail "export  git fsck --strict over mygit's objects" "$(cat "$WORK/fsck")"
fi

# ---- import: mygit reads every object git wrote ------------------------------------------

SECTION=import
# Objects mygit never produced itself: a merge, a non-ASCII author, a multi-paragraph message.
tree=$(git rev-parse HEAD^{tree})
GIT_AUTHOR_NAME="Wäil Ünïcode" git commit-tree "$tree" -p HEAD -p HEAD~1 \
    -m "merge with a body" -m "Second paragraph." > /dev/null

MREADER="$WORK/mygit-reader"
"$MYGIT" init "$MREADER" > /dev/null
cp -R .git/objects/. "$MREADER/.mygit/objects/"
rm -rf "$MREADER/.mygit/objects/info" "$MREADER/.mygit/objects/pack"

cd "$MREADER"
for path in "$REPO"/.git/objects/[0-9a-f][0-9a-f]/*; do
    relative=${path#"$REPO"/.git/objects/}
    hash=${relative%/*}${relative#*/}
    type=$(git -C "$REPO" cat-file -t "$hash")

    # One substitution per assignment: with two, the assignment's status is only the last one's.
    if ! actual_type=$("$MYGIT" cat-file -t "$hash" 2> "$WORK/err"); then
        fail "import  mygit cat-file -t $hash" "$(cat "$WORK/err")"
        continue
    fi
    if ! actual_size=$("$MYGIT" cat-file -s "$hash" 2> "$WORK/err"); then
        fail "import  mygit cat-file -s $hash" "$(cat "$WORK/err")"
        continue
    fi
    same "import  mygit cat-file -t/-s $hash" "$type $(git -C "$REPO" cat-file -s "$hash")" "$actual_type $actual_size"

    git -C "$REPO" cat-file "$type" "$hash" > "$WORK/git.bin"
    "$MYGIT" cat-file -p "$hash" > "$WORK/mygit.bin"
    same_file "import  mygit cat-file -p reads $hash ($type) as git wrote it" "$WORK/git.bin" "$WORK/mygit.bin"
done

# ---- diff: ten cases against git diff --no-index -----------------------------------------

SECTION=diff
DIFFS="$WORK/diff"
mkdir "$DIFFS"
cd "$DIFFS"
"$MYGIT" init > /dev/null

numbered() { # numbered <from> <to>: "line N" for each N, one per line
    local n
    for ((n = $1; n <= $2; n++)); do printf 'line %s\n' "$n"; done
}

# diff_case <name> <old content> <new content>
# mygit sees the old content staged and the new content in the working tree. Git sees two files.
# mygit omits Git's `diff --git` and `index` preamble (a documented difference), so Git's output
# is compared from its `---` line on, with its two header paths rewritten to mygit's.
diff_case() {
    printf '%s' "$2" > f.txt
    "$MYGIT" add f.txt
    printf '%s' "$3" > f.txt
    "$MYGIT" diff > "$WORK/mygit.diff"

    printf '%s' "$2" > "$WORK/old"
    printf '%s' "$3" > "$WORK/new"

    # Exit 1 means "files differ", which is the expected answer; anything else is an error.
    local status=0
    git diff --no-index --no-color --no-ext-diff "$WORK/old" "$WORK/new" > "$WORK/git.raw" || status=$?
    if [ "$status" -ne 1 ]; then
        fail "diff    $1" "git diff --no-index exited $status"
        return
    fi

    awk '
        !started && /^--- / { started = 1; print "--- a/f.txt"; next }
        started == 1        { started = 2; print "+++ b/f.txt"; next }
        started == 2        { print }
    ' "$WORK/git.raw" > "$WORK/git.diff"

    # Two empty outputs are byte-identical too. That would be a pass that tested nothing.
    if [ ! -s "$WORK/git.diff" ]; then
        fail "diff    $1" "no '---' line in git's output to compare from"
        return
    fi

    same_file "diff    $1" "$WORK/git.diff" "$WORK/mygit.diff"
}

BASE=$(numbered 1 20; echo x)
BASE=${BASE%x}

diff_case "change mid-file"                "$BASE" "$(numbered 1 9)"$'\n'"line 10 changed"$'\n'"$(numbered 11 20)"$'\n'
diff_case "change at the first line"       "$BASE" "line 1 changed"$'\n'"$(numbered 2 20)"$'\n'
diff_case "change at the last line"        "$BASE" "$(numbered 1 19)"$'\n'"line 20 changed"$'\n'
diff_case "two changes far apart"          "$BASE" "$(numbered 1 2)"$'\n'"line 3 changed"$'\n'"$(numbered 4 14)"$'\n'"line 15 changed"$'\n'"$(numbered 16 20)"$'\n'
diff_case "two changes close together"     "$BASE" "$(numbered 1 7)"$'\n'"line 8 changed"$'\n'"$(numbered 9 11)"$'\n'"line 12 changed"$'\n'"$(numbered 13 20)"$'\n'
diff_case "pure insertion"                 "$BASE" "$(numbered 1 10)"$'\n'"inserted a"$'\n'"inserted b"$'\n'"$(numbered 11 20)"$'\n'
diff_case "pure deletion"                  "$BASE" "$(numbered 1 8)"$'\n'"$(numbered 12 20)"$'\n'
diff_case "no trailing newline"            "$(numbered 1 5)" "$(numbered 1 4)"$'\n'"line 5 changed"
diff_case "insertion into an empty file"   "" "new 1"$'\n'"new 2"$'\n'"new 3"$'\n'
diff_case "deletion down to an empty file" "old 1"$'\n'"old 2"$'\n'"old 3"$'\n' ""

# ---- summary -----------------------------------------------------------------------------

SECTION=summary
echo
if [ "$FAILED" -eq 0 ]; then
    echo "all $PASSED checks passed"
    exit 0
fi

echo "$FAILED of $((PASSED + FAILED)) checks FAILED"
exit 1
