namespace MyGit;

/// <summary>
/// Decides whether a checkout would destroy work that is not recorded anywhere.
/// </summary>
public static class CheckoutSafety
{
    /// <summary>
    /// The paths that make a checkout unsafe. An empty result means the checkout may proceed.
    /// </summary>
    /// <param name="status">The current gaps between HEAD, the index and the working directory.</param>
    /// <param name="target">The files of the tree being checked out, by path. Only the paths matter.</param>
    /// <remarks>
    /// <para>
    /// A tracked file with uncommitted changes blocks the checkout whether or not the target
    /// tree touches it. That is stricter than Git, which permits switching when the change
    /// cannot conflict, and the trade is deliberate: the simple rule is easy to state to a user
    /// and impossible to get subtly wrong.
    /// </para>
    /// <para>
    /// An untracked file blocks only when the target tree contains that same path, because only
    /// then would checkout write over it. Untracked files absent from the target are none of
    /// checkout's business - they are not written, not deleted, and not reported.
    /// </para>
    /// </remarks>
    public static IReadOnlyList<string> BlockingPaths<T>(
        StatusResult status,
        IReadOnlyDictionary<string, T> target)
    {
        var blocking = new HashSet<string>(StringComparer.Ordinal);

        foreach (var entry in status.Staged)
        {
            blocking.Add(entry.Path);
        }

        foreach (var entry in status.NotStaged)
        {
            blocking.Add(entry.Path);
        }

        foreach (var path in status.Untracked)
        {
            if (target.ContainsKey(path))
            {
                blocking.Add(path);
            }
        }

        var paths = blocking.ToList();
        paths.Sort(static (left, right) => Utf8NameComparer.CompareNames(left, right));

        return paths;
    }
}
