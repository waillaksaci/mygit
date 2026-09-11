using MyGit.Objects;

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
    public static IReadOnlyDictionary<string, TrackedFile> Head()
    {
        var head = Repository.ResolveHead();

        return head is null
            ? new Dictionary<string, TrackedFile>(StringComparer.Ordinal)
            : Repository.ReadTreeRecursive(Repository.ReadCommit(head).Tree);
    }

    public static IReadOnlyDictionary<string, TrackedFile> Index() =>
        Repository.ReadIndex().ToDictionary(
            entry => entry.Path,
            entry => new TrackedFile(entry.Hash, entry.Mode),
            StringComparer.Ordinal);

    /// <summary>
    /// Working files by path, hashed as blobs, with the mode Git would record for each.
    /// Nothing is written: the index carries no stat data, so every tracked file is re-hashed
    /// on every call.
    /// </summary>
    /// <param name="index">
    /// Supplies the mode where the filesystem cannot - Windows has no executable bit - so a
    /// file there keeps the mode it was staged with instead of reading as a change.
    /// </param>
    public static IReadOnlyDictionary<string, TrackedFile> WorkingDirectory(IReadOnlyDictionary<string, TrackedFile> index)
    {
        var files = new Dictionary<string, TrackedFile>(StringComparer.Ordinal);

        foreach (var path in Repository.ScanWorkingDirectory())
        {
            if (Repository.TryReadWorkingFileFromRoot(path, out var contents))
            {
                var mode = Repository.WorkingFileModeFromRoot(path)
                    ?? (index.TryGetValue(path, out var staged) ? staged.Mode : Tree.FileMode);

                files[path] = new TrackedFile(GitObject.ComputeHash(GitObject.Blob, contents), mode);
            }
        }

        return files;
    }

    public static StatusResult Current()
    {
        var index = Index();

        return Status.Compare(Head(), index, WorkingDirectory(index));
    }
}
