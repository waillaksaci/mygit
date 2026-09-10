namespace MyGit.Tests;

/// <summary>
/// Myers' algorithm, checked by property rather than by example.
/// </summary>
public class DiffAlgorithmTests
{
    /// <summary>
    /// Every ordered pair of sequences of length 0 to 5 over a three-letter alphabet: 364
    /// sequences, 132,496 pairs.
    /// </summary>
    /// <remarks>
    /// Reconstruction is the correctness property - a script that does not rebuild both inputs
    /// is wrong however plausible it looks - and minimality is checked against an independent
    /// LCS computation rather than against Myers itself. The full sweep runs in well under a
    /// second, and it earned its place immediately: it caught an array-bounds bug on the very
    /// first pair it tried, two empty inputs, which no hand-picked case in this file covers.
    /// </remarks>
    [Fact]
    public void Every_short_pair_reconstructs_and_is_minimal()
    {
        var sequences = AllSequences(maxLength: 5, alphabet: "abc");

        Assert.Equal(364, sequences.Count);

        var pairs = 0;

        foreach (var a in sequences)
        {
            foreach (var b in sequences)
            {
                var edits = Diff.Compute(a, b);

                Assert.Equal(a, Rebuild(edits, EditKind.Delete));
                Assert.Equal(b, Rebuild(edits, EditKind.Insert));
                Assert.Equal(EditDistance(a, b), edits.Count(edit => edit.Kind != EditKind.Equal));

                pairs++;
            }
        }

        Assert.Equal(364 * 364, pairs);
    }

    [Theory]
    [InlineData(new[] { "a", "b", "c" }, new[] { "a", "b", "c" }, 0)]
    [InlineData(new[] { "a", "b", "c" }, new[] { "a", "x", "c" }, 2)]
    [InlineData(new[] { "a", "c" }, new[] { "a", "b", "c" }, 1)]
    [InlineData(new[] { "a", "b", "c" }, new[] { "a", "c" }, 1)]
    [InlineData(new[] { "a", "b" }, new[] { "x", "y" }, 4)]
    [InlineData(new[] { "a", "b", "c" }, new[] { "c", "b", "a" }, 4)]
    public void Hand_computed_edit_distances(string[] a, string[] b, int expected) =>
        Assert.Equal(expected, Diff.Compute(a, b).Count(edit => edit.Kind != EditKind.Equal));

    /// <summary>The worked example from Myers' paper, whose minimal script has five edits.</summary>
    [Fact]
    public void The_paper_example_takes_five_edits()
    {
        string[] a = ["A", "B", "C", "A", "B", "B", "A"];
        string[] b = ["C", "B", "A", "B", "A", "C"];

        var edits = Diff.Compute(a, b);

        Assert.Equal(5, edits.Count(edit => edit.Kind != EditKind.Equal));
        Assert.Equal(a, Rebuild(edits, EditKind.Delete));
        Assert.Equal(b, Rebuild(edits, EditKind.Insert));
    }

    [Fact]
    public void Empty_inputs_produce_an_empty_script() =>
        Assert.Empty(Diff.Compute([], []));

    /// <summary>
    /// Past the search budget the script is no longer minimal, but it must still reconstruct:
    /// the fallback is a worse answer, not a wrong one.
    /// </summary>
    [Fact]
    public void The_budget_fallback_still_reconstructs()
    {
        var a = Lines("old", Diff.MaxEditDistance);
        var b = Lines("new", Diff.MaxEditDistance);

        var edits = Diff.Compute(a, b);

        Assert.Equal(a, Rebuild(edits, EditKind.Delete));
        Assert.Equal(b, Rebuild(edits, EditKind.Insert));

        // Nothing is shared, so the trivial script deletes and inserts everything.
        Assert.Equal(a.Length + b.Length, edits.Count);
        Assert.DoesNotContain(edits, edit => edit.Kind == EditKind.Equal);
    }

    private static string[] Lines(string prefix, int count) =>
        [.. Enumerable.Range(0, count).Select(i => $"{prefix} {i}")];

    private static string[] Rebuild(IReadOnlyList<Edit> edits, EditKind side) =>
        [.. edits.Where(edit => edit.Kind == EditKind.Equal || edit.Kind == side).Select(edit => edit.Line)];

    /// <summary>
    /// Insert/delete edit distance, computed independently of Myers as n + m - 2 * LCS.
    /// </summary>
    private static int EditDistance(string[] a, string[] b)
    {
        var lcs = new int[a.Length + 1, b.Length + 1];

        for (var i = 1; i <= a.Length; i++)
        {
            for (var j = 1; j <= b.Length; j++)
            {
                lcs[i, j] = a[i - 1] == b[j - 1]
                    ? lcs[i - 1, j - 1] + 1
                    : Math.Max(lcs[i - 1, j], lcs[i, j - 1]);
            }
        }

        return a.Length + b.Length - (2 * lcs[a.Length, b.Length]);
    }

    private static List<string[]> AllSequences(int maxLength, string alphabet)
    {
        var all = new List<string[]> { Array.Empty<string>() };
        var frontier = new List<string[]> { Array.Empty<string>() };

        for (var length = 1; length <= maxLength; length++)
        {
            var next = new List<string[]>();

            foreach (var prefix in frontier)
            {
                foreach (var symbol in alphabet)
                {
                    next.Add([.. prefix, symbol.ToString()]);
                }
            }

            all.AddRange(next);
            frontier = next;
        }

        return all;
    }
}
