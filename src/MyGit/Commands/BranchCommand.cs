namespace MyGit.Commands;

/// <summary>
/// Handles <c>mygit branch</c>, <c>mygit branch &lt;name&gt;</c> and
/// <c>mygit branch -d &lt;name&gt;</c>.
/// </summary>
public static class BranchCommand
{
    private const string Usage = "usage: mygit branch [-d] [<name>]";

    public static int Execute(string[] args)
    {
        switch (args.Length)
        {
            case 0:
                return List();

            case 1 when !args[0].StartsWith('-'):
                return Create(args[0]);

            case 2 when args[0] == "-d":
                return Delete(args[1]);

            default:
                Console.Error.WriteLine(Usage);
                return 1;
        }
    }

    private static int List()
    {
        var current = Repository.ReadHeadRef();

        foreach (var name in Repository.ListBranches())
        {
            // Compared as full ref paths, so a branch named "x/main" is not mistaken for "main".
            var marker = Repository.BranchRef(name) == current ? '*' : ' ';

            Console.WriteLine($"{marker} {name}");
        }

        return 0;
    }

    private static int Create(string name)
    {
        Repository.RequireValidBranchName(name);

        var current = Repository.ReadHeadRef();
        var head = Repository.ReadRef(current);

        if (head is null)
        {
            // Git names the branch it could not resolve, which is the current one, not the new one.
            throw new MyGitException($"not a valid object name: '{current.Split('/')[^1]}'");
        }

        if (Repository.BranchExists(name))
        {
            throw new MyGitException($"a branch named '{name}' already exists");
        }

        Repository.RequireNoBranchPathCollision(name);

        Repository.WriteRef(Repository.BranchRef(name), head);

        // Creating a branch does not switch to it, same as Git.
        return 0;
    }

    private static int Delete(string name)
    {
        Repository.RequireValidBranchName(name);

        if (Repository.BranchRef(name) == Repository.ReadHeadRef())
        {
            throw new MyGitException($"cannot delete branch '{name}': it is currently checked out");
        }

        var target = Repository.DeleteBranch(name);

        Console.WriteLine($"Deleted branch {name} (was {target[..7]}).");

        return 0;
    }
}
