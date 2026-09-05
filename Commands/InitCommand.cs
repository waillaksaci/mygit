namespace MyGit.Commands;

/// <summary>
/// Handles <c>mygit init [path]</c>.
/// </summary>
public static class InitCommand
{
    public static int Execute(string? path = null)
    {
        var (gitDir, alreadyExisted) = Repository.Init(path);

        var verb = alreadyExisted ? "Reinitialized existing" : "Initialized empty";
        Console.WriteLine($"{verb} MyGit repository in {gitDir}");

        return 0;
    }
}
