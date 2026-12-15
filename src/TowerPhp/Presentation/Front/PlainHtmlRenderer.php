<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Presentation\Front;

/**
 * The plain HTML renderer of the front (the scope item 5 of the instruction).
 *
 * The renderer draws the projection as plain HTML. It is deliberately plain: the design of the
 * front is not decided yet, so the renderer carries no styling and no layout decisions beyond
 * what the projection already says.
 *
 * The renderer is replaceable. A new design implements FrontRenderer and takes the place of this
 * one in the composition root; the rules of the tower do not change.
 *
 * The requirement of the CSCP tenant is recorded as a design note here, because it is a
 * requirement on the design of the front and not on the rules: the front must show the STORY of
 * the progress per function, not the counts and the percentages (spec 9.5). The projection
 * carries the milestones and the state of the work, so a renderer that tells the story has
 * everything it needs.
 */
final class PlainHtmlRenderer implements FrontRenderer
{
    public function name(): string
    {
        return 'plain-html';
    }

    public function render(array $projection, string $title): string
    {
        $target = is_array($projection['target'] ?? null) ? $projection['target'] : [];
        $kind = (string) ($target['kind'] ?? '');
        $path = (string) ($target['path'] ?? '');

        $lines = [];
        $lines[] = '<!DOCTYPE html>';
        $lines[] = '<html lang="ja">';
        $lines[] = '<head>';
        $lines[] = '<meta charset="utf-8">';
        $lines[] = '<meta name="viewport" content="width=device-width, initial-scale=1">';
        $lines[] = '<title>' . self::escape($title) . '</title>';
        $lines[] = '</head>';
        $lines[] = '<body>';
        $lines[] = '<header>';
        $lines[] = '<h1>' . self::escape($title) . '</h1>';
        $lines[] = '<p class="target">view: ' . self::escape($kind)
            . ($path === '' ? '' : ' / ' . self::escape($path)) . '</p>';
        $lines[] = '</header>';

        $domains = is_array($projection['domains'] ?? null) ? $projection['domains'] : [];
        if ($domains !== []) {
            $lines[] = '<section class="domains">';
            $lines[] = '<h2>Domains</h2>';
            $lines[] = '<ul>';
            foreach ($domains as $domain) {
                if (!is_array($domain)) {
                    continue;
                }
                $label = (string) ($domain['display_name'] ?? $domain['slug'] ?? '');
                $state = (string) ($domain['state'] ?? '');
                $mount = $domain['mount_repository'] ?? null;
                $line = '<li data-path="' . self::escape((string) ($domain['path'] ?? '')) . '">'
                    . self::escape($label);
                if ($state !== '') {
                    $line .= ' <span class="state">' . self::escape($state) . '</span>';
                }
                if (is_string($mount) && $mount !== '') {
                    // A delegated domain shows the reference to the destination of the transfer.
                    // The front does not follow the mount: that is the work of TOWER-M2.
                    $line .= ' <span class="mount">delegated to ' . self::escape($mount) . '</span>';
                }
                $lines[] = $line . '</li>';
            }
            $lines[] = '</ul>';
            $lines[] = '</section>';
        }

        $milestones = is_array($projection['milestones'] ?? null) ? $projection['milestones'] : [];
        if ($milestones !== []) {
            $lines[] = '<section class="milestones">';
            $lines[] = '<h2>Milestones</h2>';
            $lines[] = '<ul>';
            foreach ($milestones as $milestone) {
                if (!is_array($milestone)) {
                    continue;
                }
                $label = (string) ($milestone['display_name'] ?? $milestone['slug'] ?? '');
                $lines[] = '<li data-path="' . self::escape((string) ($milestone['path'] ?? '')) . '">'
                    . self::escape($label) . '</li>';
            }
            $lines[] = '</ul>';
            $lines[] = '</section>';
        }

        $items = is_array($projection['items'] ?? null) ? $projection['items'] : [];
        if ($items !== []) {
            $lines[] = '<section class="items">';
            $lines[] = '<h2>Work</h2>';
            $lines[] = '<ul>';
            foreach ($items as $item) {
                if (!is_array($item)) {
                    continue;
                }
                $titleOfItem = (string) ($item['title'] ?? '');
                if ($titleOfItem === '') {
                    $titleOfItem = (string) ($item['ticket_id'] ?? $item['id'] ?? '');
                }
                $state = (string) ($item['state'] ?? '');
                $line = '<li data-ticket="' . self::escape((string) ($item['ticket_id'] ?? '')) . '">'
                    . self::escape($titleOfItem);
                if ($state !== '') {
                    $line .= ' <span class="state">' . self::escape($state) . '</span>';
                }
                $milestone = $item['milestone'] ?? null;
                if (is_string($milestone) && $milestone !== '') {
                    $line .= ' <span class="milestone">' . self::escape($milestone) . '</span>';
                }
                $lines[] = $line . '</li>';
            }
            $lines[] = '</ul>';
            $lines[] = '</section>';
        }

        $lines[] = '<footer>';
        $lines[] = '<p class="complete">' . ((bool) ($projection['complete'] ?? false) ? 'full view' : 'public view')
            . '</p>';
        $lines[] = '</footer>';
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
