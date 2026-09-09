namespace MyGit.Tests;

/// <summary>
/// Branch name rules, a deliberate subset of <c>git check-ref-format</c>. Verified against that
/// command by hand for 21 names; these pin the classes rather than the whole rule set.
/// </summary>
public class BranchNameTests
{
    [Theory]
    [InlineData("main")]
    [InlineData("feature")]
    [InlineData("feature/nested")]
    [InlineData("v1.2.3")]
    [InlineData("a-b_c")]
    [InlineData("lock.name")]
    [InlineData("Ａwide")]
    [InlineData("\U0001F600emoji")]
    public void Usable_names_are_accepted(string name) =>
        Assert.True(Repository.IsValidBranchName(name));

    [Theory]
    [InlineData("")]
    // '.' and '..' as whole components would resolve outside refs/heads
    [InlineData(".")]
    [InlineData("..")]
    [InlineData("a/./b")]
    [InlineData("a/../b")]
    // Git rejects ".." anywhere, not only as a component. Accepting it would be the one place
    // mygit produces a ref Git refuses to name.
    [InlineData("foo..bar")]
    // whitespace and control characters
    [InlineData("has space")]
    [InlineData("has\ttab")]
    [InlineData("has\nnewline")]
    [InlineData("hascontrol")]
    // characters Git reserves for revision syntax, plus the Windows separator
    [InlineData("back\\slash")]
    [InlineData("tilde~x")]
    [InlineData("caret^x")]
    [InlineData("colon:x")]
    [InlineData("question?x")]
    [InlineData("star*x")]
    [InlineData("bracket[x")]
    // separator placement
    [InlineData("/leading")]
    [InlineData("trailing/")]
    [InlineData("double//slash")]
    // .lock, rejected per component rather than only at the end
    [InlineData("name.lock")]
    [InlineData("a/b.lock")]
    public void Unusable_names_are_rejected(string name) =>
        Assert.False(Repository.IsValidBranchName(name));

    [Fact]
    public void The_rejection_names_the_offending_string() =>
        Assert.Equal(
            "'bad name' is not a valid branch name",
            Assert.Throws<MyGitException>(() => Repository.RequireValidBranchName("bad name")).Message);
}
