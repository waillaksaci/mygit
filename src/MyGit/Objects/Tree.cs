using System.Text;

namespace MyGit.Objects;

/// <summary>
/// One line of a directory listing: a mode, the entry's own name, and what it points at.
/// </summary>
public sealed record TreeEntry(string Mode, string Name, string Hash);

/// <summary>
/// Serialises a tree object's body: entries concatenated as
/// <c>&lt;mode&gt; &lt;name&gt;\0&lt;20 raw hash bytes&gt;</c>, with no separator between them.
/// </summary>
public static class Tree
{
    public const string FileMode = "100644";

    /// <summary>A regular file whose owner may execute it. Git records no other permission bits.</summary>
    public const string ExecutableMode = "100755";

    /// <summary>Whether a mode names a file - regular or executable - rather than a directory.</summary>
    public static bool IsFileMode(string mode) => mode is FileMode or ExecutableMode;

    /// <summary>Directory mode, with no leading zero: Git writes <c>40000</c>, not <c>040000</c>.</summary>
    public const string DirectoryMode = "40000";

    /// <summary>A tree entry stores its hash as raw bytes, not hex text.</summary>
    private const int HashByteLength = 20;

    /// <summary>
    /// A directory sorts as though its name ended in '/'. Given a file <c>sub.txt</c> and a
    /// directory <c>sub</c>, the comparison is <c>sub.txt</c> against <c>sub/</c>: '.' is 0x2E
    /// and '/' is 0x2F, so the file comes first. Comparing bare names gives the opposite
    /// answer and therefore a different tree hash.
    /// </summary>
    private static readonly Comparison<TreeEntry> ByName =
        static (left, right) => Utf8NameComparer.CompareNames(SortName(left), SortName(right));

    /// <summary>
    /// Orders <paramref name="entries"/> and packs them into the tree body. The
    /// <c>tree &lt;length&gt;\0</c> wrapper is <see cref="GitObject.Serialize"/>'s job.
    /// </summary>
    /// <exception cref="InvalidDataException">An entry has an unusable name or hash.</exception>
    public static byte[] Serialize(IEnumerable<TreeEntry> entries)
    {
        var sorted = entries.ToList();
        sorted.Sort(ByName);

        using var body = new MemoryStream();

        foreach (var entry in sorted)
        {
            Validate(entry);

            body.Write(Encoding.ASCII.GetBytes(entry.Mode));
            body.WriteByte((byte)' ');
            body.Write(Encoding.UTF8.GetBytes(entry.Name));
            body.WriteByte(0);

            // 20 raw bytes, never the 40 hex characters.
            body.Write(Convert.FromHexString(entry.Hash));
        }

        return body.ToArray();
    }

    /// <summary>
    /// Parses a tree object's body back into entries, in stored order.
    /// </summary>
    /// <remarks>
    /// The inverse of <see cref="Serialize"/>. Names are decoded strictly: a name that is not
    /// valid UTF-8 is refused rather than mangled into U+FFFD, which would make the tree
    /// impossible to write back unchanged.
    /// </remarks>
    /// <exception cref="InvalidDataException">The body is not a well-formed tree.</exception>
    public static IReadOnlyList<TreeEntry> Deserialize(ReadOnlySpan<byte> body)
    {
        var entries = new List<TreeEntry>();

        for (var position = 0; position < body.Length;)
        {
            var remaining = body[position..];

            var space = remaining.IndexOf((byte)' ');
            if (space < 0)
            {
                throw new InvalidDataException("tree entry has no mode separator");
            }

            var terminator = remaining.IndexOf((byte)0);
            if (terminator < space)
            {
                throw new InvalidDataException("tree entry has no name terminator");
            }

            // Exactly 20 raw bytes follow the name's terminator, never 40 hex characters.
            var hashStart = terminator + 1;
            if (hashStart + HashByteLength > remaining.Length)
            {
                throw new InvalidDataException("tree entry is truncated before its hash");
            }

            var mode = GitObject.DecodeUtf8(remaining[..space], "tree entry mode");
            var name = GitObject.DecodeUtf8(remaining[(space + 1)..terminator], "tree entry name");
            var hash = Convert.ToHexStringLower(remaining.Slice(hashStart, HashByteLength));

            var entry = new TreeEntry(mode, name, hash);

            // Read and written entries are held to the same rule.
            Validate(entry);

            entries.Add(entry);

            position += hashStart + HashByteLength;
        }

        return entries;
    }

    private static string SortName(TreeEntry entry) =>
        entry.Mode == DirectoryMode ? entry.Name + '/' : entry.Name;

    private static void Validate(TreeEntry entry)
    {
        // '.' and '..' matter as much as '/': a tree is untrusted input, and checkout
        // materialises entry names as paths. An entry named '..' would write outside the
        // repository, so it is refused here, at parse time, rather than at write time. An
        // entry named '.mygit' would write into the object store and refs - a branch
        // silently repointed - and '.git' into real Git's, so both are refused alongside it.
        if (entry.Name.Length == 0 || entry.Name is "." or ".." ||
            entry.Name.Contains('/') || entry.Name.Contains('\0') ||
            Repository.IsMetadataName(entry.Name))
        {
            throw new InvalidDataException($"tree entry has an unusable name '{entry.Name}'");
        }

        // Anything else is a symlink (120000), a submodule (160000) or garbage, and every one of
        // them would be handled as a regular file: a link's target path written out as content,
        // a submodule's commit looked up as a blob. Refusing the tree is the same call the
        // working-tree scan makes about links: refuse rather than misrepresent.
        if (!IsFileMode(entry.Mode) && entry.Mode != DirectoryMode)
        {
            throw new InvalidDataException($"tree entry '{entry.Name}' has an unsupported mode '{entry.Mode}'");
        }

        if (!GitObject.IsValidHash(entry.Hash))
        {
            throw new InvalidDataException($"tree entry '{entry.Name}' has an invalid hash '{entry.Hash}'");
        }
    }
}
