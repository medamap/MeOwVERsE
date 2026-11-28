using System.Diagnostics;
using System.Text;
using System.Text.Json;
using MeOwVERsE.KittenKitten.Common.Domain;
using MeOwVERsE.Nyajesty.Consultation.Application;

namespace MeOwVERsE.Nyajesty.Consultation.Infrastructure;

public sealed class Style3TopRunner : IStyle3TopRunner
{
    private readonly string? executable;
    private readonly string[] arguments;
    private readonly int timeoutSeconds, maxOutputBytes;

    public Style3TopRunner(Style3TopOptions options)
    {
        executable = options.Executable;
        arguments = [.. options.Arguments];
        timeoutSeconds = options.TimeoutSeconds;
        maxOutputBytes = options.MaxOutputBytes;
    }

    public string Provenance => JsonSerializer.Serialize(new { executable, arguments });

    public void RequireConfigured()
    {
        if (string.IsNullOrWhiteSpace(executable))
            throw Failure("unconfigured", "CLI top is not configured. Set Style3Top:Executable in Host startup configuration.");
        if (timeoutSeconds <= 0 || maxOutputBytes <= 0)
            throw Failure("configuration", "CLI top timeout and output cap must be positive.");
    }

    public async Task<string> RunAsync(string package, CancellationToken cancellationToken)
    {
        RequireConfigured();
        var start = new ProcessStartInfo(executable!)
        {
            UseShellExecute = false, RedirectStandardInput = true,
            RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true,
            StandardInputEncoding = new UTF8Encoding(false)
        };
        foreach (var arg in arguments) start.ArgumentList.Add(arg);
        using var process = new Process { StartInfo = start };
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));
        long total = 0;
        var oversized = false;
        var started = false;
        Task? completion = null;
        try
        {
            try { started = process.Start(); }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
            { throw Failure("launch_failed", "Configured CLI top could not be launched."); }
            if (!started) throw Failure("launch_failed", "Configured CLI top could not be launched.");
            var stdout = Capture(process.StandardOutput.BaseStream);
            var stderr = Capture(process.StandardError.BaseStream);
            var input = SendInput();
            completion = Task.WhenAll(stdout, stderr, input, process.WaitForExitAsync(deadline.Token));
            await completion.WaitAsync(deadline.Token);
            if (process.ExitCode != 0) throw Failure("exit_failed", $"CLI top exited with code {process.ExitCode}.");
            return await stdout;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw oversized ? Failure("output_limit", "CLI top exceeded the combined stdout/stderr output cap.")
                : Failure("timeout", "CLI top exceeded its configured timeout.");
        }
        catch (IOException)
        { throw Failure("io_failed", "CLI top input/output failed."); }
        finally
        {
            deadline.Cancel();
            if (started)
            {
                try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
                catch (InvalidOperationException) { }
            }
            // Observe and drain canceled pipe operations before disposing the process.
            if (completion is not null)
            {
                try { await completion; }
                catch (Exception) { }
            }
        }

        async Task SendInput()
        {
            try
            {
                await process.StandardInput.WriteAsync(package.AsMemory(), deadline.Token);
                process.StandardInput.Close();
            }
            catch (IOException)
            {
                // A child may close stdin before its nonzero exit is observable.
                // Resolve that outcome within the same deadline before classifying
                // the broken pipe, retaining timeout/output-limit cancellation.
                await process.WaitForExitAsync(deadline.Token);
                deadline.Token.ThrowIfCancellationRequested();
                if (process.ExitCode != 0)
                    throw Failure("exit_failed", $"CLI top exited with code {process.ExitCode}.");
                throw;
            }
        }
        async Task<string> Capture(Stream stream)
        {
            using var buffer = new MemoryStream();
            var chunk = new byte[4096];
            while (true)
            {
                var count = await stream.ReadAsync(chunk, deadline.Token);
                if (count == 0) break;
                if (Interlocked.Add(ref total, count) > maxOutputBytes)
                {
                    oversized = true;
                    deadline.Cancel();
                    deadline.Token.ThrowIfCancellationRequested();
                }
                buffer.Write(chunk, 0, count);
            }
            return Encoding.UTF8.GetString(buffer.ToArray());
        }
    }

    private static FrameworkErrorException Failure(string code, string message) =>
        new(new("style3_" + code, ErrorKind.context, message));
}
