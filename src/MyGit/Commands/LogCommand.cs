using System.Globalization;

namespace MyGit.Commands;

/// <summary>
/// Handles <c>mygit log</c>: walks first parents from HEAD back to the root commit.
/// </summary>
public static class LogCommand
{
    private const string Usage = "usage: mygit log";

    public static int Execute(string[] args)
    {
        if (args.Length != 0)
        {
            Console.Error.WriteLine(Usage);
            return 1;
        }

        var head = Repository.ResolveHead();

        if (head is null)
        {
            // A branch with no commits yet is an ordinary state, not a broken repository.
            var branch = Repository.ReadHeadRef().Split('/')[^1];
            throw new MyGitException($"your current branch '{branch}' does not have any commits yet");
        }

        // Content addressing makes a cycle unconstructible, but a hand-made object should
        // produce an error rather than an unbounded walk.
        var visited = new HashSet<string>(StringComparer.Ordinal);

        for (string? hash = head; hash is not null;)
        {
            if (!visited.Add(hash))
            {
                throw new MyGitException("cycle detected in commit history");
            }

            var commit = Repository.ReadCommit(hash);

            if (visited.Count > 1)
            {
                Console.WriteLine();
            }

            Print(hash, commit);

            // First parent only: on a merge that follows the branch that was merged into.
            hash = commit.Parents.Count > 0 ? commit.Parents[0] : null;
        }

        return 0;
    }

    private static void Print(string hash, Objects.Commit commit)
    {
        Console.WriteLine($"commit {hash}");
        Console.WriteLine($"Author: {commit.Author.Name} <{commit.Author.Email}>");
        Console.WriteLine($"Date:   {commit.Author.When.ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture)}");
        Console.WriteLine();

        foreach (var line in commit.Message.TrimEnd('\n').Split('\n'))
        {
            Console.WriteLine($"    {line}");
        }
    }
}
