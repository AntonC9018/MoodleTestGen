using System.Diagnostics;
using System.Reflection;
using System.Security.Cryptography;

namespace MoodleTestGen.Print;

/// <summary>
/// Extracts embedded resources into a per-user cache directory so they can be executed or opened by external tools.
/// Cached files are only trusted when their content hash matches the embedded resource.
/// </summary>
internal static class EmbeddedResourceCache
{
    private static readonly UnixFileMode PrivateDirectoryMode =
        UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    /// <summary>The per-user cache root. There is deliberately no shared temp directory fallback.</summary>
    public static string SelectCacheDirectory()
    {
        if (OperatingSystem.IsWindows())
        {
            var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            Debug.Assert(!string.IsNullOrEmpty(localAppData));
            return Path.Combine(path1: localAppData, path2: "MoodleTestGen", path3: "Print", path4: "cache");
        }
        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        Debug.Assert(!string.IsNullOrEmpty(userProfile));
        if (OperatingSystem.IsMacOS())
        {
            return Path.Combine(paths: [userProfile, "Library", "Caches", "MoodleTestGen", "Print"]);
        }
        var xdgCache = Environment.GetEnvironmentVariable("XDG_CACHE_HOME");
        var cacheRoot = string.IsNullOrWhiteSpace(xdgCache)
            ? Path.Combine(path1: userProfile, path2: ".cache")
            : xdgCache;
        return Path.Combine(path1: cacheRoot, path2: "MoodleTestGen", path3: "Print");
    }

    public static byte[] ReadResource(Assembly assembly, string resourceName)
    {
        using var resource = assembly.GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException("Embedded resource was not found.");
        using var memory = new MemoryStream();
        resource.CopyTo(memory);
        return memory.ToArray();
    }

    /// <summary>
    /// Returns the path of a cached file with exactly the given content, (re)writing it atomically if needed.
    /// </summary>
    /// <param name="fileNamePrefix">The file name without the content hash and extension.</param>
    public static string EnsureFile(
        byte[] bytes,
        string fileNamePrefix,
        string extension,
        string subdirectory = "")
    {
        var hash = SHA256.HashData(bytes);
        var hashString = Convert.ToHexString(hash).ToLowerInvariant();
        var fileName = $"{fileNamePrefix}-{hashString[..16]}{extension}";
        var directory = Path.Combine(path1: SelectCacheDirectory(), path2: subdirectory);
        CreatePrivateDirectory(directory);
        var destination = Path.Combine(path1: directory, path2: fileName);
        if (File.Exists(destination))
        {
            var existingHash = SHA256.HashData(File.ReadAllBytes(destination));
            if (existingHash.AsSpan().SequenceEqual(hash))
            {
                return destination;
            }
        }

        var temporaryFileName = $".{fileName}.{Guid.NewGuid():N}.tmp";
        var temporary = Path.Combine(path1: directory, path2: temporaryFileName);
        try
        {
            WritePrivateFile(path: temporary, bytes: bytes);
            File.Move(sourceFileName: temporary, destFileName: destination, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary))
            {
                File.Delete(temporary);
            }
        }
        return destination;
    }

    private static void CreatePrivateDirectory(string directory)
    {
        if (OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(directory);
            return;
        }
        Directory.CreateDirectory(path: directory, unixCreateMode: PrivateDirectoryMode);
        // The directory may have existed already, possibly writable by others.
        // chmod only succeeds for the owner (or root), so this also proves we own the directory;
        // let it throw otherwise. A 0700 directory we own cannot be modified by anyone else,
        // so nobody can swap the hash-verified file before an external tool opens it.
        File.SetUnixFileMode(path: directory, mode: PrivateDirectoryMode);
    }

    private static void WritePrivateFile(string path, byte[] bytes)
    {
        var options = new FileStreamOptions
        {
            Mode = FileMode.CreateNew,
            Access = FileAccess.Write,
        };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }
        using var stream = new FileStream(path, options);
        stream.Write(bytes);
    }
}
