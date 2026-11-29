namespace MeOwVERsE.KittenKitten.AgentDispatch.Infrastructure;

/// <summary>
/// Canonicalizes a path so that two spellings of the same location compare equal.
/// A worker may report the path it acts on with every symlinked prefix already resolved
/// (on macOS the temporary area is <c>/var/folders/...</c>, and a peer that asks the OS for
/// its own location reports <c>/private/var/folders/...</c>), while the permitted roots are
/// spelled the way the host spelled them. Comparing the raw strings would refuse a path that
/// really is inside a permitted root.
/// </summary>
public static class PathCanonicalizer
{
    /// <summary>
    /// Returns the absolute, normalized form of the path with every symlinked prefix resolved.
    /// The path itself need not exist: the part that does not exist is kept as it was spelled.
    /// </summary>
    public static string Canonicalize(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var full = Path.GetFullPath(path);
        var root = Path.GetPathRoot(full);
        if (string.IsNullOrEmpty(root)) return full;
        // The remainder below the root is walked one segment at a time.
        var remainder = full[root.Length..];
        if (remainder.Length == 0) return root;
        var resolved = root;
        foreach (var segment in remainder.Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
        {
            var next = Path.Combine(resolved, segment);
            resolved = Resolve(next) ?? next;
        }
        return resolved;
    }

    /// <summary>The final target of the path when it is a symbolic link, otherwise null.</summary>
    private static string? Resolve(string path)
    {
        try
        {
            var info = new FileInfo(path);
            var target = info.LinkTarget;
            if (string.IsNullOrEmpty(target)) return null;
            return info.ResolveLinkTarget(true)?.FullName;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException
            or UnauthorizedAccessException)
        {
            // A path that cannot be inspected is kept as it was spelled.
        }
        return null;
    }
}
