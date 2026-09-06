namespace MyGit.Commands;

/// <summary>
/// Handles <c>mygit write-tree</c>: turns the index into tree objects and prints the root's hash.
/// </summary>
public static class WriteTreeCommand
{
    private const string Usage = "usage: mygit write-tree";

    public static int Execute(string[] args)
    {
        if (args.Length != 0)
        {
            Console.Error.WriteLine(Usage);
            return 1;
        }

        Console.WriteLine(Repository.WriteTreeFromIndex());

        return 0;
    }
}
