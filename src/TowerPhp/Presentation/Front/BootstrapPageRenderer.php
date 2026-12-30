<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Presentation\Front;

use MeOwVERsE\TowerPhp\Domain\Bootstrap\BootstrapConfig;

/**
 * The renderer of the screens of the initialization of the tower (TOWER-M2 design 2.3 and 2.4).
 *
 * There are two screens, and they share one layout:
 *
 * - the guidance screen, shown when the tower holds no administrator and the configuration file
 *   exists and is enabled. It holds three numbered steps and an API call, and it holds NO form:
 *   the boss decided that the registration is done by an API call, not by a form of the page
 *   (design 2.3).
 * - the uninitialized screen, shown when the tower holds no administrator and the configuration
 *   file is missing or turned off. It says which of the two is the case, and it holds no form
 *   either (design 2.4).
 *
 * The screens never show the path of the configuration file, and never show a part of its
 * content. They say whether the file exists and whether it is enabled, and nothing more
 * (design 2.4 and 8.4).
 *
 * The renderer draws in the same visual language as the rest of the front: the header of the
 * front, the theme in charge and the classes the themes already know. It introduces no new
 * visual language of its own (design 7.1).
 */
final class BootstrapPageRenderer
{
    /** The name of the renderer, for the answers of the front. */
    public const NAME = 'story-bootstrap';

    /** The heading of the guidance screen. */
    public const GUIDANCE_TITLE = 'MeOwVERsE タワーの初期化';

    /** The heading of the uninitialized screen. */
    public const UNINITIALIZED_TITLE = 'MeOwVERsE タワーは未初期化です';

    /** The notice that the credential dies with the first registration. */
    public const NOTICE = '初期資格情報は最初の管理者が登録された瞬間に失効します。'
        . '登録後は初期資格情報で誰かを登録できません。';

    /**
     * The steps of the initialization.
     *
     * The steps are the same three the JSON form of the front carries, so that the two forms of
     * the front never drift apart (design 2.3 and 7.1).
     */
    public const STEPS = [
        'tower-bootstrap.ini をウェブルートの外に置き、bootstrap_user と bootstrap_password を書きます'
            . '（出荷時の既定は boss / boss）。',
        'API で初期資格情報を使い、管理者として登録します。',
        '管理者でサインインし、管理画面から他の利用者を登録します。',
    ];

    /** The notice of the uninitialized screen, when the file is missing. */
    public const UNINITIALIZED_MISSING = 'tower-bootstrap.ini が見つかりません。'
        . 'ウェブルートの外に置いてください。';

    /** The notice of the uninitialized screen, when the file is turned off. */
    public const UNINITIALIZED_DISABLED = '初期資格情報は無効です（bootstrap_enabled = false）。';

    /** @var FrontThemes The registry of the themes of the front. */
    private readonly FrontThemes $themes;

    /** @var FrontOptionsPanel The panel of the display options. */
    private readonly FrontOptionsPanel $panel;

    /**
     * @param FrontThemes|null $themes The registry of the themes. When it is null the registry
     *                                 next to the class is used.
     * @param FrontOptionsPanel|null $panel The panel of the display options.
     */
    public function __construct(?FrontThemes $themes = null, ?FrontOptionsPanel $panel = null)
    {
        $this->themes = $themes ?? new FrontThemes();
        $this->panel = $panel ?? new FrontOptionsPanel();
    }

    /**
     * Renders the guidance screen of the initialization.
     *
     * The screen is shown when the tower holds no administrator and the configuration file
     * exists and is enabled (design 2.3).
     *
     * @param string $repository The name of the repository, without the .mewmew suffix.
     * @param FrontRenderContext|null $context The context of the rendering.
     *
     * @return string The document.
     */
    public function renderGuidance(string $repository, ?FrontRenderContext $context = null): string
    {
        $context = $context ?? FrontRenderContext::defaults('/' . $repository . '.mewmew');
        $fullName = $repository . '.mewmew';

        $lines = $this->head($fullName, self::GUIDANCE_TITLE, $context);

        $lines[] = '<section class="section">';
        $lines[] = '<header class="section-head">';
        $lines[] = '<h2 class="section-title">' . self::escape(self::GUIDANCE_TITLE) . '</h2>';
        $lines[] = '</header>';

        $lines[] = '<ol class="story-text">';
        foreach (self::STEPS as $step) {
            $lines[] = '<li>' . self::escape($step) . '</li>';
        }
        $lines[] = '</ol>';

        $lines[] = '<section class="section">';
        $lines[] = '<header class="section-head">';
        $lines[] = '<h3 class="section-title">API 呼び出し例</h3>';
        $lines[] = '</header>';
        $lines[] = '<pre class="story-text"><code>' . self::escape($this->example($fullName)) . '</code></pre>';
        $lines[] = '</section>';

        $lines[] = '<section class="section">';
        $lines[] = '<p class="form-note">' . self::escape(self::NOTICE) . '</p>';
        $lines[] = '</section>';

        $lines[] = '</section>';

        $lines = array_merge($lines, $this->tail($fullName, $context));

        return implode("\n", $lines) . "\n";
    }

    /**
     * Renders the uninitialized screen.
     *
     * The screen is shown when the tower holds no administrator and the configuration file is
     * missing or turned off (design 2.4). It says which of the two is the case, and it holds no
     * form.
     *
     * @param string $repository The name of the repository, without the .mewmew suffix.
     * @param BootstrapConfig $config The configuration of the bootstrap.
     * @param FrontRenderContext|null $context The context of the rendering.
     *
     * @return string The document.
     */
    public function renderUninitialized(
        string $repository,
        BootstrapConfig $config,
        ?FrontRenderContext $context = null,
    ): string {
        $context = $context ?? FrontRenderContext::defaults('/' . $repository . '.mewmew');
        $fullName = $repository . '.mewmew';

        $lines = $this->head($fullName, self::UNINITIALIZED_TITLE, $context);

        $lines[] = '<section class="section">';
        $lines[] = '<header class="section-head">';
        $lines[] = '<h2 class="section-title">' . self::escape(self::UNINITIALIZED_TITLE) . '</h2>';
        $lines[] = '</header>';

        // The screen says whether the file exists and whether it is enabled. It never says
        // where the file is, and never shows a part of its content (design 2.4 and 8.4).
        $notice = $config->present ? self::UNINITIALIZED_DISABLED : self::UNINITIALIZED_MISSING;
        $lines[] = '<p class="form-note">' . self::escape($notice) . '</p>';

        $lines[] = '<ol class="story-text">';
        foreach (self::STEPS as $step) {
            $lines[] = '<li>' . self::escape($step) . '</li>';
        }
        $lines[] = '</ol>';

        $lines[] = '</section>';

        $lines = array_merge($lines, $this->tail($fullName, $context));

        return implode("\n", $lines) . "\n";
    }

    /**
     * The head of the document of a screen of the initialization.
     *
     * @param string $fullName The full name of the repository, with the .mewmew suffix.
     * @param string $title The title of the document.
     * @param FrontRenderContext $context The context of the rendering.
     *
     * @return array<int, string>
     */
    private function head(string $fullName, string $title, FrontRenderContext $context): array
    {
        $theme = $this->themes->find($context->options->theme);

        $lines = [];
        $lines[] = '<!DOCTYPE html>';
        $lines[] = '<html lang="ja" data-theme="' . self::escape($theme->slug) . '">';
        $lines[] = '<head>';
        $lines[] = '<meta charset="utf-8">';
        $lines[] = '<meta name="viewport" content="width=device-width, initial-scale=1">';
        $lines[] = '<title>' . self::escape($title . ' · ' . $fullName) . '</title>';
        $lines[] = '<style>' . FrontStyles::sheetWithOptions($theme, $context->options) . '</style>';
        $lines[] = '</head>';
        $lines[] = '<body>';
        $lines[] = '<div class="page page-narrow">';
        $lines = array_merge($lines, $this->headerBand($fullName, $context->viewer));
        return $lines;
    }

    /**
     * The tail of the document of a screen of the initialization.
     *
     * @param string $fullName The full name of the repository, with the .mewmew suffix.
     * @param FrontRenderContext $context The context of the rendering.
     *
     * @return array<int, string>
     */
    private function tail(string $fullName, FrontRenderContext $context): array
    {
        $lines = $this->panel->render($this->themes, $context->options, $context->action);
        if ($context->showsBanner()) {
            $lines = array_merge($lines, $this->panel->consentBanner($context->action));
        }
        $lines[] = '<footer class="footer">';
        $lines[] = '<p class="footer-line"><span class="footer-brand">MeOwVERsE Tower</span>'
            . '<span class="footer-repository">' . self::escape($fullName) . '</span></p>';
        $lines[] = '</footer>';
        $lines[] = '</div>';
        $lines[] = '</body>';
        $lines[] = '</html>';
        return $lines;
    }

    /**
     * The header band of a screen of the initialization.
     *
     * The band is the band of the front: the logo is a link to the top of the repository, and the
     * account of the visitor is drawn from the credential of the request. The screen of the
     * initialization is anonymous, so it shows the sign in only (design 2.3).
     *
     * @param string $fullName The full name of the repository, with the .mewmew suffix.
     * @param FrontViewer|null $viewer The viewer of the page, or null when the visitor is anonymous.
     *
     * @return array<int, string>
     */
    private function headerBand(string $fullName, ?FrontViewer $viewer = null): array
    {
        $repository = substr($fullName, 0, -strlen('.mewmew'));
        $lines = [];
        $lines[] = '<header class="header">';
        $lines[] = '<div class="header-main">';
        $lines = array_merge($lines, FrontHeader::logo($repository));
        $lines[] = '<div class="header-text">';
        $lines[] = '<h1 class="header-title">' . self::escape($fullName) . '</h1>';
        $lines[] = '</div>';
        $lines = array_merge($lines, FrontHeader::account($repository, $viewer));
        $lines[] = '</div>';
        $lines[] = '<p class="header-subtitle">このタワーにはまだ管理者が居ません。</p>';
        $lines[] = '<div class="header-rule"></div>';
        $lines[] = '</header>';
        return $lines;
    }

    /**
     * The API call the guidance screen shows.
     *
     * The call is written so that it runs as it is copied (design 2.3).
     *
     * @param string $fullName The full name of the repository, with the .mewmew suffix.
     */
    private function example(string $fullName): string
    {
        return "curl -X POST https://<tower>/" . $fullName . "/api/v1/bootstrap/register \\\n"
            . "  -H 'Content-Type: application/json' \\\n"
            . '  -d \'{"user_name":"<管理者ID>","password":"<管理者パスワード>","display_name":"<表示名>"}\'';
    }

    /**
     * Escapes a text for the HTML document.
     */
    private static function escape(string $text): string
    {
        return htmlspecialchars($text, ENT_QUOTES | ENT_SUBSTITUTE, 'UTF-8');
    }
}
