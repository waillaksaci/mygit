using System.Text;
using MyGit.Objects;

namespace MyGit.Tests;

/// <summary>
/// Tree bodies assembled byte by byte, bypassing <see cref="Tree.Serialize"/> and its
/// validation - the only way to build the malformed trees the guards exist to refuse.
/// </summary>
internal static class RawTree
{
    /// <summary>The blob for "hello world". Reading a tree never loads its blobs.</summary>
    public const string SomeBlob = "95d09f2b10159347eece71399a7e2e907ea3df4f";

    /// <summary>One entry: mode, space, name, NUL, 20 raw hash bytes.</summary>
    public static byte[] Entry(string name, string mode = Tree.FileMode, string hash = SomeBlob) =>
    [
        .. Encoding.ASCII.GetBytes(mode),
        (byte)' ',
        .. Encoding.UTF8.GetBytes(name),
        0,
        .. Convert.FromHexString(hash),
    ];

    /// <summary>
    /// Stores a tree holding one file at <paramref name="path"/> - one tree object per
    /// directory, innermost first - and returns the root tree's hash.
    /// </summary>
    public static string StoreWithFileAt(TempRepository repository, string path)
    {
        var segments = path.Split('/');
        var hash = repository.StoreObject(GitObject.Tree, Entry(segments[^1]));

        for (var i = segments.Length - 2; i >= 0; i--)
        {
            hash = repository.StoreObject(GitObject.Tree, Entry(segments[i], Tree.DirectoryMode, hash));
        }

        return hash;
    }
}
