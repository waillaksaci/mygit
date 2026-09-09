namespace MyGit.Tests;

/// <summary>
/// Whether a checkout may proceed, decided as a pure function over a status and the target
/// tree. No repository is constructed.
/// </summary>
public class CheckoutSafetyTests
{
    private const string A = "1111111111111111111111111111111111111111";
    private const string B = "2222222222222222222222222222222222222222";
    private const string C = "3333333333333333333333333333333333333333";

    private static Dictionary<string, string> Map(params (string Path, string Hash)[] entries) =>
        entries.ToDictionary(entry => entry.Path, entry => entry.Hash, StringComparer.Ordinal);

    private static IReadOnlyList<string> Blocking(
        Dictionary<string, string> head,
        Dictionary<string, string> index,
        Dictionary<string, string> disk,
        Dictionary<string, string> target) =>
        CheckoutSafety.BlockingPaths(Status.Compare(head, index, disk), target);

    [Fact]
    public void A_staged_change_blocks_checkout() =>
        Assert.Equal(["a"], Blocking(Map(("a", A)), Map(("a", B)), Map(("a", B)), Map(("a", A))));

    [Fact]
    public void An_unstaged_change_blocks_checkout() =>
        Assert.Equal(["a"], Blocking(Map(("a", A)), Map(("a", A)), Map(("a", B)), Map(("a", A))));

    [Fact]
    public void A_clean_tree_allows_checkout() =>
        Assert.Empty(Blocking(Map(("a", A)), Map(("a", A)), Map(("a", A)), Map(("a", B))));

    /// <summary>An untracked file blocks only because checkout would write over it.</summary>
    [Fact]
    public void An_untracked_file_the_target_contains_blocks_checkout() =>
        Assert.Equal(["new"], Blocking(Map(), Map(), Map(("new", A)), Map(("new", B))));

    /// <summary>
    /// The pair to the case above: identical status, differing only in whether the target tree
    /// mentions the path. Such a file is not written, not deleted, and not reported.
    /// </summary>
    [Fact]
    public void An_untracked_file_the_target_lacks_allows_checkout() =>
        Assert.Empty(Blocking(Map(), Map(), Map(("scratch", A)), Map(("other", B))));

    [Fact]
    public void Only_the_colliding_untracked_file_is_reported() =>
        Assert.Equal(
            ["collide"],
            Blocking(Map(), Map(), Map(("keep", A), ("collide", A), ("also", A)), Map(("collide", B))));

    /// <summary>
    /// Stricter than Git, deliberately: Git allows a switch when the local change cannot
    /// conflict with the target.
    /// </summary>
    [Fact]
    public void A_local_change_blocks_even_when_the_target_does_not_touch_it() =>
        Assert.Equal(["a"], Blocking(Map(("a", A)), Map(("a", B)), Map(("a", B)), Map(("z", A))));

    [Fact]
    public void A_path_blocking_for_two_reasons_is_listed_once() =>
        Assert.Equal(["a"], Blocking(Map(("a", A)), Map(("a", B)), Map(("a", C)), Map(("a", A))));

    [Fact]
    public void Blocking_paths_come_back_in_utf8_byte_order() =>
        Assert.Equal(
            ["a.txt", "Ａ.txt", "\U0001F600.txt"],
            Blocking(
                Map(), Map(),
                Map(("\U0001F600.txt", A), ("Ａ.txt", A), ("a.txt", A)),
                Map(("\U0001F600.txt", B), ("Ａ.txt", B), ("a.txt", B))));
}
