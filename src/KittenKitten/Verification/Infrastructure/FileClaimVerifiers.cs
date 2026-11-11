using System.Security.Cryptography;
using MeOwVERsE.KittenKitten.Verification.Domain;

namespace MeOwVERsE.KittenKitten.Verification.Infrastructure;

internal static class WorkspacePath
{
    public static string Resolve(string root, string relative)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(relative);
        if (Path.IsPathRooted(relative)) throw new ArgumentException("Expected a workspace relative path.");
        var fullRoot = Path.GetFullPath(root);
        var current = fullRoot;
        foreach (var part in relative.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (part == "..") throw new ArgumentException("Parent path traversal is forbidden.");
            current = Path.Combine(current, part);
            // Resolve each link before traversing its descendants.
            FileSystemInfo entry = Directory.Exists(current) ? new DirectoryInfo(current) : new FileInfo(current);
            if (entry.LinkTarget is not null) current = entry.ResolveLinkTarget(true)!.FullName;
            if (!Path.GetFullPath(current).StartsWith(fullRoot + Path.DirectorySeparatorChar, StringComparison.Ordinal)
                && Path.GetFullPath(current) != fullRoot)
                throw new ArgumentException("Path escapes workspace.");
        }
        return current;
    }
}

public abstract class FileClaimVerifier : IClaimVerifier
{
    public abstract ClaimKind Kind { get; }
    public Task<ClaimMeasurement> Verify(Claim claim, string workspaceRoot, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try { return Task.FromResult(Measure(claim, workspaceRoot)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        { return Task.FromResult(ClaimMeasurement.From(false, new { Error = ex.Message })); }
    }
    protected abstract ClaimMeasurement Measure(Claim claim, string root);
}
public sealed class FileExistsVerifier : FileClaimVerifier
{
    public override ClaimKind Kind => ClaimKind.FileExists;
    protected override ClaimMeasurement Measure(Claim claim, string root)
    {
        var c = (FileExistsClaim)claim;
        var exists = File.Exists(WorkspacePath.Resolve(root, c.Path));
        return ClaimMeasurement.From(exists == c.Expected, new { Exists = exists });
    }
}
public sealed class LineCountVerifier : FileClaimVerifier
{
    public override ClaimKind Kind => ClaimKind.LineCount;
    protected override ClaimMeasurement Measure(Claim claim, string root)
    {
        var c = (LineCountClaim)claim;
        var count = File.ReadLines(WorkspacePath.Resolve(root, c.Path)).LongCount();
        return ClaimMeasurement.From(count == c.Expected, new { LineCount = count });
    }
}
public sealed class FileHashVerifier : FileClaimVerifier
{
    public override ClaimKind Kind => ClaimKind.FileHash;
    protected override ClaimMeasurement Measure(Claim claim, string root)
    {
        var c = (FileHashClaim)claim;
        using var stream = File.OpenRead(WorkspacePath.Resolve(root, c.Path));
        var hash = Convert.ToHexString(SHA256.HashData(stream));
        return ClaimMeasurement.From(string.Equals(hash, c.ExpectedSha256, StringComparison.OrdinalIgnoreCase), new { Sha256 = hash });
    }
}
public sealed class SetEqualsVerifier : FileClaimVerifier
{
    public override ClaimKind Kind => ClaimKind.SetEquals;
    protected override ClaimMeasurement Measure(Claim claim, string root)
    {
        var c = (SetEqualsClaim)claim;
        var path = WorkspacePath.Resolve(root, c.Path);
        var actual = (c.Source switch
        {
            SetSource.DirectoryEntries => Directory.EnumerateFileSystemEntries(path).Select(p => Path.GetFileName(p)),
            SetSource.FileLines => File.ReadLines(path),
            _ => throw new ArgumentException("Unknown set source.")
        }).ToHashSet(StringComparer.Ordinal);
        var expected = c.Expected.ToHashSet(StringComparer.Ordinal);
        var missing = expected.Except(actual).Order(StringComparer.Ordinal).ToArray();
        var extra = actual.Except(expected).Order(StringComparer.Ordinal).ToArray();
        return ClaimMeasurement.From(missing.Length == 0 && extra.Length == 0,
            new { Actual = actual.Order(StringComparer.Ordinal).ToArray(), Missing = missing, Extra = extra });
    }
}
