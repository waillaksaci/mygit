using System.Text;

namespace MyGit.Tests;

/// <summary>
/// The object store's two integrity guarantees, each pinned by the way it was found to matter.
/// </summary>
public class ObjectStoreTests
{
    /// <summary>
    /// ZLibStream does not throw on a truncated stream - it returns whatever inflated before
    /// the data ran out. So the header's declared length is not belt-and-braces, it is the
    /// only thing standing between truncation and a silently short object.
    /// </summary>
    [Fact]
    public void Truncated_object_is_caught_by_the_declared_length()
    {
        using var repository = new TempRepository();

        var hash = Repository.WriteObject(GitObject.Blob, "hello world"u8);
        var path = Path.Combine("objects", hash[..2], hash[2..]);
        var intact = repository.ReadRepositoryFile(path);

        repository.WriteRepositoryFile(path, intact[..12]);

        var error = Assert.Throws<MyGitException>(() => Repository.ReadObject(hash));

        Assert.Contains("declares 11 bytes but holds", error.Message);
    }

    /// <summary>
    /// An object that is internally consistent but stored under the wrong name: valid zlib,
    /// header and payload agree, only the address is a lie. Nothing but re-hashing finds it.
    /// </summary>
    [Fact]
    public void Object_filed_under_the_wrong_name_is_rejected()
    {
        using var repository = new TempRepository();

        var impostor = GitObject.Serialize(GitObject.Blob, "impostor"u8);
        var claimedHash = GitObject.ComputeHash(GitObject.Blob, "hello world"u8);

        repository.WriteRepositoryFile(
            Path.Combine("objects", claimedHash[..2], claimedHash[2..]),
            GitObject.Compress(impostor));

        var error = Assert.Throws<MyGitException>(() => Repository.ReadObject(claimedHash));

        Assert.Contains("content hashes to", error.Message);
        Assert.Contains(GitObject.HashSerialized(impostor), error.Message);
    }

    [Fact]
    public void Writing_the_same_object_twice_leaves_the_first_file_untouched()
    {
        using var repository = new TempRepository();

        var hash = Repository.WriteObject(GitObject.Blob, "hello world"u8);
        var path = Path.Combine(repository.Root, ".mygit", "objects", hash[..2], hash[2..]);
        var writtenAt = File.GetLastWriteTimeUtc(path);
        var bytes = File.ReadAllBytes(path);

        Assert.Equal(hash, Repository.WriteObject(GitObject.Blob, "hello world"u8));
        Assert.Equal(writtenAt, File.GetLastWriteTimeUtc(path));
        Assert.Equal(bytes, File.ReadAllBytes(path));
    }

    [Fact]
    public void Object_ids_are_validated_before_the_disk_is_touched()
    {
        using var repository = new TempRepository();

        foreach (var malformed in new[] { "95d09f", "95D09F2B10159347EECE71399A7E2E907EA3DF4F", "zz" })
        {
            var error = Assert.Throws<MyGitException>(() => Repository.ReadObject(malformed));
            Assert.Equal($"not a valid object name: {malformed}", error.Message);
        }
    }
}
