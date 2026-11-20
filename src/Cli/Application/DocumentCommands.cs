using ConsoleAppFramework;
using MeOwVERsE.KittenKitten.Core.Infrastructure;

namespace MeOwVERsE.Cli.Application;

public sealed class DocumentCommands(Func<DocumentVersionStore> documents, string workspace, Action<object> emit)
{
    /// <summary>Restore verified document bytes to an explicit output file without overwriting.</summary>
    /// <param name="reference">MewMew relative document reference.</param>
    /// <param name="output">--out, Destination path (relative paths use the workspace).</param>
    /// <param name="version">Content version; defaults to the latest.</param>
    public void Restore([Argument] string reference, string output, int? version = null) =>
        emit(documents().Restore(reference, Path.GetFullPath(output, workspace), version));
}
