<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Presentation\Front;

/**
 * The renderer of the page of the sign in of the front.
 *
 * The page is the way a human enters the front of a repository from a browser. It is drawn in
 * the same language as the view of a repository (the style sheet of the theme in charge), so
 * that the sign in and the view it opens are one design.
 *
 * The renderer holds no rule of the tower. It draws a form, and it is told whether the last
 * attempt failed so that it can say so. The credential check itself belongs to the
 * authentication service of the front.
 */
final class LoginPageRenderer
{
    /** The message the page shows when the user name or the password is wrong. */
    public const ERROR_MESSAGE = 'ユーザー名またはパスワードが違います';

    /** The name of the renderer, for the answers of the front. */
    public const NAME = 'story-login';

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
     * Renders the page of the sign in.
     *
     * The page of the sign in never refreshes itself: a refresh would throw the half written
     * password of the visitor away.
     *
     * @param string $repository The name of the repository, without the .mewmew suffix.
     * @param bool $failed Whether the last attempt failed.
     * @param FrontRenderContext|null $context The context of the rendering.
     *
     * @return string The document.
     */
    public function render(string $repository, bool $failed = false, ?FrontRenderContext $context = null): string
    {
        $fullName = $repository . '.mewmew';
        $action = '/' . $fullName . '/login';
        $context = $context ?? FrontRenderContext::defaults($action);
        $theme = $this->themes->find($context->options->theme);

        $lines = [];
        $lines[] = '<!DOCTYPE html>';
        $lines[] = '<html lang="ja" data-theme="' . self::escape($theme->slug) . '">';
        $lines[] = '<head>';
        $lines[] = '<meta charset="utf-8">';
        $lines[] = '<meta name="viewport" content="width=device-width, initial-scale=1">';
        $lines[] = '<title>サインイン · ' . self::escape($fullName) . '</title>';
        $lines[] = '<style>' . FrontStyles::sheetWithOptions($theme, $context->options) . '</style>';
        $lines[] = '</head>';
        $lines[] = '<body>';
        $lines[] = '<div class="page page-narrow">';
        $lines = array_merge($lines, $this->headerBand($repository, $context->viewer));

        $lines[] = '<section class="form-card">';
        if ($failed) {
            $lines[] = '<p class="form-error" role="alert">' . self::escape(self::ERROR_MESSAGE) . '</p>';
        }
        $lines[] = '<form method="post" action="' . self::escape($action) . '">';
        $lines[] = '<div class="form-field">';
        $lines[] = '<label class="form-label" for="user_name">ユーザー名</label>';
        $lines[] = '<input class="form-input" type="text" id="user_name" name="user_name"'
            . ' autocomplete="username" autocapitalize="none" spellcheck="false" required>';
        $lines[] = '</div>';
        $lines[] = '<div class="form-field">';
        $lines[] = '<label class="form-label" for="password">パスワード</label>';
        $lines[] = '<input class="form-input" type="password" id="password" name="password"'
            . ' autocomplete="current-password" required>';
        $lines[] = '</div>';
        $lines[] = '<button class="form-submit" type="submit">サインイン</button>';
        $lines[] = '</form>';
        $lines[] = '<p class="form-note">公開ビューはサインインなしでそのまま読めます。</p>';
        $lines[] = '</section>';

        $lines = array_merge($lines, $this->panel->render($this->themes, $context->options, $context->action));

        if ($context->showsBanner()) {
            $lines = array_merge($lines, $this->panel->consentBanner($context->action));
        }

        $lines = array_merge($lines, $this->footerBand($repository));

        $lines[] = '</div>';
        $lines[] = '</body>';
        $lines[] = '</html>';

        return implode("\n", $lines) . "\n";
    }

    /**
     * The header band of the page.
     *
     * The band of the page of the sign in is the band of the front: the logo is a link to the top
     * of the repository, and the account of the visitor is drawn from the credential of the
     * request. An anonymous visitor sees the sign in, a signed in one sees the sign out and the
     * avatar.
     *
     * @param string $repository The name of the repository, without the .mewmew suffix.
     * @param FrontViewer|null $viewer The viewer of the page, or null when the visitor is anonymous.
     *
     * @return array<int, string>
     */
    private function headerBand(string $repository, ?FrontViewer $viewer = null): array
    {
        $fullName = $repository . '.mewmew';
        $lines = [];
        $lines[] = '<header class="header">';
        $lines[] = '<div class="header-main">';
        $lines = array_merge($lines, FrontHeader::logo($repository));
        $lines[] = '<div class="header-text">';
        $lines[] = '<h1 class="header-title">' . self::escape($fullName) . '</h1>';
        $lines[] = '</div>';
        $lines = array_merge($lines, FrontHeader::account($repository, $viewer));
        $lines[] = '</div>';
        $lines[] = '<p class="header-subtitle">サインインすると認証ビュー（全量）が見えます。</p>';
        $lines[] = '<div class="header-rule"></div>';
        $lines[] = '</header>';
        return $lines;
    }

    /**
     * The header band of the picker of the repositories.
     *
     * @return array<int, string>
     */
    private function pickerHeaderBand(): array
    {
        return [
            '<header class="header">',
            '<div class="header-main">',
            '<div class="header-logo">' . FrontLogo::markup('') . '</div>',
            '<div class="header-text">',
            '<h1 class="header-title">MeOwVERsE Tower</h1>',
            '</div>',
            '</div>',
            '<p class="header-subtitle">サインインするリポジトリを選んでください。</p>',
            '<div class="header-rule"></div>',
            '</header>',
        ];
    }

    /**
     * The footer band of the page.
     *
     * @param string $repository The name of the repository, without the .mewmew suffix.
     *
     * @return array<int, string>
     */
    private function footerBand(string $repository): array
    {
        $fullName = $repository === '' ? '' : $repository . '.mewmew';
        return [
            '<footer class="footer">',
            '<p class="footer-line"><span class="footer-brand">MeOwVERsE Tower</span>'
                . ($fullName === '' ? '' : '<span class="footer-repository">' . self::escape($fullName) . '</span>')
                . '</p>',
            '</footer>',
        ];
    }

    /**
     * Renders the page that lists the repositories of the tower, for the root path of the sign
     * in.
     *
     * The page is minimal on purpose: it only has to tell which repositories there are and where
     * the sign in of each one is.
     *
     * @param array<int, string> $repositories The names of the repositories, without the .mewmew
     *                                          suffix.
     * @param FrontRenderContext|null $context The context of the rendering.
     *
     * @return string The document.
     */
    public function renderPicker(array $repositories, ?FrontRenderContext $context = null): string
    {
        $context = $context ?? FrontRenderContext::defaults('/login');
        $theme = $this->themes->find($context->options->theme);

        $lines = [];
        $lines[] = '<!DOCTYPE html>';
        $lines[] = '<html lang="ja" data-theme="' . self::escape($theme->slug) . '">';
        $lines[] = '<head>';
        $lines[] = '<meta charset="utf-8">';
        $lines[] = '<meta name="viewport" content="width=device-width, initial-scale=1">';
        $lines[] = '<title>サインイン · MeOwVERsE Tower</title>';
        $lines[] = '<style>' . FrontStyles::sheetWithOptions($theme, $context->options) . '</style>';
        $lines[] = '</head>';
        $lines[] = '<body>';
        $lines[] = '<div class="page page-narrow">';
        $lines = array_merge($lines, $this->pickerHeaderBand());

        $lines[] = '<section class="form-card">';
        $lines[] = '<ul class="picker">';
        foreach ($repositories as $repository) {
            $fullName = $repository . '.mewmew';
            $lines[] = '<li class="picker-item">';
            $lines[] = '<a class="picker-link" href="/' . self::escape($fullName) . '/login">'
                . self::escape($fullName) . '</a>';
            $lines[] = '</li>';
        }
        $lines[] = '</ul>';
        $lines[] = '</section>';

        $lines = array_merge($lines, $this->panel->render($this->themes, $context->options, $context->action));

        if ($context->showsBanner()) {
            $lines = array_merge($lines, $this->panel->consentBanner($context->action));
        }

        $lines = array_merge($lines, $this->footerBand(''));

        $lines[] = '</div>';
        $lines[] = '</body>';
        $lines[] = '</html>';

        return implode("\n", $lines) . "\n";
    }

    /**
     * Escapes a text for the HTML document.
     */
    private static function escape(string $text): string
    {
        return htmlspecialchars($text, ENT_QUOTES | ENT_SUBSTITUTE, 'UTF-8');
    }
}
