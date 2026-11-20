using System.IO.Pipes;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MeOwVERsE.KittenKitten.AgentDispatch.Domain;
using MeOwVERsE.KittenKitten.Core.Domain;
using MeOwVERsE.KittenKitten.Common.Domain;

namespace MeOwVERsE.Cli.Infrastructure;

/// <summary>Lets another single-shot CLI request interruption from the foreground execution owner.
/// The owner alone calls ExecutionSupervisor, preserving its completion/interruption serialization.</summary>
public static class ExecutionCommandChannel
{
    private sealed record Reply(ExecutionSession? Session, AdapterError? Error);

    private static string Name(string scope, TicketId ticket) => "meowverse-" +
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(scope + "\n" + ticket.Value)))[..32];

    public static async Task Serve(string scope, TicketId ticket, Func<Task<ExecutionResult>> interrupt,
        CancellationToken finished)
    {
        using var server = new NamedPipeServerStream(Name(scope, ticket), PipeDirection.InOut, 1,
            PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        try { await server.WaitForConnectionAsync(finished); }
        catch (OperationCanceledException) when (finished.IsCancellationRequested) { return; }
        // Once connected, complete the response even if the worker completes during interruption.
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var reader = new StreamReader(server, leaveOpen: true);
        using var writer = new StreamWriter(server, leaveOpen: true) { AutoFlush = true };
        if (await reader.ReadLineAsync(deadline.Token) != "interrupt") return;
        Reply reply;
        try
        {
            var result = await interrupt();
            reply = new(result.Session, result.Succeeded ? null : result.Error ?? ErrorMapper.UnexpectedError);
        }
        catch (Exception ex) { reply = new(null, ErrorMapper.FromException(ex)); }
        try { await writer.WriteLineAsync(JsonSerializer.Serialize(reply).AsMemory(), deadline.Token); }
        catch (IOException) { /* Requester disconnected; the supervisor's result is already persisted. */ }
    }

    public static async Task<ExecutionSession> Interrupt(string scope, TicketId ticket)
    {
        using var client = new NamedPipeClientStream(".", Name(scope, ticket), PipeDirection.InOut,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        try { await client.ConnectAsync(2000, deadline.Token); }
        catch (TimeoutException) { throw new InvalidOperationException("No foreground execution owner is running for this ticket."); }
        using var reader = new StreamReader(client, leaveOpen: true);
        using var writer = new StreamWriter(client, leaveOpen: true) { AutoFlush = true };
        await writer.WriteLineAsync("interrupt".AsMemory(), deadline.Token);
        var reply = JsonSerializer.Deserialize<Reply>(await reader.ReadLineAsync(deadline.Token)
            ?? throw new IOException("Execution owner disconnected."))!;
        return reply.Error is null && reply.Session is not null ? reply.Session : throw new FrameworkErrorException(reply.Error ?? ErrorMapper.UnexpectedError);
    }
}
