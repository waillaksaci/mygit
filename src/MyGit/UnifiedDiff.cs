using System.Globalization;
using System.Text;

namespace MyGit;

/// <summary>
/// Renders an edit script in unified diff format.
/// </summary>
public static class UnifiedDiff
{
    /// <summary>Lines of unchanged context shown around each change, as Git defaults to.</summary>
    public const int DefaultContext = 3;

    private const string NoNewlineMarker = "\\ No newline at end of file";
    private const string DevNull = "/dev/null";

    /// <summary>
    /// The lines Git writes ahead of a file's diff: <c>diff --git</c>, then whichever mode
    /// line applies - <c>new file mode</c>, <c>deleted file mode</c>, or <c>old mode</c> and
    /// <c>new mode</c> when the mode changed. A null mode means the file does not exist on that
    /// side.
    /// </summary>
    /// <remarks>
    /// Git's <c>index &lt;old&gt;..&lt;new&gt;</c> line is the one header line not written. Its
    /// hashes are abbreviated to whatever length keeps them unique in the whole object store,
    /// which is a property of the repository rather than of the two files being compared.
    /// </remarks>
    public static string Header(string path, string? oldMode, string? newMode)
    {
        var header = new StringBuilder();
        header.Append("diff --git a/").Append(path).Append(" b/").Append(path).Append('\n');

        if (oldMode is null && newMode is not null)
        {
            header.Append("new file mode ").Append(newMode).Append('\n');
        }
        else if (newMode is null && oldMode is not null)
        {
            header.Append("deleted file mode ").Append(oldMode).Append('\n');
        }
        else if (oldMode != newMode)
        {
            header.Append("old mode ").Append(oldMode).Append('\n');
            header.Append("new mode ").Append(newMode).Append('\n');
        }

        return header.ToString();
    }

    /// <summary>
    /// Formats the difference between two blobs. A null path means the file does not exist on
    /// that side, which Git writes as <c>/dev/null</c>.
    /// </summary>
    /// <returns>The diff text, or an empty string when the two sides are identical.</returns>
    public static string Format(
        string? oldPath,
        string? newPath,
        DiffText oldText,
        DiffText newText,
        int context = DefaultContext)
    {
        var left = oldPath is null ? DevNull : $"a/{oldPath}";
        var right = newPath is null ? DevNull : $"b/{newPath}";

        if (oldText.IsBinary || newText.IsBinary)
        {
            return $"Binary files {left} and {right} differ\n";
        }

        var edits = Diff.Compute(oldText.TerminatedLines, newText.TerminatedLines);

        if (edits.All(edit => edit.Kind == EditKind.Equal))
        {
            return string.Empty;
        }

        var output = new StringBuilder();
        output.Append("--- ").Append(left).Append('\n');
        output.Append("+++ ").Append(right).Append('\n');

        foreach (var hunk in Hunks(edits, context))
        {
            WriteHunk(output, edits, hunk);
        }

        return output.ToString();
    }

    /// <summary>Where a hunk starts and ends, as indices into the edit script.</summary>
    private readonly record struct Hunk(int Start, int End);

    /// <summary>
    /// Groups changes into hunks, each padded with context and merged where their padding
    /// overlaps or touches.
    /// </summary>
    /// <remarks>
    /// Two changes separated by more than twice the context get separate hunks; anything closer
    /// shares one, because emitting them apart would print the same context lines twice and
    /// leave a gap smaller than the context setting claims.
    /// </remarks>
    private static List<Hunk> Hunks(IReadOnlyList<Edit> edits, int context)
    {
        var hunks = new List<Hunk>();

        for (var i = 0; i < edits.Count; i++)
        {
            if (edits[i].Kind == EditKind.Equal)
            {
                continue;
            }

            var start = Math.Max(0, i - context);
            var end = Math.Min(edits.Count - 1, i + context);

            // Touching counts as overlapping: a one-line gap between hunks is not worth a header.
            if (hunks.Count > 0 && start <= hunks[^1].End + 1)
            {
                hunks[^1] = hunks[^1] with { End = end };
            }
            else
            {
                hunks.Add(new Hunk(start, end));
            }
        }

        return hunks;
    }

    private static void WriteHunk(StringBuilder output, IReadOnlyList<Edit> edits, Hunk hunk)
    {
        // Line numbers are 1-based, so count what precedes the hunk on each side.
        var oldBefore = 0;
        var newBefore = 0;

        for (var i = 0; i < hunk.Start; i++)
        {
            if (edits[i].Kind != EditKind.Insert)
            {
                oldBefore++;
            }

            if (edits[i].Kind != EditKind.Delete)
            {
                newBefore++;
            }
        }

        var oldCount = 0;
        var newCount = 0;

        for (var i = hunk.Start; i <= hunk.End; i++)
        {
            if (edits[i].Kind != EditKind.Insert)
            {
                oldCount++;
            }

            if (edits[i].Kind != EditKind.Delete)
            {
                newCount++;
            }
        }

        output.Append("@@ -")
            .Append(Range(oldBefore, oldCount))
            .Append(" +")
            .Append(Range(newBefore, newCount))
            .Append(" @@");

        if (SectionHeading(edits, hunk.Start) is { } heading)
        {
            output.Append(' ').Append(heading);
        }

        output.Append('\n');

        for (var i = hunk.Start; i <= hunk.End; i++)
        {
            var edit = edits[i];

            var prefix = edit.Kind switch
            {
                EditKind.Delete => '-',
                EditKind.Insert => '+',
                _ => ' ',
            };

            output.Append(prefix);

            if (edit.Line.EndsWith('\n'))
            {
                output.Append(edit.Line);
            }
            else
            {
                // The marker belongs immediately after the line it describes.
                output.Append(edit.Line).Append('\n').Append(NoNewlineMarker).Append('\n');
            }
        }
    }

    /// <summary>
    /// The line Git names after the second <c>@@</c>: the nearest preceding line in the
    /// pre-image that looks like the start of a section.
    /// </summary>
    /// <remarks>
    /// Git calls this the funcname. Its default rule, established by testing the command
    /// rather than read from the source: the first character must be an ASCII letter,
    /// <c>_</c> or <c>$</c>. Digits, punctuation, indentation and blank lines do not qualify.
    /// Git also supports per-language patterns configured through .gitattributes diff drivers;
    /// those are not implemented, so a repository configuring one will see different headings.
    /// </remarks>
    private static string? SectionHeading(IReadOnlyList<Edit> edits, int hunkStart)
    {
        for (var i = hunkStart - 1; i >= 0; i--)
        {
            // Inserted lines are not in the pre-image Git scans.
            if (edits[i].Kind == EditKind.Insert)
            {
                continue;
            }

            var line = edits[i].Line.TrimEnd('\n');

            if (line.Length > 0 && (char.IsAsciiLetter(line[0]) || line[0] is '_' or '$'))
            {
                return line;
            }
        }

        return null;
    }

    /// <summary>
    /// Formats one side of a hunk header.
    /// </summary>
    /// <remarks>
    /// The count is omitted when it is 1. A count of 0 names the line *before* the position,
    /// so an insertion at the top of a file is <c>-0,0</c> rather than <c>-1,0</c>.
    /// </remarks>
    private static string Range(int linesBefore, int count)
    {
        var start = count == 0 ? linesBefore : linesBefore + 1;

        return count == 1
            ? start.ToString(CultureInfo.InvariantCulture)
            : string.Create(CultureInfo.InvariantCulture, $"{start},{count}");
    }
}
