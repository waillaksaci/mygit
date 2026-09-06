namespace MyGit.Commands;

/// <summary>
/// Handles <c>mygit add &lt;file&gt;...</c>: stores each file as a blob and records it in the index.
/// </summary>
public static class AddCommand
{
    private const string Usage = "usage: mygit add <file>...";

    public static int Execute(string[] args)
    {
        if (args.Length == 0 || args.Any(static arg => arg.StartsWith('-')))
        {
            Console.Error.WriteLine(Usage);
            return 1;
        }

        // Pass 1: validate every path before the store is touched, so a bad argument
        // anywhere in the list stages nothing at all.
        var targets = new List<(string Given, string IndexPath)>(args.Length);
        foreach (var arg in args)
        {
            Repository.RequireWorkingFile(arg);
            targets.Add((arg, Repository.NormalizePath(arg)));
        }

        // Pass 2: every path is known good, so write the blobs.
        var staged = new List<IndexEntry>(targets.Count);
        foreach (var (given, indexPath) in targets)
        {
            var hash = Repository.WriteObject(GitObject.Blob, Repository.ReadWorkingFile(given));
            staged.Add(new IndexEntry(indexPath, hash));
        }

        // Pass 3: upsert by path - a re-add replaces its line - and write the index once.
        var entries = Repository.ReadIndex().ToDictionary(static entry => entry.Path, StringComparer.Ordinal);
        foreach (var entry in staged)
        {
            entries[entry.Path] = entry;
        }

        Repository.WriteIndex(entries.Values);

        return 0;
    }
}
