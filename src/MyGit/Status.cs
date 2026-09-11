namespace MyGit;

/// <summary>How a path differs between two snapshots.</summary>
public enum StatusChange
{
    Added,
    Modified,
    Deleted,
}

/// <summary>One path and the way it changed.</summary>
public sealed record StatusEntry(string Path, StatusChange Change);

/// <summary>
/// The two gaps between the three snapshots a repository holds: HEAD's tree, the index, and
/// the working directory.
/// </summary>
/// <param name="Staged">Index against HEAD - what a commit would record.</param>
/// <param name="NotStaged">Working directory against the index - what a commit would miss.</param>
/// <param name="Untracked">On disk and not in the index at all.</param>
public sealed record StatusResult(
    IReadOnlyList<StatusEntry> Staged,
    IReadOnlyList<StatusEntry> NotStaged,
    IReadOnlyList<string> Untracked)
{
    public bool IsClean => Staged.Count == 0 && NotStaged.Count == 0 && Untracked.Count == 0;
}

/// <summary>
/// Compares the three snapshots a repository holds.
/// </summary>
public static class Status
{
    /// <summary>
    /// Compares the three snapshots. A pure function over three maps of path to what identifies a
    /// file - its blob hash and mode in mygit, where a change to either is a change - so every
    /// case is reachable without building a repository on disk.
    /// </summary>
    /// <remarks>
    /// The staged and not-staged comparisons are independent passes, not branches of one
    /// decision. A file staged as modified and then modified again on disk belongs in both
    /// lists, exactly as Git reports it; writing this as if/else would report only the first.
    /// An empty <paramref name="head"/> is the no-commits-yet case, not an error - everything
    /// in the index then reads as newly added.
    /// </remarks>
    public static StatusResult Compare<T>(
        IReadOnlyDictionary<string, T> head,
        IReadOnlyDictionary<string, T> index,
        IReadOnlyDictionary<string, T> workingDirectory)
        where T : IEquatable<T>
    {
        var staged = new List<StatusEntry>();

        foreach (var path in head.Keys.Union(index.Keys, StringComparer.Ordinal))
        {
            var inHead = head.TryGetValue(path, out var committed);
            var inIndex = index.TryGetValue(path, out var stagedHash);

            if (!inHead)
            {
                staged.Add(new StatusEntry(path, StatusChange.Added));
            }
            else if (!inIndex)
            {
                staged.Add(new StatusEntry(path, StatusChange.Deleted));
            }
            else if (!EqualityComparer<T>.Default.Equals(committed, stagedHash))
            {
                staged.Add(new StatusEntry(path, StatusChange.Modified));
            }
        }

        var notStaged = new List<StatusEntry>();
        var untracked = new List<string>();

        foreach (var (path, onDisk) in workingDirectory)
        {
            if (!index.TryGetValue(path, out var stagedHash))
            {
                untracked.Add(path);
            }
            else if (!EqualityComparer<T>.Default.Equals(stagedHash, onDisk))
            {
                notStaged.Add(new StatusEntry(path, StatusChange.Modified));
            }
        }

        foreach (var path in index.Keys)
        {
            if (!workingDirectory.ContainsKey(path))
            {
                notStaged.Add(new StatusEntry(path, StatusChange.Deleted));
            }
        }

        Sort(staged);
        Sort(notStaged);
        untracked.Sort(static (left, right) => Utf8NameComparer.CompareNames(left, right));

        return new StatusResult(staged, notStaged, untracked);
    }

    private static void Sort(List<StatusEntry> entries) =>
        entries.Sort(static (left, right) => Utf8NameComparer.CompareNames(left.Path, right.Path));
}
