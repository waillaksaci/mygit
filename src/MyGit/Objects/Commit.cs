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
    /// Builds the author of a new commit from <c>MYGIT_AUTHOR_NAME</c>,
    /// <c>MYGIT_AUTHOR_EMAIL</c> and <c>MYGIT_AUTHOR_DATE</c>, falling back to defaults.
    /// </summary>
    /// <remarks>
    /// The date override exists so commit hashes are reproducible and can be compared against
    /// real Git: <c>MYGIT_AUTHOR_DATE</c> takes the same <c>&lt;unix seconds&gt; &lt;+hhmm&gt;</c>
    /// form as <c>GIT_AUTHOR_DATE</c>, so one value can be handed to both tools.
    /// </remarks>
    /// <exception cref="MyGitException">MYGIT_AUTHOR_DATE is set but unparseable.</exception>
    public static Signature AuthorFromEnvironment() => FromEnvironment("MYGIT_AUTHOR", fallback: null);

    /// <summary>
    /// Builds the committer of a new commit from <c>MYGIT_COMMITTER_NAME</c>,
    /// <c>MYGIT_COMMITTER_EMAIL</c> and <c>MYGIT_COMMITTER_DATE</c>. Each one that is unset
    /// takes the author's value.
    /// </summary>
    /// <remarks>
    /// Field by field, not all or nothing: setting only <c>MYGIT_COMMITTER_DATE</c> - a rebase
    /// replayed later - keeps the author's name and email. Falling back to the author's
    /// <see cref="When"/> rather than reading the clock again matters when neither date is set:
    /// two calls to "now" can straddle a second boundary and give the two lines different times.
    /// Real Git falls back to the configured identity instead; mygit has no configuration.
    /// </remarks>
    /// <exception cref="MyGitException">MYGIT_COMMITTER_DATE is set but unparseable.</exception>
    public static Signature CommitterFromEnvironment(Signature author) => FromEnvironment("MYGIT_COMMITTER", author);

    private static Signature FromEnvironment(string prefix, Signature? fallback)
    {
        var name = Environment.GetEnvironmentVariable($"{prefix}_NAME");
        var email = Environment.GetEnvironmentVariable($"{prefix}_EMAIL");
        var date = Environment.GetEnvironmentVariable($"{prefix}_DATE");

        return new Signature(
            !string.IsNullOrWhiteSpace(name) ? name : fallback?.Name ?? DefaultName,
            !string.IsNullOrWhiteSpace(email) ? email : fallback?.Email ?? DefaultEmail,
            !string.IsNullOrWhiteSpace(date) ? ParseEnvironmentDate($"{prefix}_DATE", date) : fallback?.When ?? DateTimeOffset.Now);
    }

    private static DateTimeOffset ParseEnvironmentDate(string variable, string date)
    {
        // A malformed date must not quietly become "now": the resulting commit hash would
        // differ from Git's, and the mismatch would look like a serialisation bug.
        if (!TryParseDate(date.Trim(), out var when))
        {
            throw new MyGitException($"invalid {variable} '{date}': expected '<unix seconds> <+hhmm>'");
        }

        return when;
    }

    /// <summary>
    /// Parses <c>Name &lt;email&gt; &lt;unix&gt; &lt;+hhmm&gt;</c> back into a signature.
    /// </summary>
    /// <remarks>
    /// A name may contain spaces, and an email may not contain '&gt;', so the angle brackets
    /// are the only reliable delimiters: the last '&gt;' ends the email, the last '&lt;' before
    /// it begins it, everything before that is the name, everything after is the timestamp.
    /// </remarks>
    /// <exception cref="InvalidDataException">The text is not a signature.</exception>
    public static Signature Parse(string text)
    {
        var emailEnd = text.LastIndexOf('>');
        if (emailEnd < 0)
        {
            throw new InvalidDataException($"signature has no email: '{text}'");
        }

        var emailStart = text.LastIndexOf('<', emailEnd);
        if (emailStart < 0)
        {
            throw new InvalidDataException($"signature has no email: '{text}'");
        }

        var when = text[(emailEnd + 1)..].TrimStart(' ');
        if (!TryParseDate(when, out var moment))
        {
            throw new InvalidDataException($"signature has an unreadable date: '{when}'");
        }

        return new Signature(text[..emailStart].TrimEnd(' '), text[(emailStart + 1)..emailEnd], moment);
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
/// A header line mygit does not itself produce - <c>gpgsig</c>, <c>encoding</c>, <c>mergetag</c>.
/// Kept verbatim so a commit read from real Git serialises back to the same bytes. A value
/// spanning several lines holds them joined by <c>\n</c>, each continuation keeping its
/// leading space.
/// </summary>
public sealed record CommitHeader(string Key, string Value);

/// <summary>
/// A commit object's contents. <see cref="Parents"/> is empty for a root commit, which emits
/// no <c>parent</c> line at all - not a zero hash, not a blank line.
/// </summary>
public sealed record Commit(
    string Tree,
    IReadOnlyList<string> Parents,
    Signature Author,
    Signature Committer,
    IReadOnlyList<CommitHeader> ExtraHeaders,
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

        // KNOWN LIMITATION: extras are re-emitted here, after committer. That is where every
        // Git version observed puts gpgsig, encoding and mergetag, and it round-trips those
        // exactly - but it is an assumption, not a guarantee. A header appearing before author
        // in some future or unusual producer would be relocated, silently changing the object's
        // hash. Preserving true positions would mean storing the whole header block in order
        // and deriving tree/parents/author/committer as views over it.
        foreach (var header in commit.ExtraHeaders)
        {
            WriteLine(body, $"{header.Key} {header.Value}");
        }

        // The blank line that ends the headers.
        body.WriteByte((byte)'\n');

        var message = Encoding.UTF8.GetBytes(commit.Message);
        body.Write(message);

        // Exactly one terminating newline, added only when missing and never doubled. An empty
        // message gets none: Git ends such a commit at the blank line, and appending here would
        // break round-tripping one back.
        if (message.Length > 0 && message[^1] != (byte)'\n')
        {
            body.WriteByte((byte)'\n');
        }

        return body.ToArray();
    }

    /// <summary>
    /// Parses a commit object's content - the bytes after <see cref="GitObject.Deserialize"/>
    /// has stripped the <c>commit &lt;len&gt;\0</c> wrapper.
    /// </summary>
    /// <exception cref="InvalidDataException">The content is not a well-formed commit.</exception>
    public static Commit Deserialize(ReadOnlySpan<byte> content)
    {
        string? tree = null;
        Signature? author = null;
        Signature? committer = null;
        var parents = new List<string>();
        var extras = new List<CommitHeader>();

        var position = 0;

        while (true)
        {
            var line = ReadLine(content, ref position, out var terminated);

            if (!terminated)
            {
                throw new InvalidDataException("headers are not followed by a blank line");
            }

            // The blank line ends the header block.
            if (line.IsEmpty)
            {
                break;
            }

            if (line[0] == (byte)' ')
            {
                throw new InvalidDataException("continuation line with no header before it");
            }

            var separator = line.IndexOf((byte)' ');
            if (separator < 0)
            {
                throw new InvalidDataException($"header line has no value: '{GitObject.DecodeUtf8(line, "header line")}'");
            }

            var key = GitObject.DecodeUtf8(line[..separator], "header key");
            var value = GitObject.DecodeUtf8(line[(separator + 1)..], "header value");

            // A multi-line value (gpgsig, mergetag) continues on lines starting with a space.
            while (position < content.Length && content[position] == (byte)' ')
            {
                var continuation = ReadLine(content, ref position, out var closed);

                if (!closed)
                {
                    throw new InvalidDataException("unterminated continuation line");
                }

                value += '\n' + GitObject.DecodeUtf8(continuation, "header continuation");
            }

            switch (key)
            {
                case "tree":
                    if (tree is not null)
                    {
                        throw new InvalidDataException("more than one tree header");
                    }

                    tree = RequireHash(value, "tree");
                    break;

                case "parent":
                    parents.Add(RequireHash(value, "parent"));
                    break;

                case "author":
                    author = Signature.Parse(value);
                    break;

                case "committer":
                    committer = Signature.Parse(value);
                    break;

                default:
                    // Preserved rather than dropped, so the object serialises back unchanged.
                    extras.Add(new CommitHeader(key, value));
                    break;
            }
        }

        if (tree is null)
        {
            throw new InvalidDataException("no tree header");
        }

        if (author is null || committer is null)
        {
            throw new InvalidDataException($"no {(author is null ? "author" : "committer")} header");
        }

        // Everything after the blank line is the message, verbatim.
        return new Commit(tree, parents, author, committer, extras, GitObject.DecodeUtf8(content[position..], "message"));
    }

    private static string RequireHash(string value, string key) =>
        GitObject.IsValidHash(value) ? value : throw new InvalidDataException($"{key} header holds an invalid hash '{value}'");

    /// <summary>Returns the next line without its terminator, advancing <paramref name="position"/>.</summary>
    private static ReadOnlySpan<byte> ReadLine(ReadOnlySpan<byte> content, ref int position, out bool terminated)
    {
        var length = content[position..].IndexOf((byte)'\n');

        if (length < 0)
        {
            terminated = false;
            return default;
        }

        var line = content.Slice(position, length);
        position += length + 1;
        terminated = true;

        return line;
    }

    private static void WriteLine(Stream body, string line)
    {
        body.Write(Encoding.UTF8.GetBytes(line));
        body.WriteByte((byte)'\n');
    }
}
