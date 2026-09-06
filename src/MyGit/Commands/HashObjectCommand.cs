namespace MyGit.Commands;

/// <summary>
/// Handles <c>mygit hash-object [-w] &lt;file&gt;</c>: prints a file's blob hash, and with
/// <c>-w</c> stores the object as well.
/// </summary>
public static class HashObjectCommand
{
    private const string Usage = "usage: mygit hash-object [-w] <file>";

    public static int Execute(string[] args)
    {
        var write = false;
        string? file = null;

        foreach (var arg in args)
        {
            if (arg == "-w")
            {
                write = true;
            }
            else if (arg.StartsWith('-') || file is not null)
            {
                Console.Error.WriteLine(Usage);
                return 1;
            }
            else
            {
                file = arg;
            }
        }

        if (file is null)
        {
            Console.Error.WriteLine(Usage);
            return 1;
        }

        var content = Repository.ReadWorkingFile(file);

        // Without -w no repository is needed: hashing is a pure function of the bytes.
        Console.WriteLine(write
            ? Repository.WriteObject(GitObject.Blob, content)
            : GitObject.ComputeHash(GitObject.Blob, content));

        return 0;
    }
}
