using MyGit.Objects;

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
            // Path policy before the filesystem: '.git' is refused as repository metadata
            // whether it happens to be a file or a directory, not as "a directory".
            var indexPath = Repository.NormalizePath(arg);

            // Reading follows links. A path through one would stage whatever the link points
            // at, outside the repository included, and a link itself would be stored as its
            // target's content under 100644 - a file Git would say is not there.
            if (Repository.FindLinkedComponent(indexPath) is { } link)
            {
                throw new MyGitException(link == indexPath
                    ? $"'{arg}' is a symbolic link (not supported)"
                    : $"'{arg}' is beyond a symbolic link '{link}'");
            }

            Repository.RequireWorkingFile(arg);
            targets.Add((arg, indexPath));
        }

        var entries = Repository.ReadIndex().ToDictionary(static entry => entry.Path, StringComparer.Ordinal);

        // Pass 2: every path is known good, so write the blobs.
        var staged = new List<IndexEntry>(targets.Count);
        foreach (var (given, indexPath) in targets)
        {
            var hash = Repository.WriteObject(GitObject.Blob, Repository.ReadWorkingFile(given));

            // Where the filesystem has no executable bit, a re-add keeps the mode already
            // staged rather than demoting an executable to 100644 - what Git does with
            // core.fileMode off.
            var mode = Repository.WorkingFileMode(given)
                ?? (entries.TryGetValue(indexPath, out var previous) ? previous.Mode : Tree.FileMode);

            staged.Add(new IndexEntry(indexPath, hash, mode));
        }

        // Pass 3: upsert by path - a re-add replaces its line - and write the index once.
        foreach (var entry in staged)
        {
            entries[entry.Path] = entry;
        }

        Repository.WriteIndex(entries.Values);

        return 0;
    }
}
