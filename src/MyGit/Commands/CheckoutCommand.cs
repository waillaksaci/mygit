using MyGit.Objects;

namespace MyGit.Commands;

/// <summary>
/// Handles <c>mygit checkout &lt;branch&gt;</c>: makes the working tree, the index and HEAD
/// match another branch.
/// </summary>
/// <remarks>
/// The only command that writes to the working directory, and so the only one that can destroy
/// work. Every refusal that can be decided up front - unsafe local changes, a link in the way, a
/// tree that does not parse - is decided before anything is written. It is not atomic: blobs are
/// read and files written one at a time, so a missing blob or an I/O error partway through leaves
/// the files already written switched, with the index and HEAD still on the old branch.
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

        // Tracked files the target does not have. Untracked files are left alone entirely -
        // they are not in the index, so they never appear here.
        var removals = Repository.ReadIndex()
            .Select(entry => entry.Path)
            .Where(path => !targetFiles.ContainsKey(path))
            .ToList();

        // WriteWorkingFile and DeleteWorkingFile refuse links themselves, but finding one there
        // would stop the checkout halfway: some files switched, the index and HEAD not. Every
        // path is checked here first so a link refuses the checkout before anything changes.
        foreach (var path in removals.Concat(targetFiles.Keys))
        {
            if (Repository.FindLinkedComponent(path) is { } link)
            {
                throw new MyGitException($"refusing to check out '{branch}': '{link}' is a symbolic link");
            }
        }

        foreach (var path in removals)
        {
            Repository.DeleteWorkingFile(path);
        }

        foreach (var (path, file) in targetFiles)
        {
            var (_, contents) = Repository.ReadObject(file.Hash);
            Repository.WriteWorkingFile(path, contents, executable: file.Mode == Tree.ExecutableMode);
        }

        // The index must describe the tree that was just materialised. Without this, status
        // compares the new working tree against the old index and calls everything deleted.
        Repository.WriteIndex(targetFiles.Select(file => new IndexEntry(file.Key, file.Value.Hash, file.Value.Mode)));

        // HEAD last: a failure above leaves it naming the branch we are still on.
        Repository.SetHead(Repository.BranchRef(branch));

        Console.WriteLine($"Switched to branch '{branch}'");

        return 0;
    }

    private static void RequireSafe(IReadOnlyDictionary<string, TrackedFile> targetFiles)
    {
        var blocking = CheckoutSafety.BlockingPaths(Snapshot.Current(), targetFiles);

        if (blocking.Count > 0)
        {
            var paths = string.Join('\n', blocking.Select(path => $"        {path}"));

            throw new MyGitException($"your local changes would be overwritten by checkout:\n{paths}");
        }
    }
}
