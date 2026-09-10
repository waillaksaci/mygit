using System.Text;

namespace MyGit.Tests;

/// <summary>
/// Unified diff formatting. Every expectation here was captured from
/// <c>git diff --no-index</c> rather than derived from the implementation.
/// </summary>
public class UnifiedDiffTests
{
    private static string Format(string oldContent, string newContent, string path = "f.txt") =>
        UnifiedDiff.Format(
            path,
            path,
            DiffText.FromBytes(Encoding.UTF8.GetBytes(oldContent)),
            DiffText.FromBytes(Encoding.UTF8.GetBytes(newContent)));

    private static string Numbered(int count, string suffix = "") =>
        string.Concat(Enumerable.Range(1, count).Select(i => $"line {i}{suffix}\n"));

    private static string[] Headers(string diff) =>
        [.. diff.Split('\n').Where(line => line.StartsWith("@@", StringComparison.Ordinal))];

    [Fact]
    public void Identical_content_produces_no_output() =>
        Assert.Equal(string.Empty, Format("a\nb\n", "a\nb\n"));

    /// <summary>A count of 1 is written without the comma, so "-1" rather than "-1,1".</summary>
    [Fact]
    public void A_count_of_one_omits_the_comma() =>
        Assert.Equal(["@@ -1 +1 @@"], Headers(Format("one\n", "ONE\n")));

    /// <summary>
    /// A count of 0 names the line *before* the position. Inserting into an empty file is
    /// "-0,0", not "-1,0" - the rule most implementations get wrong.
    /// </summary>
    [Fact]
    public void A_count_of_zero_names_the_preceding_line()
    {
        Assert.Equal(["@@ -0,0 +1,3 @@"], Headers(Format("", "new 1\nnew 2\nnew 3\n")));
        Assert.Equal(["@@ -1,3 +0,0 @@"], Headers(Format("new 1\nnew 2\nnew 3\n", "")));
    }

    /// <summary>Changes closer than twice the context share one hunk.</summary>
    [Fact]
    public void Nearby_changes_merge_into_one_hunk()
    {
        var before = Numbered(10);
        var after = before.Replace("line 2\n", "line 2 X\n").Replace("line 4\n", "line 4 X\n");

        Assert.Equal(["@@ -1,7 +1,7 @@"], Headers(Format(before, after)));
    }

    /// <summary>...and changes further apart than that get a hunk each.</summary>
    [Fact]
    public void Distant_changes_get_separate_hunks()
    {
        var before = Numbered(20);
        var after = before.Replace("line 2\n", "line 2 X\n").Replace("line 15\n", "line 15 X\n");

        Assert.Equal(["@@ -1,5 +1,5 @@", "@@ -12,7 +12,7 @@ line 11"], Headers(Format(before, after)));
    }

    [Fact]
    public void The_no_newline_marker_follows_the_line_it_describes()
    {
        Assert.Equal(
            """
            --- a/f.txt
            +++ b/f.txt
            @@ -1,2 +1,2 @@
             x
            -y
            +y
            \ No newline at end of file

            """.ReplaceLineEndings("\n"),
            Format("x\ny\n", "x\ny"));

        Assert.Equal(
            """
            --- a/f.txt
            +++ b/f.txt
            @@ -1,2 +1,2 @@
             x
            -y
            \ No newline at end of file
            +y

            """.ReplaceLineEndings("\n"),
            Format("x\ny", "x\ny\n"));
    }

    /// <summary>
    /// Git names the nearest preceding line that looks like a section start. The default rule,
    /// established by testing the command: an ASCII letter, '_' or '$' as the first character.
    /// </summary>
    [Theory]
    [InlineData("alpha", "alpha")]
    [InlineData("_under", "_under")]
    [InlineData("$dollar", "$dollar")]
    [InlineData("9digit", null)]
    [InlineData("  indented", null)]
    [InlineData("#hash", null)]
    [InlineData("/slash", null)]
    [InlineData("", null)]
    public void The_hunk_header_names_a_section_line(string candidate, string? expectedHeading)
    {
        // The candidate sits at line 3 and the change at line 7, so with three lines of context
        // the hunk starts at line 4 and the candidate is genuinely *before* it. The padding and
        // filler lines are indented so they can never be chosen as the heading themselves.
        var before = $"  pad1\n  pad2\n{candidate}\n  f1\n  f2\n  f3\nTARGET\n  tail\n";
        var after = before.Replace("TARGET\n", "TARGET CHANGED\n", StringComparison.Ordinal);

        var header = Headers(Format(before, after)).Single();

        Assert.Equal(
            expectedHeading is null ? "@@ -4,5 +4,5 @@" : $"@@ -4,5 +4,5 @@ {expectedHeading}",
            header);
    }

    /// <summary>A missing side is /dev/null, as Git writes it.</summary>
    [Fact]
    public void A_missing_side_is_dev_null()
    {
        var added = UnifiedDiff.Format(null, "f.txt", DiffText.FromBytes([]), DiffText.FromBytes("x\n"u8.ToArray()));
        var removed = UnifiedDiff.Format("f.txt", null, DiffText.FromBytes("x\n"u8.ToArray()), DiffText.FromBytes([]));

        Assert.StartsWith("--- /dev/null\n+++ b/f.txt\n", added);
        Assert.StartsWith("--- a/f.txt\n+++ /dev/null\n", removed);
    }

    [Fact]
    public void Binary_content_is_reported_rather_than_diffed() =>
        Assert.Equal(
            "Binary files a/f.txt and b/f.txt differ\n",
            UnifiedDiff.Format("f.txt", "f.txt", DiffText.FromBytes([0, 1, 2]), DiffText.FromBytes([0, 3])));

    /// <summary>
    /// The whole output for a mid-file change, captured verbatim from git diff --no-index.
    /// </summary>
    [Fact]
    public void A_mid_file_change_matches_gits_output()
    {
        var before = Numbered(10);
        var after = before.Replace("line 5\n", "line 5 CHANGED\n");

        Assert.Equal(
            """
            --- a/f.txt
            +++ b/f.txt
            @@ -2,7 +2,7 @@ line 1
             line 2
             line 3
             line 4
            -line 5
            +line 5 CHANGED
             line 6
             line 7
             line 8

            """.ReplaceLineEndings("\n"),
            Format(before, after));
    }
}
