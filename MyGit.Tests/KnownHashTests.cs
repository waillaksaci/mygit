using System.Text;
using MyGit.Objects;

namespace MyGit.Tests;

/// <summary>
/// Anchors. Every hash asserted here was produced by real Git - <c>git hash-object</c>,
/// <c>git write-tree</c>, <c>git rev-parse HEAD</c> - and pasted in as a constant. Nothing in
/// this file compares mygit against itself, so a break means something fundamental moved
/// rather than that two of our own components disagree.
/// </summary>
public class KnownHashTests
{
    private const string HelloWorldBlob = "95d09f2b10159347eece71399a7e2e907ea3df4f";
    private const string GoodbyeWorldBlob = "b8f852e743d0ebbea572938e0f3c0f6070034ac0";
    private const string EmptyBlob = "e69de29bb2d1d6434b8b29ae775ad8c2e48c5391";
    private const string EmptyTree = "4b825dc642cb6eb9a060e54bf8d69288fbee4904";

    // git write-tree over an index holding only hw.txt = "hello world".
    private const string RootTree = "e97d6b0243e06885864912a9a168c11984d565f8";

    // ...and after adding bye.txt = "goodbye".
    private const string SecondTree = "17265d18039bdd841aac1d24ffb0e821262a3a72";

    private const string RootCommit = "1e88eb35a3d325992123c3501866e9f4e17e2e5a";
    private const string SecondCommit = "01880c2a07d0079986a361f2fabf64e34ed7e1af";

    /// <summary>
    /// The identity is fixed in code, never read from MYGIT_AUTHOR_*: a test that depends on
    /// ambient environment variables passes on the machine that set them and nowhere else.
    /// Real Git was given the same values through GIT_AUTHOR_* / GIT_COMMITTER_* to produce
    /// the commit hashes above.
    /// </summary>
    private static Signature FixedSignature =>
        new("Wail", "wail@example.com", DateTimeOffset.FromUnixTimeSeconds(1788692601).ToOffset(TimeSpan.FromHours(3)));

    [Theory]
    [InlineData("hello world", HelloWorldBlob)]
    [InlineData("goodbye world", GoodbyeWorldBlob)]
    [InlineData("", EmptyBlob)]
    public void Blob_hash_matches_git_hash_object(string content, string expected) =>
        Assert.Equal(expected, GitObject.ComputeHash(GitObject.Blob, Encoding.UTF8.GetBytes(content)));

    [Fact]
    public void Empty_tree_hash_matches_git() =>
        Assert.Equal(EmptyTree, GitObject.ComputeHash(GitObject.Tree, Tree.Serialize([])));

    [Fact]
    public void Single_file_tree_hash_matches_git_write_tree() =>
        Assert.Equal(
            RootTree,
            GitObject.ComputeHash(GitObject.Tree, Tree.Serialize([new TreeEntry(Tree.FileMode, "hw.txt", HelloWorldBlob)])));

    [Fact]
    public void Root_commit_hash_matches_git_rev_parse()
    {
        var commit = new Commit(RootTree, [], FixedSignature, FixedSignature, [], "first");

        Assert.Equal(RootCommit, GitObject.ComputeHash(GitObject.Commit, Commit.Serialize(commit)));
    }

    [Fact]
    public void Second_commit_hash_matches_git_rev_parse()
    {
        var commit = new Commit(SecondTree, [RootCommit], FixedSignature, FixedSignature, [], "second");

        Assert.Equal(SecondCommit, GitObject.ComputeHash(GitObject.Commit, Commit.Serialize(commit)));
    }
}
