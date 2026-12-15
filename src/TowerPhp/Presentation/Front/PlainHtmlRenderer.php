<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Presentation\Front;

/**
 * The HTML renderer of the front (the scope item 5 of the instruction).
 *
 * The renderer draws the projection as a designed document. It is the visual front of the tower:
 * the page tells the STORY of the progress of the repository, feature by feature, and not only
 * the counts and the percentages (spec 9.5).
 *
 * The story is told in four movements:
 *
 * - the header names the repository and the shape of it,
 * - the story strip tells in one sentence where the work stands,
 * - the domains show the shape of the tree the work hangs on,
 * - the milestone chapters tell, one by one, what each part of the work is doing now: the
 *   tickets that are done, the ones that are moving and the ones that are still ahead.
 *
 * The renderer holds no rule of the tower. What it draws is decided by the projection: the same
 * projection always produces the same document, and a projection that cuts a ticket away does not
 * leave a trace of it in the page.
 *
 * The renderer is replaceable. A new design implements FrontRenderer and takes the place of this
 * one in the composition root; the rules of the tower do not change.
 */
final class PlainHtmlRenderer implements FrontRenderer
{
    /** The name the renderer is recorded under in the answers of the front. */
    public const NAME = 'story-html';

    /** The Japanese label of every status the projection may carry. */
    private const STATUS_LABELS = [
        'new' => '未着手',
        'ready' => '着手可',
        'in_progress' => '進行中',
        'processed' => '確認待ち',
        'in_review' => '監査中',
        'accepted' => '完了',
        'failed' => '失敗',
        'rejected' => '差し戻し',
        'interrupted' => '中断',
        'on_hold' => '保留',
        'cancelled' => '中止',
    ];

    /** The statuses of the tickets that are moving. */
    private const IN_PROGRESS_STATES = ['in_progress', 'in_review', 'processed'];

    /** The statuses of the tickets that are still ahead. */
    private const UPCOMING_STATES = ['new', 'ready', 'on_hold'];

    public function name(): string
    {
        return self::NAME;
    }

    public function render(array $projection, string $title): string
    {
        $repository = (string) ($projection['repository'] ?? '');
        $complete = (bool) ($projection['complete'] ?? false);
        $target = is_array($projection['target'] ?? null) ? $projection['target'] : [];
        $domains = self::listOf($projection['domains'] ?? null);
        $milestones = self::listOf($projection['milestones'] ?? null);
        $items = self::listOf($projection['items'] ?? null);

        $lines = [];
        $lines[] = '<!DOCTYPE html>';
        $lines[] = '<html lang="ja">';
        $lines[] = '<head>';
        $lines[] = '<meta charset="utf-8">';
        $lines[] = '<meta name="viewport" content="width=device-width, initial-scale=1">';
        $lines[] = '<title>' . self::escape($title) . '</title>';
        $lines[] = '<style>' . FrontStyles::sheet() . '</style>';
        $lines[] = '</head>';
        $lines[] = '<body>';
        $lines[] = '<div class="page">';

        $lines = array_merge($lines, self::header($repository, $complete, $domains, $milestones));
        $lines = array_merge($lines, self::storyStrip($items));
        $lines = array_merge($lines, self::domains($domains, $target));
        $lines = array_merge($lines, self::chapters($milestones, $items));

        $lines[] = '<footer class="footer">';
        $lines[] = '<p class="footer-line"><span class="footer-brand">MeOwVERsE Tower</span>'
            . '<span class="footer-repository">' . self::escape($repository . '.mewmew') . '</span></p>';
        $lines[] = '</footer>';

        $lines[] = '</div>';
        $lines[] = '</body>';
        $lines[] = '</html>';

        return implode("\n", $lines) . "\n";
    }

    /**
     * The header band of the page.
     *
     * The band names the repository, says whether the page is the public cut or the complete
     * view, and describes the shape of the repository in one line.
     *
     * @param array<int, array<string, mixed>> $domains The domains of the projection.
     * @param array<int, array<string, mixed>> $milestones The milestones of the projection.
     *
     * @return array<int, string>
     */
    private static function header(
        string $repository,
        bool $complete,
        array $domains,
        array $milestones,
    ): array {
        $lines = [];
        $lines[] = '<header class="header">';
        $lines[] = '<div class="header-main">';
        $lines[] = '<h1 class="header-title">' . self::escape($repository . '.mewmew') . '</h1>';
        $lines[] = '<span class="badge badge-' . ($complete ? 'full' : 'public') . '">'
            . ($complete ? '認証ビュー' : '公開ビュー') . '</span>';
        $lines[] = '</div>';
        $lines[] = '<p class="header-subtitle">'
            . 'ドメイン ' . count($domains) . ' 件 · マイルストーン ' . count($milestones) . ' 件'
            . '</p>';
        $lines[] = '<div class="header-rule"></div>';
        $lines[] = '</header>';
        return $lines;
    }

    /**
     * The story strip: one paragraph that tells where the work stands.
     *
     * The paragraph counts the tickets per status and names the overall progress: the accepted
     * tickets out of the ones that were not cancelled. A repository that holds nothing yet says
     * so plainly.
     *
     * @param array<int, array<string, mixed>> $items The items of the projection.
     *
     * @return array<int, string>
     */
    private static function storyStrip(array $items): array
    {
        $counts = self::countsByStatus($items);
        $total = count($items);
        $cancelled = $counts['cancelled'] ?? 0;
        $living = $total - $cancelled;
        $accepted = $counts['accepted'] ?? 0;

        $lines = [];
        $lines[] = '<section class="story">';
        if ($total === 0) {
            $lines[] = '<p class="story-text">まだ何もありません。最初のチケットが登録되면、'
                . 'この場所で進捗が語られます。</p>';
            $lines[] = '</section>';
            return $lines;
        }

        $parts = [];
        foreach (self::STATUS_LABELS as $status => $label) {
            if (!isset($counts[$status])) {
                continue;
            }
            $parts[] = $label . ' ' . $counts[$status] . ' 件';
        }

        $lines[] = '<p class="story-text">全 ' . $total . ' 件のうち ' . $accepted . ' 件が完了し、';
        $lines[] = '<span class="story-detail">' . self::escape(implode('、', $parts)) . '</span>';
        $lines[] = '<span class="story-progress">（完了 ' . $accepted . ' / ' . $living . '）</span>';
        $lines[] = '</p>';
        $lines[] = '</section>';
        return $lines;
    }

    /**
     * The domains of the projection, as a list of cards.
     *
     * The section is skipped when the projection carries no domain beyond the root: the root is
     * the repository itself, and a repository that names no domain has nothing to show here.
     *
     * @param array<int, array<string, mixed>> $domains The domains of the projection.
     * @param array<string, mixed> $target The target of the projection.
     *
     * @return array<int, string>
     */
    private static function domains(array $domains, array $target): array
    {
        $shown = [];
        foreach ($domains as $domain) {
            $slug = (string) ($domain['slug'] ?? '');
            if ($slug === '') {
                // The root of the tree is the repository itself. It is not a domain to show.
                continue;
            }
            $shown[] = $domain;
        }
        if ($shown === []) {
            return [];
        }

        $lines = [];
        $lines[] = '<section class="domains">';
        $lines[] = '<h2 class="section-heading">ドメイン</h2>';
        $lines[] = '<ul class="domain-grid">';
        foreach ($shown as $domain) {
            $name = (string) ($domain['display_name'] ?? $domain['slug'] ?? '');
            $path = (string) ($domain['path'] ?? '');
            $state = (string) ($domain['state'] ?? '');
            $mount = $domain['mount_repository'] ?? null;

            $lines[] = '<li class="domain-card" data-path="' . self::escape($path) . '">';
            $lines[] = '<p class="domain-name">' . self::escape($name) . '</p>';
            $lines[] = '<p class="domain-path">' . self::escape($path) . '</p>';
            if ($state !== '') {
                $lines[] = '<p class="domain-state">' . self::escape(self::domainStateLabel($state)) . '</p>';
            }
            if (is_string($mount) && $mount !== '') {
                // A delegated domain shows the reference to the destination of the transfer. The
                // front does not follow the mount: that is the work of TOWER-M2.
                $lines[] = '<p class="domain-mount">委譲先 ' . self::escape($mount) . '</p>';
            }
            $lines[] = '</li>';
        }
        $lines[] = '</ul>';
        $lines[] = '</section>';
        return $lines;
    }

    /**
     * The milestone chapters: one card per milestone, in the order of the projection.
     *
     * @param array<int, array<string, mixed>> $milestones The milestones of the projection.
     * @param array<int, array<string, mixed>> $items The items of the projection.
     *
     * @return array<int, string>
     */
    private static function chapters(array $milestones, array $items): array
    {
        if ($milestones === []) {
            return [];
        }

        $byMilestone = [];
        foreach ($items as $item) {
            $milestone = (string) ($item['milestone'] ?? '');
            if ($milestone === '') {
                continue;
            }
            $byMilestone[$milestone][] = $item;
        }

        $lines = [];
        $lines[] = '<section class="chapters">';
        $lines[] = '<h2 class="section-heading">マイルストーン</h2>';
        foreach ($milestones as $milestone) {
            $slug = (string) ($milestone['slug'] ?? '');
            $displayName = (string) ($milestone['display_name'] ?? $slug);
            $title = (string) ($milestone['title'] ?? '');
            if ($title === '') {
                $title = $displayName;
            }
            $tickets = $byMilestone[$slug] ?? [];

            $lines[] = '<article class="chapter" data-slug="' . self::escape($slug) . '">';
            $lines[] = '<header class="chapter-head">';
            $lines[] = '<h3 class="chapter-title">' . self::escape($title) . '</h3>';
            if ($displayName !== '' && $displayName !== $title) {
                // The name the projection shows and the title of the milestone may differ. Both
                // are shown, so that nothing the projection carries is lost in the page.
                $lines[] = '<span class="chapter-name">' . self::escape($displayName) . '</span>';
            }
            $lines[] = '<span class="chapter-slug">' . self::escape($slug) . '</span>';
            $lines[] = '</header>';

            $accepted = 0;
            $cancelled = 0;
            foreach ($tickets as $ticket) {
                $state = (string) ($ticket['state'] ?? '');
                if ($state === 'accepted') {
                    $accepted++;
                }
                if ($state === 'cancelled') {
                    $cancelled++;
                }
            }
            $living = count($tickets) - $cancelled;
            $percent = $living > 0 ? (int) floor($accepted * 100 / $living) : 0;

            $lines[] = '<div class="chapter-progress">';
            $lines[] = '<div class="bar"><div class="bar-fill" style="width:' . $percent . '%"></div></div>';
            $lines[] = '<span class="bar-label">' . $percent . '%</span>';
            $lines[] = '</div>';
            $lines[] = '<p class="chapter-story">' . self::escape(self::chapterStory($tickets)) . '</p>';

            $lines = array_merge($lines, self::ticketGroups($tickets));
            $lines[] = '</article>';
        }
        $lines[] = '</section>';
        return $lines;
    }

    /**
     * The narrative sentence of a milestone.
     *
     * @param array<int, array<string, mixed>> $tickets The tickets of the milestone.
     */
    private static function chapterStory(array $tickets): string
    {
        if ($tickets === []) {
            return 'まだチケットはありません。';
        }

        $inProgress = [];
        $accepted = 0;
        foreach ($tickets as $ticket) {
            $state = (string) ($ticket['state'] ?? '');
            if ($state === 'accepted') {
                $accepted++;
                continue;
            }
            if (in_array($state, self::IN_PROGRESS_STATES, true)) {
                $inProgress[] = $ticket;
            }
        }

        if ($inProgress !== []) {
            $first = $inProgress[0];
            $name = (string) ($first['title'] ?? '');
            if ($name === '') {
                $name = (string) ($first['ticket_id'] ?? '');
            }
            $id = (string) ($first['ticket_id'] ?? '');
            if ($id !== '') {
                return 'いまは『' . $name . '』（' . $id . '）が進行中です。';
            }
            return 'いまは『' . $name . '』が進行中です。';
        }

        $living = 0;
        foreach ($tickets as $ticket) {
            if ((string) ($ticket['state'] ?? '') !== 'cancelled') {
                $living++;
            }
        }
        if ($living === 0) {
            return 'まだチケットはありません。';
        }
        if ($accepted === $living) {
            return '全 ' . $accepted . ' 件が完了し、この章は閉じています。';
        }
        if ($accepted === 0) {
            return 'これから始まります。';
        }
        return '全 ' . $living . ' 件のうち ' . $accepted . ' 件が完了しました。';
    }

    /**
     * The ticket groups of a milestone.
     *
     * The groups come in a fixed order: 完了, 進行中, これから, and 終わったもの when there is
     * one. A group that holds nothing is not drawn.
     *
     * @param array<int, array<string, mixed>> $tickets The tickets of the milestone.
     *
     * @return array<int, string>
     */
    private static function ticketGroups(array $tickets): array
    {
        $done = [];
        $moving = [];
        $ahead = [];
        $ended = [];

        foreach ($tickets as $ticket) {
            $state = (string) ($ticket['state'] ?? '');
            if ($state === 'accepted') {
                $done[] = $ticket;
                continue;
            }
            if (in_array($state, self::IN_PROGRESS_STATES, true)) {
                $moving[] = $ticket;
                continue;
            }
            if (in_array($state, self::UPCOMING_STATES, true)) {
                $ahead[] = $ticket;
                continue;
            }
            // failed, rejected, cancelled and every status the tower does not know: the work of
            // the chapter is over, one way or another.
            $ended[] = $ticket;
        }

        $groups = [
            ['完了', $done],
            ['進行中', $moving],
            ['これから', $ahead],
            ['終わったもの', $ended],
        ];

        $lines = [];
        foreach ($groups as [$heading, $rows]) {
            if ($rows === []) {
                continue;
            }
            $lines[] = '<div class="group">';
            $lines[] = '<h4 class="group-heading">' . self::escape($heading)
                . ' <span class="group-count">' . count($rows) . '</span></h4>';
            $lines[] = '<ul class="tickets">';
            foreach ($rows as $ticket) {
                $lines = array_merge($lines, self::ticketRow($ticket));
            }
            $lines[] = '</ul>';
            $lines[] = '</div>';
        }
        return $lines;
    }

    /**
     * One ticket row: the identity, the title, the status chip and the labels.
     *
     * @param array<string, mixed> $ticket The ticket.
     *
     * @return array<int, string>
     */
    private static function ticketRow(array $ticket): array
    {
        $id = (string) ($ticket['ticket_id'] ?? '');
        $title = (string) ($ticket['title'] ?? '');
        if ($title === '') {
            $title = $id;
        }
        $state = (string) ($ticket['state'] ?? '');
        $labels = is_array($ticket['labels'] ?? null) ? $ticket['labels'] : [];

        $lines = [];
        $lines[] = '<li class="ticket" data-ticket="' . self::escape($id) . '">';
        $lines[] = '<span class="ticket-id">' . self::escape($id) . '</span>';
        $lines[] = '<span class="ticket-title">' . self::escape($title) . '</span>';
        if ($state !== '') {
            $lines[] = '<span class="chip chip-' . self::escape(self::chipClass($state)) . '">'
                . self::escape(self::statusLabel($state)) . '</span>';
        }
        if ($labels !== []) {
            $lines[] = '<span class="tags">';
            foreach ($labels as $label) {
                if (!is_string($label) || $label === '') {
                    continue;
                }
                $lines[] = '<span class="tag">' . self::escape($label) . '</span>';
            }
            $lines[] = '</span>';
        }
        $lines[] = '</li>';
        return $lines;
    }

    /**
     * The counts of the items per status.
     *
     * @param array<int, array<string, mixed>> $items The items of the projection.
     *
     * @return array<string, int>
     */
    private static function countsByStatus(array $items): array
    {
        $counts = [];
        foreach ($items as $item) {
            $state = (string) ($item['state'] ?? '');
            if ($state === '') {
                continue;
            }
            $counts[$state] = ($counts[$state] ?? 0) + 1;
        }
        return $counts;
    }

    /**
     * The Japanese label of a status.
     */
    private static function statusLabel(string $state): string
    {
        return self::STATUS_LABELS[$state] ?? $state;
    }

    /**
     * The class of the chip of a status.
     */
    private static function chipClass(string $state): string
    {
        if ($state === 'accepted') {
            return 'done';
        }
        if (in_array($state, self::IN_PROGRESS_STATES, true)) {
            return 'moving';
        }
        if (in_array($state, self::UPCOMING_STATES, true)) {
            return 'ahead';
        }
        if ($state === 'cancelled') {
            return 'cancelled';
        }
        if ($state === 'failed' || $state === 'rejected') {
            return 'failed';
        }
        return 'other';
    }

    /**
     * The Japanese label of the state of a domain.
     */
    private static function domainStateLabel(string $state): string
    {
        return match ($state) {
            'active' => '稼働中',
            'frozen' => '凍結',
            'mounted' => '委譲済み',
            default => $state,
        };
    }

    /**
     * The list of the items of an array shaped member of the projection.
     *
     * @return array<int, array<string, mixed>>
     */
    private static function listOf(mixed $value): array
    {
        if (!is_array($value)) {
            return [];
        }
        $list = [];
        foreach ($value as $entry) {
            if (is_array($entry)) {
                $list[] = $entry;
            }
        }
        return $list;
    }

    /**
     * Escapes a text for the HTML document.
     */
    private static function escape(string $text): string
    {
        return htmlspecialchars($text, ENT_QUOTES | ENT_SUBSTITUTE, 'UTF-8');
    }
}
