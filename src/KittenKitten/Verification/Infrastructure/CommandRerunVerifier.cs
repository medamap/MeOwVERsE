using System.ComponentModel;
using System.Diagnostics;
using Cysharp.Diagnostics;
using MeOwVERsE.KittenKitten.Verification.Domain;

namespace MeOwVERsE.KittenKitten.Verification.Infrastructure;

// Only composition-root configuration supplies executables and arguments. Claims supply a reference.
public sealed record CommandTemplate(string Reference, string Executable, IReadOnlyList<string> Arguments,
    TimeSpan Timeout);

public sealed class CommandRerunVerifier : IClaimVerifier
{
    private readonly IReadOnlyDictionary<string, CommandTemplate> commands;
    public CommandRerunVerifier(IEnumerable<CommandTemplate> templates)
    {
        commands = templates.Select(t =>
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(t.Reference);
            if (!Path.IsPathFullyQualified(t.Executable)) throw new ArgumentException("Command executable must be absolute.");
            if (t.Timeout <= TimeSpan.Zero || t.Timeout.TotalMilliseconds > uint.MaxValue - 1)
                throw new ArgumentException("Command timeout must be finite and positive.");
            return t with { Arguments = Array.AsReadOnly(t.Arguments.ToArray()) };
        }).ToDictionary(t => t.Reference, StringComparer.Ordinal);
    }
    public ClaimKind Kind => ClaimKind.CommandRerun;
    public async Task<ClaimMeasurement> Verify(Claim claim, string workspaceRoot, CancellationToken cancellationToken = default)
    {
        var c = (CommandRerunClaim)claim;
        if (!commands.TryGetValue(c.CommandRef, out var template))
            return ClaimMeasurement.From(false, new { Error = "Command is not allowed.", c.CommandRef });
        cancellationToken.ThrowIfCancellationRequested();
        using var timeout = new CancellationTokenSource(template.Timeout);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
        try
        {
            var start = new ProcessStartInfo(template.Executable)
            {
                WorkingDirectory = Path.GetFullPath(workspaceRoot), UseShellExecute = false,
                RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true
            };
            foreach (var argument in template.Arguments) start.ArgumentList.Add(argument);
            var (process, stdout, stderr) = ProcessX.GetDualAsyncEnumerable(start);
            using (process)
            {
                process.StandardInput.Close();
                using var cancellation = linked.Token.Register(() =>
                {
                    try { process.Kill(entireProcessTree: true); }
                    catch (InvalidOperationException) { }
                });
                var output = new List<string>();
                var errors = new List<string>();
                // ProcessX owns process lifetime through its stdout enumerator.
                await using var enumerator = stdout.GetAsyncEnumerator();
                async Task ReadOutput()
                {
                    while (await enumerator.MoveNextAsync()) if (output.Count < 1000) output.Add(enumerator.Current);
                }
                async Task ReadError()
                {
                    await foreach (var line in stderr) if (errors.Count < 1000) errors.Add(line);
                }
                try { await Task.WhenAll(ReadOutput(), ReadError()); }
                catch (ProcessErrorException) { }
                await process.WaitForExitAsync(CancellationToken.None);
                cancellationToken.ThrowIfCancellationRequested();
                return ClaimMeasurement.From(!timeout.IsCancellationRequested && process.ExitCode == c.ExpectedExitCode,
                    new { ExitCode = process.ExitCode, TimedOut = timeout.IsCancellationRequested, Stdout = output, Stderr = errors });
            }
        }
        catch (Exception ex) when (ex is Win32Exception or IOException or UnauthorizedAccessException or ArgumentException)
        { return ClaimMeasurement.From(false, new { Error = ex.Message }); }
    }
}
