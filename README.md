# MyGit

A Git implementation in C#. MyGit produces Git-compatible serialized objects and interoperates
with Git for the tested subset.

That subset is regular files, executable files and directories, SHA-1, loose objects, and the
commands below. Within it, blobs, trees and commits are byte-identical to Git's, objects move
between the two tools in both directions and pass `git fsck --strict`, and diff output matches
`git diff --no-index` on the tested cases — all checked against real Git by
[`scripts/verify-against-git.sh`](#scriptsverify-against-gitsh) on every push.

**The boundary that matters most is packfiles: MyGit reads loose objects only.** A clone arrives
as a packfile, so MyGit cannot read a cloned repository at all — see
[The packfile boundary](#the-packfile-boundary). Outside the subset MyGit also refuses rather
than approximates: a tree containing a symlink or a submodule is refused.

## Commands

| Command | Description |
| --- | --- |
| `init [<path>]` | Create an empty repository |
| `hash-object [-w] <file>` | Print a file's object hash; `-w` also stores it |
| `cat-file [-t\|-s\|-p] <hash>` | Print an object's type, size, or raw content |
| `add <file>...` | Stage file contents |
| `write-tree` | Write the index out as tree objects, print the root hash |
| `commit -m <message>` | Record the index as a new commit |
| `log` | Walk first parents from HEAD |
| `status` | Show staged, unstaged and untracked changes |
| `branch [-d] [<name>]` | List, create, or delete branches |
| `checkout <branch>` | Switch branches, updating the working tree, index and HEAD |
| `diff [--staged \| <a> <b>]` | Show changes as a unified diff |

## Verification

Every layer is pinned to something outside this codebase: real Git, run side by side by a script;
objects Git authored, stored in the test suite; and an exhaustive property test for the diff
algorithm.

### scripts/verify-against-git.sh

[One script](scripts/verify-against-git.sh) runs every comparison against the `git` on your PATH and
reports a PASS or FAIL line for each of its 100 checks:

| Checks | Compared |
| ---: | --- |
| 9 | **Blob hashes.** `mygit hash-object` against `git hash-object`: text with and without a trailing newline, an empty file, binary content containing NUL, a non-ASCII filename, nested paths, an executable. |
| 1 | **Tree hash.** Those nine files staged identically in both tools, `mygit write-tree` against `git write-tree` — nested directories, `sub.txt` beside a directory `sub` (the ordering case that is easy to get wrong), and one file staged from mode `0700`, which both tools must record as `100755`. |
| 4 | **Commit hashes.** A root commit; a commit with a parent; a commit that flips modes both ways, `100755` to `100644` and back; and a commit whose author and committer differ in every field. `.mygit/refs/heads/main` against `git rev-parse HEAD` each time. |
| 23 | **Git reads MyGit.** Every object MyGit wrote is copied into a fresh Git repository. `git cat-file -p` must succeed on each, and `git cat-file <type>` must return exactly the bytes MyGit stored. |
| 1 | **`git fsck --strict`** over those objects, walking from MyGit's last commit. |
| 48 | **MyGit reads Git.** Every object Git wrote — twenty-four, including a Git-made merge commit with a non-ASCII author and a multi-paragraph message — is copied into a fresh MyGit repository. For each: `mygit cat-file -t` and `-s` against Git's, and `mygit cat-file -p` against `git cat-file <type>`, byte for byte. |
| 2 | **Round trip through checkout.** MyGit checks out Git's HEAD commit: `mygit write-tree` afterwards must give Git's own tree hash, and the executable bits Git's tree records must be set and cleared on disk. |
| 12 | **Unified diff.** The ten cases listed below plus two for modes — a mode change alone, and a mode change with a content change — `mygit diff` against `git diff --no-index`. The whole output is compared; Git's header paths are rewritten to MyGit's and its `index` line dropped. |

```bash
scripts/verify-against-git.sh                      # from any directory; exits 0 only if all 100 pass
MYGIT=path/to/mygit scripts/verify-against-git.sh  # test a prebuilt binary instead of building one
```

The one prerequisite is real `git` on PATH. Without `MYGIT`, the script builds MyGit from the
checkout, so it also needs the .NET SDK. It works in a temporary directory that is removed on
exit, and switches off the machine's Git configuration for the run: a `commit.gpgsign` in
someone's `~/.gitconfig` would otherwise change every commit hash. It never pipes away an exit
status — a check that fails, or a command that fails between checks, makes the script exit
non-zero and names what failed. Breaking tree ordering in `src/` fails seven checks — the tree,
all four commits, the fsck check with Git itself reporting `treeNotSorted`, and the checkout round
trip. Breaking the `@@ -0,0` rule fails the two empty-file diff cases. Making checkout ignore the
tree's mode fails only the executable-bit check; ignoring `MYGIT_COMMITTER_*` fails only the
distinct-committer commit.

What it does not cover: `status`, `branch` and `log` produce no bytes Git can be asked to agree
with, and `checkout` only through the round trip above, so they are held to the test suite; the
diff cases exercise the working-tree form of `mygit diff`, not `--staged` or commit-to-commit;
and every object exchanged is loose. It covers only the tested subset — which is the point of the
headline's wording.

[`.github/workflows/ci.yml`](.github/workflows/ci.yml) runs the build, the test suite and this
script on every push and pull request, on Ubuntu with the runner's own Git. It has been observed
green, not just configured: run 52722807866, for commit `f2bc3f9`, built with no warnings, passed
all 268 tests of that commit with none skipped — so the symlink and executable-bit tests ran on
Linux too — and passed all 100 checks against Git 2.56.1. A README cannot report the run of the
commit that contains it; for anything later, the Actions tab is the record.

### By hand

**Object hashes, against Git.** A hash match is a strong claim: a commit id covers the tree it
points at, its parent, both signatures and the message, so if the commit hashes agree then
everything beneath them agrees too. Run the two tools side by side on the same input:

```bash
mkdir /tmp/demo && cd /tmp/demo && git init -q
dotnet run --project ~/mygit/src/MyGit -- init

# Fix the identity so both tools produce the same commit, not just the same tree.
export D="1788692601 +0300"
export GIT_AUTHOR_NAME=Wail GIT_AUTHOR_EMAIL=wail@example.com GIT_AUTHOR_DATE="$D"
export GIT_COMMITTER_NAME=Wail GIT_COMMITTER_EMAIL=wail@example.com GIT_COMMITTER_DATE="$D"
export MYGIT_AUTHOR_NAME=Wail MYGIT_AUTHOR_EMAIL=wail@example.com MYGIT_AUTHOR_DATE="$D"

printf 'hello world' > hw.txt
git add hw.txt   && dotnet run --project ~/mygit/src/MyGit -- add hw.txt
git commit -q -m first && dotnet run --project ~/mygit/src/MyGit -- commit -m first

git rev-parse HEAD          # 1e88eb35a3d325992123c3501866e9f4e17e2e5a
cat .mygit/refs/heads/main  # 1e88eb35a3d325992123c3501866e9f4e17e2e5a
```

Then hand Git the objects MyGit wrote and let it check them:

```bash
cp -R .mygit/objects/* .git/objects/
git fsck --strict           # exit 0
```

`MYGIT_AUTHOR_NAME`, `MYGIT_AUTHOR_EMAIL` and `MYGIT_AUTHOR_DATE` exist for exactly this reason,
with `MYGIT_COMMITTER_NAME`, `MYGIT_COMMITTER_EMAIL` and `MYGIT_COMMITTER_DATE` beside them; each
committer variable left unset takes the author's value. They take the same values as their
`GIT_*` counterparts, including the `<unix seconds> <+hhmm>` date format, so one value can be
given to both tools. A malformed date is a fatal error rather than a silent fall back to the
current time — otherwise a hash mismatch would look like a serialisation bug.

**Diff output, against Git.** There is no hash to compare for a diff, so the unified output is
compared as text against `git diff --no-index`. Ten hand-picked cases, all run by the script, are
byte-identical apart from Git's `index` line: a change mid-file, at the first line, at the last
line, two changes far enough apart to need separate hunks, two close enough to merge, a pure
insertion, a pure deletion, a file with no trailing newline, and insertion into and deletion
down to an empty file — the last two being the `@@ -0,0 +1,3 @@` zero-count rule that is easy to
get wrong. Two more cover modes: a mode change alone, and one with a content change.

### In the test suite

**The diff algorithm, by exhaustive property test.** Myers' algorithm is checked over *all*
132,496 ordered pairs of sequences up to length 5 over a three-symbol alphabet. Each pair
asserts two properties: that taking the kept and deleted lines rebuilds the first input and the
kept and inserted lines rebuild the second, and that the number of edits equals the true edit
distance, computed independently with an LCS table rather than with Myers. That is a stronger
guarantee than spot checks, and it paid immediately — it crashed on the first pair it tried, two
empty inputs, exposing an array-bounds error no hand-written case in the suite covered.

The test suite retains all of this. Known hashes verified against Git are hard-coded as
constants, and five commit objects that Git authored are stored under
`MyGit.Tests/testdata/commits/`, each named for the object id Git gave it, so the filename is
itself an assertion.

```bash
dotnet test        # 268 tests
```

### When a check verified nothing

Eight times a check reported a pass that meant nothing. Each was found by accident, and none
would have been found by running the suite again.

- **An empty zlib stream that was zero bytes.** `ZLibStream` emits nothing when nothing is
  written. The round-trip test passed because the decompressor accepted its own broken output;
  Git called the same file a truncated stream.
- **`| tail -2` swallowing an exit code.** The comparison's status became `tail`'s, which always
  succeeds, so that check could not fail. `verify-against-git.sh` now pipes nothing whose status
  matters.
- **A missing `ProjectReference` that still built.** The test project had no reference to
  `src/MyGit` and compiled anyway, against a `mygit.dll` already sitting in its output
  directory — green against code that was no longer being built.
- **A diff of two identical error messages.** Expected and actual were produced by the same
  path, so the assertion held whatever the code under test did.
- **A purity grep matching its own subject.** A grep meant to prove a file made no filesystem
  calls matched the comment naming the call it was looking for.
- **A fixture-copy rule that would have made two theories vacuously green.** Both theories
  enumerate `MyGit.Tests/testdata/`. With the files not copied beside the test binary the
  enumeration is empty, and a theory with no cases passes.
- **A stale binary.** After a deliberate break failed to compile, `dotnet test --no-build` ran
  the previous build, and the break harness reported the break as caught.
- **A README break example that would have reported a non-break as uncaught.** The published
  substitution no longer matched the file it named, so nothing was broken. The suite then passed
  for the ordinary reason, and the verdict — NOT CAUGHT — read as an indictment of the check.

The pattern is the same every time: the check ran, reported success, and was measuring something
other than the thing it was named after. A green suite is evidence only about checks that have
been seen to fail. That is what [`scripts/check-break.sh`](#building-and-testing) is for, and why
it refuses to report CAUGHT or NOT CAUGHT at all — reporting INVALID instead — when the run would
not prove either. The last two above are states it now blocks outright.

## On-disk layout

```
.mygit/
  HEAD                  ref: refs/heads/main\n
  index                 <path>,<hash>,<mode>\n per staged file, sorted by path
  objects/
    95/                 first two hex characters of the hash
      d09f2b...         remaining 38, zlib-compressed object
  refs/
    heads/
      main              40 hex characters and a newline
      feature/nested    a branch name containing '/' is a directory here
```

Objects are split across 256 directories by the first byte of their hash. A single flat
directory holding every object in a repository degrades badly on most filesystems once it holds
tens of thousands of entries; the fan-out keeps each directory small. MyGit uses Git's layout
because it has to — the files must be readable in place by Git.

The index is MyGit's own format, not Git's. Its fields are split from the right, because a path
may contain commas and a hash or mode may not. An index written before modes were recorded has
two fields per line, `<path>,<hash>`; such a line reads as mode `100644`, and the next write
adds the third field.

## Object formats

Every object is stored as `<type> <content length>\0<content>`, and its address is the SHA-1 of
that whole byte sequence — header included. The length is the content's byte count, not the
serialised total.

**Blob** — the file's bytes, unmodified.

**Tree** — a directory listing. Entries are concatenated with no separator:

```
<mode> <name>\0<20 raw bytes of hash>
```

The mode is `100644` for a file, `100755` for an executable file, and `40000` for a directory,
with no leading zero. The hash is
20 raw bytes, never the 40 hex characters — writing the hex text is the most common way to get
this wrong, and it produces an object Git will not read. Entries sort by name over their UTF-8
bytes, with a directory compared as though its name ended in `/`; that is why `sub.txt` sorts
before a directory named `sub`.

**Commit** — text, one header per line:

```
tree <40 hex>
parent <40 hex>        zero or more; omitted entirely on a root commit
author <name> <<email>> <unix seconds> <+hhmm>
committer <name> <<email>> <unix seconds> <+hhmm>

<message>
```

A root commit has no `parent` line at all — not a zero hash, not a blank line. Unknown headers
such as `gpgsig` and `encoding` are preserved verbatim, including values that continue across
several lines each beginning with a space.

## Architecture

```
src/MyGit/
  Program.cs              argv dispatch; the only place a fatal error is formatted
  GitObject.cs            hashing, zlib, the object header, name ordering, UTF-8 decoding
  Repository.cs           every path and every File/Directory call
  Snapshot.cs             gathers HEAD, the index and the working tree for comparison
  Status.cs               the three-way comparison, as a pure function
  CheckoutSafety.cs       whether a checkout would destroy unrecorded work
  Diff.cs                 Myers' O(ND) algorithm over two line sequences
  DiffText.cs             splitting content into lines; binary detection
  UnifiedDiff.cs          hunks, context, and unified diff formatting
  Objects/Tree.cs         tree serialisation and parsing
  Objects/Commit.cs       commit serialisation, parsing, and signatures
  Commands/*.cs           one file per command
```

Dependencies run one way: `Commands` → `Repository` → `GitObject` → disk.

A command never opens a file. It has no `File.*`, no `Directory.*`, no `Path.*` — it asks
`Repository` for bytes and hands bytes back. `Repository` is the only type that knows what a
path looks like, and the only one that touches the filesystem; it neither hashes nor compresses.
`GitObject`, the `Objects/` types, `Status`, `CheckoutSafety`, `Diff`, `DiffText` and
`UnifiedDiff` are pure: values in, values out, no I/O. `Snapshot` is the one deliberate
exception — it exists to read the three snapshots from disk so that `Status.Compare` need not.

That split is what makes the interesting parts testable without a repository. The status truth
table, the checkout safety rule and the whole diff algorithm are exercised by handing them
dictionaries and string arrays.

Compression sits in `GitObject` rather than `Repository` because zlib framing is part of the
object format, not a property of where the object is stored. `GitObject` may therefore use
`MemoryStream` and `ZLibStream`; that is not a layering violation, because no path is involved.

## Building and testing

Requires the .NET 10 SDK. The main project has no NuGet dependencies — BCL only. xUnit is
confined to the test project.

```bash
dotnet build                              # solution: src/MyGit and MyGit.Tests
dotnet test                               # 268 tests, about a second
dotnet run --project src/MyGit -- <cmd>   # run a command
scripts/verify-against-git.sh             # 100 checks against real Git
```

[`scripts/check-break.sh`](scripts/check-break.sh) proves a check can fail: it applies one
deliberate break to a source file, rebuilds, runs the suite, and restores the file in an exit trap.
It reports CAUGHT only when every expected test failed, and refuses to run the suite at all —
reporting INVALID — when the result would mean nothing: the unbroken tree is not green, the break
matched nothing or does not compile, or the binary the tests load did not change. A harness without
those gates once reported a break as caught after it had failed to compile, having quietly run the
previous binary.

```bash
scripts/check-break.sh --expect A_distinct_committer src/MyGit/Commands/CommitCommand.cs \
    's/author, committer, \[\], message/author, author, [], message/'
```

Most of that second is the exhaustive diff sweep; the rest of the suite runs in milliseconds.

Test parallelism is disabled for the whole assembly. `Repository` resolves the repository root
from the process working directory, the golden tests set `MYGIT_AUTHOR_*`, and command output is
asserted by redirecting `Console.Out` — three pieces of per-process global state that would
otherwise let concurrent tests corrupt each other's results.

## Limitations

Found rather than avoided. Each was measured.

### The packfile boundary

MyGit reads and writes loose objects only — one zlib file per object. Git stores most objects
in packfiles instead, and **a clone always arrives as one**: cloning this repository gives 0 loose
objects and 167 in a single pack, and `mygit cat-file` on its HEAD commit answers
`fatal: not a valid object name`. Git also packs a local repository's loose objects once enough
accumulate (`git gc`, which many commands run automatically). So MyGit can read what it wrote
itself, and Git objects that happen to be loose — every "MyGit reads Git" result in this README
comes from copying loose objects across — but not a repository as it is normally found.
Everything else in this section is narrower than that.

With loose objects copied across, MyGit reads this repository's whole history: it checks out
the Phase 13 commit, whose tree records `scripts/verify-against-git.sh` as `100755`, restores the
script's executable bit, and writes back the tree hash Git gave it.

### Not implemented

- Packfiles, above: nothing packed can be read, and nothing is delta-compressed.
- No `.gitignore` support. `add` stages exactly the paths it is given.
- No merge, remotes, tags, rebase, reset, revert, or stash.
- `add` only adds. Staging a deletion is not possible; removing a file from the working tree
  leaves its entry in the index.
- SHA-1 only. SHA-256 repositories are not supported.
- Of a file's permissions, only the owner's execute bit is recorded — as mode `100755` — which
  is exactly what Git records. On Windows, which has no such bit, `add` keeps the mode already
  staged (a new file stages as `100644`), as Git does with `core.fileMode` off; that path has
  no test, because the suite runs where the bit exists.
- Symlinks (`120000`) and submodules (`160000`) in a tree are refused when read, rather than
  materialised as a regular file holding a link path or a commit hash.
- Symlinks in the working tree are not tracked, and not followed. The scan neither follows nor
  reports them: following a directory link risks a cycle, and reading a file link would store
  the *target's* content under mode `100644`, where Git stores mode `120000` holding the link
  path. `add` refuses a link, and any path through one
  (`'sub/a.txt' is beyond a symbolic link 'sub'`); `checkout` refuses when a path it would write
  or delete passes through one; `status` and `diff` treat such a path as absent.
- Empty directories are not reported, matching Git, which has no way to represent them.
- `.gitattributes` diff drivers are not supported. The hunk-header section heading uses Git's
  default rule only: the nearest preceding line whose first character is an ASCII letter, `_`,
  or `$`.

### What the safety checks guarantee

`checkout` is the one command that rewrites the working tree. It is not atomic, but "not atomic"
is too coarse to be useful: what can go wrong falls into four categories, and each is handled
differently.

**1. Precondition failures — detected before any write.** Before the first file is deleted or
written, `checkout` has checked the working tree for uncommitted changes, parsed every tree in
the target, refused any symlink on a path it will write or delete, and refused an untracked file
or directory standing where the target needs the other — an untracked `x` when the target has
`x/y`, an untracked `x/notes.txt` when it has a file `x`. Any of these stops the checkout with
nothing changed. The last two used to surface only when the write was attempted, after earlier
files had already been switched.

**2. Object-read failures — eliminated by reading ahead.** Every target blob is read into memory
before the first write: located, decompressed, checked against its hash, and confirmed to be a
blob rather than some other object a corrupt tree points at. A missing blob used to leave `a.txt`
switched and `b.txt` not, with `HEAD` still on the old branch; the same checkout now stops with
nothing changed. The price is memory — the target's whole content is held at once.

**3. Filesystem write failures — still potentially partial.** Files are then deleted and written
one at a time, followed by the index and then `HEAD`. An I/O error along the way — a full disk, a
permission denied, a file locked by another program — leaves the files already written switched
while the index and `HEAD` still name the old branch. Nothing is rolled back.

**4. Concurrent filesystem mutation — outside the guarantee.** Every check above inspects the
working tree and then acts on it in a separate call. Another process changing the tree in between
is not defended against. For symlinks that is a security boundary worth stating exactly: a link
that already exists when a command inspects the path is refused, never followed — each existing
path component is examined on disk — but a component replaced by a link after the check and
before the open is followed. The guards are not proof against a concurrent attacker with write
access to the working tree. Closing that window needs the path walked with directory handles,
`openat` with `O_NOFOLLOW`, which .NET does not expose portably. The same applies to `add` and to
the reads behind `status` and `diff`.

### Deliberate divergences from Git

- `checkout` refuses whenever any tracked file has uncommitted changes. Git permits the switch
  when the change cannot conflict with the target. The stricter rule is easier to state to a
  user and harder to get subtly wrong.
- Commit text and tree entry names must be valid UTF-8. Git stores both as opaque bytes and will
  happily hold invalid sequences; MyGit refuses to read such an object, because substituting
  U+FFFD would silently produce an object that cannot be written back unchanged. It means MyGit
  rejects objects Git accepts.
- `diff` decodes leniently, unlike commit and tree text. A file in some other encoding shows
  replacement characters rather than being refused — diff output is display, not a round-trip,
  and refusing would diverge from Git further than a replacement character does.
- A path with any component named `.git` or `.mygit`, in any case, is refused — as a tree
  entry, as an index line, and as an `add` argument, whether it names a file or a directory.
  Git refuses `.git` in the same way. MyGit also refuses `.mygit`, because a tree entry by that
  name would be checked out into MyGit's own object store and refs — a branch silently
  repointed. It is a component check, not a prefix check: `.gitignore` and `.github/` are
  ordinary paths. Git's further HFS+ and NTFS lookalikes (`GIT~1`, trailing dots and spaces,
  ignorable Unicode code points) are not recognised.
- A hand-edited index is held to the same rules as a written one: a repeated path, a `.` or
  `..` segment, or a malformed hash is fatal and names the line.
- Detached HEAD is rejected. A `HEAD` containing a bare hash instead of `ref: <path>` is a fatal
  error rather than a partly-working state.
- A stray non-ref file in `refs/heads/` — a `.DS_Store`, say — is read as a branch and reported
  as a corrupt ref rather than ignored. Git behaves similarly.

### Known differences in output

- Minimal edit scripts may differ from Git's when a file contains repeated lines. Several edit
  scripts are equally minimal and Myers alone does not choose between them; Git applies a
  compaction pass (`xdl_change_compact`) to canonicalise where each change group sits, and MyGit
  does not. Measured over 200 random file pairs: 23 produced different output, and all 23 had
  identical edit counts. The output stays minimal and applies cleanly — the disagreement is only
  about which of several identical lines is called the inserted one.
- `diff` writes Git's `diff --git` line and its mode lines (`new file mode`, `deleted file mode`,
  `old mode`/`new mode`), but not the `index <old>..<new>` line: Git abbreviates those hashes to
  whatever length is unique in the whole object store, a property of the repository rather than
  of the two files. Whether `git apply` accepts MyGit's output has not been tested, so it should
  not be assumed.
- `diff` has no rename detection. A file moved with its content unchanged shows as a deletion
  and an addition, where Git's default output says `rename from`/`rename to`.
- `diff` does not quote paths. Git writes a non-ASCII name as `"a/caf\303\251.txt"`; MyGit writes
  `a/café.txt`.
- Unknown commit headers are preserved but re-emitted after `committer`. That is where every Git
  version observed places `gpgsig`, `encoding` and `mergetag`, and those round-trip exactly, but
  it is an assumption rather than a proof. A producer that emitted an unknown header before
  `author` would have it relocated, changing the object's hash.
- The index is plain text and carries no stat data, unlike Git's binary index. `status` and
  `diff` therefore re-hash every tracked file on every run, where Git compares mtime and size
  first and only hashes what looks changed.

## Notes

Six things that cost real time. Five are cases where a component failed silently rather than
loudly; the last is a property worth knowing before choosing an algorithm.

`ZLibStream` creates its deflater on the first write, so writing zero bytes emits nothing at all
— not the eight-byte empty zlib stream. `Flush()` does not force it either. Compressing an empty
payload therefore produced a zero-byte file that Git reports as a truncated stream, and the
round-trip test still passed because the decompressor accepted its own broken output.

A truncated zlib stream does not throw on read: `ZLibStream` returns whatever inflated before the
data ran out. The declared length in the object header is what catches this, which makes that
check load-bearing rather than a redundant sanity test.

Ordinal string comparison in .NET compares UTF-16 code units, which diverges from UTF-8 byte
order for characters outside the Basic Multilingual Plane — a surrogate pair sorts before
U+E000–U+FFFF, its UTF-8 encoding sorts after. Since tree entry order is hashed, a repository
containing a filename with an emoji would have produced tree hashes that differ from Git's.

`Tree.Deserialize` parsed entry names without validating them for several phases, and nothing
noticed, because nothing read trees back yet. The moment `checkout` existed to materialise those
names as paths, a tree containing an entry called `..` would have written outside the
repository. Git will not create such an object — it fails its own fsck with `hasDotdot` — so the
test fixture has to be assembled byte by byte. A dormant bug in a parser is invisible until
something consumes what it produces.

The fix for that left the same mistake in a new place. Before every write, checkout resolved the
path with `Path.GetFullPath` and confirmed it still started with the repository root — but
`GetFullPath` normalises `..` on the string and never consults the disk. `sub/file.txt` passed
even when `sub` was a symlink to a directory outside the repository, and the write followed the
link. The guard was on the string; the attack was on the filesystem. The fix inspects each
existing path component on disk. The review that found it also found `add` reading through
links in the other direction, and that a tree entry named `.mygit` could repoint a branch.

Myers' cost is driven by the edit distance, not by file size. Ten thousand lines with a hundred
changes is effectively free; two thousand lines with nothing in common exhausts the search
budget and falls back to replacing the file wholesale. That asymmetry is the reason the budget
is expressed as a maximum edit distance rather than a maximum line count.

## License

MIT — see [LICENSE](LICENSE).
