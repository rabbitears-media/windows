using System.Security.Cryptography;
using System.Text;

namespace RabbitEars.Core.Artwork;

/// <summary>
/// Artwork bytes kept on disk for when the server can't send them: a file per address, up to a
/// bound on their total size, the least recently kept out first. Best effort: a file that can't
/// be written or read is as if never kept.
/// </summary>
public sealed class ArtworkShelf(string folder, long maxBytes = ArtworkShelf.DefaultMaxBytes)
{
    public const long DefaultMaxBytes = 512L * 1024 * 1024;

    private readonly object gate = new();

    /// <summary>The bytes on disk, counted at the first write.</summary>
    private long? total;

    public string Folder { get; } = folder;

    /// <summary>The copy last kept of the address; null when none.</summary>
    public byte[]? Read(string url)
    {
        try
        {
            return File.ReadAllBytes(PathOf(url));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Keeps bytes as the address's copy, trimming the shelf to its bound.</summary>
    public void Write(string url, byte[] bytes)
    {
        if (bytes.Length > maxBytes) return;
        try
        {
            Directory.CreateDirectory(Folder);
            var path = PathOf(url);
            var part = $"{path}.{Guid.NewGuid():N}.part";
            File.WriteAllBytes(part, bytes);
            long replaced;
            lock (gate)
            {
                total ??= Files().Sum(f => f.Length);
                replaced = File.Exists(path) ? new FileInfo(path).Length : 0;
                File.Move(part, path, overwrite: true);
                total += bytes.Length - replaced;
                // A tenth under the bound, so a full shelf is not listed at every write.
                if (total > maxBytes) Trim(maxBytes - maxBytes / 10);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Best effort, as a shelf wiped with the replica meanwhile.
        }
    }

    private void Trim(long to)
    {
        foreach (var file in Files().OrderBy(f => f.LastWriteTimeUtc))
        {
            if (total <= to) return;
            file.Delete();
            total -= file.Length;
        }
    }

    private IEnumerable<FileInfo> Files() =>
        new DirectoryInfo(Folder).EnumerateFiles().Where(f => !f.Name.EndsWith(".part", StringComparison.Ordinal));

    private string PathOf(string url) => Path.Combine(Folder, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(url))));
}
