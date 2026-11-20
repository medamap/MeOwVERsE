using System.ComponentModel;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MeOwVERsE.KittenKitten.AgentDispatch.Domain;

namespace MeOwVERsE.KittenKitten.AgentDispatch.Infrastructure;

/// <summary>Hashes porcelain status, paths and content, including staged and untracked changes.</summary>
public sealed class GitBaselineCapture : IBaselineCapture
{
    public async Task<string?> CaptureAsync(string workingDirectory, CancellationToken cancellationToken = default)
    {
        try
        {
            var repo = await Git("rev-parse", "--show-toplevel");
            if (repo is null) return null;
            var head = await Git("rev-parse", "--verify", "HEAD");
            var status = await Git("status", "--porcelain=v1", "-z", "--untracked-files=all");
            var diff = await Git("diff", "HEAD", "--binary", "--no-ext-diff", "--no-textconv");
            if (head is null || status is null || diff is null) return null;
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            Append(status); Append(diff);
            var entries = status.Split('\0', StringSplitOptions.RemoveEmptyEntries);
            for (var i = 0; i < entries.Length; i++)
            {
                var entry = entries[i];
                var path = entry[3..];
                // Execution ownership files are control state, held exclusively while capturing.
                if (path.EndsWith(".execution.lock", StringComparison.Ordinal)) continue;
                Append(path);
                var fullPath = Path.Combine(repo.TrimEnd('\r', '\n'), path);
                var info = new FileInfo(fullPath);
                if (info.LinkTarget is { } target) Append(target);
                else if (File.Exists(fullPath))
                {
                    await using var file = File.OpenRead(fullPath);
                    var contentHash = await SHA256.HashDataAsync(file, cancellationToken);
                    hash.AppendData(contentHash);
                }
                if (entry[0] is 'R' or 'C' || entry[1] is 'R' or 'C') Append(entries[++i]);
            }
            return JsonSerializer.Serialize(new { head = head.Trim(), dirtyHash = Convert.ToHexStringLower(hash.GetHashAndReset()),
                capturedAt = DateTimeOffset.UtcNow, isRepository = true });

            void Append(string value)
            {
                hash.AppendData(Encoding.UTF8.GetBytes(value));
                hash.AppendData([0]);
            }
        }
        catch (Exception ex) when (ex is Win32Exception or IOException or UnauthorizedAccessException or InvalidOperationException)
        { return null; }

        async Task<string?> Git(params string[] arguments)
        {
            var info = new ProcessStartInfo("git") { WorkingDirectory = workingDirectory,
                UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
            foreach (var arg in arguments) info.ArgumentList.Add(arg);
            info.Environment["GIT_OPTIONAL_LOCKS"] = "0";
            using var process = Process.Start(info)!;
            using var registration = cancellationToken.Register(() =>
            {
                try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
            });
            var output = process.StandardOutput.ReadToEndAsync(cancellationToken);
            var error = process.StandardError.ReadToEndAsync(cancellationToken);
            await Task.WhenAll(output, error);
            await process.WaitForExitAsync(cancellationToken);
            return process.ExitCode == 0 ? await output : null;
        }
    }
}
