<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Presentation\Front;

/**
 * The panel of the display options of the front (MCT-0029, TOWER-6-THEME).
 *
 * The panel is the place where the visitor chooses the theme, the size of the text and the
 * auto refresh. It is on every page of the front, and it is drawn in the design language of the
 * theme that is in charge: it uses the classes of the style sheet, and not inline styles of its
 * own, so that a theme restyles it along with the rest of the page.
 *
 * The panel holds no rule of the tower. It draws the choices it is given.
 */
final class FrontOptionsPanel
{
    /** The name of the query parameter that changes the theme. */
    public const THEME_PARAMETER = 'theme';

    /** The name of the query parameter that changes the step of the size of the text. */
    public const FONT_PARAMETER = 'font';

    /** The name of the query parameter that changes the auto refresh. */
    public const REFRESH_PARAMETER = 'refresh';

    /** The name of the query parameter that answers the banner of the consent. */
    public const CONSENT_PARAMETER = 'consent';

    /** The value of the consent parameter that accepts the cookie. */
    public const CONSENT_ACCEPT = 'accept';

    /** The value of the consent parameter that refuses the cookie. */
    public const CONSENT_DECLINE = 'decline';

    /**
     * Renders the panel of the options.
     *
     * @param FrontThemes $themes The registry of the themes.
     * @param FrontOptions $options The options in charge of the page.
     * @param string $action The address the panel sends its choices to.
     *
     * @return array<int, string>
     */
    public function render(FrontThemes $themes, FrontOptions $options, string $action): array
    {
        $lines = [];
        $lines[] = '<section class="options" data-options="front">';
        $lines[] = '<h2 class="options-heading">表示のオプション</h2>';
        $lines[] = '<form class="options-form" method="get" action="' . self::escape($action) . '">';

        $lines[] = '<div class="options-field">';
        $lines[] = '<span class="options-label" id="options-theme-label">テーマ</span>';
        $lines[] = '<span class="options-choices" role="radiogroup" aria-labelledby="options-theme-label">';
        foreach ($themes->all() as $slug => $theme) {
            $lines[] = self::choice(
                self::THEME_PARAMETER,
                $slug,
                $theme->label,
                $options->theme === $slug,
                $action,
                $options,
            );
        }
        $lines[] = '</span>';
        $lines[] = '</div>';

        $lines[] = '<div class="options-field">';
        $lines[] = '<span class="options-label" id="options-font-label">文字の大きさ</span>';
        $lines[] = '<span class="options-choices" role="radiogroup" aria-labelledby="options-font-label">';
        foreach (FrontOptions::FONT_STEP_LABELS as $step => $label) {
            $lines[] = self::choice(
                'font',
                (string) $step,
                $label,
                $options->fontStep === $step,
                $action,
                $options,
            );
        }
        $lines[] = '</span>';
        $lines[] = '</div>';

        $lines[] = '<div class="options-field">';
        $lines[] = '<span class="options-label" id="options-refresh-label">自動更新</span>';
        $lines[] = '<span class="options-choices" role="radiogroup" aria-labelledby="options-refresh-label">';
        foreach (FrontOptions::REFRESH_LABELS as $choice => $label) {
            $lines[] = self::choice(
                'refresh',
                $choice,
                $label,
                $options->refresh === $choice,
                $action,
                $options,
            );
        }
        $lines[] = '</span>';
        $lines[] = '</div>';

        $lines[] = '<div class="options-actions">';
        $lines[] = '<button class="options-submit" type="submit">この設定にする</button>';
        $lines[] = '</div>';
        $lines[] = '</form>';
        $lines[] = '</section>';
        return $lines;
    }

    /**
     * Renders the banner of the consent.
     *
     * The banner explains that the display options are remembered with a cookie, and it offers
     * the two choices: accept, or decline. The banner is drawn only when the visitor did not
     * answer yet.
     *
     * @param string $action The address the banner sends its choice to.
     *
     * @return array<int, string>
     */
    public function consentBanner(string $action): array
    {
        $lines = [];
        $lines[] = '<section class="consent" data-consent="banner" role="region" aria-label="Cookie の同意">';
        $lines[] = '<p class="consent-text">表示のオプションは Cookie で覚えておきます。'
            . '同意すると、テンプレートと文字の大きさと自動更新の設定が、この端末に残ります。'
            . '同意しない場合は、設定は表示している間だけに使われます。</p>';
        $lines[] = '<div class="consent-actions">';
        $lines[] = '<a class="consent-button consent-accept" data-consent-choice="accept" href="'
            . self::escape(self::withConsent($action, self::CONSENT_ACCEPT)) . '">同意する</a>';
        $lines[] = '<a class="consent-button consent-decline" data-consent-choice="decline" href="'
            . self::escape(self::withConsent($action, self::CONSENT_DECLINE)) . '">同意しない</a>';
        $lines[] = '</div>';
        $lines[] = '</section>';
        return $lines;
    }

    /**
     * The script of the auto refresh.
     *
     * The script is inline and it is small: it reloads the page after the interval the visitor
     * chose. The page that must not refresh on its own never carries the script.
     *
     * @param FrontOptions $options The options in charge of the page.
     *
     * @return array<int, string>
     */
    public function refreshScript(FrontOptions $options): array
    {
        $seconds = $options->refreshSeconds();
        if ($seconds <= 0) {
            return [];
        }
        return [
            '<script>setTimeout(function(){window.location.reload();},' . $seconds . '000);</script>',
        ];
    }

    /**
     * One choice of the panel: a button that carries the whole set of the other choices, so that
     * changing one thing does not throw the others away.
     *
     * @param string $parameter The name of the query parameter of the choice.
     * @param string $value The value of the choice.
     * @param string $label The label of the choice.
     * @param bool $selected Whether the choice is the one in charge.
     * @param string $action The address the panel sends its choices to.
     * @param FrontOptions $options The options in charge of the page.
     *
     * @return string
     */
    private static function choice(
        string $parameter,
        string $value,
        string $label,
        bool $selected,
        string $action,
        FrontOptions $options,
    ): string {
        $query = [
            self::THEME_PARAMETER => $options->theme,
            self::FONT_PARAMETER => (string) $options->fontStep,
            self::REFRESH_PARAMETER => $options->refresh,
        ];
        $query[$parameter] = $value;

        return '<a class="options-choice' . ($selected ? ' options-choice-on' : '') . '"'
            . ' role="radio" aria-checked="' . ($selected ? 'true' : 'false') . '"'
            . ' data-option="' . self::escape($parameter) . '"'
            . ' data-value="' . self::escape($value) . '"'
            . ' href="' . self::escape(self::withQuery($action, $query)) . '">'
            . self::escape($label) . '</a>';
    }

    /**
     * The address of the panel with the given query.
     *
     * @param string $action The address of the panel.
     * @param array<string, string> $query The query of the address.
     */
    private static function withQuery(string $action, array $query): string
    {
        $pairs = [];
        foreach ($query as $name => $value) {
            $pairs[] = rawurlencode($name) . '=' . rawurlencode($value);
        }
        return $action . '?' . implode('&', $pairs);
    }

    /**
     * The address of the banner with the given choice of the consent.
     *
     * @param string $action The address of the banner.
     * @param string $choice The choice of the consent.
     */
    private static function withConsent(string $action, string $choice): string
    {
        return $action . '?' . self::CONSENT_PARAMETER . '=' . rawurlencode($choice);
    }

    /**
     * Escapes a text for the HTML document.
     */
    private static function escape(string $text): string
    {
        return htmlspecialchars($text, ENT_QUOTES | ENT_SUBSTITUTE, 'UTF-8');
    }
}
