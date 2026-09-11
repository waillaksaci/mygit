using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;
using MyGit.Objects;

namespace MyGit;

/// <summary>
/// Owns every filesystem detail of a mygit repository: the only type that names a path
/// or calls <c>File.*</c> / <c>Directory.*</c>.
/// </summary>
public static class Repository
{
    public const string GitDirName = ".mygit";

    /// <summary>Real Git's metadata directory, skipped by the working-tree scan alongside our own.</summary>
    private const string RealGitDirName = ".git";

    /// <summary>UTF-8 with no byte order mark: the encoding for every file mygit writes.</summary>
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    /// <summary>Index order: bytewise over UTF-8, shared with tree serialisation.</summary>
    private static readonly Comparison<IndexEntry> ByPath =
        static (left, right) => Utf8NameComparer.CompareNames(left.Path, right.Path);

    /// <summary>HEAD is symbolic: it names a ref rather than holding a hash.</summary>
    private const string SymbolicRefPrefix = "ref: ";

    private const string DefaultBranch = "main";
    private const string DefaultBranchRef = $"refs/heads/{DefaultBranch}";
    private const string HeadContent = $"ref: {DefaultBranchRef}\n";

    /// <summary>
    /// Creates the repository skeleton under <paramref name="path"/> (the current directory
    /// when null or empty), creating that directory if it does not exist.
    /// </summary>
    /// <returns>
    /// The absolute path of the <c>.mygit</c> directory, terminated by a directory separator
    /// for display, and whether a repository was already present there.
    /// </returns>
    /// <exception cref="MyGitException">The path is unusable.</exception>
    public static (string GitDir, bool AlreadyExisted) Init(string? path = null)
    {
        var root = ResolvePath(path);

        if (File.Exists(root))
        {
            throw new MyGitException($"cannot init in '{root}': not a directory");
        }

        var gitDir = GitDir(root);
        var alreadyExisted = Directory.Exists(gitDir);

        try
        {
            Directory.CreateDirectory(gitDir);
            Directory.CreateDirectory(ObjectsDir(root));
            Directory.CreateDirectory(HeadsDir(root));

            // A reinit keeps whatever branch HEAD already points at.
            var headPath = HeadPath(root);
            if (!File.Exists(headPath))
            {
                File.WriteAllText(headPath, HeadContent);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new MyGitException($"cannot init in '{root}': {ex.Message}");
        }

        return (gitDir + Path.DirectorySeparatorChar, alreadyExisted);
    }

    /// <summary>
    /// Locates the repository root containing <paramref name="startDirectory"/>
    /// (the current directory when null or empty).
    /// </summary>
    /// <exception cref="MyGitException">No repository above the starting point.</exception>
    public static string Find(string? startDirectory = null) =>
        TryFind(startDirectory, out var root)
            ? root
            : throw new MyGitException("not a mygit repository");

    /// <summary>
    /// Walks up from <paramref name="startDirectory"/> to the filesystem root looking for a
    /// <c>.mygit</c> directory. A plain <c>.git</c> directory is not a match: an enclosing
    /// real-Git repository never becomes a mygit repository.
    /// </summary>
    public static bool TryFind(string? startDirectory, [NotNullWhen(true)] out string? root)
    {
        var directory = ResolvePath(startDirectory);

        // GetDirectoryName returns null at the filesystem root, which ends the walk.
        for (string? current = directory; current is not null; current = Path.GetDirectoryName(current))
        {
            if (Directory.Exists(GitDir(current)))
            {
                root = current;
                return true;
            }
        }

        root = null;
        return false;
    }

    /// <summary>
    /// Stores <paramref name="content"/> as a loose object and returns its hash.
    /// </summary>
    /// <remarks>
    /// Objects are immutable and content-addressed: an object that is already present is
    /// already correct, so the write is skipped and the existing file left untouched.
    /// </remarks>
    /// <exception cref="MyGitException">No repository, or the object could not be written.</exception>
    public static string WriteObject(string type, ReadOnlySpan<byte> content)
    {
        var root = Find();

        // Serialize once: hashing the buffer beats building it twice.
        var serialized = GitObject.Serialize(type, content);
        var hash = GitObject.HashSerialized(serialized);
        var path = ObjectPath(root, hash);

        if (File.Exists(path))
        {
            return hash;
        }

        var directory = Path.GetDirectoryName(path)!;
        var temporary = Path.Combine(directory, $"tmp_obj_{Guid.NewGuid():N}");

        try
        {
            Directory.CreateDirectory(directory);

            // Write to a sibling temp file first: a reader must never observe a partial
            // object, and File.Move within one directory is atomic.
            File.WriteAllBytes(temporary, GitObject.Compress(serialized));
            File.Move(temporary, path, overwrite: false);
        }
        catch (IOException) when (File.Exists(path))
        {
            // Another writer created the object between the check and the move. Its bytes
            // hash to the same name as ours, so the file already there is the file we wanted.
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new MyGitException($"cannot write object {hash}: {ex.Message}");
        }
        finally
        {
            TryDelete(temporary);
        }

        return hash;
    }

    /// <summary>
    /// Loads the loose object named <paramref name="hash"/>.
    /// </summary>
    /// <remarks>
    /// The single choke point for object ids: every caller reaches an object through here,
    /// so hash validation is not repeated anywhere else.
    /// </remarks>
    /// <exception cref="MyGitException">
    /// No repository, malformed or unknown object id, or an object that fails to decode.
    /// </exception>
    public static (string Type, byte[] Content) ReadObject(string hash)
    {
        if (!GitObject.IsValidHash(hash))
        {
            throw new MyGitException($"not a valid object name: {hash}");
        }

        var root = Find();
        var path = ObjectPath(root, hash);

        if (!File.Exists(path))
        {
            throw new MyGitException($"not a valid object name: {hash}");
        }

        byte[] compressed;
        try
        {
            compressed = File.ReadAllBytes(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new MyGitException($"cannot read object {hash}: {ex.Message}");
        }

        byte[] serialized;
        (string Type, byte[] Content) parsed;
        try
        {
            serialized = GitObject.Decompress(compressed);
            parsed = GitObject.Deserialize(serialized);
        }
        catch (InvalidDataException ex)
        {
            // A truncated zlib stream or a lying header is corruption, not a crash.
            throw new MyGitException($"corrupt object {hash}: {ex.Message}");
        }

        // The name is a checksum of the bytes: if they disagree, the file has rotted.
        var actual = GitObject.HashSerialized(serialized);
        if (actual != hash)
        {
            throw new MyGitException($"corrupt object {hash}: content hashes to {actual}");
        }

        return parsed;
    }

    /// <summary>
    /// Reads a file from the working tree. Commands cannot open files themselves, so this is
    /// how content reaches them.
    /// </summary>
    /// <exception cref="MyGitException">The file is missing or unreadable.</exception>
    public static byte[] ReadWorkingFile(string path)
    {
        try
        {
            return File.ReadAllBytes(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new MyGitException($"could not open '{path}' for reading: {ex.Message}");
        }
    }

    /// <summary>
    /// Verifies that a working-tree path can be staged: it exists, and it is a file.
    /// </summary>
    /// <exception cref="MyGitException">The path is a directory or does not exist.</exception>
    public static void RequireWorkingFile(string path)
    {
        if (Directory.Exists(path))
        {
            throw new MyGitException($"'{path}' is a directory (not supported yet)");
        }

        if (!File.Exists(path))
        {
            throw new MyGitException($"pathspec '{path}' did not match any files");
        }
    }

    /// <summary>
    /// Converts a user-supplied path - relative to their current directory, which may be any
    /// subdirectory of the repository - into the repo-root-relative, <c>/</c>-separated form
    /// the index stores.
    /// </summary>
    /// <exception cref="MyGitException">
    /// No repository, or the path lies outside it or inside its metadata.
    /// </exception>
    public static string NormalizePath(string path)
    {
        var root = Find();
        var full = ResolvePath(path);

        // GetRelativePath does the walking; ".." in the result means we climbed out of the repo.
        var relative = Path.GetRelativePath(root, full);

        if (relative == ".")
        {
            // Phase 4's recursive add makes this a legal argument; until then it has no
            // single index path to become.
            throw new MyGitException($"'{path}' is the repository root (not supported yet)");
        }

        if (relative == ".." || Path.IsPathRooted(relative) ||
            relative.StartsWith($"..{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
        {
            throw new MyGitException($"'{path}' is outside repository");
        }

        // The index format is defined as '/'-separated, not "whatever this platform uses".
        var normalized = relative.Replace(Path.DirectorySeparatorChar, '/');

        // Staging '.mygit/HEAD' would put a line in the index that every later read rejects,
        // and a tree that Tree.Validate refuses to write.
        if (!IsWorkingTreePath(normalized))
        {
            throw new MyGitException($"'{path}' is inside repository metadata");
        }

        return normalized;
    }

    /// <summary>
    /// Reads the staging area, sorted by path. A missing index is an empty one, not an error.
    /// </summary>
    /// <exception cref="MyGitException">No repository, or the index is malformed.</exception>
    public static IReadOnlyList<IndexEntry> ReadIndex()
    {
        var root = Find();
        var path = IndexPath(root);

        if (!File.Exists(path))
        {
            return [];
        }

        string text;
        try
        {
            text = File.ReadAllText(path, Utf8NoBom);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new MyGitException($"cannot read index: {ex.Message}");
        }

        if (text.Length == 0)
        {
            return [];
        }

        if (!text.EndsWith('\n'))
        {
            throw new MyGitException("corrupt index: no trailing newline");
        }

        // Split on '\n' alone: a stray '\r' must survive into the field and fail validation
        // rather than being quietly absorbed as a line break.
        var lines = text[..^1].Split('\n');
        var entries = new List<IndexEntry>(lines.Length);
        var seen = new HashSet<string>(StringComparer.Ordinal);

        for (var i = 0; i < lines.Length; i++)
        {
            var number = (i + 1).ToString(CultureInfo.InvariantCulture);
            var line = lines[i];

            var (entryPath, hash, mode) = ParseIndexLine(line, number);

            if (!IsWorkingTreePath(entryPath))
            {
                throw new MyGitException($"corrupt index: invalid path on line {number}");
            }

            // add upserts by path, so two lines for one path never come from mygit. Accepting
            // them would let one silently win in write-tree - and List.Sort is not stable, so
            // not even a predictable one.
            if (!seen.Add(entryPath))
            {
                throw new MyGitException($"corrupt index: duplicate path on line {number}");
            }

            entries.Add(new IndexEntry(entryPath, hash, mode));
        }

        entries.Sort(ByPath);

        return entries;
    }

    /// <summary>
    /// Splits one index line into path, hash and mode.
    /// </summary>
    /// <remarks>
    /// The format is <c>&lt;path&gt;,&lt;hash&gt;,&lt;mode&gt;</c>, split from the right: a path
    /// may contain commas, a hash and a mode may not. A line with no mode field -
    /// <c>&lt;path&gt;,&lt;hash&gt;</c>, as every index was written before modes were recorded -
    /// is a regular file. The two cannot be confused, because a mode is never 40 hex characters.
    /// </remarks>
    private static (string Path, string Hash, string Mode) ParseIndexLine(string line, string number)
    {
        var last = line.LastIndexOf(',');
        if (last < 0)
        {
            throw new MyGitException($"corrupt index: missing separator on line {number}");
        }

        var lastField = line[(last + 1)..];

        if (GitObject.IsValidHash(lastField))
        {
            return (line[..last], lastField, Tree.FileMode);
        }

        var middle = last > 0 ? line.LastIndexOf(',', last - 1) : -1;
        var hash = middle < 0 ? null : line[(middle + 1)..last];

        if (hash is null || !GitObject.IsValidHash(hash))
        {
            throw new MyGitException($"corrupt index: invalid hash on line {number}");
        }

        if (!Tree.IsFileMode(lastField))
        {
            throw new MyGitException($"corrupt index: invalid mode on line {number}");
        }

        return (line[..middle], hash, lastField);
    }

    /// <summary>
    /// Replaces the staging area, one <c>&lt;path&gt;,&lt;hash&gt;,&lt;mode&gt;</c> line per entry.
    /// Entries are sorted before writing, and the file is swapped into place with a rename: a
    /// half-written index would lose staged work.
    /// </summary>
    /// <exception cref="MyGitException">No repository, or the index could not be written.</exception>
    public static void WriteIndex(IEnumerable<IndexEntry> entries)
    {
        var root = Find();
        var path = IndexPath(root);

        var sorted = entries.ToList();
        sorted.Sort(ByPath);

        var builder = new StringBuilder();
        foreach (var entry in sorted)
        {
            builder.Append(entry.Path).Append(',').Append(entry.Hash).Append(',').Append(entry.Mode).Append('\n');
        }

        var temporary = Path.Combine(GitDir(root), $"tmp_index_{Guid.NewGuid():N}");

        try
        {
            File.WriteAllText(temporary, builder.ToString(), Utf8NoBom);

            // Unlike an object, the index is mutable: this move replaces the old one.
            File.Move(temporary, path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new MyGitException($"cannot write index: {ex.Message}");
        }
        finally
        {
            TryDelete(temporary);
        }
    }

    /// <summary>
    /// Whether a <c>/</c>-separated path is safe to resolve inside the repository: relative,
    /// no <c>.</c> or <c>..</c> segment, no empty segment. Used for index paths and for ref
    /// names, which both come from files on disk and both end up joined onto the repository root.
    /// </summary>
    /// <remarks>
    /// <c>.</c> cannot escape, but it cannot become a tree entry either: <c>a/./b.txt</c> in the
    /// index would reach write-tree as a directory named <c>.</c>, which the tree writer refuses.
    /// </remarks>
    private static bool IsSafeRelativePath(string path)
    {
        if (path.Length == 0 || path.Contains('\\') || path.StartsWith('/') || Path.IsPathRooted(path))
        {
            return false;
        }

        foreach (var segment in path.Split('/'))
        {
            if (segment.Length == 0 || segment is "." or "..")
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Whether a name is a repository metadata directory - ours or real Git's - and so can never
    /// name something in the working tree.
    /// </summary>
    /// <remarks>
    /// Case is ignored because the default filesystems on macOS and Windows ignore it: there a
    /// tree entry named <c>.MYGIT</c> is written straight into <c>.mygit</c>. Git refuses
    /// <c>.git</c> in any case on every platform for the same reason. What this does not cover
    /// is the rest of Git's core.protectHFS / core.protectNTFS list - ignorable Unicode code
    /// points, NTFS short names such as <c>GIT~1</c>, trailing dots and spaces.
    /// </remarks>
    internal static bool IsMetadataName(string name) =>
        name.Equals(GitDirName, StringComparison.OrdinalIgnoreCase) ||
        name.Equals(RealGitDirName, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Whether a <c>/</c>-separated path can name a file in the working tree: safe to resolve,
    /// and not inside repository metadata. Ref names are not held to this - a ref lives inside
    /// <c>.mygit</c> by definition.
    /// </summary>
    private static bool IsWorkingTreePath(string path) =>
        IsSafeRelativePath(path) && !path.Split('/').Any(IsMetadataName);

    /// <summary>
    /// Writes the tree objects described by the index and returns the root tree's hash.
    /// </summary>
    /// <remarks>
    /// The index is flat (<c>a/b/c.txt</c>); a tree is one directory deep. This rebuilds the
    /// directory structure in memory, then writes it depth-first, children before parents: a
    /// parent's entry has to carry its child's hash, which does not exist until the child is
    /// stored. An empty index still produces one (empty) tree.
    /// </remarks>
    /// <exception cref="MyGitException">No repository, or the index cannot form a tree.</exception>
    public static string WriteTreeFromIndex()
    {
        var root = new DirectoryNode();

        foreach (var entry in ReadIndex())
        {
            var segments = entry.Path.Split('/');
            var node = root;

            for (var i = 0; i < segments.Length - 1; i++)
            {
                if (node.Files.ContainsKey(segments[i]))
                {
                    throw new MyGitException($"cannot build tree: '{entry.Path}' is both a file and a directory");
                }

                if (!node.Directories.TryGetValue(segments[i], out var child))
                {
                    child = new DirectoryNode();
                    node.Directories[segments[i]] = child;
                }

                node = child;
            }

            var name = segments[^1];
            if (node.Directories.ContainsKey(name))
            {
                throw new MyGitException($"cannot build tree: '{entry.Path}' is both a file and a directory");
            }

            node.Files[name] = new TrackedFile(entry.Hash, entry.Mode);
        }

        return WriteTree(root);
    }

    /// <summary>
    /// Stores one directory as a tree object, having stored its subdirectories first.
    /// </summary>
    private static string WriteTree(DirectoryNode node)
    {
        var entries = new List<TreeEntry>(node.Files.Count + node.Directories.Count);

        foreach (var (name, file) in node.Files)
        {
            entries.Add(new TreeEntry(file.Mode, name, file.Hash));
        }

        foreach (var (name, child) in node.Directories)
        {
            // Child-before-parent is not incidental here: the recursive call is an argument,
            // so it is evaluated - and the child object written - before this entry exists,
            // and the parent's own WriteObject below runs only once every child has a hash.
            // Hoisting this call into a separate pass, or reordering the writes so a parent
            // is stored first, breaks the format: a parent entry carries its child's 20 hash
            // bytes, which cannot be known until the child is serialised.
            entries.Add(new TreeEntry(Tree.DirectoryMode, name, WriteTree(child)));
        }

        byte[] body;
        try
        {
            body = Tree.Serialize(entries);
        }
        catch (InvalidDataException ex)
        {
            // The names come from the index, which a user can edit by hand. The index reader
            // refuses most bad paths itself, but not every name the tree writer does - a NUL
            // byte, for one - and whatever gets through must still be one line, not a trace.
            throw new MyGitException($"cannot build tree: {ex.Message}");
        }

        return WriteObject(GitObject.Tree, body);
    }

    /// <summary>One directory while a tree is being assembled. Order is Tree.Serialize's job.</summary>
    private sealed class DirectoryNode
    {
        public Dictionary<string, TrackedFile> Files { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, DirectoryNode> Directories { get; } = new(StringComparer.Ordinal);
    }

    /// <summary>
    /// Reads a working-tree file named the way the index names it: repo-root-relative and
    /// <c>/</c>-separated, rather than relative to the caller's current directory.
    /// </summary>
    /// <returns>
    /// False when the file is no longer there - it may have been removed between a scan and
    /// this read, which is not an error worth failing a query over - or when the path passes
    /// through a link.
    /// </returns>
    /// <remarks>
    /// The read-side twin of the link check in <see cref="WriteWorkingFile"/>: reading
    /// <c>sub/a.txt</c> when <c>sub</c> is a link to a directory outside the repository would
    /// read the outside file, and status and diff would report on - and print - content that is
    /// not in the repository. Such a path is treated as absent, which is how the working-tree
    /// scan already treats links. Today every caller reads only paths the scan returned, so this
    /// is the second of two guards rather than the only one; it also covers a link that appears
    /// between the scan and the read.
    /// </remarks>
    /// <exception cref="MyGitException">No repository, or the file could not be read.</exception>
    public static bool TryReadWorkingFileFromRoot(string relativePath, [NotNullWhen(true)] out byte[]? contents)
    {
        var root = Find();

        if (FindLinkedComponent(root, relativePath) is not null)
        {
            contents = null;
            return false;
        }

        var full = Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar));

        if (!File.Exists(full))
        {
            contents = null;
            return false;
        }

        try
        {
            contents = File.ReadAllBytes(full);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new MyGitException($"could not open '{relativePath}' for reading: {ex.Message}");
        }
    }

    /// <summary>
    /// Writes a file into the working tree, creating parent directories as needed.
    /// </summary>
    /// <remarks>
    /// The path comes from a tree object, which is untrusted input: a corrupt or hostile tree
    /// could name an entry that resolves outside the repository. The name is checked, and then
    /// the resolved path is checked again against the root - the second test costs nothing and
    /// does not depend on the first being complete. Both of those are checks on the string;
    /// the third, for links, is the one on the filesystem.
    /// </remarks>
    /// <param name="relativePath">Repo-root-relative, <c>/</c>-separated.</param>
    /// <param name="contents">The blob's bytes.</param>
    /// <param name="executable">Whether the tree records the file as <c>100755</c>.</param>
    /// <exception cref="MyGitException">The path is unsafe, or the file could not be written.</exception>
    public static void WriteWorkingFile(string relativePath, ReadOnlySpan<byte> contents, bool executable)
    {
        if (!IsWorkingTreePath(relativePath))
        {
            throw new MyGitException($"refusing to write '{relativePath}': unsafe path");
        }

        var root = Find();
        var full = Path.GetFullPath(Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar)));

        if (!full.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal))
        {
            throw new MyGitException($"refusing to write '{relativePath}': resolves outside the repository");
        }

        if (FindLinkedComponent(root, relativePath) is { } link)
        {
            throw new MyGitException($"refusing to write '{relativePath}': '{link}' is a symbolic link");
        }

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllBytes(full, contents);
            SetExecutable(full, executable);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new MyGitException($"cannot write '{relativePath}': {ex.Message}");
        }
    }

    /// <summary>
    /// The first working-tree entry that would stop a file being written at
    /// <paramref name="relativePath"/> once the tracked files in <paramref name="removals"/> are
    /// gone, or null when nothing would.
    /// </summary>
    /// <remarks>
    /// Two shapes block the write, and both are made of things the index does not track, so the
    /// safety check never sees them: a parent component that exists as a file (an untracked
    /// <c>x</c> when the target has <c>x/y</c>), and the path itself existing as a directory that
    /// the removals will not empty (the target has a file <c>x</c>, the working tree an untracked
    /// <c>x/notes.txt</c>). Found only when the write is attempted, either one would stop checkout
    /// partway. Links are not followed; the link check has already refused any on these paths.
    /// </remarks>
    /// <exception cref="MyGitException">No repository, or the working tree could not be inspected.</exception>
    public static string? FindWriteObstruction(string relativePath, IReadOnlySet<string> removals)
    {
        var root = Find();
        var segments = relativePath.Split('/');
        var current = root;

        try
        {
            for (var i = 0; i < segments.Length; i++)
            {
                current = Path.Combine(current, segments[i]);
                var shown = string.Join('/', segments[..(i + 1)]);
                var isLast = i == segments.Length - 1;

                if (Directory.Exists(current))
                {
                    if (isLast)
                    {
                        return FirstEntryLeftBehind(root, current, removals);
                    }

                    continue;
                }

                // A file where the target wants a file is overwritten, which the safety check has
                // already approved. A file where it wants a directory must be one being removed.
                if (File.Exists(current))
                {
                    return isLast || removals.Contains(shown) ? null : shown;
                }

                // Nothing exists from here down, so nothing below can be in the way.
                return null;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new MyGitException($"cannot inspect '{relativePath}': {ex.Message}");
        }

        return null;
    }

    /// <summary>
    /// The first entry beneath <paramref name="directory"/> that deleting the files in
    /// <paramref name="removals"/> would leave behind - any other file, a link, or an empty
    /// directory, none of which pruning removes - or null when the deletions would empty it and
    /// pruning would then take the directory itself away.
    /// </summary>
    private static string? FirstEntryLeftBehind(string root, string directory, IReadOnlySet<string> removals)
    {
        var entries = Directory.EnumerateFileSystemEntries(directory).Order(StringComparer.Ordinal).ToList();

        if (entries.Count == 0)
        {
            return Path.GetRelativePath(root, directory).Replace(Path.DirectorySeparatorChar, '/');
        }

        foreach (var entry in entries)
        {
            var relative = Path.GetRelativePath(root, entry).Replace(Path.DirectorySeparatorChar, '/');
            var attributes = File.GetAttributes(entry);

            if (attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                return relative;
            }

            if (attributes.HasFlag(FileAttributes.Directory))
            {
                if (FirstEntryLeftBehind(root, entry, removals) is { } left)
                {
                    return left;
                }
            }
            else if (!removals.Contains(relative))
            {
                return relative;
            }
        }

        return null;
    }

    /// <summary>
    /// Gives a file execute permission wherever it has read permission, or takes execute
    /// permission away entirely.
    /// </summary>
    /// <remarks>
    /// Git records one bit - executable or not - so that is all checkout restores. Following
    /// the read bits reproduces what the umask allowed: a new file created 0644 becomes 0755,
    /// one created 0600 becomes 0700, which is what Git's own 0777-minus-umask gives. The bit
    /// is cleared explicitly as well as set, because writing over an existing file keeps that
    /// file's permissions - an executable replaced by a regular file would otherwise stay
    /// executable. Windows has no such bit, and nothing is changed there.
    /// </remarks>
    private static void SetExecutable(string fullPath, bool executable)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        const UnixFileMode anyExecute = UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute;

        var current = File.GetUnixFileMode(fullPath);
        var wanted = current & ~anyExecute;

        if (executable)
        {
            wanted |= UnixFileMode.UserExecute;
            wanted |= current.HasFlag(UnixFileMode.GroupRead) ? UnixFileMode.GroupExecute : UnixFileMode.None;
            wanted |= current.HasFlag(UnixFileMode.OtherRead) ? UnixFileMode.OtherExecute : UnixFileMode.None;
        }

        if (wanted != current)
        {
            File.SetUnixFileMode(fullPath, wanted);
        }
    }

    /// <summary>
    /// The mode Git would record for a working-tree file, named relative to the current
    /// directory: <c>100755</c> when its owner may execute it, <c>100644</c> otherwise.
    /// </summary>
    /// <returns>
    /// Null where the filesystem has no executable bit - Windows - so that the caller keeps the
    /// mode it already knows, as Git does with <c>core.fileMode</c> off.
    /// </returns>
    /// <exception cref="MyGitException">The file could not be inspected.</exception>
    public static string? WorkingFileMode(string path) => ModeOf(ResolvePath(path), path);

    /// <summary>
    /// <see cref="WorkingFileMode"/> for a repo-root-relative, <c>/</c>-separated path. A file
    /// that has vanished since it was listed has no mode to report, and gives null too.
    /// </summary>
    /// <exception cref="MyGitException">No repository, or the file could not be inspected.</exception>
    public static string? WorkingFileModeFromRoot(string relativePath) =>
        ModeOf(Path.Combine(Find(), relativePath.Replace('/', Path.DirectorySeparatorChar)), relativePath);

    private static string? ModeOf(string fullPath, string displayPath)
    {
        if (OperatingSystem.IsWindows())
        {
            return null;
        }

        try
        {
            // Git's rule exactly: the owner's execute bit decides, and no other bit is recorded.
            return File.GetUnixFileMode(fullPath).HasFlag(UnixFileMode.UserExecute) ? Tree.ExecutableMode : Tree.FileMode;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new MyGitException($"cannot inspect '{displayPath}': {ex.Message}");
        }
    }

    /// <summary>
    /// Removes a file from the working tree, pruning directories the removal leaves empty.
    /// </summary>
    /// <remarks>Deleting a file that is already gone is not an error.</remarks>
    /// <exception cref="MyGitException">The path is unsafe, or the file could not be removed.</exception>
    public static void DeleteWorkingFile(string relativePath)
    {
        if (!IsWorkingTreePath(relativePath))
        {
            throw new MyGitException($"refusing to delete '{relativePath}': unsafe path");
        }

        var root = Find();
        var full = Path.GetFullPath(Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar)));

        if (!full.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal))
        {
            throw new MyGitException($"refusing to delete '{relativePath}': resolves outside the repository");
        }

        if (FindLinkedComponent(root, relativePath) is { } link)
        {
            throw new MyGitException($"refusing to delete '{relativePath}': '{link}' is a symbolic link");
        }

        try
        {
            File.Delete(full);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new MyGitException($"cannot delete '{relativePath}': {ex.Message}");
        }

        PruneEmptyDirectories(Path.GetDirectoryName(full)!, root);
    }

    /// <summary>
    /// The first component of a repo-root-relative path that exists in the working tree as a
    /// symbolic link (or other reparse point), or null when there is none.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <c>Path.GetFullPath</c> resolves <c>..</c> on the string and never consults the disk, so
    /// a containment check built on it passes <c>sub/file.txt</c> even when <c>sub</c> is a
    /// link to a directory outside the repository - and the write then follows the link. This
    /// walks the path one component at a time from the root and inspects each with
    /// <c>File.GetAttributes</c>, which reports a link without following it (a dangling one
    /// included). The final component is inspected too: writing to a file that is a link
    /// writes to its target.
    /// </para>
    /// <para>
    /// Any link is refused, including one that points back inside the repository: writing
    /// through it would put a tracked file's content under some other path. That is the same
    /// rule the working-tree scan applies. The check cannot close the window between itself
    /// and the write; it defends against links that are already there, not ones created
    /// concurrently.
    /// </para>
    /// </remarks>
    /// <exception cref="MyGitException">A component exists but could not be inspected.</exception>
    public static string? FindLinkedComponent(string relativePath) => FindLinkedComponent(Find(), relativePath);

    private static string? FindLinkedComponent(string root, string relativePath)
    {
        var current = root;

        foreach (var segment in relativePath.Split('/'))
        {
            current = Path.Combine(current, segment);

            FileAttributes attributes;
            try
            {
                attributes = File.GetAttributes(current);
            }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            {
                // Nothing exists from here down, so everything below will be created fresh.
                return null;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw new MyGitException($"cannot inspect '{relativePath}': {ex.Message}");
            }

            if (attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                return Path.GetRelativePath(root, current).Replace(Path.DirectorySeparatorChar, '/');
            }
        }

        return null;
    }

    /// <summary>
    /// Points <c>HEAD</c> at a different ref, atomically.
    /// </summary>
    /// <exception cref="MyGitException">The ref path is unsafe, or HEAD could not be written.</exception>
    public static void SetHead(string refPath)
    {
        if (!IsSafeRelativePath(refPath))
        {
            throw new MyGitException($"refusing to point HEAD at '{refPath}': unsafe path");
        }

        var root = Find();
        var temporary = Path.Combine(GitDir(root), $"tmp_head_{Guid.NewGuid():N}");

        try
        {
            File.WriteAllText(temporary, $"{SymbolicRefPrefix}{refPath}\n", Utf8NoBom);
            File.Move(temporary, HeadPath(root), overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new MyGitException($"cannot write HEAD: {ex.Message}");
        }
        finally
        {
            TryDelete(temporary);
        }
    }

    /// <summary>
    /// Every file in the working tree, as repo-root-relative <c>/</c>-separated paths in UTF-8
    /// byte order.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Symlinks are skipped entirely - neither followed nor reported - for two reasons.
    /// Following a directory link duplicates content under two paths and turns a link cycle
    /// into an unbounded walk; .NET's own <c>Directory.EnumerateFiles(..., AllDirectories)</c>
    /// does follow them, which is why this walks explicitly rather than using it. Reporting a
    /// file link as a file would be worse: reading it follows the link, so mygit would store the
    /// target's content under mode 100644, while Git stores a symlink as mode 120000 whose
    /// content is the link path. That would silently produce a tree Git disagrees with, and
    /// mygit has no 120000 support to do it properly.
    /// </para>
    /// <para>
    /// There is no .gitignore support; nothing else is filtered. Empty directories are not
    /// reported, because Git does not track them either.
    /// </para>
    /// </remarks>
    /// <exception cref="MyGitException">No repository, or the tree could not be read.</exception>
    public static IReadOnlyList<string> ScanWorkingDirectory()
    {
        var root = Find();
        var files = new List<string>();

        try
        {
            ScanDirectory(root, root, files);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new MyGitException($"cannot scan working directory: {ex.Message}");
        }

        files.Sort(static (left, right) => Utf8NameComparer.CompareNames(left, right));

        return files;
    }

    private static void ScanDirectory(string root, string directory, List<string> files)
    {
        foreach (var entry in Directory.EnumerateFileSystemEntries(directory))
        {
            var name = Path.GetFileName(entry);

            // Repository metadata - ours and real Git's - is never part of the working tree.
            if (IsMetadataName(name))
            {
                continue;
            }

            FileAttributes attributes;
            try
            {
                attributes = File.GetAttributes(entry);
            }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            {
                // Vanished between listing and inspection: nothing to report.
                continue;
            }

            // Reported without following the link, which is what makes this check usable.
            if (attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                continue;
            }

            if (attributes.HasFlag(FileAttributes.Directory))
            {
                ScanDirectory(root, entry, files);
            }
            else
            {
                files.Add(Path.GetRelativePath(root, entry).Replace(Path.DirectorySeparatorChar, '/'));
            }
        }
    }

    /// <summary>
    /// Loads one tree object and parses its entries, in stored order.
    /// </summary>
    /// <exception cref="MyGitException">
    /// The object is missing, is not a tree, or does not parse.
    /// </exception>
    public static IReadOnlyList<TreeEntry> ReadTree(string hash)
    {
        var (type, content) = ReadObject(hash);

        if (type != GitObject.Tree)
        {
            throw new MyGitException($"object {hash} is a {type}, not a tree");
        }

        try
        {
            return Tree.Deserialize(content);
        }
        catch (InvalidDataException ex)
        {
            throw new MyGitException($"corrupt tree {hash}: {ex.Message}");
        }
    }

    /// <summary>
    /// Walks a tree and its subtrees, returning every file as a repo-root-relative,
    /// <c>/</c>-separated path mapped to its blob hash and mode.
    /// </summary>
    /// <remarks>
    /// The result has the same shape as the index, which is what makes the two directly
    /// comparable.
    /// </remarks>
    /// <exception cref="MyGitException">Any object in the tree is missing or malformed.</exception>
    public static IReadOnlyDictionary<string, TrackedFile> ReadTreeRecursive(string hash)
    {
        var files = new Dictionary<string, TrackedFile>(StringComparer.Ordinal);

        CollectTree(hash, prefix: string.Empty, files);

        return files;
    }

    private static void CollectTree(string hash, string prefix, Dictionary<string, TrackedFile> files)
    {
        foreach (var entry in ReadTree(hash))
        {
            var path = prefix.Length == 0 ? entry.Name : $"{prefix}/{entry.Name}";

            if (entry.Mode == Tree.DirectoryMode)
            {
                CollectTree(entry.Hash, path, files);
            }
            else
            {
                files[path] = new TrackedFile(entry.Hash, entry.Mode);
            }
        }
    }

    /// <summary>
    /// Loads a commit object and parses it.
    /// </summary>
    /// <exception cref="MyGitException">
    /// The object is missing, is not a commit, or does not parse.
    /// </exception>
    public static Commit ReadCommit(string hash)
    {
        var (type, content) = ReadObject(hash);

        if (type != GitObject.Commit)
        {
            throw new MyGitException($"object {hash} is a {type}, not a commit");
        }

        try
        {
            return Commit.Deserialize(content);
        }
        catch (InvalidDataException ex)
        {
            // Deserialize reports what is wrong; only this layer knows which object it was.
            throw new MyGitException($"corrupt commit {hash}: {ex.Message}");
        }
    }

    /// <summary>
    /// Reads the ref that <c>HEAD</c> points at, for example <c>refs/heads/main</c>.
    /// </summary>
    /// <exception cref="MyGitException">No repository, or HEAD is not a symbolic ref.</exception>
    public static string ReadHeadRef()
    {
        var root = Find();
        var text = ReadTextFile(HeadPath(root), "HEAD");

        if (!text.StartsWith(SymbolicRefPrefix, StringComparison.Ordinal))
        {
            // A bare hash here would be a detached HEAD. Rejecting beats half-supporting it.
            throw new MyGitException("corrupt HEAD");
        }

        var refPath = text[SymbolicRefPrefix.Length..].Trim();

        if (refPath.Length == 0 || !IsSafeRelativePath(refPath))
        {
            throw new MyGitException("corrupt HEAD");
        }

        return refPath;
    }

    /// <summary>
    /// Reads the hash a ref points at, or null when the ref does not exist yet - which is the
    /// state of <c>refs/heads/main</c> in a repository with no commits, not an error.
    /// </summary>
    /// <exception cref="MyGitException">No repository, or the ref does not hold a hash.</exception>
    public static string? ReadRef(string refPath)
    {
        var root = Find();
        var path = RefPath(root, refPath);

        if (!File.Exists(path))
        {
            return null;
        }

        // Only the trailing newline comes off: a stray '\r' or space must fail validation
        // rather than be tidied away.
        var hash = ReadTextFile(path, $"ref: {refPath}").TrimEnd('\n');

        if (!GitObject.IsValidHash(hash))
        {
            throw new MyGitException($"corrupt ref: {refPath}");
        }

        return hash;
    }

    /// <summary>
    /// Points a ref at <paramref name="hash"/>, creating intermediate directories.
    /// </summary>
    /// <exception cref="MyGitException">No repository, or the ref could not be written.</exception>
    public static void WriteRef(string refPath, string hash)
    {
        if (!GitObject.IsValidHash(hash))
        {
            throw new MyGitException($"refusing to point {refPath} at an invalid hash '{hash}'");
        }

        var root = Find();
        var path = RefPath(root, refPath);
        var directory = Path.GetDirectoryName(path)!;
        var temporary = Path.Combine(GitDir(root), $"tmp_ref_{Guid.NewGuid():N}");

        try
        {
            // refs/heads exists from init, but a branch name containing '/' adds a level.
            Directory.CreateDirectory(directory);

            File.WriteAllText(temporary, hash + '\n', Utf8NoBom);
            File.Move(temporary, path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new MyGitException($"cannot write ref {refPath}: {ex.Message}");
        }
        finally
        {
            TryDelete(temporary);
        }
    }

    /// <summary>The ref path for a branch name.</summary>
    internal static string BranchRef(string name) => $"refs/heads/{name}";

    /// <summary>
    /// Every branch in the repository, sorted in UTF-8 byte order.
    /// </summary>
    /// <remarks>
    /// Each ref is read rather than merely listed, so a corrupt one is reported by name instead
    /// of quietly disappearing from the listing.
    /// </remarks>
    /// <exception cref="MyGitException">No repository, or a ref does not hold a hash.</exception>
    public static IReadOnlyList<string> ListBranches()
    {
        var root = Find();
        var heads = HeadsDir(root);

        if (!Directory.Exists(heads))
        {
            return [];
        }

        var names = new List<string>();

        // AllDirectories because a branch name may contain '/', which is a directory on disk.
        foreach (var file in Directory.EnumerateFiles(heads, "*", SearchOption.AllDirectories))
        {
            var name = Path.GetRelativePath(heads, file).Replace(Path.DirectorySeparatorChar, '/');

            // Throws if the file does not hold a valid hash, naming the offending ref.
            ReadRef(BranchRef(name));

            names.Add(name);
        }

        names.Sort(static (left, right) => Utf8NameComparer.CompareNames(left, right));

        return names;
    }

    /// <summary>Whether a branch of this name exists.</summary>
    /// <exception cref="MyGitException">No repository, or the name is not usable.</exception>
    public static bool BranchExists(string name)
    {
        RequireValidBranchName(name);

        return File.Exists(RefPath(Find(), BranchRef(name)));
    }

    /// <summary>
    /// Whether a branch name is usable. A deliberate subset of <c>git check-ref-format</c>:
    /// enough to keep a name from escaping <c>refs/heads/</c> or confusing a shell, without
    /// reimplementing every rule Git has.
    /// </summary>
    public static bool IsValidBranchName(string name)
    {
        if (name.Length == 0 || name.StartsWith('/') || name.EndsWith('/') || name.Contains("//", StringComparison.Ordinal))
        {
            return false;
        }

        // Git rejects ".." anywhere, not only as a whole component. Accepting a name Git
        // refuses would be the one place mygit produces something Git cannot read.
        if (name.Contains("..", StringComparison.Ordinal))
        {
            return false;
        }

        foreach (var character in name)
        {
            if (char.IsControl(character) || char.IsWhiteSpace(character))
            {
                return false;
            }

            // Characters Git reserves for revision syntax, plus the Windows separator.
            if (character is '\\' or '~' or '^' or ':' or '?' or '*' or '[')
            {
                return false;
            }
        }

        foreach (var component in name.Split('/'))
        {
            // '.' and '..' would resolve outside refs/heads once joined onto a path.
            if (component is "." or ".." || component.EndsWith(".lock", StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    /// <exception cref="MyGitException">The name is not usable as a branch name.</exception>
    public static void RequireValidBranchName(string name)
    {
        if (!IsValidBranchName(name))
        {
            throw new MyGitException($"'{name}' is not a valid branch name");
        }
    }

    /// <summary>
    /// Rejects a branch name that cannot coexist with an existing one because a ref is a file
    /// and a file cannot also be a directory.
    /// </summary>
    /// <remarks>
    /// Both directions collide: creating <c>feature/deep</c> when <c>feature</c> is a ref file,
    /// and creating <c>topic</c> when <c>topic/deep</c> already made <c>topic</c> a directory.
    /// Without this the failure surfaces as an I/O error about a path the user never typed.
    /// </remarks>
    /// <exception cref="MyGitException">An existing branch is a path prefix of this name, or vice versa.</exception>
    public static void RequireNoBranchPathCollision(string name)
    {
        foreach (var existing in ListBranches())
        {
            if (name.StartsWith($"{existing}/", StringComparison.Ordinal))
            {
                throw new MyGitException($"cannot create branch '{name}': branch '{existing}' already exists");
            }

            if (existing.StartsWith($"{name}/", StringComparison.Ordinal))
            {
                throw new MyGitException($"cannot create branch '{name}': branch '{existing}' already exists beneath it");
            }
        }
    }

    /// <summary>
    /// Removes a branch, pruning any directories its name left empty.
    /// </summary>
    /// <returns>The commit the branch pointed at.</returns>
    /// <exception cref="MyGitException">The branch does not exist, or could not be removed.</exception>
    public static string DeleteBranch(string name)
    {
        RequireValidBranchName(name);

        var root = Find();
        var refPath = BranchRef(name);
        var path = RefPath(root, refPath);

        var target = ReadRef(refPath) ?? throw new MyGitException($"branch '{name}' not found");

        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new MyGitException($"cannot delete branch '{name}': {ex.Message}");
        }

        PruneEmptyDirectories(Path.GetDirectoryName(path)!, HeadsDir(root));

        return target;
    }

    /// <summary>
    /// Removes directories left empty by a deletion, stopping at <paramref name="stopAt"/>,
    /// which is never itself removed.
    /// </summary>
    private static void PruneEmptyDirectories(string directory, string stopAt)
    {
        var boundary = Path.TrimEndingDirectorySeparator(stopAt);

        for (var current = Path.TrimEndingDirectorySeparator(directory);
             current.Length > boundary.Length && current.StartsWith(boundary, StringComparison.Ordinal);
             current = Path.GetDirectoryName(current) ?? boundary)
        {
            try
            {
                if (Directory.EnumerateFileSystemEntries(current).Any())
                {
                    return;
                }

                Directory.Delete(current);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // An empty directory left behind is litter, not corruption.
                return;
            }
        }
    }

    /// <summary>The commit HEAD currently points at, or null in a repository with no commits.</summary>
    public static string? ResolveHead() => ReadRef(ReadHeadRef());

    private static string ReadTextFile(string path, string label)
    {
        try
        {
            return File.ReadAllText(path, Utf8NoBom);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new MyGitException($"cannot read {label}: {ex.Message}");
        }
    }

    // ---- path helpers: no other type builds a path ----

    internal static string GitDir(string root) => Path.Combine(root, GitDirName);

    internal static string ObjectsDir(string root) => Path.Combine(GitDir(root), "objects");

    /// <summary>Loose object location: <c>objects/&lt;first 2 hex&gt;/&lt;remaining 38&gt;</c>.</summary>
    internal static string ObjectPath(string root, string hash) =>
        Path.Combine(ObjectsDir(root), hash[..2], hash[2..]);

    internal static string IndexPath(string root) => Path.Combine(GitDir(root), "index");

    internal static string HeadPath(string root) => Path.Combine(GitDir(root), "HEAD");

    /// <summary>Resolves a slash-separated ref name such as <c>refs/heads/main</c>.</summary>
    internal static string RefPath(string root, string refName) =>
        Path.Combine([GitDir(root), .. refName.Split('/', StringSplitOptions.RemoveEmptyEntries)]);

    internal static string HeadsDir(string root) => RefPath(root, "refs/heads");

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A leftover temp file is litter, not corruption: never fail a write over it.
        }
    }

    private static string ResolvePath(string? path)
    {
        var candidate = string.IsNullOrWhiteSpace(path) ? "." : path;

        try
        {
            return Path.GetFullPath(candidate);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            throw new MyGitException($"invalid path: '{candidate}'");
        }
    }
}

/// <summary>
/// One staged file: a repo-root-relative, <c>/</c>-separated path, the blob it hashes to, and
/// its mode - <c>100644</c> or <c>100755</c>.
/// </summary>
public sealed record IndexEntry(string Path, string Hash, string Mode);

/// <summary>
/// A file as a snapshot records it: the blob it hashes to, and its mode - <c>100644</c> or
/// <c>100755</c>.
/// </summary>
/// <remarks>
/// Record equality compares both, so a change of mode alone is a change - which is how Git
/// reports <c>chmod +x</c> on a tracked file.
/// </remarks>
public readonly record struct TrackedFile(string Hash, string Mode);

/// <summary>
/// A failure caused by the user or their working tree: reported as one line, never a stack trace.
/// </summary>
public sealed class MyGitException(string message) : Exception(message);
