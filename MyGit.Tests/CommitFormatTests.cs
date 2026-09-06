using System.Text;
using MyGit.Objects;

namespace MyGit.Tests;

/// <summary>
/// Byte-level properties of the commit format, asserted on the encoded object rather than on
/// parsed fields.
/// </summary>
public class CommitFormatTests
{
    private const string TreeHash = "4b825dc642cb6eb9a060e54bf8d69288fbee4904";
    private const string ParentHash = "1e88eb35a3d325992123c3501866e9f4e17e2e5a";

    private static Signature FixedSignature =>
        new("Wail", "wail@example.com", DateTimeOffset.FromUnixTimeSeconds(1788692601).ToOffset(TimeSpan.FromHours(3)));

    private static byte[] SerializeWith(IReadOnlyList<string> parents, string message) =>
        Commit.Serialize(new Commit(TreeHash, parents, FixedSignature, FixedSignature, [], message));

    /// <summary>
    /// A root commit omits the parent line entirely - not a zero hash, not an empty line. The
    /// byte after the tree line's terminator is the first byte of "author".
    /// </summary>
    [Fact]
    public void Root_commit_has_no_parent_line_at_all()
    {
        var content = SerializeWith([], "first");
        var text = Encoding.UTF8.GetString(content);

        var treeLineEnd = text.IndexOf('\n');
        var authorAt = text.IndexOf("author", StringComparison.Ordinal);

        Assert.Equal(0, authorAt - treeLineEnd - 1);
        Assert.DoesNotContain("parent", text);
    }

    [Fact]
    public void Commit_with_a_parent_emits_the_line_between_tree_and_author()
    {
        var text = Encoding.UTF8.GetString(SerializeWith([ParentHash], "second"));

        Assert.Equal($"parent {ParentHash}", text.Split('\n')[1]);
    }

    [Fact]
    public void Message_gains_a_trailing_newline_when_it_lacks_one() =>
        Assert.EndsWith("\n\nfirst\n", Encoding.UTF8.GetString(SerializeWith([], "first")));

    [Fact]
    public void Message_that_already_ends_in_a_newline_is_not_doubled() =>
        Assert.Equal(SerializeWith([], "first"), SerializeWith([], "first\n"));

    /// <summary>
    /// Git ends an empty-message commit at the blank line. Appending a newline here would make
    /// such a commit impossible to round-trip.
    /// </summary>
    [Fact]
    public void Empty_message_gets_no_trailing_newline()
    {
        var content = SerializeWith([], "");

        Assert.EndsWith("+0300\n\n", Encoding.UTF8.GetString(content));
        Assert.Equal(SerializeWith([], "x").Length - 2, content.Length);
    }

    /// <summary>
    /// Git stores commit text as opaque bytes and will happily hold invalid UTF-8. Substituting
    /// U+FFFD would make the object un-round-trippable, so it is refused instead.
    /// </summary>
    [Fact]
    public void Invalid_utf8_in_a_header_is_rejected_not_substituted()
    {
        var content = Encoding.ASCII.GetBytes(
            $"tree {TreeHash}\nauthor Wail@@ <w@x> 1788692601 +0300\ncommitter Wail <w@x> 1788692601 +0300\n\nmsg\n");

        // Replace the "@@" placeholder with two bytes that cannot begin a UTF-8 sequence.
        var marker = Encoding.ASCII.GetBytes("@@").AsSpan();
        var at = content.AsSpan().IndexOf(marker);
        content[at] = 0xff;
        content[at + 1] = 0xfe;

        var error = Assert.Throws<InvalidDataException>(() => Commit.Deserialize(content));

        Assert.Contains("not valid UTF-8", error.Message);
    }
}
