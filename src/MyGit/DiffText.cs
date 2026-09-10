using System.Text;

namespace MyGit;

/// <summary>
/// One side of a diff: a blob's content split into lines.
/// </summary>
/// <param name="Lines">Lines without their terminators.</param>
/// <param name="LastLineIncomplete">
/// True when the content did not end with a newline, which Git reports as
/// <c>\ No newline at end of file</c>. Distinct from having no lines at all.
/// </param>
/// <param name="IsBinary">True when the content should not be diffed as text.</param>
public sealed record DiffText(IReadOnlyList<string> Lines, bool LastLineIncomplete, bool IsBinary)
{
    /// <summary>
    /// The lines with their terminators restored, which is what the diff algorithm compares.
    /// </summary>
    /// <remarks>
    /// <see cref="Lines"/> holds display text, and by that measure "a" and "a\n" look identical -
    /// a diff over them would report no change between two files that genuinely differ. Git
    /// reports that difference, marking it with <c>\ No newline at end of file</c>, so the
    /// distinction has to survive into the edit script rather than being reconstructed after.
    /// </remarks>
    public IReadOnlyList<string> TerminatedLines =>
        [.. Lines.Select((line, index) =>
            index == Lines.Count - 1 && LastLineIncomplete ? line : line + '\n')];

    /// <summary>How much of the content is examined for a NUL byte, matching Git's heuristic.</summary>
    private const int BinarySniffLength = 8000;

    /// <summary>
    /// Splits content into lines.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Splitting happens on bytes, before decoding, so line boundaries are exact whatever the
    /// encoding. Only <c>0x0A</c> terminates a line: a <c>\r</c> stays in the line's content,
    /// which is Git's default and means a CRLF file diffed against an LF file shows every line
    /// as changed. That is the correct answer, not a quirk.
    /// </para>
    /// <para>
    /// Decoding is lenient, unlike the strict decoder used for commit and tree text. A blob is
    /// arbitrary bytes and a text file in some other encoding should still diff; the cost is
    /// that undecodable bytes appear as U+FFFD in the output.
    /// </para>
    /// </remarks>
    public static DiffText FromBytes(ReadOnlySpan<byte> content)
    {
        if (LooksBinary(content))
        {
            return new DiffText([], LastLineIncomplete: false, IsBinary: true);
        }

        var lines = new List<string>();
        var incomplete = false;

        for (var start = 0; start < content.Length;)
        {
            var newline = content[start..].IndexOf((byte)'\n');

            if (newline < 0)
            {
                // Trailing content with no terminator: a real line, and an incomplete one.
                lines.Add(Decode(content[start..]));
                incomplete = true;
                break;
            }

            lines.Add(Decode(content.Slice(start, newline)));
            start += newline + 1;
        }

        return new DiffText(lines, incomplete, IsBinary: false);
    }

    /// <summary>A NUL byte near the start means the content is not text.</summary>
    private static bool LooksBinary(ReadOnlySpan<byte> content) =>
        content[..Math.Min(BinarySniffLength, content.Length)].IndexOf((byte)0) >= 0;

    /// <summary>
    /// DECISION: lenient here, strict in <see cref="GitObject.DecodeUtf8"/>, and the asymmetry
    /// is deliberate rather than an oversight.
    /// </summary>
    /// <remarks>
    /// Commit and tree text is structure mygit must be able to write back byte for byte, so a
    /// substituted U+FFFD there would silently produce an object that no longer round-trips -
    /// refusing is the only honest answer. A blob is arbitrary bytes that mygit only ever
    /// displays: a text file in some other encoding should still diff, and refusing to show it
    /// would diverge from Git further than a replacement character does. The cost is that diff
    /// output is not byte-faithful for content that is not valid UTF-8.
    /// </remarks>
    private static string Decode(ReadOnlySpan<byte> line) => Encoding.UTF8.GetString(line);
}
