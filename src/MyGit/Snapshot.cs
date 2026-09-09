namespace MyGit;

/// <summary>
/// Gathers the three snapshots that <c>status</c> and <c>checkout</c> both compare.
/// </summary>
/// <remarks>
/// Not pure - it reads objects and the working tree. <see cref="Status.Compare"/> stays pure by
/// taking the results as arguments; this is the piece that goes to disk to produce them.
/// </remarks>
internal static class Snapshot
{
    /// <summary>HEAD's tree, flattened. Empty when the branch has no commits yet.</summary>
    public static IReadOnlyDictionary<string, string> Head()
    {
        var head = Repository.ResolveHead();

        return head is null
            ? new Dictionary<string, string>(StringComparer.Ordinal)
            : Repository.ReadTreeRecursive(Repository.ReadCommit(head).Tree);
    }

    public static IReadOnlyDictionary<string, string> Index() =>
        Repository.ReadIndex().ToDictionary(entry => entry.Path, entry => entry.Hash, StringComparer.Ordinal);

    /// <summary>
    /// Working files by path, hashed as blobs. Nothing is written: the index carries no stat
    /// data, so every tracked file is re-hashed on every call.
    /// </summary>
    public static IReadOnlyDictionary<string, string> WorkingDirectory()
    {
        var files = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var path in Repository.ScanWorkingDirectory())
        {
            if (Repository.TryReadWorkingFileFromRoot(path, out var contents))
            {
                files[path] = GitObject.ComputeHash(GitObject.Blob, contents);
            }
        }

        return files;
    }

    public static StatusResult Current() => Status.Compare(Head(), Index(), WorkingDirectory());
}
