<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Presentation\Front;

/**
 * The renderer of the page of the sign in of the front.
 *
 * The page is the way a human enters the front of a repository from a browser. It is drawn in
 * the same language as the view of a repository (the style sheet of FrontStyles), so that the
 * sign in and the view it opens are one design.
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

    /**
     * Renders the page of the sign in.
     *
     * @param string $repository The name of the repository, without the .mewmew suffix.
     * @param bool $failed Whether the last attempt failed.
     *
     * @return string The document.
     */
    public function render(string $repository, bool $failed = false): string
    {
        $fullName = $repository . '.mewmew';
        $action = '/' . $fullName . '/login';

        $lines = [];
        $lines[] = '<!DOCTYPE html>';
        $lines[] = '<html lang="ja">';
        $lines[] = '<head>';
        $lines[] = '<meta charset="utf-8">';
        $lines[] = '<meta name="viewport" content="width=device-width, initial-scale=1">';
        $lines[] = '<title>サインイン · ' . self::escape($fullName) . '</title>';
        $lines[] = '<style>' . FrontStyles::sheet() . '</style>';
        $lines[] = '</head>';
        $lines[] = '<body>';
        $lines[] = '<div class="page page-narrow">';
        $lines[] = '<header class="header">';
        $lines[] = '<div class="header-main">';
        $lines[] = '<h1 class="header-title">' . self::escape($fullName) . '</h1>';
        $lines[] = '</div>';
        $lines[] = '<p class="header-subtitle">サインインすると認証ビュー（全量）が見えます。</p>';
        $lines[] = '<div class="header-rule"></div>';
        $lines[] = '</header>';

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

        $lines[] = '<footer class="footer">';
        $lines[] = '<p class="footer-line"><span class="footer-brand">MeOwVERsE Tower</span>'
            . '<span class="footer-repository">' . self::escape($fullName) . '</span></p>';
        $lines[] = '</footer>';

        $lines[] = '</div>';
        $lines[] = '</body>';
        $lines[] = '</html>';

        return implode("\n", $lines) . "\n";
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
     *
     * @return string The document.
     */
    public function renderPicker(array $repositories): string
    {
        $lines = [];
        $lines[] = '<!DOCTYPE html>';
        $lines[] = '<html lang="ja">';
        $lines[] = '<head>';
        $lines[] = '<meta charset="utf-8">';
        $lines[] = '<meta name="viewport" content="width=device-width, initial-scale=1">';
        $lines[] = '<title>サインイン · MeOwVERsE Tower</title>';
        $lines[] = '<style>' . FrontStyles::sheet() . '</style>';
        $lines[] = '</head>';
        $lines[] = '<body>';
        $lines[] = '<div class="page page-narrow">';
        $lines[] = '<header class="header">';
        $lines[] = '<div class="header-main">';
        $lines[] = '<h1 class="header-title">MeOwVERsE Tower</h1>';
        $lines[] = '</div>';
        $lines[] = '<p class="header-subtitle">サインインするリポジトリを選んでください。</p>';
        $lines[] = '<div class="header-rule"></div>';
        $lines[] = '</header>';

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

        $lines[] = '<footer class="footer">';
        $lines[] = '<p class="footer-line"><span class="footer-brand">MeOwVERsE Tower</span></p>';
        $lines[] = '</footer>';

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
