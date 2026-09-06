using System.Text;

namespace MyGit.Tests;

/// <summary>
/// Regression tests for the compression layer, each one standing in for a specific mistake.
/// </summary>
public class CompressionTests
{
    /// <summary>
    /// The Phase 2 bug: .NET's ZLibStream creates its deflater on first write and emits nothing
    /// at all when nothing is written, so an empty payload produced a zero-byte "stream" that
    /// real zlib rejects as truncated. Flush() does not force the header either.
    /// </summary>
    [Fact]
    public void Empty_input_compresses_to_a_valid_zlib_stream()
    {
        var compressed = GitObject.Compress([]);

        Assert.Equal([0x78, 0x9c, 0x03, 0x00, 0x00, 0x00, 0x00, 0x01], compressed);
        Assert.Equal([], GitObject.Decompress(compressed));
    }

    /// <summary>
    /// Catches a regression to DeflateStream, whose raw output has no zlib header and which
    /// real Git cannot read - a failure that is otherwise invisible until Git sees the file.
    /// </summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(11)]
    [InlineData(4096)]
    public void Compressed_output_begins_with_the_zlib_header(int length)
    {
        var payload = new byte[length];
        new Random(length).NextBytes(payload);

        var compressed = GitObject.Compress(payload);

        Assert.Equal(0x78, compressed[0]);
        Assert.Equal(0x9c, compressed[1]);
        Assert.Equal(payload, GitObject.Decompress(compressed));
    }

    [Fact]
    public void Round_trip_preserves_binary_that_is_not_valid_text()
    {
        var payload = new byte[4096];
        new Random(1).NextBytes(payload);

        Assert.Equal(payload, GitObject.Decompress(GitObject.Compress(payload)));
    }

    [Fact]
    public void Serialize_produces_the_header_git_hashes()
    {
        var serialized = GitObject.Serialize(GitObject.Blob, "hello world"u8);

        Assert.Equal("blob 11\0hello world", Encoding.ASCII.GetString(serialized));
    }
}
