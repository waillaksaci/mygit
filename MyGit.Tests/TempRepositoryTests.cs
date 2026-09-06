namespace MyGit.Tests;

public class TempRepositoryTests
{
    [Fact]
    public void Init_creates_the_repository_layout()
    {
        using var repository = new TempRepository();

        Assert.True(repository.RepositoryFileExists("HEAD"));
        Assert.Equal("ref: refs/heads/main\n", System.Text.Encoding.UTF8.GetString(repository.ReadRepositoryFile("HEAD")));
        Assert.True(Directory.Exists(Path.Combine(repository.Root, ".mygit", "objects")));
        Assert.True(Directory.Exists(Path.Combine(repository.Root, ".mygit", "refs", "heads")));
    }

    [Fact]
    public void Dispose_deletes_the_directory_even_when_the_test_body_throws()
    {
        string? root = null;

        // Bound to an Action explicitly: a block lambda whose last statement is a throw is
        // convertible to any delegate type, and would otherwise bind to the async overload.
        Action failingTest = () =>
        {
            using var repository = new TempRepository();
            root = repository.Root;

            Assert.True(Directory.Exists(root));
            throw new InvalidOperationException("simulated test failure");
        };

        var thrown = Assert.Throws<InvalidOperationException>(failingTest);

        Assert.Equal("simulated test failure", thrown.Message);
        Assert.NotNull(root);
        Assert.False(Directory.Exists(root));
    }

    [Fact]
    public void Each_fixture_gets_its_own_directory_and_restores_the_working_directory()
    {
        var before = Directory.GetCurrentDirectory();

        string firstRoot;
        using (var first = new TempRepository())
        {
            firstRoot = first.Root;
            Assert.Equal(first.Root, Directory.GetCurrentDirectory());
        }

        using var second = new TempRepository();

        Assert.NotEqual(firstRoot, second.Root);
        Assert.False(Directory.Exists(firstRoot));

        second.Dispose();
        Assert.Equal(before, Directory.GetCurrentDirectory());
    }
}
