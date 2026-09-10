namespace MyGit.Commands;

/// <summary>
/// Handles <c>mygit diff</c>, <c>mygit diff --staged</c> and
/// <c>mygit diff &lt;commit&gt; &lt;commit&gt;</c>.
/// </summary>
public static class DiffCommand
{
    private const string Usage = "usage: mygit diff [--staged | <commit> <commit>]";

    public static int Execute(string[] args)
    {
        IReadOnlyDictionary<string, string> before;
        IReadOnlyDictionary<string, string> after;

        // Only the working tree holds content that is not in the object store.
        var afterIsWorkingTree = false;

        switch (args.Length)
        {
            case 0:
                before = Snapshot.Index();

                // Tracked paths only. An untracked file is not a change to anything the index
                // knows about, so it belongs to status, not diff - which is what Git does.
                after = Tracked(Snapshot.WorkingDirectory(), before);
                afterIsWorkingTree = true;
                break;

            case 1 when args[0] is "--staged" or "--cached":
                before = Snapshot.Head();
                after = Snapshot.Index();
                break;

            case 2 when !args[0].StartsWith('-') && !args[1].StartsWith('-'):
                before = TreeOf(args[0]);
                after = TreeOf(args[1]);
                break;

            default:
                Console.Error.WriteLine(Usage);
                return 1;
        }

        foreach (var path in Paths(before, after))
        {
            before.TryGetValue(path, out var oldHash);
            after.TryGetValue(path, out var newHash);

            // Unchanged files are the overwhelming majority; comparing hashes skips them
            // without reading a byte.
            if (oldHash == newHash)
            {
                continue;
            }

            var oldText = DiffText.FromBytes(oldHash is null ? [] : Repository.ReadObject(oldHash).Content);
            var newText = DiffText.FromBytes(newHash is null ? [] : ReadAfter(path, newHash, afterIsWorkingTree));

            Console.Write(UnifiedDiff.Format(
                oldHash is null ? null : path,
                newHash is null ? null : path,
                oldText,
                newText));
        }

        // diff reports; it does not judge.
        return 0;
    }

    /// <summary>Restricts a working-tree snapshot to the paths the index tracks.</summary>
    private static IReadOnlyDictionary<string, string> Tracked(
        IReadOnlyDictionary<string, string> workingDirectory,
        IReadOnlyDictionary<string, string> index)
    {
        var tracked = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var (path, hash) in workingDirectory)
        {
            if (index.ContainsKey(path))
            {
                tracked[path] = hash;
            }
        }

        return tracked;
    }

    /// <summary>
    /// Reads the "after" side, which is a working-tree file rather than a stored object when
    /// the comparison is against the working directory: those blobs were hashed, not written.
    /// </summary>
    private static byte[] ReadAfter(string path, string hash, bool fromWorkingTree)
    {
        if (!fromWorkingTree)
        {
            return Repository.ReadObject(hash).Content;
        }

        return Repository.TryReadWorkingFileFromRoot(path, out var contents) ? contents : [];
    }

    private static IReadOnlyDictionary<string, string> TreeOf(string revision) =>
        Repository.ReadTreeRecursive(Repository.ReadCommit(ResolveCommit(revision)).Tree);

    /// <summary>
    /// Accepts a full object id or a branch name. There is no revision syntax beyond that.
    /// </summary>
    private static string ResolveCommit(string revision)
    {
        if (GitObject.IsValidHash(revision))
        {
            return revision;
        }

        if (Repository.IsValidBranchName(revision) && Repository.ReadRef(Repository.BranchRef(revision)) is { } head)
        {
            return head;
        }

        throw new MyGitException($"ambiguous argument '{revision}': unknown revision");
    }

    private static IEnumerable<string> Paths(
        IReadOnlyDictionary<string, string> before,
        IReadOnlyDictionary<string, string> after)
    {
        var paths = before.Keys.Union(after.Keys, StringComparer.Ordinal).ToList();
        paths.Sort(static (left, right) => Utf8NameComparer.CompareNames(left, right));

        return paths;
    }
}
