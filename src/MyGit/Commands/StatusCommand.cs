namespace MyGit.Commands;

/// <summary>
/// Handles <c>mygit status</c>: the gaps between HEAD, the index and the working directory.
/// </summary>
/// <remarks>
/// The index carries no stat data, so there is no cheap staleness check: every tracked file is
/// re-hashed on every run. That is the cost of the plain-text index format, and it is fine at
/// this scale.
/// </remarks>
public static class StatusCommand
{
    private const string Usage = "usage: mygit status";

    public static int Execute(string[] args)
    {
        if (args.Length != 0)
        {
            Console.Error.WriteLine(Usage);
            return 1;
        }

        var branch = Repository.ReadHeadRef();
        var head = Repository.ResolveHead();

        var committed = head is null
            ? new Dictionary<string, string>(StringComparer.Ordinal)
            : (IReadOnlyDictionary<string, string>)Repository.ReadTreeRecursive(Repository.ReadCommit(head).Tree);

        var index = Repository.ReadIndex().ToDictionary(entry => entry.Path, entry => entry.Hash, StringComparer.Ordinal);

        var workingDirectory = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var path in Repository.ScanWorkingDirectory())
        {
            if (Repository.TryReadWorkingFileFromRoot(path, out var contents))
            {
                workingDirectory[path] = GitObject.ComputeHash(GitObject.Blob, contents);
            }
        }

        Report(branch.Split('/')[^1], head is null, Status.Compare(committed, index, workingDirectory));

        // status answers a question; it does not pass or fail.
        return 0;
    }

    private static void Report(string branch, bool unborn, StatusResult status)
    {
        Console.WriteLine($"On branch {branch}");

        if (unborn)
        {
            Console.WriteLine();
            Console.WriteLine("No commits yet");
        }

        Section("Changes to be committed:", status.Staged);
        Section("Changes not staged for commit:", status.NotStaged);

        if (status.Untracked.Count > 0)
        {
            Console.WriteLine();
            Console.WriteLine("Untracked files:");

            foreach (var path in status.Untracked)
            {
                Console.WriteLine($"        {path}");
            }
        }

        if (status.IsClean)
        {
            Console.WriteLine();
            Console.WriteLine("nothing to commit, working tree clean");
        }
    }

    private static void Section(string heading, IReadOnlyList<StatusEntry> entries)
    {
        if (entries.Count == 0)
        {
            return;
        }

        Console.WriteLine();
        Console.WriteLine(heading);

        foreach (var entry in entries)
        {
            var label = entry.Change switch
            {
                StatusChange.Added => "new file:",
                StatusChange.Deleted => "deleted: ",
                _ => "modified:",
            };

            Console.WriteLine($"        {label}   {entry.Path}");
        }
    }
}
