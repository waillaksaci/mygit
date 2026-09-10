using MyGit.Commands;

namespace MyGit;

internal static class Program
{
    private static int Main(string[] args)
    {
        try
        {
            return Dispatch(args);
        }
        catch (MyGitException ex)
        {
            Console.Error.WriteLine($"fatal: {ex.Message}");
            return 1;
        }
    }

    private static int Dispatch(string[] args)
    {
        if (args.Length == 0)
        {
            PrintUsage();
            return 1;
        }

        return args[0] switch
        {
            "init" => InitCommand.Execute(args.Length > 1 ? args[1] : null),
            "hash-object" => HashObjectCommand.Execute(args[1..]),
            "cat-file" => CatFileCommand.Execute(args[1..]),
            "add" => AddCommand.Execute(args[1..]),
            "write-tree" => WriteTreeCommand.Execute(args[1..]),
            "commit" => CommitCommand.Execute(args[1..]),
            "log" => LogCommand.Execute(args[1..]),
            "status" => StatusCommand.Execute(args[1..]),
            "branch" => BranchCommand.Execute(args[1..]),
            "checkout" => CheckoutCommand.Execute(args[1..]),
            "diff" => DiffCommand.Execute(args[1..]),
            _ => UnknownCommand(args[0]),
        };
    }

    private static int UnknownCommand(string command)
    {
        Console.Error.WriteLine($"mygit: '{command}' is not a mygit command.");
        PrintUsage();
        return 1;
    }

    private static void PrintUsage() =>
        Console.WriteLine("""
            usage: mygit <command> [<args>]

            Commands:
              init [<path>]              Create an empty mygit repository
              hash-object [-w] <file>    Print a file's object hash, -w also stores it
              cat-file [-t|-s|-p] <hash> Print an object's type, size, or content
              add <file>...              Stage files' contents
              write-tree                 Write the index out as tree objects
              commit -m <message>        Record the index as a new commit
              log                        Show commit history from HEAD
              status                     Show staged, unstaged and untracked changes
              branch [-d] [<name>]       List, create, or delete branches
              checkout <branch>          Switch to a branch
              diff [--staged|<a> <b>]    Show changes as a unified diff
            """);
}
