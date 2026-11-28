using System.Reflection;
using System.Text.Json;
using ConsoleAppFramework;

namespace MeOwVERsE.Cli.Infrastructure;

internal sealed class CommandErrorCapture
{
    public Exception? Exception { get; set; }
    public bool IsBindingFailure { get; set; }
}

// Keep framework binding failures separate from command/service exceptions. The framework's
// generated invoker retains the original delegate; inspect its signature without duplicating
// the generated parser or maintaining a command-specific validation table.
internal sealed class CommandErrorFilter(ConsoleAppFilter next) : ConsoleAppFilter(next)
{
    internal static readonly AsyncLocal<CommandErrorCapture?> Current = new();

    public override async Task InvokeAsync(ConsoleAppContext context, CancellationToken cancellationToken)
    {
        var parameters = Next.GetType().GetFields(BindingFlags.Instance | BindingFlags.NonPublic)
            .Where(f => typeof(Delegate).IsAssignableFrom(f.FieldType))
            .Select(f => (Delegate)f.GetValue(Next)!).Single().Method.GetParameters();
        try
        {
            var args = context.CommandArguments.ToArray();
            if (!args.Any(a => a is "--help" or "-h" or "--version"))
            {
                // CAF shows help for an empty invocation of a required-argument command,
                // and ignores extra arguments on parameterless commands. Both are input errors.
                if (args.Length == 0 && parameters.FirstOrDefault(p => !p.HasDefaultValue) is { } required)
                    throw new ArgumentParseFailedException($"Required argument '{Name(required)}' was not specified.");
                if (parameters.Length == 0 && args.Length > 0)
                    throw new ArgumentParseFailedException($"Argument '{args[0]}' is not recognized. Expected no command arguments.");
            }
            await Next.InvokeAsync(context, cancellationToken);
        }
        catch (ArgumentParseFailedException ex)
        {
            var message = ex.Message;
            if (message.EndsWith("is not recognized.", StringComparison.Ordinal))
                message += " Expected a declared option or positional argument.";
            foreach (var parameter in parameters)
            {
                var name = JsonNamingPolicy.KebabCaseLower.ConvertName(parameter.Name!);
                if (!message.Contains($"'{name}'", StringComparison.Ordinal)) continue;
                message = message.Replace($"'{name}'", $"'{Name(parameter)}'", StringComparison.Ordinal);
                if (message.Contains("failed to parse", StringComparison.Ordinal))
                    message += $" Expected a value of type {(Nullable.GetUnderlyingType(parameter.ParameterType) ?? parameter.ParameterType).Name}.";
                break;
            }
            // Do not retain the framework exception as InnerException: it is deliberately
            // outside the domain mapper's allowlist. Only this exact binding type is translated.
            Capture(new ArgumentException(message), binding: true);
            throw;
        }
        catch (Exception ex)
        {
            Capture(ex, binding: false);
            throw;
        }
    }

    private static string Name(ParameterInfo parameter)
    {
        var name = JsonNamingPolicy.KebabCaseLower.ConvertName(parameter.Name!);
        return parameter.IsDefined(typeof(ArgumentAttribute)) ? name : "--" + name;
    }

    private static void Capture(Exception exception, bool binding)
    {
        if (Current.Value is not { } capture) return;
        capture.Exception = exception;
        capture.IsBindingFailure = binding;
    }
}
