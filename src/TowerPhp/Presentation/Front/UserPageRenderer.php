<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Presentation\Front;

use MeOwVERsE\TowerPhp\Domain\Front\UserSummary;

/**
 * The renderer of the page of a user of the front (TOWER-M2-3A).
 *
 * The page shows the profile of one user of the front: the user name, the display name and the
 * role. It is the page of the own account (`/me`) and the page of another account that the boss
 * reads (`/users/{user_name}`); the two are the same document, because the shape of the profile
 * is the same for both.
 *
 * The page is drawn in the same language as the view of a repository (the style sheet of the
 * theme in charge), so that the profile and the view it belongs to are one design. The page holds
 * no rule of the tower: it draws what it is handed.
 */
final class UserPageRenderer
{
    /** The name of the renderer, for the answers of the front. */
    public const NAME = 'story-user';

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
     * Renders the page of one user of the front.
     *
     * The page never refreshes itself: a profile does not change by itself, and a refresh would
     * only throw the reading of the visitor away.
     *
     * @param string $repository The name of the repository, without the .mewmew suffix.
     * @param UserSummary $user The profile of the user the page shows.
     * @param FrontRenderContext|null $context The context of the rendering.
     *
     * @return string The document.
     */
    public function render(string $repository, UserSummary $user, ?FrontRenderContext $context = null): string
    {
        $fullName = $repository . '.mewmew';
        $context = $context ?? FrontRenderContext::defaults('/' . $fullName . '/me');
        $theme = $this->themes->find($context->options->theme);

        $lines = [];
        $lines[] = '<!DOCTYPE html>';
        $lines[] = '<html lang="ja" data-theme="' . self::escape($theme->slug) . '">';
        $lines[] = '<head>';
        $lines[] = '<meta charset="utf-8">';
        $lines[] = '<meta name="viewport" content="width=device-width, initial-scale=1">';
        $lines[] = '<title>' . self::escape($user->userName) . ' · ' . self::escape($fullName) . '</title>';
        $lines[] = '<style>' . FrontStyles::sheetWithOptions($theme, $context->options) . '</style>';
        $lines[] = '</head>';
        $lines[] = '<body>';
        $lines[] = '<div class="page page-narrow">';
        $lines = array_merge($lines, $this->headerBand($repository, $context->viewer));

        $lines[] = '<section class="section">';
        $lines[] = '<div class="section-head">';
        $lines[] = '<h2 class="section-title">ユーザー</h2>';
        $lines[] = '</div>';
        $lines[] = '<ul class="meta-list">';
        $lines[] = '<li class="meta-item" data-meta="user_name">'
            . '<span class="meta-label">ユーザー名</span>'
            . '<span class="meta-value">' . self::escape($user->userName) . '</span></li>';
        $lines[] = '<li class="meta-item" data-meta="display_name">'
            . '<span class="meta-label">表示名</span>'
            . '<span class="meta-value">' . self::escape($user->displayName) . '</span></li>';
        $lines[] = '<li class="meta-item" data-meta="role">'
            . '<span class="meta-label">ロール</span>'
            . '<span class="meta-value">' . self::escape($user->role) . '</span></li>';
        $lines[] = '<li class="meta-item" data-meta="bio">'
            . '<span class="meta-label">自己紹介</span>'
            . '<span class="meta-value">' . self::escape($user->bio) . '</span></li>';
        $lines[] = '</ul>';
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
     * The band of the page is the band of the front: the logo is a link to the top of the
     * repository, and the account of the visitor is drawn from the credential of the request.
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
        $lines[] = '<p class="header-subtitle">ユーザーのプロフィール。</p>';
        $lines[] = '<div class="header-rule"></div>';
        $lines[] = '</header>';
        return $lines;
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
        return [
            '<footer class="footer">',
            '<p class="footer-line"><span class="footer-brand">MeOwVERsE Tower</span>'
                . '<span class="footer-repository">' . self::escape($repository . '.mewmew') . '</span></p>',
            '</footer>',
        ];
    }

    /**
     * Escapes a text for the HTML document.
     */
    private static function escape(string $text): string
    {
        return htmlspecialchars($text, ENT_QUOTES | ENT_SUBSTITUTE, 'UTF-8');
    }
}