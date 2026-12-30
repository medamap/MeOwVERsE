<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Presentation\Front;

/**
 * The registry of the themes of the front (MCT-0029, TOWER-6-THEME).
 *
 * A theme is a style sheet and nothing else. The themes are discovered from the directory: every
 * file `Themes/<slug>.css` is a theme, and its slug is the name of the file. Dropping a new file
 * of a style sheet into that place makes the theme selectable in the options panel, without
 * touching a line of PHP.
 *
 * The display names live in the registry of the directory, `Themes/themes.json`, which maps a slug
 * to the name the visitor reads. A style sheet without an entry in the registry shows its own
 * slug, so that a drop-in theme is usable even when nobody named it.
 *
 * The slug of a theme that is not in the registry, or a slug that is not a plain word, falls back
 * to the default theme. The fallback is the safe side: a visitor cannot make the front fail by
 * asking for a theme that does not exist.
 *
 * The registry holds no rule of the tower. It reads a directory and it hands the themes to the
 * renderer.
 */
final class FrontThemes
{
    /** The slug of the theme the front falls back to. */
    public const DEFAULT_SLUG = 'standard';

    /** The name of the file that holds the style sheet of a theme. */
    private const STYLE_SUFFIX = '.css';

    /** The name of the file that holds the display names of the themes. */
    private const REGISTRY_FILE = 'themes.json';

    /** @var string The directory the themes are discovered from. */
    private readonly string $directory;

    /** @var array<string, FrontTheme>|null The themes, once they have been read. */
    private ?array $themes = null;

    /**
     * @param string|null $directory The directory the themes are discovered from. When it is null
     *                               the directory next to this class is used.
     */
    public function __construct(?string $directory = null)
    {
        $this->directory = $directory ?? __DIR__ . DIRECTORY_SEPARATOR . 'Themes';
    }

    /**
     * The directory the themes are discovered from.
     */
    public function directory(): string
    {
        return $this->directory;
    }

    /**
     * The slugs of the themes, in a stable order: the default first, then the others by name.
     *
     * @return array<int, string>
     */
    public function slugs(): array
    {
        return array_keys($this->all());
    }

    /**
     * The themes, by slug.
     *
     * @return array<string, FrontTheme>
     */
    public function all(): array
    {
        if ($this->themes !== null) {
            return $this->themes;
        }

        $labels = $this->labels();
        $themes = [];
        if (is_dir($this->directory)) {
            $entries = scandir($this->directory);
            if (is_array($entries)) {
                foreach ($entries as $entry) {
                    $theme = $this->read($entry, $labels);
                    if ($theme !== null) {
                        $themes[$theme->slug] = $theme;
                    }
                }
            }
        }

        // The default theme comes first, so that the options panel shows it at the top.
        if (isset($themes[self::DEFAULT_SLUG])) {
            $default = $themes[self::DEFAULT_SLUG];
            unset($themes[self::DEFAULT_SLUG]);
            $themes = array_merge([self::DEFAULT_SLUG => $default], $themes);
        }

        $this->themes = $themes;
        return $this->themes;
    }

    /**
     * The theme of the given slug, or the default theme when the slug names none.
     *
     * @param string $slug The slug of the theme.
     */
    public function find(string $slug): FrontTheme
    {
        $themes = $this->all();
        if (isset($themes[$slug])) {
            return $themes[$slug];
        }
        $fallback = $themes[self::DEFAULT_SLUG] ?? null;
        if ($fallback === null) {
            // The directory holds no default theme. The front still has to answer, so the empty
            // theme is used: a page without a style sheet.
            return new FrontTheme(self::DEFAULT_SLUG, self::DEFAULT_SLUG, '');
        }
        return $fallback;
    }

    /**
     * Whether the slug names a theme of the registry.
     *
     * @param string $slug The slug of the theme.
     */
    public function has(string $slug): bool
    {
        return isset($this->all()[$slug]);
    }

    /**
     * Reads one theme out of its file of the style sheet.
     *
     * A file that is not a style sheet is not a theme, and it is skipped. The slug has to be a
     * plain word, so that a slug may never address a file outside the directory of the themes.
     *
     * @param string $entry The name of the file.
     * @param array<string, string> $labels The display names of the themes.
     */
    private function read(string $entry, array $labels): ?FrontTheme
    {
        if (!str_ends_with($entry, self::STYLE_SUFFIX)) {
            return null;
        }
        $slug = substr($entry, 0, -strlen(self::STYLE_SUFFIX));
        if (preg_match('/^[a-z0-9][a-z0-9_-]*$/', $slug) !== 1) {
            return null;
        }

        $path = $this->directory . DIRECTORY_SEPARATOR . $entry;
        if (!is_file($path)) {
            return null;
        }

        // A style sheet without a name in the registry shows its own slug.
        $label = $labels[$slug] ?? $slug;

        return new FrontTheme($slug, $label, (string) file_get_contents($path));
    }

    /**
     * The display names of the themes, out of the registry of the directory.
     *
     * A registry that is missing or that carries no valid entry is read as no registry at all: the
     * themes show their own slug then.
     *
     * @return array<string, string>
     */
    private function labels(): array
    {
        $path = $this->directory . DIRECTORY_SEPARATOR . self::REGISTRY_FILE;
        if (!is_file($path)) {
            return [];
        }

        $decoded = json_decode((string) file_get_contents($path), true);
        if (!is_array($decoded)) {
            return [];
        }

        $labels = [];
        foreach ($decoded as $slug => $label) {
            if (!is_string($slug) || !is_string($label)) {
                continue;
            }
            if (preg_match('/^[a-z0-9][a-z0-9_-]*$/', $slug) !== 1) {
                continue;
            }
            $labels[$slug] = $label;
        }
        return $labels;
    }
}
