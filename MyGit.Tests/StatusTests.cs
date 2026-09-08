namespace MyGit.Tests;

/// <summary>
/// The comparison truth table, exercised as a pure function. No repository is constructed:
/// every case is three dictionaries in, one result out.
/// </summary>
public class StatusTests
{
    // Three distinct hashes standing in for three distinct file contents.
    private const string A = "1111111111111111111111111111111111111111";
    private const string B = "2222222222222222222222222222222222222222";
    private const string C = "3333333333333333333333333333333333333333";

    private static Dictionary<string, string> Map(string? hash) =>
        hash is null
            ? new Dictionary<string, string>(StringComparer.Ordinal)
            : new Dictionary<string, string>(StringComparer.Ordinal) { ["f"] = hash };

    private static StatusResult Compare(string? head, string? index, string? disk) =>
        Status.Compare(Map(head), Map(index), Map(disk));

    // ---- the six rows ----

    [Fact]
    public void Not_in_head_but_in_index_is_staged_as_added() =>
        Assert.Equal(new StatusEntry("f", StatusChange.Added), Assert.Single(Compare(null, A, A).Staged));

    [Fact]
    public void In_both_with_different_hashes_is_staged_as_modified() =>
        Assert.Equal(new StatusEntry("f", StatusChange.Modified), Assert.Single(Compare(A, B, B).Staged));

    [Fact]
    public void In_head_but_not_in_index_is_staged_as_deleted() =>
        Assert.Equal(new StatusEntry("f", StatusChange.Deleted), Assert.Single(Compare(A, null, null).Staged));

    [Fact]
    public void On_disk_with_a_different_hash_is_not_staged_modified() =>
        Assert.Equal(new StatusEntry("f", StatusChange.Modified), Assert.Single(Compare(A, A, B).NotStaged));

    [Fact]
    public void In_index_but_absent_from_disk_is_not_staged_deleted() =>
        Assert.Equal(new StatusEntry("f", StatusChange.Deleted), Assert.Single(Compare(A, A, null).NotStaged));

    [Fact]
    public void On_disk_and_not_in_the_index_is_untracked() =>
        Assert.Equal("f", Assert.Single(Compare(null, null, A).Untracked));

    // ---- a path may land in two sections at once ----

    /// <summary>
    /// Staged and not-staged are independent passes, not branches of one decision. Written as
    /// if/else, each of these would report only the first section.
    /// </summary>
    [Theory]
    [InlineData(A, B, C, StatusChange.Modified, StatusChange.Modified)]  // committed, staged, then changed again
    [InlineData(null, A, B, StatusChange.Added, StatusChange.Modified)]  // newly staged, then changed again
    [InlineData(null, A, null, StatusChange.Added, StatusChange.Deleted)]// newly staged, then removed from disk
    public void A_path_can_be_staged_and_unstaged_at_once(
        string? head, string index, string? disk, StatusChange expectedStaged, StatusChange expectedNotStaged)
    {
        var status = Compare(head, index, disk);

        Assert.Equal(new StatusEntry("f", expectedStaged), Assert.Single(status.Staged));
        Assert.Equal(new StatusEntry("f", expectedNotStaged), Assert.Single(status.NotStaged));
    }

    // ---- edges ----

    [Fact]
    public void All_three_agreeing_is_clean()
    {
        var status = Compare(A, A, A);

        Assert.True(status.IsClean);
        Assert.Empty(status.Staged);
        Assert.Empty(status.NotStaged);
        Assert.Empty(status.Untracked);
    }

    [Fact]
    public void An_empty_head_is_the_no_commits_case_not_an_error()
    {
        var status = Status.Compare(
            new Dictionary<string, string>(StringComparer.Ordinal),
            new Dictionary<string, string>(StringComparer.Ordinal) { ["a"] = A, ["b"] = B },
            new Dictionary<string, string>(StringComparer.Ordinal) { ["a"] = A, ["b"] = B });

        Assert.Equal([StatusChange.Added, StatusChange.Added], status.Staged.Select(entry => entry.Change));
        Assert.Empty(status.NotStaged);
    }

    [Fact]
    public void An_untracked_file_alone_is_not_clean() =>
        Assert.False(Compare(null, null, A).IsClean);

    [Fact]
    public void Output_is_ordered_by_utf8_bytes()
    {
        var status = Status.Compare(
            new Dictionary<string, string>(StringComparer.Ordinal),
            new Dictionary<string, string>(StringComparer.Ordinal),
            new Dictionary<string, string>(StringComparer.Ordinal) { ["😀.txt"] = A, ["Ａ.txt"] = A, ["a.txt"] = A });

        Assert.Equal(["a.txt", "Ａ.txt", "😀.txt"], status.Untracked);
    }
}
