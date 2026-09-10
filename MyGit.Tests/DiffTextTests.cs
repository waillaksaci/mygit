using System.Text;

namespace MyGit.Tests;

/// <summary>
/// What counts as a line. Getting this wrong makes everything downstream subtly wrong.
/// </summary>
public class DiffTextTests
{
    private static DiffText From(string content) => DiffText.FromBytes(Encoding.UTF8.GetBytes(content));

    [Fact]
    public void An_empty_file_has_no_lines()
    {
        var text = From("");

        Assert.Empty(text.Lines);
        Assert.False(text.LastLineIncomplete);
    }

    /// <summary>A file containing only a newline has one line, and that line is empty.</summary>
    [Fact]
    public void A_file_of_one_newline_has_one_empty_line()
    {
        var text = From("\n");

        Assert.Equal([""], text.Lines);
        Assert.False(text.LastLineIncomplete);
    }

    [Fact]
    public void A_terminated_line_is_complete()
    {
        var text = From("a\n");

        Assert.Equal(["a"], text.Lines);
        Assert.False(text.LastLineIncomplete);
    }

    /// <summary>
    /// Content with no final newline still has a last line; it is the flag that differs, and
    /// that flag is what Git prints as "\ No newline at end of file".
    /// </summary>
    [Fact]
    public void An_unterminated_line_is_still_a_line()
    {
        var text = From("a");

        Assert.Equal(["a"], text.Lines);
        Assert.True(text.LastLineIncomplete);
    }

    [Fact]
    public void Only_the_last_line_can_be_incomplete()
    {
        var text = From("a\nb");

        Assert.Equal(["a", "b"], text.Lines);
        Assert.True(text.LastLineIncomplete);
    }

    /// <summary>
    /// A CR is content. A CRLF file therefore shares no line with the same file in LF, and a
    /// diff between them shows every line changed - which is Git's default behaviour.
    /// </summary>
    [Fact]
    public void Carriage_return_is_content_not_a_terminator()
    {
        Assert.Equal(["a\r", "b\r"], From("a\r\nb\r\n").Lines);
        Assert.Equal(["a", "b"], From("a\nb\n").Lines);
        Assert.Equal(["a\rb"], From("a\rb\n").Lines);
    }

    [Fact]
    public void Blank_lines_are_preserved()
    {
        Assert.Equal(["a", "", "b"], From("a\n\nb\n").Lines);
        Assert.Equal(["a", ""], From("a\n\n").Lines);
    }

    [Theory]
    [InlineData("\0")]
    [InlineData("hello\0world")]
    public void Content_holding_a_nul_byte_is_binary(string content) =>
        Assert.True(From(content).IsBinary);

    [Fact]
    public void The_binary_sniff_stops_after_eight_thousand_bytes()
    {
        byte[] justInside = [.. Enumerable.Repeat((byte)'A', 7999), 0, (byte)'B'];
        byte[] justOutside = [.. Enumerable.Repeat((byte)'A', 8000), 0, (byte)'B'];

        Assert.True(DiffText.FromBytes(justInside).IsBinary);
        Assert.False(DiffText.FromBytes(justOutside).IsBinary);
    }

    /// <summary>Text in another encoding has no NUL, so it diffs rather than being refused.</summary>
    [Fact]
    public void High_bytes_without_a_nul_are_text() =>
        Assert.False(DiffText.FromBytes([0x63, 0x61, 0x66, 0xE9, 0x0A]).IsBinary);

    /// <summary>
    /// The diff compares terminated lines, because "a" and "a\n" are different files that would
    /// otherwise present identical line lists.
    /// </summary>
    [Fact]
    public void Terminated_lines_keep_the_distinction_the_display_lines_lose()
    {
        Assert.Equal(From("a").Lines, From("a\n").Lines);
        Assert.NotEqual(From("a").TerminatedLines, From("a\n").TerminatedLines);
        Assert.Equal(["a"], From("a").TerminatedLines);
        Assert.Equal(["a\n"], From("a\n").TerminatedLines);
    }
}
