using CampusCare.Application.Interfaces;
using Microsoft.Extensions.Configuration;

namespace CampusCare.Infrastructure.FileStorage;

/// <summary>
/// Stores uploads on disk under a random name (never the user-supplied one) and returns the
/// relative path to keep in SQL. Swap for blob storage in production without touching callers.
/// </summary>
public class LocalFileStorage(IConfiguration config) : IFileStorage
{
    private string Root => Path.GetFullPath(config["Storage:Path"] ?? "uploads");

    public async Task<string> SaveAsync(Stream content, string extension, CancellationToken ct = default)
    {
        var now = DateTime.UtcNow;
        var relative = Path.Combine(now.ToString("yyyy"), now.ToString("MM"), $"{Guid.NewGuid():N}{extension}");
        var full = Path.Combine(Root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);

        await using var file = File.Create(full);
        await content.CopyToAsync(file, ct);
        return relative.Replace('\\', '/');
    }

    public Task<Stream?> OpenAsync(string relativePath, CancellationToken ct = default)
    {
        var root = Root.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var full = Path.GetFullPath(Path.Combine(root, relativePath));

        // Guard against path traversal: the resolved path must stay inside the storage root.
        if (!full.StartsWith(root, StringComparison.Ordinal) || !File.Exists(full))
            return Task.FromResult<Stream?>(null);

        return Task.FromResult<Stream?>(File.OpenRead(full));
    }
}
