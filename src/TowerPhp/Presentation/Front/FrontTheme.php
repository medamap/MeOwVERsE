<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Presentation\Front;

/**
 * One theme of the front of the tower (MCT-0029, TOWER-6-THEME).
 *
 * A theme is a named look of the front. It holds one thing: the style sheet of the look. The
 * structure of the page and the information it carries are the same in every theme: only the
 * colours, the fonts, the spacing and the ornaments change.
 *
 * The theme holds no rule of the tower. It is a bag of style, and the renderer draws the same
 * projection through it.
 */
final class FrontTheme
{
    /**
     * @param string $slug The slug of the theme. It is the name of the file of the style sheet.
     * @param string $label The Japanese label the options panel shows for the theme.
     * @param string $styleSheet The style sheet of the theme.
     */
    public function __construct(
        public readonly string $slug,
        public readonly string $label,
        public readonly string $styleSheet,
    ) {
    }
}
