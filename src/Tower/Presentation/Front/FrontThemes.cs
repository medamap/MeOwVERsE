using System.Text.Json;
using System.Text.RegularExpressions;

namespace MeOwVERsE.Tower.Presentation.Front;

/// <summary>
/// The registry of the themes of the front (MCT-0029, TOWER-6-THEME).
///
/// A theme is a style sheet and nothing else. The themes are discovered from the directory: every
/// file <c>Themes/{slug}.css</c> is a theme, and its slug is the name of the file. Dropping a new
/// file of a style sheet into that place makes the theme selectable in the options panel, without
/// touching a line of the tower.
///
/// The display names live in the registry of the directory, <c>Themes/themes.json</c>, which maps a
/// slug to the name the visitor reads. A style sheet without an entry in the registry shows its own
/// slug, so that a drop-in theme is usable even when nobody named it.
///
/// The slug of a theme that is not in the registry, or a slug that is not a plain word, falls back
/// to the default theme. The fallback is the safe side: a visitor cannot make the front fail by
/// asking for a theme that does not exist.
///
/// The registry holds no rule of the tower. It reads a directory and it hands the themes to the
/// renderer.
/// </summary>
public sealed partial class FrontThemes
{
    /// <summary>The slug of the theme the front falls back to.</summary>
    public const string DefaultSlug = "standard";

    /// <summary>The name of the file that holds the style sheet of a theme.</summary>
    private const string StyleSuffix = ".css";

    /// <summary>The name of the file that holds the display names of the themes.</summary>
    private const string RegistryFile = "themes.json";

    /// <summary>The name of the directory that holds the themes, next to the source of the front.</summary>
    public const string DirectoryName = "Themes";

    private readonly string _directory;
    private Dictionary<string, FrontTheme>? _themes;

    /// <summary>
    /// Creates the registry.
    /// </summary>
    /// <param name="directory">The directory the themes are discovered from. When it is null the
    /// directory next to the assembly of the front is used.</param>
    public FrontThemes(string? directory = null)
    {
        _directory = directory ?? Discover();
    }

    /// <summary>
    /// The directory the themes are discovered from, when the caller names none.
    ///
    /// The themes travel with the assembly: the style sheets are copied next to it when the tower
    /// is built. The source of the tower is the second place: the directory of the themes next to
    /// the source of the presentation layer. The first place that holds the directory wins, and a
    /// tower that holds neither of them answers with the empty theme.
    /// </summary>
    private static string Discover()
    {
        var candidates = new[]
        {
            Path.Combine(AppContext.BaseDirectory, DirectoryName),
            Path.Combine(AppContext.BaseDirectory, "Front", DirectoryName),
            Path.Combine(AppContext.BaseDirectory, "Presentation", "Front", DirectoryName)
        };
        foreach (var candidate in candidates)
        {
            if (Directory.Exists(candidate)) return candidate;
        }
        return candidates[0];
    }

    /// <summary>
    /// The directory the themes are discovered from.
    /// </summary>
    public string DirectoryPath() => _directory;

    /// <summary>
    /// The slugs of the themes, in a stable order: the default first, then the others by name.
    /// </summary>
    public IReadOnlyList<string> Slugs() => All().Keys.ToArray();

    /// <summary>
    /// The themes, by slug.
    /// </summary>
    public IReadOnlyDictionary<string, FrontTheme> All()
    {
        if (_themes is not null) return _themes;

        var labels = Labels();
        var themes = new Dictionary<string, FrontTheme>(StringComparer.Ordinal);
        if (Directory.Exists(_directory))
        {
            // The entries are read in the order of their name, so that the panel of the options
            // shows the themes in the same order on every machine.
            var entries = Directory.GetFiles(_directory)
                .Select(Path.GetFileName)
                .Where(name => name is not null)
                .Select(name => name!)
                .OrderBy(name => name, StringComparer.Ordinal);
            foreach (var entry in entries)
            {
                var theme = Read(entry, labels);
                if (theme is not null) themes[theme.Slug] = theme;
            }
        }

        // The default theme comes first, so that the options panel shows it at the top.
        if (themes.TryGetValue(DefaultSlug, out var fallback))
        {
            themes.Remove(DefaultSlug);
            var ordered = new Dictionary<string, FrontTheme>(StringComparer.Ordinal)
            {
                [DefaultSlug] = fallback
            };
            foreach (var pair in themes) ordered[pair.Key] = pair.Value;
            themes = ordered;
        }

        _themes = themes;
        return _themes;
    }

    /// <summary>
    /// The theme of the given slug, or the default theme when the slug names none.
    /// </summary>
    /// <param name="slug">The slug of the theme.</param>
    public FrontTheme Find(string slug)
    {
        var themes = All();
        if (themes.TryGetValue(slug, out var theme)) return theme;
        if (!themes.TryGetValue(DefaultSlug, out var fallback))
        {
            // The directory holds no default theme. The front still has to answer, so the empty
            // theme is used: a page without a style sheet.
            return new FrontTheme(DefaultSlug, DefaultSlug, string.Empty);
        }
        return fallback;
    }

    /// <summary>
    /// Whether the slug names a theme of the registry.
    /// </summary>
    /// <param name="slug">The slug of the theme.</param>
    public bool Has(string slug) => All().ContainsKey(slug);

    /// <summary>
    /// Reads one theme out of its file of the style sheet.
    ///
    /// A file that is not a style sheet is not a theme, and it is skipped. The slug has to be a
    /// plain word, so that a slug may never address a file outside the directory of the themes.
    /// </summary>
    /// <param name="entry">The name of the file.</param>
    /// <param name="labels">The display names of the themes.</param>
    private FrontTheme? Read(string entry, IReadOnlyDictionary<string, string> labels)
    {
        if (!entry.EndsWith(StyleSuffix, StringComparison.Ordinal)) return null;
        var slug = entry[..^StyleSuffix.Length];
        if (!SlugGrammar().IsMatch(slug)) return null;

        var path = Path.Combine(_directory, entry);
        if (!File.Exists(path)) return null;

        // A style sheet without a name in the registry shows its own slug.
        var label = labels.TryGetValue(slug, out var declared) ? declared : slug;

        return new FrontTheme(slug, label, File.ReadAllText(path));
    }

    /// <summary>
    /// The display names of the themes, out of the registry of the directory.
    ///
    /// A registry that is missing or that carries no valid entry is read as no registry at all: the
    /// themes show their own slug then.
    /// </summary>
    private IReadOnlyDictionary<string, string> Labels()
    {
        var path = Path.Combine(_directory, RegistryFile);
        if (!File.Exists(path)) return new Dictionary<string, string>(StringComparer.Ordinal);

        Dictionary<string, string>? decoded;
        try
        {
            decoded = JsonSerializer.Deserialize<Dictionary<string, string>>(
                File.ReadAllText(path));
        }
        catch (JsonException)
        {
            return new Dictionary<string, string>(StringComparer.Ordinal);
        }
        if (decoded is null) return new Dictionary<string, string>(StringComparer.Ordinal);

        var labels = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var pair in decoded)
        {
            if (!SlugGrammar().IsMatch(pair.Key)) continue;
            labels[pair.Key] = pair.Value;
        }
        return labels;
    }

    [GeneratedRegex("^[a-z0-9][a-z0-9_-]*$", RegexOptions.CultureInvariant)]
    private static partial Regex SlugGrammar();
}
