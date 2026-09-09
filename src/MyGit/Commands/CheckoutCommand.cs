namespace MyGit.Commands;

/// <summary>
/// Handles <c>mygit checkout &lt;branch&gt;</c>: makes the working tree, the index and HEAD
/// match another branch.
/// </summary>
/// <remarks>
/// The only command that writes to the working directory, and so the only one that can destroy
/// work. Everything is decided before anything is written.
/// </remarks>
public static class CheckoutCommand
{
    private const string Usage = "usage: mygit checkout <branch>";

    public static int Execute(string[] args)
    {
        if (args.Length != 1 || args[0].StartsWith('-'))
        {
            Console.Error.WriteLine(Usage);
            return 1;
        }

        var branch = args[0];
        Repository.RequireValidBranchName(branch);

        var target = Repository.ReadRef(Repository.BranchRef(branch))
            ?? throw new MyGitException($"pathspec '{branch}' did not match any branch known to mygit");

        var targetFiles = Repository.ReadTreeRecursive(Repository.ReadCommit(target).Tree);

        // Decide first: nothing below this point may run if the working tree is not safe.
        RequireSafe(targetFiles);

        var index = Repository.ReadIndex();

        // Tracked files the target does not have. Untracked files are left alone entirely -
        // they are not in the index, so they never appear here.
        foreach (var entry in index)
        {
            if (!targetFiles.ContainsKey(entry.Path))
            {
                Repository.DeleteWorkingFile(entry.Path);
            }
        }

        foreach (var (path, hash) in targetFiles)
        {
            var (_, contents) = Repository.ReadObject(hash);
            Repository.WriteWorkingFile(path, contents);
        }

        // The index must describe the tree that was just materialised. Without this, status
        // compares the new working tree against the old index and calls everything deleted.
        Repository.WriteIndex(targetFiles.Select(file => new IndexEntry(file.Key, file.Value)));

        // HEAD last: a failure above leaves it naming the branch we are still on.
        Repository.SetHead(Repository.BranchRef(branch));

        Console.WriteLine($"Switched to branch '{branch}'");

        return 0;
    }

    private static void RequireSafe(IReadOnlyDictionary<string, string> targetFiles)
    {
        var blocking = CheckoutSafety.BlockingPaths(Snapshot.Current(), targetFiles);

        if (blocking.Count > 0)
        {
            var paths = string.Join('\n', blocking.Select(path => $"        {path}"));

            throw new MyGitException($"your local changes would be overwritten by checkout:\n{paths}");
        }
    }
}
