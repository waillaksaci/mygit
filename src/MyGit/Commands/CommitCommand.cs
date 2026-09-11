using MyGit.Objects;

namespace MyGit.Commands;

/// <summary>
/// Handles <c>mygit commit -m &lt;message&gt;</c>.
/// </summary>
public static class CommitCommand
{
    private const string Usage = "usage: mygit commit -m <message>";

    public static int Execute(string[] args)
    {
        string? message = null;

        for (var i = 0; i < args.Length; i++)
        {
            if (args[i] != "-m" || message is not null || i + 1 >= args.Length)
            {
                Console.Error.WriteLine(Usage);
                return 1;
            }

            message = args[++i];
        }

        if (message is null)
        {
            Console.Error.WriteLine(Usage);
            return 1;
        }

        // Checked before anything is written: an empty index must not leave an empty tree
        // behind in the object store.
        if (Repository.ReadIndex().Count == 0)
        {
            throw new MyGitException("nothing to commit");
        }

        var tree = Repository.WriteTreeFromIndex();

        // Reading HEAD here rather than via ResolveHead gives the branch name for the summary
        // line, and fails on a corrupt HEAD before a commit object is written.
        var branch = Repository.ReadHeadRef();
        var parent = Repository.ReadRef(branch);

        var author = Signature.AuthorFromEnvironment();
        var committer = Signature.CommitterFromEnvironment(author);
        var commit = new Commit(tree, parent is null ? [] : [parent], author, committer, [], message);

        var hash = Repository.WriteObject(GitObject.Commit, Commit.Serialize(commit));

        // Last operation. Until this lands, HEAD still names the previous commit, so a failure
        // here leaves an unreferenced commit object rather than a repository pointing at nothing.
        Repository.WriteRef(branch, hash);

        var shortHash = hash[..7];
        var summary = message.Split('\n')[0];
        var branchName = branch.Split('/')[^1];

        Console.WriteLine($"[{branchName} {shortHash}] {summary}");

        return 0;
    }
}
