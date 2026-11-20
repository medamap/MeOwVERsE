using ConsoleAppFramework;

namespace MeOwVERsE.Cli.Infrastructure;

internal sealed class CommandErrorCapture
{
    public Exception? Exception { get; set; }
}

// ConsoleAppFramework logs exceptions as strings. Retain the original for JSON mapping,
// while leaving its existing exit state and human output path intact.
internal sealed class CommandErrorFilter(ConsoleAppFilter next) : ConsoleAppFilter(next)
{
    internal static readonly AsyncLocal<CommandErrorCapture?> Current = new();

    public override async Task InvokeAsync(ConsoleAppContext context, CancellationToken cancellationToken)
    {
        try { await Next.InvokeAsync(context, cancellationToken); }
        catch (Exception ex)
        {
            if (Current.Value is { } capture) capture.Exception = ex;
            throw;
        }
    }
}
