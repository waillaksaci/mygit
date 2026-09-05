using System.Diagnostics.CodeAnalysis;

namespace MyGit;

/// <summary>
/// Owns every filesystem detail of a mygit repository: the only type that names a path
/// or calls <c>File.*</c> / <c>Directory.*</c>.
/// </summary>
public static class Repository
{
    public const string GitDirName = ".mygit";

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
/// A failure caused by the user or their working tree: reported as one line, never a stack trace.
/// </summary>
public sealed class MyGitException(string message) : Exception(message);
