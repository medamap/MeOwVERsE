<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Presentation\Front;

/**
 * The style sheet of the front of the tower (MCT-0029, TOWER-6-THEME).
 *
 * The front has two documents: the view of a repository, a domain or a milestone, and the page
 * of the sign in. Both are drawn in the same language, so the rules of the design live in the
 * theme in charge, and both documents carry them inline.
 *
 * The style sheet carries no external resource at all: no web font, no image and no script. The
 * page is a document that works without a network.
 *
 * The class is the seam between the themes of the directory and the renderers: the renderer asks
 * for the sheet of the theme in charge, and the class reads it out of the registry of the themes.
 */
final class FrontStyles
{
    /** @var FrontThemes|null The registry of the themes, when it was given. */
    private static ?FrontThemes $themes = null;

    /**
     * The registry of the themes the sheets are read from.
     */
    public static function useThemes(FrontThemes $themes): void
    {
        self::$themes = $themes;
    }

    /**
     * The style sheet of the front in the standard theme.
     *
     * The method is kept for the callers that want the ordinary sheet of the tower, without
     * naming a theme.
     */
    public static function sheet(): string
    {
        return self::sheetOf(FrontThemes::DEFAULT_SLUG);
    }

    /**
     * The style sheet of a theme.
     *
     * @param string $slug The slug of the theme.
     */
    public static function sheetOf(string $slug): string
    {
        return self::registry()->find($slug)->styleSheet;
    }

    /**
     * The style sheet of a theme, with the root scale of the size of the text of the options
     * applied to it.
     *
     * The scale is the last rule of the sheet, so that it wins over the scale of the theme
     * itself: the step of the size of the text applies on top of the theme.
     *
     * @param FrontTheme $theme The theme in charge.
     * @param FrontOptions $options The options in charge.
     */
    public static function sheetWithOptions(FrontTheme $theme, FrontOptions $options): string
    {
        return $theme->styleSheet . "\n" . $options->styleSheet();
    }

    /**
     * The registry of the themes.
     *
     * The registry of the tower is the one next to this class. The tests may give another one.
     */
    private static function registry(): FrontThemes
    {
        if (self::$themes === null) {
            self::$themes = new FrontThemes();
        }
        return self::$themes;
    }
}
