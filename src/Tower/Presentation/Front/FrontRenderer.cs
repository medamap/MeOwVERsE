namespace MeOwVERsE.Tower.Presentation.Front;

/// <summary>
/// The renderer of the front (the scope item 5 of the instruction).
/// The visual design of the front is not decided yet: the boss is choosing between a new design
/// and an extension of the existing progress viewer. The rendering is therefore kept in a thin
/// layer that can be replaced without touching the rules.
/// The renderer holds no rule of the tower. It receives a projection and a title and it returns
/// the document. Every decision about what appears in the front has already been made by the
/// projection, so a new renderer shows the same things in another way.
/// </summary>
public interface IFrontRenderer
{
    /// <summary>
    /// Renders the front of a target.
    /// </summary>
    /// <param name="projection">The wire form of the projection.</param>
    /// <param name="title">The title of the document.</param>
    /// <param name="context">The context of the rendering: the options of the visitor, the state
    /// of the consent and the viewer of the page.</param>
    /// <returns>The document.</returns>
    string Render(IReadOnlyDictionary<string, object?> projection, string title,
        FrontRenderContext? context = null);

    /// <summary>
    /// The name of the renderer.
    /// The name is recorded in the answers of the front, so that the operator can see which
    /// renderer is in charge.
    /// </summary>
    string Name();
}
