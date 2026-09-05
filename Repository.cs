namespace MyGit;

/// <summary>
/// Owns every filesystem detail of a mygit repository.
/// Commands talk to this class; they never touch <c>System.IO</c> themselves.
/// </summary>
public static class Repository
{
    public const string GitDirName = ".mygit";

    private const string DefaultBranch = "main";
    private const string HeadContent = $"ref: refs/heads/{DefaultBranch}\n";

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
        var workTree = ResolvePath(path);

        if (File.Exists(workTree))
        {
            throw new MyGitException($"cannot init in '{workTree}': not a directory");
        }

        var gitDir = Path.Combine(workTree, GitDirName);
        var alreadyExisted = Directory.Exists(gitDir);

        try
        {
            Directory.CreateDirectory(gitDir);
            Directory.CreateDirectory(Path.Combine(gitDir, "objects"));
            Directory.CreateDirectory(Path.Combine(gitDir, "refs", "heads"));

            // A reinit keeps whatever branch HEAD already points at.
            var headPath = Path.Combine(gitDir, "HEAD");
            if (!File.Exists(headPath))
            {
                File.WriteAllText(headPath, HeadContent);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new MyGitException($"cannot init in '{workTree}': {ex.Message}");
        }

        return (gitDir + Path.DirectorySeparatorChar, alreadyExisted);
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
