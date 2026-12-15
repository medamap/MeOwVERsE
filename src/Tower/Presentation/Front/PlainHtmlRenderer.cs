using System.Text;

namespace MeOwVERsE.Tower.Presentation.Front;

/// <summary>
/// The plain HTML renderer of the front (the scope item 5 of the instruction).
/// The renderer draws the projection as plain HTML. It is deliberately plain: the design of the
/// front is not decided yet, so the renderer carries no styling and no layout decisions beyond
/// what the projection already says.
/// The renderer is replaceable. A new design implements IFrontRenderer and takes the place of this
/// one in the composition root; the rules of the tower do not change.
/// The requirement of the CSCP tenant is recorded as a design note here, because it is a
/// requirement on the design of the front and not on the rules: the front must show the STORY of
/// the progress per function, not the counts and the percentages (spec 9.5). The projection
/// carries the milestones and the state of the work, so a renderer that tells the story has
/// everything it needs.
/// </summary>
public sealed class PlainHtmlRenderer : IFrontRenderer
{
    /// <summary>The name of the renderer.</summary>
    public string Name() => "plain-html";

    /// <summary>
    /// Renders the front of a target as plain HTML.
    /// </summary>
    /// <param name="projection">The wire form of the projection.</param>
    /// <param name="title">The title of the document.</param>
    public string Render(IReadOnlyDictionary<string, object?> projection, string title)
    {
        var target = Map(projection, "target");
        var kind = Text(target, "kind");
        var path = Text(target, "path");

        var lines = new List<string>
        {
            "<!DOCTYPE html>",
            "<html lang=\"ja\">",
            "<head>",
            "<meta charset=\"utf-8\">",
            "<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">",
            $"<title>{Escape(title)}</title>",
            "</head>",
            "<body>",
            "<header>",
            $"<h1>{Escape(title)}</h1>",
            $"<p class=\"target\">view: {Escape(kind)}{(path.Length == 0 ? "" : " / " + Escape(path))}</p>",
            "</header>"
        };

        var domains = Items(projection, "domains");
        if (domains.Count > 0)
        {
            lines.Add("<section class=\"domains\">");
            lines.Add("<h2>Domains</h2>");
            lines.Add("<ul>");
            foreach (var domain in domains)
            {
                var label = Text(domain, "display_name");
                if (label.Length == 0) label = Text(domain, "slug");
                var state = Text(domain, "state");
                var mount = Text(domain, "mount_repository");
                var line = $"<li data-path=\"{Escape(Text(domain, "path"))}\">{Escape(label)}";
                if (state.Length > 0) line += $" <span class=\"state\">{Escape(state)}</span>";
                if (mount.Length > 0)
                {
                    // A delegated domain shows the reference to the destination of the transfer.
                    // The front does not follow the mount: that is the work of TOWER-M2.
                    line += $" <span class=\"mount\">delegated to {Escape(mount)}</span>";
                }
                lines.Add(line + "</li>");
            }
            lines.Add("</ul>");
            lines.Add("</section>");
        }

        var milestones = Items(projection, "milestones");
        if (milestones.Count > 0)
        {
            lines.Add("<section class=\"milestones\">");
            lines.Add("<h2>Milestones</h2>");
            lines.Add("<ul>");
            foreach (var milestone in milestones)
            {
                var label = Text(milestone, "display_name");
                if (label.Length == 0) label = Text(milestone, "slug");
                lines.Add($"<li data-path=\"{Escape(Text(milestone, "path"))}\">{Escape(label)}</li>");
            }
            lines.Add("</ul>");
            lines.Add("</section>");
        }

        var items = Items(projection, "items");
        if (items.Count > 0)
        {
            lines.Add("<section class=\"items\">");
            lines.Add("<h2>Work</h2>");
            lines.Add("<ul>");
            foreach (var item in items)
            {
                var titleOfItem = Text(item, "title");
                if (titleOfItem.Length == 0)
                {
                    titleOfItem = Text(item, "ticket_id");
                    if (titleOfItem.Length == 0) titleOfItem = Text(item, "id");
                }
                var state = Text(item, "state");
                var milestone = Text(item, "milestone");
                var line = $"<li data-ticket=\"{Escape(Text(item, "ticket_id"))}\">{Escape(titleOfItem)}";
                if (state.Length > 0) line += $" <span class=\"state\">{Escape(state)}</span>";
                if (milestone.Length > 0) line += $" <span class=\"milestone\">{Escape(milestone)}</span>";
                lines.Add(line + "</li>");
            }
            lines.Add("</ul>");
            lines.Add("</section>");
        }

        var complete = projection.TryGetValue("complete", out var declared) && declared is true;
        lines.Add("<footer>");
        lines.Add($"<p class=\"complete\">{(complete ? "full view" : "public view")}</p>");
        lines.Add("</footer>");
        lines.Add("</body>");
        lines.Add("</html>");

        var builder = new StringBuilder();
        foreach (var line in lines) builder.Append(line).Append('\n');
        return builder.ToString();
    }

    /// <summary>Reads a member of the wire form as a text.</summary>
    private static string Text(IReadOnlyDictionary<string, object?> source, string name)
    {
        if (!source.TryGetValue(name, out var value)) return string.Empty;
        return value as string ?? string.Empty;
    }

    /// <summary>Reads a member of the wire form as a map.</summary>
    private static IReadOnlyDictionary<string, object?> Map(IReadOnlyDictionary<string, object?> source,
        string name)
    {
        if (!source.TryGetValue(name, out var value)) return new Dictionary<string, object?>(StringComparer.Ordinal);
        return value as IReadOnlyDictionary<string, object?>
            ?? new Dictionary<string, object?>(StringComparer.Ordinal);
    }

    /// <summary>Reads a member of the wire form as a list of maps.</summary>
    private static IReadOnlyList<IReadOnlyDictionary<string, object?>> Items(
        IReadOnlyDictionary<string, object?> source, string name)
    {
        var items = new List<IReadOnlyDictionary<string, object?>>();
        if (!source.TryGetValue(name, out var value)) return items;
        if (value is not IEnumerable<object?> sequence) return items;
        foreach (var element in sequence)
        {
            if (element is IReadOnlyDictionary<string, object?> map) items.Add(map);
        }
        return items;
    }

    /// <summary>
    /// Escapes a text for the HTML document.
    /// </summary>
    private static string Escape(string text) => text
        .Replace("&", "&amp;", StringComparison.Ordinal)
        .Replace("<", "&lt;", StringComparison.Ordinal)
        .Replace(">", "&gt;", StringComparison.Ordinal)
        .Replace("\"", "&quot;", StringComparison.Ordinal)
        .Replace("'", "&#39;", StringComparison.Ordinal);
}
