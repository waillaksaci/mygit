using MyGit.Commands;

namespace MyGit;

internal static class Program
{
    private static int Main(string[] args)
    {
        if (args.Length == 0)
        {
            PrintUsage();
            return 1;
        }

        return args[0] switch
        {
            "init" => InitCommand.Execute(args.Length > 1 ? args[1] : null),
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
              init [<path>]   Create an empty mygit repository
            """);
}
