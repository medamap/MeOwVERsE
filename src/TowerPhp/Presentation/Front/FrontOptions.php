<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Presentation\Front;

/**
 * The display options of the front (MCT-0029, TOWER-6-THEME).
 *
 * The visitor of the front chooses three things, and they are independent of each other:
 *
 * - the theme: the named look of the page,
 * - the size of the text: five relative steps, the third one being the ordinary size,
 * - the auto refresh: off, or one of three intervals.
 *
 * The options hold no rule of the tower. They are a value, and the renderer draws the page
 * through them.
 */
final class FrontOptions
{
    /** The step of the ordinary size of the text. */
    public const DEFAULT_FONT_STEP = 3;

    /** The smallest step of the size of the text. */
    public const MIN_FONT_STEP = 1;

    /** The largest step of the size of the text. */
    public const MAX_FONT_STEP = 5;

    /** The factor of the root scale of every step of the size of the text. */
    public const FONT_STEP_SCALES = [
        1 => 0.8,
        2 => 0.9,
        3 => 1.0,
        4 => 1.15,
        5 => 1.35,
    ];

    /** The label of every step of the size of the text. */
    public const FONT_STEP_LABELS = [
        1 => '最も小さく',
        2 => '小さめ',
        3 => '標準',
        4 => '大きめ',
        5 => '最も大きく',
    ];

    /** The auto refresh is off. */
    public const REFRESH_OFF = 'off';

    /** The auto refresh is every thirty seconds. */
    public const REFRESH_30 = '30s';

    /** The auto refresh is every sixty seconds. */
    public const REFRESH_60 = '60s';

    /** The auto refresh is every five minutes. */
    public const REFRESH_300 = '300s';

    /** The number of seconds of every interval of the auto refresh. */
    public const REFRESH_INTERVALS = [
        self::REFRESH_OFF => 0,
        self::REFRESH_30 => 30,
        self::REFRESH_60 => 60,
        self::REFRESH_300 => 300,
    ];

    /** The label of every choice of the auto refresh. */
    public const REFRESH_LABELS = [
        self::REFRESH_OFF => 'しない',
        self::REFRESH_30 => '30 秒',
        self::REFRESH_60 => '60 秒',
        self::REFRESH_300 => '5 分',
    ];

    /**
     * @param string $theme The slug of the theme of the page.
     * @param int $fontStep The step of the size of the text, from 1 to 5.
     * @param string $refresh The choice of the auto refresh.
     */
    private function __construct(
        public readonly string $theme,
        public readonly int $fontStep,
        public readonly string $refresh,
    ) {
    }

    /**
     * The options of the default look: the standard theme, the ordinary size, no auto refresh.
     */
    public static function defaults(): self
    {
        return new self(FrontThemes::DEFAULT_SLUG, self::DEFAULT_FONT_STEP, self::REFRESH_OFF);
    }

    /**
     * Builds the options out of the values a visitor chose.
     *
     * Every value is checked: a value that names nothing falls back to the default of its kind.
     * The themes of the registry decide which theme names exist.
     *
     * @param FrontThemes $themes The registry of the themes.
     * @param string $theme The slug of the theme.
     * @param int $fontStep The step of the size of the text.
     * @param string $refresh The choice of the auto refresh.
     */
    public static function make(FrontThemes $themes, string $theme, int $fontStep, string $refresh): self
    {
        $name = $themes->has($theme) ? $theme : FrontThemes::DEFAULT_SLUG;
        $step = $fontStep < self::MIN_FONT_STEP || $fontStep > self::MAX_FONT_STEP
            ? self::DEFAULT_FONT_STEP
            : $fontStep;
        $choice = array_key_exists($refresh, self::REFRESH_INTERVALS) ? $refresh : self::REFRESH_OFF;

        return new self($name, $step, $choice);
    }

    /**
     * The root scale of the step of the size of the text.
     *
     * The scale is applied to the root font size of the page, and the whole page measures its
     * text in rem. A theme and a step of the size of the text are therefore independent: a
     * happy theme at the fifth step is a valid look.
     */
    public function rootScale(): float
    {
        return self::FONT_STEP_SCALES[$this->fontStep] ?? 1.0;
    }

    /**
     * The number of seconds of the interval of the auto refresh, or zero when it is off.
     */
    public function refreshSeconds(): int
    {
        return self::REFRESH_INTERVALS[$this->refresh] ?? 0;
    }

    /**
     * The style sheet of the options: the root scale of the size of the text.
     */
    public function styleSheet(): string
    {
        return ':root { font-size: ' . $this->rootScale() * 100 . '%; }';
    }

    /**
     * The values of the options, for the cookie of the options.
     *
     * @return array{theme: string, font_step: int, refresh: string}
     */
    public function toArray(): array
    {
        return [
            'theme' => $this->theme,
            'font_step' => $this->fontStep,
            'refresh' => $this->refresh,
        ];
    }
}
