<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Presentation\Front;

use MeOwVERsE\TowerPhp\Domain\Front\ActorProfile;
use MeOwVERsE\TowerPhp\Domain\Front\UserSummary;
use MeOwVERsE\TowerPhp\Infrastructure\Front\IconStore;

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

    /** @var IconStore|null The store of the icons of the tower (TOWER-M2 design 5.4). */
    private readonly ?IconStore $iconStore;

    /**
     * @param FrontThemes|null $themes The registry of the themes. When it is null the registry
     *                                 next to the class is used.
     * @param FrontOptionsPanel|null $panel The panel of the display options.
     * @param IconStore|null $iconStore The store of the icons. When it is null, or when the icon
     *                                  of an actor is not on the tower, the actor is drawn with
     *                                  the initial of its name (design 5.6).
     */
    public function __construct(
        ?FrontThemes $themes = null,
        ?FrontOptionsPanel $panel = null,
        ?IconStore $iconStore = null,
    ) {
        $this->themes = $themes ?? new FrontThemes();
        $this->panel = $panel ?? new FrontOptionsPanel();
        $this->iconStore = $iconStore;
    }

    /**
     * Renders the page of one user of the front.
     *
     * The page never refreshes itself: a profile does not change by itself, and a refresh would
     * only throw the reading of the visitor away.
     *
     * @param string $repository The name of the repository, without the .mewmew suffix.
     * @param UserSummary $user The profile of the user the page shows.
     * @param array<int, ActorProfile> $actors The actors the account owns (TOWER-M2-4D).
     * @param FrontRenderContext|null $context The context of the rendering.
     *
     * @return string The document.
     */
    public function render(string $repository, UserSummary $user, array $actors = [], ?FrontRenderContext $context = null): string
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

        $lines = array_merge($lines, $this->actorSection($repository, $actors));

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
     * The section of the actors the account owns (TOWER-M2-4D, design 4.3 and 5.5).
     *
     * The actor id is the main display and the namespace is the secondary one, in the form
     * `actor_id（namespace）`. The complete identity `actor:{namespace}:{actor_id}` is carried in
     * the title attribute, and the display and the identity are never mixed. The section is
     * always drawn, so the page holds the shape of the actors even when the account owns none.
     *
     * @param string $repository The name of the repository, without the .mewmew suffix.
     * @param array<int, ActorProfile> $actors The actors of the account.
     *
     * @return array<int, string>
     */
    private function actorSection(string $repository, array $actors): array
    {
        $lines = [];
        $lines[] = '<section class="section">';
        $lines[] = '<div class="section-head">';
        $lines[] = '<h2 class="section-title">アクター</h2>';
        $lines[] = '</div>';
        $lines[] = '<ul class="meta-list">';
        foreach ($actors as $actor) {
            $lines = array_merge($lines, $this->actorItem($repository, $actor));
        }
        $lines[] = '</ul>';
        $lines[] = '</section>';
        return $lines;
    }

    /**
     * The item of one actor of the list.
     *
     * The avatar is the shape of the header avatar (design 5.6): the image of the icon when the
     * icon is on the tower, and the initial of the name in the circle when it is not.
     *
     * @param string $repository The name of the repository, without the .mewmew suffix.
     * @param ActorProfile $actor The actor of the item.
     *
     * @return array<int, string>
     */
    private function actorItem(string $repository, ActorProfile $actor): array
    {
        $lines = [];
        $lines[] = '<li class="meta-item" data-meta="actor" title="' . self::escape($actor->identity()) . '">';
        $lines[] = '<span class="header-avatar" data-avatar="actor" aria-hidden="true">';
        if ($this->holdsIcon($actor)) {
            $lines[] = FrontIconAsset::markup($repository, (string) $actor->iconId);
        } else {
            $viewer = new FrontViewer($actor->displayName, $actor->actorId, $actor->iconId);
            $lines[] = '<span class="header-avatar-letter">' . self::escape($viewer->initial()) . '</span>';
        }
        $lines[] = '</span>';
        $lines[] = '<span class="meta-label">' . self::escape($actor->actorId) . '</span>';
        $lines[] = '<span class="meta-value"><span class="meta-namespace">（'
            . self::escape($actor->namespace) . '）</span></span>';
        $lines[] = '</li>';
        return $lines;
    }

    /**
     * Whether the icon of the actor is on the tower (design 5.4).
     *
     * An actor without an icon, and an actor whose icon is not on the tower, are drawn with the
     * initial of the name: the image is drawn only when the icon file exists.
     */
    private function holdsIcon(ActorProfile $actor): bool
    {
        $iconId = $actor->iconId;
        if ($iconId === null || $iconId === '') {
            return false;
        }
        return $this->iconStore !== null && $this->iconStore->pathOf($iconId) !== null;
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