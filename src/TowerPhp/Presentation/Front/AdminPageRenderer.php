<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Presentation\Front;

use MeOwVERsE\TowerPhp\Domain\Front\FrontUser;
use MeOwVERsE\TowerPhp\Domain\Front\UserSummary;

/**
 * The renderer of the administration page of the front (TOWER-M2-3B).
 *
 * The page holds two parts: the list of the users of the tower and the form that registers a new
 * user. Both are the privilege of the boss (design 3.3): the list carries the user name, the
 * display name and the role of every account, and it never carries a hash of a password.
 *
 * The form offers the roles a registration may name (FrontUser::REGISTERABLE_ROLES): the `boss`
 * role is not among them, because a registration never makes a second administrator (design 3.3.1
 * and 3.4). The `delegate-owner` role is the choice in charge.
 *
 * The page is drawn in the same language as the other screens of the front (the style sheet of the
 * theme in charge), and it holds no rule of the tower: it draws what it is handed.
 */
final class AdminPageRenderer
{
    /** The name of the renderer, for the answers of the front. */
    public const NAME = 'story-admin';

    /** The role the registration form offers as the choice in charge. */
    public const DEFAULT_ROLE = FrontUser::ROLE_DELEGATE_OWNER;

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
     * Renders the administration page of the front.
     *
     * The page never refreshes itself: an administration page is read and written by hand, and a
     * refresh would throw the half written registration away.
     *
     * @param string $repository The name of the repository, without the .mewmew suffix.
     * @param array<int, UserSummary> $users The users of the tower the list shows.
     * @param string|null $error The message of a failed registration, when the form is answered
     *                           again after a failure.
     * @param FrontRenderContext|null $context The context of the rendering.
     *
     * @return string The document.
     */
    public function render(string $repository, array $users, ?string $error = null, ?FrontRenderContext $context = null): string
    {
        $fullName = $repository . '.mewmew';
        $action = '/' . $fullName . '/' . FrontController::ADMIN_SEGMENT . '/users';
        $context = $context ?? FrontRenderContext::defaults('/' . $fullName . '/' . FrontController::ADMIN_SEGMENT);
        $theme = $this->themes->find($context->options->theme);

        $lines = [];
        $lines[] = '<!DOCTYPE html>';
        $lines[] = '<html lang="ja" data-theme="' . self::escape($theme->slug) . '">';
        $lines[] = '<head>';
        $lines[] = '<meta charset="utf-8">';
        $lines[] = '<meta name="viewport" content="width=device-width, initial-scale=1">';
        $lines[] = '<title>管理 · ' . self::escape($fullName) . '</title>';
        $lines[] = '<style>' . FrontStyles::sheetWithOptions($theme, $context->options) . '</style>';
        $lines[] = '</head>';
        $lines[] = '<body>';
        $lines[] = '<div class="page page-narrow">';
        $lines = array_merge($lines, $this->headerBand($repository, $context->viewer));

        $lines = array_merge($lines, $this->userList($users));
        $lines = array_merge($lines, $this->registrationForm($action, $error));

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
     * The section of the list of the users.
     *
     * The list carries the user name, the display name and the role of every account. It never
     * carries a hash of a password and no session (design 3.3.2 and 8.4).
     *
     * @param array<int, UserSummary> $users
     *
     * @return array<int, string>
     */
    private function userList(array $users): array
    {
        $lines = [];
        $lines[] = '<section class="section">';
        $lines[] = '<div class="section-head">';
        $lines[] = '<h2 class="section-title">ユーザー一覧</h2>';
        $lines[] = '</div>';
        $lines[] = '<ul class="meta-list">';
        foreach ($users as $user) {
            $lines[] = '<li class="meta-item" data-meta="user">'
                . '<span class="meta-label">' . self::escape($user->userName) . '</span>'
                . '<span class="meta-value">' . self::escape($user->displayName) . '</span>'
                . '<span class="meta-value">ロール: ' . self::escape($user->role) . '</span></li>';
        }
        $lines[] = '</ul>';
        $lines[] = '</section>';
        return $lines;
    }

    /**
     * The section of the registration form.
     *
     * The form posts in the same way as the sign in form: form encoded, without a token (the
     * sign in form is the precedent of this front). A failed registration is answered again with
     * the error in the form-error element.
     *
     * @param string $action The path the form posts to.
     * @param string|null $error The message of the failed registration, when there is one.
     *
     * @return array<int, string>
     */
    private function registrationForm(string $action, ?string $error): array
    {
        $lines = [];
        $lines[] = '<section class="form-card">';
        $lines[] = '<div class="section-head">';
        $lines[] = '<h2 class="section-title">ユーザー登録</h2>';
        $lines[] = '</div>';
        if ($error !== null && $error !== '') {
            $lines[] = '<p class="form-error" role="alert">' . self::escape($error) . '</p>';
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
            . ' autocomplete="new-password" required>';
        $lines[] = '</div>';
        $lines[] = '<div class="form-field">';
        $lines[] = '<label class="form-label" for="display_name">表示名</label>';
        $lines[] = '<input class="form-input" type="text" id="display_name" name="display_name"'
            . ' autocomplete="off">';
        $lines[] = '</div>';
        $lines[] = '<div class="form-field">';
        $lines[] = '<label class="form-label" for="role">ロール</label>';
        $lines[] = '<select class="form-input" id="role" name="role">';
        foreach (FrontUser::REGISTERABLE_ROLES as $role) {
            $selected = $role === self::DEFAULT_ROLE ? ' selected' : '';
            $lines[] = '<option value="' . self::escape($role) . '"' . $selected . '>'
                . self::escape($role) . '</option>';
        }
        $lines[] = '</select>';
        $lines[] = '</div>';
        $lines[] = '<button class="form-submit" type="submit">登録</button>';
        $lines[] = '</form>';
        $lines[] = '<p class="form-note">登録したユーザーは自分のアカウントでサインインします。</p>';
        $lines[] = '</section>';
        return $lines;
    }

    /**
     * The header band of the page.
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
        $lines[] = '<p class="header-subtitle">ユーザーの一覧と登録。</p>';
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