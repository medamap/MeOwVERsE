using System.Text.Json;
using MeOwVERsE.KittenKitten.Common.Domain;
using MeOwVERsE.KittenKitten.Core.Domain;
using MeOwVERsE.Nyajesty.Consultation.Domain;

namespace MeOwVERsE.Nyajesty.Consultation.Application;

/// <summary>Operator-owned startup configuration. Never populated from panel fields.</summary>
public sealed class Style3TopOptions
{
    public string? Executable { get; init; }
    public string[] Arguments { get; init; } = [];
    public int TimeoutSeconds { get; init; } = 120;
    public int MaxOutputBytes { get; init; } = 1_048_576;
}

public interface IStyle3TopRunner
{
    string Provenance { get; }
    void RequireConfigured();
    Task<string> RunAsync(string package, CancellationToken cancellationToken);
}

/// <summary>Reuses the kk prompt assembler and the style-2 recording services.</summary>
public sealed class Style3HostService(InstructionProposalService packages, ConsultService consult, IStyle3TopRunner runner)
{
    public async Task<object> RunAsync(ActorId actor, TicketId ticket, CancellationToken cancellationToken = default)
    {
        runner.RequireConfigured();
        // Enforce the same top-level capability as style 2 before launching anything.
        consult.ListProposals(actor, ticket);
        var package = await packages.GeneratePromptAsync(actor, ticket, cancellationToken);
        var output = await runner.RunAsync(package.Text, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        var kind = "note";
        var body = output;
        // Plain stdout is a note; a typed envelope may request one pending proposal.
        if (output.TrimStart().StartsWith('{'))
        {
            try
            {
                using var json = JsonDocument.Parse(output);
                kind = json.RootElement.GetProperty("kind").GetString();
                body = json.RootElement.GetProperty("body").GetString();
            }
            catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
            { throw InvalidResponse(); }
        }
        if (string.IsNullOrWhiteSpace(body) || kind is not ("proposal" or "note")) throw InvalidResponse();
        return kind == "proposal"
            ? consult.ProposeInstruction(actor, ticket, $"# Style-3 host run\nTop: {runner.Provenance}\n\n{body}")
            : consult.AppendNoteWithSource(actor, body, MemoryImportance.Normal, ticket, $";style3-host:{runner.Provenance}");
    }

    private static FrameworkErrorException InvalidResponse() => new(new("style3_invalid_response", ErrorKind.context,
        "CLI top must return non-empty text or an object with kind 'note' or 'proposal' and a non-empty body."));
}
