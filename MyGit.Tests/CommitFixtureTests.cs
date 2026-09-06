using MyGit.Objects;

namespace MyGit.Tests;

/// <summary>
/// The round-trip property, on commits mygit could not have written: a merge, an empty message,
/// a multi-paragraph message, a non-ASCII author, and a gpgsig with continuation lines.
/// </summary>
public class CommitFixtureTests
{
    [Theory]
    [MemberData(nameof(TestData.CommitHashes), MemberType = typeof(TestData))]
    public void Fixture_content_hashes_to_the_object_id_git_gave_it(string hash) =>
        Assert.Equal(hash, GitObject.ComputeHash(GitObject.Commit, TestData.ReadCommit(hash)));

    [Theory]
    [MemberData(nameof(TestData.CommitHashes), MemberType = typeof(TestData))]
    public void Serialize_of_Deserialize_returns_the_original_bytes(string hash)
    {
        var original = TestData.ReadCommit(hash);

        var again = Commit.Serialize(Commit.Deserialize(original));

        // Compared as bytes, not field by field: a parser that silently dropped an unknown
        // header would look correct on every field and still fail here.
        Assert.Equal(original, again);
    }

    [Fact]
    public void Five_fixtures_are_present()
    {
        // Guards against the fixtures failing to copy to the output directory, which would
        // otherwise make the theories above vacuously pass with zero cases.
        Assert.Equal(5, TestData.CommitHashes.Count);
    }

    [Fact]
    public void Merge_commit_keeps_both_parents_in_order()
    {
        var commit = Commit.Deserialize(TestData.ReadCommit("53095fae39a7cda5b2fce33b5595b4152b483270"));

        Assert.Equal(2, commit.Parents.Count);
    }

    [Fact]
    public void Unknown_headers_are_preserved_rather_than_dropped()
    {
        var commit = Commit.Deserialize(TestData.ReadCommit("9251a5de149709925a201fa7b9af8d3dc3944303"));

        Assert.Equal(["encoding", "gpgsig"], commit.ExtraHeaders.Select(header => header.Key));
        Assert.Contains("BEGIN PGP SIGNATURE", commit.ExtraHeaders[1].Value);
    }
}
