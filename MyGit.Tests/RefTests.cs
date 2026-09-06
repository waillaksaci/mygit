using System.Text;

namespace MyGit.Tests;

public class RefTests
{
    private const string SomeHash = "95d09f2b10159347eece71399a7e2e907ea3df4f";

    /// <summary>
    /// HEAD's target is joined onto the repository root, so a traversal in it would let a
    /// crafted repository read and overwrite a file anywhere on the filesystem.
    /// </summary>
    [Theory]
    [InlineData("ref: ../../etc/passwd\n")]
    [InlineData("ref: refs/../../escape\n")]
    [InlineData("ref: /etc/passwd\n")]
    public void Head_pointing_outside_the_repository_is_refused(string head)
    {
        using var repository = new TempRepository();

        repository.WriteRepositoryFile("HEAD", Encoding.UTF8.GetBytes(head));

        Assert.Equal("corrupt HEAD", Assert.Throws<MyGitException>(Repository.ReadHeadRef).Message);
    }

    [Theory]
    [InlineData("95d09f2b10159347eece71399a7e2e907ea3df4f\n")]  // detached HEAD: out of scope
    [InlineData("refs/heads/main\n")]                            // missing the "ref: " prefix
    [InlineData("ref:refs/heads/main\n")]                        // missing the space
    [InlineData("ref: \n")]
    [InlineData("")]
    public void Head_that_is_not_a_symbolic_ref_is_refused(string head)
    {
        using var repository = new TempRepository();

        repository.WriteRepositoryFile("HEAD", Encoding.UTF8.GetBytes(head));

        Assert.Equal("corrupt HEAD", Assert.Throws<MyGitException>(Repository.ReadHeadRef).Message);
    }

    [Fact]
    public void A_branch_with_no_commits_resolves_to_null_rather_than_failing()
    {
        using var repository = new TempRepository();

        Assert.Equal("refs/heads/main", Repository.ReadHeadRef());
        Assert.Null(Repository.ResolveHead());
        Assert.False(repository.RepositoryFileExists(Path.Combine("refs", "heads", "main")));
    }

    [Fact]
    public void Ref_files_hold_forty_hex_characters_and_a_newline()
    {
        using var repository = new TempRepository();

        Repository.WriteRef("refs/heads/main", SomeHash);

        Assert.Equal($"{SomeHash}\n", Encoding.UTF8.GetString(repository.ReadRepositoryFile(Path.Combine("refs", "heads", "main"))));
        Assert.Equal(SomeHash, Repository.ResolveHead());
    }

    [Fact]
    public void A_ref_that_does_not_hold_a_hash_is_corrupt()
    {
        using var repository = new TempRepository();

        repository.WriteRepositoryFile(Path.Combine("refs", "heads", "main"), "not-a-hash\n"u8.ToArray());

        Assert.Equal("corrupt ref: refs/heads/main", Assert.Throws<MyGitException>(Repository.ResolveHead).Message);
    }
}
