using System.Globalization;
using System.Text;

namespace MyGit.Objects;

/// <summary>
/// Who did something, and when: rendered as <c>Name &lt;email&gt; &lt;unix seconds&gt; &lt;+hhmm&gt;</c>.
/// </summary>
public sealed record Signature(string Name, string Email, DateTimeOffset When)
{
    public override string ToString() =>
        $"{Name} <{Email}> {When.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture)} {FormatOffset(When.Offset)}";

    private const string DefaultName = "MyGit User";
    private const string DefaultEmail = "mygit@localhost";

    /// <summary>
    /// Builds the signature for a new commit from <c>MYGIT_AUTHOR_NAME</c>,
    /// <c>MYGIT_AUTHOR_EMAIL</c> and <c>MYGIT_AUTHOR_DATE</c>, falling back to defaults.
    /// </summary>
    /// <remarks>
    /// The date override exists so commit hashes are reproducible and can be compared against
    /// real Git: <c>MYGIT_AUTHOR_DATE</c> takes the same <c>&lt;unix seconds&gt; &lt;+hhmm&gt;</c>
    /// form as <c>GIT_AUTHOR_DATE</c>, so one value can be handed to both tools.
    /// </remarks>
    /// <exception cref="MyGitException">MYGIT_AUTHOR_DATE is set but unparseable.</exception>
    public static Signature FromEnvironment()
    {
        var name = Environment.GetEnvironmentVariable("MYGIT_AUTHOR_NAME");
        var email = Environment.GetEnvironmentVariable("MYGIT_AUTHOR_EMAIL");
        var date = Environment.GetEnvironmentVariable("MYGIT_AUTHOR_DATE");

        return new Signature(
            string.IsNullOrWhiteSpace(name) ? DefaultName : name,
            string.IsNullOrWhiteSpace(email) ? DefaultEmail : email,
            ResolveWhen(date));
    }

    private static DateTimeOffset ResolveWhen(string? date)
    {
        if (string.IsNullOrWhiteSpace(date))
        {
            return DateTimeOffset.Now;
        }

        // A malformed date must not quietly become "now": the resulting commit hash would
        // differ from Git's, and the mismatch would look like a serialisation bug.
        if (!TryParseDate(date.Trim(), out var when))
        {
            throw new MyGitException($"invalid MYGIT_AUTHOR_DATE '{date}': expected '<unix seconds> <+hhmm>'");
        }

        return when;
    }

    private static bool TryParseDate(string date, out DateTimeOffset when)
    {
        when = default;

        var parts = date.Split(' ');
        if (parts.Length != 2)
        {
            return false;
        }

        if (!long.TryParse(parts[0], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var seconds))
        {
            return false;
        }

        var zone = parts[1];
        if (zone.Length != 5 || (zone[0] != '+' && zone[0] != '-'))
        {
            return false;
        }

        if (!int.TryParse(zone.AsSpan(1, 2), NumberStyles.None, CultureInfo.InvariantCulture, out var hours) ||
            !int.TryParse(zone.AsSpan(3, 2), NumberStyles.None, CultureInfo.InvariantCulture, out var minutes) ||
            minutes > 59)
        {
            return false;
        }

        var offset = new TimeSpan(hours, minutes, 0);
        if (zone[0] == '-')
        {
            offset = -offset;
        }

        try
        {
            when = DateTimeOffset.FromUnixTimeSeconds(seconds).ToOffset(offset);
        }
        catch (ArgumentOutOfRangeException)
        {
            // Seconds outside DateTimeOffset's range, or an offset beyond +/-14:00.
            return false;
        }

        return true;
    }

    /// <summary>Four digits, no colon: <c>+0300</c>, <c>-0330</c>.</summary>
    private static string FormatOffset(TimeSpan offset)
    {
        var magnitude = offset.Duration();

        return string.Create(
            CultureInfo.InvariantCulture,
            $"{(offset < TimeSpan.Zero ? '-' : '+')}{magnitude.Hours:00}{magnitude.Minutes:00}");
    }
}

/// <summary>
/// A commit object's contents. <see cref="Parents"/> is empty for a root commit, which emits
/// no <c>parent</c> line at all - not a zero hash, not a blank line.
/// </summary>
public sealed record Commit(
    string Tree,
    IReadOnlyList<string> Parents,
    Signature Author,
    Signature Committer,
    string Message)
{
    /// <summary>
    /// Packs the commit body. The <c>commit &lt;length&gt;\0</c> wrapper is
    /// <see cref="GitObject.Serialize"/>'s job.
    /// </summary>
    /// <exception cref="InvalidDataException">A referenced hash is not a valid object id.</exception>
    public static byte[] Serialize(Commit commit)
    {
        if (!GitObject.IsValidHash(commit.Tree))
        {
            throw new InvalidDataException($"commit references an invalid tree '{commit.Tree}'");
        }

        using var body = new MemoryStream();

        WriteLine(body, $"tree {commit.Tree}");

        foreach (var parent in commit.Parents)
        {
            if (!GitObject.IsValidHash(parent))
            {
                throw new InvalidDataException($"commit references an invalid parent '{parent}'");
            }

            WriteLine(body, $"parent {parent}");
        }

        WriteLine(body, $"author {commit.Author}");
        WriteLine(body, $"committer {commit.Committer}");

        // The blank line that ends the headers.
        body.WriteByte((byte)'\n');

        var message = Encoding.UTF8.GetBytes(commit.Message);
        body.Write(message);

        // Exactly one terminating newline: added when missing, never doubled. Checking the
        // encoded bytes rather than the string also covers an empty message.
        if (message.Length == 0 || message[^1] != (byte)'\n')
        {
            body.WriteByte((byte)'\n');
        }

        return body.ToArray();
    }

    private static void WriteLine(Stream body, string line)
    {
        body.Write(Encoding.UTF8.GetBytes(line));
        body.WriteByte((byte)'\n');
    }
}
