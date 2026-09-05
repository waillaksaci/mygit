using System.Globalization;

namespace MyGit.Commands;

/// <summary>
/// Handles <c>mygit cat-file [-t|-s|-p] &lt;hash&gt;</c>. Bare <c>cat-file &lt;hash&gt;</c> means <c>-p</c>.
/// </summary>
public static class CatFileCommand
{
    private const string Usage = "usage: mygit cat-file [-t|-s|-p] <hash>";

    private enum Mode { Print, Type, Size }

    public static int Execute(string[] args)
    {
        var mode = Mode.Print;
        string? hash = null;

        foreach (var arg in args)
        {
            switch (arg)
            {
                case "-p":
                    mode = Mode.Print;
                    break;
                case "-t":
                    mode = Mode.Type;
                    break;
                case "-s":
                    mode = Mode.Size;
                    break;
                default:
                    if (arg.StartsWith('-') || hash is not null)
                    {
                        Console.Error.WriteLine(Usage);
                        return 1;
                    }

                    hash = arg;
                    break;
            }
        }

        if (hash is null)
        {
            Console.Error.WriteLine(Usage);
            return 1;
        }

        // Hash validation happens inside ReadObject: there is one gate, and this is not it.
        var (type, content) = Repository.ReadObject(hash);

        switch (mode)
        {
            case Mode.Type:
                Console.WriteLine(type);
                break;

            case Mode.Size:
                Console.WriteLine(content.Length.ToString(CultureInfo.InvariantCulture));
                break;

            default:
                // Raw bytes, byte for byte: no newline, no encoder, nothing between the
                // object and the pipe.
                using (var stdout = Console.OpenStandardOutput())
                {
                    stdout.Write(content);
                }

                break;
        }

        return 0;
    }
}
